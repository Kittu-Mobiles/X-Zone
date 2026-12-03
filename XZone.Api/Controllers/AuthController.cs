using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;
using XZone.Api.Data;
using XZone.Api.DTOs;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

[Route("api/auth")]
public class AuthController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly TokenService _tokens;
    private readonly NotificationService _notify;
    private readonly EmailService _email;
    private readonly IMemoryCache _cache;
    private readonly IWebHostEnvironment _env;
    private readonly FileStorageService _files;
    private readonly AccountGuard _guard;
    private readonly BookingService _booking;
    private readonly ILogger<AuthController> _log;

    private const int ResetCodeMinutes = 15;
    private const int ResetCodeMaxAttempts = 5;
    private const int ResetCodesPerHour = 3;
    private const int MaxFailedLogins = 5;
    private const int LockoutMinutes = 15;

    public AuthController(AppDbContext db, TokenService tokens, NotificationService notify, EmailService email,
        IMemoryCache cache, IWebHostEnvironment env, FileStorageService files, AccountGuard guard, BookingService booking,
        ILogger<AuthController> log)
    {
        _guard = guard;
        _booking = booking;
        _db = db;
        _tokens = tokens;
        _notify = notify;
        _email = email;
        _cache = cache;
        _env = env;
        _files = files;
        _log = log;
    }

    private async Task<object> AuthResponse(User user)
    {
        var provider = user.Role == UserRole.Provider
            ? await _db.Providers.Where(p => p.UserId == user.Id)
                .Select(p => new
                {
                    p.Id, p.BusinessName, p.Status, p.RejectionReason, p.SubscriptionValidTo, p.TrialUsed,
                    PlanName = p.SubscriptionPlan != null ? p.SubscriptionPlan.Name : null,
                    OnFree = p.SubscriptionPlan != null && p.SubscriptionPlan.MonthlyPrice == 0,
                    TrialPlan = p.SubscriptionPlan != null && p.SubscriptionPlan.MonthlyPrice == 0 && p.SubscriptionPlan.ActiveDays > 0,
                })
                .FirstOrDefaultAsync()
            : null;
        var now = DateTime.UtcNow;
        var country = user.CountryId == null ? null
            : await _db.Countries.Where(c => c.Id == user.CountryId).Select(c => new { c.Name, c.CurrencyCode }).FirstOrDefaultAsync();
        var perks = user.Role == UserRole.User ? await _booking.GetMemberPerksAsync(user.Id) : null;

        return new
        {
            token = _tokens.CreateToken(user),
            user = new
            {
                user.Id,
                user.FullName,
                user.Email,
                user.Mobile,
                user.DateOfBirth,
                user.ProfileImageUrl,
                user.MustChangePassword,
                user.CountryId,
                Country = country?.Name,
                CurrencyCode = country?.CurrencyCode,
                // customers: active membership and how far ahead they can book
                MembershipPlan = perks?.PlanName,
                BookAheadDays = perks?.BookAheadDays ?? PlanCatalog.StandardBookAheadDays,
                Role = user.Role.ToString(),
                ProviderId = provider?.Id,
                BusinessName = provider?.BusinessName,
                ProviderStatus = provider?.Status.ToString(),
                RejectionReason = provider?.RejectionReason,
                // providers: the plan and its end; a used-up free trial means "choose a plan" reminders
                PlanName = provider?.PlanName,
                PlanEndsAt = provider?.SubscriptionValidTo,
                TrialEndsAt = provider is { OnFree: true } && provider.SubscriptionValidTo > now ? provider.SubscriptionValidTo : null,
                TrialEnded = provider is { TrialPlan: true, TrialUsed: true } && (provider.SubscriptionValidTo == null || provider.SubscriptionValidTo <= now),
            }
        };
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(LoginRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user?.LockoutUntil > DateTime.UtcNow)
            return Fail($"Too many wrong passwords. Try again in {LockoutMinutes} minutes, or reset your password.", 429);

        if (user == null || !PasswordHasher.Verify(req.Password, user.PasswordHash))
        {
            if (user != null && ++user.FailedLoginCount >= MaxFailedLogins)
            {
                user.FailedLoginCount = 0;
                user.LockoutUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
            }
            if (user != null) await _db.SaveChangesAsync();
            return Fail("Invalid email or password.", 401);
        }
        if (user.IsBlocked)
            return Fail("Your account has been blocked. Please contact support.", 403);

        user.FailedLoginCount = 0;
        user.LockoutUntil = null;
        // The demo passwords are public, so on the live site such an account must pick a new one first
        if (!_env.IsDevelopment() && AccountGuard.DemoPasswords.Contains(req.Password) && !user.MustChangePassword)
        {
            user.MustChangePassword = true;
            _guard.Forget(user.Id);
        }
        await _db.SaveChangesAsync();
        return Ok(await AuthResponse(user));
    }

    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register(RegisterUserRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Email == email))
            return Fail("An account with this email already exists.");
        if (req.CountryId != null && !await _db.Countries.AnyAsync(c => c.Id == req.CountryId && c.IsActive))
            return Fail("Invalid country.");

        var user = new User
        {
            FullName = req.FullName.Trim(),
            Email = email,
            Mobile = req.Mobile.Trim(),
            PasswordHash = PasswordHasher.Hash(req.Password),
            Role = UserRole.User,
            CountryId = req.CountryId,
        };
        // new customers start on the free membership trial (e.g. 3 days), if the Super Admin offers one
        var freeMembership = await PlanCatalog.FreePlanAsync(_db, PlanAudience.User);
        if (freeMembership is { IsActive: true })
        {
            user.SubscriptionPlanId = freeMembership.Id;
            user.SubscriptionValidTo = PlanCatalog.EndFrom(freeMembership, DateTime.UtcNow);
            user.TrialUsed = PlanCatalog.IsTrial(freeMembership);
        }
        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        _notify.Add(user.Id, "Welcome to X-Zone!", "Find and book courts, tables, grounds and studios near you.", "/home");
        await _db.SaveChangesAsync();

        return Ok(await AuthResponse(user));
    }

    [HttpPost("register-provider")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> RegisterProvider(RegisterProviderRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Email == email))
            return Fail("An account with this email already exists.");

        var country = await _db.Countries.FindAsync(req.CountryId);
        if (country == null) return Fail("Invalid country.");
        if (!await _db.States.AnyAsync(s => s.Id == req.StateId && s.CountryId == req.CountryId)) return Fail("Invalid state.");
        if (!await _db.Cities.AnyAsync(c => c.Id == req.CityId && c.StateId == req.StateId)) return Fail("Invalid city.");
        if (req.AreaId.HasValue && !await _db.Areas.AnyAsync(a => a.Id == req.AreaId && a.CityId == req.CityId)) return Fail("Invalid area.");
        if (!await _db.Categories.AnyAsync(c => c.Id == req.CategoryId)) return Fail("Invalid business type.");
        var notOffered = await ServiceRules.CheckAsync(_db, req.CategoryId, req.CountryId, req.StateId, req.CityId, req.AreaId);
        if (notOffered != null) return Fail(notOffered);

        var freePlan = await PlanCatalog.FreePlanAsync(_db, PlanAudience.Provider);

        var user = new User
        {
            FullName = req.OwnerName.Trim(),
            Email = email,
            Mobile = req.Mobile.Trim(),
            PasswordHash = PasswordHasher.Hash(req.Password),
            Role = UserRole.Provider,
        };
        var provider = new Provider
        {
            User = user,
            BusinessName = req.BusinessName.Trim(),
            OwnerName = req.OwnerName.Trim(),
            Email = email,
            Mobile = req.Mobile.Trim(),
            Description = req.Description ?? "",
            CategoryId = req.CategoryId,
            CountryId = req.CountryId,
            StateId = req.StateId,
            CityId = req.CityId,
            AreaId = req.AreaId,
            Address = req.Address.Trim(),
            Latitude = req.Latitude,
            Longitude = req.Longitude,
            CurrencyCode = country.CurrencyCode,
            Status = ProviderStatus.Pending,
            SubscriptionPlanId = freePlan?.Id,
            // the free plan is a one-time trial of the plan's active days (e.g. 14), starting now
            SubscriptionValidTo = freePlan == null ? null : PlanCatalog.EndFrom(freePlan, DateTime.UtcNow),
            TrialUsed = freePlan != null && PlanCatalog.IsTrial(freePlan),
        };
        _db.Providers.Add(provider);
        await _db.SaveChangesAsync();

        _notify.Add(user.Id, "Registration received",
            "Upload your business documents. Your dashboard unlocks fully once an admin verifies your business.",
            "/provider/profile");
        var admins = await _db.Users.Where(u => u.Role == UserRole.Admin).Select(u => u.Id).ToListAsync();
        foreach (var adminId in admins)
            _notify.Add(adminId, "New provider registration", $"{provider.BusinessName} is waiting for approval.", "/admin/providers");
        await _db.SaveChangesAsync();

        return Ok(await AuthResponse(user));
    }

    /// <summary>
    /// Sends a 6-digit code that reset-password accepts for 15 minutes: by email, and by SMS / WhatsApp to the
    /// account's mobile when the Super Admin switched that on (Admin > Integrations).
    /// </summary>
    [HttpPost("forgot-password")]
    [EnableRateLimiting("reset")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest req, [FromServices] TwilioService twilio, [FromServices] SmsQueue sms)
    {
        var bySms = twilio.Wants(SmsKind.PasswordReset);
        // Without email or SMS settings the code is only handed back on a developer machine
        if (!_email.IsConfigured && !bySms && !_env.IsDevelopment())
            return Fail("Password reset is not set up yet. Please contact support.", 503);

        // Same answers whether or not the account exists, so emails can't be probed here
        var email = req.Email.Trim().ToLowerInvariant();
        if (_cache.TryGetValue("pwreset:" + email, out _))
            return Fail("A code was requested a moment ago. Please wait a minute before asking for another.", 429);
        // Each code allows 5 tries, so codes per hour are capped too (otherwise the 6 digits could be guessed)
        var hourKey = "pwreset-hour:" + email;
        var sent = _cache.TryGetValue(hourKey, out int n) ? n : 0;
        if (sent >= ResetCodesPerHour)
            return Fail("Too many reset codes were requested for this email. Please try again in an hour.", 429);
        _cache.Set(hourKey, sent + 1, TimeSpan.FromHours(1));
        _cache.Set("pwreset:" + email, true, TimeSpan.FromMinutes(1));

        const string message = "If an account exists for that email, a 6-digit reset code is on its way.";
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user == null || user.IsBlocked) return Ok(new { message });

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        user.ResetCodeHash = PasswordHasher.Hash(code);
        user.ResetCodeExpiresAt = DateTime.UtcNow.AddMinutes(ResetCodeMinutes);
        user.ResetCodeAttempts = 0;
        await _db.SaveChangesAsync();

        if (bySms)
            sms.ToUser(user.Id, SmsKind.PasswordReset,
                $"X-Zone: your password reset code is {code}. It works for {ResetCodeMinutes} minutes. Don't share it with anyone.");

        if (!_email.IsConfigured)
            return bySms ? Ok(new { message }) : Ok(new { message, devCode = code });

        try
        {
            await _email.SendAsync(user.Email, "Your X-Zone password reset code",
                $"<p>Hi {System.Net.WebUtility.HtmlEncode(user.FullName)},</p>" +
                $"<p>Your X-Zone password reset code is</p><p style='font-size:28px;font-weight:700;letter-spacing:6px'>{code}</p>" +
                $"<p>It works for {ResetCodeMinutes} minutes. If you didn't ask for this, you can ignore this email.</p>");
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not send the password reset email");
            // the code still reaches the phone by SMS / WhatsApp
            if (!bySms) return Fail("We couldn't send the reset email. Please try again later.", 502);
        }
        return Ok(new { message });
    }

    [HttpPost("reset-password")]
    [EnableRateLimiting("reset")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest req)
    {
        const string invalid = "That code is wrong or has expired. Request a new one.";
        var email = req.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user == null || user.IsBlocked || user.ResetCodeHash == null || user.ResetCodeExpiresAt < DateTime.UtcNow)
            return Fail(invalid);

        if (!PasswordHasher.Verify(req.Code.Trim(), user.ResetCodeHash))
        {
            // a 6-digit code is guessable, so it dies after a few wrong tries
            if (++user.ResetCodeAttempts >= ResetCodeMaxAttempts)
                user.ResetCodeHash = null;
            await _db.SaveChangesAsync();
            return Fail(invalid);
        }

        if (AccountGuard.DemoPasswords.Contains(req.NewPassword))
            return Fail("That password is publicly known. Please choose a different one.");

        user.PasswordHash = PasswordHasher.Hash(req.NewPassword);
        user.ResetCodeHash = null;
        user.ResetCodeExpiresAt = null;
        user.ResetCodeAttempts = 0;
        user.MustChangePassword = false;
        user.FailedLoginCount = 0;
        user.LockoutUntil = null;
        user.TokenVersion++; // signs out every device that used the old password
        _guard.Forget(user.Id);
        _notify.Add(user.Id, "Password changed", "Your password was reset. If this wasn't you, contact support right away.", "/profile");
        await _db.SaveChangesAsync();
        return Ok(new { message = "Password updated. You can sign in now." });
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = await _db.Users.FindAsync(CurrentUserId);
        if (user == null) return Fail("User not found.", 404);
        return Ok(await AuthResponse(user));
    }

    [Authorize]
    [HttpPost("me")]
    public async Task<IActionResult> UpdateMe(UpdateProfileRequest req)
    {
        var user = await _db.Users.FindAsync(CurrentUserId);
        if (user == null) return Fail("User not found.", 404);
        if (req.CountryId != null && req.CountryId != user.CountryId)
        {
            if (!await _db.Countries.AnyAsync(c => c.Id == req.CountryId && c.IsActive)) return Fail("Invalid country.");
            user.CountryId = req.CountryId;
        }
        user.FullName = req.FullName.Trim();
        user.Mobile = req.Mobile.Trim();
        await _db.SaveChangesAsync();
        return Ok(await AuthResponse(user));
    }

    /// <summary>Uploads (or replaces) the signed-in account's profile picture. Works for every role.</summary>
    [Authorize]
    [HttpPost("me/photo")]
    [RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> UploadPhoto(IFormFile file)
    {
        var user = await _db.Users.FindAsync(CurrentUserId);
        if (user == null) return Fail("User not found.", 404);
        if (file == null || file.Length == 0) return Fail("Please choose an image.");
        if (!FileStorageService.IsImage(file.FileName)) return Fail("Profile picture must be an image (jpg, png, webp, gif).");
        if (file.Length > 5_000_000) return Fail("Profile picture must be under 5 MB.");

        var old = user.ProfileImageUrl;
        user.ProfileImageUrl = await _files.SaveAsync(file, $"avatars/{user.Id}");
        await _db.SaveChangesAsync();
        if (!string.IsNullOrEmpty(old)) _files.Delete(old);
        return Ok(await AuthResponse(user));
    }

    /// <summary>Removes the signed-in account's profile picture (initials are shown again).</summary>
    [Authorize]
    [HttpPost("me/photo/delete")]
    public async Task<IActionResult> DeletePhoto()
    {
        var user = await _db.Users.FindAsync(CurrentUserId);
        if (user == null) return Fail("User not found.", 404);
        if (!string.IsNullOrEmpty(user.ProfileImageUrl))
        {
            _files.Delete(user.ProfileImageUrl);
            user.ProfileImageUrl = null;
            await _db.SaveChangesAsync();
        }
        return Ok(await AuthResponse(user));
    }

    [Authorize]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest req)
    {
        var user = await _db.Users.FindAsync(CurrentUserId);
        if (user == null) return Fail("User not found.", 404);
        if (!PasswordHasher.Verify(req.CurrentPassword, user.PasswordHash))
            return Fail("Current password is incorrect.");
        if (req.NewPassword == req.CurrentPassword)
            return Fail("The new password must be different from the current one.");
        if (AccountGuard.DemoPasswords.Contains(req.NewPassword))
            return Fail("That password is publicly known. Please choose a different one.");

        user.PasswordHash = PasswordHasher.Hash(req.NewPassword);
        user.MustChangePassword = false;
        user.TokenVersion++; // signs out other devices; this one gets the fresh token below
        await _db.SaveChangesAsync();
        _guard.Forget(user.Id);
        return Ok(await AuthResponse(user));
    }
}
