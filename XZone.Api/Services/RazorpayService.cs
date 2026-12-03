using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>
/// Razorpay for plan payments and booking payments: the server creates an order for the amount due,
/// the website / app opens Razorpay Checkout (UPI, cards, net banking, wallets), and the plan or booking is
/// finished at once when the payment is verified (signature from the browser, or the "order.paid" webhook).
/// Cancelled bookings are refunded through the refunds API (see RefundService).
/// Uses the "Razorpay" section: KeyId, KeySecret and optional WebhookSecret
/// (the secrets belong in appsettings.Production/Development.json only). Off until KeyId and KeySecret are set.
/// </summary>
public class RazorpayService
{
    public const string GatewayName = "Razorpay";
    private const string LiveApiBase = "https://api.razorpay.com/v1/";
    // Razorpay:ApiBase is only for automated tests against a fake Razorpay; never set it on a real server
    private readonly string ApiBase;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    // Razorpay amounts are in the currency's smallest unit
    private static readonly HashSet<string> ZeroDecimal = new(StringComparer.OrdinalIgnoreCase)
        { "BIF", "CLP", "DJF", "GNF", "ISK", "JPY", "KMF", "KRW", "PYG", "RWF", "UGX", "VND", "VUV", "XAF", "XOF", "XPF" };
    private static readonly HashSet<string> ThreeDecimal = new(StringComparer.OrdinalIgnoreCase)
        { "BHD", "IQD", "JOD", "KWD", "LYD", "OMR", "TND" };

    private readonly ILogger<RazorpayService> _log;

    // from appsettings(.Production).json
    private readonly string? _fileKeyId, _fileKeySecret, _fileWebhookSecret;

    /// <summary>Keys in use: the ones the Super Admin saved on the website, else the settings file.</summary>
    private sealed record Keys(string? KeyId, string? KeySecret, string? WebhookSecret, string Source);
    private volatile Keys _keys;

    public RazorpayService(IConfiguration config, ILogger<RazorpayService> log)
    {
        _log = log;
        _fileKeyId = Clean(config["Razorpay:KeyId"]);
        _fileKeySecret = Clean(config["Razorpay:KeySecret"]);
        _fileWebhookSecret = Clean(config["Razorpay:WebhookSecret"]);
        ApiBase = Clean(config["Razorpay:ApiBase"]) is { } b ? b.TrimEnd('/') + "/" : LiveApiBase;
        _keys = FromFile();
    }

    private Keys FromFile() => new(_fileKeyId, _fileKeySecret, _fileWebhookSecret, "settings file");

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>
    /// Keys saved on the website (PlatformSettings). When the key id and secret are both saved they replace
    /// the settings file; otherwise the settings file is used. The webhook secret falls back on its own.
    /// </summary>
    public void UseSaved(string? keyId, string? keySecret, string? webhookSecret)
    {
        keyId = Clean(keyId);
        keySecret = Clean(keySecret);
        _keys = keyId != null && keySecret != null
            ? new Keys(keyId, keySecret, Clean(webhookSecret) ?? _fileWebhookSecret, "website (Admin > Plan payments)")
            : FromFile() with { WebhookSecret = Clean(webhookSecret) ?? _fileWebhookSecret };
    }

    private string? _keySecret => _keys.KeySecret;
    private string? _webhookSecret => _keys.WebhookSecret;

    /// <summary>Public key the website passes to Razorpay Checkout.</summary>
    public string? KeyId => _keys.KeyId;

    /// <summary>Where the keys in use come from: "website (...)" or "settings file".</summary>
    public string KeySource => _keys.Source;

    /// <summary>The webhook secret, for the Super Admin to copy into the Razorpay Dashboard.</summary>
    public string? WebhookSecret => _keys.WebhookSecret;

    public bool Enabled => KeyId != null && _keySecret != null;

    public bool IsLive => KeyId?.StartsWith("rzp_live_", StringComparison.Ordinal) == true;

    public bool WebhookEnabled => Enabled && _webhookSecret != null;

