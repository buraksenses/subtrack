using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace SubTrack.Api;
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<IdentityUser>(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<AuthSession> AuthSessions => Set<AuthSession>();
    public DbSet<SessionRefreshToken> SessionRefreshTokens => Set<SessionRefreshToken>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<AuthSession>(e =>
        {
            e.ToTable("auth_sessions");
            e.HasKey(x => x.Id);
            e.Property(x => x.SecurityStamp).IsRequired();
            e.Property(x => x.ClientLabel).HasMaxLength(80);
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.ExpiresAt);
            e.HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<SessionRefreshToken>(e =>
        {
            e.ToTable("session_refresh_tokens");
            e.HasKey(x => x.Id);
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.SessionId).IsUnique().HasFilter("\"UsedAt\" IS NULL");
            e.HasOne<AuthSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Subscription>(e =>
        {
            e.ToTable("subscriptions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Amount).HasPrecision(18,2);
            e.HasIndex(x => new { x.UserId, x.NextPaymentDate });
            e.HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
public enum BillingCycle { Monthly = 1, Yearly = 2 }
public sealed class Subscription
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Amount { get; set; }
    public BillingCycle BillingCycle { get; set; }
    public DateOnly NextPaymentDate { get; set; }
    public string? Notes { get; set; }
}
public sealed record SubscriptionRequest(string Name, decimal Amount, BillingCycle BillingCycle, DateOnly NextPaymentDate);
public sealed record SubscriptionResponse(Guid Id, string Name, decimal Amount, BillingCycle BillingCycle, DateOnly NextPaymentDate);
