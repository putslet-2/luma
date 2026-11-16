using System.ComponentModel.DataAnnotations;
using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Luma.Infrastructure.Data;
using Luma.Infrastructure.Email;
using Luma.Nutrition;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Luma.Api.Application;

// ---------------------------------------------------------------- Auth

public sealed class AuthOptions
{
    /// <summary>HMAC signing key, at least 32 bytes. Set via user-secrets or environment, never in source.</summary>
    public string SigningKey { get; set; } = "";
    public string Issuer { get; set; } = "luma-api";
    public string Audience { get; set; } = "luma-app";
    public int TokenLifetimeHours { get; set; } = 24 * 7;

    /// <summary>How long a password reset link works.</summary>
    public int PasswordResetMinutes { get; set; } = 30;

    /// <summary>At most this many reset emails per account per hour (stops someone flooding a person's inbox).</summary>
    public int MaxPasswordResetEmailsPerHour { get; set; } = 3;
}

public sealed record RegisterRequest(
    [Required, EmailAddress, StringLength(320)] string Email,
    [Required, StringLength(200, MinimumLength = 10)] string Password,
    [RegularExpression("^(en|pt-BR)$")] string? PreferredLanguage);

public sealed record LoginRequest([Required] string Email, [Required] string Password);

public sealed record ForgotPasswordRequest([Required, EmailAddress, StringLength(320)] string Email);

public sealed record ResetPasswordRequest(
    [Required, StringLength(200, MinimumLength = 20)] string Token,
    [Required, StringLength(200, MinimumLength = 10)] string NewPassword);

public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, Guid UserId);

/// <summary>Deleting the account asks for the password again, so a stolen or forgotten-open session can't erase it.</summary>
public sealed record DeleteAccountRequest([Required, StringLength(200)] string Password);

