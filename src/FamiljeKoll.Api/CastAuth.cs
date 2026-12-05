using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace FamiljeKoll.Api;

/// <summary>
/// Marks an endpoint as reachable with a cast token (the Nest Hub receiver). Everything else is denied for cast tokens.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class AllowCastAttribute : Attribute;

public record CastTokenResult(string Token, DateTimeOffset ExpiresAt);

public record CastTokenPayload(string Email, DateTimeOffset CastStartedAt, DateTimeOffset ExpiresAt);

/// <summary>
/// Issues and validates bearer tokens for the Cast receiver. A token lives 12 hours and can be refreshed,
/// but never beyond 7 days after the cast was started.
/// </summary>
public sealed class CastTokens(IDataProtectionProvider dataProtection, TimeProvider time)
{
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(12);
    public static readonly TimeSpan MaxCastLifetime = TimeSpan.FromDays(7);

    private readonly IDataProtector _protector = dataProtection.CreateProtector("FamiljeKoll.CastToken.v1");

    public CastTokenResult Issue(string email, DateTimeOffset? castStartedAt = null)
    {
        var now = time.GetUtcNow();
        var started = castStartedAt ?? now;
        var castEnds = started + MaxCastLifetime;
        var expires = now + TokenLifetime < castEnds ? now + TokenLifetime : castEnds;
        var json = JsonSerializer.Serialize(new CastTokenPayload(email, started, expires));
        return new CastTokenResult(_protector.Protect(json), expires);
    }

    public CastTokenPayload? Validate(string token)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<CastTokenPayload>(_protector.Unprotect(token));
            var now = time.GetUtcNow();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Email)) return null;
            if (now >= payload.ExpiresAt || now >= payload.CastStartedAt + MaxCastLifetime) return null;
            return payload;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }
}

public class CastAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    CastTokens tokens) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Cast";
    public const string ScopeClaim = "fk:scope";
    public const string ScopeValue = "cast";
    public const string CastStartedClaim = "fk:cast_started";

    public static bool HasBearer(HttpContext ctx) =>
        ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

    public static bool IsCastPrincipal(ClaimsPrincipal user) => user.HasClaim(ScopeClaim, ScopeValue);

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!HasBearer(Context)) return Task.FromResult(AuthenticateResult.NoResult());

        var token = Request.Headers.Authorization.ToString()["Bearer ".Length..].Trim();
        if (tokens.Validate(token) is not { } payload)
            return Task.FromResult(AuthenticateResult.Fail("Invalid or expired cast token."));

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Email, payload.Email),
            new Claim(ClaimTypes.Name, "Cast"),
            new Claim(ScopeClaim, ScopeValue),
            new Claim(CastStartedClaim, payload.CastStartedAt.ToString("O")),
        ], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
