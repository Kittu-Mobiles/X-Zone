using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.DTOs;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

/// <summary>Country → State → City → Area. Public reads, admin writes.</summary>
[Route("api/locations")]
public class LocationsController : ApiControllerBase
{
    private readonly AppDbContext _db;
    public LocationsController(AppDbContext db) => _db = db;

    // ------------------------------------------------ public
    [HttpGet("countries")]
    public async Task<IActionResult> Countries([FromQuery] bool all = false) =>
        Ok(await _db.Countries.Where(c => all || c.IsActive).OrderBy(c => c.Name).ToListAsync());

    // Switched-off places are left out unless all=true (the admin pages ask for everything)
    [HttpGet("countries/{countryId:int}/states")]
    public async Task<IActionResult> States(int countryId, [FromQuery] bool all = false) =>
        Ok(await _db.States.Where(s => s.CountryId == countryId && (all || s.IsActive)).OrderBy(s => s.Name)
            .Select(s => new { s.Id, s.Name, s.CountryId, s.IsActive }).ToListAsync());

    [HttpGet("states/{stateId:int}/cities")]
    public async Task<IActionResult> Cities(int stateId, [FromQuery] bool all = false) =>
        Ok(await _db.Cities.Where(c => c.StateId == stateId && (all || c.IsActive)).OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.StateId, c.IsActive }).ToListAsync());

    [HttpGet("cities/{cityId:int}/areas")]
    public async Task<IActionResult> Areas(int cityId, [FromQuery] bool all = false) =>
        Ok(await _db.Areas.Where(a => a.CityId == cityId && (all || a.IsActive)).OrderBy(a => a.Name)
            .Select(a => new { a.Id, a.Name, a.CityId, a.IsActive }).ToListAsync());

    // ------------------------------------------------ admin: switch a place on / off
    /// <summary>
    /// level = countries | states | cities | areas. Off hides every venue there from customers and
    /// closes it to new providers; existing bookings still go ahead. On shows them again.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPost("{level}/{id:int}/active")]
    public async Task<IActionResult> SetActive(string level, int id, SetActiveRequest req)
    {
        object? place = level switch
        {
            "countries" => await _db.Countries.FindAsync(id),
            "states" => await _db.States.FindAsync(id),
            "cities" => await _db.Cities.FindAsync(id),
            "areas" => await _db.Areas.FindAsync(id),
            _ => null,
        };
        switch (place)
        {
            case Country c: c.IsActive = req.IsActive; break;
            case State s: s.IsActive = req.IsActive; break;
            case City c: c.IsActive = req.IsActive; break;
            case Area a: a.IsActive = req.IsActive; break;
            default: return Fail("Location not found.", 404);
        }
        await _db.SaveChangesAsync();
        return Ok(new { id, req.IsActive });
    }

    // ------------------------------------------------ admin: countries
    // A new country (or a new currency) gets its live exchange rate at once, so every subscription plan
    // and membership is priced there in its own currency straight away. rateWarning says why not, if not.
    [Authorize(Roles = "Admin")]
    [HttpPost("countries")]
    public async Task<IActionResult> CreateCountry(CountryRequest req, [FromServices] ExchangeRateUpdater rates)
    {
        var c = new Country();
        Apply(c, req);
        _db.Countries.Add(c);
        await _db.SaveChangesAsync();
        var rateWarning = await rates.EnsureRateAsync(_db, c, HttpContext.RequestAborted);
        return Ok(new { country = c, rateWarning });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("countries/{id:int}")]
    public async Task<IActionResult> UpdateCountry(int id, CountryRequest req, [FromServices] ExchangeRateUpdater rates)
    {
        var c = await _db.Countries.FindAsync(id);
        if (c == null) return Fail("Country not found.", 404);
        Apply(c, req);
        await _db.SaveChangesAsync();
        var rateWarning = await rates.EnsureRateAsync(_db, c, HttpContext.RequestAborted);
        return Ok(new { country = c, rateWarning });
    }

    private static void Apply(Country c, CountryRequest req)
    {
        c.Name = req.Name.Trim();
        c.Code = req.Code.Trim().ToUpperInvariant();
        var currency = req.CurrencyCode.Trim().ToUpperInvariant();
        if (currency != c.CurrencyCode) c.AutoInrPerUnit = null; // the live rate was for the old currency
        c.CurrencyCode = currency;
        c.CurrencySymbol = req.CurrencySymbol.Trim();
        c.Timezone = req.Timezone.Trim();
        c.IsActive = req.IsActive;
        // plan prices are in rupees: rupee countries need no rate, others convert with this one
        c.InrPerUnit = c.CurrencyCode == PlanCatalog.BaseCurrency ? 1 : req.InrPerUnit is > 0 ? req.InrPerUnit : null;
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("countries/{id:int}/delete")]
    public async Task<IActionResult> DeleteCountry(int id)
    {
        var c = await _db.Countries.FindAsync(id);
        if (c == null) return Fail("Country not found.", 404);
        if (await _db.States.AnyAsync(s => s.CountryId == id) || await _db.Providers.AnyAsync(p => p.CountryId == id))
            return Fail("Country is in use. Deactivate it instead.");
        _db.Countries.Remove(c);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // ------------------------------------------------ admin: states / cities / areas
    [Authorize(Roles = "Admin")]
    [HttpPost("states")]
    public async Task<IActionResult> CreateState(NamedRequest req)
    {
        if (!await _db.Countries.AnyAsync(c => c.Id == req.ParentId)) return Fail("Country not found.");
        var s = new State { Name = req.Name.Trim(), CountryId = req.ParentId };
        _db.States.Add(s);
        await _db.SaveChangesAsync();
        return Ok(new { s.Id, s.Name, s.CountryId });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("states/{id:int}")]
    public async Task<IActionResult> UpdateState(int id, NamedRequest req)
    {
        var s = await _db.States.FindAsync(id);
        if (s == null) return Fail("State not found.", 404);
        s.Name = req.Name.Trim();
        await _db.SaveChangesAsync();
        return Ok(new { s.Id, s.Name, s.CountryId });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("states/{id:int}/delete")]
    public async Task<IActionResult> DeleteState(int id)
    {
        var s = await _db.States.FindAsync(id);
        if (s == null) return Fail("State not found.", 404);
        if (await _db.Cities.AnyAsync(c => c.StateId == id) || await _db.Providers.AnyAsync(p => p.StateId == id))
            return Fail("State is in use.");
        _db.States.Remove(s);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("cities")]
    public async Task<IActionResult> CreateCity(NamedRequest req)
    {
        if (!await _db.States.AnyAsync(s => s.Id == req.ParentId)) return Fail("State not found.");
        var c = new City { Name = req.Name.Trim(), StateId = req.ParentId };
        _db.Cities.Add(c);
        await _db.SaveChangesAsync();
        return Ok(new { c.Id, c.Name, c.StateId });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("cities/{id:int}")]
    public async Task<IActionResult> UpdateCity(int id, NamedRequest req)
    {
        var c = await _db.Cities.FindAsync(id);
        if (c == null) return Fail("City not found.", 404);
        c.Name = req.Name.Trim();
        await _db.SaveChangesAsync();
        return Ok(new { c.Id, c.Name, c.StateId });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("cities/{id:int}/delete")]
    public async Task<IActionResult> DeleteCity(int id)
    {
        var c = await _db.Cities.FindAsync(id);
        if (c == null) return Fail("City not found.", 404);
        if (await _db.Areas.AnyAsync(a => a.CityId == id) || await _db.Providers.AnyAsync(p => p.CityId == id))
            return Fail("City is in use.");
        _db.Cities.Remove(c);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("areas")]
    public async Task<IActionResult> CreateArea(NamedRequest req)
    {
        if (!await _db.Cities.AnyAsync(c => c.Id == req.ParentId)) return Fail("City not found.");
        var a = new Area { Name = req.Name.Trim(), CityId = req.ParentId };
        _db.Areas.Add(a);
        await _db.SaveChangesAsync();
        return Ok(new { a.Id, a.Name, a.CityId });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("areas/{id:int}")]
    public async Task<IActionResult> UpdateArea(int id, NamedRequest req)
    {
        var a = await _db.Areas.FindAsync(id);
        if (a == null) return Fail("Area not found.", 404);
        a.Name = req.Name.Trim();
        await _db.SaveChangesAsync();
        return Ok(new { a.Id, a.Name, a.CityId });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("areas/{id:int}/delete")]
    public async Task<IActionResult> DeleteArea(int id)
    {
        var a = await _db.Areas.FindAsync(id);
        if (a == null) return Fail("Area not found.", 404);
        if (await _db.Providers.AnyAsync(p => p.AreaId == id)) return Fail("Area is in use.");
        _db.Areas.Remove(a);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
