using Microsoft.AspNetCore.Identity;

namespace SubTrack.Api;

internal static class PasswordHashingPolicy
{
    // OWASP's PBKDF2-HMAC-SHA512 work factor recommendation.
    // Keep the framework's versioned PasswordHasher and its random per-password salt.
    internal const int IterationCount = 220_000;

    internal static IServiceCollection AddPasswordHashingPolicy(this IServiceCollection services)
    {
        services.Configure<PasswordHasherOptions>(options =>
            options.IterationCount = IterationCount);
        return services;
    }
}
