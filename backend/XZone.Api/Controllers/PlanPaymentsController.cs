using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

/// <summary>
/// Paying for a paid plan: the payer sees the platform's UPI QR / bank details for the plan price in
/// their currency, pays, then submits the transaction reference and receipt. The Super Admin team
/// checks it and activates the plan (promised within 1 hour).
/// </summary>
[Authorize(Roles = "User,Provider")]
[Route("api/plan-payments")]
public class PlanPaymentsController : ApiControllerBase
{
    private const long MaxReceiptBytes = 5_000_000;
    private readonly AppDbContext _db;
    private readonly NotificationService _notify;
    private readonly BookingService _booking;
    private readonly RazorpayService _rzp;

    public PlanPaymentsController(AppDbContext db, NotificationService notify, BookingService booking, RazorpayService rzp)
    {
        _db = db;
        _notify = notify;
        _booking = booking;
        _rzp = rzp;
    }

    private sealed record Payer(User User, Provider? Provider, PlanAudience Audience, int? CountryId)
    {
        public string Name => Provider?.BusinessName ?? User.FullName;
    }

    private async Task<Payer?> PayerAsync()
    {
        var user = await _db.Users.FindAsync(CurrentUserId);
        if (user == null) return null;
        if (user.Role == UserRole.Provider)
        {
            var provider = await _db.Providers.FirstOrDefaultAsync(p => p.UserId == user.Id);
            return provider == null ? null : new Payer(user, provider, PlanAudience.Provider, provider.CountryId);
        }
        return new Payer(user, null, PlanAudience.User, user.CountryId);
    }

    /// <summary>The paid plan the payer may buy, with its price in their country (or an error).</summary>
    private async Task<(SubscriptionPlan? plan, Country? country, decimal price, IActionResult? error)> PricedPlanAsync(Payer payer, int planId)
    {
        var plan = await _db.SubscriptionPlans.Include(p => p.Prices)
            .FirstOrDefaultAsync(p => p.Id == planId && p.IsActive && p.Audience == payer.Audience);
        if (plan == null) return (null, null, 0, Fail("Plan not found."));
        if (plan.MonthlyPrice == 0) return (null, null, 0, Fail("This plan is free; no payment is needed."));
        if (payer.CountryId == null) return (null, null, 0, Fail("Please choose your country in My account first."));
        var country = await _db.Countries.FindAsync(payer.CountryId);
        var price = country == null ? null : PlanCatalog.PriceIn(plan, country, out _);
        if (price == null) return (null, null, 0, Fail($"The {plan.Name} plan is not offered in your country yet."));
        return (plan, country, price.Value, null);
    }

    /// <summary>Everything the payment screen shows: amount, UPI QR link (rupee payments) and bank details.</summary>
    [HttpGet("checkout")]
    public async Task<IActionResult> Checkout([FromQuery] int planId)
    {
        var payer = await PayerAsync();
        if (payer == null) return Fail("Account not found.", 404);
        var (plan, country, amount, error) = await PricedPlanAsync(payer, planId);
        if (error != null) return error;

        var s = await _booking.GetSettingsAsync();
        if (!_rzp.Enabled && string.IsNullOrWhiteSpace(s.UpiId) && string.IsNullOrWhiteSpace(s.AccountNumber))
            return Fail("Plan payments are not set up yet. Please contact X-Zone support.", 503);

        var isRupee = country!.CurrencyCode == PlanCatalog.BaseCurrency;
        var payee = s.PayeeName ?? s.AccountHolderName ?? "X-Zone";
        var note = $"XZone {plan!.Name} {(payer.Provider != null ? "P" + payer.Provider.Id : "U" + payer.User.Id)}";
        string? upiUri = null;
        if (isRupee && !string.IsNullOrWhiteSpace(s.UpiId))
            upiUri = "upi://pay?pa=" + Uri.EscapeDataString(s.UpiId.Trim()) +
                     "&pn=" + Uri.EscapeDataString(payee) +
                     "&am=" + amount.ToString("0.00", CultureInfo.InvariantCulture) +
                     "&cu=INR&tn=" + Uri.EscapeDataString(note);
        var rate = PlanCatalog.RateOf(country);

        return Ok(new
        {
            PlanId = plan.Id, PlanName = plan.Name, plan.ActiveDays,
            Amount = amount, country.CurrencyCode,
            // other currencies: roughly what that is in rupees, as the bank account is in India
            RupeeAmount = isRupee || rate == null ? (decimal?)null : Math.Round(amount * rate.Value, 0),
            PayeeName = payee,
            UpiId = isRupee ? s.UpiId : null,
            UpiUri = upiUri,
            Bank = string.IsNullOrWhiteSpace(s.AccountNumber) ? null : new
            {
                s.BankName, s.AccountHolderName, s.AccountNumber, s.IfscCode, s.BranchName, s.SwiftCode,
            },
            s.PaymentInstructions,
            Note = note,
            // true: the website pays online with Razorpay Checkout (the plan is activated at once)
            Razorpay = _rzp.Enabled,
            Pending = await PendingAsync(payer.User.Id),
        });
    }

