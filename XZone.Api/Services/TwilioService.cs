using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>What a text message is about; the Super Admin switches each kind on or off.</summary>
public enum SmsKind { BookingCustomer, BookingVenue, PasswordReset, Test }

/// <summary>
/// Twilio SMS / WhatsApp with the account the Super Admin saved under Admin > Integrations.
/// WhatsApp messages use a Meta-approved template (Content SID, one variable {{1}} = the message) when one is saved
/// for that kind; a WhatsApp message that fails is sent again as SMS when an SMS number is set.
/// </summary>
public class TwilioService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private const string LiveApiBase = "https://api.twilio.com/2010-04-01/";
    // Twilio:ApiBase is only for automated tests against a fake Twilio; never set it on a real server
    private readonly string _apiBase;
    private readonly ILogger<TwilioService> _log;

    public sealed record Settings(
        string? AccountSid, string? AuthToken, string? SmsFrom, string? WhatsAppFrom, string Channel, string? DefaultDialCode,
        bool BookingToCustomer, bool BookingToVenue, bool PasswordReset, IReadOnlyDictionary<string, string> Templates);

    private volatile Settings _s = new(null, null, null, null, "sms", null, false, false, false, new Dictionary<string, string>());

    public TwilioService(IConfiguration config, ILogger<TwilioService> log)
    {
        _log = log;
        _apiBase = string.IsNullOrWhiteSpace(config["Twilio:ApiBase"]) ? LiveApiBase : config["Twilio:ApiBase"]!.TrimEnd('/') + "/";
    }

    public Settings Current => _s;

    public void UseSaved(PlatformSetting p) => _s = From(p);

    public static Settings From(PlatformSetting p)
    {
        Dictionary<string, string> templates = new();
        if (!string.IsNullOrWhiteSpace(p.TwilioTemplates))
        {
            try { templates = JsonSerializer.Deserialize<Dictionary<string, string>>(p.TwilioTemplates) ?? new(); }
            catch (JsonException) { }
        }
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        return new Settings(Clean(p.TwilioAccountSid), Clean(p.TwilioAuthToken), Clean(p.TwilioSmsFrom), Clean(p.TwilioWhatsAppFrom),
            p.TwilioChannel == "whatsapp" ? "whatsapp" : "sms", Clean(p.TwilioDefaultDialCode),
            p.TwilioBookingToCustomer, p.TwilioBookingToVenue, p.TwilioPasswordReset, templates);
    }

    /// <summary>True when the account and a sender for the chosen channel are set.</summary>
    public bool Enabled => IsUsable(_s);

    public static bool IsUsable(Settings s) =>
        s.AccountSid != null && s.AuthToken != null &&
        (s.Channel == "whatsapp" ? s.WhatsAppFrom != null || s.SmsFrom != null : s.SmsFrom != null);

    /// <summary>Whether messages of this kind are switched on.</summary>
    public bool Wants(SmsKind kind) => Enabled && kind switch
    {
        SmsKind.BookingCustomer => _s.BookingToCustomer,
        SmsKind.BookingVenue => _s.BookingToVenue,
        SmsKind.PasswordReset => _s.PasswordReset,
        _ => true,
    };

    /// <summary>
    /// A mobile number as Twilio wants it (+919876543210): spaces and dashes removed; a number without a country
    /// code gets the default one (a leading 0 is dropped). Null when it can't be a phone number.
    /// </summary>
    public static string? ToE164(string? mobile, string? defaultDialCode)
    {
        if (string.IsNullOrWhiteSpace(mobile)) return null;
        var plus = mobile.TrimStart().StartsWith('+') || mobile.TrimStart().StartsWith("00");
        var digits = new string(mobile.Where(char.IsDigit).ToArray());
        if (mobile.TrimStart().StartsWith("00")) digits = digits[2..];
        if (!plus)
        {
            var code = new string((defaultDialCode ?? "").Where(char.IsDigit).ToArray());
            if (code.Length == 0) return null;
            digits = code + digits.TrimStart('0');
        }
        return digits.Length is >= 8 and <= 15 ? "+" + digits : null;
    }

    /// <summary>Checks an Account SID + Auth Token with Twilio before they are saved. Null when they work, else the reason.</summary>
    public async Task<string?> TestCredentialsAsync(string sid, string token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{_apiBase}Accounts/{Uri.EscapeDataString(sid)}.json");
        req.Headers.Authorization = Basic(sid, token);
        try
        {
            using var res = await Http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return null;
            return (int)res.StatusCode == 401 ? "Twilio did not accept this Account SID and Auth Token. Copy both again from the Twilio Console (Account info)."
                : $"Twilio answered {(int)res.StatusCode}. Please try again.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Could not reach Twilio from the server: " + ex.Message;
        }
    }

    /// <summary>Sends one message with the saved settings; returns null when Twilio accepted it, else the reason.</summary>
    public Task<string?> SendAsync(string to, string body, SmsKind kind, CancellationToken ct) => SendWithAsync(_s, to, body, kind, ct);

    /// <summary>Sends with the given settings (also used to test settings before they are saved).</summary>
    public async Task<string?> SendWithAsync(Settings s, string to, string body, SmsKind kind, CancellationToken ct)
    {
        if (s.AccountSid == null || s.AuthToken == null) return "Twilio is not set up.";
        string? whatsappError = null;
        if (s.Channel == "whatsapp" && s.WhatsAppFrom != null)
        {
            var key = kind switch { SmsKind.BookingCustomer => "customer", SmsKind.BookingVenue => "venue", SmsKind.PasswordReset => "reset", _ => "test" };
            var form = new Dictionary<string, string> { ["To"] = "whatsapp:" + to, ["From"] = "whatsapp:" + Plus(s.WhatsAppFrom) };
            if (s.Templates.TryGetValue(key, out var contentSid) && !string.IsNullOrWhiteSpace(contentSid))
            {
                form["ContentSid"] = contentSid.Trim();
                form["ContentVariables"] = new JsonObject { ["1"] = body }.ToJsonString();
            }
            else form["Body"] = body;
            whatsappError = await PostAsync(s, form, ct);
            if (whatsappError == null) return null;
            if (s.SmsFrom == null) return "WhatsApp: " + whatsappError;
            _log.LogWarning("WhatsApp to {To} failed ({Error}); sending as SMS.", Mask(to), whatsappError);
        }
        if (s.SmsFrom == null) return "No SMS number is set.";
        var smsError = await PostAsync(s, new Dictionary<string, string> { ["To"] = to, ["From"] = Plus(s.SmsFrom), ["Body"] = body }, ct);
        return smsError == null ? null : whatsappError != null ? $"WhatsApp: {whatsappError}; SMS: {smsError}" : smsError;
    }

    private async Task<string?> PostAsync(Settings s, Dictionary<string, string> form, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_apiBase}Accounts/{Uri.EscapeDataString(s.AccountSid!)}/Messages.json")
        {
            Content = new FormUrlEncodedContent(form),
        };
        req.Headers.Authorization = Basic(s.AccountSid!, s.AuthToken!);
        try
        {
            using var res = await Http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return null;
            var text = await res.Content.ReadAsStringAsync(ct);
            string? message = null;
            try { message = JsonNode.Parse(text)?["message"]?.ToString(); } catch (JsonException) { }
            return message ?? $"Twilio error {(int)res.StatusCode}";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Could not reach Twilio: " + ex.Message;
        }
    }

    private static AuthenticationHeaderValue Basic(string user, string pass) =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{pass}")));

    private static string Plus(string number) => number.StartsWith('+') ? number : "+" + number.TrimStart('0');

    /// <summary>+91******3210 for logs.</summary>
    public static string Mask(string number) => number.Length <= 6 ? "***" : number[..3] + new string('*', number.Length - 7) + number[^4..];
}

