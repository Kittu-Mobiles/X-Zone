using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>Saved notifications waiting to be sent as Web Push messages.</summary>
public class PushQueue
{
    private readonly Channel<Notification> _channel = Channel.CreateUnbounded<Notification>();

    public void Enqueue(Notification n) => _channel.Writer.TryWrite(n);

    public IAsyncEnumerable<Notification> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);

    /// <summary>Notifications still waiting to be sent (kept in memory only: lost if the app stops).</summary>
    public int Pending => _channel.Reader.Count;
}

/// <summary>
/// Sends queued notifications to every device the user subscribed: Web Push with the VAPID keys below,
/// and Firebase Cloud Messaging (see <see cref="FirebaseMessaging"/>) to the mobile app / Firebase browsers.
/// Web Push uses the VAPID keys
/// in the "WebPush" section of appsettings.json. Expired subscriptions are removed.
/// Payloads use aes128gcm (RFC 8291), which Chrome, Edge, Firefox and Safari all accept.
/// </summary>
public class PushSender : BackgroundService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly PushQueue _queue;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PushSender> _log;
    private readonly FirebaseMessaging _fcm;
    private readonly string _subject;
    private readonly string? _publicKey;
    private readonly ECDsa? _signer;

    public PushSender(PushQueue queue, IServiceScopeFactory scopes, IConfiguration config, ILogger<PushSender> log, FirebaseMessaging fcm)
    {
        _queue = queue;
        _scopes = scopes;
        _log = log;
        _fcm = fcm;
        _subject = config["WebPush:Subject"] ?? "mailto:admin@example.com";
        _publicKey = config["WebPush:PublicKey"];
        var privateKey = config["WebPush:PrivateKey"];
        if (string.IsNullOrWhiteSpace(_publicKey) || string.IsNullOrWhiteSpace(privateKey)) return;

        var q = Base64Url.Decode(_publicKey);
        _signer = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = Base64Url.Decode(privateKey),
            Q = new ECPoint { X = q[1..33], Y = q[33..65] },
        });
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_fcm.Enabled) _log.LogInformation("Firebase Cloud Messaging is on (website: {Web}).", _fcm.WebConfig != null ? "Firebase" : "Web Push only");
        else _log.LogWarning("Firebase Cloud Messaging is OFF: set Firebase:ProjectId, ClientEmail and PrivateKey in appsettings.Production.json. The mobile app gets no notifications.");
        await foreach (var n in _queue.ReadAllAsync(stoppingToken))
        {
            // Both channels run independently: a failure in one never stops the other
            if (_signer != null)
            {
                try
                {
                    await SendAsync(n, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogWarning(ex, "Web Push for notification {Id} failed", n.Id);
                }
            }
            if (_fcm.Enabled)
            {
                try
                {
                    await SendFirebaseAsync(n, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogWarning(ex, "Firebase push for notification {Id} failed", n.Id);
                }
            }
        }
    }

    /// <summary>Firebase Cloud Messaging: the Android / iOS app and browsers that registered through Firebase.</summary>
    private async Task SendFirebaseAsync(Notification n, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tokens = await db.FcmTokens.Where(t => t.UserId == n.UserId).ToListAsync(ct);
        if (tokens.Count == 0)
        {
            _log.LogInformation("Notification {Id} \"{Title}\": user {UserId} has no app registered (no FCM token), nothing sent to a phone.",
                n.Id, n.Title, n.UserId);
            return;
        }

        // the number on the app icon, like WhatsApp's unread count
        var unread = await db.Notifications.CountAsync(x => x.UserId == n.UserId && !x.IsRead, ct);

        int sent = 0, removed = 0;
        foreach (var t in tokens)
        {
            try
            {
                var result = await _fcm.SendAsync(t, n, ct, unread);
                if (result == FcmResult.Sent) sent++;
                else if (result == FcmResult.RemoveToken)
                {
                    db.FcmTokens.Remove(t);
                    removed++;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _log.LogWarning("Firebase push to token {Id} failed: {Message}", t.Id, ex.Message);
            }
        }
        await db.SaveChangesAsync(ct);
        _log.LogInformation("Notification {Id} \"{Title}\": Firebase sent to {Sent} of {Total} app(s) of user {UserId}{Removed}.",
            n.Id, n.Title, sent, tokens.Count, n.UserId, removed > 0 ? $", {removed} expired token(s) removed" : "");
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // The queue lives in memory: anything still waiting is lost when IIS stops or recycles the app
        var pending = _queue.Pending;
        if (pending > 0)
            _log.LogWarning("API is stopping with {Count} push notification(s) not sent yet; they are lost (they stay in the notification list).", pending);
        await base.StopAsync(cancellationToken);
    }

    private async Task SendAsync(Notification n, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var subs = await db.PushSubscriptions.Where(s => s.UserId == n.UserId).ToListAsync(ct);
        if (subs.Count == 0) return;

        var payload = JsonSerializer.SerializeToUtf8Bytes(new { title = n.Title, body = n.Message, url = n.Link ?? "/notifications", tag = $"n{n.Id}" });
        foreach (var s in subs)
        {
            try
            {
                using var res = await Http.SendAsync(BuildRequest(s, payload), ct);
                if (res.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
                    db.PushSubscriptions.Remove(s); // browser unsubscribed or the subscription expired
                else if (!res.IsSuccessStatusCode)
                    _log.LogWarning("Web Push to subscription {Id} failed: {Status} {Body}", s.Id, (int)res.StatusCode, await res.Content.ReadAsStringAsync(ct));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or CryptographicException or FormatException)
            {
                _log.LogWarning("Web Push to subscription {Id} failed: {Message}", s.Id, ex.Message);
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private HttpRequestMessage BuildRequest(PushSubscription s, byte[] payload)
    {
        var endpoint = new Uri(s.Endpoint);
        var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new ByteArrayContent(Encrypt(s, payload)) };
        req.Headers.TryAddWithoutValidation("Authorization", $"vapid t={VapidToken(endpoint)}, k={_publicKey}");
        req.Headers.Add("TTL", "86400");
        req.Headers.Add("Urgency", "high");
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        req.Content.Headers.ContentEncoding.Add("aes128gcm");
        return req;
    }

    /// <summary>ES256-signed JWT that proves to the push service this server owns the VAPID key.</summary>
    private string VapidToken(Uri endpoint)
    {
        var header = Base64Url.Encode(Encoding.UTF8.GetBytes("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"));
        var claims = Base64Url.Encode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            aud = endpoint.GetLeftPart(UriPartial.Authority),
            exp = DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds(),
            sub = _subject,
        }));
        var unsigned = $"{header}.{claims}";
        var signature = _signer!.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{unsigned}.{Base64Url.Encode(signature)}";
    }

    /// <summary>RFC 8291 message encryption: a single aes128gcm record keyed to the browser's p256dh / auth keys.</summary>
    private static byte[] Encrypt(PushSubscription s, byte[] payload)
    {
        var uaPublic = Base64Url.Decode(s.P256dh);
        var authSecret = Base64Url.Decode(s.Auth);

        using var ua = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = uaPublic[1..33], Y = uaPublic[33..65] },
        });
        using var server = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var p = server.ExportParameters(false);
        var asPublic = new byte[65];
        asPublic[0] = 0x04;
        p.Q.X!.CopyTo(asPublic, 1);
        p.Q.Y!.CopyTo(asPublic, 33);

        var ecdhSecret = server.DeriveRawSecretAgreement(ua.PublicKey);
        var keyInfo = Concat(Encoding.ASCII.GetBytes("WebPush: info\0"), uaPublic, asPublic);
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, ecdhSecret, 32, authSecret, keyInfo);

        var salt = RandomNumberGenerator.GetBytes(16);
        var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));

        var plain = Concat(payload, new byte[] { 0x02 }); // 0x02 = last record, no padding
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(cek, 16)) aes.Encrypt(nonce, plain, cipher, tag);

        var rs = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(rs, 4096);
        return Concat(salt, rs, new byte[] { 65 }, asPublic, cipher, tag);
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(x => x.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }
        return result;
    }
}

internal static class Base64Url
{
    public static string Encode(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decode(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s + new string('=', (4 - s.Length % 4) % 4));
    }
}
