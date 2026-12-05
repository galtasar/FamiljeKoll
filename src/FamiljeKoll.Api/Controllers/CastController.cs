using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FamiljeKoll.Api.Controllers;

[ApiController]
[Route("api/cast")]
[Authorize(Policy = AuthSetup.FamilyPolicy)]
public class CastController(CastTokens tokens) : ControllerBase
{
    // Logged-in sender (cookie) hands a token to the Nest Hub. Cast tokens cannot mint new casts.
    [HttpPost("token")]
    public IActionResult Issue() =>
        AuthSetup.EmailOf(User) is { } email ? Ok(tokens.Issue(email)) : Forbid();

    // The receiver renews its token; the original cast start is kept so the 7-day limit holds.
    // (With local dev auth disabled the caller is not a cast principal and simply gets a fresh token.)
    [HttpPost("token/refresh"), AllowCast]
    public IActionResult Refresh()
    {
        if (AuthSetup.EmailOf(User) is not { } email) return Forbid();
        DateTimeOffset? started = null;
        if (CastAuthHandler.IsCastPrincipal(User))
        {
            if (!DateTimeOffset.TryParse(User.FindFirst(CastAuthHandler.CastStartedClaim)?.Value, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var s)) return Forbid();
            started = s;
        }
        return Ok(tokens.Issue(email, started));
    }
}
