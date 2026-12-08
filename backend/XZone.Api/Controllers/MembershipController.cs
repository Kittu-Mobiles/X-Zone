using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.DTOs;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

/// <summary>
/// Customer memberships: plans for the customer's country, priced in its currency. A free plan switches
/// at once; a paid plan is a request the Super Admin activates after payment (no payment gateway yet).
/// </summary>
[Authorize(Roles = "User")]
[Route("api/membership")]
public class MembershipController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly NotificationService _notify;

    public MembershipController(AppDbContext db, NotificationService notify)
    {
        _db = db;
        _notify = notify;
    }

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var u = await _db.Users.FindAsync(CurrentUserId);
        if (u == null) return Fail("User not found.", 404);
        var country = u.CountryId == null ? null : await _db.Countries.FindAsync(u.CountryId);
        var active = u.SubscriptionPlanId != null && (u.SubscriptionValidTo == null || u.SubscriptionValidTo > DateTime.UtcNow);
        return Ok(new
        {
            u.CountryId,
            Country = country?.Name,
            country?.CurrencyCode,
            CurrentPlanId = active ? u.SubscriptionPlanId : null,
            u.SubscriptionValidTo,
            u.RequestedPlanId,
            u.PlanRequestedAt,
            u.TrialUsed,
            StandardBookAheadDays = PlanCatalog.StandardBookAheadDays,
            // no country yet: nothing to price, the page asks for it first
            Plans = country == null ? new List<PlanOffer>()
                : await PlanCatalog.OffersAsync(_db, PlanAudience.User, u.CountryId, active ? u.SubscriptionPlanId : null),
        });
    }

    [HttpPost]
    public async Task<IActionResult> RequestPlan(SubscribeRequest req)
    {
        var u = await _db.Users.FindAsync(CurrentUserId);
        if (u == null) return Fail("User not found.", 404);
        if (u.CountryId == null) return Fail("Please choose your country in My account first.");
        var plan = await _db.SubscriptionPlans.FirstOrDefaultAsync(x => x.Id == req.PlanId && x.IsActive && x.Audience == PlanAudience.User);
        if (plan == null) return Fail("Membership plan not found.");
        if (!await PlanCatalog.IsOfferedInAsync(_db, plan, u.CountryId)) return Fail($"The {plan.Name} membership is not offered in your country.");
        if (plan.MonthlyPrice > 0)
            return Fail($"To get {plan.Name}, pay with UPI / bank transfer and upload the receipt (Pay button on the Membership page).");
        if (PlanCatalog.IsTrial(plan) && u.TrialUsed) return Fail("Your free trial has already been used. Please choose a paid membership.");

        if (plan.MonthlyPrice == 0)
        {
            u.SubscriptionPlanId = plan.Id;
            u.SubscriptionValidTo = PlanCatalog.EndFrom(plan, DateTime.UtcNow);
            if (PlanCatalog.IsTrial(plan)) u.TrialUsed = true;
            u.RequestedPlanId = null;
            u.PlanRequestedAt = null;
            _notify.Add(u.Id, "Membership updated",
                u.SubscriptionValidTo != null ? $"Your {plan.Name} membership is active until {u.SubscriptionValidTo:dd MMM yyyy}." : $"You are now on the {plan.Name} membership.",
                "/membership");
        }
        else
        {
            u.RequestedPlanId = plan.Id;
            u.PlanRequestedAt = DateTime.UtcNow;
            _notify.Add(u.Id, "Membership request sent",
                $"We received your request for {plan.Name}. The X-Zone team will contact you for payment and then activate it.", "/membership");
            var admins = await _db.Users.Where(x => x.Role == UserRole.Admin).Select(x => x.Id).ToListAsync();
            foreach (var adminId in admins)
                _notify.Add(adminId, "Membership request", $"{u.FullName} asked for the {plan.Name} membership.", "/admin/users");
        }
        await _db.SaveChangesAsync();
        return await Get();
    }

    [HttpPost("cancel-request")]
    public async Task<IActionResult> CancelRequest()
    {
        var u = await _db.Users.FindAsync(CurrentUserId);
        if (u == null) return Fail("User not found.", 404);
        u.RequestedPlanId = null;
        u.PlanRequestedAt = null;
        await _db.SaveChangesAsync();
        return await Get();
    }
}
