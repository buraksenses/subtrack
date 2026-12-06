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
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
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
