using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>The venue's cancellation policy for customer cancellations (a venue cancellation always refunds in full).</summary>
public static class CancellationPolicy
{
    /// <summary>Share of the online payment given back when the customer cancels this many hours before the start.</summary>
    public static decimal CustomerRefundPercent(Provider p, double hoursBeforeStart)
    {
        if (hoursBeforeStart >= p.FullRefundHours) return 100;
        if (hoursBeforeStart >= p.PartialRefundHours) return Math.Clamp(p.PartialRefundPercent, 0, 100);
        return 0;
    }

    /// <summary>Plain-language policy, shown on the venue page, before booking and before cancelling.</summary>
    public static string Describe(Provider p)
    {
        var full = $"Full refund if you cancel at least {Hours(p.FullRefundHours)} before the start";
        if (p.PartialRefundPercent > 0 && p.PartialRefundHours < p.FullRefundHours)
            return $"{full}; {p.PartialRefundPercent.ToString("0.##", CultureInfo.InvariantCulture)}% refund if at least {Hours(p.PartialRefundHours)} before; no refund after that.";
        return p.FullRefundHours == 0 ? "Full refund any time before the start." : $"{full}; no refund after that.";
    }

    private static string Hours(int h) => h % 24 == 0 && h >= 24 ? $"{h / 24} day{(h == 24 ? "" : "s")}" : $"{h} hour{(h == 1 ? "" : "s")}";
}

/// <summary>
/// Refunds for cancelled bookings. Razorpay payments are refunded through Razorpay (5-7 working days);
/// older direct UPI / bank advances are recorded as Manual refunds the venue pays back itself.
/// Every refund is a row in Refunds, which the customer, the venue and the Super Admin can see.
/// The caller saves the changes.
/// </summary>
public class RefundService
{
    private readonly AppDbContext _db;
    private readonly RazorpayService _rzp;
    private readonly NotificationService _notify;
    private readonly SmsQueue _sms;
    private readonly ILogger<RefundService> _log;

    public RefundService(AppDbContext db, RazorpayService rzp, NotificationService notify, SmsQueue sms, ILogger<RefundService> log)
    {
        _db = db;
        _rzp = rzp;
        _notify = notify;
        _sms = sms;
        _log = log;
    }

    public record Result(decimal Amount, string CurrencyCode, bool Manual, bool Failed)
    {
        public static Result None(string currency) => new(0, currency, false, false);
    }

    /// <summary>Money paid online for this booking that has not been refunded yet.</summary>
    public async Task<decimal> RefundableOnlineAsync(int bookingId, CancellationToken ct = default)
    {
        var paid = await OnlinePayments(bookingId).SumAsync(p => (decimal?)p.Amount, ct) ?? 0;
        var refunded = await _db.Refunds.Where(r => r.BookingId == bookingId && r.PaymentId != null && r.Status != RefundStatus.Failed)
            .SumAsync(r => (decimal?)r.Amount, ct) ?? 0;
        return Math.Max(0, paid - refunded);
    }

    // Razorpay payments only (older demo-gateway rows have no order id and took no real money)
    private IQueryable<Payment> OnlinePayments(int bookingId) =>
        _db.Payments.Where(p => p.BookingId == bookingId && p.Method == PaymentMethod.Online &&
                                p.Status == PaymentStatus.Paid && p.Amount > 0 && p.GatewayOrderId != null);