public sealed class AuthService(
    LumaDbContext db, IOptions<AuthOptions> options, IOptions<EmailOptions> email, IEmailSender mailer, IAuditLog audit,
    ILogger<AuthService> log, TimeProvider clock)
{
    private static readonly PasswordHasher<UserAccount> Hasher = new();

    public async Task<AuthResponse> RegisterAsync(RegisterRequest r, CancellationToken ct)
    {
        var email = r.Email.Trim().ToLowerInvariant();
        if (await db.Accounts.AnyAsync(a => a.Email == email, ct)) throw new ApiException(409, "email_in_use");
        var account = new UserAccount { Email = email, PasswordHash = "", PreferredLanguage = r.PreferredLanguage ?? "en" };
        account.PasswordHash = Hasher.HashPassword(account, r.Password);
        db.Accounts.Add(account);
        await db.SaveChangesAsync(ct);
        return Issue(account);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest r, CancellationToken ct)
    {
        var email = r.Email.Trim().ToLowerInvariant();
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Email == email, ct);
        if (account is null || Hasher.VerifyHashedPassword(account, account.PasswordHash, r.Password) == PasswordVerificationResult.Failed)
            throw new ApiException(401, "invalid_credentials");
        return Issue(account);
    }

    /// <summary>
    /// Emails a one-time reset link if the address belongs to an account. The caller always gets the same answer,
    /// so this can't be used to find out who has an account.
    /// </summary>
    public async Task ForgotPasswordAsync(ForgotPasswordRequest r, CancellationToken ct)
    {
        var o = options.Value;
        var address = r.Email.Trim().ToLowerInvariant();
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Email == address, ct);
        if (account is null) return;

        var now = clock.GetUtcNow();
        var sentLastHour = await db.PasswordResets.CountAsync(t => t.UserId == account.Id && t.CreatedAt > now.AddHours(-1), ct);
        if (sentLastHour >= o.MaxPasswordResetEmailsPerHour) return;

        // Only the newest link works.
        await db.PasswordResets.Where(t => t.UserId == account.Id && t.UsedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now), ct);

        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        db.PasswordResets.Add(new PasswordResetToken { UserId = account.Id, TokenHash = HashToken(token), ExpiresAt = now.AddMinutes(o.PasswordResetMinutes) });
        audit.Record(account.Id, "password.reset_requested");
        await db.SaveChangesAsync(ct);

        try
        {
            await mailer.SendAsync(ResetEmail(account, token, o.PasswordResetMinutes), ct);
        }
        catch (Exception e)
        {
            log.LogError(e, "Could not send the password reset email.");
        }
    }

    /// <summary>Sets a new password with a reset token, signs out every other device, and signs this one in.</summary>
    public async Task<AuthResponse> ResetPasswordAsync(ResetPasswordRequest r, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = HashToken(r.Token.Trim());
        var reset = await db.PasswordResets.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (reset is null || reset.UsedAt is not null || reset.ExpiresAt <= now) throw new ApiException(400, "reset_link_invalid");

        // Claim the token atomically so it can only be used once, even with two requests at the same time.
        var claimed = await db.PasswordResets.Where(t => t.Id == reset.Id && t.UsedAt == null).ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now), ct);
        if (claimed == 0) throw new ApiException(400, "reset_link_invalid");

        var account = await db.Accounts.SingleAsync(a => a.Id == reset.UserId, ct);
        account.PasswordHash = Hasher.HashPassword(account, r.NewPassword);
        account.PasswordChangedAt = now;
        audit.Record(account.Id, "password.reset");
        await db.SaveChangesAsync(ct);
        return Issue(account);
    }

    /// <summary>Confirms the signed-in person knows the password (403, not 401, so the app doesn't sign out on a typo).</summary>
    public async Task VerifyPasswordAsync(Guid userId, string password, CancellationToken ct)
    {
        var account = await db.Accounts.SingleAsync(a => a.Id == userId, ct);
        if (Hasher.VerifyHashedPassword(account, account.PasswordHash, password) == PasswordVerificationResult.Failed)
            throw new ApiException(403, "password_incorrect");
    }

    public static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private EmailMessage ResetEmail(UserAccount account, string token, int minutes)
    {
        var link = $"{email.Value.AppUrl.TrimEnd('/')}/?reset={token}";
        return ExplanationText.IsPortuguese(account.PreferredLanguage)
            ? new EmailMessage(account.Email, "Redefina sua senha da Luma", $"""
                Olá,

                Recebemos um pedido para redefinir a senha da sua conta Luma.

                Para escolher uma nova senha, abra este link em até {minutes} minutos:
                {link}

                Está usando o app da Luma no celular? Toque em "Esqueci minha senha", depois em "Tenho um código", e cole este código:
                {token}

                Se você não fez esse pedido, ignore este e-mail. Sua senha continua a mesma.

                Luma
                """)
            : new EmailMessage(account.Email, "Reset your Luma password", $"""
                Hello,

                We received a request to reset the password for your Luma account.

                To choose a new password, open this link within {minutes} minutes:
                {link}

                Using the Luma app on your phone? Tap "Forgot password?", then "I have a code", and paste this code:
                {token}

                If you didn't ask for this, you can ignore this email. Your password stays the same.

                Luma
                """);
    }

    private AuthResponse Issue(UserAccount account)
    {
        var o = options.Value;
        var expires = clock.GetUtcNow().AddHours(o.TokenLifetimeHours);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, account.Id.ToString()), new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())]),
            NotBefore = clock.GetUtcNow().UtcDateTime,
            IssuedAt = clock.GetUtcNow().UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(SigningKey(o), SecurityAlgorithms.HmacSha256),
        });
        return new AuthResponse(token, expires, account.Id);
    }

    public static SymmetricSecurityKey SigningKey(AuthOptions o)
    {
        var bytes = Encoding.UTF8.GetBytes(o.SigningKey);
        if (bytes.Length < 32) throw new InvalidOperationException("Auth:SigningKey must be at least 32 bytes. Set it with dotnet user-secrets.");
        return new SymmetricSecurityKey(bytes);
    }
}

// ---------------------------------------------------------------- Consents

public sealed record ConsentRequest(ConsentType Type, bool Granted);
public sealed record ConsentState(ConsentType Type, bool Granted, string? PolicyVersion, DateTimeOffset? RecordedAt);

public sealed class ConsentAppService(LumaDbContext db, IAuditLog audit)
{
    public async Task<IReadOnlyList<ConsentState>> GetAsync(Guid userId, CancellationToken ct)
    {
        var all = await db.Consents.AsNoTracking().Where(c => c.UserId == userId).ToListAsync(ct);
        return Enum.GetValues<ConsentType>().Select(t =>
        {
            var latest = all.Where(c => c.Type == t).OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).FirstOrDefault();
            // Consent given to an older privacy policy no longer counts: the app asks again.
            return new ConsentState(t, latest?.Granted == true && latest.PolicyVersion == ConsentPolicies.CurrentPolicyVersion, latest?.PolicyVersion, latest?.CreatedAt);
        }).ToList();
    }

    public async Task RecordAsync(Guid userId, ConsentRequest r, CancellationToken ct)
    {
        db.Consents.Add(new ConsentRecord { UserId = userId, Type = r.Type, Granted = r.Granted, PolicyVersion = ConsentPolicies.CurrentPolicyVersion });
        audit.Record(userId, $"consent.{r.Type}.{(r.Granted ? "granted" : "withdrawn")}");
        await db.SaveChangesAsync(ct);
    }
}

