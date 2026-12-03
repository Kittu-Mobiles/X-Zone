using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.DTOs;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

/// <summary>Platform admin: users, providers, verification, bookings, payments,
/// reviews, complaints, coupons, subscriptions, commission and reports.
/// (Countries/States/Cities/Areas and Categories live in their own controllers.)</summary>
[Authorize(Roles = "Admin")]
[Route("api/admin")]
public class AdminController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly BookingService _booking;
    private readonly NotificationService _notify;
    private readonly AccountGuard _guard;
    private readonly FileStorageService _files;

    public AdminController(AppDbContext db, BookingService booking, NotificationService notify, AccountGuard guard, FileStorageService files)
    {
        _db = db;
        _booking = booking;
        _notify = notify;
        _guard = guard;
        _files = files;
    }

    // =========================================================== dashboard
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard()
    {
        await _booking.ExpireStaleAsync();
        var bookings = await _db.Bookings
            .Select(b => new { b.BookingDate, b.BookingStatus, b.PaymentStatus, b.FinalAmount, b.CommissionAmount, b.CurrencyCode, b.CreatedAt })
            .ToListAsync();
        var paid = bookings.Where(b => b.PaymentStatus == PaymentStatus.Paid && b.BookingStatus != BookingStatus.Cancelled).ToList();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var recent = await _db.Bookings.OrderByDescending(b => b.CreatedAt).Take(8).Select(BookingDto.Projection).ToListAsync();
        var pending = await _db.Providers.Where(p => p.Status == ProviderStatus.Pending).OrderBy(p => p.CreatedAt)
            .Select(p => new { p.Id, p.BusinessName, p.OwnerName, City = p.City!.Name, Country = p.Country!.Name, Category = p.Category!.Name, p.CreatedAt })
            .Take(10).ToListAsync();

        return Ok(new
        {
            Users = await _db.Users.CountAsync(u => u.Role == UserRole.User),
            Providers = await _db.Providers.CountAsync(),
            ApprovedProviders = await _db.Providers.CountAsync(p => p.Status == ProviderStatus.Approved),
            PendingProviders = await _db.Providers.CountAsync(p => p.Status == ProviderStatus.Pending),
            Facilities = await _db.Facilities.CountAsync(),
            TotalBookings = bookings.Count,
            TodayBookings = bookings.Count(b => b.BookingDate == today),
            OpenComplaints = await _db.Complaints.CountAsync(c => c.Status == ComplaintStatus.Open || c.Status == ComplaintStatus.InProgress),
            // Money is grouped by currency - never add INR and USD together
            RevenueByCurrency = paid.GroupBy(b => b.CurrencyCode).Select(g => new
            {
                Currency = g.Key,
                Gross = g.Sum(x => x.FinalAmount),
                Commission = g.Sum(x => x.CommissionAmount),
                Bookings = g.Count(),
            }).ToList(),
            BookingsByStatus = bookings.GroupBy(b => b.BookingStatus).Select(g => new { Status = g.Key, Count = g.Count() }).ToList(),
            Last7Days = Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6))
                .Select(d => new { Date = d, Bookings = bookings.Count(b => b.BookingDate == d) }).ToList(),
            PendingApprovals = pending,
            Recent = recent,
        });
    }

    // =========================================================== users
    [HttpGet("users")]
    public async Task<IActionResult> Users([FromQuery] UserRole? role, [FromQuery] string? q,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize)
    {
        var query = _db.Users.AsQueryable();
        if (role.HasValue) { var r = role.Value; query = query.Where(u => u.Role == r); }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(u => u.FullName.ToLower().Contains(term) || u.Email.Contains(term) || u.Mobile.Contains(term));
        }
        return Ok(await query.OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id).Select(u => new
        {
            u.Id, u.FullName, u.Email, u.Mobile, u.Role, u.IsBlocked, u.CreatedAt, u.DateOfBirth,
            Bookings = _db.Bookings.Count(b => b.UserId == u.Id),
            u.CountryId,
            Country = _db.Countries.Where(c => c.Id == u.CountryId).Select(c => c.Name).FirstOrDefault(),
            u.SubscriptionPlanId, u.SubscriptionValidTo, u.RequestedPlanId, u.PlanRequestedAt,
            Plan = _db.SubscriptionPlans.Where(p => p.Id == u.SubscriptionPlanId).Select(p => p.Name).FirstOrDefault(),
            RequestedPlan = _db.SubscriptionPlans.Where(p => p.Id == u.RequestedPlanId).Select(p => p.Name).FirstOrDefault(),
        }).ToPageAsync(page, pageSize));
    }

    [HttpPost("users/{id:int}/block")]
    public Task<IActionResult> BlockUser(int id) => SetUserBlocked(id, true);

    [HttpPost("users/{id:int}/unblock")]
    public Task<IActionResult> UnblockUser(int id) => SetUserBlocked(id, false);

    /// <summary>Lets a user re-enter a mistyped date of birth (they cannot change it themselves).</summary>
    [HttpPost("users/{id:int}/clear-date-of-birth")]
    public async Task<IActionResult> ClearDateOfBirth(int id)
    {
        var u = await _db.Users.FindAsync(id);
        if (u == null) return Fail("User not found.", 404);
        u.DateOfBirth = null;
        await _db.SaveChangesAsync();
        return Ok(new { u.Id });
    }

    private async Task<IActionResult> SetUserBlocked(int id, bool blocked)
    {
        var u = await _db.Users.FindAsync(id);
        if (u == null) return Fail("User not found.", 404);
        if (u.Role == UserRole.Admin) return Fail("Admins cannot be blocked.");
        u.IsBlocked = blocked;
        if (blocked) u.TokenVersion++; // signs the user out everywhere right away
        await _db.SaveChangesAsync();
        _guard.Forget(u.Id);
        return Ok(new { u.Id, u.IsBlocked });
    }

    // =========================================================== providers
    [HttpGet("providers")]
    public async Task<IActionResult> Providers([FromQuery] ProviderStatus? status, [FromQuery] string? q,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize)
    {
        var query = _db.Providers.AsQueryable();
        if (status.HasValue) { var s = status.Value; query = query.Where(p => p.Status == s); }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(p => p.BusinessName.ToLower().Contains(term) || p.OwnerName.ToLower().Contains(term) || p.Email.Contains(term));
        }
        return Ok(await query.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id).Select(p => new
        {
            p.Id, p.BusinessName, p.OwnerName, p.Email, p.Mobile, p.Status, p.IsFeatured, p.CommissionPercent, p.CreatedAt,
            Category = p.Category!.Name, City = p.City!.Name, Country = p.Country!.Name, p.CurrencyCode,
            Facilities = p.Facilities.Count, Documents = p.Documents.Count,
            Plan = p.SubscriptionPlan != null ? p.SubscriptionPlan.Name : null,
            p.SubscriptionValidTo,
            RequestedPlan = _db.SubscriptionPlans.Where(sp => sp.Id == p.RequestedPlanId).Select(sp => sp.Name).FirstOrDefault(),
        }).ToPageAsync(page, pageSize));
    }

    [HttpGet("providers/{id:int}")]
    public async Task<IActionResult> ProviderDetails(int id)
    {
        var p = await _db.Providers.Where(x => x.Id == id).Select(x => new
        {
            x.Id, x.BusinessName, x.OwnerName, x.Email, x.Mobile, x.Description, x.Address, x.Latitude, x.Longitude,
            x.Status, x.RejectionReason, x.IsFeatured, x.CommissionPercent, x.CurrencyCode, x.CreatedAt, x.ApprovedAt,
            Category = x.Category!.Name, Area = x.Area != null ? x.Area.Name : null, City = x.City!.Name,
            State = x.State!.Name, Country = x.Country!.Name, UserId = x.UserId, UserBlocked = x.User!.IsBlocked,
            Plan = x.SubscriptionPlan != null ? x.SubscriptionPlan.Name : null,
            x.SubscriptionPlanId, x.SubscriptionValidTo, x.RequestedPlanId, x.PlanRequestedAt, x.CountryId,
            RequestedPlan = _db.SubscriptionPlans.Where(sp => sp.Id == x.RequestedPlanId).Select(sp => sp.Name).FirstOrDefault(),
            Documents = x.Documents.Select(d => new { d.Id, d.DocumentType, d.FileName, d.FileUrl, d.IsVerified, d.UploadedAt }).ToList(),
            Media = x.Media.Select(m => new { m.Id, m.Url, m.MediaType, m.Caption }).ToList(),
            Facilities = x.Facilities.Select(f => new { f.Id, f.Name, f.PricePerSlot, f.SlotDurationMinutes, f.Status, Category = f.Category!.Name }).ToList(),
            BookingCount = _db.Bookings.Count(b => b.ProviderId == x.Id),
            Rating = x.Reviews.Average(r => (double?)r.Rating),
        }).FirstOrDefaultAsync();
        return p == null ? Fail("Provider not found.", 404) : Ok(p);
    }

    [HttpPost("providers/{id:int}/approve")]
    public async Task<IActionResult> Approve(int id)
    {
        var p = await _db.Providers.Include(x => x.City).FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return Fail("Provider not found.", 404);
        var firstApproval = p.ApprovedAt == null; // customers hear about a venue once, not on every re-approval
        p.Status = ProviderStatus.Approved;
        p.RejectionReason = null;
        p.ApprovedAt = DateTime.UtcNow;
        _notify.Add(p.UserId, "Business approved 🎉", $"{p.BusinessName} is now live on X-Zone. Add facilities and start taking bookings!", "/provider/dashboard");

        // New venue: tell customers in that country (in-app list + push to the mobile app / browser).
        // Only when customers can actually see it: same check as the venue list (location and service switched on).
        var customersNotified = 0;
        if (firstApproval && await _db.Providers.Where(x => x.Id == p.Id && !x.User!.IsBlocked).WhereLive(_db).AnyAsync())
        {
            var place = p.City != null ? $" in {p.City.Name}" : "";
            customersNotified = await _notify.AddForCustomersAsync(p.CountryId, "New venue on X-Zone 🏟️",
                $"{p.BusinessName}{place} is now on X-Zone. Take a look and book a slot!", $"/providers/{p.Id}");
        }
        await _db.SaveChangesAsync();
        return Ok(new { p.Id, p.Status, customersNotified });
    }

    [HttpPost("providers/{id:int}/reject")]
    public async Task<IActionResult> Reject(int id, RejectRequest req)
    {
        var p = await _db.Providers.FindAsync(id);
        if (p == null) return Fail("Provider not found.", 404);
        p.Status = ProviderStatus.Rejected;
        p.RejectionReason = string.IsNullOrWhiteSpace(req.Reason) ? "Documents could not be verified" : req.Reason;
        _notify.Add(p.UserId, "Business verification rejected", $"Reason: {p.RejectionReason}. Update your documents and contact support.", "/provider/profile");
        await _db.SaveChangesAsync();
        return Ok(new { p.Id, p.Status });
    }

    [HttpPost("providers/{id:int}/block")]
    public async Task<IActionResult> BlockProvider(int id)
    {
        var p = await _db.Providers.FindAsync(id);
        if (p == null) return Fail("Provider not found.", 404);
        p.Status = ProviderStatus.Blocked;
        _notify.Add(p.UserId, "Business blocked", "Your business has been blocked by the X-Zone admin. Contact support for details.");
        await _db.SaveChangesAsync();
        return Ok(new { p.Id, p.Status });
    }

    [HttpPost("providers/{id:int}/unblock")]
    public async Task<IActionResult> UnblockProvider(int id)
    {
        var p = await _db.Providers.FindAsync(id);
        if (p == null) return Fail("Provider not found.", 404);
        p.Status = ProviderStatus.Approved;
        await _db.SaveChangesAsync();
        return Ok(new { p.Id, p.Status });
    }

    [HttpPost("providers/{id:int}/feature")]
    public async Task<IActionResult> ToggleFeatured(int id)
    {
        var p = await _db.Providers.FindAsync(id);
        if (p == null) return Fail("Provider not found.", 404);
        p.IsFeatured = !p.IsFeatured;
        await _db.SaveChangesAsync();
        return Ok(new { p.Id, p.IsFeatured });
    }

    [HttpPost("providers/{id:int}/commission")]
    public async Task<IActionResult> SetCommission(int id, CommissionRequest req)
    {
        var p = await _db.Providers.FindAsync(id);
        if (p == null) return Fail("Provider not found.", 404);
        if (req.CommissionPercent is < 0 or > 100) return Fail("Commission must be between 0 and 100.");
        p.CommissionPercent = req.CommissionPercent;
        await _db.SaveChangesAsync();
        return Ok(new { p.Id, p.CommissionPercent });
    }

    /// <summary>
    /// Sets a provider's plan (after the admin has collected payment). A paid plan runs for the given
    /// months; renewing the same plan before it ends adds the months to the current end date.
    /// </summary>
    [HttpPost("providers/{id:int}/plan")]
    public async Task<IActionResult> SetPlan(int id, SetPlanRequest req)
    {
        var p = await _db.Providers.FindAsync(id);
        if (p == null) return Fail("Provider not found.", 404);
        var plan = await _db.SubscriptionPlans.FindAsync(req.PlanId);
        if (plan == null || plan.Audience != PlanAudience.Provider) return Fail("Provider plan not found.");

        // active for the plan's own number of days; renewing the same running plan adds them to its end date
        PlanActivation.ForProvider(p, plan, _notify);
        await _db.SaveChangesAsync();
        return Ok(new { p.Id, p.SubscriptionPlanId, p.SubscriptionValidTo });
    }

    [HttpPost("providers/{id:int}/plan-request/reject")]
    public async Task<IActionResult> RejectPlanRequest(int id)
    {
        var p = await _db.Providers.FindAsync(id);
        if (p == null) return Fail("Provider not found.", 404);
        if (p.RequestedPlanId == null) return Fail("There is no pending plan request.");
        p.RequestedPlanId = null;
        p.PlanRequestedAt = null;
        _notify.Add(p.UserId, "Plan request declined", "Your plan request was not approved. Contact support for details.", "/provider/subscription");
        await _db.SaveChangesAsync();
        return Ok(new { p.Id });
    }

    /// <summary>Opens a verification document (they are not publicly downloadable).</summary>
    [HttpGet("documents/{id:int}/file")]
    public async Task<IActionResult> DocumentFile(int id)
    {
        var d = await _db.ProviderDocuments.FindAsync(id);
        var path = d == null ? null : _files.PathFor(d.FileUrl);
        if (path == null || !System.IO.File.Exists(path)) return Fail("Document file not found.", 404);
        return PhysicalFile(path, FileStorageService.ContentTypeFor(path));
    }

    [HttpPost("documents/{id:int}/verify")]
    public async Task<IActionResult> VerifyDocument(int id)
    {
        var d = await _db.ProviderDocuments.FindAsync(id);
        if (d == null) return Fail("Document not found.", 404);
        d.IsVerified = !d.IsVerified;
        await _db.SaveChangesAsync();
        return Ok(new { d.Id, d.IsVerified });
    }

    // =========================================================== facilities / bookings / payments
    [HttpGet("facilities")]
    /// <summary>q searches facility, venue, city and category names (on the server, across every page).</summary>
    public async Task<IActionResult> Facilities([FromQuery] string? q,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize)
    {
        var query = _db.Facilities.AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(f => f.Name.ToLower().Contains(term) || f.Provider!.BusinessName.ToLower().Contains(term) ||
                                     f.Provider.City!.Name.ToLower().Contains(term) || f.Category!.Name.ToLower().Contains(term));
        }
        return Ok(await query.OrderBy(f => f.Provider!.BusinessName).ThenBy(f => f.Name).ThenBy(f => f.Id).Select(f => new
        {
            f.Id, f.Name, f.Status, f.PricePerSlot, f.SlotDurationMinutes, f.Capacity,
            Category = f.Category!.Name, CategoryIcon = f.Category.Icon,
            f.ProviderId, ProviderName = f.Provider!.BusinessName, f.Provider.CurrencyCode, City = f.Provider.City!.Name,
        }).ToPageAsync(page, pageSize));
    }

    [HttpGet("bookings")]
    public async Task<IActionResult> Bookings([FromQuery] BookingStatus? status, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? q,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize)
    {
        await _booking.ExpireStaleAsync();
        var query = _db.Bookings.AsQueryable();
        if (status.HasValue) { var s = status.Value; query = query.Where(b => b.BookingStatus == s); }
        if (BookingService.TryParseDate(from, out var f)) query = query.Where(b => b.BookingDate >= f);
        if (BookingService.TryParseDate(to, out var t)) query = query.Where(b => b.BookingDate <= t);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(b => b.BookingNumber.ToLower().Contains(term) || b.User!.FullName.ToLower().Contains(term) ||
                                     b.Provider!.BusinessName.ToLower().Contains(term));
        }
        return Ok(await query.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id).Select(BookingDto.Projection).ToPageAsync(page, pageSize));
    }

    [HttpGet("payments")]
    public async Task<IActionResult> Payments([FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize) =>
        Ok(await _db.Payments.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id).Select(p => new
        {
            p.Id, p.Amount, p.CurrencyCode, p.Method, p.Status, p.TransactionRef, p.CreatedAt,
            p.BookingId, p.Booking!.BookingNumber, p.Booking.CommissionAmount,
            UserName = p.Booking.User!.FullName, ProviderName = p.Booking.Provider!.BusinessName,
        }).ToPageAsync(page, pageSize));

    // =========================================================== refunds + venue payouts
    /// <summary>Every refund on the platform, newest first. status: Pending / Processed / Failed / Manual / Completed.</summary>
    [HttpGet("refunds")]
    public async Task<IActionResult> Refunds([FromQuery] RefundStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize)
    {
        var q = _db.Refunds.AsNoTracking();
        if (status != null) q = q.Where(r => r.Status == status);
        var totals = await _db.Refunds.AsNoTracking().GroupBy(r => r.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), Amount = g.Sum(r => r.Amount) }).ToListAsync();
        var list = await q.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Select(RefundDto.Projection).ToPageAsync(page, pageSize);
        return Ok(new { Totals = totals, Page = list });
    }

    /// <summary>Tries a failed Razorpay refund again.</summary>
    [HttpPost("refunds/{id:int}/retry")]
    public async Task<IActionResult> RetryRefund(int id, [FromServices] RefundService refunds, CancellationToken ct)
    {
        var r = await _db.Refunds.Include(x => x.Booking).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return Fail("Refund not found.", 404);
        if (r.Status != RefundStatus.Failed) return Fail("Only failed refunds can be tried again.");
        if (r.PaymentId == null) return Fail("This refund is paid back by the venue, not through Razorpay.");
        await refunds.RetryAsync(r, ct);
        if (r.Status != RefundStatus.Failed)
            _notify.Add(r.Booking!.UserId, "Refund started",
                $"A refund of {r.CurrencyCode} {r.Amount:N2} for booking #{r.Booking.BookingNumber} has been started; it reaches your account in 5-7 working days.",
                "/bookings");
        await _db.SaveChangesAsync(ct);
        if (r.Status == RefundStatus.Failed) return Fail($"Razorpay refused the refund again: {r.FailureReason}");
        return Ok(await _db.Refunds.Where(x => x.Id == id).Select(RefundDto.Projection).FirstAsync(ct));
    }

    /// <summary>What X-Zone owes each venue from online booking money (collected - refunds - commission - payouts).</summary>
    [HttpGet("settlements")]
    public async Task<IActionResult> Settlements(CancellationToken ct) =>
        Ok(await SettlementLedger.ForAsync(_db, null, ct));

    [HttpGet("settlements/{providerId:int}")]
    public async Task<IActionResult> ProviderSettlements(int providerId, CancellationToken ct)
    {
        var p = await _db.Providers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == providerId, ct);
        if (p == null) return Fail("Venue not found.", 404);
        return Ok(new
        {
            Summary = (await SettlementLedger.ForAsync(_db, providerId, ct)).First(),
            Payouts = await _db.ProviderSettlements.AsNoTracking().Where(s => s.ProviderId == providerId)
                .OrderByDescending(s => s.PaidAt)
                .Select(s => new { s.Id, s.Amount, s.CurrencyCode, s.Reference, s.Note, s.PaidAt }).ToListAsync(ct),
            PayoutTo = new { p.UpiId, p.AccountHolderName, p.BankName, p.AccountNumber, p.IfscCode, p.BranchName },
        });
    }

    /// <summary>Records a transfer X-Zone made to a venue (bank / UPI, done outside the app).</summary>
    [HttpPost("settlements")]
    public async Task<IActionResult> RecordSettlement(SettlementRequest req, CancellationToken ct)
    {
        var p = await _db.Providers.FirstOrDefaultAsync(x => x.Id == req.ProviderId, ct);
        if (p == null) return Fail("Venue not found.", 404);
        var s = new ProviderSettlement
        {
            ProviderId = p.Id, Amount = Math.Round(req.Amount, 2), CurrencyCode = p.CurrencyCode,
            Reference = req.Reference.Trim(), Note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim(),
            PaidAt = req.PaidAt?.ToUniversalTime() ?? DateTime.UtcNow, CreatedByUserId = CurrentUserId,
        };
        _db.ProviderSettlements.Add(s);
        _notify.Add(p.UserId, "Payout sent 💰",
            $"X-Zone sent you {s.CurrencyCode} {s.Amount:N2} for your online bookings (ref {s.Reference}).", "/provider/payments");
        await _db.SaveChangesAsync(ct);
        return Ok(new { s.Id, s.ProviderId, s.Amount, s.CurrencyCode, s.Reference, s.Note, s.PaidAt });
    }

    // =========================================================== reviews / complaints
    [HttpGet("reviews")]
    public async Task<IActionResult> Reviews([FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize) =>
        Ok(await _db.Reviews.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Select(r => new
        {
            r.Id, r.Rating, r.Comment, r.ProviderReply, r.CreatedAt,
            UserName = r.User!.FullName, ProviderName = r.Provider!.BusinessName,
        }).ToPageAsync(page, pageSize));

    [HttpPost("reviews/{id:int}/delete")]
    public async Task<IActionResult> DeleteReview(int id)
    {
        var r = await _db.Reviews.FindAsync(id);
        if (r == null) return Fail("Review not found.", 404);
        _db.Reviews.Remove(r);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("complaints")]
    public async Task<IActionResult> Complaints([FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize) =>
        Ok(await _db.Complaints.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).Select(c => new
        {
            c.Id, c.Subject, c.Description, c.Status, c.AdminResponse, c.CreatedAt,
            UserName = c.User!.FullName, UserEmail = c.User.Email, UserRole = c.User.Role,
            ProviderName = c.Provider != null ? c.Provider.BusinessName : null,
            BookingNumber = c.Booking != null ? c.Booking.BookingNumber : null,
        }).ToPageAsync(page, pageSize));

    [HttpPost("complaints/{id:int}")]
    public async Task<IActionResult> UpdateComplaint(int id, UpdateComplaintRequest req)
    {
        var c = await _db.Complaints.FindAsync(id);
        if (c == null) return Fail("Complaint not found.", 404);
        c.Status = req.Status;
        c.AdminResponse = req.AdminResponse;
        _notify.Add(c.UserId, $"Complaint {c.Status}", $"\"{c.Subject}\" — {c.AdminResponse ?? "Status updated"}");
        await _db.SaveChangesAsync();
        return Ok(new { c.Id, c.Status, c.AdminResponse });
    }

    // =========================================================== coupons
    [HttpGet("coupons")]
    public async Task<IActionResult> Coupons() => Ok(await _db.Coupons.OrderByDescending(c => c.Id).ToListAsync());

    [HttpPost("coupons")]
    public async Task<IActionResult> CreateCoupon(CouponRequest req)
    {
        var c = new Coupon();
        var error = ApplyCoupon(c, req);
        if (error != null) return Fail(error);
        if (await _db.Coupons.AnyAsync(x => x.Code == c.Code)) return Fail("Coupon code already exists.");
        _db.Coupons.Add(c);
        await _db.SaveChangesAsync();
        return Ok(c);
    }

    [HttpPost("coupons/{id:int}")]
    public async Task<IActionResult> UpdateCoupon(int id, CouponRequest req)
    {
        var c = await _db.Coupons.FindAsync(id);
        if (c == null) return Fail("Coupon not found.", 404);
        var error = ApplyCoupon(c, req);
        if (error != null) return Fail(error);
        if (await _db.Coupons.AnyAsync(x => x.Code == c.Code && x.Id != id)) return Fail("Coupon code already exists.");
        await _db.SaveChangesAsync();
        return Ok(c);
    }

    private static string? ApplyCoupon(Coupon c, CouponRequest req)
    {
        if (!BookingService.TryParseDate(req.ValidFrom, out var from) || !BookingService.TryParseDate(req.ValidTo, out var to))
            return "Invalid dates. Use yyyy-MM-dd.";
        if (to < from) return "Valid-to must be after valid-from.";
        c.Code = req.Code.Trim().ToUpperInvariant();
        c.Description = req.Description ?? "";
        c.DiscountPercent = req.DiscountPercent;
        c.MaxDiscount = req.MaxDiscount;
        c.ValidFrom = from;
        c.ValidTo = to;
        c.UsageLimit = req.UsageLimit;
        c.IsActive = req.IsActive;
        return null;
    }

    [HttpPost("coupons/{id:int}/delete")]
    public async Task<IActionResult> DeleteCoupon(int id)
    {
        var c = await _db.Coupons.FindAsync(id);
        if (c == null) return Fail("Coupon not found.", 404);
        _db.Coupons.Remove(c);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // =========================================================== services by location
    /// <summary>
    /// Every service with its on/off state at one place (country, or + state, or + city):
    /// Rule = this place's own switch (null = follows the parent), Enabled = the result,
    /// DecidedBy = which level decided it, Venues = providers of that business type there.
    /// </summary>
    [HttpGet("service-rules")]
    public async Task<IActionResult> ServiceRulesAt([FromQuery] int countryId, [FromQuery] int? stateId, [FromQuery] int? cityId)
    {
        var (error, sId) = await CheckPlace(countryId, stateId, cityId);
        if (error != null) return error;
        stateId = sId;

        var rules = await _db.CategoryLocationRules.AsNoTracking().Where(r => r.CountryId == countryId).ToListAsync();
        var categories = await _db.Categories.OrderBy(c => c.Name).ToListAsync();
        var venues = await _db.Providers
            .Where(p => p.CountryId == countryId && (stateId == null || p.StateId == stateId) && (cityId == null || p.CityId == cityId))
            .GroupBy(p => p.CategoryId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        static string Level(CategoryLocationRule r) => r.CityId != null ? "city" : r.StateId != null ? "state" : "country";
        return Ok(categories.Select(c =>
        {
            var mine = rules.Where(r => r.CategoryId == c.Id).ToList();
            var own = mine.FirstOrDefault(r => r.StateId == stateId && r.CityId == cityId);
            var decides = ServiceRules.Resolve(mine, stateId, cityId);
            var fromParent = ServiceRules.Resolve(mine.Where(r => r != own), stateId, cityId);
            return new
            {
                c.Id, c.Name, c.Icon,
                GloballyActive = c.IsActive,
                Rule = own?.IsEnabled,
                Enabled = decides?.IsEnabled ?? true,
                DecidedBy = decides == null ? "default" : Level(decides),
                ParentEnabled = fromParent?.IsEnabled ?? true,
                Venues = venues.GetValueOrDefault(c.Id),
            };
        }));
    }

    [HttpPost("service-rules")]
    public async Task<IActionResult> SetServiceRule(ServiceRuleRequest req)
    {
        if (!await _db.Categories.AnyAsync(c => c.Id == req.CategoryId)) return Fail("Service not found.");
        if (req.CityId != null && req.StateId == null) return Fail("Choose the state of this city.");
        var (error, _) = await CheckPlace(req.CountryId, req.StateId, req.CityId);
        if (error != null) return error;

        var rule = await _db.CategoryLocationRules.FirstOrDefaultAsync(r =>
            r.CategoryId == req.CategoryId && r.CountryId == req.CountryId && r.StateId == req.StateId && r.CityId == req.CityId);
        if (req.IsEnabled == null)
        {
            if (rule != null) _db.CategoryLocationRules.Remove(rule);
        }
        else if (rule == null)
        {
            _db.CategoryLocationRules.Add(new CategoryLocationRule
            {
                CategoryId = req.CategoryId, CountryId = req.CountryId, StateId = req.StateId, CityId = req.CityId, IsEnabled = req.IsEnabled.Value,
            });
        }
        else
        {
            rule.IsEnabled = req.IsEnabled.Value;
            rule.UpdatedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();
        return Ok(new { req.CategoryId, req.IsEnabled });
    }

    /// <summary>
    /// Every saved location setting (service × country / state / city), newest first, with the place names and how
    /// many venues of that service are there. The Super Admin can switch each one on/off or delete it.
    /// </summary>
    [HttpGet("service-rules/all")]
    public async Task<IActionResult> AllServiceRules()
    {
        var rules = await _db.CategoryLocationRules.AsNoTracking()
            .OrderByDescending(r => r.UpdatedAt).ThenByDescending(r => r.Id).ToListAsync();
        var categories = await _db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => new { c.Name, c.Icon, c.IsActive });
        var countries = await _db.Countries.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);
        var stateIds = rules.Where(r => r.StateId != null).Select(r => r.StateId!.Value).Distinct().ToList();
        var cityIds = rules.Where(r => r.CityId != null).Select(r => r.CityId!.Value).Distinct().ToList();
        var states = await _db.States.AsNoTracking().Where(s => stateIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name);
        var cities = await _db.Cities.AsNoTracking().Where(c => cityIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        var venues = await _db.Providers.AsNoTracking()
            .Select(p => new { p.CategoryId, p.CountryId, p.StateId, p.CityId }).ToListAsync();

        return Ok(rules.Select(r => new
        {
            r.Id, r.CategoryId, r.CountryId, r.StateId, r.CityId, r.IsEnabled, r.UpdatedAt,
            CategoryName = categories.GetValueOrDefault(r.CategoryId)?.Name ?? "?",
            CategoryIcon = categories.GetValueOrDefault(r.CategoryId)?.Icon ?? "",
            CategoryActive = categories.GetValueOrDefault(r.CategoryId)?.IsActive ?? false,
            Country = countries.GetValueOrDefault(r.CountryId) ?? "?",
            State = r.StateId is int s ? states.GetValueOrDefault(s) : null,
            City = r.CityId is int c ? cities.GetValueOrDefault(c) : null,
            Level = r.CityId != null ? "city" : r.StateId != null ? "state" : "country",
            Venues = venues.Count(v => v.CategoryId == r.CategoryId && v.CountryId == r.CountryId &&
                                       (r.StateId == null || v.StateId == r.StateId) && (r.CityId == null || v.CityId == r.CityId)),
        }));
    }

    /// <summary>Switches a saved location setting on ↔ off.</summary>
    [HttpPost("service-rules/{id:int}/toggle")]
    public async Task<IActionResult> ToggleServiceRule(int id)
    {
        var rule = await _db.CategoryLocationRules.FirstOrDefaultAsync(r => r.Id == id);
        if (rule == null) return Fail("Setting not found.", 404);
        rule.IsEnabled = !rule.IsEnabled;
        rule.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(new { rule.Id, rule.IsEnabled });
    }

    /// <summary>Deletes a saved location setting: that place follows its state / country (or the default: on) again.</summary>
    [HttpPost("service-rules/{id:int}/delete")]
    public async Task<IActionResult> DeleteServiceRule(int id)
    {
        var rule = await _db.CategoryLocationRules.FirstOrDefaultAsync(r => r.Id == id);
        if (rule == null) return Fail("Setting not found.", 404);
        _db.CategoryLocationRules.Remove(rule);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Checks the country / state / city belong together; returns the city's state when only the city was given.</summary>
    private async Task<(IActionResult? error, int? stateId)> CheckPlace(int countryId, int? stateId, int? cityId)
    {
        if (!await _db.Countries.AnyAsync(c => c.Id == countryId)) return (Fail("Country not found."), null);
        if (cityId != null)
        {
            var cityState = await _db.Cities.Where(c => c.Id == cityId).Select(c => (int?)c.StateId).FirstOrDefaultAsync();
            if (cityState == null || (stateId != null && cityState != stateId)) return (Fail("City not found in this state."), null);
            stateId = cityState;
        }
        if (stateId != null && !await _db.States.AnyAsync(s => s.Id == stateId && s.CountryId == countryId))
            return (Fail("State not found in this country."), null);
        return (null, stateId);
    }

    // =========================================================== subscription plans
    /// <summary>
    /// All plans (audience = Provider | User to filter). MonthlyPrice is in rupees (null = an older plan
    /// that still needs its rupee price). Prices = what each country pays (converted, or custom).
    /// CustomPrices = the countries with a fixed price of their own.
    /// </summary>
    [HttpGet("plans")]
    public async Task<IActionResult> Plans([FromQuery] PlanAudience? audience)
    {
        var countries = await _db.Countries.AsNoTracking().OrderBy(c => c.Name).ToListAsync();
        var plans = await _db.SubscriptionPlans.AsNoTracking().Include(p => p.Prices)
            .Where(p => audience == null || p.Audience == audience).OrderBy(p => p.Id).ToListAsync();
        var providerCounts = await _db.Providers.Where(x => x.SubscriptionPlanId != null)
            .GroupBy(x => x.SubscriptionPlanId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var userCounts = await _db.Users.Where(x => x.SubscriptionPlanId != null)
            .GroupBy(x => x.SubscriptionPlanId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);

        return Ok(plans.Select(p =>
        {
            var inRupees = p.MonthlyPrice == 0 || string.Equals(p.CurrencyCode, PlanCatalog.BaseCurrency, StringComparison.OrdinalIgnoreCase);
            return new
            {
                p.Id, p.Name, p.Audience, IsFree = p.MonthlyPrice == 0,
                MonthlyPrice = inRupees ? p.MonthlyPrice : (decimal?)null,
                NeedsRupeePrice = !inRupees,
                p.MaxFacilities, p.CommissionPercent,
                p.BookingDiscountPercent, p.BookAheadDays, p.FreeLateCancellation, p.Features, p.IsActive, p.ActiveDays,
                Prices = countries.Select(c => new { c, price = PlanCatalog.PriceIn(p, c, out var custom), custom })
                    .Where(x => x.price != null)
                    .Select(x => new
                    {
                        CountryId = x.c.Id, Country = x.c.Name, CountryCode = x.c.Code,
                        MonthlyPrice = x.price, x.c.CurrencyCode, IsCustom = x.custom,
                    }),
                // countries this paid plan can't be priced in yet (no exchange rate), so the list shows them too
                MissingRates = p.MonthlyPrice == 0 || !inRupees
                    ? Enumerable.Empty<object>()
                    : countries.Where(c => PlanCatalog.PriceIn(p, c, out _) == null)
                        .Select(c => (object)new { CountryId = c.Id, Country = c.Name, CountryCode = c.Code, c.CurrencyCode }),
                CustomPrices = p.Prices.Select(x => new { x.CountryId, x.MonthlyPrice }),
                Subscribers = p.Audience == PlanAudience.Provider ? providerCounts.GetValueOrDefault(p.Id) : userCounts.GetValueOrDefault(p.Id),
            };
        }));
    }

    [HttpPost("plans")]
    public async Task<IActionResult> CreatePlan(PlanRequest req)
    {
        var p = new SubscriptionPlan();
        var error = await ApplyPlanAsync(p, req);
        if (error != null) return Fail(error);
        _db.SubscriptionPlans.Add(p);
        await _db.SaveChangesAsync();
        return Ok(new { p.Id });
    }

    [HttpPost("plans/{id:int}")]
    public async Task<IActionResult> UpdatePlan(int id, PlanRequest req)
    {
        var p = await _db.SubscriptionPlans.Include(x => x.Prices).FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return Fail("Plan not found.", 404);
        if (req.Audience != p.Audience) return Fail("A plan cannot move between providers and users. Create a new plan instead.");
        var error = await ApplyPlanAsync(p, req);
        if (error != null) return Fail(error);
        await _db.SaveChangesAsync();
        return Ok(new { p.Id });
    }

    private async Task<string?> ApplyPlanAsync(SubscriptionPlan p, PlanRequest req)
    {
        var prices = (req.Prices ?? new()).Where(x => x.MonthlyPrice is > 0).ToList();
        if (prices.Select(x => x.CountryId).Distinct().Count() != prices.Count) return "Each country can have only one custom price.";
        var countryIds = prices.Select(x => x.CountryId).ToList();
        var priced = await _db.Countries.Where(c => countryIds.Contains(c.Id)).ToListAsync();
        if (priced.Count != countryIds.Count) return "Unknown country in the custom prices.";
        if (!req.IsFree && req.MonthlyPrice <= 0) return "Enter the monthly price in rupees (₹), or tick Free plan.";

        p.Name = req.Name.Trim();
        p.Audience = req.Audience;
        // the price is in rupees; other countries convert it with their exchange rate
        p.MonthlyPrice = req.IsFree ? 0 : req.MonthlyPrice;
        p.CurrencyCode = PlanCatalog.BaseCurrency;
        // a rupee country's price is the rupee price itself, so no custom price is kept for it
        prices = prices.Where(x => priced.First(c => c.Id == x.CountryId).CurrencyCode != PlanCatalog.BaseCurrency).ToList();
        p.MaxFacilities = req.Audience == PlanAudience.Provider ? Math.Max(0, req.MaxFacilities) : 0;
        p.CommissionPercent = req.Audience == PlanAudience.Provider ? req.CommissionPercent : 0;
        p.BookingDiscountPercent = req.Audience == PlanAudience.User ? req.BookingDiscountPercent : 0;
        p.BookAheadDays = req.Audience == PlanAudience.User ? req.BookAheadDays : 0;
        p.FreeLateCancellation = req.Audience == PlanAudience.User && req.FreeLateCancellation;
        p.ActiveDays = Math.Clamp(req.ActiveDays, 0, 3650);
        p.Features = req.Features ?? "";
        p.IsActive = req.IsActive;

        // replace the custom prices (a free plan keeps none)
        p.Prices.Clear();
        if (!req.IsFree)
            foreach (var x in prices)
                p.Prices.Add(new PlanPrice { CountryId = x.CountryId, MonthlyPrice = x.MonthlyPrice!.Value });
        return null;
    }

    /// <summary>
    /// Deletes a plan (and its custom country prices). Refused while anyone is on it or has asked for it,
    /// and for the only free provider plan (new providers start on it and expired plans fall back to it).
    /// </summary>
    [HttpPost("plans/{id:int}/delete")]
    public async Task<IActionResult> DeletePlan(int id)
    {
        var p = await _db.SubscriptionPlans.Include(x => x.Prices).FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return Fail("Plan not found.", 404);

        var providersOn = await _db.Providers.CountAsync(x => x.SubscriptionPlanId == id);
        var usersOn = await _db.Users.CountAsync(x => x.SubscriptionPlanId == id);
        if (providersOn + usersOn > 0)
            return Fail($"{p.Name} can't be deleted: {(providersOn > 0 ? $"{providersOn} provider(s)" : $"{usersOn} member(s)")} are on it. " +
                        "Move them to another plan first, or untick Active to stop offering it.");

        var requests = await _db.Providers.CountAsync(x => x.RequestedPlanId == id) + await _db.Users.CountAsync(x => x.RequestedPlanId == id);
        if (requests > 0)
            return Fail($"{p.Name} can't be deleted: {requests} pending request(s) for it. Decline them first, or untick Active.");

        if (p.Audience == PlanAudience.Provider && p.MonthlyPrice == 0 &&
            !await _db.SubscriptionPlans.AnyAsync(x => x.Id != id && x.Audience == PlanAudience.Provider && x.MonthlyPrice == 0))
            return Fail("This is the only free provider plan. New providers start on it and expired plans fall back to it, so it can't be deleted.");

        _db.SubscriptionPlans.Remove(p);
        await _db.SaveChangesAsync();
        return Ok(new { id });
    }

    /// <summary>Fetches today's live exchange rates now (they also refresh by themselves every 12 hours).</summary>
    [HttpPost("exchange-rates/refresh")]
    public async Task<IActionResult> RefreshExchangeRates([FromServices] ExchangeRateUpdater rates)
    {
        var (updated, error) = await rates.RefreshAsync(_db);
        if (error != null) return Fail(error, 502);
        return Ok(new { updated, at = DateTime.UtcNow });
    }

    // =========================================================== customer memberships
    [HttpPost("users/{id:int}/plan")]
    public async Task<IActionResult> SetUserPlan(int id, SetPlanRequest req)
    {
        var u = await _db.Users.FindAsync(id);
        if (u == null || u.Role != UserRole.User) return Fail("Customer not found.", 404);
        var plan = await _db.SubscriptionPlans.FindAsync(req.PlanId);
        if (plan == null || plan.Audience != PlanAudience.User) return Fail("Membership plan not found.");

        PlanActivation.ForUser(u, plan, _notify);
        await _db.SaveChangesAsync();
        return Ok(new { u.Id, u.SubscriptionPlanId, u.SubscriptionValidTo });
    }

    [HttpPost("users/{id:int}/plan/remove")]
    public async Task<IActionResult> RemoveUserPlan(int id)
    {
        var u = await _db.Users.FindAsync(id);
        if (u == null || u.Role != UserRole.User) return Fail("Customer not found.", 404);
        u.SubscriptionPlanId = null;
        u.SubscriptionValidTo = null;
        await _db.SaveChangesAsync();
        return Ok(new { u.Id });
    }

    [HttpPost("users/{id:int}/plan-request/reject")]
    public async Task<IActionResult> RejectUserPlanRequest(int id)
    {
        var u = await _db.Users.FindAsync(id);
        if (u == null) return Fail("Customer not found.", 404);
        if (u.RequestedPlanId == null) return Fail("There is no pending membership request.");
        u.RequestedPlanId = null;
        u.PlanRequestedAt = null;
        _notify.Add(u.Id, "Membership request declined", "Your membership request was not approved. Contact support for details.", "/membership");
        await _db.SaveChangesAsync();
        return Ok(new { u.Id });
    }

    // =========================================================== settings (commission)
    [HttpGet("settings")]
    public async Task<IActionResult> Settings() => Ok(await _booking.GetSettingsAsync());

    [HttpPost("settings")]
    public async Task<IActionResult> UpdateSettings(SettingsRequest req)
    {
        var s = await _booking.GetSettingsAsync();
        s.DefaultCommissionPercent = req.DefaultCommissionPercent;
        s.PendingPaymentHoldMinutes = req.PendingPaymentHoldMinutes;
        await _db.SaveChangesAsync();
        return Ok(s);
    }

    // =========================================================== reports
    [HttpGet("reports")]
    public async Task<IActionResult> Reports([FromQuery] string? from, [FromQuery] string? to)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (!BookingService.TryParseDate(from, out var f)) f = today.AddDays(-29);
        if (!BookingService.TryParseDate(to, out var t)) t = today;

        var list = await _db.Bookings.Where(b => b.BookingDate >= f && b.BookingDate <= t)
            .Select(BookingDto.Projection).ToListAsync();
        var active = list.Where(b => b.BookingStatus != BookingStatus.Cancelled).ToList();
        var paid = active.Where(b => b.PaymentStatus == PaymentStatus.Paid).ToList();

        return Ok(new
        {
            From = f,
            To = t,
            TotalBookings = list.Count,
            Cancelled = list.Count - active.Count,
            NewUsers = await _db.Users.CountAsync(u => u.Role == UserRole.User && u.CreatedAt >= f.ToDateTime(TimeOnly.MinValue)),
            NewProviders = await _db.Providers.CountAsync(p => p.CreatedAt >= f.ToDateTime(TimeOnly.MinValue)),
            RevenueByCurrency = paid.GroupBy(b => b.CurrencyCode).Select(g => new
            {
                Currency = g.Key, Gross = g.Sum(x => x.FinalAmount), Commission = g.Sum(x => x.CommissionAmount),
                ProviderPayout = g.Sum(x => x.ProviderEarning), Bookings = g.Count(),
            }).ToList(),
            ByCategory = active.GroupBy(b => new { b.CategoryName, b.CategoryIcon })
                .Select(g => new { Category = g.Key.CategoryName, Icon = g.Key.CategoryIcon, Bookings = g.Count() })
                .OrderByDescending(x => x.Bookings).ToList(),
            ByCountry = active.GroupBy(b => b.Country).Select(g => new { Country = g.Key, Bookings = g.Count() })
                .OrderByDescending(x => x.Bookings).ToList(),
            TopProviders = active.GroupBy(b => new { b.ProviderId, b.ProviderName, b.CurrencyCode })
                .Select(g => new
                {
                    g.Key.ProviderId, g.Key.ProviderName, Currency = g.Key.CurrencyCode, Bookings = g.Count(),
                    Revenue = g.Where(x => x.PaymentStatus == PaymentStatus.Paid).Sum(x => x.FinalAmount),
                    Commission = g.Where(x => x.PaymentStatus == PaymentStatus.Paid).Sum(x => x.CommissionAmount),
                }).OrderByDescending(x => x.Bookings).Take(10).ToList(),
        });
    }
}
