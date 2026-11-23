using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Luma.Api.IntegrationTests;

/// <summary>
/// Guards against a new endpoint shipping without [Authorize]: every route must require sign-in, except the short list
/// of endpoints that are public on purpose (sign-up/sign-in/password reset, the store webhook with its own shared
/// secret, the health check and the development-only OpenAPI document).
/// </summary>
[Collection(ApiCollection.Name)]
public class AuthorizationCoverageTests(LumaApiFactory api)
{
    private static readonly string[] PublicOnPurpose =
    [
        "api/auth/register", "api/auth/login", "api/auth/forgot-password", "api/auth/reset-password",
        "api/webhooks/revenuecat", "health", "openapi/{documentName}.json",
    ];

    private IReadOnlyList<RouteEndpoint> Endpoints()
    {
        using var _ = api.CreateClient(); // starts the host
        return api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
    }

    [Fact]
    public void EveryEndpoint_RequiresSignIn_UnlessPublicOnPurpose()
    {
        var unprotected = Endpoints()
            .Where(e => e.Metadata.GetMetadata<IAuthorizeData>() is null || e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => e.RoutePattern.RawText?.TrimStart('/') ?? "")
            .Where(route => !PublicOnPurpose.Contains(route))
            .Distinct()
            .ToList();
        Assert.Empty(unprotected);
    }

    [Fact]
    public async Task EveryProtectedEndpoint_AnswersAnonymousCallers_With401()
    {
        var anonymous = api.CreateClient();
        var failures = new List<string>();
        foreach (var e in Endpoints().Where(e => e.Metadata.GetMetadata<IAuthorizeData>() is not null && e.Metadata.GetMetadata<IAllowAnonymous>() is null))
        {
            var path = "/" + System.Text.RegularExpressions.Regex.Replace(e.RoutePattern.RawText!.TrimStart('/'), @"\{(\w+)(:[^}]*)?\}",
                m => m.Groups[2].Value.Contains("guid") ? Guid.NewGuid().ToString() : m.Groups[1].Value == "date" ? "2026-11-11" : "x");
            foreach (var method in e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                var status = (await anonymous.SendAsync(request)).StatusCode;
                if (status != HttpStatusCode.Unauthorized) failures.Add($"{method} {path} → {(int)status}");
            }
        }
        Assert.Empty(failures);
    }
}
