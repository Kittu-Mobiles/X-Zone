using System.Net;
using System.Net.Mail;
using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>
/// Sends email through SMTP. The server saved by the Super Admin (Admin > Integrations) is used when its host is set;
/// otherwise the "Email" section of appsettings(.Production).json.
/// </summary>
public class EmailService
{
    public sealed record Settings(string? Host, int Port, bool EnableSsl, string? User, string? Password, string? From, string Source);

    private readonly Settings _file;
    private volatile Settings _current;

    public EmailService(IConfiguration config)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        _file = new Settings(Clean(config["Email:SmtpHost"]), config.GetValue("Email:SmtpPort", 587), config.GetValue("Email:EnableSsl", true),
            Clean(config["Email:SmtpUser"]), config["Email:SmtpPassword"], Clean(config["Email:From"]), "settings file");
        _current = _file;
    }

    /// <summary>Settings saved on the website win when their SMTP host is set; otherwise the settings file is used.</summary>
    public void UseSaved(PlatformSetting s) =>
        _current = string.IsNullOrWhiteSpace(s.SmtpHost)
            ? _file
            : new Settings(s.SmtpHost.Trim(), s.SmtpPort ?? 587, s.SmtpEnableSsl ?? true, s.SmtpUser?.Trim(), s.SmtpPassword,
                string.IsNullOrWhiteSpace(s.SmtpFrom) ? null : s.SmtpFrom.Trim(), "website (Admin > Integrations)");

    public Settings Current => _current;

    /// <summary>False until an SMTP host is set (on the website or in the settings file).</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_current.Host);

    public Task SendAsync(string to, string subject, string htmlBody) => SendWithAsync(_current, to, subject, htmlBody);

    /// <summary>Sends with the given settings (used to test new settings before they are saved).</summary>
    public static async Task SendWithAsync(Settings s, string to, string subject, string htmlBody)
    {
        if (string.IsNullOrWhiteSpace(s.Host)) throw new InvalidOperationException("No SMTP server is set.");
        var user = s.User ?? "";
        var from = string.IsNullOrWhiteSpace(s.From) ? user : s.From;
        using var client = new SmtpClient(s.Host, s.Port)
        {
            EnableSsl = s.EnableSsl,
            Credentials = new NetworkCredential(user, s.Password ?? ""),
            Timeout = 20_000,
        };
        using var message = new MailMessage(new MailAddress(from, "X-Zone"), new MailAddress(to))
        {
            Subject = subject,
            Body = htmlBody,
            IsBodyHtml = true,
        };
        await client.SendMailAsync(message);
    }
}
