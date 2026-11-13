using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class PasswordResetApiTests(LumaApiFactory api)
{
    private const string OldPassword = "correct-horse-battery";
    private const string NewPassword = "new-purple-staple-42";

    private async Task<(string Email, string AccessToken)> Register(string language = "en")
    {
        var email = $"reset-{Guid.NewGuid():N}@example.test";
        var res = await api.CreateClient().PostAsJsonAsync("/api/auth/register", new { email, password = OldPassword, preferredLanguage = language }, Json);
        res.EnsureSuccessStatusCode();
        return (email, (await res.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("accessToken").GetString()!);
    }

    private Task<HttpResponseMessage> Forgot(string email) =>
        api.CreateClient().PostAsJsonAsync("/api/auth/forgot-password", new { email }, Json);

    private Task<HttpResponseMessage> Reset(string token, string password = NewPassword) =>
        api.CreateClient().PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword = password }, Json);

    private Task<HttpResponseMessage> Login(string email, string password) =>
        api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password }, Json);

    private static string TokenFrom(string body) => Regex.Match(body, @"\?reset=([A-Za-z0-9_-]+)").Groups[1].Value;

    private string LatestToken(string email) => TokenFrom(api.Email.To(email)[^1].Body);

    private static async Task<string?> Code(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>(Json)).TryGetProperty("code", out var c) ? c.GetString() : null;

    [Fact]
    public async Task ForgotThenReset_ChangesPassword_AndSignsIn()
    {
        var (email, _) = await Register();
        Assert.Equal(HttpStatusCode.Accepted, (await Forgot(email.ToUpperInvariant())).StatusCode);

        var mail = Assert.Single(api.Email.To(email));
        Assert.Equal("Reset your Luma password", mail.Subject);
        var token = TokenFrom(mail.Body);
        Assert.StartsWith("http://127.0.0.1:8081/?reset=", Regex.Match(mail.Body, @"http\S+").Value);
        Assert.Contains(token, mail.Body.Split('\n').Select(l => l.Trim())); // the code on its own line, for phones

        var reset = await Reset(token);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        var signedIn = api.CreateClient();
        signedIn.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await reset.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/api/membership")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Login(email, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(email, OldPassword)).StatusCode);
    }

    [Fact]
    public async Task OnlyAHashOfTheToken_IsStored()
    {
        var (email, _) = await Register();
        await Forgot(email);
        var token = LatestToken(email);
        await using var db = api.CreateDbContext();
        var hashes = await db.PasswordResets.Select(t => t.TokenHash).ToListAsync();
        Assert.DoesNotContain(token, hashes);
        Assert.Contains(Application.AuthService.HashToken(token), hashes);
    }

    [Fact]
    public async Task UnknownEmail_LooksTheSame_AndSendsNothing()
    {
        var email = $"nobody-{Guid.NewGuid():N}@example.test";
        var res = await Forgot(email);
        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        Assert.Empty(await res.Content.ReadAsStringAsync());
        Assert.Empty(api.Email.To(email));
    }

    [Fact]
    public async Task Link_WorksOnlyOnce()
    {
        var (email, _) = await Register();
        await Forgot(email);
        var token = LatestToken(email);
        Assert.Equal(HttpStatusCode.OK, (await Reset(token)).StatusCode);
        var again = await Reset(token, "another-password-123");
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("reset_link_invalid", await Code(again));
        Assert.Equal(HttpStatusCode.OK, (await Login(email, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Link_ExpiresAfter30Minutes()
    {
        var (email, _) = await Register();
        await Forgot(email);
        var token = LatestToken(email);
        var start = api.Clock.Now;
        try
        {
            api.Clock.Now = start.AddMinutes(31);
            var res = await Reset(token);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            Assert.Equal("reset_link_invalid", await Code(res));
        }
        finally
        {
            api.Clock.Now = start;
        }
    }

    [Fact]
    public async Task NewLink_ReplacesTheOldOne()
    {
        var (email, _) = await Register();
        await Forgot(email);
        var first = LatestToken(email);
        await Forgot(email);
        var second = LatestToken(email);
        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reset(first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Reset(second)).StatusCode);
    }

    [Fact]
    public async Task AtMostThreeEmailsPerHour()
    {
        var (email, _) = await Register();
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Accepted, (await Forgot(email)).StatusCode);
        Assert.Equal(3, api.Email.To(email).Count);
    }

    [Fact]
    public async Task Reset_SignsOutOtherDevices()
    {
        var (email, oldToken) = await Register();
        var oldDevice = api.CreateClient();
        oldDevice.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldToken);
        Assert.Equal(HttpStatusCode.OK, (await oldDevice.GetAsync("/api/membership")).StatusCode);

        await Forgot(email);
        var start = api.Clock.Now;
        try
        {
            api.Clock.Now = start.AddMinutes(5); // the reset happens after the old sign-in
            Assert.Equal(HttpStatusCode.OK, (await Reset(LatestToken(email))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await oldDevice.GetAsync("/api/membership")).StatusCode);

            var fresh = await Login(email, NewPassword);
            var newDevice = api.CreateClient();
            newDevice.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                (await fresh.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("accessToken").GetString());
            Assert.Equal(HttpStatusCode.OK, (await newDevice.GetAsync("/api/membership")).StatusCode);
        }
        finally
        {
            api.Clock.Now = start;
        }
    }

    [Theory]
    [InlineData("short")]
    [InlineData("")]
    public async Task NewPassword_MustBeAtLeast10Characters(string password)
    {
        var (email, _) = await Register();
        await Forgot(email);
        var token = LatestToken(email);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reset(token, password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Reset(token)).StatusCode); // a rejected password doesn't use up the link
    }

    [Fact]
    public async Task MadeUpToken_IsRejected()
    {
        var res = await Reset("this-is-not-a-real-reset-token-at-all");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("reset_link_invalid", await Code(res));
    }

    [Fact]
    public async Task Email_IsInTheAccountsLanguage()
    {
        var (email, _) = await Register("pt-BR");
        await Forgot(email);
        var mail = Assert.Single(api.Email.To(email));
        Assert.Equal("Redefina sua senha da Luma", mail.Subject);
        Assert.Contains("Esqueci minha senha", mail.Body);
    }

    [Fact]
    public async Task EmailFailure_StillAnswers202()
    {
        var (email, _) = await Register();
        api.Email.Fail = true;
        try
        {
            Assert.Equal(HttpStatusCode.Accepted, (await Forgot(email)).StatusCode);
        }
        finally
        {
            api.Email.Fail = false;
        }
    }

    [Fact]
    public async Task DeletingTheAccount_RemovesResetLinks()
    {
        var (email, token) = await Register();
        await Forgot(email);
        var c = api.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await LumaApiFactory.DeleteAccountAsync(c, OldPassword)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await Reset(LatestToken(email))).StatusCode);
    }
}
