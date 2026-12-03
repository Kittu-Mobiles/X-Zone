using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.DTOs;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

[Authorize]
[Route("api/reviews")]
public class ReviewsController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly NotificationService _notify;

    public ReviewsController(AppDbContext db, NotificationService notify)
    {
        _db = db;
        _notify = notify;
    }

    [Authorize(Roles = "User")]
    [HttpPost]
    public async Task<IActionResult> Create(CreateReviewRequest req)
    {
        var b = await _db.Bookings.Include(x => x.Provider).Include(x => x.Facility)
            .FirstOrDefaultAsync(x => x.Id == req.BookingId && x.UserId == CurrentUserId);
        if (b == null) return Fail("Booking not found.", 404);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var eligible = b.BookingStatus == BookingStatus.Completed ||
                       (b.BookingStatus == BookingStatus.Confirmed && b.BookingDate <= today);
        if (!eligible) return Fail("You can review a booking after you have played/used the facility.");
        if (await _db.Reviews.AnyAsync(r => r.BookingId == b.Id)) return Fail("You have already reviewed this booking.");

        var review = new Review
        {
            BookingId = b.Id,
            UserId = CurrentUserId,
            ProviderId = b.ProviderId,
            Rating = req.Rating,
            Comment = req.Comment?.Trim() ?? "",
        };
        _db.Reviews.Add(review);
        _notify.Add(b.Provider!.UserId, "New review", $"You received a {req.Rating}★ review for {b.Facility!.Name}.", "/provider/reviews");
        await _db.SaveChangesAsync();
        return Ok(new { review.Id, review.Rating, review.Comment, review.CreatedAt });
    }

    [HttpGet("my")]
    public async Task<IActionResult> My() =>
        Ok(await _db.Reviews.Where(r => r.UserId == CurrentUserId).OrderByDescending(r => r.CreatedAt)
            .Select(r => new { r.Id, r.Rating, r.Comment, r.ProviderReply, r.CreatedAt, r.ProviderId, ProviderName = r.Provider!.BusinessName })
            .ToListAsync());
}

