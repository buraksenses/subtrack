using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;

namespace SubTrack.Api;

internal static class AuthProtectionPolicy
{
    internal const int PerIpRequests = 20;
    internal const int PerTaskRequests = 120;
    internal const int ConcurrentRequests = 4;
    internal const int FailedAttempts = 5;
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    // Endpoint metadata, rather than matching a raw URL, scopes the limiter to Identity.
    internal sealed class ProtectedAuthEndpoint { }
    internal static readonly ProtectedAuthEndpoint Marker = new();

    internal static IServiceCollection AddAuthProtection(
        this IServiceCollection services, IConfiguration configuration, bool production)
    {
        if (configuration.GetValue<bool>("FORWARDEDHEADERS_ENABLED") ||
            string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED"),
                "true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Automatic untrusted forwarded headers must be disabled.");

        var forwarded = CreateForwardedOptions(
            configuration["AuthProtection:TrustedProxyNetworks"], production);
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = forwarded.ForwardedHeaders;
            options.ForwardLimit = forwarded.ForwardLimit;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var network in forwarded.KnownIPNetworks)
                options.KnownIPNetworks.Add(network);
        });

        // MapIdentityApi already calls PasswordSignInAsync with lockoutOnFailure: true.
        services.Configure<IdentityOptions>(options =>
        {
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = FailedAttempts;
            options.Lockout.DefaultLockoutTimeSpan = LockoutDuration;
        });

        services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = CreateLimiter();
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                            .ToString(System.Globalization.CultureInfo.InvariantCulture);

                await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests,
                    title: "Too many authentication requests. Please try again later.")
                    .ExecuteAsync(context.HttpContext);
            };
        });
        return services;
    }

    internal static ForwardedHeadersOptions CreateForwardedOptions(string? networks, bool production)
    {
        var entries = (networks ?? string.Empty).Split(',',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (production && entries.Length == 0)
            throw new InvalidOperationException("Trusted ALB proxy networks are required in production.");

        var options = new ForwardedHeadersOptions { ForwardLimit = 1 };
        // In local development, with no trusted proxy configured, ignore forwarded headers entirely.
        options.ForwardedHeaders = entries.Length == 0 ? ForwardedHeaders.None :
            ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var entry in entries)
        {
            if (!System.Net.IPNetwork.TryParse(entry, out var network) || network.PrefixLength == 0)
                throw new InvalidOperationException("Invalid or overly broad trusted proxy network.");
            options.KnownIPNetworks.Add(network);
        }
        return options;
    }

    internal static PartitionedRateLimiter<HttpContext> CreateLimiter() =>
        PartitionedRateLimiter.CreateChained(
            PartitionedRateLimiter.Create<HttpContext, string>(context => IsProtected(context)
                ? RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => FixedWindow(PerIpRequests))
                : RateLimitPartition.GetNoLimiter("unprotected")),
            PartitionedRateLimiter.Create<HttpContext, string>(context => IsProtected(context)
                ? RateLimitPartition.GetFixedWindowLimiter("auth-task", _ => FixedWindow(PerTaskRequests))
                : RateLimitPartition.GetNoLimiter("unprotected")),
            PartitionedRateLimiter.Create<HttpContext, string>(context => IsProtected(context)
                ? RateLimitPartition.GetConcurrencyLimiter("auth-task", _ => new ConcurrencyLimiterOptions
                {
                    PermitLimit = ConcurrentRequests,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                })
                : RateLimitPartition.GetNoLimiter("unprotected")));

    private static bool IsProtected(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<ProtectedAuthEndpoint>() is not null;

    private static FixedWindowRateLimiterOptions FixedWindow(int permits) => new()
    {
        PermitLimit = permits,
        Window = Window,
        QueueLimit = 0,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        AutoReplenishment = true
    };

    // Use the transport-derived address (after trusted forwarding), never a raw client header.
    internal static string ClientKey(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            Array.Clear(bytes, 8, 8);
            return new IPAddress(bytes).ToString() + "/64";
        }
        return address.ToString();
    }
}
