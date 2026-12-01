using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Luma.Api.Application;
using Luma.Infrastructure.Ai;
using Luma.Infrastructure.Coach;
using Luma.Infrastructure.Photos;
using Luma.Nutrition.FoodLogging;
using Luma.Infrastructure.Data;
using Luma.Infrastructure.Foods;
using Luma.Nutrition;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// --- Options ------------------------------------------------------------------------
builder.Services.Configure<AuthOptions>(config.GetSection("Auth"));
builder.Services.Configure<UsdaOptions>(config.GetSection("Usda"));
builder.Services.Configure<AnthropicOptions>(config.GetSection("Anthropic"));
builder.Services.Configure<NutritionRuleSet>(config.GetSection("NutritionRules"));
builder.Services.Configure<WeeklyReviewRules>(config.GetSection("WeeklyReviewRules"));
builder.Services.Configure<FoodLoggingRules>(config.GetSection("FoodLogging"));
builder.Services.Configure<Luma.Nutrition.Membership.MembershipRules>(config.GetSection("MembershipRules"));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<Luma.Nutrition.Membership.MembershipRules>>().Value);
builder.Services.Configure<RevenueCatOptions>(config.GetSection("RevenueCat"));
builder.Services.Configure<MembershipOptions>(config.GetSection("Membership"));
builder.Services.Configure<Luma.Nutrition.Fasting.FastingRules>(config.GetSection("FastingRules"));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<Luma.Nutrition.Fasting.FastingRules>>().Value);
builder.Services.Configure<PhotoOptions>(config.GetSection("Photos"));
builder.Services.Configure<Luma.Infrastructure.Email.EmailOptions>(config.GetSection("Email"));
switch (config["Email:Mode"])
{
    case "File" when builder.Environment.IsDevelopment():
        builder.Services.AddSingleton<Luma.Infrastructure.Email.IEmailSender, Luma.Infrastructure.Email.FileEmailSender>();
        break;
    case "Smtp":
        builder.Services.AddSingleton<Luma.Infrastructure.Email.IEmailSender, Luma.Infrastructure.Email.SmtpEmailSender>();
        break;
    default:
        builder.Services.AddSingleton<Luma.Infrastructure.Email.IEmailSender, Luma.Infrastructure.Email.DisabledEmailSender>();
        break;
}
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<FoodLoggingRules>>().Value);
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<NutritionRuleSet>>().Value);
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<WeeklyReviewRules>>().Value);

// --- Calculation engine (pure, stateless) ---------------------------------------------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<INutritionCalculationService, NutritionCalculationService>();
builder.Services.AddSingleton<IWeeklyProgressReviewService, WeeklyProgressReviewService>();

// --- Persistence and encryption at rest ---------------------------------------------
// Hosted Postgres providers (Neon, Render) give a postgres:// URL; Npgsql needs key=value.
var connectionString = PostgresConnectionString.Normalize(config.GetConnectionString("Luma"));
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("Luma");
if (config["DataProtection:Store"] == "Postgres")
{
    // For hosts without a permanent disk: the key ring lives in the database, encrypted with a master key that is
    // only in the host's settings.
    var masterKey = DataProtectionMasterKey.From(config["DataProtection:MasterKey"] ?? "");
    builder.Services.AddSingleton(masterKey);
    builder.Services.Configure<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>(o =>
    {
        o.XmlRepository = new PostgresXmlRepository(connectionString!);
        o.XmlEncryptor = new MasterKeyXmlEncryptor(masterKey);
    });
}
else
{
    var keysPath = config["DataProtection:KeysPath"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".luma", "dp-keys");
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
}
builder.Services.AddDbContext<LumaDbContext>(o => o.UseNpgsql(connectionString));