// ---------------------------------------------------------------- Profile

public sealed record ProfileRequest
{
    public DateOnly? DateOfBirth { get; init; }
    public required BodyMeasurementInput Measurements { get; init; }
    public PhysiologicalCalculationProfile? PhysiologicalCalculationProfile { get; init; }
    public ActivityLevel? ActivityLevel { get; init; }
    public PrimaryGoal? PrimaryGoal { get; init; }
    public MacroPreference MacroPreference { get; init; } = MacroPreference.Balanced;
    public DietaryPattern DietaryPattern { get; init; } = DietaryPattern.Omnivore;
    public ExerciseType? ExerciseType { get; init; }
    [Range(0, 14)] public int? ExerciseSessionsPerWeek { get; init; }
    [MaxLength(20)] public List<string> DietaryPreferences { get; init; } = [];
    [MaxLength(30)] public List<string> Allergies { get; init; } = [];
    public bool SafetyQuestionnaireCompleted { get; init; }
    public List<SafetyFlag> SafetyFlags { get; init; } = [];

    /// <summary>Null keeps the current level. Presentation only.</summary>
    public ExperienceLevel? ExperienceLevel { get; init; }

    /// <summary>Null keeps the current name; an empty string removes it.</summary>
    [StringLength(50)] public string? FirstName { get; init; }
}

public sealed record ExperienceLevelRequest([Required] ExperienceLevel? ExperienceLevel);

public sealed record ProfileResponse(
    DateOnly? DateOfBirth, MeasurementSystem MeasurementSystem, double? HeightCm, double? CurrentWeightKg, double? TargetWeightKg,
    double? HeightFeet, double? HeightInches, double? CurrentWeightLb, double? TargetWeightLb,
    PhysiologicalCalculationProfile? PhysiologicalCalculationProfile, ActivityLevel? ActivityLevel, PrimaryGoal? PrimaryGoal,
    MacroPreference MacroPreference, DietaryPattern DietaryPattern, IReadOnlyList<string> DietaryPreferences, IReadOnlyList<string> Allergies,
    bool SafetyQuestionnaireCompleted, IReadOnlyList<SafetyFlag> SafetyFlags,
    double? ReferenceWeightKg = null, double? ReferenceWeightLb = null, ExerciseType? ExerciseType = null, int? ExerciseSessionsPerWeek = null,
    ExperienceLevel ExperienceLevel = ExperienceLevel.Intermediate, string? FirstName = null);

public sealed record ProfileUpdateResponse(ProfileResponse Profile, TargetResponse Target);

