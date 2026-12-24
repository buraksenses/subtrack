using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using SubTrack.Api;
using Xunit;

namespace SubTrack.Api.Tests;

[Collection("Session PostgreSQL")]
public sealed class SessionTokenStoreTests
{
    private const string DbVariable = "SUBTRACK_SESSION_TEST_DB";
    public static bool HasDatabase => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DbVariable));
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);
    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    internal static AppDbContext Open(params IInterceptor[] interceptors)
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

    [Theory]
    [InlineData("iOS - iPhone 16", "iOS - iPhone 16")]
    [InlineData("  Android - Pixel 9  ", "Android - Pixel 9")]
    [InlineData("device\nInjected", null)]
    [InlineData("<script>", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ClientLabelIsBoundedAndDisplayOnly(string? input, string? expected)
    {
        Assert.Equal(expected, SessionTokenStore.NormalizeClientLabel(input));
        Assert.Null(SessionTokenStore.NormalizeClientLabel(new string('x', 81)));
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

    [Fact(Skip = "Set SUBTRACK_SESSION_TEST_DB for real PostgreSQL tests.", SkipUnless = nameof(HasDatabase))]
    public async Task RealHttpLoginRefreshReplayAndLogoutEnforceSessionBoundAccess()
    {
        // Open enforces the dedicated test database restriction before hosting HTTP.
        await using var db = Open();
        await db.Database.MigrateAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(db.Database.GetConnectionString()));
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddSessionAuth();
        builder.Services.AddAuthorization();
        builder.Services.AddIdentityCore<IdentityUser>().AddEntityFrameworkStores<AppDbContext>().AddApiEndpoints();
        builder.Services.AddPasswordHashingPolicy();
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGroup("/api/auth").MapSessionAuth();
        app.MapSubscriptionEndpoints();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var email = Guid.NewGuid().ToString("N") + "@example.com";
        const string password = "Test-Password123!";
        var credentials = new { email, password };

        using var registration = await client.PostAsJsonAsync("/api/auth/register", credentials);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        async Task<SessionTokenResponse> Login(string? loginEmail = null, string? label = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new { email = loginEmail ?? email, password })
            };
            if (label is not null) request.Headers.Add("X-Subviora-Device", label);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var token = await response.Content.ReadFromJsonAsync<SessionTokenResponse>();
            Assert.NotNull(token);
            Assert.Equal("Bearer", token.TokenType);
            Assert.InRange(token.ExpiresIn, 1, 900);
            Assert.Equal(64, token.RefreshToken.Length);
            return token;
        }
        async Task<HttpStatusCode> Call(HttpMethod method, string path, string access)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }
        Task<HttpResponseMessage> Refresh(string refreshToken) =>
            client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

        async Task<List<SessionSummary>> List(string access)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/sessions");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            return (await response.Content.ReadFromJsonAsync<List<SessionSummary>>())!;
        }

        var first = await Login(label: "iOS - iPhone 16");
        var other = await Login();
        var remote = await Login(label: "Android - Pixel 9");
        var sessions = await List(first.AccessToken);
        Assert.Equal(3, sessions.Count);
        var current = Assert.Single(sessions, s => s.IsCurrent);
        Assert.Equal("iOS - iPhone 16", current.ClientLabel);
        Assert.Equal(current.CreatedAt, current.LastRenewedAt);
        var remoteInfo = Assert.Single(sessions, s => s.ClientLabel == "Android - Pixel 9");
        Assert.False(remoteInfo.IsCurrent);

        var anotherEmail = Guid.NewGuid().ToString("N") + "@example.com";
        using var secondRegistration = await client.PostAsJsonAsync("/api/auth/register", new { email = anotherEmail, password });
        Assert.Equal(HttpStatusCode.OK, secondRegistration.StatusCode);
        var foreign = await Login(anotherEmail, "Web");
        var foreignSession = Assert.Single(await List(foreign.AccessToken));
        Assert.DoesNotContain(await List(first.AccessToken), s => s.Id == foreignSession.Id);
        Assert.Equal(HttpStatusCode.NotFound, await Call(HttpMethod.Delete, "/api/auth/sessions/" + foreignSession.Id, first.AccessToken));
        Assert.Equal(HttpStatusCode.NotFound, await Call(HttpMethod.Delete, "/api/auth/sessions/" + Guid.NewGuid(), first.AccessToken));
        Assert.Equal(HttpStatusCode.OK, await Call(HttpMethod.Get, "/api/subscriptions", foreign.AccessToken));

        Assert.Equal(HttpStatusCode.NoContent, await Call(HttpMethod.Delete, "/api/auth/sessions/" + remoteInfo.Id, first.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(HttpMethod.Get, "/api/subscriptions", remote.AccessToken));
        using var remoteRefresh = await Refresh(remote.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, remoteRefresh.StatusCode);
        Assert.DoesNotContain(await List(first.AccessToken), s => s.Id == remoteInfo.Id);
        Assert.Equal(HttpStatusCode.OK, await Call(HttpMethod.Get, "/api/subscriptions", first.AccessToken));
        Assert.Equal(HttpStatusCode.OK, await Call(HttpMethod.Get, "/api/auth/sessions", first.AccessToken));

        using var rotated = await Refresh(first.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        Assert.True(rotated.Headers.CacheControl?.NoStore);
        var next = await rotated.Content.ReadFromJsonAsync<SessionTokenResponse>();
        Assert.NotNull(next);
        Assert.NotEqual(first.RefreshToken, next.RefreshToken);
        var renewed = Assert.Single(await List(next.AccessToken), s => s.IsCurrent);
        Assert.Equal(current.Id, renewed.Id);
        Assert.Equal(current.ClientLabel, renewed.ClientLabel);
        Assert.True(renewed.LastRenewedAt > current.LastRenewedAt);
        Assert.Equal(HttpStatusCode.OK, await Call(HttpMethod.Get, "/api/subscriptions", next.AccessToken));

        using var replay = await Refresh(first.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(HttpMethod.Get, "/api/subscriptions", first.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(HttpMethod.Get, "/api/subscriptions", next.AccessToken));
        using var revoked = await Refresh(next.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Call(HttpMethod.Get, "/api/subscriptions", other.AccessToken));

        Assert.Equal(HttpStatusCode.NoContent, await Call(HttpMethod.Post, "/api/auth/logout", other.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(HttpMethod.Get, "/api/subscriptions", other.AccessToken));
        using var loggedOut = await Refresh(other.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, loggedOut.StatusCode);

        var a = await Login();
        var b = await Login();
        Assert.Equal(HttpStatusCode.NoContent, await Call(HttpMethod.Post, "/api/auth/logout-all", a.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(HttpMethod.Get, "/api/subscriptions", a.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(HttpMethod.Get, "/api/subscriptions", b.AccessToken));
        using var allOut = await Refresh(b.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, allOut.StatusCode);
        var newSession = await Login();
        Assert.Equal(HttpStatusCode.OK, await Call(HttpMethod.Get, "/api/subscriptions", newSession.AccessToken));
        using var invalid = await Refresh("not-a-session-token");
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        await app.StopAsync();
    }
}
