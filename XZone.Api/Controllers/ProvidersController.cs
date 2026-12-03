using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

/// <summary>Public browsing: search providers, view details, facility slots.</summary>
[Route("api")]
public class ProvidersController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly BookingService _booking;

    public ProvidersController(AppDbContext db, BookingService booking)
    {
        _db = db;
        _booking = booking;
    }

    private static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371;
        double ToRad(double d) => d * Math.PI / 180;
        var dLat = ToRad(lat2 - lat1);
        var dLon = ToRad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return r * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    /// <summary>
    /// Search approved providers. Filter by location hierarchy, category, keyword,
    /// or "near me" (lat/lng + radiusKm). sort = featured | rating | price | distance | name
    /// </summary>
    [HttpGet("providers")]
    public async Task<IActionResult> Search(
        [FromQuery] int? countryId, [FromQuery] int? stateId, [FromQuery] int? cityId, [FromQuery] int? areaId,
        [FromQuery] int? categoryId, [FromQuery] string? q,
        [FromQuery] double? lat, [FromQuery] double? lng, [FromQuery] double? radiusKm,
        [FromQuery] string? sort)
    {
        var query = _db.Providers.Where(p => p.Status == ProviderStatus.Approved && !p.User!.IsBlocked).WhereLive(_db);

        if (countryId.HasValue) query = query.Where(p => p.CountryId == countryId);
        if (stateId.HasValue) query = query.Where(p => p.StateId == stateId);
        if (cityId.HasValue) query = query.Where(p => p.CityId == cityId);
        if (areaId.HasValue) query = query.Where(p => p.AreaId == areaId);
        if (categoryId.HasValue)
            query = query.Where(p => p.CategoryId == categoryId ||
                                     p.Facilities.Any(f => f.CategoryId == categoryId && f.Status == FacilityStatus.Active));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(p => p.BusinessName.ToLower().Contains(term) ||
                                     p.Address.ToLower().Contains(term) ||
                                     p.Description.ToLower().Contains(term));
        }

        var rows = await query.Select(p => new
        {
            p.Id,
            p.BusinessName,
            p.Description,
            p.Address,
            p.Latitude,
            p.Longitude,
            p.CurrencyCode,
            p.IsFeatured,
            AcceptsUpi = p.AcceptsDirectPayment && (p.UpiId != null || p.AccountNumber != null),
            Category = p.Category!.Name,
            CategoryIcon = p.Category.Icon,
            Area = p.Area != null ? p.Area.Name : null,
            City = p.City!.Name,
            State = p.State!.Name,
            Country = p.Country!.Name,
            Rating = p.Reviews.Average(r => (double?)r.Rating),
            ReviewCount = p.Reviews.Count,
            Prices = p.Facilities.Where(f => f.Status == FacilityStatus.Active).Select(f => f.PricePerSlot).ToList(),
            FacilityTypes = p.Facilities.Where(f => f.Status == FacilityStatus.Active).Select(f => f.Category!.Name).ToList(),
            Photo = p.Media.Where(m => m.MediaType == MediaType.Image).OrderBy(m => m.Id).Select(m => m.Url).FirstOrDefault(),
        }).ToListAsync();

        var result = rows.Select(p => new
        {
            p.Id,
            p.BusinessName,
            p.Description,
            p.Address,
            p.Latitude,
            p.Longitude,
            p.CurrencyCode,
            p.IsFeatured,
            p.AcceptsUpi,
            p.Category,
            p.CategoryIcon,
            p.Area,
            p.City,
            p.State,
            p.Country,
            Rating = p.Rating.HasValue ? Math.Round(p.Rating.Value, 1) : (double?)null,
            p.ReviewCount,
            MinPrice = p.Prices.Count > 0 ? p.Prices.Min() : (decimal?)null,
            FacilityCount = p.Prices.Count,
            FacilityTypes = p.FacilityTypes.Distinct().ToList(),
            p.Photo,
            DistanceKm = lat.HasValue && lng.HasValue
                ? Math.Round(DistanceKm(lat.Value, lng.Value, p.Latitude, p.Longitude), 1)
                : (double?)null,
        });

        if (lat.HasValue && lng.HasValue && radiusKm is > 0)
            result = result.Where(p => p.DistanceKm <= radiusKm);

        result = (sort ?? "").ToLowerInvariant() switch
        {
            "rating" => result.OrderByDescending(p => p.Rating ?? 0),
            "price" => result.OrderBy(p => p.MinPrice ?? decimal.MaxValue),
            "distance" => result.OrderBy(p => p.DistanceKm ?? double.MaxValue),
            "name" => result.OrderBy(p => p.BusinessName),
            _ => result.OrderByDescending(p => p.IsFeatured).ThenByDescending(p => p.Rating ?? 0),
        };

        return Ok(result.ToList());
    }

    [HttpGet("providers/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        // courts / tables whose service is switched off at this location are left out
        var liveFacilityIds = await PublicFacilities().Where(f => f.ProviderId == id).Select(f => f.Id).ToListAsync();
        var p = await _db.Providers
            .Where(x => x.Id == id && x.Status == ProviderStatus.Approved && !x.User!.IsBlocked)
            .WhereLive(_db)
            .Select(x => new
            {
                x.Id,
                x.BusinessName,
                x.OwnerName,
                x.Description,
                x.Mobile,
                x.Email,
                x.Address,
                x.Latitude,
                x.Longitude,
                x.CurrencyCode,
                x.IsFeatured,
                // direct UPI / bank advance (details are revealed only on the booking's payment page)
                AcceptsDirectPayment = x.AcceptsDirectPayment && (x.UpiId != null || x.AccountNumber != null),
                x.AdvancePercent,
                // cancellation policy for customer cancellations (refund % by hours before the start)
                x.FullRefundHours, x.PartialRefundHours, x.PartialRefundPercent,
                HasUpi = x.UpiId != null,
                Category = x.Category!.Name,
                CategoryIcon = x.Category.Icon,
                Area = x.Area != null ? x.Area.Name : null,
                City = x.City!.Name,
                State = x.State!.Name,
                Country = x.Country!.Name,
                CurrencySymbol = x.Country.CurrencySymbol,
                Rating = x.Reviews.Average(r => (double?)r.Rating),
                ReviewCount = x.Reviews.Count,
                Media = x.Media.Where(m => m.FacilityId == null).OrderBy(m => m.Id)
                    .Select(m => new { m.Id, m.Url, m.Caption, m.MediaType }).ToList(),
                Facilities = x.Facilities.Where(f => f.Status == FacilityStatus.Active && liveFacilityIds.Contains(f.Id)).OrderBy(f => f.Name)
                    .Select(f => new
                    {
                        f.Id,
                        f.Name,
                        f.Description,
                        f.Capacity,
                        f.PricePerSlot,
                        f.SlotDurationMinutes,
                        f.Features,
                        Category = f.Category!.Name,
                        CategoryIcon = f.Category.Icon,
                        f.Category.AsksGuestCount,
                        f.Category.MinimumAge,
                        Photo = f.Media.Where(m => m.MediaType == MediaType.Image).OrderBy(m => m.Id).Select(m => m.Url).FirstOrDefault(),
                        // every photo / video the provider uploaded for this ground, court, table ...
                        Media = f.Media.OrderBy(m => m.Id)
                            .Select(m => new { m.Id, m.Url, m.Caption, m.MediaType }).ToList(),
                        Availability = f.Availability.OrderBy(a => a.DayOfWeek)
                            .Select(a => new { a.DayOfWeek, a.OpenTime, a.CloseTime, a.IsClosed }).ToList(),
                    }).ToList(),
            })
            .AsSplitQuery()
            .FirstOrDefaultAsync();

        if (p == null) return Fail("Provider not found.", 404);

        var reviews = await _db.Reviews.Where(r => r.ProviderId == id).OrderByDescending(r => r.CreatedAt).Take(50)
            .Select(r => new { r.Id, r.Rating, r.Comment, r.ProviderReply, r.CreatedAt, UserName = r.User!.FullName })
            .ToListAsync();

        var tz = await _db.Providers.Where(x => x.Id == id).Select(x => x.Country!.Timezone).FirstOrDefaultAsync();
        var today = DateOnly.FromDateTime(BookingService.NowIn(tz));
        var closures = await _db.FacilityClosures.Where(c => c.ProviderId == id && c.Date >= today).OrderBy(c => c.Date)
            .Select(c => new { c.Date, c.FacilityId, c.Reason }).ToListAsync();

        return Ok(new { provider = p, reviews, closures });
    }

    /// <summary>Bookable facilities (courts, grounds, tables ...) of approved, unblocked venues.</summary>
    private IQueryable<Facility> PublicFacilities() =>
        _db.Facilities.Where(f => f.Status == FacilityStatus.Active &&
                                  f.Provider!.Status == ProviderStatus.Approved && !f.Provider.User!.IsBlocked)
            .WhereLive(_db); // hidden when the Super Admin switched the location or service off

    /// <summary>Card shown in search results and "more courts like this" lists.</summary>
    private sealed record FacilityCardRow(
        int Id, string Name, string Features, int Capacity, decimal PricePerSlot, int SlotDurationMinutes,
        int CategoryId, string Category, string CategoryIcon,
        int ProviderId, string BusinessName, string Address, string? Area, string City, string State, string Country,
        int CityId, double Latitude, double Longitude, string CurrencyCode, bool IsFeatured, bool AcceptsUpi,
        double? Rating, int ReviewCount, string? Photo, int PhotoCount);

    private static IQueryable<FacilityCardRow> ToCards(IQueryable<Facility> q) => q.Select(f => new FacilityCardRow(
        f.Id, f.Name, f.Features, f.Capacity, f.PricePerSlot, f.SlotDurationMinutes,
        f.CategoryId, f.Category!.Name, f.Category.Icon,
        f.ProviderId, f.Provider!.BusinessName, f.Provider.Address,
        f.Provider.Area != null ? f.Provider.Area.Name : null, f.Provider.City!.Name, f.Provider.State!.Name, f.Provider.Country!.Name,
        f.Provider.CityId, f.Provider.Latitude, f.Provider.Longitude, f.Provider.CurrencyCode, f.Provider.IsFeatured,
        f.Provider.AcceptsDirectPayment && (f.Provider.UpiId != null || f.Provider.AccountNumber != null),
        f.Provider.Reviews.Average(r => (double?)r.Rating), f.Provider.Reviews.Count,
        // the court's own photo first, otherwise the venue's cover
        f.Media.Where(m => m.MediaType == MediaType.Image).OrderBy(m => m.Id).Select(m => m.Url).FirstOrDefault()
            ?? f.Provider.Media.Where(m => m.FacilityId == null && m.MediaType == MediaType.Image).OrderBy(m => m.Id).Select(m => m.Url).FirstOrDefault(),
        f.Media.Count(m => m.MediaType == MediaType.Image)));

    private static object CardDto(FacilityCardRow f, double? distanceKm) => new
    {
        f.Id, f.Name, f.Features, f.Capacity, f.PricePerSlot, f.SlotDurationMinutes,
        f.CategoryId, f.Category, f.CategoryIcon,
        f.ProviderId, f.BusinessName, f.Address, f.Area, f.City, f.State, f.Country,
        f.CurrencyCode, f.IsFeatured, f.AcceptsUpi,
        Rating = f.Rating.HasValue ? Math.Round(f.Rating.Value, 1) : (double?)null,
        f.ReviewCount, f.Photo, f.PhotoCount,
        DistanceKm = distanceKm.HasValue ? Math.Round(distanceKm.Value, 1) : (double?)null,
    };

    /// <summary>
    /// Search individual courts / grounds / tables (one result per bookable facility, not per venue).
    /// Same filters as /providers. sort = featured | rating | price | distance | name
    /// </summary>
    [HttpGet("facilities")]
    public async Task<IActionResult> SearchFacilities(
        [FromQuery] int? countryId, [FromQuery] int? stateId, [FromQuery] int? cityId, [FromQuery] int? areaId,
        [FromQuery] int? categoryId, [FromQuery] string? q,
        [FromQuery] double? lat, [FromQuery] double? lng, [FromQuery] double? radiusKm,
        [FromQuery] string? sort)
    {
        var query = PublicFacilities();
        if (countryId.HasValue) query = query.Where(f => f.Provider!.CountryId == countryId);
        if (stateId.HasValue) query = query.Where(f => f.Provider!.StateId == stateId);
        if (cityId.HasValue) query = query.Where(f => f.Provider!.CityId == cityId);
        if (areaId.HasValue) query = query.Where(f => f.Provider!.AreaId == areaId);
        if (categoryId.HasValue) query = query.Where(f => f.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(f => f.Name.ToLower().Contains(term) ||
                                     f.Features.ToLower().Contains(term) ||
                                     f.Category!.Name.ToLower().Contains(term) ||
                                     f.Provider!.BusinessName.ToLower().Contains(term) ||
                                     f.Provider.Address.ToLower().Contains(term) ||
                                     (f.Provider.Area != null && f.Provider.Area.Name.ToLower().Contains(term)) ||
                                     f.Provider.City!.Name.ToLower().Contains(term));
        }

        var rows = (await ToCards(query).ToListAsync())
            .Select(f => (f, dist: lat.HasValue && lng.HasValue ? DistanceKm(lat.Value, lng.Value, f.Latitude, f.Longitude) : (double?)null));

        if (lat.HasValue && lng.HasValue && radiusKm is > 0)
            rows = rows.Where(x => x.dist <= radiusKm);

        rows = (sort ?? "").ToLowerInvariant() switch
        {
            "rating" => rows.OrderByDescending(x => x.f.Rating ?? 0).ThenBy(x => x.f.Name),
            "price" => rows.OrderBy(x => x.f.PricePerSlot).ThenBy(x => x.f.Name),
            "distance" => rows.OrderBy(x => x.dist ?? double.MaxValue).ThenBy(x => x.f.Name),
            "name" => rows.OrderBy(x => x.f.Name).ThenBy(x => x.f.BusinessName),
            _ => rows.OrderByDescending(x => x.f.IsFeatured).ThenByDescending(x => x.f.Rating ?? 0)
                     .ThenBy(x => x.f.BusinessName).ThenBy(x => x.f.Name),
        };

        return Ok(rows.Select(x => CardDto(x.f, x.dist)).ToList());
    }

    /// <summary>
    /// One court / ground / table: its photos, opening hours, closures, the venue's payment options,
    /// plus other facilities of the same type (same city first, then nearest).
    /// </summary>
    [HttpGet("facilities/{id:int}")]
    public async Task<IActionResult> FacilityDetails(int id)
    {
        var f = await PublicFacilities().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.Description,
                x.Capacity,
                x.PricePerSlot,
                x.SlotDurationMinutes,
                x.Features,
                x.CategoryId,
                Category = x.Category!.Name,
                CategoryIcon = x.Category.Icon,
                x.Category.AsksGuestCount,
                x.Category.MinimumAge,
                Media = x.Media.OrderBy(m => m.Id).Select(m => new { m.Id, m.Url, m.Caption, m.MediaType }).ToList(),
                Availability = x.Availability.OrderBy(a => a.DayOfWeek)
                    .Select(a => new { a.DayOfWeek, a.OpenTime, a.CloseTime, a.IsClosed }).ToList(),
                Venue = new
                {
                    Id = x.ProviderId,
                    x.Provider!.BusinessName,
                    x.Provider.Description,
                    x.Provider.Address,
                    x.Provider.Mobile,
                    x.Provider.Latitude,
                    x.Provider.Longitude,
                    x.Provider.CityId,
                    Area = x.Provider.Area != null ? x.Provider.Area.Name : null,
                    City = x.Provider.City!.Name,
                    State = x.Provider.State!.Name,
                    Country = x.Provider.Country!.Name,
                    x.Provider.CurrencyCode,
                    AcceptsDirectPayment = x.Provider.AcceptsDirectPayment && (x.Provider.UpiId != null || x.Provider.AccountNumber != null),
                    x.Provider.AdvancePercent,
                    x.Provider.FullRefundHours, x.Provider.PartialRefundHours, x.Provider.PartialRefundPercent,
                    Rating = x.Provider.Reviews.Average(r => (double?)r.Rating),
                    ReviewCount = x.Provider.Reviews.Count,
                    // venue-wide photos, shown after the court's own photos
                    Media = x.Provider.Media.Where(m => m.FacilityId == null).OrderBy(m => m.Id)
                        .Select(m => new { m.Id, m.Url, m.Caption, m.MediaType }).ToList(),
                },
            })
            .AsSplitQuery()
            .FirstOrDefaultAsync();
        if (f == null) return Fail("Court not found.", 404);

        var tz = await _db.Providers.Where(p => p.Id == f.Venue.Id).Select(p => p.Country!.Timezone).FirstOrDefaultAsync();
        var today = DateOnly.FromDateTime(BookingService.NowIn(tz));
        var closures = await _db.FacilityClosures
            .Where(c => c.ProviderId == f.Venue.Id && (c.FacilityId == null || c.FacilityId == id) && c.Date >= today)
            .OrderBy(c => c.Date).Select(c => new { c.Date, c.FacilityId, c.Reason }).ToListAsync();

        var similar = (await ToCards(PublicFacilities().Where(x => x.CategoryId == f.CategoryId && x.Id != id)).ToListAsync())
            .Select(s => (s, dist: DistanceKm(f.Venue.Latitude, f.Venue.Longitude, s.Latitude, s.Longitude)))
            .OrderByDescending(x => x.s.CityId == f.Venue.CityId)
            .ThenBy(x => x.dist)
            .ThenBy(x => x.s.Name)
            .Take(12)
            .Select(x => CardDto(x.s, x.dist))
            .ToList();

        return Ok(new
        {
            facility = f,
            rating = f.Venue.Rating.HasValue ? Math.Round(f.Venue.Rating.Value, 1) : (double?)null,
            closures,
            similar,
        });
    }

    /// <summary>Available / booked / past slots for a facility on a date (yyyy-MM-dd).</summary>
    [HttpGet("facilities/{id:int}/slots")]
    public async Task<IActionResult> Slots(int id, [FromQuery] string date)
    {
        if (!BookingService.TryParseDate(date, out var d)) return Fail("Invalid date. Use yyyy-MM-dd.");
        var result = await _booking.GetSlotsAsync(id, d);
        return result == null ? Fail("Facility not found.", 404) : Ok(result);
    }
}
