using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using XZone.Api.Models;

namespace XZone.Api.Services;

public enum FcmResult { Sent, RemoveToken, Failed }

/// <summary>
/// Sends notifications through Firebase Cloud Messaging (HTTP v1 API) to the Android / iOS app and to
/// browsers that registered with Firebase. Uses the service account in the "Firebase" section:
/// ProjectId, ClientEmail and PrivateKey (the private key belongs in appsettings.Production/Development.json only).
/// Off until those three values are set; the existing Web Push keeps working either way.
/// </summary>
public class FirebaseMessaging
{
    /// <summary>Android notification channel the app must create (importance HIGH = pops up on screen).</summary>
    public const string AndroidChannelId = "xzone_alerts";

    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly HttpClient Http;
    private const string Scope = "https://www.googleapis.com/auth/firebase.messaging";
    private const string TokenUrl = "https://oauth2.googleapis.com/token";

    private readonly ILogger<FirebaseMessaging> _log;
    private readonly string? _projectId;
    private readonly string? _clientEmail;
    private readonly RSA? _key;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTime _accessTokenExpires;

    public FirebaseMessaging(IConfiguration config, ILogger<FirebaseMessaging> log) : this(config, log, SharedHttp) { }

    /// <summary>For tests: send through a given HttpClient (e.g. a fake Google server).</summary>
    internal FirebaseMessaging(IConfiguration config, ILogger<FirebaseMessaging> log, HttpClient http)
    {
        Http = http;
        _log = log;
        _projectId = Clean(config["Firebase:ProjectId"]);
        _clientEmail = Clean(config["Firebase:ClientEmail"]);
        var pem = Clean(config["Firebase:PrivateKey"])?.Replace("\\n", "\n");

        if (_projectId != null && _clientEmail != null && pem != null)
        {
            try
            {
                var rsa = RSA.Create();
                rsa.ImportFromPem(pem);
                _key = rsa;
            }
            catch (Exception ex) when (ex is ArgumentException or CryptographicException)
            {
                _log.LogError("Firebase:PrivateKey could not be read ({Message}). Firebase notifications are off.", ex.Message);
            }
        }

        var web = config.GetSection("Firebase:Web");
        string? W(string name) => Clean(web[name]);
        if (Enabled && W("ApiKey") != null && W("MessagingSenderId") != null && W("AppId") != null && W("VapidKey") != null)
        {
            WebConfig = new FirebaseWebConfig(W("ApiKey")!, W("AuthDomain") ?? $"{_projectId}.firebaseapp.com", _projectId!,
                W("MessagingSenderId")!, W("AppId")!, W("VapidKey")!);
        }
    }

    /// <summary>True when the server can send through Firebase.</summary>
    public bool Enabled => _key != null;

    /// <summary>Public settings the website needs to get a Firebase token, or null when the website should use plain Web Push.</summary>
    public FirebaseWebConfig? WebConfig { get; }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// False for tokens FCM can never deliver to: Expo push tokens (ExponentPushToken[...], from Expo Go /
    /// getExpoPushTokenAsync) and other short or malformed values. Real FCM tokens are about 150+ characters.
    /// </summary>
    public static bool IsFcmToken(string token) =>
        token.Length >= 50 &&
        !token.StartsWith("ExponentPushToken", StringComparison.OrdinalIgnoreCase) &&
        !token.StartsWith("ExpoPushToken", StringComparison.OrdinalIgnoreCase) &&
        !token.Any(c => char.IsWhiteSpace(c) || c is '[' or ']');

