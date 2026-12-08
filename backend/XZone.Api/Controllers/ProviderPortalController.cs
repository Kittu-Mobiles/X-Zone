using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.DTOs;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

/// <summary>Provider dashboard: "My Business" (profile, photos, facilities, pricing,
/// availability, bookings, customers, payments, reviews, reports).</summary>
[Authorize(Roles = "Provider")]
[Route("api/provider")]
public class ProviderPortalController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly BookingService _booking;
    private readonly NotificationService _notify;
    private readonly FileStorageService _files;

    public ProviderPortalController(AppDbContext db, BookingService booking, NotificationService notify, FileStorageService files)
    {
        _db = db;
        _booking = booking;
        _notify = notify;
        _files = files;
    }

    private async Task<Provider?> MyProvider() =>
        await _db.Providers.Include(p => p.Country).FirstOrDefaultAsync(p => p.UserId == CurrentUserId);

    /// <summary>Loads the provider; blocks write operations for blocked accounts.</summary>
    private async Task<(Provider? p, IActionResult? error)> Require(bool write = false, bool requireApproved = false)
    {
        var p = await MyProvider();
        if (p == null) return (null, Fail("Provider profile not found.", 404));
        if (write && p.Status == ProviderStatus.Blocked) return (null, Fail("Your business account is blocked. Contact support.", 403));
        if (requireApproved && p.Status != ProviderStatus.Approved)
            return (null, Fail("This feature unlocks after your business is verified by the admin.", 403));
        return (p, null);
    }

    // =========================================================== profile
    [HttpGet("profile")]
    public async Task<IActionResult> Profile()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        var data = await _db.Providers.Where(x => x.Id == p!.Id).Select(x => new
        {
            x.Id, x.BusinessName, x.OwnerName, x.Mobile, x.Email, x.Description,
            x.CategoryId, x.CountryId, x.StateId, x.CityId, x.AreaId, x.Address, x.Latitude, x.Longitude,
            x.CurrencyCode, x.Status, x.RejectionReason, x.IsFeatured, x.CommissionPercent,
            x.SubscriptionPlanId, PlanName = x.SubscriptionPlan != null ? x.SubscriptionPlan.Name : null, x.SubscriptionValidTo,
            x.CreatedAt, x.ApprovedAt,
            CountryName = x.Country!.Name, StateName = x.State!.Name, CityName = x.City!.Name,
            AreaName = x.Area != null ? x.Area.Name : null, CategoryName = x.Category!.Name,
        }).FirstAsync();
        return Ok(data);
    }

    [HttpPost("profile")]
    public async Task<IActionResult> UpdateProfile(UpdateProviderProfileRequest req)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;

        var country = await _db.Countries.FindAsync(req.CountryId);
        if (country == null) return Fail("Invalid country.");
        if (!await _db.States.AnyAsync(s => s.Id == req.StateId && s.CountryId == req.CountryId)) return Fail("Invalid state.");
        if (!await _db.Cities.AnyAsync(c => c.Id == req.CityId && c.StateId == req.StateId)) return Fail("Invalid city.");
        if (req.AreaId.HasValue && !await _db.Areas.AnyAsync(a => a.Id == req.AreaId && a.CityId == req.CityId)) return Fail("Invalid area.");
        if (!await _db.Categories.AnyAsync(c => c.Id == req.CategoryId)) return Fail("Invalid business type.");
        // moving to another place or business type must respect the Super Admin's location switches
        if (req.CategoryId != p!.CategoryId || req.CityId != p.CityId || req.AreaId != p.AreaId)
        {
            var notOffered = await ServiceRules.CheckAsync(_db, req.CategoryId, req.CountryId, req.StateId, req.CityId, req.AreaId);
            if (notOffered != null) return Fail(notOffered);
        }

        p.BusinessName = req.BusinessName.Trim();
        p.OwnerName = req.OwnerName.Trim();
        p.Mobile = req.Mobile.Trim();
        p.Email = req.Email.Trim().ToLowerInvariant();
        p.Description = req.Description ?? "";
        p.CategoryId = req.CategoryId;
        p.CountryId = req.CountryId;
        p.StateId = req.StateId;
        p.CityId = req.CityId;
        p.AreaId = req.AreaId;
        p.Address = req.Address.Trim();
        p.Latitude = req.Latitude;
        p.Longitude = req.Longitude;
        p.CurrencyCode = country.CurrencyCode;
        await _db.SaveChangesAsync();
        return await Profile();
    }

    // =========================================================== dashboard
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        await _booking.ExpireStaleAsync();

        var now = BookingService.NowIn(p!.Country?.Timezone);
        var today = DateOnly.FromDateTime(now);
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        var bookings = await _db.Bookings.Where(b => b.ProviderId == p.Id && b.BookingStatus != BookingStatus.Cancelled).ToListAsync();
        var paid = bookings.Where(b => b.PaymentStatus == PaymentStatus.Paid).ToList();

        var last7 = Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).Select(d => new
        {
            Date = d,
            Bookings = bookings.Count(b => b.BookingDate == d),
            Earnings = paid.Where(b => b.BookingDate == d).Sum(b => b.ProviderEarning),
        }).ToList();

        var ratings = await _db.Reviews.Where(r => r.ProviderId == p.Id).Select(r => r.Rating).ToListAsync();
        var recent = await _db.Bookings.Where(b => b.ProviderId == p.Id)
            .OrderByDescending(b => b.CreatedAt).Take(6).Select(BookingDto.Projection).ToListAsync();

        return Ok(new
        {
            p.Status,
            p.RejectionReason,
            p.BusinessName,
            p.CurrencyCode,
            TodayBookings = bookings.Count(b => b.BookingDate == today),
            UpcomingBookings = bookings.Count(b => b.BookingDate >= today && b.BookingStatus == BookingStatus.Confirmed),
            MonthBookings = bookings.Count(b => b.BookingDate >= monthStart),
            MonthEarnings = paid.Where(b => b.BookingDate >= monthStart).Sum(b => b.ProviderEarning),
            TotalEarnings = paid.Sum(b => b.ProviderEarning),
            PendingCash = bookings.Where(b => (b.PaymentMethod == PaymentMethod.Cash && b.PaymentStatus == PaymentStatus.Pending) ||
                                              b.PaymentStatus == PaymentStatus.AdvancePaid).Sum(b => b.FinalAmount - b.PaidAmount),
            AwaitingVerification = bookings.Count(b => b.PaymentStatus == PaymentStatus.Verifying),
            FacilityCount = await _db.Facilities.CountAsync(f => f.ProviderId == p.Id),
            ActiveFacilities = await _db.Facilities.CountAsync(f => f.ProviderId == p.Id && f.Status == FacilityStatus.Active),
            CustomerCount = bookings.Select(b => b.UserId).Distinct().Count(),
            Rating = ratings.Count > 0 ? Math.Round(ratings.Average(), 1) : 0,
            ReviewCount = ratings.Count,
            Last7Days = last7,
            Recent = recent,
        });
    }

    // =========================================================== photos & videos
    [HttpGet("media")]
    public async Task<IActionResult> Media()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        return Ok(await _db.ProviderMedia.Where(m => m.ProviderId == p!.Id).OrderBy(m => m.Id)
            .Select(m => new { m.Id, m.Url, m.Caption, m.MediaType, m.FacilityId, FacilityName = m.Facility != null ? m.Facility.Name : null })
            .ToListAsync());
    }

    [HttpPost("media")]
    [RequestSizeLimit(60_000_000)]
    public async Task<IActionResult> UploadMedia(IFormFile file, [FromForm] int? facilityId, [FromForm] string? caption)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        if (file == null || file.Length == 0) return Fail("Please choose a file.");

        MediaType type;
        if (FileStorageService.IsImage(file.FileName)) type = MediaType.Image;
        else if (FileStorageService.IsVideo(file.FileName)) type = MediaType.Video;
        else return Fail("Only images (jpg, png, webp, gif) and videos (mp4, webm, mov) are allowed.");
        if (type == MediaType.Image && file.Length > 5_000_000) return Fail("Images must be under 5 MB.");

        if (facilityId.HasValue && !await _db.Facilities.AnyAsync(f => f.Id == facilityId && f.ProviderId == p!.Id))
            return Fail("Facility not found.");

        var url = await _files.SaveAsync(file, $"providers/{p!.Id}");
        var media = new ProviderMedia { ProviderId = p.Id, FacilityId = facilityId, MediaType = type, Url = url, Caption = caption ?? "" };
        _db.ProviderMedia.Add(media);
        await _db.SaveChangesAsync();
        return Ok(new { media.Id, media.Url, media.Caption, media.MediaType, media.FacilityId });
    }

    [HttpPost("media/{id:int}/delete")]
    public async Task<IActionResult> DeleteMedia(int id)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var m = await _db.ProviderMedia.FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (m == null) return Fail("Media not found.", 404);
        _files.Delete(m.Url);
        _db.ProviderMedia.Remove(m);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // =========================================================== verification documents
    [HttpGet("documents")]
    public async Task<IActionResult> Documents()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        return Ok(await _db.ProviderDocuments.Where(d => d.ProviderId == p!.Id).OrderBy(d => d.Id).ToListAsync());
    }

    [HttpPost("documents")]
    [RequestSizeLimit(15_000_000)]
    public async Task<IActionResult> UploadDocument(IFormFile file, [FromForm] string documentType)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        if (file == null || file.Length == 0) return Fail("Please choose a file.");
        if (!FileStorageService.IsDocument(file.FileName)) return Fail("Documents must be PDF, JPG or PNG.");
        if (file.Length > 10_000_000) return Fail("Documents must be under 10 MB.");

        var url = await _files.SaveAsync(file, $"documents/{p!.Id}");
        var doc = new ProviderDocument
        {
            ProviderId = p.Id,
            DocumentType = string.IsNullOrWhiteSpace(documentType) ? "Document" : documentType.Trim(),
            FileName = Path.GetFileName(file.FileName),
            FileUrl = url,
        };
        _db.ProviderDocuments.Add(doc);
        await _db.SaveChangesAsync();
        return Ok(doc);
    }

    [HttpPost("documents/{id:int}/delete")]
    public async Task<IActionResult> DeleteDocument(int id)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var d = await _db.ProviderDocuments.FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (d == null) return Fail("Document not found.", 404);
        _files.Delete(d.FileUrl);
        _db.ProviderDocuments.Remove(d);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Opens one of my verification documents (they are not publicly downloadable).</summary>
    [HttpGet("documents/{id:int}/file")]
    public async Task<IActionResult> DocumentFile(int id)
    {
        var (p, err) = await Require();
        if (err != null) return err;
        var d = await _db.ProviderDocuments.FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        var path = d == null ? null : _files.PathFor(d.FileUrl);
        if (path == null || !System.IO.File.Exists(path)) return Fail("Document file not found.", 404);
        return PhysicalFile(path, FileStorageService.ContentTypeFor(path));
    }

    // =========================================================== facilities & pricing
    [HttpGet("facilities")]
    public async Task<IActionResult> Facilities()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        return Ok(await _db.Facilities.Where(f => f.ProviderId == p!.Id).OrderBy(f => f.Name)
            .Select(f => new
            {
                f.Id, f.Name, f.Description, f.CategoryId, Category = f.Category!.Name, CategoryIcon = f.Category.Icon,
                f.Capacity, f.PricePerSlot, f.SlotDurationMinutes, f.Features, f.Status, f.CreatedAt,
                Photo = f.Media.Where(m => m.MediaType == MediaType.Image).OrderBy(m => m.Id).Select(m => m.Url).FirstOrDefault(),
                // photos / videos customers see on this facility's page (managed from the facility form)
                Media = f.Media.OrderBy(m => m.Id).Select(m => new { m.Id, m.Url, m.Caption, m.MediaType }).ToList(),
                Availability = f.Availability.OrderBy(a => a.DayOfWeek)
                    .Select(a => new { a.DayOfWeek, a.OpenTime, a.CloseTime, a.IsClosed }).ToList(),
            }).AsSplitQuery().ToListAsync());
    }

    /// <summary>Services this provider may offer: active ones that are switched on in its city.</summary>
    [HttpGet("categories")]
    public async Task<IActionResult> Categories()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        var rules = await _db.CategoryLocationRules.AsNoTracking().Where(r => r.CountryId == p!.CountryId).ToListAsync();
        var list = await _db.Categories.Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync();
        return Ok(list.Where(c => ServiceRules.Resolve(rules.Where(r => r.CategoryId == c.Id), p!.StateId, p.CityId)?.IsEnabled ?? true));
    }

    [HttpPost("facilities")]
    public async Task<IActionResult> CreateFacility(FacilityRequest req)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        if (!await _db.Categories.AnyAsync(c => c.Id == req.CategoryId)) return Fail("Invalid category.");
        if (!await ServiceRules.IsServiceOnAsync(_db, req.CategoryId, p!.CountryId, p.StateId, p.CityId))
            return Fail("This service is not available in your city. Choose another category.");

        if (p.SubscriptionPlanId.HasValue)
        {
            var plan = await _booking.GetEffectivePlanAsync(p); // an expired paid plan counts as the free plan
            var count = await _db.Facilities.CountAsync(f => f.ProviderId == p.Id);
            if (plan != null && plan.MaxFacilities > 0 && count >= plan.MaxFacilities)
                return Fail($"Your {plan.Name} plan allows {plan.MaxFacilities} facilities. Upgrade your subscription to add more.");
        }

        var f = new Facility { ProviderId = p.Id };
        ApplyFacility(f, req);
        // Default availability: every day 09:00 - 22:00
        foreach (DayOfWeek d in Enum.GetValues(typeof(DayOfWeek)))
            f.Availability.Add(new FacilityAvailability { DayOfWeek = d, OpenTime = new TimeOnly(9, 0), CloseTime = new TimeOnly(22, 0) });
        _db.Facilities.Add(f);
        await _db.SaveChangesAsync();

        // A live venue added something new: tell customers in that country (in-app list + push to the
        // mobile app / browser). Not while the venue still waits for approval: customers hear about it
        // when the admin approves it.
        var customersNotified = 0;
        if (p.Status == ProviderStatus.Approved && f.Status == FacilityStatus.Active &&
            await _db.Facilities.Where(x => x.Id == f.Id && !x.Provider!.User!.IsBlocked).WhereLive(_db).AnyAsync())
        {
            customersNotified = await _notify.AddForCustomersAsync(p.CountryId, $"New at {p.BusinessName} 🎉",
                $"{f.Name} is now open for booking. Grab your slot!", $"/providers/{p.Id}");
            await _db.SaveChangesAsync();
        }
        return Ok(new { f.Id, customersNotified });
    }

    private static void ApplyFacility(Facility f, FacilityRequest req)
    {
        f.Name = req.Name.Trim();
        f.CategoryId = req.CategoryId;
        f.Description = req.Description ?? "";
        f.Capacity = req.Capacity;
        f.PricePerSlot = req.PricePerSlot;
        f.SlotDurationMinutes = req.SlotDurationMinutes;
        f.Features = req.Features ?? "";
        f.Status = req.Status;
    }

    [HttpPost("facilities/{id:int}")]
    public async Task<IActionResult> UpdateFacility(int id, FacilityRequest req)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var f = await _db.Facilities.FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (f == null) return Fail("Facility not found.", 404);
        if (!await _db.Categories.AnyAsync(c => c.Id == req.CategoryId)) return Fail("Invalid category.");
        if (req.CategoryId != f.CategoryId && !await ServiceRules.IsServiceOnAsync(_db, req.CategoryId, p!.CountryId, p.StateId, p.CityId))
            return Fail("This service is not available in your city. Choose another category.");
        ApplyFacility(f, req);
        await _db.SaveChangesAsync();
        return Ok(new { f.Id });
    }

    [HttpPost("facilities/{id:int}/delete")]
    public async Task<IActionResult> DeleteFacility(int id)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var f = await _db.Facilities.Include(x => x.Availability).Include(x => x.Media)
            .FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (f == null) return Fail("Facility not found.", 404);

        if (await _db.Bookings.AnyAsync(b => b.FacilityId == id))
        {
            // Keep history - just deactivate
            f.Status = FacilityStatus.Inactive;
            await _db.SaveChangesAsync();
            return Ok(new { message = "Facility has bookings, so it was deactivated instead of deleted." });
        }

        foreach (var m in f.Media) _files.Delete(m.Url);
        _db.ProviderMedia.RemoveRange(f.Media);
        _db.FacilityAvailabilities.RemoveRange(f.Availability);
        _db.FacilityClosures.RemoveRange(_db.FacilityClosures.Where(c => c.FacilityId == id));
        _db.Facilities.Remove(f);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // =========================================================== availability
    [HttpGet("facilities/{id:int}/availability")]
    public async Task<IActionResult> GetAvailability(int id)
    {
        var (p, err) = await Require();
        if (err != null) return err;
        var f = await _db.Facilities.Include(x => x.Availability).FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (f == null) return Fail("Facility not found.", 404);

        var days = Enum.GetValues<DayOfWeek>().Select(d =>
        {
            var a = f.Availability.FirstOrDefault(x => x.DayOfWeek == d);
            return new
            {
                DayOfWeek = d,
                OpenTime = a != null ? BookingService.Fmt(a.OpenTime) : "09:00",
                CloseTime = a != null ? BookingService.Fmt(a.CloseTime) : "22:00",
                IsClosed = a == null || a.IsClosed,
            };
        });
        return Ok(days);
    }

    [HttpPost("facilities/{id:int}/availability")]
    public async Task<IActionResult> SetAvailability(int id, List<AvailabilityItem> items)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var f = await _db.Facilities.Include(x => x.Availability).FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (f == null) return Fail("Facility not found.", 404);

        var parsed = new List<FacilityAvailability>();
        foreach (var item in items.GroupBy(i => i.DayOfWeek).Select(g => g.First()))
        {
            if (!BookingService.TryParseTime(item.OpenTime, out var open) || !BookingService.TryParseTime(item.CloseTime, out var close))
                return Fail($"Invalid time for {item.DayOfWeek}. Use HH:mm.");
            if (!item.IsClosed && close <= open)
                return Fail($"{item.DayOfWeek}: closing time must be after opening time.");
            parsed.Add(new FacilityAvailability { FacilityId = f.Id, DayOfWeek = item.DayOfWeek, OpenTime = open, CloseTime = close, IsClosed = item.IsClosed });
        }

        _db.FacilityAvailabilities.RemoveRange(f.Availability);
        _db.FacilityAvailabilities.AddRange(parsed);
        await _db.SaveChangesAsync();
        return await GetAvailability(id);
    }

    // =========================================================== holidays / closures
    [HttpGet("closures")]
    public async Task<IActionResult> Closures()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        var from = DateOnly.FromDateTime(BookingService.NowIn(p!.Country?.Timezone)).AddDays(-30);
        return Ok(await _db.FacilityClosures.Where(c => c.ProviderId == p!.Id && c.Date >= from).OrderBy(c => c.Date)
            .Select(c => new { c.Id, c.Date, c.FacilityId, FacilityName = c.Facility != null ? c.Facility.Name : "All facilities", c.Reason })
            .ToListAsync());
    }

    [HttpPost("closures")]
    public async Task<IActionResult> AddClosure(ClosureRequest req)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        if (!BookingService.TryParseDate(req.Date, out var startDate)) return Fail("Invalid date. Use yyyy-MM-dd.");
        var endDate = startDate;
        if (!string.IsNullOrWhiteSpace(req.EndDate))
        {
            if (!BookingService.TryParseDate(req.EndDate, out endDate)) return Fail("Invalid end date. Use yyyy-MM-dd.");
            if (endDate < startDate) return Fail("End date must be on or after start date.");
        }
        var totalDays = endDate.DayNumber - startDate.DayNumber + 1;
        if (totalDays > 365) return Fail("Closure range cannot exceed 365 days.");

        if (req.FacilityId.HasValue && !await _db.Facilities.AnyAsync(f => f.Id == req.FacilityId && f.ProviderId == p!.Id))
            return Fail("Facility not found.");

        var reason = string.IsNullOrWhiteSpace(req.Reason) ? "Closed" : req.Reason.Trim();
        var existingDates = (await _db.FacilityClosures
            .Where(c => c.ProviderId == p!.Id && c.FacilityId == req.FacilityId && c.Date >= startDate && c.Date <= endDate)
            .Select(c => c.Date)
            .ToListAsync()).ToHashSet();

        var created = new List<FacilityClosure>();
        for (var d = startDate; d <= endDate; d = d.AddDays(1))
        {
            if (existingDates.Contains(d)) continue;
            var c = new FacilityClosure { ProviderId = p!.Id, FacilityId = req.FacilityId, Date = d, Reason = reason };
            _db.FacilityClosures.Add(c);
            created.Add(c);
        }
        if (created.Count == 0)
            return Fail("Service is already stopped on the selected date(s).");

        var createdDates = created.Select(c => c.Date).ToHashSet();
        // Warn customers who already booked on the newly stopped day(s)
        var affected = (await _db.Bookings.Where(b => b.ProviderId == p!.Id &&
                                                      b.BookingDate >= startDate && b.BookingDate <= endDate &&
                                                      (req.FacilityId == null || b.FacilityId == req.FacilityId) &&
                                                      b.BookingStatus == BookingStatus.Confirmed).ToListAsync())
            .Where(b => createdDates.Contains(b.BookingDate))
            .ToList();
        foreach (var b in affected)
            _notify.Add(b.UserId, "Venue closure notice",
                $"{p!.BusinessName} will be closed on {b.BookingDate:dd MMM yyyy} ({reason}). Please contact the venue about booking #{b.BookingNumber}.",
                "/bookings");

        await _db.SaveChangesAsync();
        return Ok(new
        {
            id = created[0].Id,
            ids = created.Select(x => x.Id).ToList(),
            count = created.Count,
            startDate,
            endDate,
            affectedBookings = affected.Count,
        });
    }

    [HttpPost("closures/{id:int}/delete")]
    public async Task<IActionResult> DeleteClosure(int id)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var c = await _db.FacilityClosures.FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (c == null) return Fail("Closure not found.", 404);
        _db.FacilityClosures.Remove(c);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("closures/delete-bulk")]
    public async Task<IActionResult> DeleteClosuresBulk(BulkDeleteClosuresRequest req)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        if (req.Ids == null || req.Ids.Count == 0) return NoContent();
        var rows = await _db.FacilityClosures
            .Where(x => x.ProviderId == p!.Id && req.Ids.Contains(x.Id))
            .ToListAsync();
        if (rows.Count == 0) return Fail("Closure not found.", 404);
        _db.FacilityClosures.RemoveRange(rows);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // =========================================================== bookings
    [HttpGet("bookings")]
    public async Task<IActionResult> Bookings([FromQuery] string? date, [FromQuery] BookingStatus? status, [FromQuery] int? facilityId,
        [FromQuery] PaymentStatus? paymentStatus)
    {
        var (p, err) = await Require();
        if (err != null) return err;
        await _booking.ExpireStaleAsync();

        var q = _db.Bookings.Where(b => b.ProviderId == p!.Id);
        if (BookingService.TryParseDate(date, out var d)) q = q.Where(b => b.BookingDate == d);
        if (status.HasValue) { var st = status.Value; q = q.Where(b => b.BookingStatus == st); }
        if (facilityId.HasValue) q = q.Where(b => b.FacilityId == facilityId);
        if (paymentStatus.HasValue) { var ps = paymentStatus.Value; q = q.Where(b => b.PaymentStatus == ps); }

        return Ok(await q.OrderByDescending(b => b.BookingDate).ThenBy(b => b.StartTime).Select(BookingDto.Projection).ToListAsync());
    }

    [HttpPost("bookings/{id:int}/status")]
    public async Task<IActionResult> UpdateBookingStatus(int id, UpdateBookingStatusRequest req, [FromServices] RefundService refunds,
        [FromServices] SmsQueue sms)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var b = await _db.Bookings.Include(x => x.Facility).FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (b == null) return Fail("Booking not found.", 404);
        if (b.BookingStatus == BookingStatus.Cancelled) return Fail("Booking is already cancelled.");

        var today = DateOnly.FromDateTime(BookingService.NowIn(p!.Country?.Timezone));
        switch (req.Status)
        {
            case BookingStatus.Confirmed:
                b.BookingStatus = BookingStatus.Confirmed;
                _notify.Add(b.UserId, "Booking confirmed", $"{p.BusinessName} confirmed booking #{b.BookingNumber}.", "/bookings");
                break;
            case BookingStatus.Completed:
                if (b.BookingDate > today) return Fail("A booking can be completed only on or after its date.");
                b.BookingStatus = BookingStatus.Completed;
                if ((b.PaymentMethod == PaymentMethod.Cash && b.PaymentStatus == PaymentStatus.Pending) ||
                    b.PaymentStatus == PaymentStatus.AdvancePaid)
                    MarkCashPaid(b);   // balance collected at the venue
                _notify.Add(b.UserId, "How was your game?", $"Rate your experience at {p.BusinessName}.", "/bookings");
                break;
            case BookingStatus.Cancelled:
                b.BookingStatus = BookingStatus.Cancelled;
                b.CancelReason = string.IsNullOrWhiteSpace(req.Reason) ? "Cancelled by venue" : req.Reason;
                b.CancelledAt = DateTime.UtcNow;
                // a venue cancellation always refunds the customer in full
                var r = await refunds.RefundBookingAsync(b, 100, RefundInitiator.Provider, CurrentUserId,
                    $"Cancelled by the venue. {b.CancelReason}");
                if (r.Amount == 0 && b.PaymentStatus == PaymentStatus.Pending) b.PaymentStatus = PaymentStatus.Failed;
                var money = $"{b.CurrencyCode} {r.Amount:N2}";
                _notify.Add(b.UserId, "Booking cancelled by venue",
                    $"{p.BusinessName} cancelled booking #{b.BookingNumber}. Reason: {b.CancelReason}" +
                    (r.Manual ? $" The venue will refund {money} to you directly." :
                     r.Failed ? $" Your refund of {money} is delayed; X-Zone support is on it." :
                     r.Amount > 0 ? $" A full refund of {money} has been started; it reaches your account in 5-7 working days." : ""), "/bookings");
                sms.ToUser(b.UserId, SmsKind.BookingCustomer,
                    $"X-Zone: {p.BusinessName} cancelled booking #{b.BookingNumber} ({SmsText.When(b)})." +
                    (r.Manual ? $" The venue will refund {SmsText.Money(b.CurrencyCode, r.Amount)} to you." :
                     r.Amount > 0 ? $" Full refund of {SmsText.Money(b.CurrencyCode, r.Amount)} started (5-7 working days)." : ""));
                break;
            default:
                return Fail("Unsupported status.");
        }
        await _db.SaveChangesAsync();
        return Ok(await _db.Bookings.Where(x => x.Id == id).Select(BookingDto.Projection).FirstAsync());
    }

    /// <summary>Records the remaining amount (full amount, or balance after a direct advance) as received in cash.</summary>
    private void MarkCashPaid(Booking b)
    {
        var due = b.FinalAmount - b.PaidAmount;
        b.PaymentStatus = PaymentStatus.Paid;
        b.PaidAmount = b.FinalAmount;
        if (due <= 0) return;
        _db.Payments.Add(new Payment
        {
            BookingId = b.Id, Amount = due, CurrencyCode = b.CurrencyCode, Method = PaymentMethod.Cash,
            Status = PaymentStatus.Paid, TransactionRef = $"CASH{DateTime.UtcNow:yyyyMMddHHmmss}",
        });
    }

    [HttpPost("bookings/{id:int}/mark-paid")]
    public async Task<IActionResult> MarkPaid(int id)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var b = await _db.Bookings.FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (b == null) return Fail("Booking not found.", 404);
        if (b.PaymentStatus == PaymentStatus.Paid) return Fail("Already paid.");
        if (b.BookingStatus == BookingStatus.Cancelled) return Fail("Booking is cancelled.");
        if (b.PaymentStatus == PaymentStatus.Verifying) return Fail("Verify the customer's advance payment first.");
        if (b.PaidAmount == 0) b.PaymentMethod = PaymentMethod.Cash;
        MarkCashPaid(b);
        if (b.BookingStatus == BookingStatus.Pending) b.BookingStatus = BookingStatus.Confirmed;
        await _db.SaveChangesAsync();
        return Ok(await _db.Bookings.Where(x => x.Id == id).Select(BookingDto.Projection).FirstAsync());
    }

    // =========================================================== direct payment: verify customer's advance
    [HttpPost("bookings/{id:int}/verify-advance")]
    public async Task<IActionResult> VerifyAdvance(int id, VerifyAdvanceRequest req)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var b = await _db.Bookings.Include(x => x.Facility!).ThenInclude(f => f.Provider)
            .FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (b == null) return Fail("Booking not found.", 404);
        if (b.PaymentStatus != PaymentStatus.Verifying) return Fail("There is no payment waiting for verification on this booking.");

        if (req.Approve)
        {
            var amount = b.AdvanceAmount > 0 ? b.AdvanceAmount : b.FinalAmount;
            b.PaidAmount = amount;
            b.PaymentStatus = amount >= b.FinalAmount ? PaymentStatus.Paid : PaymentStatus.AdvancePaid;
            b.PaymentRejectReason = null;
            _db.Payments.Add(new Payment
            {
                BookingId = b.Id, Amount = amount, CurrencyCode = b.CurrencyCode, Method = PaymentMethod.DirectUpi,
                Status = PaymentStatus.Paid, TransactionRef = b.PaymentReference ?? $"UPI{DateTime.UtcNow:yyyyMMddHHmmss}",
            });
            if (b.BookingStatus == BookingStatus.Pending)
            {
                b.BookingStatus = BookingStatus.Confirmed;
                _booking.NotifyConfirmed(b, b.Facility!);
            }
            if (b.PaymentStatus == PaymentStatus.AdvancePaid)
                _notify.Add(b.UserId, "Advance received ✔",
                    $"{p!.BusinessName} received your advance for #{b.BookingNumber}. Pay the balance of {b.CurrencyCode} {b.FinalAmount - b.PaidAmount:N2} at the venue.",
                    "/bookings");
        }
        else
        {
            b.PaymentStatus = PaymentStatus.Pending;
            b.PaymentRejectReason = string.IsNullOrWhiteSpace(req.Reason) ? "Payment not received" : req.Reason;
            b.CreatedAt = DateTime.UtcNow; // give the customer a fresh payment window
            _notify.Add(b.UserId, "Payment could not be verified",
                $"{p!.BusinessName} could not verify your payment for #{b.BookingNumber}: {b.PaymentRejectReason}. Please check and submit again.",
                $"/pay/{b.Id}");
        }
        await _db.SaveChangesAsync();
        return Ok(await _db.Bookings.Where(x => x.Id == id).Select(BookingDto.Projection).FirstAsync());
    }

    // =========================================================== payout details (bank / UPI)
    [HttpGet("payout")]
    public async Task<IActionResult> Payout()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        return Ok(new
        {
            p!.AcceptsDirectPayment, p.AdvancePercent, p.UpiId, p.UpiQrUrl, p.AccountHolderName, p.BankName,
            p.AccountNumber, p.IfscCode, p.BranchName, p.PaymentInstructions, p.CurrencyCode,
            CountryCode = p.Country?.Code,
            p.FullRefundHours, p.PartialRefundHours, p.PartialRefundPercent,
            RefundPolicy = CancellationPolicy.Describe(p),
        });
    }

    [HttpPost("payout")]
    public async Task<IActionResult> UpdatePayout(PayoutRequest req)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

        var upi = Clean(req.UpiId);
        if (upi != null && !System.Text.RegularExpressions.Regex.IsMatch(upi, @"^[a-zA-Z0-9.\-_]{2,256}@[a-zA-Z]{2,64}$"))
            return Fail("Invalid UPI ID. It should look like name@bank (e.g. abcsports@okhdfcbank).");
        var fullHours = req.FullRefundHours ?? p!.FullRefundHours;
        var partialHours = req.PartialRefundHours ?? p!.PartialRefundHours;
        var partialPercent = req.PartialRefundPercent ?? p!.PartialRefundPercent;
        if (partialPercent > 0 && partialHours >= fullHours)
            return Fail("The partial-refund time must be shorter than the full-refund time (e.g. full refund 24 hours before, 50% 6 hours before).");

        p!.AcceptsDirectPayment = req.AcceptsDirectPayment;
        p.AdvancePercent = req.AdvancePercent;
        p.FullRefundHours = fullHours;
        p.PartialRefundHours = partialHours;
        p.PartialRefundPercent = partialPercent;
        p.UpiId = upi;
        p.AccountHolderName = Clean(req.AccountHolderName);
        p.BankName = Clean(req.BankName);
        p.AccountNumber = Clean(req.AccountNumber);
        p.IfscCode = Clean(req.IfscCode)?.ToUpperInvariant();
        p.BranchName = Clean(req.BranchName);
        p.PaymentInstructions = Clean(req.PaymentInstructions);
        await _db.SaveChangesAsync();
        return await Payout();
    }

    [HttpPost("payout/qr")]
    [RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> UploadQr(IFormFile file)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        if (file == null || file.Length == 0) return Fail("Please choose an image.");
        if (!FileStorageService.IsImage(file.FileName)) return Fail("QR code must be an image (png, jpg, webp).");
        if (!string.IsNullOrEmpty(p!.UpiQrUrl)) _files.Delete(p.UpiQrUrl);
        p.UpiQrUrl = await _files.SaveAsync(file, $"providers/{p.Id}/qr");
        await _db.SaveChangesAsync();
        return await Payout();
    }

    [HttpPost("payout/qr/delete")]
    public async Task<IActionResult> DeleteQr()
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        if (!string.IsNullOrEmpty(p!.UpiQrUrl)) _files.Delete(p.UpiQrUrl);
        p.UpiQrUrl = null;
        await _db.SaveChangesAsync();
        return await Payout();
    }

    // =========================================================== customers
    [HttpGet("customers")]
    public async Task<IActionResult> Customers()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        var rows = await _db.Bookings.Where(b => b.ProviderId == p!.Id)
            .Select(b => new { b.UserId, b.User!.FullName, b.User.Email, b.User.Mobile, b.BookingDate, b.BookingStatus, b.PaymentStatus, b.FinalAmount })
            .ToListAsync();

        var customers = rows.GroupBy(r => r.UserId).Select(g => new
        {
            UserId = g.Key,
            g.First().FullName,
            g.First().Email,
            g.First().Mobile,
            TotalBookings = g.Count(),
            Cancelled = g.Count(x => x.BookingStatus == BookingStatus.Cancelled),
            TotalSpent = g.Where(x => x.PaymentStatus == PaymentStatus.Paid).Sum(x => x.FinalAmount),
            LastBooking = g.Max(x => x.BookingDate),
        }).OrderByDescending(c => c.TotalBookings).ToList();

        return Ok(new { p!.CurrencyCode, customers });
    }

    // =========================================================== payments
    [HttpGet("payments")]
    public async Task<IActionResult> Payments()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        var bookings = await _db.Bookings.Where(b => b.ProviderId == p!.Id && b.BookingStatus != BookingStatus.Cancelled)
            .Select(BookingDto.Projection).ToListAsync();
        var paid = bookings.Where(b => b.PaymentStatus == PaymentStatus.Paid).ToList();

        var payments = await _db.Payments.Where(x => x.Booking!.ProviderId == p!.Id).OrderByDescending(x => x.CreatedAt).Take(200)
            .Select(x => new
            {
                x.Id, x.Amount, x.CurrencyCode, x.Method, x.Status, x.TransactionRef, x.CreatedAt,
                x.BookingId, x.Booking!.BookingNumber, UserName = x.Booking.User!.FullName, FacilityName = x.Booking.Facility!.Name,
            }).ToListAsync();

        return Ok(new
        {
            p!.CurrencyCode,
            GrossCollected = paid.Sum(b => b.FinalAmount),
            PlatformCommission = paid.Sum(b => b.CommissionAmount),
            NetEarnings = paid.Sum(b => b.ProviderEarning),
            // Razorpay money received for this venue (advances and full payments) minus refunds
            OnlineCollected = await _db.Payments.Where(x => x.Booking!.ProviderId == p!.Id && x.Method == PaymentMethod.Online &&
                                                       (x.Status == PaymentStatus.Paid || x.Status == PaymentStatus.Refunded))
                                                .SumAsync(x => (decimal?)x.Amount) ?? 0,
            CashCollected = paid.Where(b => b.PaymentMethod == PaymentMethod.Cash).Sum(b => b.FinalAmount),
            DirectCollected = bookings.Where(b => b.PaymentMethod == PaymentMethod.DirectUpi).Sum(b => b.PaidAmount),
            PendingCash = bookings.Where(b => (b.PaymentMethod == PaymentMethod.Cash && b.PaymentStatus == PaymentStatus.Pending) ||
                                              b.PaymentStatus == PaymentStatus.AdvancePaid).Sum(b => b.FinalAmount - b.PaidAmount),
            CommissionPercent = await _booking.GetCommissionPercentAsync(p),
            Payments = payments,
        });
    }

    // =========================================================== refunds + payouts from X-Zone
    /// <summary>Refunds of this venue's bookings (Razorpay refunds and older manual ones), newest first.</summary>
    [HttpGet("refunds")]
    public async Task<IActionResult> Refunds([FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize)
    {
        var (p, err) = await Require();
        if (err != null) return err;
        return Ok(await _db.Refunds.AsNoTracking().Where(r => r.Booking!.ProviderId == p!.Id)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Select(RefundDto.Projection).ToPageAsync(page, pageSize));
    }

    /// <summary>The venue paid back an older direct UPI / bank advance itself.</summary>
    [HttpPost("refunds/{id:int}/mark-done")]
    public async Task<IActionResult> MarkRefundDone(int id)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var r = await _db.Refunds.Include(x => x.Booking).FirstOrDefaultAsync(x => x.Id == id && x.Booking!.ProviderId == p!.Id);
        if (r == null) return Fail("Refund not found.", 404);
        if (r.Status != RefundStatus.Manual) return Fail("Only refunds the venue pays back itself can be marked as done.");
        r.Status = RefundStatus.Completed;
        r.ProcessedAt = DateTime.UtcNow;
        _notify.Add(r.Booking!.UserId, "Refund sent 💸",
            $"{p!.BusinessName} has refunded {r.CurrencyCode} {r.Amount:N2} for booking #{r.Booking.BookingNumber}.", "/bookings");
        await _db.SaveChangesAsync();
        return Ok(await _db.Refunds.Where(x => x.Id == id).Select(RefundDto.Projection).FirstAsync());
    }

    /// <summary>
    /// Customers pay online to X-Zone; X-Zone keeps its commission and pays the venue its share. This shows what
    /// was collected, refunded, kept as commission, already paid out, and what X-Zone still owes the venue.
    /// </summary>
    [HttpGet("settlements")]
    public async Task<IActionResult> Settlements(CancellationToken ct)
    {
        var (p, err) = await Require();
        if (err != null) return err;
        var summary = (await SettlementLedger.ForAsync(_db, p!.Id, ct)).First();
        var payouts = await _db.ProviderSettlements.AsNoTracking().Where(s => s.ProviderId == p.Id)
            .OrderByDescending(s => s.PaidAt).Take(100)
            .Select(s => new { s.Id, s.Amount, s.CurrencyCode, s.Reference, s.Note, s.PaidAt }).ToListAsync(ct);
        return Ok(new
        {
            Summary = summary,
            Payouts = payouts,
            PayoutTo = new { p.UpiId, p.AccountHolderName, p.BankName, p.AccountNumber, p.IfscCode },
        });
    }

    // =========================================================== reviews
    [HttpGet("reviews")]
    public async Task<IActionResult> Reviews()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        return Ok(await _db.Reviews.Where(r => r.ProviderId == p!.Id).OrderByDescending(r => r.CreatedAt)
            .Select(r => new
            {
                r.Id, r.Rating, r.Comment, r.ProviderReply, r.CreatedAt, UserName = r.User!.FullName,
                FacilityName = r.Booking != null ? r.Booking.Facility!.Name : null,
            }).ToListAsync());
    }

    [HttpPost("reviews/{id:int}/reply")]
    public async Task<IActionResult> Reply(int id, ReplyReviewRequest req)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var r = await _db.Reviews.FirstOrDefaultAsync(x => x.Id == id && x.ProviderId == p!.Id);
        if (r == null) return Fail("Review not found.", 404);
        r.ProviderReply = req.Reply.Trim();
        _notify.Add(r.UserId, "The venue replied to your review", $"{p!.BusinessName}: {r.ProviderReply}");
        await _db.SaveChangesAsync();
        return Ok(new { r.Id, r.ProviderReply });
    }

    // =========================================================== reports
    [HttpGet("reports")]
    public async Task<IActionResult> Reports([FromQuery] string? from, [FromQuery] string? to)
    {
        var (p, err) = await Require();
        if (err != null) return err;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (!BookingService.TryParseDate(from, out var f)) f = today.AddDays(-29);
        if (!BookingService.TryParseDate(to, out var t)) t = today;

        var list = await _db.Bookings.Where(b => b.ProviderId == p!.Id && b.BookingDate >= f && b.BookingDate <= t)
            .Select(BookingDto.Projection).ToListAsync();
        var active = list.Where(b => b.BookingStatus != BookingStatus.Cancelled).ToList();

        var byDay = new List<object>();
        for (var d = f; d <= t; d = d.AddDays(1))
        {
            var day = d;
            byDay.Add(new
            {
                Date = day,
                Bookings = active.Count(b => b.BookingDate == day),
                Revenue = active.Where(b => b.BookingDate == day && b.PaymentStatus == PaymentStatus.Paid).Sum(b => b.FinalAmount),
            });
        }

        return Ok(new
        {
            From = f,
            To = t,
            p!.CurrencyCode,
            TotalBookings = list.Count,
            Cancelled = list.Count - active.Count,
            Revenue = active.Where(b => b.PaymentStatus == PaymentStatus.Paid).Sum(b => b.FinalAmount),
            Earnings = active.Where(b => b.PaymentStatus == PaymentStatus.Paid).Sum(b => b.ProviderEarning),
            ByDay = byDay,
            ByFacility = active.GroupBy(b => b.FacilityName).Select(g => new
            {
                Facility = g.Key, Bookings = g.Count(),
                Revenue = g.Where(b => b.PaymentStatus == PaymentStatus.Paid).Sum(b => b.FinalAmount),
            }).OrderByDescending(x => x.Bookings).ToList(),
            ByHour = active.GroupBy(b => b.StartTime.Hour).OrderBy(g => g.Key)
                .Select(g => new { Hour = g.Key, Bookings = g.Count() }).ToList(),
            ByPaymentMethod = active.GroupBy(b => b.PaymentMethod).Select(g => new { Method = g.Key, Bookings = g.Count() }).ToList(),
        });
    }

    // =========================================================== subscription
    [HttpGet("subscription")]
    public async Task<IActionResult> Subscription()
    {
        var (p, err) = await Require();
        if (err != null) return err;
        // provider plans offered in the business's country, priced in its currency
        var plans = await PlanCatalog.OffersAsync(_db, PlanAudience.Provider, p!.CountryId, p.SubscriptionPlanId);
        var current = p.SubscriptionPlanId == null ? null : await _db.SubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.SubscriptionPlanId);
        return Ok(new
        {
            CurrentPlanId = p.SubscriptionPlanId,
            p.SubscriptionValidTo,
            p.RequestedPlanId,
            p.PlanRequestedAt,
            CommissionPercent = await _booking.GetCommissionPercentAsync(p),
            p.Country?.CurrencyCode,
            Country = p.Country?.Name,
            p.TrialUsed,
            TrialEnded = current is { } c && PlanCatalog.IsTrial(c) && p.TrialUsed &&
                         (p.SubscriptionValidTo == null || p.SubscriptionValidTo <= DateTime.UtcNow),
            Plans = plans,
        });
    }

    /// <summary>
    /// Free plan: switches at once. Paid plan: sends a request to the admins, who collect payment
    /// and activate it (there is no payment gateway yet).
    /// </summary>
    [HttpPost("subscription")]
    public async Task<IActionResult> Subscribe(SubscribeRequest req)
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        var plan = await _db.SubscriptionPlans.FirstOrDefaultAsync(x => x.Id == req.PlanId && x.IsActive && x.Audience == PlanAudience.Provider);
        if (plan == null) return Fail("Plan not found.");
        if (!await PlanCatalog.IsOfferedInAsync(_db, plan, p!.CountryId))
            return Fail($"The {plan.Name} plan is not offered in your country yet.");
        if (plan.MonthlyPrice > 0)
            return Fail($"To get the {plan.Name} plan, pay with UPI / bank transfer and upload the receipt (Pay button on the Subscription page).");
        if (PlanCatalog.IsTrial(plan) && p.TrialUsed)
            return Fail("Your free trial has already been used. Please choose a paid plan.");
        if (p.SubscriptionPlanId == plan.Id && (p.SubscriptionValidTo == null || p.SubscriptionValidTo > DateTime.UtcNow) && plan.MonthlyPrice == 0)
            return Fail($"You are already on the {plan.Name} plan.");

        if (plan.MonthlyPrice == 0)
        {
            p.SubscriptionPlanId = plan.Id;
            p.SubscriptionValidTo = PlanCatalog.EndFrom(plan, DateTime.UtcNow);
            if (PlanCatalog.IsTrial(plan)) p.TrialUsed = true;
            p.RequestedPlanId = null;
            p.PlanRequestedAt = null;
            _notify.Add(p.UserId, "Subscription updated",
                p.SubscriptionValidTo != null ? $"Your {plan.Name} plan is active until {p.SubscriptionValidTo:dd MMM yyyy}." : $"You are now on the {plan.Name} plan.",
                "/provider/subscription");
        }
        else
        {
            p.RequestedPlanId = plan.Id;
            p.PlanRequestedAt = DateTime.UtcNow;
            _notify.Add(p.UserId, "Plan request sent",
                $"We received your request for the {plan.Name} plan. The X-Zone team will contact you for payment and then activate it.",
                "/provider/subscription");
            var admins = await _db.Users.Where(u => u.Role == UserRole.Admin).Select(u => u.Id).ToListAsync();
            foreach (var adminId in admins)
                _notify.Add(adminId, "Plan request", $"{p.BusinessName} asked for the {plan.Name} plan.", "/admin/providers");
        }
        await _db.SaveChangesAsync();
        return await Subscription();
    }

    [HttpPost("subscription/cancel-request")]
    public async Task<IActionResult> CancelPlanRequest()
    {
        var (p, err) = await Require(write: true);
        if (err != null) return err;
        p!.RequestedPlanId = null;
        p.PlanRequestedAt = null;
        await _db.SaveChangesAsync();
        return await Subscription();
    }
}
