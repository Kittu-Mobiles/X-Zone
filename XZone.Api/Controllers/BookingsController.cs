using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.DTOs;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

[Authorize]
[Route("api/bookings")]
public class BookingsController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly BookingService _booking;
    private readonly NotificationService _notify;
    private readonly FileStorageService _files;
    private readonly AppFlags _flags;

    public BookingsController(AppDbContext db, BookingService booking, NotificationService notify, FileStorageService files, AppFlags flags)
    {
        _db = db;
        _booking = booking;
        _notify = notify;
        _files = files;
        _flags = flags;
    }

    /// <summary>Price check before booking (also validates slot rules and coupon).</summary>
    [HttpPost("quote")]
    public async Task<IActionResult> Quote(QuoteRequest req)
    {
        var (quote, error) = await _booking.QuoteAsync(req, CurrentUserId);
        return quote == null ? Fail(error!) : Ok(quote);
    }

    [Authorize(Roles = "User")]
    [HttpPost]
    public async Task<IActionResult> Create(CreateBookingRequest req)
    {
        await _booking.ExpireStaleAsync();
        var (booking, error) = await _booking.CreateAsync(CurrentUserId, req);
        if (booking == null) return Fail(error!, 409);
        var dto = await _db.Bookings.Where(b => b.Id == booking.Id).Select(BookingDto.Projection).FirstAsync();
        return Ok(dto);
    }

    [HttpGet("my")]
    public async Task<IActionResult> My([FromQuery] string? filter)
    {
        await _booking.ExpireStaleAsync();
        var list = await _db.Bookings.Where(b => b.UserId == CurrentUserId)
            .OrderByDescending(b => b.BookingDate).ThenByDescending(b => b.StartTime)
            .Select(BookingDto.Projection)
            .ToListAsync();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        list = (filter ?? "").ToLowerInvariant() switch
        {
            "upcoming" => list.Where(b => b.BookingDate >= today &&
                                          (b.BookingStatus == BookingStatus.Confirmed || b.BookingStatus == BookingStatus.Pending)).ToList(),
            "past" => list.Where(b => b.BookingDate < today || b.BookingStatus == BookingStatus.Completed).ToList(),
            "cancelled" => list.Where(b => b.BookingStatus == BookingStatus.Cancelled).ToList(),
            _ => list,
        };
        return Ok(list);
    }

    private async Task<(BookingDto? dto, IActionResult? error)> LoadAuthorized(int id)
    {
        var dto = await _db.Bookings.Where(b => b.Id == id).Select(BookingDto.Projection).FirstOrDefaultAsync();
        if (dto == null) return (null, Fail("Booking not found.", 404));

        var allowed = CurrentRole == "Admin" || dto.UserId == CurrentUserId;
        if (!allowed && CurrentRole == "Provider")
            allowed = await _db.Providers.AnyAsync(p => p.Id == dto.ProviderId && p.UserId == CurrentUserId);
        if (!allowed) return (null, Fail("You do not have access to this booking.", 403));
        return (dto, null);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var (dto, error) = await LoadAuthorized(id);
        return error ?? Ok(dto);
    }

    // ================================================================ Razorpay (the only way new bookings are paid)
    public record RazorpayVerifyRequest(string OrderId, string PaymentId, string Signature);

    /// <summary>
    /// Creates a Razorpay order for what is due now (the venue's advance %, or the full amount) and returns what
    /// Razorpay Checkout needs. The booking keeps its slot for the payment window (PendingPaymentHoldMinutes).
    /// </summary>
    [Authorize(Roles = "User")]
    [HttpPost("{id:int}/razorpay/order")]
    public async Task<IActionResult> RazorpayOrder(int id, [FromServices] RazorpayService rzp, CancellationToken ct)
    {
        if (!rzp.Enabled) return Fail("Online payment is not set up yet. Please try again later.", 503);
        var b = await _db.Bookings.Include(x => x.Facility!).ThenInclude(f => f.Provider!).ThenInclude(p => p.Country)
            .Include(x => x.User)
            .FirstOrDefaultAsync(x => x.Id == id && x.UserId == CurrentUserId, ct);
        if (b == null) return Fail("Booking not found.", 404);
        if (b.BookingStatus == BookingStatus.Cancelled) return Fail("This booking was cancelled. Please book again.");
        if (b.PaymentMethod != PaymentMethod.Online) return Fail("This booking is not paid online.");
        if (b.PaymentStatus != PaymentStatus.Pending) return Fail("This booking is already paid.");
        var settings = await _booking.GetSettingsAsync();
        if (!BookingService.IsBlocking(b, settings.PendingPaymentHoldMinutes))
            return Fail("The payment window has expired. Please book the slot again.");

        var due = (b.AdvanceAmount > 0 ? b.AdvanceAmount : b.FinalAmount) - b.PaidAmount;
        var currency = b.CurrencyCode.ToUpperInvariant();
        if (RazorpayService.ToSubunits(due, currency) < 100) return Fail("This amount is too small to pay online.");
        // the venue's country rate, used only if Razorpay refuses the venue's currency (then the customer pays in rupees)
        var rate = b.Facility!.Provider!.Country is { } venueCountry ? PlanCatalog.RateOf(venueCountry) : null;

        RazorpayService.ChargedOrder charged;
        try
        {
            charged = await rzp.CreateOrderInAsync(due, currency, rate, $"bk-{b.Id}-{DateTime.UtcNow:yyMMddHHmmss}",
                new Dictionary<string, string>
                {
                    ["purpose"] = "booking",
                    ["booking_id"] = b.Id.ToString(),
                    ["booking_number"] = b.BookingNumber,
                    ["user_id"] = b.UserId.ToString(),
                    ["provider_id"] = b.ProviderId.ToString(),
                }, ct);
        }
        catch (RazorpayException ex)
        {
            return Fail($"Could not start the payment: {ex.Message}", 502);
        }
        catch (HttpRequestException)
        {
            return Fail("Could not reach Razorpay. Please try again in a minute.", 502);
        }

        var hold = b.CreatedAt.AddMinutes(settings.PendingPaymentHoldMinutes);
        return Ok(new
        {
            KeyId = rzp.KeyId,
            OrderId = charged.Order["id"]!.GetValue<string>(),
            // what Razorpay Checkout charges (rupees when the venue's currency could not be charged)
            Amount = charged.Subunits,
            Currency = charged.Currency,
            charged.Converted,
            ChargedAmount = charged.Amount,
            Name = "X-Zone",
            Description = $"{b.Facility!.Name} · {b.BookingDate:dd MMM} {BookingService.Fmt(b.StartTime)}" +
                          (due < b.FinalAmount ? " · advance" : ""),
            Prefill = new { Name = b.User!.FullName, b.User.Email, Contact = b.User.Mobile },
            AmountDue = due,
            AdvanceAmount = b.AdvanceAmount,
            BalanceAtVenue = b.FinalAmount - b.PaidAmount - due,
            ExpiresAt = DateTime.SpecifyKind(hold, DateTimeKind.Utc),
        });
    }

    /// <summary>After Razorpay Checkout succeeds: checks the signature and the payment with Razorpay, then confirms the booking.</summary>
    [Authorize(Roles = "User")]
    [HttpPost("{id:int}/razorpay/verify")]
    public async Task<IActionResult> RazorpayVerify(int id, RazorpayVerifyRequest req, [FromServices] RazorpayService rzp,
        [FromServices] RazorpayBookingPayments payments, CancellationToken ct)
    {
        if (!rzp.Enabled) return Fail("Online payment is not set up.", 503);
        // only the customer who made the booking (the payment's notes are checked again in CompleteAsync)
        if (!await _db.Bookings.AnyAsync(x => x.Id == id && x.UserId == CurrentUserId, ct)) return Fail("Booking not found.", 404);
        if (string.IsNullOrWhiteSpace(req.OrderId) || string.IsNullOrWhiteSpace(req.PaymentId) || string.IsNullOrWhiteSpace(req.Signature) ||
            !rzp.CheckoutSignatureValid(req.OrderId.Trim(), req.PaymentId.Trim(), req.Signature))
            return Fail("The payment could not be verified. If money was taken, contact X-Zone support with the Razorpay payment ID.");
        try
        {
            var r = await payments.CompleteAsync(req.OrderId.Trim(), req.PaymentId.Trim(), CurrentUserId, ct);
            if (r.BookingId != null && r.BookingId != id) return Fail("This payment is for another booking.");
            if (!r.Ok) return Fail(r.Message);
            var dto = await _db.Bookings.Where(x => x.Id == id).Select(BookingDto.Projection).FirstAsync(ct);
            return Ok(new { r.Message, Booking = dto });
        }
        catch (RazorpayException ex) when (ex.Status is 400 or 404)
        {
            return Fail("Razorpay has no such payment for this order. If money was taken, contact X-Zone support with the Razorpay payment ID.");
        }
        catch (Exception ex) when (ex is RazorpayException or HttpRequestException)
        {
            return Fail("Payment received but we could not confirm it with Razorpay just now. Your booking will be confirmed automatically in a few minutes.", 502);
        }
    }

    // ================================================================ cancellation + refunds
    /// <summary>What the customer gets back if they cancel now (the venue's cancellation policy).</summary>
    [HttpGet("{id:int}/cancel-preview")]
    public async Task<IActionResult> CancelPreview(int id, [FromServices] RefundService refunds, CancellationToken ct)
    {
        var b = await _db.Bookings.Include(x => x.Facility!).ThenInclude(f => f.Provider!).ThenInclude(p => p.Country)
            .FirstOrDefaultAsync(x => x.Id == id && x.UserId == CurrentUserId, ct);
        if (b == null) return Fail("Booking not found.", 404);
        var p = b.Facility!.Provider!;
        var (percent, hours) = CustomerRefund(b);
        var online = await refunds.RefundableOnlineAsync(b.Id, ct);
        var direct = online == 0 && b.PaymentMethod == PaymentMethod.DirectUpi ? b.PaidAmount : 0;
        var paid = online + direct;
        return Ok(new
        {
            CanCancel = b.BookingStatus is BookingStatus.Pending or BookingStatus.Confirmed && hours > 0,
            HoursBeforeStart = Math.Round(hours, 1),
            Paid = paid,
            RefundPercent = paid > 0 ? percent : 0,
            RefundAmount = Math.Round(paid * percent / 100m, 2),
            b.CurrencyCode,
            RefundedByVenue = direct > 0,
            Policy = CancellationPolicy.Describe(p),
        });
    }

    private static (decimal Percent, double HoursBefore) CustomerRefund(Booking b)
    {
        var p = b.Facility!.Provider!;
        var now = BookingService.NowIn(p.Country?.Timezone);
        var hours = (b.BookingDate.ToDateTime(b.StartTime) - now).TotalHours;
        return (CancellationPolicy.CustomerRefundPercent(p, hours), hours);
    }

    [HttpPost("{id:int}/cancel")]
    public async Task<IActionResult> Cancel(int id, CancelBookingRequest req, [FromServices] RefundService refunds, [FromServices] SmsQueue sms, CancellationToken ct)
    {
        var b = await _db.Bookings
            .Include(x => x.Facility!).ThenInclude(f => f.Provider!).ThenInclude(p => p.Country)
            .FirstOrDefaultAsync(x => x.Id == id && x.UserId == CurrentUserId, ct);
        if (b == null) return Fail("Booking not found.", 404);
        if (b.BookingStatus is BookingStatus.Cancelled or BookingStatus.Completed)
            return Fail($"Booking is already {b.BookingStatus}.");

        var (percent, hours) = CustomerRefund(b);
        if (hours <= 0) return Fail("You cannot cancel a booking that has already started.");

        b.BookingStatus = BookingStatus.Cancelled;
        b.CancelReason = string.IsNullOrWhiteSpace(req.Reason) ? "Cancelled by user" : req.Reason;
        b.CancelledAt = DateTime.UtcNow;
        var r = await refunds.RefundBookingAsync(b, percent, RefundInitiator.Customer, CurrentUserId,
            $"Cancelled by the customer {Math.Round(hours, 1)} h before the start ({percent:0.##}% refund under the venue's policy). {b.CancelReason}", ct);
        // unpaid booking: nothing to refund
        if (r.Amount == 0 && b.PaymentStatus == PaymentStatus.Pending) b.PaymentStatus = PaymentStatus.Failed;

        var money = r.Amount > 0 ? $" {b.CurrencyCode} {r.Amount:N2} ({percent:0.##}%)" : "";
        _notify.Add(b.Facility!.Provider!.UserId, "Booking cancelled",
            $"Booking #{b.BookingNumber} for {b.Facility.Name} on {b.BookingDate:dd MMM yyyy} was cancelled by the customer." +
            (r.Manual ? $" The customer paid you directly - please refund{money} to them and mark it done under Refunds." :
             r.Amount > 0 ? $" X-Zone is refunding{money} to the customer." : ""),
            "/provider/bookings");
        _notify.Add(b.UserId, "Booking cancelled",
            $"Your booking #{b.BookingNumber} was cancelled." +
            (r.Manual ? $" The venue will refund{money} to you directly." :
             r.Failed ? $" Your refund of{money} is delayed; X-Zone support is on it." :
             r.Amount > 0 ? $" A refund of{money} has been started; it reaches your account in 5-7 working days." :
             b.PaidAmount > 0 ? " Under the venue's cancellation policy no refund is due this close to the start." : ""),
            "/bookings");
        await _db.SaveChangesAsync(ct);
        sms.ToUser(b.UserId, SmsKind.BookingCustomer,
            $"X-Zone: Booking #{b.BookingNumber} ({b.Facility.Name}, {SmsText.When(b)}) is cancelled." +
            (r.Manual ? $" The venue will refund {SmsText.Money(b.CurrencyCode, r.Amount)} to you." :
             r.Amount > 0 ? $" Refund of {SmsText.Money(b.CurrencyCode, r.Amount)} started (5-7 working days)." : ""));
        sms.ToUser(b.Facility.Provider.UserId, SmsKind.BookingVenue,
            $"X-Zone: Booking #{b.BookingNumber} ({b.Facility.Name}, {SmsText.When(b)}) was cancelled by the customer." +
            (r.Manual ? $" Please refund {SmsText.Money(b.CurrencyCode, r.Amount)} to them." : ""));

        return Ok(await _db.Bookings.Where(x => x.Id == id).Select(BookingDto.Projection).FirstAsync(ct));
    }

    /// <summary>The signed-in customer's refunds, newest first.</summary>
    [Authorize(Roles = "User")]
    [HttpGet("refunds")]
    public async Task<IActionResult> MyRefunds([FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize) =>
        Ok(await _db.Refunds.AsNoTracking().Where(r => r.Booking!.UserId == CurrentUserId)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Select(RefundDto.Projection).ToPageAsync(page, pageSize));

    /// <summary>Refunds of one booking (customer, its venue or an admin).</summary>
    [HttpGet("{id:int}/refunds")]
    public async Task<IActionResult> BookingRefunds(int id)
    {
        var (_, error) = await LoadAuthorized(id);
        if (error != null) return error;
        return Ok(await _db.Refunds.AsNoTracking().Where(r => r.BookingId == id).OrderBy(r => r.Id)
            .Select(RefundDto.Projection).ToListAsync());
    }

    // ================================================================ direct UPI / bank advance
    /// <summary>Venue's UPI ID / bank details for paying the advance of this booking directly.</summary>
    [HttpGet("{id:int}/payment-info")]
    public async Task<IActionResult> PaymentInfo(int id)
    {
        var b = await _db.Bookings.Include(x => x.Provider).Include(x => x.Facility)
            .FirstOrDefaultAsync(x => x.Id == id && x.UserId == CurrentUserId);
        if (b == null) return Fail("Booking not found.", 404);
        var p = b.Provider!;
        if (!p.AcceptsDirectPayment) return Fail("This venue does not accept direct payments.");

        var amount = b.AdvanceAmount > 0 ? b.AdvanceAmount : b.FinalAmount;
        var note = $"XZone {b.BookingNumber}";
        string? upiUri = null;
        if (!string.IsNullOrWhiteSpace(p.UpiId))
        {
            upiUri = "upi://pay?pa=" + Uri.EscapeDataString(p.UpiId) +
                     "&pn=" + Uri.EscapeDataString(p.AccountHolderName ?? p.BusinessName) +
                     "&am=" + amount.ToString("0.00", CultureInfo.InvariantCulture) +
                     "&cu=" + Uri.EscapeDataString(b.CurrencyCode) +
                     "&tn=" + Uri.EscapeDataString(note);
        }

        var settings = await _booking.GetSettingsAsync();
        return Ok(new
        {
            BookingId = b.Id,
            b.BookingNumber,
            ProviderName = p.BusinessName,
            FacilityName = b.Facility!.Name,
            b.CurrencyCode,
            b.FinalAmount,
            AdvanceAmount = amount,
            BalanceAmount = b.FinalAmount - amount,
            p.AdvancePercent,
            p.UpiId,
            UpiUri = upiUri,
            p.UpiQrUrl,
            p.AccountHolderName,
            p.BankName,
            p.AccountNumber,
            p.IfscCode,
            p.BranchName,
            p.PaymentInstructions,
            PaymentNote = note,
            HoldMinutes = settings.PendingPaymentHoldMinutes,
            ExpiresAt = DateTime.SpecifyKind(b.CreatedAt, DateTimeKind.Utc).AddMinutes(settings.PendingPaymentHoldMinutes),
        });
    }

    private static string RefNote(Booking b) => string.IsNullOrEmpty(b.PaymentReference) ? "" : $", UTR {b.PaymentReference}";

    /// <summary>Customer uploads the payment receipt (screenshot / PDF, required) after paying the venue directly.</summary>
    [Authorize(Roles = "User")]
    [HttpPost("{id:int}/advance")]
    [RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> SubmitAdvance(int id, [FromForm] string? reference, IFormFile? proof)
    {
        var b = await _db.Bookings.Include(x => x.Provider).Include(x => x.Facility).Include(x => x.PaymentProof)
            .FirstOrDefaultAsync(x => x.Id == id && x.UserId == CurrentUserId);
        if (b == null) return Fail("Booking not found.", 404);
        if (b.PaymentMethod != PaymentMethod.DirectUpi) return Fail("This booking is not a direct-payment booking.");
        if (b.PaymentStatus is PaymentStatus.AdvancePaid or PaymentStatus.Paid) return Fail("Your payment is already confirmed.");

        // The 20-minute payment window may have run out while the customer was paying in their UPI app.
        // That payment must not be lost: if the slot is still free the booking is restored below.
        var settings = await _booking.GetSettingsAsync();
        var windowOver =
            (b.BookingStatus == BookingStatus.Cancelled && b.PaymentStatus == PaymentStatus.Failed && b.CancelReason == BookingService.ExpiredReason) ||
            (b.BookingStatus == BookingStatus.Pending && b.PaymentStatus == PaymentStatus.Pending && !BookingService.IsBlocking(b, settings.PendingPaymentHoldMinutes));
        if (b.BookingStatus == BookingStatus.Cancelled && !windowOver) return Fail("This booking was cancelled. Please book again.");

        // The payment receipt (screenshot / PDF from the UPI or bank app) is required: it carries the amount and UTR.
        if (proof == null || proof.Length == 0)
            return Fail("Please upload your payment receipt (a screenshot or PDF from your UPI / bank app).");
        if (!FileStorageService.IsReceipt(proof.FileName))
            return Fail("Payment receipt must be an image (jpg, png, webp) or a PDF.");
        if (proof.Length > 5_000_000) return Fail("Payment receipt must be under 5 MB.");

        // kept in the database so the venue can open it from any server
        using var ms = new MemoryStream();
        await proof.CopyToAsync(ms);
        if (!FileStorageService.LooksLikeReceipt(ms))
            return Fail("That file doesn't look like a valid image or PDF. Please upload the receipt again.");
        b.PaymentProof ??= new PaymentProof { BookingId = b.Id };
        b.PaymentProof.FileName = Path.GetFileName(proof.FileName);
        b.PaymentProof.ContentType = FileStorageService.ContentTypeFor(proof.FileName);
        b.PaymentProof.Data = ms.ToArray();
        b.PaymentProof.UploadedAt = DateTime.UtcNow;
        if (!string.IsNullOrEmpty(b.PaymentProofUrl))
        {
            _files.Delete(b.PaymentProofUrl);
            b.PaymentProofUrl = null;
        }

        // Older app versions still send a typed UTR; keep it when present.
        b.PaymentReference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        b.PaymentSubmittedAt = DateTime.UtcNow;
        b.PaymentRejectReason = null;
        var paid = b.AdvanceAmount > 0 ? b.AdvanceAmount : b.FinalAmount;

        if (windowOver && !await _booking.TryRestoreExpiredAsync(b))
        {
            // Paid too late and someone else booked the slot: tell the venue to refund, keep the UTR / screenshot on record.
            _notify.Add(b.Provider!.UserId, "Refund needed - late UPI payment",
                $"#{b.BookingNumber} ({b.Facility!.Name}, {b.BookingDate:dd MMM}): the customer paid {b.CurrencyCode} {paid:N2} (receipt attached{RefNote(b)}) " +
                "after the payment window ended and the slot was booked by someone else. Please refund the customer.",
                "/provider/bookings");
            await _db.SaveChangesAsync();
            return Fail($"Your payment window had ended and this slot was booked by someone else. {b.Provider.BusinessName} has been sent your " +
                        $"payment receipt to refund you. You can also call them on {b.Provider.Mobile}.");
        }

        b.PaymentStatus = PaymentStatus.Verifying;
        _notify.Add(b.Provider!.UserId, "Advance payment received - please verify",
            $"#{b.BookingNumber} ({b.Facility!.Name}, {b.BookingDate:dd MMM}): customer paid {b.CurrencyCode} {paid:N2} directly. Payment receipt attached{RefNote(b)}.",
            "/provider/bookings");
        _notify.Add(b.UserId, "Payment submitted", $"{b.Provider.BusinessName} will verify your payment for #{b.BookingNumber} shortly.", "/bookings");
        await _db.SaveChangesAsync();

        return Ok(await _db.Bookings.Where(x => x.Id == id).Select(BookingDto.Projection).FirstAsync());
    }

    /// <summary>
    /// The customer's payment screenshot / PDF, for the customer, the venue owner and admins.
    /// Opened by the app with the login token (it is not a public file).
    /// </summary>
    [HttpGet("{id:int}/payment-proof")]
    public async Task<IActionResult> GetPaymentProof(int id)
    {
        var (b, error) = await LoadAuthorized(id);
        if (error != null) return error;

        var proof = await _db.PaymentProofs.Where(x => x.BookingId == id)
            .Select(x => new { x.Data, x.ContentType }).FirstOrDefaultAsync();
        if (proof != null) return File(proof.Data, proof.ContentType);

        // older bookings: screenshot saved as a file on the server that received the upload
        if (!string.IsNullOrEmpty(b!.PaymentProofUrl))
        {
            var path = _files.PathFor(b.PaymentProofUrl);
            if (path != null && System.IO.File.Exists(path)) return PhysicalFile(path, FileStorageService.ContentTypeFor(path));
            return Fail("This screenshot was saved on another server and is no longer available. Check the UTR in your bank / UPI app instead.", 404);
        }
        return Fail("No payment screenshot was uploaded for this booking.", 404);
    }

    /// <summary>The X-Zone logo (Assets/receipt-logo.png, built into the DLL) as base64, or null if it is missing.</summary>
    private static readonly Lazy<string?> ReceiptLogo = new(() =>
    {
        using var s = typeof(BookingsController).Assembly.GetManifestResourceStream("receipt-logo.png");
        if (s == null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return Convert.ToBase64String(ms.ToArray());
    });

    /// <summary>Downloadable HTML receipt (open in a browser and print / save as PDF).</summary>
    [HttpGet("{id:int}/receipt")]
    public async Task<IActionResult> Receipt(int id)
    {
        var (b, error) = await LoadAuthorized(id);
        if (error != null) return error;

        string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        string M(decimal v) => $"{b!.CurrencyCode} {v.ToString("N2", CultureInfo.InvariantCulture)}";

        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset='utf-8'><title>Receipt ").Append(E(b!.BookingNumber)).Append("</title>");
        sb.Append("<style>body{font-family:Segoe UI,Arial,sans-serif;max-width:640px;margin:32px auto;color:#111}" +
                  ".logo{display:block;height:64px;width:auto;margin:0 0 4px}" +
                  "h1{margin:0;font-size:30px;color:#0a0a0a}h1 b{color:#22d3ee;background:#0a0a0a;padding:0 8px;border-radius:6px}h1 i{color:#0ea5e9;font-style:normal}" +
                  "table{width:100%;border-collapse:collapse;margin-top:16px}" +
                  "td{padding:8px;border-bottom:1px solid #e5e7eb}td:last-child{text-align:right;font-weight:600}" +
                  ".muted{color:#6b7280}.total td{font-size:18px;border-top:2px solid #1b2430}</style></head><body>");
        // the real X-Zone logo, inlined so the receipt still shows it when saved, printed or opened offline
        sb.Append(ReceiptLogo.Value is { } logo
            ? $"<img class='logo' src='data:image/png;base64,{logo}' alt='X-Zone'>"
            : "<h1><b>X</b>-<i>ZONE</i></h1>");
        sb.Append("<p class='muted'>Booking Receipt</p>");
        sb.Append("<table>");
        void Row(string k, string v) => sb.Append("<tr><td>").Append(k).Append("</td><td>").Append(v).Append("</td></tr>");
        Row("Booking No", E(b.BookingNumber));
        Row("Customer", E(b.UserName) + "<br><span class='muted'>" + E(b.UserEmail) + "</span>");
        Row("Venue", E(b.ProviderName) + "<br><span class='muted'>" + E(b.ProviderAddress) + ", " + E(b.City) + "</span>");
        Row("Facility", E(b.FacilityName) + " (" + E(b.CategoryName) + ")");
        Row("Date", b.BookingDate.ToString("dddd, dd MMM yyyy", CultureInfo.InvariantCulture));
        Row("Time", BookingService.Fmt(b.StartTime) + " - " + BookingService.Fmt(b.EndTime));
        if (b.Guests.HasValue) Row("Guests", b.Guests.Value.ToString(CultureInfo.InvariantCulture));
        if (b.MinimumAge.HasValue) Row("Entry", $"{b.MinimumAge}+ only. Carry a valid photo ID.");
        Row("Booking Status", b.BookingStatus.ToString());
        var method = b.PaymentMethod switch
        {
            PaymentMethod.Online => "Online (Razorpay)",
            PaymentMethod.DirectUpi => "UPI / bank to venue",
            _ => "Pay at venue",
        };
        var status = b.PaymentStatus switch
        {
            PaymentStatus.AdvancePaid => "Advance paid",
            PaymentStatus.Verifying => "Being verified",
            _ => b.PaymentStatus.ToString(),
        };
        Row("Payment", $"{method} · {status}");
        if (b.PaymentMethod == PaymentMethod.Online)
        {
            if (!string.IsNullOrEmpty(b.TransactionRef)) Row("Razorpay payment ID", E(b.TransactionRef));
        }
        else
        {
            if (!string.IsNullOrEmpty(b.TransactionRef)) Row("Transaction Ref", E(b.TransactionRef));
            if (!string.IsNullOrEmpty(b.PaymentReference)) Row("UPI / Bank Ref (UTR)", E(b.PaymentReference));
        }
        Row("Amount", M(b.Amount));
        if (b.DiscountAmount > 0) Row("Discount" + (b.CouponCode != null ? $" ({E(b.CouponCode)})" : ""), "- " + M(b.DiscountAmount));
        sb.Append("<tr class='total'><td>Total</td><td>").Append(M(b.FinalAmount)).Append("</td></tr>");
        if (b.PaidAmount > 0 && b.PaidAmount < b.FinalAmount && b.PaymentStatus != PaymentStatus.Refunded)
        {
            Row("Advance paid", M(b.PaidAmount));
            Row("Balance due at venue", M(b.FinalAmount - b.PaidAmount));
        }
        if (b.RefundedAmount > 0) Row("Refunded", M(b.RefundedAmount));
        sb.Append("</table><p class='muted'>Issued ").Append(DateTime.UtcNow.ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture))
          .Append(" UTC · Thank you for booking with X-Zone.</p></body></html>");

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/html", $"receipt-{b.BookingNumber}.html");
    }
}