/// <summary>A text message waiting to be sent: to a user (their saved mobile) or to a given number.</summary>
public record SmsJob(SmsKind Kind, string Body, int? UserId = null, string? Phone = null);

/// <summary>Messages waiting to be sent, so a booking request never waits for Twilio.</summary>
public class SmsQueue
{
    private readonly Channel<SmsJob> _channel = Channel.CreateUnbounded<SmsJob>();
    private readonly TwilioService _twilio;
    public SmsQueue(TwilioService twilio) => _twilio = twilio;

    /// <summary>Queues a message to a user when that kind of message is switched on (otherwise does nothing).</summary>
    public void ToUser(int userId, SmsKind kind, string body)
    {
        if (_twilio.Wants(kind)) _channel.Writer.TryWrite(new SmsJob(kind, Trim(body), userId));
    }

    public IAsyncEnumerable<SmsJob> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);

    // one SMS segment is 160 GSM characters; keep messages short and within ~3 segments
    private static string Trim(string s) => s.Length > 450 ? s[..447] + "..." : s;
}

/// <summary>Sends queued SMS / WhatsApp messages and logs each result (never the message text or full number).</summary>
public class SmsSender : BackgroundService
{
    private readonly SmsQueue _queue;
    private readonly TwilioService _twilio;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<SmsSender> _log;

    public SmsSender(SmsQueue queue, TwilioService twilio, IServiceScopeFactory scopes, ILogger<SmsSender> log)
    {
        _queue = queue;
        _twilio = twilio;
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_twilio.Enabled) _log.LogInformation("Twilio is on ({Channel}).", _twilio.Current.Channel == "whatsapp" ? "WhatsApp" : "SMS");
        await foreach (var job in _queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                var to = job.Phone;
                if (to == null && job.UserId != null)
                {
                    using var scope = _scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var mobile = await db.Users.Where(u => u.Id == job.UserId).Select(u => u.Mobile).FirstOrDefaultAsync(stoppingToken);
                    to = TwilioService.ToE164(mobile, _twilio.Current.DefaultDialCode);
                }
                if (to == null)
                {
                    _log.LogInformation("{Kind} message for user {User} not sent: no usable mobile number.", job.Kind, job.UserId);
                    continue;
                }
                var error = await _twilio.SendAsync(to, job.Body, job.Kind, stoppingToken);
                if (error == null) _log.LogInformation("{Kind} message sent to {To}.", job.Kind, TwilioService.Mask(to));
                else _log.LogWarning("{Kind} message to {To} failed: {Error}", job.Kind, TwilioService.Mask(to), error);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "{Kind} message for user {User} failed", job.Kind, job.UserId);
            }
        }
    }
}

/// <summary>Short message texts (plain GSM characters, so one SMS holds 160 of them).</summary>
public static class SmsText
{
    /// <summary>"Rs.450" for rupees ("₹" would make the SMS Unicode, which fits only 70 characters), else "USD 12.50".</summary>
    public static string Money(string currency, decimal amount) =>
        currency.Equals("INR", StringComparison.OrdinalIgnoreCase)
            ? "Rs." + amount.ToString(amount % 1 == 0 ? "0" : "0.00", System.Globalization.CultureInfo.InvariantCulture)
            : $"{currency} {amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}";

    public static string When(Booking b) =>
        $"{b.BookingDate.ToString("dd MMM", System.Globalization.CultureInfo.InvariantCulture)} {BookingService.Fmt(b.StartTime)}-{BookingService.Fmt(b.EndTime)}";
}
