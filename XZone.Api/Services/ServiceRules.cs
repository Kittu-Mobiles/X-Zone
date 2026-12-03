using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>
/// Super Admin location control. A provider or facility is "live" (visible and bookable) only when
/// its country, state, city and area are switched on, and its service is on at that place.
/// A service's switch is the most specific rule: city, then state, then country; no rule = on.
/// Turning something off only hides it; existing bookings are not touched.
/// </summary>
public static class ServiceRules
{
    /// <summary>The rule that decides a service at a place (null = no rule, so the service is on).</summary>
    public static CategoryLocationRule? Resolve(IEnumerable<CategoryLocationRule> rulesInCountry, int? stateId, int? cityId)
    {
        var rules = rulesInCountry as IList<CategoryLocationRule> ?? rulesInCountry.ToList();
        return (cityId != null ? rules.FirstOrDefault(r => r.CityId == cityId) : null)
               ?? (stateId != null ? rules.FirstOrDefault(r => r.CityId == null && r.StateId == stateId) : null)
               ?? rules.FirstOrDefault(r => r.StateId == null && r.CityId == null);
    }

    public static async Task<bool> IsServiceOnAsync(AppDbContext db, int categoryId, int countryId, int? stateId, int? cityId)
    {
        var rules = await db.CategoryLocationRules.AsNoTracking()
            .Where(r => r.CategoryId == categoryId && r.CountryId == countryId).ToListAsync();
        return Resolve(rules, stateId, cityId)?.IsEnabled ?? true;
    }

    public static async Task<bool> IsLocationOnAsync(AppDbContext db, int countryId, int stateId, int cityId, int? areaId) =>
        await db.Countries.AnyAsync(c => c.Id == countryId && c.IsActive) &&
        await db.States.AnyAsync(s => s.Id == stateId && s.IsActive) &&
        await db.Cities.AnyAsync(c => c.Id == cityId && c.IsActive) &&
        (areaId == null || await db.Areas.AnyAsync(a => a.Id == areaId && a.IsActive));

    /// <summary>Error message when a provider may not offer this service at this place (null = allowed).</summary>
    public static async Task<string?> CheckAsync(AppDbContext db, int categoryId, int countryId, int stateId, int cityId, int? areaId)
    {
        if (!await IsLocationOnAsync(db, countryId, stateId, cityId, areaId))
            return "X-Zone is not open in this location yet.";
        if (!await IsServiceOnAsync(db, categoryId, countryId, stateId, cityId))
        {
            var name = await db.Categories.Where(c => c.Id == categoryId).Select(c => c.Name).FirstOrDefaultAsync() ?? "This service";
            var city = await db.Cities.Where(c => c.Id == cityId).Select(c => c.Name).FirstOrDefaultAsync() ?? "this location";
            return $"{name} is not available in {city}.";
        }
        return null;
    }

    // The two filters below run inside SQL. COALESCE picks the city rule, else the state rule,
    // else the country rule, else "on".

    /// <summary>Providers whose location is on and whose business type is on there.</summary>
    public static IQueryable<Provider> WhereLive(this IQueryable<Provider> q, AppDbContext db) =>
        q.Where(p => p.Country!.IsActive && p.State!.IsActive && p.City!.IsActive && (p.AreaId == null || p.Area!.IsActive) &&
            (db.CategoryLocationRules.Where(r => r.CategoryId == p.CategoryId && r.CityId == p.CityId).Select(r => (bool?)r.IsEnabled).FirstOrDefault()
             ?? db.CategoryLocationRules.Where(r => r.CategoryId == p.CategoryId && r.CityId == null && r.StateId == p.StateId).Select(r => (bool?)r.IsEnabled).FirstOrDefault()
             ?? db.CategoryLocationRules.Where(r => r.CategoryId == p.CategoryId && r.CityId == null && r.StateId == null && r.CountryId == p.CountryId).Select(r => (bool?)r.IsEnabled).FirstOrDefault()
             ?? true));

    /// <summary>Facilities whose provider is live and whose own service (e.g. a pool table in a cricket arena) is on there.</summary>
    public static IQueryable<Facility> WhereLive(this IQueryable<Facility> q, AppDbContext db) =>
        q.Where(f => f.Provider!.Country!.IsActive && f.Provider.State!.IsActive && f.Provider.City!.IsActive &&
                     (f.Provider.AreaId == null || f.Provider.Area!.IsActive) &&
            (db.CategoryLocationRules.Where(r => r.CategoryId == f.Provider.CategoryId && r.CityId == f.Provider.CityId).Select(r => (bool?)r.IsEnabled).FirstOrDefault()
             ?? db.CategoryLocationRules.Where(r => r.CategoryId == f.Provider.CategoryId && r.CityId == null && r.StateId == f.Provider.StateId).Select(r => (bool?)r.IsEnabled).FirstOrDefault()
             ?? db.CategoryLocationRules.Where(r => r.CategoryId == f.Provider.CategoryId && r.CityId == null && r.StateId == null && r.CountryId == f.Provider.CountryId).Select(r => (bool?)r.IsEnabled).FirstOrDefault()
             ?? true) &&
            (db.CategoryLocationRules.Where(r => r.CategoryId == f.CategoryId && r.CityId == f.Provider.CityId).Select(r => (bool?)r.IsEnabled).FirstOrDefault()
             ?? db.CategoryLocationRules.Where(r => r.CategoryId == f.CategoryId && r.CityId == null && r.StateId == f.Provider.StateId).Select(r => (bool?)r.IsEnabled).FirstOrDefault()
             ?? db.CategoryLocationRules.Where(r => r.CategoryId == f.CategoryId && r.CityId == null && r.StateId == null && r.CountryId == f.Provider.CountryId).Select(r => (bool?)r.IsEnabled).FirstOrDefault()
             ?? true));
}
