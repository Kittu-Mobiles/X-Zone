using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>
/// Every hour:
///  - starts the free trial for accounts that are on a free plan without an end date yet
///    (e.g. existing accounts when trial days were introduced, or after the admin set trial days);
///  - ends plans whose active days are over. Customers simply lose the membership. Providers drop to
///    the free plan with the trial marked as used; their venue stays live and they are reminded to
///    choose a plan.
/// </summary>
public class SubscriptionExpiryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<SubscriptionExpiryService> _log;

    public SubscriptionExpiryService(IServiceScopeFactory scopes, ILogger<SubscriptionExpiryService> log)
    {
        _scopes = scopes;
        _log = log;
    }

    private const int MaxAttempts = 3;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Runs only while the API process is alive: under IIS the app pool must not idle out or recycle
        // (Start Mode = AlwaysRunning, Idle Time-out = 0, Preload Enabled = True), or the hourly runs are skipped.
        _log.LogInformation("Subscription check started: first run in 1 minute, then every hour.");

        // let startup (database creation / seeding) finish first
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
        catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            await RunWithRetryAsync(stoppingToken);
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>
    /// One hourly run. A short database outage (e.g. SQL Server not reachable) is retried a few times
    /// instead of skipping the whole hour. Safe to repeat: each step saves on its own, and rows already
    /// handled no longer match, so no notification is sent twice.
    /// </summary>
    private async Task RunWithRetryAsync(CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var result = await RunAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                    scope.ServiceProvider.GetRequiredService<NotificationService>(), _log, ct);
                _log.LogInformation(
                    "Subscription check ran: {Trials} trial(s) started, {Members} membership(s) ended, {Providers} provider plan(s) ended, {Notifications} notification(s) queued for push.",
                    result.TrialsStarted, result.MembershipsEnded, result.ProviderPlansEnded, result.Notifications);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (attempt == MaxAttempts)
                {
                    _log.LogError(ex, "Subscription check failed after {Attempts} attempts; next try in 1 hour", attempt);
                    return;
                }
                _log.LogWarning("Subscription check failed (attempt {Attempt} of {Max}): {Message}. Retrying in {Seconds} s.",
                    attempt, MaxAttempts, ex.GetBaseException().Message, RetryDelay.TotalSeconds);
                try { await Task.Delay(RetryDelay, ct); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    /// <summary>What one run changed.</summary>
    public record RunResult(int TrialsStarted, int MembershipsEnded, int ProviderPlansEnded)
    {
        /// <summary>Each change sends exactly one notification.</summary>
        public int Notifications => TrialsStarted + MembershipsEnded + ProviderPlansEnded;
    }

    /// <summary>One pass of the checks (also used by tests).</summary>
    public static async Task<RunResult> RunAsync(AppDbContext db, NotificationService notify, ILogger log, CancellationToken ct = default)
    {
        var trialsStarted = 0;
        var now = DateTime.UtcNow;
        var plans = await db.SubscriptionPlans.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var freeProviderPlan = await PlanCatalog.FreePlanAsync(db, PlanAudience.Provider);

        // ---- start trials that have not started yet
        var trialPlanIds = plans.Values.Where(PlanCatalog.IsTrial).Select(p => p.Id).ToList();
        if (trialPlanIds.Count > 0)
        {
            foreach (var p in await db.Providers
                         .Where(x => !x.TrialUsed && x.SubscriptionValidTo == null && x.SubscriptionPlanId != null && trialPlanIds.Contains(x.SubscriptionPlanId.Value))
                         .ToListAsync(ct))
            {
                var plan = plans[p.SubscriptionPlanId!.Value];
                p.SubscriptionValidTo = PlanCatalog.EndFrom(plan, now);
                p.TrialUsed = true;
                trialsStarted++;
                notify.Add(p.UserId, "Free trial started",
                    $"Your {plan.ActiveDays}-day free trial runs until {p.SubscriptionValidTo:dd MMM yyyy}. Choose a plan before it ends.", "/provider/subscription");
            }
            foreach (var u in await db.Users
                         .Where(x => !x.TrialUsed && x.SubscriptionValidTo == null && x.SubscriptionPlanId != null && trialPlanIds.Contains(x.SubscriptionPlanId.Value))
                         .ToListAsync(ct))
            {
                var plan = plans[u.SubscriptionPlanId!.Value];
                u.SubscriptionValidTo = PlanCatalog.EndFrom(plan, now);
                u.TrialUsed = true;
                trialsStarted++;
                notify.Add(u.Id, "Free trial started",
                    $"Your {plan.ActiveDays}-day free membership runs until {u.SubscriptionValidTo:dd MMM yyyy}.", "/membership");
            }
            await db.SaveChangesAsync(ct);
        }

        // ---- customers: the membership ends
        var endedMembers = await db.Users
            .Where(u => u.SubscriptionPlanId != null && u.SubscriptionValidTo != null && u.SubscriptionValidTo < now)
            .ToListAsync(ct);
        foreach (var u in endedMembers)
        {
            var plan = plans.GetValueOrDefault(u.SubscriptionPlanId!.Value);
            u.SubscriptionPlanId = null;
            u.SubscriptionValidTo = null;
            notify.Add(u.Id, plan != null && PlanCatalog.IsTrial(plan) ? "Free trial ended" : "Membership ended",
                plan != null && PlanCatalog.IsTrial(plan)
                    ? "Your free membership trial has ended. Choose a membership to keep your booking benefits."
                    : $"Your {plan?.Name ?? "membership"} has ended. Request it again to renew.",
                "/membership");
        }
        if (endedMembers.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            log.LogInformation("Ended {Count} customer membership(s)", endedMembers.Count);
        }

        // ---- providers: back to the free plan, trial used; venue stays live with reminders
        var endedProviders = await db.Providers
            .Where(p => p.SubscriptionValidTo != null && p.SubscriptionValidTo < now)
            .ToListAsync(ct);
        foreach (var p in endedProviders)
        {
            var plan = p.SubscriptionPlanId == null ? null : plans.GetValueOrDefault(p.SubscriptionPlanId.Value);
            var wasTrial = plan != null && PlanCatalog.IsTrial(plan);
            p.SubscriptionPlanId = freeProviderPlan?.Id;
            p.SubscriptionValidTo = null;
            p.TrialUsed = true;
            notify.Add(p.UserId, wasTrial ? "Free trial ended" : "Plan expired",
                wasTrial
                    ? "Your free trial has ended. Choose a plan in Subscription to continue with X-Zone."
                    : $"Your {plan?.Name ?? "paid"} plan has ended. Request a plan again in Subscription to renew.",
                "/provider/subscription");
        }
        if (endedProviders.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            log.LogInformation("Ended {Count} provider plan(s)", endedProviders.Count);
        }

        return new RunResult(trialsStarted, endedMembers.Count, endedProviders.Count);
    }
}