    /// <summary>
    /// Refunds <paramref name="percent"/>% of what the customer paid for a cancelled booking. Online money goes back
    /// through Razorpay; a direct UPI advance becomes a Manual refund for the venue. Sets the booking's payment status.
    /// </summary>
    public async Task<Result> RefundBookingAsync(Booking b, decimal percent, RefundInitiator who, int? byUserId, string reason,
        CancellationToken ct = default)
    {
        percent = Math.Clamp(percent, 0, 100);
        reason = reason.Length > 500 ? reason[..500] : reason;
        var payments = await OnlinePayments(b.Id).OrderBy(p => p.Id).ToListAsync(ct);

        // ---- older direct UPI / bank advance: the venue holds the money and pays it back itself
        if (payments.Count == 0)
        {
            if (b.PaymentMethod != PaymentMethod.DirectUpi || b.PaidAmount <= 0) return Result.None(b.CurrencyCode);
            var manual = Math.Round(b.PaidAmount * percent / 100m, 2);
            if (manual <= 0) return Result.None(b.CurrencyCode);
            _db.Refunds.Add(new Refund
            {
                BookingId = b.Id, Amount = manual, CurrencyCode = b.CurrencyCode, Percent = percent,
                Status = RefundStatus.Manual, InitiatedBy = who, InitiatedByUserId = byUserId, Reason = reason,
            });
            b.PaymentStatus = PaymentStatus.Refunded;
            return new Result(manual, b.CurrencyCode, true, false);
        }

        var ids = payments.Select(p => p.Id).ToList();
        var done = await _db.Refunds.Where(r => r.PaymentId != null && ids.Contains(r.PaymentId.Value) && r.Status != RefundStatus.Failed)
            .GroupBy(r => r.PaymentId!.Value).Select(g => new { g.Key, Sum = g.Sum(r => r.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        var refundable = payments.Sum(p => p.Amount - done.GetValueOrDefault(p.Id));
        var amount = Math.Round(refundable * percent / 100m, 2);
        if (amount <= 0) return Result.None(b.CurrencyCode);

        var remaining = amount;
        var failed = false;
        foreach (var p in payments)
        {
            var part = Math.Min(remaining, p.Amount - done.GetValueOrDefault(p.Id));
            if (part <= 0) continue;
            remaining -= part;
            var refund = new Refund
            {
                BookingId = b.Id, PaymentId = p.Id, Amount = part, CurrencyCode = p.CurrencyCode, Percent = percent,
                InitiatedBy = who, InitiatedByUserId = byUserId, Reason = reason,
            };
            await SendAsync(refund, p, ct);
            failed |= refund.Status == RefundStatus.Failed;
            _db.Refunds.Add(refund);
            if (remaining <= 0) break;
        }
        b.PaymentStatus = PaymentStatus.Refunded;
        return new Result(amount, b.CurrencyCode, false, failed);
    }

    /// <summary>Asks Razorpay to refund; on success adds a negative payment row (the refund in the payments list).</summary>
    private async Task SendAsync(Refund refund, Payment p, CancellationToken ct)
    {
        if (!_rzp.Enabled)
        {
            refund.Status = RefundStatus.Failed;
            refund.FailureReason = "Razorpay is not set up on the server.";
            return;
        }
        try
        {
            var res = await _rzp.RefundAsync(p.TransactionRef, GatewaySubunits(refund.Amount, p),
                new Dictionary<string, string> { ["booking_id"] = refund.BookingId.ToString(), ["reason"] = Truncate(refund.Reason, 250) }, ct);
            refund.GatewayRefundId = res["id"]?.ToString();
            refund.Status = res["status"]?.ToString() == "processed" ? RefundStatus.Processed : RefundStatus.Pending;
            if (refund.Status == RefundStatus.Processed) refund.ProcessedAt = DateTime.UtcNow;
            refund.FailureReason = null;
            _db.Payments.Add(new Payment
            {
                BookingId = refund.BookingId, Amount = -refund.Amount, CurrencyCode = p.CurrencyCode, Method = PaymentMethod.Online,
                Status = PaymentStatus.Refunded, TransactionRef = refund.GatewayRefundId ?? $"RFD{DateTime.UtcNow:yyyyMMddHHmmss}",
            });
        }
        catch (Exception ex) when (ex is RazorpayException or HttpRequestException or TaskCanceledException)
        {
            refund.Status = RefundStatus.Failed;
            refund.FailureReason = Truncate(ex.Message, 500);
            _log.LogError("Razorpay refund of {Amount} for booking {Booking} (payment {Payment}) failed: {Message}",
                refund.Amount, refund.BookingId, p.TransactionRef, ex.Message);
            var admins = await _db.Users.Where(u => u.Role == UserRole.Admin).Select(u => u.Id).ToListAsync(ct);
            foreach (var a in admins)
                _notify.Add(a, "Refund failed ⚠", $"Refund of {refund.CurrencyCode} {refund.Amount:N2} for booking {refund.BookingId} failed: {refund.FailureReason}. Retry it under Refunds.", "/admin/refunds");
        }
    }

    /// <summary>
    /// The refund in what Razorpay charged: the same currency as the booking, or, when the payment was charged in rupees
    /// instead, the same share of the rupee amount (rounded down, so partial refunds never add up to more than was paid).
    /// </summary>
    private static long GatewaySubunits(decimal amount, Payment p)
    {
        if (p.GatewayCurrency == null || p.GatewayAmount is not > 0 || p.Amount <= 0)
            return RazorpayService.ToSubunits(amount, p.CurrencyCode);
        var share = amount >= p.Amount ? p.GatewayAmount.Value
            : Math.Round(p.GatewayAmount.Value * amount / p.Amount, 2, MidpointRounding.ToZero);
        return RazorpayService.ToSubunits(share, p.GatewayCurrency);
    }

    /// <summary>Gives back one whole online payment (e.g. a second payment for a booking that was already paid).</summary>
    public async Task<Refund> RefundPaymentAsync(Booking b, Payment p, RefundInitiator who, string reason, CancellationToken ct = default)
    {
        var refund = new Refund
        {
            BookingId = b.Id, PaymentId = p.Id, Amount = p.Amount, CurrencyCode = p.CurrencyCode, Percent = 100,
            InitiatedBy = who, Reason = Truncate(reason, 500),
        };
        await SendAsync(refund, p, ct);
        _db.Refunds.Add(refund);
        return refund;
    }

    /// <summary>Tries a failed Razorpay refund again (Super Admin).</summary>
    public async Task RetryAsync(Refund refund, CancellationToken ct = default)
    {
        if (refund.Status != RefundStatus.Failed || refund.PaymentId == null) return;
        var p = await _db.Payments.FirstAsync(x => x.Id == refund.PaymentId, ct);
        await SendAsync(refund, p, ct);
        if (refund.Status != RefundStatus.Failed)
        {
            var b = await _db.Bookings.FirstAsync(x => x.Id == refund.BookingId, ct);
            b.PaymentStatus = PaymentStatus.Refunded;
        }
    }

    /// <summary>refund.processed / refund.failed webhook: updates the refund and tells the customer.</summary>
    public async Task<bool> ApplyWebhookAsync(JsonNode? entity, CancellationToken ct)
    {
        var id = entity?["id"]?.ToString();
        var status = entity?["status"]?.ToString();
        if (string.IsNullOrEmpty(id)) return false;
        var refund = await _db.Refunds.Include(r => r.Booking).FirstOrDefaultAsync(r => r.GatewayRefundId == id, ct);
        if (refund == null) return false;
        if (status == "processed" && refund.Status != RefundStatus.Processed)
        {
            refund.Status = RefundStatus.Processed;
            refund.ProcessedAt = DateTime.UtcNow;
            _notify.Add(refund.Booking!.UserId, "Refund processed 💸",
                $"{refund.CurrencyCode} {refund.Amount:N2} for booking #{refund.Booking.BookingNumber} has been sent back to your account. Banks can take a few days to show it.",
                "/bookings");
            _sms.ToUser(refund.Booking.UserId, SmsKind.BookingCustomer,
                $"X-Zone: Refund of {SmsText.Money(refund.CurrencyCode, refund.Amount)} for booking #{refund.Booking.BookingNumber} has been sent to your account.");
        }
        else if (status == "failed" && refund.Status != RefundStatus.Failed)
        {
            refund.Status = RefundStatus.Failed;
            refund.FailureReason = "Razorpay could not complete the refund.";
            // the refund did not happen: take its negative payment row out again
            var row = await _db.Payments.FirstOrDefaultAsync(p => p.TransactionRef == id && p.Status == PaymentStatus.Refunded, ct);
            if (row != null) _db.Payments.Remove(row);
            var admins = await _db.Users.Where(u => u.Role == UserRole.Admin).Select(u => u.Id).ToListAsync(ct);
            foreach (var a in admins)
                _notify.Add(a, "Refund failed ⚠", $"Razorpay could not complete refund {id} ({refund.CurrencyCode} {refund.Amount:N2}, booking #{refund.Booking!.BookingNumber}). Retry it under Refunds.", "/admin/refunds");
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private static string Truncate(string s, int max) => s.Length > max ? s[..max] : s;
}

/// <summary>
/// Finishes a paid Razorpay booking order: makes sure the payment is captured and belongs to the order, records
/// it and confirms the booking (advance paid, or paid in full). A payment that arrives after the booking was
/// cancelled restores the slot when it is still free, otherwise it is refunded in full at once.
/// Safe to call twice for the same order (browser and webhook).
/// </summary>
public class RazorpayBookingPayments
{
    private readonly AppDbContext _db;
    private readonly RazorpayService _rzp;
    private readonly BookingService _booking;
    private readonly RefundService _refunds;
    private readonly NotificationService _notify;
    private readonly ILogger<RazorpayBookingPayments> _log;

    public RazorpayBookingPayments(AppDbContext db, RazorpayService rzp, BookingService booking, RefundService refunds,
        NotificationService notify, ILogger<RazorpayBookingPayments> log)
    {
        _db = db;
        _rzp = rzp;
        _booking = booking;
        _refunds = refunds;
        _notify = notify;
        _log = log;
    }

    public record Outcome(bool Ok, string Message, int? BookingId = null, bool AlreadyDone = false);

    /// <param name="expectedUserId">The signed-in payer (website / app), or null for the webhook.</param>
    public async Task<Outcome> CompleteAsync(string orderId, string paymentId, int? expectedUserId, CancellationToken ct)
    {
        if (await Recorded(orderId, ct) is { } done) return new Outcome(true, "Payment already recorded.", done.BookingId, true);

        var order = await _rzp.GetOrderAsync(orderId, ct);
        var notes = order["notes"] as JsonObject;
        int? Note(string k) => int.TryParse(notes?[k]?.ToString(), out var v) ? v : null;
        var bookingId = Note("booking_id");
        var userId = Note("user_id");
        if (notes?["purpose"]?.ToString() != "booking" || bookingId == null || userId == null)
            return new Outcome(false, "This payment is not for an X-Zone booking.");
        if (expectedUserId != null && expectedUserId != userId)
            return new Outcome(false, "This payment belongs to another account.");

        var currency = order["currency"]!.GetValue<string>();
        var amount = order["amount"]!.GetValue<long>();
        var payment = await _rzp.GetPaymentAsync(paymentId, ct);
        if (payment["order_id"]?.ToString() != orderId) return new Outcome(false, "The payment does not match the order.");
        var status = payment["status"]?.ToString();
        if (status == "authorized")
        {
            payment = await _rzp.CaptureAsync(paymentId, amount, currency, ct);
            status = payment["status"]?.ToString();
        }
        if (status != "captured") return new Outcome(false, $"The payment is {status ?? "not complete"}. If money was taken, Razorpay returns it automatically.");
        if (payment["amount"]?.GetValue<long>() != amount || payment["currency"]?.ToString() != currency)
            return new Outcome(false, "The amount paid does not match the booking. Please contact X-Zone support.");

        var b = await _db.Bookings.Include(x => x.Facility!).ThenInclude(f => f.Provider)
            .FirstOrDefaultAsync(x => x.Id == bookingId && x.UserId == userId, ct);
        if (b == null)
        {
            _log.LogError("Razorpay payment {Payment} (order {Order}) captured but booking {Booking} not found: refund it in Razorpay.", paymentId, orderId, bookingId);
            return new Outcome(false, "Payment received, but the booking could not be found. X-Zone support will refund it.");
        }

        // The booking keeps its own currency. When Razorpay charged rupees instead (the venue's currency was refused),
        // the order notes carry the amount in the booking's currency; the rupees are kept as the gateway amount.
        var charged = RazorpayService.FromSubunits(amount, currency);
        var paid = charged;
        decimal? gatewayAmount = null;
        string? gatewayCurrency = null;
        if (!string.Equals(currency, b.CurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            if (!string.Equals(notes?["local_currency"]?.ToString(), b.CurrencyCode, StringComparison.OrdinalIgnoreCase) ||
                !decimal.TryParse(notes?["local_amount"]?.ToString(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out paid))
            {
                _log.LogError("Razorpay payment {Payment} (order {Order}) is in {Currency} but booking {Booking} is in {BookingCurrency}: refund or match it by hand.",
                    paymentId, orderId, currency, b.Id, b.CurrencyCode);
                return new Outcome(false, "The payment currency does not match the booking. Please contact X-Zone support.", b.Id);
            }
            gatewayAmount = charged;
            gatewayCurrency = currency;
        }
        currency = b.CurrencyCode;
        var row = new Payment
        {
            BookingId = b.Id, Amount = paid, CurrencyCode = b.CurrencyCode, Method = PaymentMethod.Online,
            Status = PaymentStatus.Paid, TransactionRef = paymentId, GatewayOrderId = orderId,
            GatewayAmount = gatewayAmount, GatewayCurrency = gatewayCurrency,
        };
        _db.Payments.Add(row);

        // A second payment for a booking that is already paid (e.g. Checkout opened twice): record it and give it back
        if (b.PaymentStatus is PaymentStatus.AdvancePaid or PaymentStatus.Paid or PaymentStatus.Refunded)
        {
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                _db.ChangeTracker.Clear();
                if (await Recorded(orderId, CancellationToken.None) is { } other)
                    return new Outcome(true, "Payment already recorded.", other.BookingId, true);
                throw;
            }
            var extra = await _refunds.RefundPaymentAsync(b, row, RefundInitiator.System,
                "Duplicate payment: this booking had already been paid", ct);
            _notify.Add(b.UserId, "Duplicate payment refunded",
                $"Booking #{b.BookingNumber} was already paid, so your extra payment of {currency} {paid:N2} is being refunded (5-7 working days).", "/bookings");
            await _db.SaveChangesAsync(ct);
            _log.LogWarning("Duplicate Razorpay payment {Payment} for booking {Booking}: refund {Status}.", paymentId, b.Id, extra.Status);
            return new Outcome(false, "This booking was already paid, so this payment is being refunded in full (5-7 working days).", b.Id);
        }

        b.PaymentMethod = PaymentMethod.Online;
        b.PaymentReference = paymentId;
        b.PaymentSubmittedAt = DateTime.UtcNow;

        try
        {
            // Paid after the payment window ran out: keep the booking if the slot is still free
            var usable = b.BookingStatus != BookingStatus.Cancelled ||
                         (b.CancelReason == BookingService.ExpiredReason && b.PaidAmount == 0 &&
                          await _booking.TryRestoreExpiredAsync(b, BookingStatus.Confirmed, PaymentStatus.Pending));
            b.PaidAmount += paid;

            if (!usable)
            {
                await _db.SaveChangesAsync(ct);
                var r = await _refunds.RefundBookingAsync(b, 100, RefundInitiator.System, null,
                    "Paid after the booking was cancelled or the slot was taken", ct);
                _notify.Add(b.UserId, "Payment refunded",
                    $"Your payment for #{b.BookingNumber} arrived after the booking was cancelled or the slot was taken. " +
                    $"{currency} {r.Amount:N2} is being refunded to you (5-7 working days).", "/bookings");
                await _db.SaveChangesAsync(ct);
                return new Outcome(false, "This booking was no longer available, so your payment is being refunded in full (5-7 working days).", b.Id);
            }

            b.PaymentStatus = b.PaidAmount >= b.FinalAmount ? PaymentStatus.Paid : PaymentStatus.AdvancePaid;
            b.PaymentRejectReason = null;
            if (b.BookingStatus == BookingStatus.Pending) b.BookingStatus = BookingStatus.Confirmed;
            _booking.NotifyConfirmed(b, b.Facility!);
            if (b.PaymentStatus == PaymentStatus.AdvancePaid)
                _notify.Add(b.UserId, "Advance paid ✔",
                    $"We received your advance of {currency} {paid:N2} for #{b.BookingNumber}. Pay the balance of {currency} {b.FinalAmount - b.PaidAmount:N2} at the venue.",
                    "/bookings");
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // the webhook and the browser finished the same order at the same moment: the other one won
            _db.ChangeTracker.Clear();
            if (await Recorded(orderId, CancellationToken.None) is { } other)
                return new Outcome(true, "Payment already recorded.", other.BookingId, true);
            throw;
        }
        _log.LogInformation("Razorpay payment {Payment} (order {Order}): booking {Booking} {Status}.", paymentId, orderId, b.Id, b.PaymentStatus);
        return new Outcome(true, b.PaymentStatus == PaymentStatus.Paid ? "Payment received. Your booking is confirmed." :
            "Advance received. Your booking is confirmed; pay the balance at the venue.", b.Id);
    }

    private Task<Payment?> Recorded(string orderId, CancellationToken ct) =>
        _db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.GatewayOrderId == orderId, ct);
}

/// <summary>
/// What X-Zone owes each venue from online (Razorpay) booking money. The platform collects the money,
/// keeps its commission, and pays the venue its share (recorded as ProviderSettlements).
/// Money for bookings still to come is "held" until the booking date has passed (it may still be refunded).
/// </summary>
public static class SettlementLedger
{
    public record Summary(
        int ProviderId, string ProviderName, string CurrencyCode,
        decimal CollectedOnline, decimal Refunded, decimal Commission,
        decimal VenueShareAvailable, decimal VenueShareHeld, decimal Settled, decimal BalanceDue);

    private record Row(int ProviderId, int BookingId, BookingStatus Status, DateOnly Date, decimal CommissionAmount,
        decimal CommissionPercent, decimal Paid, decimal Refunded);

    public static async Task<List<Summary>> ForAsync(AppDbContext db, int? providerId, CancellationToken ct = default)
    {
        var paid = await db.Payments.AsNoTracking()
            .Where(p => p.Method == PaymentMethod.Online && p.Status == PaymentStatus.Paid && p.Amount > 0 && p.GatewayOrderId != null &&
                        (providerId == null || p.Booking!.ProviderId == providerId))
            .GroupBy(p => p.BookingId).Select(g => new { BookingId = g.Key, Sum = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => x.BookingId, x => x.Sum, ct);
        var refunded = await db.Refunds.AsNoTracking()
            .Where(r => r.PaymentId != null && r.Status != RefundStatus.Failed && (providerId == null || r.Booking!.ProviderId == providerId))
            .GroupBy(r => r.BookingId).Select(g => new { BookingId = g.Key, Sum = g.Sum(r => r.Amount) })
            .ToDictionaryAsync(x => x.BookingId, x => x.Sum, ct);
        var ids = paid.Keys.ToList();
        var bookings = await db.Bookings.AsNoTracking().Where(b => ids.Contains(b.Id))
            .Select(b => new { b.Id, b.ProviderId, b.BookingStatus, b.BookingDate, b.CommissionAmount, b.CommissionPercent })
            .ToListAsync(ct);
        var rows = bookings.Select(b => new Row(b.ProviderId, b.Id, b.BookingStatus, b.BookingDate, b.CommissionAmount, b.CommissionPercent,
            paid[b.Id], refunded.GetValueOrDefault(b.Id))).ToList();

        var settled = await db.ProviderSettlements.AsNoTracking()
            .Where(s => providerId == null || s.ProviderId == providerId)
            .GroupBy(s => s.ProviderId).Select(g => new { ProviderId = g.Key, Sum = g.Sum(s => s.Amount) })
            .ToDictionaryAsync(x => x.ProviderId, x => x.Sum, ct);

        var providerIds = rows.Select(r => r.ProviderId).Concat(settled.Keys).Distinct().ToList();
        if (providerId != null && !providerIds.Contains(providerId.Value)) providerIds.Add(providerId.Value);
        var providers = await db.Providers.AsNoTracking().Where(p => providerIds.Contains(p.Id))
            .Select(p => new { p.Id, p.BusinessName, p.CurrencyCode, Tz = p.Country != null ? p.Country.Timezone : null })
            .ToListAsync(ct);

        return providers.Select(p =>
        {
            var today = DateOnly.FromDateTime(BookingService.NowIn(p.Tz));
            var mine = rows.Where(r => r.ProviderId == p.Id).ToList();
            decimal available = 0, held = 0, commission = 0;
            foreach (var r in mine)
            {
                var net = r.Paid - r.Refunded;
                // active bookings: the platform keeps its full commission (the balance is paid at the venue);
                // cancelled bookings: commission only on the money that was not refunded
                var c = r.Status == BookingStatus.Cancelled ? Math.Round(net * r.CommissionPercent / 100m, 2) : r.CommissionAmount;
                commission += c;
                var share = net - c;
                if (r.Status is BookingStatus.Cancelled or BookingStatus.Completed || r.Date < today) available += share;
                else held += share;
            }
            var paidOut = settled.GetValueOrDefault(p.Id);
            return new Summary(p.Id, p.BusinessName, p.CurrencyCode,
                mine.Sum(r => r.Paid), mine.Sum(r => r.Refunded), commission, available, held, paidOut, available - paidOut);
        }).OrderByDescending(s => s.BalanceDue).ToList();
    }
}