// --- External services (server-side keys only) ----------------------------------------
// Food sources, in search order: Open Food Facts (packaged products, Europe/Brazil), then USDA as a fallback.
// Ciqual (France) and TACO (Brazil) are imported locally and always searched first.
builder.Services.Configure<OpenFoodFactsOptions>(config.GetSection("OpenFoodFacts"));
builder.Services.Configure<FoodDatasetOptions>(config.GetSection("FoodDatasets"));
builder.Services.AddHttpClient<OpenFoodFactsClient>(http => http.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddHttpClient<UsdaFoodDataCentralClient>((sp, http) =>
{
    http.BaseAddress = new Uri(sp.GetRequiredService<IOptions<UsdaOptions>>().Value.BaseUrl);
    http.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddTransient<IFoodDataProvider>(sp => sp.GetRequiredService<OpenFoodFactsClient>());
builder.Services.AddTransient<IFoodDataProvider>(sp => sp.GetRequiredService<UsdaFoodDataCentralClient>());
builder.Services.AddScoped<FoodDatasetImporter>();
builder.Services.AddScoped<OpenFoodFactsDatasetImporter>();
builder.Services.AddSingleton<ICoachModelClient, AnthropicCoachModelClient>();
builder.Services.AddSingleton<IMealUnderstandingService, AnthropicMealUnderstandingService>();
builder.Services.AddSingleton<IPhotoStore, EncryptedFilePhotoStore>();

// --- Application services -------------------------------------------------------------
builder.Services.AddScoped<IAuditLog, AuditLog>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<ConsentAppService>();
builder.Services.AddScoped<ProfileService>();
builder.Services.AddScoped<NutritionTargetService>();
builder.Services.AddScoped<WeeklyReviewService>();
builder.Services.AddScoped<FoodService>();
builder.Services.AddSingleton<ExternalFoodSearchMemory>();
builder.Services.AddScoped<MealService>();
builder.Services.AddScoped<QuickLoggingService>();
builder.Services.AddScoped<MealSuggestionService>();
builder.Services.AddScoped<TrackingService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<CoachService>();
builder.Services.AddScoped<PrivacyService>();
builder.Services.AddScoped<MealLoggingService>();
builder.Services.AddScoped<FastingService>();
builder.Services.AddScoped<MembershipService>();
builder.Services.AddScoped<AiUsageService>();
// Lesson content ships with the API and is validated once at start-up: invalid content stops the API, never a user.
builder.Services.AddSingleton(_ => Luma.Nutrition.Learning.AcademyCatalog.LoadEmbedded());
builder.Services.AddScoped<AcademyService>();
builder.Services.AddScoped<HabitsAndMeasurementsService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<GuideAndCompareService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<PhotoRetention>();
if (config.GetValue("Photos:RunRetentionWorker", true)) builder.Services.AddHostedService<PhotoRetentionWorker>();

// --- Authentication & authorization ---------------------------------------------------
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<AuthOptions>, TimeProvider>((o, auth, clock) =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = auth.Value.Issuer,
            ValidAudience = auth.Value.Audience,
            IssuerSigningKey = AuthService.SigningKey(auth.Value),
            NameClaimType = "sub",
            // Expiry is checked against the same clock that issued the token (the system clock in production), so
            // issuing and checking can never disagree.
            LifetimeValidator = (notBefore, expires, _, p) =>
            {
                var now = clock.GetUtcNow().UtcDateTime;
                return (notBefore is not { } nb || nb <= now + p.ClockSkew) && expires is { } exp && exp >= now - p.ClockSkew;
            },
        };
        o.Events = new JwtBearerEvents
        {
            // Tokens are stateless, so a deleted account's token would otherwise stay valid until it expires.
            OnTokenValidated = async ctx =>
            {
                var sub = ctx.Principal?.FindFirst("sub")?.Value;
                var db = ctx.HttpContext.RequestServices.GetRequiredService<LumaDbContext>();
                var account = Guid.TryParse(sub, out var userId)
                    ? await db.Accounts.AsNoTracking().Where(a => a.Id == userId).Select(a => new { a.PasswordChangedAt }).SingleOrDefaultAsync(ctx.HttpContext.RequestAborted)
                    : null;
                if (account is null)
                {
                    ctx.Fail("account_not_found");
                }
                else if (account.PasswordChangedAt is { } changed && ctx.SecurityToken is Microsoft.IdentityModel.JsonWebTokens.JsonWebToken jwt
                         && jwt.IssuedAt < changed.UtcDateTime.AddTicks(-(changed.UtcDateTime.Ticks % TimeSpan.TicksPerSecond)))
                {
                    ctx.Fail("password_changed"); // signed in before a password reset
                }
            },
        };
    });
builder.Services.AddScoped<IAuthorizationHandler, ConsentRequirementHandler>();
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(ConsentPolicies.HealthData, p => p.RequireAuthenticatedUser().AddRequirements(new ConsentRequirement(ConsentType.HealthDataProcessing)));

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:AuthPerMinute", 10), Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("ai", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.User.FindFirst("sub")?.Value ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:AiPerMinute", 10), Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("coach", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.User.FindFirst("sub")?.Value ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:CoachPerMinute", 10), Window = TimeSpan.FromMinutes(1) }));
});

