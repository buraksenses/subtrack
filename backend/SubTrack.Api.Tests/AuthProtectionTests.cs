using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SubTrack.Api;
using Xunit;

namespace SubTrack.Api.Tests;

public sealed class AuthProtectionTests
{
    private static DefaultHttpContext Request(string ip, bool protect = true)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        if (protect)
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
                new EndpointMetadataCollection(AuthProtectionPolicy.Marker), "auth"));
        return context;
    }

    private static async Task Forward(DefaultHttpContext context, string? networks, bool production)
    {
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask,
            NullLoggerFactory.Instance,
            Options.Create(AuthProtectionPolicy.CreateForwardedOptions(networks, production)));
        await middleware.Invoke(context);
    }

    [Fact]
    public async Task TrustedAlbUsesRightmostAddressAndIgnoresClientSuppliedPrefix()
    {
        var context = Request("172.31.16.10");
        context.Request.Headers["X-Forwarded-For"] = "192.0.2.55, 198.51.100.7";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        await Forward(context, "172.31.16.0/20,172.31.32.0/20", true);
        Assert.Equal("198.51.100.7", AuthProtectionPolicy.ClientKey(context));
        Assert.Equal("https", context.Request.Scheme);
    }

    [Fact]
    public async Task UnknownProxyCannotSpoofClient()
    {
        var context = Request("203.0.113.8");
        context.Request.Headers["X-Forwarded-For"] = "192.0.2.55";
        await Forward(context, "172.31.16.0/20,172.31.32.0/20", true);
        Assert.Equal("203.0.113.8", AuthProtectionPolicy.ClientKey(context));
    }

    [Fact]
    public async Task LocalWithoutProxyIgnoresForwardedHeaders()
    {
        var context = Request("127.0.0.1");
        context.Request.Headers["X-Forwarded-For"] = "192.0.2.55";
        await Forward(context, null, false);
        Assert.Equal("127.0.0.1", AuthProtectionPolicy.ClientKey(context));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0.0.0.0/0")]
    [InlineData("invalid")]
    public void ProductionRequiresValidExplicitProxyNetwork(string? networks) =>
        Assert.Throws<InvalidOperationException>(() => AuthProtectionPolicy.CreateForwardedOptions(networks, true));

    [Fact]
    public void PerIpLimitDoesNotBlockDifferentIpOrNonAuthEndpoints()
    {
        using var limiter = AuthProtectionPolicy.CreateLimiter();
        var same = Request("198.51.100.1");
        for (var i = 0; i < AuthProtectionPolicy.PerIpRequests; i++)
        {
            using var lease = limiter.AttemptAcquire(same);
            Assert.True(lease.IsAcquired);
        }
        using var rejected = limiter.AttemptAcquire(same);
        Assert.False(rejected.IsAcquired);
        using var other = limiter.AttemptAcquire(Request("198.51.100.2"));
        Assert.True(other.IsAcquired);
        using var health = limiter.AttemptAcquire(Request("198.51.100.1", false));
        Assert.True(health.IsAcquired);
    }

    [Fact]
    public void TaskConcurrencyIsSharedAndReleasesAfterRequest()
    {
        using var limiter = AuthProtectionPolicy.CreateLimiter();
        var leases = Enumerable.Range(1, AuthProtectionPolicy.ConcurrentRequests)
            .Select(i => limiter.AttemptAcquire(Request($"198.51.100.{i}"))).ToArray();
        try
        {
            Assert.All(leases, lease => Assert.True(lease.IsAcquired));
            using var rejected = limiter.AttemptAcquire(Request("198.51.100.90"));
            Assert.False(rejected.IsAcquired);
        }
        finally
        {
            foreach (var lease in leases) lease.Dispose();
        }
        using var next = limiter.AttemptAcquire(Request("198.51.100.90"));
        Assert.True(next.IsAcquired);
    }

    [Fact]
    public void AggregateLimitAppliesEvenWithDifferentIps()
    {
        using var limiter = AuthProtectionPolicy.CreateLimiter();
        for (var i = 1; i <= AuthProtectionPolicy.PerTaskRequests; i++)
        {
            using var lease = limiter.AttemptAcquire(Request($"198.51.100.{i}"));
            Assert.True(lease.IsAcquired);
        }
        using var rejected = limiter.AttemptAcquire(Request("198.51.100.200"));
        Assert.False(rejected.IsAcquired);
    }

    [Fact]
    public void NormalizeMappedIpv4AndIpv6Prefix()
    {
        Assert.Equal("198.51.100.7", AuthProtectionPolicy.ClientKey(Request("::ffff:198.51.100.7")));
        Assert.Equal(AuthProtectionPolicy.ClientKey(Request("2001:db8::1")),
                     AuthProtectionPolicy.ClientKey(Request("2001:db8::2")));
    }

    [Fact]
    public void IdentityAccountLockoutIsExplicitlyConfigured()
    {
        using var services = new ServiceCollection()
            .AddAuthProtection(new ConfigurationBuilder().Build(), false)
            .BuildServiceProvider();
        var options = services.GetRequiredService<IOptions<IdentityOptions>>().Value.Lockout;
        Assert.True(options.AllowedForNewUsers);
        Assert.Equal(5, options.MaxFailedAccessAttempts);
        Assert.Equal(TimeSpan.FromMinutes(5), options.DefaultLockoutTimeSpan);
    }
}
