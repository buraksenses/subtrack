using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace SubTrack.Api;

internal sealed record SessionTokenResponse(string TokenType, string AccessToken, long ExpiresIn, string RefreshToken);

internal sealed class SessionAccessTokens(IDataProtectionProvider protection, TimeProvider clock)
{
    internal const string SessionClaim = "subviora:session_id";
    private readonly TicketDataFormat format = new(protection.CreateProtector("Subviora.SessionAccess.v1"));
    internal static readonly TimeSpan AccessLifetime = TimeSpan.FromMinutes(15);

    internal SessionTokenResponse Issue(ClaimsPrincipal principal, SessionIssue session)
    {
        var now = clock.GetUtcNow();
        var expiry = now + AccessLifetime < session.ExpiresAt ? now + AccessLifetime : session.ExpiresAt;
        var identity = new ClaimsIdentity(principal.Claims.Where(c => c.Type != SessionClaim),
            IdentityConstants.BearerScheme);
        identity.AddClaim(new Claim(SessionClaim, session.SessionId.ToString("D")));
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity),
            new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = expiry },
            IdentityConstants.BearerScheme);
        return new("Bearer", format.Protect(ticket), Math.Max(0, (long)(expiry - now).TotalSeconds), session.RefreshToken);
    }

    internal AuthenticationTicket? Read(string token)
    {
        var ticket = format.Unprotect(token);
        return ticket?.Properties.ExpiresUtc is { } expiry && expiry > clock.GetUtcNow()
            && ticket.AuthenticationScheme == IdentityConstants.BearerScheme ? ticket : null;
    }

    internal static bool TryIdentity(ClaimsPrincipal principal, out Guid sessionId, out string userId)
    {
        sessionId = Guid.Empty;
        userId = principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
        return userId.Length > 0 && principal.FindAll(SessionClaim).Count() == 1 &&
            Guid.TryParse(principal.FindFirstValue(SessionClaim), out sessionId);
    }

    internal static void NoStore(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
    }
}

// Identity's native login endpoint still verifies passwords, applies lockout, and
// calls SignInAsync. Only the token issuance and authentication handler change.
internal sealed class SessionBearerHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, SessionTokenStore store,
    SessionAccessTokens tokens, IOptions<IdentityOptions> identityOptions)
    : SignInAuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization;
        if (header.Count == 0) return AuthenticateResult.NoResult();
        if (header.Count != 1) return AuthenticateResult.Fail("Invalid authorization header.");
        var value = header.ToString();
        if (!value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();
        var raw = value[7..].Trim();
        var ticket = tokens.Read(raw);
        if (ticket is null || !SessionAccessTokens.TryIdentity(ticket.Principal, out var id, out var userId) ||
            !await store.IsActiveAsync(id, userId, Context.RequestAborted))
            return AuthenticateResult.Fail("Invalid or inactive session.");
        return AuthenticateResult.Success(ticket);
    }

    protected override async Task HandleSignInAsync(ClaimsPrincipal user, AuthenticationProperties? properties)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var stamp = user.FindFirstValue(identityOptions.Value.ClaimsIdentity.SecurityStampClaimType);
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(stamp))
            throw new InvalidOperationException("Identity principal is missing required claims.");
        var labels = Request.Headers["X-Subviora-Device"];
        var session = await store.StartAsync(userId, stamp, Context.RequestAborted,
            labels.Count == 1 ? labels[0] : null);
        SessionAccessTokens.NoStore(Response);
        await Response.WriteAsJsonAsync(tokens.Issue(user, session), Context.RequestAborted);
    }

    protected override async Task HandleSignOutAsync(AuthenticationProperties? properties)
    {
        if (SessionAccessTokens.TryIdentity(Context.User, out var id, out var userId))
            await store.RevokeAsync(id, userId, Context.RequestAborted);
    }
}
