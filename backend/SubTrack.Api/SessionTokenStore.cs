using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace SubTrack.Api;

internal enum RotationStatus { Invalid, Success, ReuseDetected }
internal sealed record SessionIssue(Guid SessionId, string RefreshToken, DateTimeOffset ExpiresAt);
internal sealed record RotationResult(RotationStatus Status, SessionIssue? Issue = null);

// The HTTP endpoints are deliberately not wired in the schema expansion PR.
// Every mutation of an existing session must serialize on the same session row.
internal sealed class SessionTokenStore(AppDbContext db, TimeProvider clock, IOptions<IdentityOptions>? identity = null)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    internal static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    internal static string? HashSecret(string? secret)
    {
        if (secret is null || secret.Length != 64 ||
            !secret.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F'))
            return null;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    }

    // A display-only, untrusted label; it must never participate in authorization.
    internal static string? NormalizeClientLabel(string? value)
    {
        var label = value?.Trim();
        return string.IsNullOrEmpty(label) || label.Length > 80 ||
            label.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not (' ' or '-' or '_' or '.' or '(' or ')' or '+'))
            ? null : label;
    }

    internal async Task<SessionIssue> StartAsync(string userId, string securityStamp, CancellationToken ct = default,
        string? clientLabel = null)
    {
        if (string.IsNullOrEmpty(securityStamp))
            throw new ArgumentException("A security stamp is required.", nameof(securityStamp));
        var now = clock.GetUtcNow();
        var session = new AuthSession
        {
            Id = Guid.NewGuid(), UserId = userId, SecurityStamp = securityStamp,
            CreatedAt = now, ExpiresAt = now + Lifetime, ClientLabel = NormalizeClientLabel(clientLabel)
        };
        var secret = NewSecret();
        db.AuthSessions.Add(session);
        db.SessionRefreshTokens.Add(NewRow(session.Id, secret, now));
        // A single SaveChanges is transactional for the two inserts.
        await db.SaveChangesAsync(ct);
        return new(session.Id, secret, session.ExpiresAt);
    }

    internal async Task<RotationResult> RotateAsync(string? secret, CancellationToken ct = default)
    {
        var hash = HashSecret(secret);
        if (hash is null) return new(RotationStatus.Invalid);
        // Non-locking lookup only locates the session. Re-read token state under the session lock.
        var sessionId = await db.SessionRefreshTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash).Select(t => (Guid?)t.SessionId).SingleOrDefaultAsync(ct);
        if (sessionId is null) return new(RotationStatus.Invalid);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var session = await LockSessionAsync(sessionId.Value, ct);
        var now = clock.GetUtcNow();
        if (session is null || session.RevokedAt is not null || session.ExpiresAt <= now)
            return new(RotationStatus.Invalid);

        var account = await db.Users.AsNoTracking().Where(u => u.Id == session.UserId)
            .Select(u => new { u.SecurityStamp, u.EmailConfirmed }).SingleOrDefaultAsync(ct);
        if (account is null || account.SecurityStamp != session.SecurityStamp ||
            (identity?.Value.SignIn.RequireConfirmedEmail == true && !account.EmailConfirmed))
        {
            await SetRevokedAsync(session.Id, now, ct);
            await tx.CommitAsync(ct);
            return new(RotationStatus.Invalid);
        }

        var old = await db.SessionRefreshTokens.AsNoTracking()
            .SingleOrDefaultAsync(t => t.SessionId == session.Id && t.TokenHash == hash, ct);
        if (old is null) return new(RotationStatus.Invalid);
        if (old.UsedAt is not null)
        {
            // Keep used hashes until the absolute session expiration. A known replay
            // invalidates the entire family; never issue a replacement for it.
            await SetRevokedAsync(session.Id, now, ct);
            await tx.CommitAsync(ct);
            return new(RotationStatus.ReuseDetected);
        }

        var changed = await db.SessionRefreshTokens.Where(t => t.Id == old.Id && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
        if (changed != 1)
            throw new InvalidOperationException("Refresh token changed while session was locked.");

        var nextSecret = NewSecret();
        db.SessionRefreshTokens.Add(NewRow(session.Id, nextSecret, now));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        // No plaintext token is returned before commit.
        return new(RotationStatus.Success, new(session.Id, nextSecret, session.ExpiresAt));
    }

    internal async Task<bool> RevokeAsync(Guid sessionId, string userId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var session = await LockSessionAsync(sessionId, ct);
        if (session is null || session.UserId != userId) return false;
        if (session.RevokedAt is null) await SetRevokedAsync(sessionId, clock.GetUtcNow(), ct);
        await tx.CommitAsync(ct);
        return true;
    }

    internal async Task<bool> IsActiveAsync(Guid sessionId, string userId, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var requireConfirmed = identity?.Value.SignIn.RequireConfirmedEmail == true;
        return await (from session in db.AuthSessions.AsNoTracking()
                      join user in db.Users.AsNoTracking() on session.UserId equals user.Id
                      where session.Id == sessionId && session.UserId == userId &&
                            session.RevokedAt == null && session.ExpiresAt > now &&
                            session.SecurityStamp == user.SecurityStamp && (!requireConfirmed || user.EmailConfirmed)
                      select session.Id).AnyAsync(ct);
    }

    private async Task<AuthSession?> LockSessionAsync(Guid id, CancellationToken ct)
    {
        var rows = await db.AuthSessions.FromSqlInterpolated(
            $@"SELECT * FROM auth_sessions WHERE ""Id"" = {id} FOR UPDATE")
            .AsNoTracking().ToListAsync(ct);
        return rows.SingleOrDefault();
    }

    private Task<int> SetRevokedAsync(Guid id, DateTimeOffset now, CancellationToken ct) =>
        db.AuthSessions.Where(s => s.Id == id && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), ct);

    private static SessionRefreshToken NewRow(Guid sessionId, string secret, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(), SessionId = sessionId, TokenHash = HashSecret(secret)!, CreatedAt = now
    };
}
