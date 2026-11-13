using System.Text.Json;
using Luma.Nutrition;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Luma.Infrastructure.Data;

/// <summary>
/// Account data lives in schema "account"; health data lives in schema "health", so the two can be
/// given different database roles and backup/retention policies. The most sensitive columns
/// (safety flags, calculation inputs/results, review results) are encrypted with ASP.NET Core Data
/// Protection before they reach PostgreSQL.
/// </summary>
public sealed class LumaDbContext(DbContextOptions<LumaDbContext> options, IDataProtectionProvider dataProtection, TimeProvider clock)
    : DbContext(options)
{
    public const string HealthDataPurpose = "Luma.HealthData.v1";

    public DbSet<UserAccount> Accounts => Set<UserAccount>();
    public DbSet<ConsentRecord> Consents => Set<ConsentRecord>();
    public DbSet<PasswordResetToken> PasswordResets => Set<PasswordResetToken>();
    public DbSet<UserProfile> Profiles => Set<UserProfile>();
    public DbSet<DietaryPreference> DietaryPreferences => Set<DietaryPreference>();
    public DbSet<Allergy> Allergies => Set<Allergy>();
    public DbSet<NutritionCalculationHistory> CalculationHistory => Set<NutritionCalculationHistory>();
    public DbSet<NutritionTarget> Targets => Set<NutritionTarget>();
    public DbSet<FoodSource> FoodSources => Set<FoodSource>();
    public DbSet<Food> Foods => Set<Food>();
    public DbSet<FoodPortion> FoodPortions => Set<FoodPortion>();
    public DbSet<MealPhoto> MealPhotos => Set<MealPhoto>();
    public DbSet<FavouriteMeal> FavouriteMeals => Set<FavouriteMeal>();
    public DbSet<MealSubmission> MealSubmissions => Set<MealSubmission>();
    public DbSet<FastingPlan> FastingPlans => Set<FastingPlan>();
    public DbSet<FastingSession> FastingSessions => Set<FastingSession>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<MembershipEvent> MembershipEvents => Set<MembershipEvent>();
    public DbSet<AiInteraction> AiInteractions => Set<AiInteraction>();
    public DbSet<FoodNutrient> FoodNutrients => Set<FoodNutrient>();
    public DbSet<Meal> Meals => Set<Meal>();
    public DbSet<MealItem> MealItems => Set<MealItem>();
    public DbSet<DiaryDayStatus> DiaryDays => Set<DiaryDayStatus>();
    public DbSet<WeightEntry> WeightEntries => Set<WeightEntry>();
    public DbSet<ActivityEntry> ActivityEntries => Set<ActivityEntry>();
    public DbSet<WellbeingEntry> WellbeingEntries => Set<WellbeingEntry>();
    public DbSet<WeeklyProgressReview> WeeklyReviews => Set<WeeklyProgressReview>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<LessonProgress> LessonProgress => Set<LessonProgress>();
    public DbSet<BodyMeasurement> BodyMeasurements => Set<BodyMeasurement>();
    public DbSet<HabitEntry> HabitEntries => Set<HabitEntry>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        var protector = dataProtection.CreateProtector(HealthDataPurpose);
        var encrypted = new ValueConverter<string, string>(v => protector.Protect(v), v => protector.Unprotect(v));
        var encryptedNullable = new ValueConverter<string?, string?>(v => v == null ? null : protector.Protect(v), v => v == null ? null : protector.Unprotect(v));
        var encryptedFlags = new ValueConverter<List<SafetyFlag>, string>(
            v => protector.Protect(JsonSerializer.Serialize(v, (JsonSerializerOptions?)null)),
            v => JsonSerializer.Deserialize<List<SafetyFlag>>(protector.Unprotect(v), (JsonSerializerOptions?)null) ?? new List<SafetyFlag>());
        var flagsComparer = new ValueComparer<List<SafetyFlag>>(
            (a, c) => a!.SequenceEqual(c!), v => v.Aggregate(0, (h, f) => HashCode.Combine(h, f)), v => v.ToList());

        b.Entity<UserAccount>(e =>
        {
            e.ToTable("accounts", "account");
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.PreferredLanguage).HasMaxLength(10);
            e.Property(x => x.MeasurementSystem).HasConversion<string>();
        });

        b.Entity<PasswordResetToken>(e =>
        {
            e.ToTable("password_resets", "account");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ConsentRecord>(e =>
        {
            e.ToTable("consents", "account");
            e.HasIndex(x => new { x.UserId, x.Type, x.CreatedAt });
            e.Property(x => x.Type).HasConversion<string>();
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AuditEvent>(e =>
        {
            e.ToTable("audit_events", "account");
            e.HasIndex(x => new { x.UserId, x.At });
        });

        b.Entity<UserProfile>(e =>
        {
            e.ToTable("profiles", "health");
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.PhysiologicalProfile).HasConversion<string>();
            e.Property(x => x.ActivityLevel).HasConversion<string>();
            e.Property(x => x.PrimaryGoal).HasConversion<string>();
            e.Property(x => x.MacroPreference).HasConversion<string>();
            e.Property(x => x.DietaryPattern).HasConversion<string>();
            e.Property(x => x.ExperienceLevel).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.FirstName).HasMaxLength(50);
            e.Property(x => x.ExerciseType).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.SafetyFlags).HasConversion(encryptedFlags, flagsComparer).HasColumnName("safety_flags_encrypted");
            e.HasMany(x => x.DietaryPreferences).WithOne().HasForeignKey(x => x.UserProfileId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Allergies).WithOne().HasForeignKey(x => x.UserProfileId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<DietaryPreference>(e => { e.ToTable("dietary_preferences", "health"); e.Property(x => x.Code).HasMaxLength(64); });
        b.Entity<Allergy>(e => { e.ToTable("allergies", "health"); e.Property(x => x.Allergen).HasMaxLength(64); });

        b.Entity<NutritionCalculationHistory>(e =>
        {
            e.ToTable("nutrition_calculation_history", "health");
            e.HasIndex(x => new { x.UserId, x.CalculatedAt });
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Trigger).HasConversion<string>();
            e.Property(x => x.SafetyStatus).HasConversion<string>();
            e.Property(x => x.InputsJson).HasConversion(encrypted);
            e.Property(x => x.ResultJson).HasConversion(encrypted);
        });

        b.Entity<NutritionTarget>(e =>
        {
            e.ToTable("nutrition_targets", "health");
            e.HasIndex(x => x.UserId).IsUnique().HasFilter("\"IsCurrent\"");
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<NutritionCalculationHistory>().WithMany().HasForeignKey(x => x.CalculationId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.SafetyStatus).HasConversion<string>();
        });

        b.Entity<FoodSource>(e =>
        {
            e.ToTable("food_sources", "nutrition");
            e.HasIndex(x => x.Code).IsUnique();
            e.HasData(
                new FoodSource
                {
                    Id = Data.FoodSources.UsdaId, Code = Data.FoodSources.UsdaCode, Name = Data.FoodSources.UsdaName, IsVerified = true,
                    Url = "https://fdc.nal.usda.gov/", Attribution = "U.S. Department of Agriculture, Agricultural Research Service. FoodData Central.",
                    CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
                },
                new FoodSource
                {
                    Id = Data.FoodSources.UserId, Code = Data.FoodSources.UserCode, Name = Data.FoodSources.UserName, IsVerified = false,
                    CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
                },
                new FoodSource
                {
                    Id = Data.FoodSources.CiqualId, Code = Data.FoodSources.CiqualCode, Name = Data.FoodSources.CiqualName, IsVerified = true,
                    Url = "https://ciqual.anses.fr/",
                    Attribution = "Anses. Table de composition nutritionnelle des aliments Ciqual 2025. doi:10.57745/RDMHWY. Licence Ouverte / Etalab 2.0.",
                    CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
                },
                new FoodSource
                {
                    Id = Data.FoodSources.TacoId, Code = Data.FoodSources.TacoCode, Name = Data.FoodSources.TacoName, IsVerified = true,
                    Url = "https://www.nepa.unicamp.br/taco/",
                    Attribution = "NEPA/UNICAMP. Tabela Brasileira de Composição de Alimentos (TACO), 4ª edição revisada e ampliada. Campinas, 2011.",
                    CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
                },
                new FoodSource
                {
                    Id = Data.FoodSources.OpenFoodFactsId, Code = Data.FoodSources.OpenFoodFactsCode, Name = Data.FoodSources.OpenFoodFactsName, IsVerified = false,
                    Url = "https://world.openfoodfacts.org/",
                    Attribution = "Open Food Facts contributors, Open Database License (ODbL). Community-entered label data, not verified.",
                    CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
                });
        });

        b.Entity<Food>(e =>
        {
            e.ToTable("foods", "nutrition");
            e.HasIndex(x => new { x.FoodSourceId, x.SourceFoodId }).IsUnique();
            e.HasIndex(x => x.Name);
            e.HasIndex(x => x.AlternateName);
            e.HasIndex(x => x.Brand);
            e.Property(x => x.AlternateName).HasMaxLength(300);
            e.HasIndex(x => x.Barcode);
            e.Property(x => x.Name).HasMaxLength(300);
            e.Property(x => x.Brand).HasMaxLength(200);
            e.Property(x => x.Barcode).HasMaxLength(32);
            e.Property(x => x.BaseUnit).HasConversion<string>();
            e.HasOne(x => x.Source).WithMany().HasForeignKey(x => x.FoodSourceId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Nutrients).WithOne().HasForeignKey(x => x.FoodId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Portions).WithOne().HasForeignKey(x => x.FoodId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<FoodNutrient>(e =>
        {
            e.ToTable("food_nutrients", "nutrition");
            e.HasIndex(x => new { x.FoodId, x.Nutrient }).IsUnique();
            e.Property(x => x.Nutrient).HasConversion<string>();
        });
        b.Entity<FoodPortion>(e =>
        {
            e.ToTable("food_portions", "nutrition");
            e.Property(x => x.Description).HasMaxLength(200);
        });

        b.Entity<MealPhoto>(e =>
        {
            e.ToTable("meal_photos", "health");
            e.HasIndex(x => x.ExpiresAt);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Meal>().WithMany().HasForeignKey(x => x.MealId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.ContentType).HasMaxLength(32);
            e.Property(x => x.StorageKey).HasMaxLength(64);
            e.Property(x => x.AnalysisJson).HasConversion(encryptedNullable);
        });

        b.Entity<MealSubmission>(e =>
        {
            e.ToTable("meal_submissions", "health");
            e.HasIndex(x => new { x.UserId, x.IdempotencyKey }).IsUnique();
            e.Property(x => x.IdempotencyKey).HasMaxLength(64);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Meal>().WithMany().HasForeignKey(x => x.MealId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Meal>(e =>
        {
            e.ToTable("meals", "health");
            e.HasIndex(x => new { x.UserId, x.Date, x.Type }).IsUnique();
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Type).HasConversion<string>();
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.MealId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<MealItem>(e =>
        {
            e.ToTable("meal_items", "health");
            e.Property(x => x.QuantityUnit).HasConversion<string>();
            e.Property(x => x.BaseUnit).HasConversion<string>();
            e.Property(x => x.EntryMethod).HasConversion<string>();
            e.Property(x => x.CookingMethod).HasConversion<string>();
            e.HasOne<Food>().WithMany().HasForeignKey(x => x.FoodId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<FavouriteMeal>(e =>
        {
            e.ToTable("favourite_meals", "health");
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.FavouriteMealId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<FavouriteMealItem>(e =>
        {
            e.ToTable("favourite_meal_items", "health");
            e.Property(x => x.FoodName).HasMaxLength(400);
            e.Property(x => x.QuantityUnit).HasConversion<string>();
            e.Property(x => x.BaseUnit).HasConversion<string>();
            e.Property(x => x.CookingMethod).HasConversion<string>();
            e.HasOne<Food>().WithMany().HasForeignKey(x => x.FoodId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<FastingPlan>(e =>
        {
            e.ToTable("fasting_plans", "health");
            e.HasIndex(x => x.UserId).IsUnique();
            e.Property(x => x.Protocol).HasConversion<string>();
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<FastingSession>(e =>
        {
            e.ToTable("fasting_sessions", "health");
            e.HasIndex(x => new { x.UserId, x.StartedAt });
            // At most one running fast per user.
            e.HasIndex(x => x.UserId).IsUnique().HasFilter("\"EndedAt\" IS NULL").HasDatabaseName("IX_fasting_sessions_one_active");
            e.Property(x => x.EndReason).HasConversion<string>();
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Membership>(e =>
        {
            e.ToTable("memberships", "account");
            e.HasIndex(x => x.UserId).IsUnique();
            e.Property(x => x.ProductId).HasMaxLength(200);
            e.Property(x => x.Store).HasMaxLength(40);
            e.Property(x => x.Environment).HasMaxLength(20);
            e.Property(x => x.Source).HasMaxLength(20);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MembershipEvent>(e =>
        {
            e.ToTable("membership_events", "account");
            e.HasKey(x => x.EventId);
            e.Property(x => x.EventId).HasMaxLength(100);
            e.Property(x => x.Type).HasMaxLength(60);
            e.Property(x => x.Environment).HasMaxLength(20);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AiInteraction>(e =>
        {
            e.ToTable("ai_interactions", "account");
            e.HasIndex(x => new { x.UserId, x.RequestId }).IsUnique();
            e.HasIndex(x => new { x.UserId, x.Status, x.Plan });
            e.HasIndex(x => new { x.NetworkHash, x.CreatedAt });
            e.Property(x => x.Feature).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Plan).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RequestId).HasMaxLength(64);
            e.Property(x => x.Fingerprint).HasMaxLength(64);
            e.Property(x => x.NetworkHash).HasMaxLength(64);
            e.Property(x => x.FailureCode).HasMaxLength(60);
            e.Property(x => x.ResponseJson).HasConversion(encryptedNullable);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DiaryDayStatus>(e =>
        {
            e.ToTable("diary_days", "health");
            e.HasIndex(x => new { x.UserId, x.Date }).IsUnique();
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<LessonProgress>(e =>
        {
            e.ToTable("lesson_progress", "learning");
            e.HasIndex(x => new { x.UserId, x.LessonId }).IsUnique();
            e.Property(x => x.LessonId).HasMaxLength(64);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<WeightEntry>(e =>
        {
            e.ToTable("weight_entries", "health");
            e.HasIndex(x => new { x.UserId, x.Date });
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ActivityEntry>(e =>
        {
            e.ToTable("activity_entries", "health");
            e.HasIndex(x => new { x.UserId, x.Date });
            e.Property(x => x.ActivityType).HasMaxLength(64);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<WellbeingEntry>(e =>
        {
            e.ToTable("wellbeing_entries", "health");
            e.HasIndex(x => new { x.UserId, x.Date });
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<BodyMeasurement>(e =>
        {
            e.ToTable("body_measurements", "health");
            e.HasIndex(x => new { x.UserId, x.Date }).IsUnique();
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<HabitEntry>(e =>
        {
            e.ToTable("habit_entries", "health");
            e.HasIndex(x => new { x.UserId, x.Date }).IsUnique();
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<WeeklyProgressReview>(e =>
        {
            e.ToTable("weekly_progress_reviews", "health");
            e.HasIndex(x => new { x.UserId, x.PeriodEnd });
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.Decision).HasConversion<string>();
            e.Property(x => x.ResultJson).HasConversion(encrypted);
        });

        // Ids are generated in code (UUIDv7). Telling EF they are never store-generated makes new
        // children added through navigations (e.g. items on an existing meal) INSERTs, not UPDATEs.
        foreach (var type in b.Model.GetEntityTypes().Where(t => typeof(Entity).IsAssignableFrom(t.ClrType)))
        {
            b.Entity(type.ClrType).Property(nameof(Entity.Id)).ValueGeneratedNever();
        }
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();
        foreach (var entry in ChangeTracker.Entries<IAuditable>())
        {
            if (entry.State == EntityState.Added)
            {
                // A caller may pre-set CreatedAt to keep the order of rows saved together (e.g. meal items).
                if (entry.Entity.CreatedAt == default) entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}