// Behind a load balancer or reverse proxy the connection's IP is the proxy's. The client IP (used by the per-IP sign-in
// rate limit and the per-network free AI cap) is taken from X-Forwarded-For only when the request comes from a proxy
// listed here; anyone else's X-Forwarded-For is ignored. Loopback is trusted by default.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var proxy in config.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? []) o.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
    foreach (var network in config.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? []) o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
});

builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? []).AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

// Simulated Premium must never be reachable outside Development/Testing, whatever the configuration says.
if (app.Services.GetRequiredService<IOptions<MembershipOptions>>().Value.AllowTestActivation && !MembershipService.IsTestActivationEnvironment(app.Environment))
{
    throw new InvalidOperationException($"Membership:AllowTestActivation must be false in the {app.Environment.EnvironmentName} environment.");
}

app.UseForwardedHeaders();

app.UseExceptionHandler(errorApp => errorApp.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, code) = ex switch
    {
        ApiException api => (api.Status, api.Code),
        UnauthorizedAccessException => (401, "unauthorized"),
        _ => (500, "server_error"),
    };
    ctx.Response.StatusCode = status;
    var extensions = new Dictionary<string, object?> { ["code"] = code };
    if (ex is ApiException { Extensions: var extra }) foreach (var (k, v) in extra) extensions[k] = v;
    await Results.Problem(statusCode: status, title: code, detail: ex is ApiException ? ex.Message : null, extensions: extensions).ExecuteAsync(ctx);
}));

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else if (!app.Environment.IsEnvironment("Testing"))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

if (config.GetValue("Database:MigrateOnStartup", app.Environment.IsDevelopment()))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<LumaDbContext>().Database.Migrate();
}

if (config.GetValue("FoodDatasets:ImportOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<FoodDatasetImporter>().ImportAllAsync(app.Environment.ContentRootPath, CancellationToken.None);

    // Packaged products (tens of thousands of rows) load in the background so the API starts answering at once.
    var datasetDir = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath,
        app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<FoodDatasetOptions>>().Value.Path));
    var productsFile = Path.Combine(datasetDir, OpenFoodFactsDatasetImporter.FileName);
    if (File.Exists(productsFile))
    {
        _ = Task.Run(async () =>
        {
            try
            {
                using var importScope = app.Services.CreateScope();
                await importScope.ServiceProvider.GetRequiredService<OpenFoodFactsDatasetImporter>().ImportAsync(productsFile, app.Lifetime.ApplicationStopping);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                app.Logger.LogError(ex, "Importing Open Food Facts products failed; brand searches use the online API meanwhile.");
            }
        });
    }
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

public partial class Program;
