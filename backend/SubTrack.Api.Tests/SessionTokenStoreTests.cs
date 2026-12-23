using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using SubTrack.Api;
using Xunit;

namespace SubTrack.Api.Tests;

public sealed class SessionTokenStoreTests
{
    private const string DbVariable = "SUBTRACK_SESSION_TEST_DB";
    public static bool HasDatabase => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DbVariable));
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);
    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static AppDbContext Open(params IInterceptor[] interceptors)
    {
        var connection = new NpgsqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(DbVariable) ?? throw new InvalidOperationException("Missing test database."));
        // Never migrate or mutate an application database from tests.
        if (connection.Database != "subtrack_session_tests" ||
            connection.Host is not ("localhost" or "127.0.0.1" or "::1"))
            throw new InvalidOperationException("Use only the dedicated local subtrack_session_tests database.");
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connection.ConnectionString).AddInterceptors(interceptors).Options);
    }

    private static SessionTokenStore Store(AppDbContext db, DateTimeOffset? now = null) =>
        new(db, new TestClock(now ?? Now));

    private static async Task<(string Id, string Stamp)> SeedAsync()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        var id = Guid.NewGuid().ToString();
        var stamp = Guid.NewGuid().ToString();
        db.Users.Add(new IdentityUser { Id = id, UserName = id, SecurityStamp = stamp });
        await db.SaveChangesAsync();
        return (id, stamp);
    }

    [Fact]
    public void ModelHasNoPendingMigrationChanges()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=subtrack_session_tests;Username=test;Password=test").Options);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public void SecretsAreRandomAndOnlyHashIsPersistedByStore()
    {
        var a = SessionTokenStore.NewSecret();
        var b = SessionTokenStore.NewSecret();
        Assert.Equal(64, a.Length);
        Assert.NotEqual(a, b);
        Assert.NotEqual(a, SessionTokenStore.HashSecret(a));
        Assert.Equal(SessionTokenStore.HashSecret(a), SessionTokenStore.HashSecret(a));
        Assert.Null(SessionTokenStore.HashSecret("invalid"));
    }

    [Fact(Skip = "Set SUBTRACK_SESSION_TEST_DB for real PostgreSQL tests.", SkipUnless = nameof(HasDatabase))]
    public async Task RotationAndReuseRevokeOnlyTheAffectedSession()
    {
        var (id, stamp) = await SeedAsync();
        SessionIssue first, other;
        await using (var db = Open())
        {
            first = await Store(db).StartAsync(id, stamp);
            other = await Store(db).StartAsync(id, stamp);
            var saved = await db.SessionRefreshTokens.AsNoTracking().SingleAsync(x => x.SessionId == first.SessionId);
            Assert.Equal(SessionTokenStore.HashSecret(first.RefreshToken), saved.TokenHash);
            Assert.NotEqual(first.RefreshToken, saved.TokenHash);
        }
        RotationResult rotated;
        await using (var db = Open())
            rotated = await Store(db).RotateAsync(first.RefreshToken);
        Assert.Equal(RotationStatus.Success, rotated.Status);
        Assert.Equal(first.SessionId, rotated.Issue!.SessionId);
        Assert.Equal(first.ExpiresAt, rotated.Issue.ExpiresAt);
        Assert.NotEqual(first.RefreshToken, rotated.Issue.RefreshToken);

        await using (var db = Open())
        {
            Assert.Equal(RotationStatus.ReuseDetected, (await Store(db).RotateAsync(first.RefreshToken)).Status);
            Assert.False(await Store(db).IsActiveAsync(first.SessionId, id));
            Assert.True(await Store(db).IsActiveAsync(other.SessionId, id));
            Assert.Equal(RotationStatus.Invalid, (await Store(db).RotateAsync(rotated.Issue.RefreshToken)).Status);
            Assert.Equal(RotationStatus.Success, (await Store(db).RotateAsync(other.RefreshToken)).Status);
        }
    }

    [Fact(Skip = "Set SUBTRACK_SESSION_TEST_DB for real PostgreSQL tests.", SkipUnless = nameof(HasDatabase))]
    public async Task TwoConcurrentContextsCannotBothRotateTheSameToken()
    {
        var (id, stamp) = await SeedAsync();
        SessionIssue issue;
        await using (var db = Open()) issue = await Store(db).StartAsync(id, stamp);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<RotationResult> Rotate()
        {
            await using var db = Open();
            await gate.Task;
            return await Store(db).RotateAsync(issue.RefreshToken);
        }

        var first = Rotate();
        var second = Rotate();
        gate.SetResult();
        var outcomes = await Task.WhenAll(first, second);
        Assert.Single(outcomes.Where(x => x.Status == RotationStatus.Success));
        Assert.Single(outcomes.Where(x => x.Status == RotationStatus.ReuseDetected));
        await using var verify = Open();
        Assert.False(await Store(verify).IsActiveAsync(issue.SessionId, id));
        Assert.Equal(2, await verify.SessionRefreshTokens.CountAsync(x => x.SessionId == issue.SessionId));
    }

    private sealed class FailInsert : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Simulated replacement insert failure");
    }

    [Fact(Skip = "Set SUBTRACK_SESSION_TEST_DB for real PostgreSQL tests.", SkipUnless = nameof(HasDatabase))]
    public async Task FailedReplacementRollsBackOldTokenConsumption()
    {
        var (id, stamp) = await SeedAsync();
        SessionIssue issue;
        await using (var db = Open()) issue = await Store(db).StartAsync(id, stamp);

        await using (var failure = Open(new FailInsert()))
            await Assert.ThrowsAsync<InvalidOperationException>(() => Store(failure).RotateAsync(issue.RefreshToken));

        await using var verify = Open();
        var old = await verify.SessionRefreshTokens.AsNoTracking().SingleAsync(x => x.SessionId == issue.SessionId);
        Assert.Null(old.UsedAt);
        Assert.Equal(RotationStatus.Success, (await Store(verify).RotateAsync(issue.RefreshToken)).Status);
    }

    [Fact(Skip = "Set SUBTRACK_SESSION_TEST_DB for real PostgreSQL tests.", SkipUnless = nameof(HasDatabase))]
    public async Task ExpiredSessionAndChangedSecurityStampCannotRefresh()
    {
        var (id, stamp) = await SeedAsync();
        await using var db = Open();
        var issue = await Store(db).StartAsync(id, stamp);
        Assert.Equal(RotationStatus.Invalid, (await Store(db, issue.ExpiresAt).RotateAsync(issue.RefreshToken)).Status);
        Assert.False(await Store(db, issue.ExpiresAt).IsActiveAsync(issue.SessionId, id));

        await db.Users.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SecurityStamp, "changed"));
        Assert.False(await Store(db).IsActiveAsync(issue.SessionId, id));
        Assert.Equal(RotationStatus.Invalid, (await Store(db).RotateAsync(issue.RefreshToken)).Status);
    }

    [Fact(Skip = "Set SUBTRACK_SESSION_TEST_DB for real PostgreSQL tests.", SkipUnless = nameof(HasDatabase))]
    public async Task RevocationChecksOwnershipAndDoesNotRevokeOtherSessions()
    {
        var (id, stamp) = await SeedAsync();
        await using var db = Open();
        var first = await Store(db).StartAsync(id, stamp);
        var other = await Store(db).StartAsync(id, stamp);
        Assert.False(await Store(db).RevokeAsync(first.SessionId, "another-user"));
        Assert.True(await Store(db).IsActiveAsync(first.SessionId, id));
        Assert.True(await Store(db).RevokeAsync(first.SessionId, id));
        Assert.False(await Store(db).IsActiveAsync(first.SessionId, id));
        Assert.True(await Store(db).IsActiveAsync(other.SessionId, id));
        Assert.Equal(RotationStatus.Invalid, (await Store(db).RotateAsync(first.RefreshToken)).Status);
    }
}