    private Task<PlanPayment?> PendingAsync(int userId) =>
        _db.PlanPayments.AsNoTracking()
            .Where(p => p.UserId == userId && p.Status == PlanPaymentStatus.Submitted)
            .OrderByDescending(p => p.SubmittedAt)
            .Select(p => new PlanPayment
            {
                Id = p.Id, PlanName = p.PlanName, Amount = p.Amount, CurrencyCode = p.CurrencyCode,
                Reference = p.Reference, SubmittedAt = p.SubmittedAt, SubscriptionPlanId = p.SubscriptionPlanId,
            })
            .FirstOrDefaultAsync();

    /// <summary>"I have paid": payment receipt (image or PDF, required). The amount is worked out here, not taken from the screen.</summary>
    [HttpPost("submit")]
    [RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> Submit([FromForm] int planId, [FromForm] string? reference, IFormFile? receipt)
    {
        var payer = await PayerAsync();
        if (payer == null) return Fail("Account not found.", 404);
        var (plan, country, amount, error) = await PricedPlanAsync(payer, planId);
        if (error != null) return error;

        if (await PendingAsync(payer.User.Id) is { } waiting)
            return Fail($"Your payment for {waiting.PlanName} is still being checked. We'll activate it within 1 hour.");

        // The receipt (screenshot / PDF from the UPI or bank app) is required: it carries the amount and UTR.
        // Older app versions still send a typed reference; keep it when present.
        var refText = (reference ?? "").Trim();
        if (refText.Length > 100) refText = refText[..100];
        if (receipt == null || receipt.Length == 0)
            return Fail("Please upload your payment receipt (a screenshot or PDF from your UPI / bank app).");
        if (!FileStorageService.IsReceipt(receipt.FileName))
            return Fail("The receipt must be an image (jpg, png, webp) or a PDF.");
        if (receipt.Length > MaxReceiptBytes) return Fail("The receipt must be under 5 MB.");

        using var ms = new MemoryStream();
        await receipt.CopyToAsync(ms);
        if (!FileStorageService.LooksLikeReceipt(ms))
            return Fail("That file doesn't look like a valid image or PDF. Please upload the receipt again.");
        var payment = new PlanPayment
        {
            UserId = payer.User.Id,
            ProviderId = payer.Provider?.Id,
            Audience = payer.Audience,
            SubscriptionPlanId = plan!.Id,
            PlanName = plan.Name,
            Amount = amount,
            CurrencyCode = country!.CurrencyCode,
            Reference = refText,
            ProofFileName = Path.GetFileName(receipt.FileName),
            ProofContentType = FileStorageService.ContentTypeFor(receipt.FileName),
            ProofData = ms.ToArray(),
        };
        _db.PlanPayments.Add(payment);

        // the account shows "requested" until the admin approves or rejects
        if (payer.Provider != null)
        {
            payer.Provider.RequestedPlanId = plan.Id;
            payer.Provider.PlanRequestedAt = DateTime.UtcNow;
        }
        else
        {
            payer.User.RequestedPlanId = plan.Id;
            payer.User.PlanRequestedAt = DateTime.UtcNow;
        }

        var link = payer.Provider != null ? "/provider/subscription" : "/membership";
        _notify.Add(payer.User.Id, "Payment received",
            $"Thanks! We're checking your {amount:0.##} {country.CurrencyCode} payment for {plan.Name} and will activate it within 1 hour.", link);
        var admins = await _db.Users.Where(u => u.Role == UserRole.Admin).Select(u => u.Id).ToListAsync();
        foreach (var adminId in admins)
            _notify.Add(adminId, "Plan payment to verify",
                $"{payer.Name} paid {amount:0.##} {country.CurrencyCode} for {plan.Name}{(refText.Length > 0 ? $" (ref {refText})" : "")}. Receipt attached; please verify within 1 hour.",
                "/admin/plan-payments");

        await _db.SaveChangesAsync();
        return Ok(new { payment.Id, payment.Status, payment.SubmittedAt });
    }

    // ------------------------------------------------ Razorpay (online payment, activated at once)
    public record RazorpayOrderRequest(int PlanId);
    public record RazorpayVerifyRequest(string OrderId, string PaymentId, string Signature);

    /// <summary>Creates a Razorpay order for the plan price (worked out here) and returns what Razorpay Checkout needs.</summary>
    [HttpPost("razorpay/order")]
    public async Task<IActionResult> RazorpayOrder(RazorpayOrderRequest req, CancellationToken ct)
    {
        if (!_rzp.Enabled) return Fail("Online payment is not set up yet. Please contact X-Zone support.", 503);
        var payer = await PayerAsync();
        if (payer == null) return Fail("Account not found.", 404);
        var (plan, country, amount, error) = await PricedPlanAsync(payer, req.PlanId);
        if (error != null) return error;
        if (await PendingAsync(payer.User.Id) is { } waiting)
            return Fail($"Your payment for {waiting.PlanName} is still being checked. We'll activate it within 1 hour.");

        var currency = country!.CurrencyCode.ToUpperInvariant();
        if (RazorpayService.ToSubunits(amount, currency) < 100) return Fail("This amount is too small to pay online.");

        var notes = new Dictionary<string, string>
        {
            ["purpose"] = "plan",
            ["user_id"] = payer.User.Id.ToString(),
            ["plan_id"] = plan!.Id.ToString(),
            ["plan"] = plan.Name,
            ["payer"] = payer.Name,
        };
        if (payer.Provider != null) notes["provider_id"] = payer.Provider.Id.ToString();

        // any country: charged in the payer's own currency, or the same value in rupees if Razorpay refuses that currency
        RazorpayService.ChargedOrder charged;
        try
        {
            charged = await _rzp.CreateOrderInAsync(amount, currency, PlanCatalog.RateOf(country),
                $"plan-{plan.Id}-{(payer.Provider != null ? "p" + payer.Provider.Id : "u" + payer.User.Id)}-{DateTime.UtcNow:yyMMddHHmmss}", notes, ct);
        }
        catch (RazorpayException ex)
        {
            return Fail($"Could not start the payment: {ex.Message}", 502);
        }
        catch (HttpRequestException)
        {
            return Fail("Could not reach Razorpay. Please try again in a minute.", 502);
        }

        return Ok(new
        {
            KeyId = _rzp.KeyId,
            OrderId = charged.Order["id"]!.GetValue<string>(),
            // what Razorpay Checkout charges (rupees when the payer's currency could not be charged)
            Amount = charged.Subunits,
            Currency = charged.Currency,
            charged.Converted,
            ChargedAmount = charged.Amount,
            LocalAmount = amount,
            LocalCurrency = currency,
            Name = "X-Zone",
            Description = $"{plan.Name} plan" + (plan.ActiveDays > 0 ? $" · {plan.ActiveDays} days" : ""),
            Prefill = new { Name = payer.Name, payer.User.Email, Contact = payer.User.Mobile },
        });
    }

    /// <summary>After Razorpay Checkout succeeds: checks the signature and the payment with Razorpay, then activates the plan.</summary>
    [HttpPost("razorpay/verify")]
    public async Task<IActionResult> RazorpayVerify(RazorpayVerifyRequest req, [FromServices] RazorpayPlanPayments payments, CancellationToken ct)
    {
        if (!_rzp.Enabled) return Fail("Online payment is not set up.", 503);
        if (string.IsNullOrWhiteSpace(req.OrderId) || string.IsNullOrWhiteSpace(req.PaymentId) || string.IsNullOrWhiteSpace(req.Signature) ||
            !_rzp.CheckoutSignatureValid(req.OrderId.Trim(), req.PaymentId.Trim(), req.Signature))
            return Fail("The payment could not be verified. If money was taken, contact X-Zone support with the Razorpay payment ID.");
        try
        {
            var r = await payments.CompleteAsync(req.OrderId.Trim(), req.PaymentId.Trim(), CurrentUserId, ct);
            if (!r.Ok) return Fail(r.Message);
            return Ok(new { r.Message, r.Payment!.PlanName, r.Payment.Amount, r.Payment.CurrencyCode, PaymentId = r.Payment.Reference });
        }
        catch (RazorpayException ex) when (ex.Status is 400 or 404)
        {
            return Fail("Razorpay has no such payment for this order. If money was taken, contact X-Zone support with the Razorpay payment ID.");
        }
        catch (Exception ex) when (ex is RazorpayException or HttpRequestException)
        {
            return Fail("Payment received but we could not confirm it with Razorpay just now. Your plan will be activated automatically in a few minutes; if not, contact X-Zone support.", 502);
        }
    }

    /// <summary>The payer's recent plan payments with their status (and the reason if rejected).</summary>
    [HttpGet("mine")]
    public async Task<IActionResult> Mine() =>
        Ok(await _db.PlanPayments.AsNoTracking().Where(p => p.UserId == CurrentUserId)
            .OrderByDescending(p => p.SubmittedAt).Take(10)
            .Select(p => new
            {
                p.Id, p.SubscriptionPlanId, p.PlanName, p.Amount, p.CurrencyCode, p.Reference,
                p.Status, p.RejectReason, p.SubmittedAt, p.ReviewedAt, p.Gateway,
            })
            .ToListAsync());
}
