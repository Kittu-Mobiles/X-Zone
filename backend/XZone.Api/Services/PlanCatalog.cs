using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>A plan as one country sees it: the price in that country's currency (null = no price set there).</summary>
public record PlanOffer(
    int Id,
    string Name,
    PlanAudience Audience,
    bool IsFree,
    decimal? MonthlyPrice,
    string CurrencyCode,
    string Features,
    int MaxFacilities,
    decimal CommissionPercent,
    decimal BookingDiscountPercent,
    int BookAheadDays,
    bool FreeLateCancellation,
    int ActiveDays);

/// <summary>
/// Plans are priced once in Indian Rupees. Every other country sees that price converted with its
/// exchange rate (Country.InrPerUnit) and rounded to a whole number, unless the Super Admin set a
/// custom price for that country. A free plan is offered everywhere.
/// </summary>
public static class PlanCatalog
{
    /// <summary>Standard booking window for customers without a membership that extends it.</summary>
    public const int StandardBookAheadDays = 14;

    /// <summary>The currency plan prices are entered in.</summary>
    public const string BaseCurrency = "INR";

    /// <summary>End date of a plan given (or renewed) from this moment: from + its active days (null = no end).</summary>
    public static DateTime? EndFrom(SubscriptionPlan p, DateTime from) => p.ActiveDays > 0 ? from.AddDays(p.ActiveDays) : null;

    /// <summary>A free plan with a day limit is a one-time trial.</summary>
    public static bool IsTrial(SubscriptionPlan p) => p.MonthlyPrice == 0 && p.ActiveDays > 0;

    /// <summary>
    /// Rupees per unit of the country's currency: 1 for rupee countries, else the Super Admin's fixed
    /// rate, else the live rate (null = neither available yet).
    /// </summary>
    public static decimal? RateOf(Country c) =>
        string.Equals(c.CurrencyCode, BaseCurrency, StringComparison.OrdinalIgnoreCase) ? 1m
        : c.InrPerUnit is > 0 ? c.InrPerUnit
        : c.AutoInrPerUnit is > 0 ? c.AutoInrPerUnit
        : null;

    /// <summary>Monthly price of the plan in the country's currency (null = not offered there).</summary>
    public static decimal? PriceIn(SubscriptionPlan p, Country c, out bool isCustom)
    {
        isCustom = false;
        if (p.MonthlyPrice == 0) return 0;
        var custom = p.Prices.FirstOrDefault(x => x.CountryId == c.Id);
        if (custom != null)
        {
            isCustom = true;
            return custom.MonthlyPrice;
        }
        // a plan from before rupee pricing has no rupee price yet
        if (!string.Equals(p.CurrencyCode, BaseCurrency, StringComparison.OrdinalIgnoreCase)) return null;
        var rate = RateOf(c);
        if (rate == null) return null;
        if (rate == 1m) return p.MonthlyPrice;
        return Math.Max(1, Math.Round(p.MonthlyPrice / rate.Value, 0, MidpointRounding.AwayFromZero));
    }

    /// <summary>The free plan of an audience (lowest id), used as the fallback when a paid plan ends.</summary>
    public static async Task<SubscriptionPlan?> FreePlanAsync(AppDbContext db, PlanAudience audience) =>
        (await db.SubscriptionPlans.Where(p => p.Audience == audience).OrderBy(p => p.Id).ToListAsync())
            .FirstOrDefault(p => p.MonthlyPrice == 0);

    /// <summary>
    /// Active plans of the audience offered in the country, priced in its currency. alwaysInclude (the
    /// account's current plan) is listed even when inactive or without a price there.
    /// </summary>
    public static async Task<List<PlanOffer>> OffersAsync(AppDbContext db, PlanAudience audience, int? countryId, int? alwaysInclude = null)
    {
        var country = countryId == null ? null : await db.Countries.AsNoTracking().FirstOrDefaultAsync(c => c.Id == countryId);
        var plans = await db.SubscriptionPlans.AsNoTracking().Include(p => p.Prices)
            .Where(p => p.Audience == audience && (p.IsActive || p.Id == alwaysInclude))
            .OrderBy(p => p.Id).ToListAsync();

        var offers = new List<PlanOffer>();
        foreach (var p in plans)
        {
            decimal? price = country == null ? (p.MonthlyPrice == 0 ? 0 : null) : PriceIn(p, country, out _);
            if (price == null && p.Id != alwaysInclude) continue; // no price in this country (no rate yet)
            offers.Add(ToOffer(p, price, country?.CurrencyCode ?? ""));
        }
        // free first, then cheapest
        return offers.OrderBy(o => o.IsFree ? 0 : 1).ThenBy(o => o.MonthlyPrice ?? decimal.MaxValue).ToList();
    }

    public static PlanOffer ToOffer(SubscriptionPlan p, decimal? price, string currency) => new(
        p.Id, p.Name, p.Audience, p.MonthlyPrice == 0, price, currency, p.Features,
        p.MaxFacilities, p.CommissionPercent, p.BookingDiscountPercent,
        p.BookAheadDays > 0 ? p.BookAheadDays : StandardBookAheadDays, p.FreeLateCancellation, p.ActiveDays);

    /// <summary>Whether a plan can be requested / set in this country (free, or priced there).</summary>
    public static async Task<bool> IsOfferedInAsync(AppDbContext db, SubscriptionPlan plan, int? countryId)
    {
        if (plan.MonthlyPrice == 0) return true;
        var country = countryId == null ? null : await db.Countries.AsNoTracking().FirstOrDefaultAsync(c => c.Id == countryId);
        if (country == null) return false;
        var prices = await db.PlanPrices.AsNoTracking().Where(x => x.SubscriptionPlanId == plan.Id).ToListAsync();
        var probe = new SubscriptionPlan { MonthlyPrice = plan.MonthlyPrice, CurrencyCode = plan.CurrencyCode, Prices = prices };
        return PriceIn(probe, country, out _) != null;
    }
}

/// <summary>A customer's active membership perks.</summary>
public record MemberPerks(int PlanId, string PlanName, decimal DiscountPercent, int BookAheadDays, bool FreeLateCancellation);
