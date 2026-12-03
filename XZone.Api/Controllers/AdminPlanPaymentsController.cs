using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.DTOs;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

/// <summary>Where providers and users pay for plans (shown on their payment screen).</summary>
public record PaymentDetailsRequest(
    [MaxLength(100)] string? PayeeName,
    [MaxLength(100)] string? UpiId,
    [MaxLength(100)] string? BankName,
    [MaxLength(100)] string? AccountHolderName,
    [MaxLength(40)] string? AccountNumber,
    [MaxLength(20)] string? IfscCode,
    [MaxLength(100)] string? BranchName,
    [MaxLength(20)] string? SwiftCode,
    [MaxLength(1000)] string? PaymentInstructions);

/// <summary>
/// Super Admin: the platform's UPI / bank details, and the plan payments to check. Approving activates
/// the plan at once; rejecting tells the payer why so they can pay or upload again.
/// </summary>
[Authorize(Roles = "Admin")]
[Route("api/admin/plan-payments")]
public class AdminPlanPaymentsController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly NotificationService _notify;
    private readonly BookingService _booking;

    public AdminPlanPaymentsController(AppDbContext db, NotificationService notify, BookingService booking)
    {
        _db = db;
        _notify = notify;
        _booking = booking;
    }

    // ------------------------------------------------ payment details
    [HttpGet("details")]
    public async Task<IActionResult> Details()
    {
        var s = await _booking.GetSettingsAsync();
        return Ok(new { s.PayeeName, s.UpiId, s.BankName, s.AccountHolderName, s.AccountNumber, s.IfscCode, s.BranchName, s.SwiftCode, s.PaymentInstructions });
    }

    [HttpPost("details")]
    public async Task<IActionResult> SaveDetails(PaymentDetailsRequest req)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        var upi = Clean(req.UpiId);
        if (upi != null && !upi.Contains('@')) return Fail("A UPI ID looks like name@bank (e.g. xzone@okhdfcbank).");

        var s = await _booking.GetSettingsAsync();
        s.PayeeName = Clean(req.PayeeName);
        s.UpiId = upi;
        s.BankName = Clean(req.BankName);
        s.AccountHolderName = Clean(req.AccountHolderName);
        s.AccountNumber = Clean(req.AccountNumber);
        s.IfscCode = Clean(req.IfscCode)?.ToUpperInvariant();
        s.BranchName = Clean(req.BranchName);
        s.SwiftCode = Clean(req.SwiftCode)?.ToUpperInvariant();
        s.PaymentInstructions = Clean(req.PaymentInstructions);
        await _db.SaveChangesAsync();
        return await Details();
    }

    // ------------------------------------------------ Razorpay keys
    /// <summary>Whether Razorpay is on, which key is used and the webhook to set up in the Razorpay Dashboard. The key secret is never sent back.</summary>
    [HttpGet("razorpay")]
    public IActionResult RazorpayStatus([FromServices] RazorpayService rzp) => Ok(new
    {
        rzp.Enabled,
        Mode = rzp.KeyId == null ? null : rzp.IsLive ? "LIVE" : "TEST",
        rzp.KeyId,
        Source = rzp.Enabled ? rzp.KeySource : null,
        WebhookUrl = $"{Request.Scheme}://{Request.Host}/api/razorpay/webhook",
        rzp.WebhookSecret,
        // currencies Razorpay refused lately: those payers are charged the same value in rupees until International
        // Payments are turned on in the Razorpay Dashboard
        RefusedCurrencies = rzp.RefusedCurrencies,
    });

    public record RazorpayKeysRequest([MaxLength(100)] string? KeyId, [MaxLength(200)] string? KeySecret, [MaxLength(200)] string? WebhookSecret);

    /// <summary>
    /// Saves the Razorpay keys after checking them with Razorpay. Leave KeySecret empty to keep the saved one.
    /// A webhook secret is made up when none is given, for the Super Admin to paste into the Razorpay Dashboard.
    /// </summary>
    [HttpPost("razorpay")]
    public async Task<IActionResult> SaveRazorpay(RazorpayKeysRequest req, [FromServices] RazorpayService rzp, CancellationToken ct)
    {
        var s = await _booking.GetSettingsAsync();
        var keyId = req.KeyId?.Trim();
        if (string.IsNullOrEmpty(keyId) || !System.Text.RegularExpressions.Regex.IsMatch(keyId, "^rzp_(live|test)_[A-Za-z0-9]{8,}$"))
            return Fail("The Key ID looks like rzp_live_XXXXXXXXXXXXXX (Razorpay Dashboard > Account & Settings > API Keys).");
        var secret = string.IsNullOrWhiteSpace(req.KeySecret) ? (keyId == s.RazorpayKeyId ? s.RazorpayKeySecret : null) : req.KeySecret.Trim();
        if (string.IsNullOrEmpty(secret)) return Fail("Please enter the Key Secret.");
        if (secret.Any(char.IsWhiteSpace)) return Fail("The Key Secret must not contain spaces.");

        var problem = await rzp.TestKeysAsync(keyId, secret, ct);
        if (problem != null) return Fail(problem);

        s.RazorpayKeyId = keyId;
        s.RazorpayKeySecret = secret;
        s.RazorpayWebhookSecret = !string.IsNullOrWhiteSpace(req.WebhookSecret) ? req.WebhookSecret.Trim()
            : s.RazorpayWebhookSecret ?? rzp.WebhookSecret ?? Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();
        await _db.SaveChangesAsync(ct);
        rzp.UseSaved(s.RazorpayKeyId, s.RazorpayKeySecret, s.RazorpayWebhookSecret);
        return RazorpayStatus(rzp);
    }

    /// <summary>Removes the keys saved on the website (the settings file, if it has keys, is used again).</summary>
    [HttpPost("razorpay/remove")]
    public async Task<IActionResult> RemoveRazorpay([FromServices] RazorpayService rzp)
    {
        var s = await _booking.GetSettingsAsync();
        s.RazorpayKeyId = s.RazorpayKeySecret = s.RazorpayWebhookSecret = null;
        await _db.SaveChangesAsync();
        rzp.UseSaved(null, null, null);
        return RazorpayStatus(rzp);
    }

    // ------------------------------------------------ payments to check
    /// <summary>status = Submitted (default: waiting) | Approved | Rejected | All. Oldest waiting first.</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize)
    {
        var q = _db.PlanPayments.AsNoTracking();
        var waiting = string.IsNullOrEmpty(status) || status == "Submitted";
        if (waiting) q = q.Where(p => p.Status == PlanPaymentStatus.Submitted);
        else if (Enum.TryParse<PlanPaymentStatus>(status, out var st)) q = q.Where(p => p.Status == st);

        var ordered = waiting ? q.OrderBy(p => p.SubmittedAt).ThenBy(p => p.Id) : q.OrderByDescending(p => p.SubmittedAt).ThenByDescending(p => p.Id);
        return Ok(await ordered.Select(p => new
        {
            p.Id, p.Audience, p.PlanName, p.SubscriptionPlanId, p.Amount, p.CurrencyCode, p.Reference,
            p.Status, p.RejectReason, p.SubmittedAt, p.ReviewedAt, p.ProviderId, p.Gateway,
            HasReceipt = p.ProofData != null,
            p.ProofFileName,
            PayerName = _db.Users.Where(u => u.Id == p.UserId).Select(u => u.FullName).FirstOrDefault(),
            PayerEmail = _db.Users.Where(u => u.Id == p.UserId).Select(u => u.Email).FirstOrDefault(),
            PayerMobile = _db.Users.Where(u => u.Id == p.UserId).Select(u => u.Mobile).FirstOrDefault(),
            BusinessName = _db.Providers.Where(x => x.Id == p.ProviderId).Select(x => x.BusinessName).FirstOrDefault(),
            ReviewedBy = _db.Users.Where(u => u.Id == p.ReviewedByUserId).Select(u => u.FullName).FirstOrDefault(),
        }).ToPageAsync(page, pageSize));
    }

    [HttpGet("pending-count")]
    public async Task<IActionResult> PendingCount() =>
        Ok(new { count = await _db.PlanPayments.CountAsync(p => p.Status == PlanPaymentStatus.Submitted) });

    /// <summary>Opens the uploaded receipt (image or PDF).</summary>
    [HttpGet("{id:int}/receipt")]
    public async Task<IActionResult> Receipt(int id)
    {
        var p = await _db.PlanPayments.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.ProofData, x.ProofContentType }).FirstOrDefaultAsync();
        if (p?.ProofData == null) return Fail("Receipt not found.", 404);
        return File(p.ProofData, p.ProofContentType ?? "application/octet-stream");
    }

    [HttpPost("{id:int}/approve")]
    public async Task<IActionResult> Approve(int id)
    {
        var pay = await _db.PlanPayments.FindAsync(id);
        if (pay == null) return Fail("Payment not found.", 404);
        if (pay.Status != PlanPaymentStatus.Submitted) return Fail($"This payment was already {pay.Status.ToString().ToLowerInvariant()}.");
        var plan = await _db.SubscriptionPlans.FindAsync(pay.SubscriptionPlanId);
        if (plan == null) return Fail("The plan no longer exists. Reject the payment and refund it.");

        if (pay.Audience == PlanAudience.Provider)
        {
            var p = await _db.Providers.FindAsync(pay.ProviderId);
            if (p == null) return Fail("Provider not found.");
            PlanActivation.ForProvider(p, plan, _notify);
        }
        else
        {
            var u = await _db.Users.FindAsync(pay.UserId);
            if (u == null) return Fail("Customer not found.");
            PlanActivation.ForUser(u, plan, _notify);
        }
        pay.Status = PlanPaymentStatus.Approved;
        pay.ReviewedAt = DateTime.UtcNow;
        pay.ReviewedByUserId = CurrentUserId;
        await _db.SaveChangesAsync();
        return Ok(new { pay.Id, pay.Status });
    }

    [HttpPost("{id:int}/reject")]
    public async Task<IActionResult> Reject(int id, RejectRequest req)
    {
        var pay = await _db.PlanPayments.FindAsync(id);
        if (pay == null) return Fail("Payment not found.", 404);
        if (pay.Status != PlanPaymentStatus.Submitted) return Fail($"This payment was already {pay.Status.ToString().ToLowerInvariant()}.");

        pay.Status = PlanPaymentStatus.Rejected;
        pay.RejectReason = string.IsNullOrWhiteSpace(req.Reason) ? "We could not find this payment." : req.Reason.Trim();
        pay.ReviewedAt = DateTime.UtcNow;
        pay.ReviewedByUserId = CurrentUserId;

        // the account no longer shows the plan as requested
        if (pay.ProviderId is int providerId && await _db.Providers.FindAsync(providerId) is { } p && p.RequestedPlanId == pay.SubscriptionPlanId)
        {
            p.RequestedPlanId = null;
            p.PlanRequestedAt = null;
        }
        if (pay.Audience == PlanAudience.User && await _db.Users.FindAsync(pay.UserId) is { } u && u.RequestedPlanId == pay.SubscriptionPlanId)
        {
            u.RequestedPlanId = null;
            u.PlanRequestedAt = null;
        }
        _notify.Add(pay.UserId, "Payment not verified",
            $"Your payment for {pay.PlanName} could not be verified: {pay.RejectReason} Please check and submit it again, or contact support.",
            pay.Audience == PlanAudience.Provider ? "/provider/subscription" : "/membership");
        await _db.SaveChangesAsync();
        return Ok(new { pay.Id, pay.Status, pay.RejectReason });
    }
}