public sealed class ProfileService(LumaDbContext db, NutritionTargetService targets, FastingService fasting, MembershipService membership, IAuditLog audit)
{
    public async Task<ProfileResponse?> GetAsync(Guid userId, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == userId, ct);
        var p = await db.Profiles.AsNoTracking().Include(x => x.DietaryPreferences).Include(x => x.Allergies)
            .SingleOrDefaultAsync(x => x.UserId == userId, ct);
        return p is null ? null : ToResponse(p, account.MeasurementSystem);
    }

    public async Task<ProfileUpdateResponse> UpdateAsync(Guid userId, ProfileRequest r, string language, CancellationToken ct)
    {
        var (m, errors) = MeasurementNormalizer.Normalize(r.Measurements);
        if (errors.Count > 0) throw new ApiException(400, "invalid_measurements", string.Join("; ", errors.Select(e => $"{e.Field}:{e.Code}")));

        var account = await db.Accounts.SingleAsync(a => a.Id == userId, ct);
        account.MeasurementSystem = r.Measurements.System;

        var p = await db.Profiles.Include(x => x.DietaryPreferences).Include(x => x.Allergies).SingleOrDefaultAsync(x => x.UserId == userId, ct);

        // Choosing a Premium strategy needs Premium. A strategy chosen earlier stays saved (so editing other fields
        // still works); while the plan is Free it is calculated as Balanced.
        if (NutritionTargetService.IsPremiumStrategy(r.MacroPreference) && r.MacroPreference != p?.MacroPreference
            && await membership.PlanAsync(userId, ct) != Luma.Nutrition.Membership.MembershipPlan.Premium)
        {
            throw new ApiException(403, "premium_required", "High Protein, Lower Carb and Higher Carb are part of Luma Premium.");
        }

        if (p is null)
        {
            p = new UserProfile { UserId = userId };
            db.Profiles.Add(p);
        }

        p.DateOfBirth = r.DateOfBirth;
        p.HeightCm = m.HeightCm is { } h ? Math.Round(h, 2) : null;
        p.CurrentWeightKg = m.WeightKg is { } w ? Math.Round(w, 3) : null;
        p.TargetWeightKg = m.TargetWeightKg is { } t ? Math.Round(t, 3) : null;
        p.ReferenceWeightKg = m.ReferenceWeightKg is { } rw ? Math.Round(rw, 3) : null;
        p.ExerciseType = r.ExerciseType;
        p.ExerciseSessionsPerWeek = r.ExerciseSessionsPerWeek;
        p.PhysiologicalProfile = r.PhysiologicalCalculationProfile;
        p.ActivityLevel = r.ActivityLevel;
        p.PrimaryGoal = r.PrimaryGoal;
        p.MacroPreference = r.MacroPreference;
        p.DietaryPattern = r.DietaryPattern;
        p.SafetyQuestionnaireCompleted = r.SafetyQuestionnaireCompleted;
        p.SafetyFlags = r.SafetyFlags.Distinct().ToList();
        if (r.ExperienceLevel is { } level) p.ExperienceLevel = level;
        if (r.FirstName is { } name) p.FirstName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();

        var prefs = Normalize(r.DietaryPreferences);
        p.DietaryPreferences.RemoveAll(d => !prefs.Contains(d.Code));
        p.DietaryPreferences.AddRange(prefs.Where(c => p.DietaryPreferences.All(d => d.Code != c)).Select(c => new DietaryPreference { Code = c }));
        var allergies = Normalize(r.Allergies);
        p.Allergies.RemoveAll(a => !allergies.Contains(a.Allergen));
        p.Allergies.AddRange(allergies.Where(c => p.Allergies.All(a => a.Allergen != c)).Select(c => new Allergy { Allergen = c }));

        audit.Record(userId, "profile.updated", nameof(UserProfile), p.Id);
        await db.SaveChangesAsync(ct);

        var (target, result) = await targets.RecalculateAsync(userId, CalculationTrigger.ProfileUpdated, null, ct);
        await fasting.ReconcileAsync(userId, ct); // e.g. a new pregnancy flag stops any fasting plan
        return new ProfileUpdateResponse(ToResponse(p, account.MeasurementSystem), NutritionTargetService.ToResponse(target, result, language));
    }

    private static List<string> Normalize(IEnumerable<string> codes) =>
        codes.Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length is > 0 and <= 64).Distinct().ToList();

    private static ProfileResponse ToResponse(UserProfile p, MeasurementSystem system)
    {
        double? totalInches = p.HeightCm is { } h ? UnitConversion.CmToInches(h) : null;
        double? feet = totalInches is { } ti ? Math.Floor(ti / 12) : null;
        double? inches = totalInches is { } ti2 ? Math.Round(ti2 - (Math.Floor(ti2 / 12) * 12), 1) : null;
        return new ProfileResponse(p.DateOfBirth, system, p.HeightCm, p.CurrentWeightKg, p.TargetWeightKg, feet, inches,
            p.CurrentWeightKg is { } w ? Math.Round(UnitConversion.KgToPounds(w), 1) : null,
            p.TargetWeightKg is { } t ? Math.Round(UnitConversion.KgToPounds(t), 1) : null,
            p.PhysiologicalProfile, p.ActivityLevel, p.PrimaryGoal, p.MacroPreference, p.DietaryPattern,
            p.DietaryPreferences.Select(d => d.Code).ToList(), p.Allergies.Select(a => a.Allergen).ToList(),
            p.SafetyQuestionnaireCompleted, p.SafetyFlags,
            p.ReferenceWeightKg, p.ReferenceWeightKg is { } rw ? Math.Round(UnitConversion.KgToPounds(rw), 1) : null,
            p.ExerciseType, p.ExerciseSessionsPerWeek, p.ExperienceLevel, p.FirstName);
    }

    /// <summary>Changes only how the app explains things (Settings). Targets are not recalculated: they don't depend on it.</summary>
    public async Task<ProfileResponse> SetExperienceLevelAsync(Guid userId, ExperienceLevel level, CancellationToken ct)
    {
        var p = await db.Profiles.Include(x => x.DietaryPreferences).Include(x => x.Allergies).SingleOrDefaultAsync(x => x.UserId == userId, ct)
                ?? throw new ApiException(404, "profile_not_found");
        p.ExperienceLevel = level;
        audit.Record(userId, "profile.experience_level_changed", nameof(UserProfile), p.Id);
        await db.SaveChangesAsync(ct);
        var system = await db.Accounts.Where(a => a.Id == userId).Select(a => a.MeasurementSystem).SingleAsync(ct);
        return ToResponse(p, system);
    }
}

