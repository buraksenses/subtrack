using System.Net;
using System.Net.Sockets;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SubTrack.Api;
using Xunit;

namespace SubTrack.Api.Tests;

// Serialize with SessionTokenStoreTests: both migrate the same disposable PostgreSQL DB.
[Collection("Session PostgreSQL")]
public sealed class SubscriptionAuthorizationTests
{
    public static bool HasDatabase => SessionTokenStoreTests.HasDatabase;
    private const string SkipReason = "Set SUBTRACK_SESSION_TEST_DB for real PostgreSQL tests.";
    private const string Subscriptions = "/api/subscriptions";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) }
    };

    private sealed record Actor(string Id, string AccessToken);

    private sealed class TestHost(WebApplication app, HttpClient client) : IAsyncDisposable
    {
        private const string Password = "Test-Password123!";
        private readonly List<string> emails = [];

        internal static async Task<TestHost> StartAsync()
        {
            // Open() rejects anything other than the named local integration-test DB.
            await using var db = SessionTokenStoreTests.Open();
            await db.Database.MigrateAsync();
            var builder = WebApplication.CreateBuilder();
            RequestInputPolicy.Configure(builder);
            builder.Services.AddProblemDetails();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var connection = db.Database.GetConnectionString();
            builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection));
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddSessionAuth();
            builder.Services.AddAuthorization();
            builder.Services.AddIdentityCore<IdentityUser>().AddEntityFrameworkStores<AppDbContext>().AddApiEndpoints();
            builder.Services.AddPasswordHashingPolicy();
            builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false)));

            var app = builder.Build();
            try
            {
                app.UseExceptionHandler();
                app.UseRequestInputPolicy();
                app.UseAuthentication();
                app.UseAuthorization();
                app.MapGroup("/api/auth").MapSessionAuth();
                app.MapSubscriptionEndpoints();
                await app.StartAsync();
                return new TestHost(app, new HttpClient { BaseAddress = new Uri(app.Urls.Single()) });
            }
            catch
            {
                await app.DisposeAsync();
                throw;
            }
        }

        internal async Task<Actor> RegisterAndLoginAsync()
        {
            var email = "authz-" + Guid.NewGuid().ToString("N") + "@example.com";
            emails.Add(email);
            var credentials = new { email, password = Password };
            using var registration = await client.PostAsJsonAsync("/api/auth/register", credentials);
            Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
            using var login = await client.PostAsJsonAsync("/api/auth/login", credentials);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            var tokens = await login.Content.ReadFromJsonAsync<SessionTokenResponse>();
            Assert.NotNull(tokens);
            await using var db = SessionTokenStoreTests.Open();
            var id = await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
            return new Actor(id, tokens.AccessToken);
        }

        internal async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path,
            string? accessToken = null, object? body = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (accessToken is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            if (body is not null) request.Content = JsonContent.Create(body);
            return await client.SendAsync(request);
        }

        internal async Task ExpectRawStatusAsync(HttpStatusCode expected, HttpMethod method,
            string path, string json, string? accessToken = null,
            string mediaType = "application/json")
        {
            using var request = new HttpRequestMessage(method, path);
            if (accessToken is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Content = new StringContent(json, Encoding.UTF8, mediaType);
            if (expected == HttpStatusCode.RequestEntityTooLarge) request.Headers.ExpectContinue = true;
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(expected, response.StatusCode);
        }

        internal async Task ExpectOversizedChunkedAsync(string path, string json, string accessToken)
        {
            // Write one complete HTTP/1.1 request, including chunk terminator.
            // HttpClient can otherwise race Kestrel's intentional connection close while sending.
            var ct = TestContext.Current.CancellationToken;
            var address = client.BaseAddress!;
            using var socket = new TcpClient();
            await socket.ConnectAsync(address.Host, address.Port, ct);
            await using var stream = socket.GetStream();
            var raw = $"POST {path} HTTP/1.1\r\nHost: {address.Authority}\r\n" +
                $"Authorization: Bearer {accessToken}\r\nContent-Type: application/json\r\n" +
                $"Transfer-Encoding: chunked\r\nConnection: close\r\n\r\n" +
                $"{Encoding.UTF8.GetByteCount(json):X}\r\n{json}\r\n0\r\n\r\n";
            await stream.WriteAsync(Encoding.UTF8.GetBytes(raw), ct);
            using var reader = new StreamReader(stream, Encoding.ASCII);
            var status = await reader.ReadLineAsync(ct);
            Assert.NotNull(status);
            Assert.StartsWith("HTTP/1.1 413 ", status);
        }

        internal async Task ExpectStatusAsync(HttpStatusCode expected, HttpMethod method,
            string path, string? accessToken = null, object? body = null)
        {
            using var response = await SendAsync(method, path, accessToken, body);
            Assert.Equal(expected, response.StatusCode);
        }

        internal async Task<SubscriptionResponse> CreateAsync(Actor actor, object body)
        {
            using var response = await SendAsync(HttpMethod.Post, Subscriptions, actor.AccessToken, body);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var item = await response.Content.ReadFromJsonAsync<SubscriptionResponse>(JsonOptions);
            Assert.NotNull(item);
            return item;
        }

        internal async Task<SubscriptionResponse> GetAsync(Actor actor, Guid id)
        {
            using var response = await SendAsync(HttpMethod.Get, $"{Subscriptions}/{id}", actor.AccessToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var item = await response.Content.ReadFromJsonAsync<SubscriptionResponse>(JsonOptions);
            Assert.NotNull(item);
            return item;
        }

        internal async Task<List<SubscriptionResponse>> ListAsync(Actor actor)
        {
            using var response = await SendAsync(HttpMethod.Get, Subscriptions, actor.AccessToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var rows = await response.Content.ReadFromJsonAsync<List<SubscriptionResponse>>(JsonOptions);
            Assert.NotNull(rows);
            return rows;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            try
            {
                try { await app.StopAsync(); }
                finally { await app.DisposeAsync(); }
            }
            finally
            {
                // Clean up only the unique accounts created by this fixture, in the guarded DB.
                await using var db = SessionTokenStoreTests.Open();
                await db.Users.Where(u => u.Email != null && emails.Contains(u.Email)).ExecuteDeleteAsync();
            }
        }
    }

    private static object Body(string name, decimal amount = 300m) => new
    {
        name, amount, billingCycle = "monthly", nextPaymentDate = "2027-01-15"
    };

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasDatabase))]
    public async Task AnonymousAndInvalidBearerCannotAccessProtectedSubscriptionOrAccountRoutes()
    {
        await using var host = await TestHost.StartAsync();
        var actor = await host.RegisterAndLoginAsync();
        var item = await host.CreateAsync(actor, Body("Owned"));
        var path = $"{Subscriptions}/{item.Id}";

        foreach (var access in new string?[] { null, "invalid-test-bearer-token" })
        {
            await host.ExpectStatusAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, Subscriptions, access);
            await host.ExpectStatusAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, path, access);
            await host.ExpectStatusAsync(HttpStatusCode.Unauthorized, HttpMethod.Post, Subscriptions, access, Body("No access"));
            await host.ExpectStatusAsync(HttpStatusCode.Unauthorized, HttpMethod.Put, path, access, Body("No access"));
            await host.ExpectStatusAsync(HttpStatusCode.Unauthorized, HttpMethod.Delete, path, access);
            await host.ExpectStatusAsync(HttpStatusCode.Unauthorized, HttpMethod.Delete, "/api/account", access);
        }

        Assert.Equal(item, Assert.Single(await host.ListAsync(actor)));
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasDatabase))]
    public async Task ForeignSubscriptionCannotBeListedReadUpdatedOrDeleted()
    {
        await using var host = await TestHost.StartAsync();
        var a = await host.RegisterAndLoginAsync();
        var b = await host.RegisterAndLoginAsync();
        var aItem = await host.CreateAsync(a, Body("A owned", 300m));
        var bItem = await host.CreateAsync(b, Body("B owned", 250m));
        Assert.Equal(aItem, Assert.Single(await host.ListAsync(a)));
        Assert.Equal(bItem, Assert.Single(await host.ListAsync(b)));

        var foreign = $"{Subscriptions}/{aItem.Id}";
        var missing = $"{Subscriptions}/{Guid.NewGuid()}";
        foreach (var path in new[] { foreign, missing })
        {
            await host.ExpectStatusAsync(HttpStatusCode.NotFound, HttpMethod.Get, path, b.AccessToken);
            await host.ExpectStatusAsync(HttpStatusCode.NotFound, HttpMethod.Put, path, b.AccessToken, Body("Tampered", 1m));
            await host.ExpectStatusAsync(HttpStatusCode.NotFound, HttpMethod.Delete, path, b.AccessToken);
        }

        // The owner still reads the original data; B's legitimate session also remains valid.
        Assert.Equal(aItem, await host.GetAsync(a, aItem.Id));
        Assert.Equal(bItem, await host.GetAsync(b, bItem.Id));

        // Positive controls: an over-restrictive implementation must fail these assertions too.
        await host.ExpectStatusAsync(HttpStatusCode.NoContent, HttpMethod.Put, foreign, a.AccessToken, Body("A updated", 321m));
        var updated = await host.GetAsync(a, aItem.Id);
        Assert.Equal("A updated", updated.Name);
        Assert.Equal(321m, updated.Amount);
        await host.ExpectStatusAsync(HttpStatusCode.NoContent, HttpMethod.Delete, foreign, a.AccessToken);
        await host.ExpectStatusAsync(HttpStatusCode.NotFound, HttpMethod.Get, foreign, a.AccessToken);
        Assert.Empty(await host.ListAsync(a));
        Assert.Equal(bItem, Assert.Single(await host.ListAsync(b)));
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasDatabase))]
    public async Task CreateAndUpdateIgnoreOverpostedIdUserIdAndNotes()
    {
        await using var host = await TestHost.StartAsync();
        var a = await host.RegisterAndLoginAsync();
        var b = await host.RegisterAndLoginAsync();
        var aItem = await host.CreateAsync(a, Body("A untouched"));
        var suppliedId = Guid.NewGuid();

        object Overposted(Guid id, string name, decimal amount) => new
        {
            id, userId = a.Id, notes = "server-only notes",
            name, amount, billingCycle = "monthly", nextPaymentDate = "2027-01-15"
        };

        var bItem = await host.CreateAsync(b, Overposted(suppliedId, "B created", 55m));
        Assert.NotEqual(suppliedId, bItem.Id);
        Assert.Equal(aItem, Assert.Single(await host.ListAsync(a)));
        Assert.Equal(bItem, Assert.Single(await host.ListAsync(b)));

        await host.ExpectStatusAsync(HttpStatusCode.NoContent, HttpMethod.Put,
            $"{Subscriptions}/{bItem.Id}", b.AccessToken, Overposted(aItem.Id, "B updated", 75m));
        Assert.Equal(aItem, await host.GetAsync(a, aItem.Id));
        var updated = await host.GetAsync(b, bItem.Id);
        Assert.Equal("B updated", updated.Name);
        Assert.Equal(75m, updated.Amount);
        await using var db = SessionTokenStoreTests.Open();
        var stored = await db.Subscriptions.AsNoTracking().SingleAsync(s => s.Id == bItem.Id);
        Assert.Equal(b.Id, stored.UserId);
        Assert.Null(stored.Notes);
        Assert.False(await db.Subscriptions.AnyAsync(s => s.Id == suppliedId));
        Assert.Equal(aItem.Id, Assert.Single(await host.ListAsync(a)).Id);
        Assert.Equal(bItem.Id, Assert.Single(await host.ListAsync(b)).Id);
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasDatabase))]
    public async Task AccountDeletionRemovesOnlyAuthenticatedUserAndInvalidatesTheirSession()
    {
        await using var host = await TestHost.StartAsync();
        var a = await host.RegisterAndLoginAsync();
        var b = await host.RegisterAndLoginAsync();
        var aItem = await host.CreateAsync(a, Body("A owned"));
        var bItem = await host.CreateAsync(b, Body("B owned"));

        await host.ExpectStatusAsync(HttpStatusCode.NoContent, HttpMethod.Delete, "/api/account", a.AccessToken);
        await host.ExpectStatusAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, Subscriptions, a.AccessToken);
        Assert.Equal(bItem, Assert.Single(await host.ListAsync(b)));

        await using var db = SessionTokenStoreTests.Open();
        Assert.False(await db.Users.AnyAsync(u => u.Id == a.Id));
        Assert.False(await db.Subscriptions.AnyAsync(s => s.Id == aItem.Id));
        Assert.False(await db.AuthSessions.AnyAsync(s => s.UserId == a.Id));
        Assert.True(await db.Users.AnyAsync(u => u.Id == b.Id));
        Assert.True(await db.Subscriptions.AnyAsync(s => s.Id == bItem.Id && s.UserId == b.Id));
        Assert.True(await db.AuthSessions.AnyAsync(s => s.UserId == b.Id));
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasDatabase))]
    public async Task InvalidSubscriptionInputCannotCreateOrChangeRecords()
    {
        await using var host = await TestHost.StartAsync();
        var actor = await host.RegisterAndLoginAsync();
        var item = await host.CreateAsync(actor, Body("Original"));
        var path = $"{Subscriptions}/{item.Id}";

        object[] invalid =
        [
            Body("   "), Body(new string('x', 101)), Body("Bad\0name"), Body("Bad\nname"),
            Body("Negative", -1m), Body("Zero", 0m), Body("Fraction", 1.001m),
            Body("Overflow", 10000000000000000m),
            new { name = "Unknown", amount = 1, billingCycle = "weekly", nextPaymentDate = "2027-01-15" },
            new { name = "Numeric", amount = 1, billingCycle = 1, nextPaymentDate = "2027-01-15" },
            new { name = "Date", amount = 1, billingCycle = "monthly", nextPaymentDate = "0001-01-01" },
            new { name = "Date", amount = 1, billingCycle = "monthly", nextPaymentDate = "9999-12-31" },
            new { name = "Date", amount = 1, billingCycle = "monthly", nextPaymentDate = "invalid" },
            new { name = (string?)null, amount = 1, billingCycle = "monthly", nextPaymentDate = "2027-01-15" },
            new { name = "Missing" }
        ];
        foreach (var body in invalid)
        {
            await host.ExpectStatusAsync(HttpStatusCode.BadRequest, HttpMethod.Post, Subscriptions, actor.AccessToken, body);
            await host.ExpectStatusAsync(HttpStatusCode.BadRequest, HttpMethod.Put, path, actor.AccessToken, body);
        }
        await host.ExpectRawStatusAsync(HttpStatusCode.BadRequest, HttpMethod.Post, Subscriptions, "{", actor.AccessToken);
        await host.ExpectRawStatusAsync(HttpStatusCode.UnsupportedMediaType, HttpMethod.Post, Subscriptions,
            "text", actor.AccessToken, mediaType: "text/plain");
        Assert.Equal(item, Assert.Single(await host.ListAsync(actor)));
        var boundary = await host.CreateAsync(actor, Body(new string('x', 100), 9999999999999999.99m));
        Assert.Equal(100, boundary.Name.Length);
        Assert.Equal(9999999999999999.99m, boundary.Amount);
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasDatabase))]
    public async Task OversizedDeclaredAndChunkedBodiesAreRejectedAndBoundaryIsAccepted()
    {
        await using var host = await TestHost.StartAsync();
        var actor = await host.RegisterAndLoginAsync();
        var json = JsonSerializer.Serialize(Body("Boundary"));
        var exact = json.PadRight(RequestInputPolicy.MaxBodyBytes);
        var oversized = exact + " ";
        Assert.Equal(RequestInputPolicy.MaxBodyBytes, Encoding.UTF8.GetByteCount(exact));

        await host.ExpectRawStatusAsync(HttpStatusCode.Created, HttpMethod.Post, Subscriptions, exact, actor.AccessToken);
        await host.ExpectRawStatusAsync(HttpStatusCode.RequestEntityTooLarge, HttpMethod.Post, Subscriptions, oversized, actor.AccessToken);
        await host.ExpectOversizedChunkedAsync(Subscriptions, oversized, actor.AccessToken);
        await host.ExpectRawStatusAsync(HttpStatusCode.RequestEntityTooLarge, HttpMethod.Post, "/api/auth/login", oversized);
        Assert.Equal("Boundary", Assert.Single(await host.ListAsync(actor)).Name);
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasDatabase))]
    public async Task InvalidEmailInputIsRejectedBeforeIdentityStoreAccess()
    {
        await using var host = await TestHost.StartAsync();
        foreach (var email in new[] { new string('x', 257) + "@example.com", "bad\0@example.com", "   " })
        {
            var body = new { email, password = "Test-Password123!" };
            await host.ExpectStatusAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/auth/register", body: body);
            await host.ExpectStatusAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/auth/login", body: body);
        }
        await host.RegisterAndLoginAsync();
    }
}