    /// <param name="unreadCount">The user's unread notifications, shown as the number on the app icon (like WhatsApp).</param>
    public async Task<FcmResult> SendAsync(FcmToken target, Notification n, CancellationToken ct, int? unreadCount = null)
    {
        if (!Enabled) return FcmResult.Failed;
        if (!IsFcmToken(target.Token))
        {
            _log.LogWarning("FCM token {Id} ({Platform}) is not a Firebase token (e.g. an Expo push token); removed.", target.Id, target.Platform);
            return FcmResult.RemoveToken;
        }
        var url = n.Link ?? "/notifications";
        var tag = $"n{n.Id}";

        JsonObject message;
        if (target.Platform == "web")
        {
            // data-only: the site's service worker (push-sw.js) shows it, exactly like a Web Push message
            message = new JsonObject
            {
                ["token"] = target.Token,
                ["data"] = new JsonObject { ["title"] = n.Title, ["body"] = n.Message, ["url"] = url, ["tag"] = tag, ["notificationId"] = n.Id.ToString() },
                ["webpush"] = new JsonObject { ["headers"] = new JsonObject { ["Urgency"] = "high", ["TTL"] = "86400" } },
            };
        }
        else
        {
            var data = new JsonObject { ["url"] = url, ["tag"] = tag, ["notificationId"] = n.Id.ToString() };
            if (unreadCount != null) data["badge"] = unreadCount.Value.ToString();

            // WhatsApp-style: pops up on screen (heads-up), full text on the lock screen, number on the app icon
            var androidNotification = new JsonObject
            {
                ["channel_id"] = AndroidChannelId,
                ["sound"] = "default",
                ["tag"] = tag,
                ["default_vibrate_timings"] = true,
                ["default_light_settings"] = true,
                // Android 7 and older use this; Android 8+ use the importance of the app's "xzone_alerts" channel
                ["notification_priority"] = "PRIORITY_MAX",
                // show title and text on the lock screen (the phone's own lock-screen setting can still hide it)
                ["visibility"] = "PUBLIC",
            };
            if (unreadCount is > 0) androidNotification["notification_count"] = unreadCount.Value;

            var aps = new JsonObject { ["sound"] = "default", ["thread-id"] = "xzone", ["interruption-level"] = "active" };
            if (unreadCount != null) aps["badge"] = unreadCount.Value;

            message = new JsonObject
            {
                ["token"] = target.Token,
                // shown by the phone itself, also when the app is closed
                ["notification"] = new JsonObject { ["title"] = n.Title, ["body"] = n.Message },
                // for the app: which screen to open when the notification is tapped, and the icon number
                ["data"] = data,
                ["android"] = new JsonObject
                {
                    ["priority"] = "HIGH",
                    ["ttl"] = "86400s",
                    ["notification"] = androidNotification,
                },
                // "active" interruption level: shows as a banner, but respects the phone's Do Not Disturb / Focus
                ["apns"] = new JsonObject
                {
                    ["headers"] = new JsonObject { ["apns-priority"] = "10", ["apns-push-type"] = "alert" },
                    ["payload"] = new JsonObject { ["aps"] = aps },
                },
            };
        }

        var accessToken = await AccessTokenAsync(ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://fcm.googleapis.com/v1/projects/{_projectId}/messages:send")
        {
            Content = new StringContent(new JsonObject { ["message"] = message }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await Http.SendAsync(req, ct);
        if (res.IsSuccessStatusCode) return FcmResult.Sent;

        var body = await res.Content.ReadAsStringAsync(ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized) _accessToken = null; // fetch a fresh token next time
        var code = ErrorCode(body);
        // the app was uninstalled, the token expired, or it belongs to a different Firebase project
        if (res.StatusCode == HttpStatusCode.NotFound || code is "UNREGISTERED" or "SENDER_ID_MISMATCH")
            return FcmResult.RemoveToken;
        // INVALID_ARGUMENT about the token itself ("... not a valid FCM registration token"): the token is garbage.
        // Other INVALID_ARGUMENT errors are about the message, so the token is kept.
        if (code == "INVALID_ARGUMENT" && body.Contains("registration token", StringComparison.OrdinalIgnoreCase))
        {
            _log.LogWarning("FCM token {Id} ({Platform}) rejected by Firebase as invalid; removed.", target.Id, target.Platform);
            return FcmResult.RemoveToken;
        }

        _log.LogWarning("Firebase send to token {Id} ({Platform}) failed: {Status} {Code} {Body}",
            target.Id, target.Platform, (int)res.StatusCode, code, body.Length > 500 ? body[..500] : body);
        return FcmResult.Failed;
    }

    /// <summary>FCM's errorCode from error.details[], e.g. "UNREGISTERED".</summary>
    private static string? ErrorCode(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("details", out var details))
                foreach (var d in details.EnumerateArray())
                    if (d.TryGetProperty("errorCode", out var c)) return c.GetString();
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>OAuth access token for the service account (valid 1 hour, cached and renewed 5 minutes early).</summary>
    private async Task<string> AccessTokenAsync(CancellationToken ct)
    {
        if (_accessToken != null && DateTime.UtcNow < _accessTokenExpires) return _accessToken;
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_accessToken != null && DateTime.UtcNow < _accessTokenExpires) return _accessToken;

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var header = Base64Url.Encode(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
            var claims = Base64Url.Encode(JsonSerializer.SerializeToUtf8Bytes(new
            {
                iss = _clientEmail, scope = Scope, aud = TokenUrl, iat = now, exp = now + 3600,
            }));
            var unsigned = $"{header}.{claims}";
            var signature = _key!.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var assertion = $"{unsigned}.{Base64Url.Encode(signature)}";

            using var res = await Http.PostAsync(TokenUrl, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = assertion,
            }), ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
                throw new HttpRequestException($"Firebase sign-in failed ({(int)res.StatusCode}): {body}. Check Firebase:ClientEmail / PrivateKey.");

            using var doc = JsonDocument.Parse(body);
            _accessToken = doc.RootElement.GetProperty("access_token").GetString();
            var seconds = doc.RootElement.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
            _accessTokenExpires = DateTime.UtcNow.AddSeconds(seconds - 300);
            return _accessToken!;
        }
        finally
        {
            _tokenLock.Release();
        }
    }
}

public record FirebaseWebConfig(string ApiKey, string AuthDomain, string ProjectId, string MessagingSenderId, string AppId, string VapidKey);