// ---------------------------------------------------------------- Weight / activity / wellbeing

public sealed record WeightEntryRequest(DateOnly Date, [Range(0.1, 1500)] double Weight, MeasurementSystem Unit);
/// <param name="PreviousWeightKg">When this weigh-in replaced an earlier one on the same day, that earlier weight
/// (so the app can offer Undo); otherwise null.</param>
public sealed record WeightEntryResponse(Guid Id, DateOnly Date, double WeightKg, double WeightLb, double? PreviousWeightKg = null);
public sealed record ActivityEntryRequest(DateOnly Date, [Required, StringLength(64)] string ActivityType, [Range(1, 1440)] int Minutes);
public sealed record WellbeingEntryRequest(DateOnly Date, [Range(1, 5)] int Energy, [Range(1, 5)] int Hunger, [Range(1, 5)] int Mood);

public sealed class TrackingService(LumaDbContext db, NutritionRuleSet rules, IAuditLog audit)
{
    public async Task<WeightEntryResponse> AddWeightAsync(Guid userId, WeightEntryRequest r, CancellationToken ct)
    {
        var kg = r.Unit == MeasurementSystem.Imperial ? UnitConversion.PoundsToKg(r.Weight) : r.Weight;
        if (kg < rules.MinimumWeightKg || kg > rules.MaximumWeightKg) throw new ApiException(400, "weight_out_of_range");
        // One weigh-in per day: a second one that day corrects the first instead of adding to the trend.
        var sameDay = await db.WeightEntries.Where(w => w.UserId == userId && w.Date == r.Date).OrderBy(w => w.CreatedAt).ToListAsync(ct);
        if (sameDay.Count > 0)
        {
            var kept = sameDay[^1];
            var previous = kept.WeightKg;
            kept.WeightKg = Math.Round(kg, 3);
            db.WeightEntries.RemoveRange(sameDay.Take(sameDay.Count - 1));
            audit.Record(userId, "weight.replaced", nameof(WeightEntry), kept.Id);
            await db.SaveChangesAsync(ct);
            return ToResponse(kept) with { PreviousWeightKg = previous };
        }
        var entry = new WeightEntry { UserId = userId, Date = r.Date, WeightKg = Math.Round(kg, 3) };
        db.WeightEntries.Add(entry);
        audit.Record(userId, "weight.added", nameof(WeightEntry), entry.Id);
        await db.SaveChangesAsync(ct);
        return ToResponse(entry);
    }

    public async Task<IReadOnlyList<WeightEntryResponse>> WeightsAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct) =>
        (await db.WeightEntries.AsNoTracking().Where(w => w.UserId == userId && w.Date >= from && w.Date <= to)
            .OrderBy(w => w.Date).ThenBy(w => w.CreatedAt).ToListAsync(ct)).Select(ToResponse).ToList();

    public async Task DeleteWeightAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var entry = await db.WeightEntries.SingleOrDefaultAsync(w => w.Id == id && w.UserId == userId, ct) ?? throw new ApiException(404, "not_found");
        db.WeightEntries.Remove(entry);
        await db.SaveChangesAsync(ct);
    }

    public async Task AddActivityAsync(Guid userId, ActivityEntryRequest r, CancellationToken ct)
    {
        db.ActivityEntries.Add(new ActivityEntry { UserId = userId, Date = r.Date, ActivityType = r.ActivityType.Trim(), Minutes = r.Minutes });
        await db.SaveChangesAsync(ct);
    }

    public async Task AddWellbeingAsync(Guid userId, WellbeingEntryRequest r, CancellationToken ct)
    {
        db.WellbeingEntries.Add(new WellbeingEntry { UserId = userId, Date = r.Date, Energy = r.Energy, Hunger = r.Hunger, Mood = r.Mood });
        await db.SaveChangesAsync(ct);
    }

    private static WeightEntryResponse ToResponse(WeightEntry w) => new(w.Id, w.Date, w.WeightKg, Math.Round(UnitConversion.KgToPounds(w.WeightKg), 1));
}

