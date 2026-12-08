using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

/// <summary>
/// Super Admin > Integrations: email (SMTP) and Twilio SMS / WhatsApp settings, saved in the database and used at once
/// (Razorpay keys keep their own endpoints under /api/admin/plan-payments/razorpay). Passwords and tokens are never
/// sent back: only whether one is saved and its last 4 characters.
/// </summary>
[Authorize(Roles = "Admin")]
[Route("api/admin/integrations")]
public class IntegrationsController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly EmailService _email;
    private readonly TwilioService _twilio;
    private readonly ILogger<IntegrationsController> _log;

    public IntegrationsController(AppDbContext db, EmailService email, TwilioService twilio, ILogger<IntegrationsController> log)
    {
        _db = db;
        _email = email;
        _twilio = twilio;
        _log = log;
    }

    private static string? Last4(string? secret) => string.IsNullOrEmpty(secret) ? null : secret.Length <= 4 ? "••••" : "••" + secret[^4..];
    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private async Task<PlatformSetting> SettingsAsync()
    {
        var s = await _db.PlatformSettings.FirstOrDefaultAsync();
        if (s == null)
        {
            s = new PlatformSetting();
            _db.PlatformSettings.Add(s);
        }
        return s;
    }

    [HttpGet]
    public IActionResult Status()
    {
        var e = _email.Current;
        var t = _twilio.Current;
        return Ok(new
        {
            Email = new
            {
                Enabled = _email.IsConfigured,
                e.Source, e.Host, e.Port, e.EnableSsl, e.User, e.From,
                PasswordSaved = !string.IsNullOrEmpty(e.Password),
                PasswordHint = Last4(e.Password),
            },
            Twilio = new
            {
                Enabled = _twilio.Enabled,
                t.AccountSid,
                AuthTokenSaved = t.AuthToken != null,
                AuthTokenHint = Last4(t.AuthToken),
                t.SmsFrom, t.WhatsAppFrom, t.Channel, t.DefaultDialCode,
                t.BookingToCustomer, t.BookingToVenue, t.PasswordReset,
                Templates = t.Templates,
                Mode = t.AccountSid == null ? null : "live",
            },
        });
    }

    // ------------------------------------------------ email (SMTP)
    public record EmailRequest(
        [Required, MaxLength(200)] string Host,
        [Range(1, 65535)] int Port,
        bool EnableSsl,
        [MaxLength(200)] string? User,
        [MaxLength(500)] string? Password,
        [MaxLength(200)] string? From);

    /// <summary>Saves the SMTP server. Leave Password empty to keep the saved one. Use "Send test" to check it.</summary>
    [HttpPost("email")]
    public async Task<IActionResult> SaveEmail(EmailRequest req)
    {
        var host = req.Host.Trim();
        if (!Regex.IsMatch(host, @"^[A-Za-z0-9.\-]+$")) return Fail("The SMTP host looks like smtp.zoho.in or smtp.gmail.com.");
        var from = Clean(req.From) ?? Clean(req.User);
        if (from != null && !new EmailAddressAttribute().IsValid(from)) return Fail("\"From\" must be an email address, e.g. noreply@yourdomain.com.");

        var s = await SettingsAsync();
        s.SmtpHost = host;
        s.SmtpPort = req.Port;
        s.SmtpEnableSsl = req.EnableSsl;
        s.SmtpUser = Clean(req.User);
        if (!string.IsNullOrEmpty(req.Password)) s.SmtpPassword = req.Password;
        s.SmtpFrom = Clean(req.From);
        await _db.SaveChangesAsync();
        _email.UseSaved(s);
        return Status();
    }

    /// <summary>Forgets the saved SMTP server: the settings file is used again (if it has one).</summary>
    [HttpPost("email/remove")]
    public async Task<IActionResult> RemoveEmail()
    {
        var s = await SettingsAsync();
        s.SmtpHost = s.SmtpUser = s.SmtpPassword = s.SmtpFrom = null;
        s.SmtpPort = null;
        s.SmtpEnableSsl = null;
        await _db.SaveChangesAsync();
        _email.UseSaved(s);
        return Status();
    }

    public record TestEmailRequest([Required, EmailAddress, MaxLength(200)] string To);

    [HttpPost("email/test")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("reset")]
    public async Task<IActionResult> TestEmail(TestEmailRequest req)
    {
        if (!_email.IsConfigured) return Fail("Save the SMTP settings first.");
        try
        {
            await _email.SendAsync(req.To.Trim(), "X-Zone test email",
                "<p>This is a test email from X-Zone. Your email settings work. ✔</p>");
            return Ok(new { message = $"Test email sent to {req.To.Trim()}. Check the inbox (and the spam folder)." });
        }
        catch (Exception ex)
        {
            _log.LogWarning("Test email failed: {Message}", ex.Message);
            return Fail("Could not send: " + (ex.InnerException?.Message ?? ex.Message), 502);
        }
    }

    // ------------------------------------------------ Twilio SMS / WhatsApp
    public record TwilioRequest(
        [Required, MaxLength(64)] string AccountSid,
        [MaxLength(200)] string? AuthToken,
        [MaxLength(32)] string? SmsFrom,
        [MaxLength(32)] string? WhatsAppFrom,
        [Required] string Channel,
        [MaxLength(8)] string? DefaultDialCode,
        bool BookingToCustomer,
        bool BookingToVenue,
        bool PasswordReset,
        Dictionary<string, string>? Templates);

    private static readonly Regex Phone = new(@"^\+[1-9][0-9]{6,14}$");

    /// <summary>
    /// Saves the Twilio account after checking it with Twilio. Leave AuthToken empty to keep the saved one.
    /// Channel "whatsapp" needs a WhatsApp sender; messages fall back to SMS when an SMS number is set too.
    /// </summary>
    [HttpPost("twilio")]
    public async Task<IActionResult> SaveTwilio(TwilioRequest req, CancellationToken ct)
    {
        var sid = req.AccountSid.Trim();
        if (!Regex.IsMatch(sid, "^AC[0-9a-fA-F]{32}$"))
            return Fail("The Account SID looks like AC followed by 32 letters/digits (Twilio Console > Account info).");
        var channel = req.Channel == "whatsapp" ? "whatsapp" : "sms";
        string? Num(string? v) => Clean(v) is { } n ? "+" + new string(n.Where(char.IsDigit).ToArray()) : null;
        var smsFrom = Num(req.SmsFrom);
        var waFrom = Num(req.WhatsAppFrom);
        if (smsFrom != null && !Phone.IsMatch(smsFrom)) return Fail("The SMS number must be your Twilio number with country code, e.g. +14155550100.");
        if (waFrom != null && !Phone.IsMatch(waFrom)) return Fail("The WhatsApp number must include the country code, e.g. +14155238886.");
        if (channel == "sms" && smsFrom == null) return Fail("Enter the Twilio phone number that sends the SMS.");
        if (channel == "whatsapp" && waFrom == null) return Fail("Enter the Twilio WhatsApp sender number.");
        var dial = Clean(req.DefaultDialCode) is { } d ? "+" + new string(d.Where(char.IsDigit).ToArray()) : null;
        if (dial != null && !Regex.IsMatch(dial, @"^\+[0-9]{1,4}$")) return Fail("The default country code looks like +91.");

        var templates = (req.Templates ?? new())
            .Where(kv => kv.Key is "customer" or "venue" or "reset" && !string.IsNullOrWhiteSpace(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value.Trim());
        if (templates.Values.Any(v => !Regex.IsMatch(v, "^HX[0-9a-fA-F]{32}$")))
            return Fail("WhatsApp template IDs look like HX followed by 32 letters/digits (Twilio Console > Messaging > Content Template Builder).");

        var s = await SettingsAsync();
        var token = string.IsNullOrWhiteSpace(req.AuthToken) ? (sid == s.TwilioAccountSid ? s.TwilioAuthToken : null) : req.AuthToken.Trim();
        if (token == null) return Fail("Enter the Auth Token.");
        if (await _twilio.TestCredentialsAsync(sid, token, ct) is { } problem) return Fail(problem);

        s.TwilioAccountSid = sid;
        s.TwilioAuthToken = token;
        s.TwilioSmsFrom = smsFrom;
        s.TwilioWhatsAppFrom = waFrom;
        s.TwilioChannel = channel;
        s.TwilioDefaultDialCode = dial;
        s.TwilioBookingToCustomer = req.BookingToCustomer;
        s.TwilioBookingToVenue = req.BookingToVenue;
        s.TwilioPasswordReset = req.PasswordReset;
        s.TwilioTemplates = templates.Count == 0 ? null : JsonSerializer.Serialize(templates);
        await _db.SaveChangesAsync(ct);
        _twilio.UseSaved(s);
        return Status();
    }

    [HttpPost("twilio/remove")]
    public async Task<IActionResult> RemoveTwilio()
    {
        var s = await SettingsAsync();
        s.TwilioAccountSid = s.TwilioAuthToken = s.TwilioSmsFrom = s.TwilioWhatsAppFrom = s.TwilioChannel = s.TwilioDefaultDialCode = s.TwilioTemplates = null;
        s.TwilioBookingToCustomer = s.TwilioBookingToVenue = s.TwilioPasswordReset = false;
        await _db.SaveChangesAsync();
        _twilio.UseSaved(s);
        return Status();
    }

    public record TestSmsRequest([Required, MaxLength(32)] string To);

    /// <summary>Sends a test message now (not queued), so the Super Admin sees Twilio's answer.</summary>
    [HttpPost("twilio/test")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("reset")]
    public async Task<IActionResult> TestSms(TestSmsRequest req, CancellationToken ct)
    {
        if (!_twilio.Enabled) return Fail("Save the Twilio settings first.");
        var to = TwilioService.ToE164(req.To, _twilio.Current.DefaultDialCode);
        if (to == null) return Fail("Enter the mobile number with country code, e.g. +91 98765 43210.");
        var error = await _twilio.SendAsync(to, "X-Zone test message: your SMS / WhatsApp settings work.", SmsKind.Test, ct);
        if (error != null) return Fail("Twilio: " + error, 502);
        var via = _twilio.Current.Channel == "whatsapp" ? "WhatsApp" : "SMS";
        return Ok(new { message = $"Test {via} sent to {TwilioService.Mask(to)}." });
    }
}
