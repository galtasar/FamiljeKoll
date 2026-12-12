using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.MicrosoftAccount;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

namespace FamiljeKoll.Api;

public static class AuthSetup
{
    public const string FamilyPolicy = "FamilyMember";
    private const string SelectorScheme = "Family";
    private static readonly string[] Providers = ["Google", "Microsoft"];

    public static bool IsAuthDisabled(IConfiguration config, IHostEnvironment env) =>
        env.IsDevelopment() && config.GetValue<bool>("Authentication:DisableAuth");

    /// <summary>DataProtection:KeyDirectory if set, otherwise a "keys" folder next to the SQLite file.</summary>
    public static string? KeyDirectory(IConfiguration config, IHostEnvironment env)
    {
        if (config["DataProtection:KeyDirectory"] is { Length: > 0 } configured) return configured;
        var file = new SqliteConnectionStringBuilder(config.GetConnectionString("DefaultConnection") ?? "").DataSource;
        if (file.Length == 0 || file == ":memory:")
            file = env.IsDevelopment()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FamiljeKoll", "familjekoll.db")
                : "";
        return file.Length == 0 ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, "keys");
    }

    public static void AddFamilyAuth(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        // Without persisted keys every restart/deploy invalidates all login cookies and Cast tokens.
        var keyDir = KeyDirectory(config, builder.Environment);
        var dataProtection = builder.Services.AddDataProtection().SetApplicationName("FamiljeKoll");
        if (keyDir is not null) dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyDir));
        builder.Services.AddSingleton<CastTokens>();

        if (IsAuthDisabled(config, builder.Environment))
        {
            builder.Services.AddAuthentication(DisabledAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, DisabledAuthHandler>(DisabledAuthHandler.SchemeName, _ => { });
            builder.Services.AddAuthorization(o => o.AddPolicy(FamilyPolicy, p => p.RequireAssertion(_ => true)));
            return;
        }

        var auth = builder.Services.AddAuthentication(o =>
        {
            o.DefaultScheme = SelectorScheme;
            o.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            o.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        }).AddPolicyScheme(SelectorScheme, SelectorScheme, o =>
        {
            // The Cast receiver sends a bearer token; the regular app uses the cookie.
            o.ForwardDefaultSelector = ctx => CastAuthHandler.HasBearer(ctx)
                ? CastAuthHandler.SchemeName
                : CookieAuthenticationDefaults.AuthenticationScheme;
        }).AddScheme<AuthenticationSchemeOptions, CastAuthHandler>(CastAuthHandler.SchemeName, _ => { })
        .AddCookie(o =>
        {
            o.Cookie.Name = "familjekoll.auth";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.ExpireTimeSpan = TimeSpan.FromDays(30);
            o.SlidingExpiration = true;
            o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        });

        if (config["Authentication:Google:ClientId"] is { Length: > 0 })
            auth.AddGoogle(o =>
            {
                o.ClientId = config["Authentication:Google:ClientId"]!;
                o.ClientSecret = config["Authentication:Google:ClientSecret"] ?? "";
            });

        if (config["Authentication:Microsoft:ClientId"] is { Length: > 0 })
            auth.AddMicrosoftAccount(o =>
            {
                o.ClientId = config["Authentication:Microsoft:ClientId"]!;
                o.ClientSecret = config["Authentication:Microsoft:ClientSecret"] ?? "";
            });

        builder.Services.AddSingleton<IAuthorizationHandler, FamilyHandler>();
        builder.Services.AddAuthorization(o => o.AddPolicy(FamilyPolicy, p => p
            .RequireAuthenticatedUser()
            .AddRequirements(new FamilyRequirement())));
    }

    public static HashSet<string> LoadAllowed(IConfiguration config) =>
        (config.GetSection("Authorization:AllowedEmails").Get<string[]>() ?? [])
            .Select(e => e.Trim().ToLowerInvariant()).Where(e => e.Length > 0).ToHashSet();

    public static bool IsAllowed(ClaimsPrincipal user, ISet<string> allowed) =>
        EmailOf(user) is { } email && allowed.Contains(email.ToLowerInvariant());

    public static string? EmailOf(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Email);

    public static void MapAuthEndpoints(this WebApplication app)
    {
        var config = app.Configuration;
        var disabled = IsAuthDisabled(config, app.Environment);

        // Anonymous: tells the frontend which login buttons to show.
        app.MapGet("/api/public-config", () => Results.Ok(new
        {
            providers = disabled ? Array.Empty<string>() : Providers.Where(p => config[$"Authentication:{p}:ClientId"] is { Length: > 0 }).ToArray(),
            authDisabled = disabled,
            castAppId = config["Cast:ApplicationId"] is { Length: > 0 } id ? id : null
        })).AllowAnonymous();

        app.MapGet("/api/me", (ClaimsPrincipal user, IConfiguration cfg) => Results.Ok(new
        {
            email = disabled ? "dev@localhost" : EmailOf(user),
            name = user.Identity?.Name ?? "Dev",
            allowed = disabled || IsAllowed(user, LoadAllowed(cfg))
        })).RequireAuthorization();

        if (disabled) return;

        app.MapGet("/auth/login/{provider}", (string provider, string? returnUrl) =>
        {
            var scheme = provider.ToLowerInvariant() switch
            {
                "google" => GoogleDefaults.AuthenticationScheme,
                "microsoft" => MicrosoftAccountDefaults.AuthenticationScheme,
                _ => null
            };
            if (scheme is null || config[$"Authentication:{(scheme == GoogleDefaults.AuthenticationScheme ? "Google" : "Microsoft")}:ClientId"] is not { Length: > 0 })
                return Results.NotFound();
            // Only local redirects, to avoid open redirects.
            var target = returnUrl is { Length: > 0 } && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") ? returnUrl : "/";
            return Results.Challenge(new AuthenticationProperties { RedirectUri = target, IsPersistent = true }, [scheme]);
        }).AllowAnonymous();

        app.MapPost("/auth/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).RequireAuthorization();
    }
}

public class FamilyRequirement : IAuthorizationRequirement;

public class FamilyHandler(IConfiguration config) : AuthorizationHandler<FamilyRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, FamilyRequirement requirement)
    {
        // Cast tokens are denied by default; only endpoints marked [AllowCast] accept them.
        if (CastAuthHandler.IsCastPrincipal(context.User)
            && (context.Resource as HttpContext)?.GetEndpoint()?.Metadata.GetMetadata<AllowCastAttribute>() is null)
            return Task.CompletedTask;

        if (AuthSetup.IsAllowed(context.User, AuthSetup.LoadAllowed(config))
            || (CastAuthHandler.IsCastPrincipal(context.User) && CastDevices.IsKnownDevice(config, AuthSetup.EmailOf(context.User))))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

// Local development only (Authentication:DisableAuth=true in Development).
public class DisabledAuthHandler(
    Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
    Microsoft.Extensions.Logging.ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevNoAuth";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "Dev"), new Claim(ClaimTypes.Email, "dev@localhost")], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