// ---------------------------------------------------------------- GDPR

public sealed class PrivacyService(LumaDbContext db, Luma.Infrastructure.Photos.IPhotoStore photos)
{
    /// <summary>Right of access / portability: everything Luma stores about the user, decrypted.</summary>
    public async Task<object> ExportAsync(Guid userId, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == userId, ct);
        return new
        {
            exportedAt = DateTimeOffset.UtcNow,
            account = new { account.Id, account.Email, account.PreferredLanguage, account.MeasurementSystem, account.CreatedAt },
            consents = await db.Consents.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct),
            profile = await db.Profiles.AsNoTracking().Include(p => p.DietaryPreferences).Include(p => p.Allergies).SingleOrDefaultAsync(p => p.UserId == userId, ct),
            nutritionTargets = await db.Targets.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct),
            calculationHistory = await db.CalculationHistory.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct),
            meals = await db.Meals.AsNoTracking().Include(m => m.Items).Where(x => x.UserId == userId).ToListAsync(ct),
            favouriteMeals = await db.FavouriteMeals.AsNoTracking().Include(f => f.Items).Where(x => x.UserId == userId).ToListAsync(ct),
            diaryDays = await db.DiaryDays.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct),
            weightEntries = await db.WeightEntries.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct),
            activityEntries = await db.ActivityEntries.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct),
            wellbeingEntries = await db.WellbeingEntries.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct),
            weeklyReviews = await db.WeeklyReviews.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct),
            userFoods = await db.Foods.AsNoTracking().Include(f => f.Nutrients).Where(f => f.CreatedByUserId == userId).ToListAsync(ct),
            membership = await db.Memberships.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId, ct),
            aiInteractions = await db.AiInteractions.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
                .Select(x => new { x.Id, x.Feature, x.RequestId, x.Status, x.Plan, x.FailureCode, x.Attempts, x.CreatedAt, x.CompletedAt }).ToListAsync(ct),
            lessonProgress = await db.LessonProgress.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.CompletedAt)
                .Select(x => new { x.LessonId, x.CompletedAt, x.BestScore, x.LastScore, x.QuizTotal, x.Attempts }).ToListAsync(ct),
            bodyMeasurements = await db.BodyMeasurements.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Date)
                .Select(x => new { x.Date, x.WaistCm, x.HipsCm, x.NeckCm, x.ChestCm, x.ThighCm, x.ArmCm }).ToListAsync(ct),
            habitEntries = await db.HabitEntries.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Date)
                .Select(x => new { x.Date, x.WaterMl, x.SleepMinutes, x.Steps }).ToListAsync(ct),
            fastingPlan = await db.FastingPlans.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId, ct),
            fastingSessions = await db.FastingSessions.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct),
            mealPhotos = await db.MealPhotos.AsNoTracking().Where(x => x.UserId == userId)
                .Select(p => new { p.Id, p.MealId, p.ContentType, p.SizeBytes, p.CreatedAt, p.ExpiresAt, p.ImageDeletedAt, p.AnalysisJson }).ToListAsync(ct),
            auditEvents = await db.AuditEvents.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct),
        };
    }

    /// <summary>Right to erasure: deletes the account and all linked data (cascades), user foods and audit rows.</summary>
    public async Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        // Photo files live outside the database; remove them first.
        foreach (var key in await db.MealPhotos.Where(p => p.UserId == userId && p.StorageKey != null).Select(p => p.StorageKey!).ToListAsync(ct))
        {
            await photos.DeleteAsync(key, ct);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Foods.Where(f => f.CreatedByUserId == userId).ExecuteDeleteAsync(ct);
        await db.AuditEvents.Where(a => a.UserId == userId).ExecuteDeleteAsync(ct);
        await db.Accounts.Where(a => a.Id == userId).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
    }
}