[Authorize]
[Route("api/notifications")]
public class NotificationsController : ApiControllerBase
{
    private readonly AppDbContext _db;
    public NotificationsController(AppDbContext db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> List() =>
        Ok(await _db.Notifications.Where(n => n.UserId == CurrentUserId)
            .OrderByDescending(n => n.CreatedAt).Take(100).ToListAsync());

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount() =>
        Ok(new { count = await _db.Notifications.CountAsync(n => n.UserId == CurrentUserId && !n.IsRead) });

    [HttpPost("{id:int}/read")]
    public async Task<IActionResult> MarkRead(int id)
    {
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == CurrentUserId);
        if (n == null) return Fail("Notification not found.", 404);
        n.IsRead = true;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead()
    {
        var list = await _db.Notifications.Where(x => x.UserId == CurrentUserId && !x.IsRead).ToListAsync();
        list.ForEach(n => n.IsRead = true);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}

[Authorize]
[Route("api/push")]
public class PushController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly FirebaseMessaging _fcm;
    public PushController(AppDbContext db, IConfiguration config, FirebaseMessaging fcm)
    {
        _db = db;
        _config = config;
        _fcm = fcm;
    }

    /// <summary>
    /// What this device can use: the Web Push (VAPID) key, and the Firebase web settings when Firebase is set up.
    /// Every value here is public (it ships inside the web / mobile app anyway).
    /// </summary>
    [AllowAnonymous]
    [HttpGet("config")]
    public IActionResult Config() => Ok(new
    {
        webPushKey = string.IsNullOrWhiteSpace(_config["WebPush:PublicKey"]) ? null : _config["WebPush:PublicKey"],
        firebase = _fcm.WebConfig,
    });

    /// <summary>The Android / iOS app (or the website) registers its Firebase token after sign-in and whenever it changes.</summary>
    [HttpPost("fcm/register")]
    public async Task<IActionResult> RegisterFcm(FcmRegisterRequest req)
    {
        var token = req.Token.Trim();
        if (!FirebaseMessaging.IsFcmToken(token))
            return Fail("This is not a Firebase (FCM) token. Send the native device token " +
                        "(Expo: (await Notifications.getDevicePushTokenAsync()).data), not an Expo push token (ExponentPushToken[...]).");
        // One row per token: a phone that changes hands (logout / login) follows the new user
        var row = await _db.FcmTokens.FirstOrDefaultAsync(t => t.Token == token);
        if (row == null)
        {
            row = new FcmToken { Token = token };
            _db.FcmTokens.Add(row);
        }
        row.UserId = CurrentUserId;
        row.Platform = req.Platform.ToLowerInvariant();
        row.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(new { enabled = _fcm.Enabled });
    }

    /// <summary>
    /// Sends the signed-in user a test notification through every channel (Web Push + Firebase), so they can
    /// check that alerts reach their phone / browser. It also appears in their notification list.
    /// </summary>
    [HttpPost("test")]
    public async Task<IActionResult> Test([FromServices] NotificationService notify)
    {
        var devices = await _db.PushSubscriptions.CountAsync(s => s.UserId == CurrentUserId);
        var apps = await _db.FcmTokens.CountAsync(t => t.UserId == CurrentUserId);
        notify.Add(CurrentUserId, "Test notification", "Notifications are working on this device. 🎉", "/notifications");
        await _db.SaveChangesAsync();
        return Ok(new { webPushDevices = devices, firebaseDevices = apps, firebaseEnabled = _fcm.Enabled });
    }

    /// <summary>On logout or when the user turns notifications off on that device.</summary>
    [HttpPost("fcm/unregister")]
    public async Task<IActionResult> UnregisterFcm(FcmUnregisterRequest req)
    {
        var token = req.Token.Trim();
        var rows = await _db.FcmTokens.Where(t => t.Token == token && t.UserId == CurrentUserId).ToListAsync();
        _db.FcmTokens.RemoveRange(rows);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>VAPID public key the browser needs to create a subscription.</summary>
    [AllowAnonymous]
    [HttpGet("public-key")]
    public IActionResult PublicKey()
    {
        var key = _config["WebPush:PublicKey"];
        return string.IsNullOrWhiteSpace(key) ? Fail("Push notifications are not configured.", 404) : Ok(new { publicKey = key });
    }

    [HttpPost("subscribe")]
    public async Task<IActionResult> Subscribe(PushSubscribeRequest req)
    {
        // One row per browser: a device that changes hands (logout / login) follows the new user
        var sub = await _db.PushSubscriptions.FirstOrDefaultAsync(s => s.Endpoint == req.Endpoint);
        if (sub == null)
        {
            sub = new PushSubscription { Endpoint = req.Endpoint };
            _db.PushSubscriptions.Add(sub);
        }
        sub.UserId = CurrentUserId;
        sub.P256dh = req.Keys.P256dh;
        sub.Auth = req.Keys.Auth;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("unsubscribe")]
    public async Task<IActionResult> Unsubscribe(PushUnsubscribeRequest req)
    {
        var subs = await _db.PushSubscriptions.Where(s => s.Endpoint == req.Endpoint && s.UserId == CurrentUserId).ToListAsync();
        _db.PushSubscriptions.RemoveRange(subs);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}

[Authorize]
[Route("api/complaints")]
public class ComplaintsController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly NotificationService _notify;

    public ComplaintsController(AppDbContext db, NotificationService notify)
    {
        _db = db;
        _notify = notify;
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateComplaintRequest req)
    {
        var c = new Complaint
        {
            UserId = CurrentUserId,
            ProviderId = req.ProviderId,
            BookingId = req.BookingId,
            Subject = req.Subject.Trim(),
            Description = req.Description.Trim(),
        };
        _db.Complaints.Add(c);
        var admins = await _db.Users.Where(u => u.Role == UserRole.Admin).Select(u => u.Id).ToListAsync();
        foreach (var a in admins) _notify.Add(a, "New complaint", c.Subject, "/admin/complaints");
        await _db.SaveChangesAsync();
        return Ok(new { c.Id, c.Subject, c.Status, c.CreatedAt });
    }

    [HttpGet("my")]
    public async Task<IActionResult> My() =>
        Ok(await _db.Complaints.Where(c => c.UserId == CurrentUserId).OrderByDescending(c => c.CreatedAt)
            .Select(c => new
            {
                c.Id, c.Subject, c.Description, c.Status, c.AdminResponse, c.CreatedAt,
                ProviderName = c.Provider != null ? c.Provider.BusinessName : null,
                BookingNumber = c.Booking != null ? c.Booking.BookingNumber : null,
            }).ToListAsync());
}
