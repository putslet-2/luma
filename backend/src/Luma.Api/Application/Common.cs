using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Luma.Infrastructure.Data;
using Luma.Nutrition;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options)!;
}

public static class UserContext
{
    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub")
            ?? throw new UnauthorizedAccessException());

    /// <summary>"pt-BR" if the request asks for Portuguese (query ?lang= or Accept-Language), else "en".</summary>
    public static string Language(this HttpRequest request, string? fallback = null)
    {
        var lang = request.Query["lang"].FirstOrDefault()
                   ?? request.Headers.AcceptLanguage.FirstOrDefault()?.Split(',').FirstOrDefault()
                   ?? fallback;
        return ExplanationText.IsPortuguese(lang) ? "pt-BR" : "en";
    }
}

/// <param name="extensions">Extra machine-readable fields added to the problem response (e.g. quota numbers).</param>
public sealed class ApiException(int status, string code, string? detail = null, IReadOnlyDictionary<string, object?>? extensions = null)
    : Exception(detail ?? code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyDictionary<string, object?> Extensions { get; } = extensions ?? new Dictionary<string, object?>();
}

public interface IAuditLog
{
    void Record(Guid userId, string action, string? entityType = null, Guid? entityId = null);
}

/// <summary>Adds audit rows to the current unit of work; they are saved with the change they describe.</summary>
public sealed class AuditLog(LumaDbContext db, TimeProvider clock) : IAuditLog
{
    public void Record(Guid userId, string action, string? entityType = null, Guid? entityId = null) =>
        db.AuditEvents.Add(new AuditEvent { UserId = userId, Action = action, EntityType = entityType, EntityId = entityId, At = clock.GetUtcNow() });
}

public static class ConsentPolicies
{
    public const string HealthData = "HealthDataConsent";
    /// <summary>Bump when the privacy policy or consent text changes materially: everyone is asked to consent again.</summary>
    public const string CurrentPolicyVersion = "2026-11";
}

public sealed record ConsentRequirement(ConsentType Type) : IAuthorizationRequirement;

/// <summary>Health endpoints require the user's current, explicit consent to health-data processing.</summary>
public sealed class ConsentRequirementHandler(LumaDbContext db) : AuthorizationHandler<ConsentRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ConsentRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return;
        if (await ConsentService.HasConsentAsync(db, context.User.UserId(), requirement.Type))
        {
            context.Succeed(requirement);
        }
    }
}

public static class ConsentService
{
    /// <summary>The latest answer is "granted" and was given to the current privacy policy version.</summary>
    public static async Task<bool> HasConsentAsync(LumaDbContext db, Guid userId, ConsentType type) =>
        await db.Consents.Where(c => c.UserId == userId && c.Type == type)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Select(c => new { c.Granted, c.PolicyVersion }).FirstOrDefaultAsync() is { Granted: true } latest
        && latest.PolicyVersion == ConsentPolicies.CurrentPolicyVersion;
}