    /// <summary>Checks a key id + secret with Razorpay before they are saved. Returns null when they work, else the reason.</summary>
    public async Task<string?> TestKeysAsync(string keyId, string keySecret, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, ApiBase + "orders?count=1");
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{keyId}:{keySecret}")));
        try
        {
            using var res = await Http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return null;
            return (int)res.StatusCode == 401
                ? "Razorpay did not accept this Key ID and Key Secret. Copy both again from Razorpay Dashboard > Account & Settings > API Keys."
                : $"Razorpay answered {(int)res.StatusCode}. Please try again.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Could not reach Razorpay from the server: " + ex.Message;
        }
    }

    public static long ToSubunits(decimal amount, string currency) =>
        ZeroDecimal.Contains(currency) ? (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero)
        // three-decimal currencies: Razorpay wants the last digit to be 0
        : ThreeDecimal.Contains(currency) ? (long)(Math.Round(amount, 2, MidpointRounding.AwayFromZero) * 1000)
        :(long)Math.Round(amount * 100, 0, MidpointRounding.AwayFromZero);

    public static decimal FromSubunits(long subunits, string currency) =>
        ZeroDecimal.Contains(currency) ? subunits : ThreeDecimal.Contains(currency) ? subunits / 1000m : subunits / 100m;

    // ------------------------------------------------ Razorpay API
    private HttpRequestMessage Request(HttpMethod method, string path, JsonObject? body = null)
    {
        var req = new HttpRequestMessage(method, ApiBase + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{KeyId}:{_keySecret}")));
        if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return req;
    }

    private async Task<JsonObject> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using (req)
        using (var res = await Http.SendAsync(req, ct))
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                string? description = null;
                try { description = JsonNode.Parse(text)?["error"]?["description"]?.GetValue<string>(); } catch (JsonException) { }
                _log.LogWarning("Razorpay {Method} {Path} failed: {Status} {Body}", req.Method, req.RequestUri?.AbsolutePath, (int)res.StatusCode, text.Length > 500 ? text[..500] : text);
                throw new RazorpayException(description ?? $"Razorpay error {(int)res.StatusCode}", (int)res.StatusCode);
            }
            return JsonNode.Parse(text)!.AsObject();
        }
    }

    /// <summary>Creates a Razorpay order; the notes carry who pays for which plan, so the webhook can finish it alone.</summary>
    public Task<JsonObject> CreateOrderAsync(long amountSubunits, string currency, string receipt, Dictionary<string, string> notes, CancellationToken ct)
    {
        var n = new JsonObject();
        foreach (var (k, v) in notes) n[k] = v;
        return SendAsync(Request(HttpMethod.Post, "orders", new JsonObject
        {
            ["amount"] = amountSubunits,
            ["currency"] = currency,
            ["receipt"] = receipt.Length > 40 ? receipt[..40] : receipt,
            ["payment_capture"] = 1,
            ["notes"] = n,
        }), ct);
    }

    /// <summary>An order and what it actually charges, next to the amount in the payer's own currency.</summary>
    public sealed record ChargedOrder(JsonObject Order, string Currency, long Subunits, decimal Amount,
        bool Converted, string LocalCurrency, decimal LocalAmount);

    // Currencies Razorpay refused lately (International Payments off, or a currency it doesn't take): the next
    // orders in them go straight to rupees for a few hours instead of failing first.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Until, string Reason)> _refused = new();

    /// <summary>Currencies Razorpay refused lately and why (shown to the Super Admin).</summary>
    public IReadOnlyDictionary<string, string> RefusedCurrencies =>
        _refused.Where(kv => kv.Value.Until > DateTime.UtcNow).ToDictionary(kv => kv.Key, kv => kv.Value.Reason);

    /// <summary>
    /// Creates an order for an amount in the payer's currency, so people in any country can pay: first in their own
    /// currency (needs International Payments on the Razorpay account); if Razorpay refuses that currency, the same
    /// value in rupees (with the country's exchange rate, <paramref name="inrPerUnit"/>). Rupee conversions carry
    /// local_amount / local_currency in the notes so the booking keeps its own currency.
    /// </summary>
    public async Task<ChargedOrder> CreateOrderInAsync(decimal localAmount, string localCurrency, decimal? inrPerUnit,
        string receipt, Dictionary<string, string> notes, CancellationToken ct)
    {
        localCurrency = localCurrency.ToUpperInvariant();
        if (localCurrency != "INR" && !(_refused.TryGetValue(localCurrency, out var r) && r.Until > DateTime.UtcNow))
        {
            var sub = ToSubunits(localAmount, localCurrency);
            try
            {
                var o = await CreateOrderAsync(sub, localCurrency, receipt, notes, ct);
                return new ChargedOrder(o, localCurrency, sub, localAmount, false, localCurrency, localAmount);
            }
            catch (RazorpayException ex) when (ex.Status == 400 && inrPerUnit is > 0)
            {
                _refused[localCurrency] = (DateTime.UtcNow.AddHours(6), ex.Message);
                _log.LogWarning("Razorpay refused an order in {Currency} ({Message}); charging the same value in rupees. " +
                                "Turn on International Payments in the Razorpay Dashboard to charge in {Currency}.", localCurrency, ex.Message, localCurrency);
            }
        }
        if (localCurrency == "INR")
        {
            var sub = ToSubunits(localAmount, "INR");
            return new ChargedOrder(await CreateOrderAsync(sub, "INR", receipt, notes, ct), "INR", sub, localAmount, false, "INR", localAmount);
        }
        if (inrPerUnit is not > 0)
            throw new RazorpayException($"Online payment in {localCurrency} is not available and there is no exchange rate to charge in rupees.", 400);

        var inr = Math.Round(localAmount * inrPerUnit.Value, 2, MidpointRounding.AwayFromZero);
        var inrNotes = new Dictionary<string, string>(notes)
        {
            ["local_amount"] = localAmount.ToString(CultureInfo.InvariantCulture),
            ["local_currency"] = localCurrency,
            ["inr_per_unit"] = inrPerUnit.Value.ToString(CultureInfo.InvariantCulture),
        };
        var inrSub = ToSubunits(inr, "INR");
        return new ChargedOrder(await CreateOrderAsync(inrSub, "INR", receipt, inrNotes, ct), "INR", inrSub, inr, true, localCurrency, localAmount);
    }

    public Task<JsonObject> GetOrderAsync(string orderId, CancellationToken ct) =>
        SendAsync(Request(HttpMethod.Get, "orders/" + Uri.EscapeDataString(orderId)), ct);

    public Task<JsonObject> GetPaymentAsync(string paymentId, CancellationToken ct) =>
        SendAsync(Request(HttpMethod.Get, "payments/" + Uri.EscapeDataString(paymentId)), ct);

    public Task<JsonObject> CaptureAsync(string paymentId, long amount, string currency, CancellationToken ct) =>
        SendAsync(Request(HttpMethod.Post, $"payments/{Uri.EscapeDataString(paymentId)}/capture",
            new JsonObject { ["amount"] = amount, ["currency"] = currency }), ct);

    /// <summary>
    /// Gives (part of) a captured payment back to the customer. "normal" speed: 5-7 working days, no extra fee.
    /// The answer's "status" is "pending" or "processed"; the refund.processed / refund.failed webhooks report the end.
    /// </summary>
    public Task<JsonObject> RefundAsync(string paymentId, long amountSubunits, Dictionary<string, string> notes, CancellationToken ct)
    {
        var n = new JsonObject();
        foreach (var (k, v) in notes) n[k] = v;
        return SendAsync(Request(HttpMethod.Post, $"payments/{Uri.EscapeDataString(paymentId)}/refund", new JsonObject
        {
            ["amount"] = amountSubunits,
            ["speed"] = "normal",
            ["notes"] = n,
        }), ct);
    }

    public Task<JsonObject> GetRefundAsync(string refundId, CancellationToken ct) =>
        SendAsync(Request(HttpMethod.Get, "refunds/" + Uri.EscapeDataString(refundId)), ct);

    /// <summary>Checks the credentials: lists one order. Used at start-up so a wrong key shows in the log.</summary>
    public async Task<bool> CheckKeysAsync(CancellationToken ct)
    {
        try
        {
            await SendAsync(Request(HttpMethod.Get, "orders?count=1"), ct);
            return true;
        }
        catch (Exception ex) when (ex is RazorpayException or HttpRequestException or TaskCanceledException)
        {
            _log.LogError("Razorpay keys do not work ({Message}). Check Razorpay:KeyId / KeySecret in appsettings.Production.json.", ex.Message);
            return false;
        }
    }

    // ------------------------------------------------ signatures
    /// <summary>Checkout's razorpay_signature = HMAC-SHA256(order_id + "|" + payment_id, key secret).</summary>
    public bool CheckoutSignatureValid(string orderId, string paymentId, string signature) =>
        _keySecret != null && HmacEquals($"{orderId}|{paymentId}", _keySecret, signature);

    /// <summary>Webhook X-Razorpay-Signature = HMAC-SHA256(raw body, webhook secret).</summary>
    public bool WebhookSignatureValid(string body, string signature) =>
        _webhookSecret != null && HmacEquals(body, _webhookSecret, signature);

    private static bool HmacEquals(string data, string secret, string signature)
    {
        var expected = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(data))).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant()));
    }
}

