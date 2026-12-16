using System.Buffers.Binary;
using System.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SubTrack.Api;
using Xunit;

namespace SubTrack.Api.Tests;

public sealed class PasswordHashingTests(ITestOutputHelper output)
{
    private const string TestPassword = "Test-only-password!123";
    private const int LegacyIterations = 100_000;

    private static PasswordHasher<IdentityUser> ConfiguredHasher()
    {
        using var services = new ServiceCollection()
            .AddPasswordHashingPolicy()
            .BuildServiceProvider();
        var options = services.GetRequiredService<IOptions<PasswordHasherOptions>>();
        Assert.Equal(220_000, options.Value.IterationCount);
        return new PasswordHasher<IdentityUser>(options);
    }

    private static PasswordHasher<IdentityUser> LegacyHasher() =>
        new(Options.Create(new PasswordHasherOptions { IterationCount = LegacyIterations }));

    private static int ReadIterations(string hash)
    {
        var bytes = Convert.FromBase64String(hash);
        Assert.Equal(1, (int)bytes[0]);
        return BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(5, 4));
    }

    [Fact]
    public void NewHashesUseConfiguredIterationsAndRandomSalt()
    {
        var hasher = ConfiguredHasher();
        var first = new IdentityUser("test-one");
        var second = new IdentityUser("test-two");
        var firstHash = hasher.HashPassword(first, TestPassword);
        var secondHash = hasher.HashPassword(second, TestPassword);

        Assert.Equal(220_000, ReadIterations(firstHash));
        Assert.Equal(220_000, ReadIterations(secondHash));
        Assert.NotEqual(firstHash, secondHash);
        Assert.Equal(PasswordVerificationResult.Success,
            hasher.VerifyHashedPassword(first, firstHash, TestPassword));
        Assert.Equal(PasswordVerificationResult.Failed,
            hasher.VerifyHashedPassword(first, firstHash, "incorrect-password"));
    }

    [Fact]
    public void LegacyHashCanBeVerifiedAndIsMarkedForRehash()
    {
        var user = new IdentityUser("legacy-user");
        var oldHash = LegacyHasher().HashPassword(user, TestPassword);
        var hasher = ConfiguredHasher();

        Assert.Equal(LegacyIterations, ReadIterations(oldHash));
        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded,
            hasher.VerifyHashedPassword(user, oldHash, TestPassword));
        Assert.Equal(PasswordVerificationResult.Failed,
            hasher.VerifyHashedPassword(user, oldHash, "incorrect-password"));

        var newHash = hasher.HashPassword(user, TestPassword);
        Assert.Equal(220_000, ReadIterations(newHash));
        Assert.Equal(PasswordVerificationResult.Success,
            hasher.VerifyHashedPassword(user, newHash, TestPassword));
    }

    [Fact]
    public void ReportsPasswordVerificationCost()
    {
        var user = new IdentityUser("benchmark-user");
        var legacy = LegacyHasher();
        var configured = ConfiguredHasher();

        foreach (var entry in new[] { (LegacyIterations, legacy), (220_000, configured) })
        {
            var hash = entry.Item2.HashPassword(user, TestPassword);
            // Warm up before measuring; never use timing as a pass/fail assertion.
            Assert.Equal(PasswordVerificationResult.Success,
                entry.Item2.VerifyHashedPassword(user, hash, TestPassword));

            const int samples = 10;
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < samples; i++)
                Assert.Equal(PasswordVerificationResult.Success,
                    entry.Item2.VerifyHashedPassword(user, hash, TestPassword));

            watch.Stop();
            output.WriteLine($"{entry.Item1} iterations: {watch.Elapsed.TotalMilliseconds / samples:F2} ms average verification ({samples} samples)");
        }
    }
}
