using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.Data;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace SubTrack.Api;

internal sealed record SessionRefreshRequest(string? RefreshToken);

internal static class SessionAuthEndpoints
{
    internal static IServiceCollection AddSessionAuth(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<SessionTokenStore>();
        services.AddSingleton<SessionAccessTokens>();
        services.AddAuthentication(IdentityConstants.BearerScheme)
            .AddScheme<AuthenticationSchemeOptions, SessionBearerHandler>(IdentityConstants.BearerScheme, _ => { });
        return services;
    }

    internal static void MapSessionAuth(this RouteGroupBuilder group)
    {
        // Keep Identity's register, login, and account-management endpoints. The
        // framework refresh endpoint must never be reachable, even with old tokens.
        var identity = group.MapGroup("");
        identity.AddEndpointFilter(async (context, next) =>
        {
            foreach (var argument in context.Arguments)
            {
                if (argument is RegisterRequest registration && !RequestInputPolicy.ValidEmailInput(registration.Email) ||
                    argument is LoginRequest login && !RequestInputPolicy.ValidEmailInput(login.Email))
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["email"] = ["Email must contain 1–256 characters and no control characters."]
                    });
            }
            return await next(context);
        });
        identity.MapIdentityApi<IdentityUser>().Add(endpoint =>
        {
            if (endpoint is RouteEndpointBuilder route &&
                route.RoutePattern.RawText?.Trim('/').Split('/').Last() == "refresh")
                endpoint.Metadata.Add(new SuppressMatchingMetadata());
        });
        group.MapPost("/refresh", RefreshAsync);
        group.MapPost("/logout", LogoutAsync).RequireAuthorization();
        group.MapPost("/logout-all", LogoutAllAsync).RequireAuthorization();
        group.MapGet("/sessions", ListAsync).RequireAuthorization();
        group.MapDelete("/sessions/{id:guid}", RevokeAsync).RequireAuthorization();
    }

    private static async Task<IResult> RefreshAsync(SessionRefreshRequest request, SessionTokenStore store,
        SessionAccessTokens tokens, AppDbContext db, SignInManager<IdentityUser> signIn, HttpContext http, CancellationToken ct)
    {
        SessionAccessTokens.NoStore(http.Response);
        var result = await store.RotateAsync(request.RefreshToken, ct);
        if (result.Status != RotationStatus.Success || result.Issue is not { } issue)
        {
            if (result.Status == RotationStatus.ReuseDetected)
                http.RequestServices.GetRequiredService<ILogger<SessionBearerHandler>>()
                    .LogWarning("Refresh token reuse detected; affected session revoked.");
            return Results.Unauthorized();
        }

        var userId = await db.AuthSessions.AsNoTracking().Where(s => s.Id == issue.SessionId)
            .Select(s => s.UserId).SingleOrDefaultAsync(ct);
        if (userId is null || !await store.IsActiveAsync(issue.SessionId, userId, ct))
            return Results.Unauthorized();
        var user = await signIn.UserManager.FindByIdAsync(userId);
        if (user is null) return Results.Unauthorized();
        return Results.Ok(tokens.Issue(await signIn.CreateUserPrincipalAsync(user), issue));
    }

    private static async Task<IResult> LogoutAsync(ClaimsPrincipal user, SessionTokenStore store, CancellationToken ct)
    {
        if (!SessionAccessTokens.TryIdentity(user, out var id, out var userId)) return Results.Unauthorized();
        await store.RevokeAsync(id, userId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> LogoutAllAsync(ClaimsPrincipal principal, UserManager<IdentityUser> users)
    {
        // Updating the security stamp invalidates all sessions created under the
        // old stamp, including any concurrent refresh or pending token issuance.
        var user = await users.GetUserAsync(principal);
        if (user is null) return Results.Unauthorized();
        var result = await users.UpdateSecurityStampAsync(user);
        return result.Succeeded ? Results.NoContent() : Results.Conflict();
    }

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, AppDbContext db,
        TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        SessionAccessTokens.NoStore(http.Response);
        if (!SessionAccessTokens.TryIdentity(user, out var current, out var userId)) return Results.Unauthorized();
        var now = clock.GetUtcNow();
        var sessions = await (from s in db.AuthSessions.AsNoTracking()
                              join u in db.Users.AsNoTracking() on s.UserId equals u.Id
                              where s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now &&
                                    s.SecurityStamp == u.SecurityStamp
                              orderby s.CreatedAt descending
                              select new SessionSummary(s.Id, s.CreatedAt, s.ExpiresAt, s.Id == current, s.ClientLabel,
                                  db.SessionRefreshTokens.Where(t => t.SessionId == s.Id && t.UsedAt == null)
                                      .Select(t => (DateTimeOffset?)t.CreatedAt).FirstOrDefault() ?? s.CreatedAt))
            .ToListAsync(ct);
        return Results.Ok(sessions);
    }

    private static async Task<IResult> RevokeAsync(Guid id, ClaimsPrincipal user, SessionTokenStore store, CancellationToken ct)
    {
        if (!SessionAccessTokens.TryIdentity(user, out _, out var userId)) return Results.Unauthorized();
        return await store.RevokeAsync(id, userId, ct) ? Results.NoContent() : Results.NotFound();
    }
}
