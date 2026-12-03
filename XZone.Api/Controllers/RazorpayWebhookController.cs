using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

/// <summary>
/// Razorpay webhook (Dashboard > Account &amp; Settings > Webhooks): URL https://&lt;api-host&gt;/api/razorpay/webhook,
/// events "order.paid", "refund.processed" and "refund.failed", and the same secret as Razorpay:WebhookSecret.
/// Activates the plan / confirms the booking even when the payer closed the browser or app before X-Zone heard back
/// from Razorpay Checkout, and keeps refund statuses up to date.
/// </summary>
[AllowAnonymous]
[Route("api/razorpay/webhook")]
public class RazorpayWebhookController : ApiControllerBase
{
    private readonly RazorpayService _rzp;
    private readonly RazorpayPlanPayments _payments;
    private readonly RazorpayBookingPayments _bookings;
    private readonly RefundService _refunds;
    private readonly ILogger<RazorpayWebhookController> _log;

    public RazorpayWebhookController(RazorpayService rzp, RazorpayPlanPayments payments, RazorpayBookingPayments bookings,
        RefundService refunds, ILogger<RazorpayWebhookController> log)
    {
        _rzp = rzp;
        _payments = payments;
        _bookings = bookings;
        _refunds = refunds;
        _log = log;
    }

    [HttpPost]
    [RequestSizeLimit(1_000_000)]
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        if (!_rzp.WebhookEnabled) return Fail("Razorpay webhook is not set up.", 503);
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(ct);
        var signature = Request.Headers["X-Razorpay-Signature"].ToString();
        if (string.IsNullOrEmpty(signature) || !_rzp.WebhookSignatureValid(body, signature))
        {
            _log.LogWarning("Razorpay webhook with a wrong signature ignored (check Razorpay:WebhookSecret).");
            return Fail("Invalid signature.", 401);
        }

        JsonNode? doc;
        try { doc = JsonNode.Parse(body); }
        catch (System.Text.Json.JsonException) { return Fail("Invalid body."); }

        var evt = doc?["event"]?.ToString();
        if (evt is "refund.processed" or "refund.failed")
        {
            var known = await _refunds.ApplyWebhookAsync(doc?["payload"]?["refund"]?["entity"], ct);
            return Ok(new { refund = known });
        }
        // order.paid carries the order and its payment; payment.captured only the payment
        var payment = doc?["payload"]?["payment"]?["entity"];
        var orderId = doc?["payload"]?["order"]?["entity"]?["id"]?.ToString() ?? payment?["order_id"]?.ToString();
        var paymentId = payment?["id"]?.ToString();
        if (evt is not ("order.paid" or "payment.captured") || string.IsNullOrEmpty(orderId) || string.IsNullOrEmpty(paymentId))
            return Ok(new { ignored = evt });
        // only plan and booking orders made by X-Zone (other Razorpay use is left alone)
        var notes = doc?["payload"]?["order"]?["entity"]?["notes"] ?? payment?["notes"];
        var purpose = notes?["purpose"]?.ToString();
        if (purpose is not ("plan" or "booking")) return Ok(new { ignored = "not an X-Zone payment" });

        try
        {
            var (ok, message) = purpose == "plan"
                ? await _payments.CompleteAsync(orderId, paymentId, null, ct) is var p ? (p.Ok, p.Message) : default
                : await _bookings.CompleteAsync(orderId, paymentId, null, ct) is var b ? (b.Ok, b.Message) : default;
            if (!ok) _log.LogWarning("Razorpay webhook {Event} for order {Order}: {Message}", evt, orderId, message);
            return Ok(new { Ok = ok, Message = message });
        }
        catch (RazorpayException ex) when (ex.Status is 400 or 404)
        {
            // Razorpay does not know this payment / order: retrying will not help
            _log.LogWarning("Razorpay webhook for order {Order}: {Message}", orderId, ex.Message);
            return Ok(new { Ok = false, ex.Message });
        }
        catch (Exception ex) when (ex is RazorpayException or HttpRequestException)
        {
            // 5xx: Razorpay retries the webhook later
            _log.LogWarning("Razorpay webhook for order {Order} could not be finished now: {Message}", orderId, ex.Message);
            return Fail("Try again later.", 503);
        }
    }
}