public class RazorpayException(string message, int status) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>
/// Finishes a paid Razorpay order: makes sure the payment is captured and belongs to the order, records the
/// plan payment (approved) and activates the plan. Safe to call twice for the same order (browser and webhook):
/// the second call finds the recorded payment and changes nothing.
/// </summary>
public class RazorpayPlanPayments
{
    private readonly AppDbContext _db;
    private readonly RazorpayService _rzp;
    private readonly NotificationService _notify;
    private readonly ILogger<RazorpayPlanPayments> _log;

    public RazorpayPlanPayments(AppDbContext db, RazorpayService rzp, NotificationService notify, ILogger<RazorpayPlanPayments> log)
    {
        _db = db;
        _rzp = rzp;
        _notify = notify;
        _log = log;
    }

    public record Outcome(bool Ok, string Message, PlanPayment? Payment = null, bool AlreadyDone = false);

    /// <param name="expectedUserId">The signed-in payer (browser), or null for the webhook.</param>
    public async Task<Outcome> CompleteAsync(string orderId, string paymentId, int? expectedUserId, CancellationToken ct)
    {
        if (await Recorded(orderId, ct) is { } done) return new Outcome(true, "Already activated.", done, true);

        var order = await _rzp.GetOrderAsync(orderId, ct);
        var notes = order["notes"] as JsonObject;
        int? Note(string k) => int.TryParse(notes?[k]?.ToString(), out var v) ? v : null;
        var userId = Note("user_id");
        var planId = Note("plan_id");
        var providerId = Note("provider_id");
        if (notes?["purpose"]?.ToString() != "plan" || userId == null || planId == null)
            return new Outcome(false, "This payment is not for an X-Zone plan.");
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
        if (status != "captured") return new Outcome(false, $"The payment is {status ?? "not complete"}. If money was taken, it is refunded automatically by Razorpay.");
        if (payment["amount"]?.GetValue<long>() != amount || payment["currency"]?.ToString() != currency)
            return new Outcome(false, "The amount paid does not match the plan price. Please contact X-Zone support.");

        var plan = await _db.SubscriptionPlans.FindAsync([planId.Value], ct);
        var user = await _db.Users.FindAsync([userId.Value], ct);
        if (plan == null || user == null)
        {
            _log.LogError("Razorpay payment {Payment} (order {Order}) captured but plan {Plan} / user {User} not found: refund it in Razorpay.", paymentId, orderId, planId, userId);
            return new Outcome(false, "Payment received, but the plan could not be found. X-Zone support will refund or activate it.");
        }

        var paid = RazorpayService.FromSubunits(amount, currency);
        var pay = new PlanPayment
        {
            UserId = user.Id,
            ProviderId = providerId,
            Audience = plan.Audience,
            SubscriptionPlanId = plan.Id,
            PlanName = plan.Name,
            Amount = paid,
            CurrencyCode = currency,
            Reference = paymentId,
            Gateway = RazorpayService.GatewayName,
            GatewayOrderId = orderId,
            Status = PlanPaymentStatus.Approved,
            ReviewedAt = DateTime.UtcNow,
        };
        _db.PlanPayments.Add(pay);

        if (plan.Audience == PlanAudience.Provider)
        {
            var p = providerId == null ? null : await _db.Providers.FindAsync([providerId.Value], ct);
            if (p == null)
            {
                _log.LogError("Razorpay payment {Payment} captured but provider {Provider} not found.", paymentId, providerId);
                return new Outcome(false, "Payment received, but the business could not be found. X-Zone support will sort it out.");
            }
            PlanActivation.ForProvider(p, plan, _notify);
        }
        else PlanActivation.ForUser(user, plan, _notify);

        var payer = plan.Audience == PlanAudience.Provider
            ? await _db.Providers.Where(x => x.Id == providerId).Select(x => x.BusinessName).FirstOrDefaultAsync(ct) ?? user.FullName
            : user.FullName;
        var admins = await _db.Users.Where(u => u.Role == UserRole.Admin).Select(u => u.Id).ToListAsync(ct);
        foreach (var adminId in admins)
            _notify.Add(adminId, "Plan paid online 💳",
                $"{payer} paid {paid.ToString("0.##", CultureInfo.InvariantCulture)} {currency} for {plan.Name} with Razorpay ({paymentId}). The plan is active.",
                "/admin/plan-payments");

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // the webhook and the browser finished the same order at the same moment: the other one won
            if (await Recorded(orderId, CancellationToken.None, fresh: true) is { } other)
                return new Outcome(true, "Already activated.", other, true);
            throw;
        }
        _log.LogInformation("Razorpay payment {Payment} (order {Order}): {Plan} activated for user {User}.", paymentId, orderId, plan.Name, user.Id);
        return new Outcome(true, $"{plan.Name} is now active.", pay);
    }

    private async Task<PlanPayment?> Recorded(string orderId, CancellationToken ct, bool fresh = false)
    {
        if (fresh) _db.ChangeTracker.Clear();
        return await _db.PlanPayments.AsNoTracking().FirstOrDefaultAsync(p => p.GatewayOrderId == orderId, ct);
    }
}
