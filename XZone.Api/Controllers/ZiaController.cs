using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;

namespace XZone.Api.Controllers;

/// <summary>
/// Zia, the AI voice assistant (its code lives outside this project, in its own server).
/// Super Admin > Integrations saves Zia's Google Gemini and Anthropic keys and switches Zia on or off; the Zia server
/// reads them from GET /api/zia/config with the shared secret "Zia:ServiceSecret". Keys are never sent back to the
/// admin page: only whether one is saved and its last 4 characters.
/// </summary>
public class ZiaController : ApiControllerBase
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    /// <summary>When the Zia server last fetched its keys, so the admin page can show it is connected.</summary>
    private static DateTime? _lastSeen;

    private readonly AppDbContext _db;
    private readonly IConfiguration _config;

    public ZiaController(AppDbContext db, IConfiguration config)
    {
        _db = db;
        _config = config;
    }

    private static string? Last4(string? secret) => string.IsNullOrEmpty(secret) ? null : secret.Length <= 4 ? "••••" : "••" + secret[^4..];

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

    private object StatusOf(PlatformSetting s) => new
    {
        Enabled = s.ZiaEnabled && s.ZiaGeminiKey != null, // running: switched on and has its voice key
        SwitchedOn = s.ZiaEnabled,
        GeminiKeySaved = s.ZiaGeminiKey != null,
        GeminiKeyHint = Last4(s.ZiaGeminiKey),
        AnthropicKeySaved = s.ZiaAnthropicKey != null,
        AnthropicKeyHint = Last4(s.ZiaAnthropicKey),
        ServerConnected = true, // Xyra now runs inside this API
        ServerSecretSet = true,
    };

    [Authorize(Roles = "Admin")]
    [HttpGet("api/admin/integrations/zia")]
    public async Task<IActionResult> Status() => Ok(StatusOf(await SettingsAsync()));

    public record ZiaRequest(string? GeminiKey, string? AnthropicKey, bool Enabled);

    /// <summary>
    /// Saves the keys after checking each with Google / Anthropic, and the on/off switch. Leave a key empty to keep the
    /// saved one. Zia picks the change up within 30 seconds.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPost("api/admin/integrations/zia")]
    public async Task<IActionResult> Save(ZiaRequest req, CancellationToken ct)
    {
        var s = await SettingsAsync();
        var gemini = string.IsNullOrWhiteSpace(req.GeminiKey) ? null : req.GeminiKey.Trim();
        var anthropic = string.IsNullOrWhiteSpace(req.AnthropicKey) ? null : req.AnthropicKey.Trim();
        if (gemini is { Length: > 500 } || anthropic is { Length: > 500 }) return Fail("That key is too long.");
        if (gemini != null && await CheckGeminiAsync(gemini, ct) is { } gProblem) return Fail(gProblem);
        if (anthropic != null && await CheckAnthropicAsync(anthropic, ct) is { } aProblem) return Fail(aProblem);
        if (req.Enabled && (gemini ?? s.ZiaGeminiKey) == null) return Fail("Enter the Google Gemini API key: Xyra needs it to talk.");

        if (gemini != null) s.ZiaGeminiKey = gemini;
        if (anthropic != null) s.ZiaAnthropicKey = anthropic;
        s.ZiaEnabled = req.Enabled;
        await _db.SaveChangesAsync(ct);
        return Ok(StatusOf(s));
    }

    /// <summary>Forgets one or both keys ("gemini", "anthropic" or "all"). Without the Gemini key Zia stops; without the Anthropic key it only answers questions.</summary>
    [Authorize(Roles = "Admin")]
    [HttpPost("api/admin/integrations/zia/remove")]
    public async Task<IActionResult> Remove([FromQuery] string which = "all")
    {
        var s = await SettingsAsync();
        if (which is "gemini" or "all") s.ZiaGeminiKey = null;
        if (which is "anthropic" or "all") s.ZiaAnthropicKey = null;
        await _db.SaveChangesAsync();
        return Ok(StatusOf(s));
    }

    /// <summary>
    /// For the Zia server only: the keys and the switch. Needs the header X-Zia-Secret = "Zia:ServiceSecret" from the
    /// settings file; when that setting is missing this endpoint does not exist (404).
    /// </summary>
    [AllowAnonymous]
    [HttpGet("api/zia/config")]
    public async Task<IActionResult> Config()
    {
        var secret = _config["Zia:ServiceSecret"];
        if (string.IsNullOrEmpty(secret)) return NotFound();
        var given = Request.Headers["X-Zia-Secret"].ToString();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(secret)))
            return Fail("Wrong Xyra service secret.", 401);
        var s = await SettingsAsync();
        _lastSeen = DateTime.UtcNow;
        return Ok(new { enabled = s.ZiaEnabled, geminiKey = s.ZiaGeminiKey, anthropicKey = s.ZiaAnthropicKey });
    }

    // ------------------------------------------------ key checks (a cheap "list models" call)

    private static async Task<string?> CheckGeminiAsync(string key, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1");
            req.Headers.Add("x-goog-api-key", key);
            using var res = await Http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return null;
            return (int)res.StatusCode is 400 or 401 or 403
                ? "Google did not accept this Gemini key. Copy it again from Google AI Studio (aistudio.google.com → Get API key)."
                : $"Google answered {(int)res.StatusCode} while checking the Gemini key. Try again in a minute.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Could not reach Google to check the Gemini key: " + ex.Message;
        }
    }

    private static async Task<string?> CheckAnthropicAsync(string key, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/v1/models?limit=1");
            req.Headers.Add("x-api-key", key);
            req.Headers.Add("anthropic-version", "2023-06-01");
            using var res = await Http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return null;
            return (int)res.StatusCode is 401 or 403
                ? "Anthropic did not accept this key. Copy it again from the Claude Console (platform.claude.com → API keys)."
                : $"Anthropic answered {(int)res.StatusCode} while checking the key. Try again in a minute.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Could not reach Anthropic to check the key: " + ex.Message;
        }
    }
}
