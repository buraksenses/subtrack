using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace SubTrack.Api;
public static class SubscriptionEndpoints
{
    public static void MapSubscriptionEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/subscriptions").RequireAuthorization();
        group.MapGet("/", async (ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
            await db.Subscriptions.AsNoTracking().Where(x => x.UserId == UserId(user))
                .OrderBy(x => x.NextPaymentDate).Select(x => new SubscriptionResponse(x.Id,x.Name,x.Amount,x.BillingCycle,x.NextPaymentDate)).ToListAsync(ct));
        group.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var item = await Find(db,user,id,ct);
            return item is null ? Results.NotFound() : Results.Ok(Map(item));
        });
        group.MapPost("/", async (SubscriptionRequest request, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var errors = Validate(request);
            if (errors.Count != 0) return Results.ValidationProblem(errors);
            var item = new Subscription { Id = Guid.NewGuid(), UserId = UserId(user) };
            Apply(item,request);
            db.Subscriptions.Add(item);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/subscriptions/{item.Id}",Map(item));
        });
        group.MapPut("/{id:guid}", async (Guid id, SubscriptionRequest request, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var errors = Validate(request);
            if (errors.Count != 0) return Results.ValidationProblem(errors);
            var item = await Find(db,user,id,ct);
            if (item is null) return Results.NotFound();
            Apply(item,request);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        group.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var item = await Find(db,user,id,ct);
            if (item is null) return Results.NotFound();
            db.Subscriptions.Remove(item);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        app.MapDelete("/api/account", async (ClaimsPrincipal user, UserManager<IdentityUser> manager) =>
        {
            var account = await manager.GetUserAsync(user);
            if (account is null) return Results.NotFound();
            var result = await manager.DeleteAsync(account);
            return result.Succeeded ? Results.NoContent() : Results.BadRequest(result.Errors);
        }).RequireAuthorization();
    }
    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Missing user ID");
    private static Task<Subscription?> Find(AppDbContext db, ClaimsPrincipal user, Guid id, CancellationToken ct) =>
        db.Subscriptions.FirstOrDefaultAsync(x => x.Id == id && x.UserId == UserId(user),ct);
    private static Dictionary<string, string[]> Validate(SubscriptionRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 100 || r.Name.Any(char.IsControl))
            errors["name"] = ["Name must contain 1–100 characters and no control characters."];
        if (r.Amount <= 0 || r.Amount > 9999999999999999.99m || decimal.Round(r.Amount, 2) != r.Amount)
            errors["amount"] = ["Amount must be positive, fit numeric(18,2), and have at most two decimal places."];
        if (!Enum.IsDefined(r.BillingCycle))
            errors["billingCycle"] = ["Billing cycle must be monthly or yearly."];
        if (r.NextPaymentDate == DateOnly.MinValue || r.NextPaymentDate == DateOnly.MaxValue)
            errors["nextPaymentDate"] = ["A valid payment date is required."];
        return errors;
    }
    private static void Apply(Subscription x, SubscriptionRequest r)
    { x.Name = r.Name.Trim(); x.Amount = r.Amount; x.BillingCycle = r.BillingCycle; x.NextPaymentDate = r.NextPaymentDate; }
    private static SubscriptionResponse Map(Subscription x) => new(x.Id,x.Name,x.Amount,x.BillingCycle,x.NextPaymentDate);
}
