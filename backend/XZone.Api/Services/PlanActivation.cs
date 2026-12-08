using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>
/// Gives an account a plan for the plan's active days. Used when the Super Admin sets a plan by hand
/// and when they approve a plan payment. Renewing the same running plan adds the days to its end date.
/// The caller saves the changes.
/// </summary>
public static class PlanActivation
{
    public static void ForProvider(Provider p, SubscriptionPlan plan, NotificationService notify)
    {
        var now = DateTime.UtcNow;
        var from = p.SubscriptionPlanId == plan.Id && p.SubscriptionValidTo > now ? p.SubscriptionValidTo.Value : now;
        p.SubscriptionValidTo = PlanCatalog.EndFrom(plan, from);
        if (PlanCatalog.IsTrial(plan)) p.TrialUsed = true;
        p.SubscriptionPlanId = plan.Id;
        p.RequestedPlanId = null;
        p.PlanRequestedAt = null;
        notify.Add(p.UserId, "Plan activated 🎉",
            p.SubscriptionValidTo != null
                ? $"Your {plan.Name} plan is active until {p.SubscriptionValidTo:dd MMM yyyy}."
                : $"Your business is now on the {plan.Name} plan.",
            "/provider/subscription");
    }

    public static void ForUser(User u, SubscriptionPlan plan, NotificationService notify)
    {
        var now = DateTime.UtcNow;
        var from = u.SubscriptionPlanId == plan.Id && u.SubscriptionValidTo > now ? u.SubscriptionValidTo.Value : now;
        u.SubscriptionValidTo = PlanCatalog.EndFrom(plan, from);
        if (PlanCatalog.IsTrial(plan)) u.TrialUsed = true;
        u.SubscriptionPlanId = plan.Id;
        u.RequestedPlanId = null;
        u.PlanRequestedAt = null;
        notify.Add(u.Id, "Membership activated 🎉",
            u.SubscriptionValidTo != null
                ? $"Your {plan.Name} membership is active until {u.SubscriptionValidTo:dd MMM yyyy}."
                : $"You are now on the {plan.Name} membership.",
            "/membership");
    }
}
