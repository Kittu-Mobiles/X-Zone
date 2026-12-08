using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.DTOs;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

[Route("api/categories")]
public class CategoriesController : ApiControllerBase
{
    private readonly AppDbContext _db;
    public CategoriesController(AppDbContext db) => _db = db;

    /// <summary>
    /// Services. With countryId (and optionally stateId / cityId) only the services switched on at
    /// that place are returned, e.g. for provider sign-up.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool all = false,
        [FromQuery] int? countryId = null, [FromQuery] int? stateId = null, [FromQuery] int? cityId = null)
    {
        var list = await _db.Categories.Where(c => all || c.IsActive).OrderBy(c => c.Name).ToListAsync();
        if (countryId == null) return Ok(list);

        var rules = await _db.CategoryLocationRules.AsNoTracking().Where(r => r.CountryId == countryId).ToListAsync();
        return Ok(list.Where(c =>
            ServiceRules.Resolve(rules.Where(r => r.CategoryId == c.Id), stateId, cityId)?.IsEnabled ?? true));
    }

    [Authorize(Roles = "Admin")]
    [HttpPost]
    public async Task<IActionResult> Create(CategoryRequest req)
    {
        if (await _db.Categories.AnyAsync(c => c.Name == req.Name.Trim())) return Fail("Category already exists.");
        var c = new Category { Name = req.Name.Trim(), Icon = req.Icon ?? "🏟️", Description = req.Description ?? "", IsActive = req.IsActive, AsksGuestCount = req.AsksGuestCount, MinimumAge = req.MinimumAge };
        _db.Categories.Add(c);
        await _db.SaveChangesAsync();
        return Ok(c);
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("{id:int}")]
    public async Task<IActionResult> Update(int id, CategoryRequest req)
    {
        var c = await _db.Categories.FindAsync(id);
        if (c == null) return Fail("Category not found.", 404);
        c.Name = req.Name.Trim();
        c.Icon = req.Icon ?? c.Icon;
        c.Description = req.Description ?? "";
        c.IsActive = req.IsActive;
        c.AsksGuestCount = req.AsksGuestCount;
        c.MinimumAge = req.MinimumAge;
        await _db.SaveChangesAsync();
        return Ok(c);
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("{id:int}/delete")]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await _db.Categories.FindAsync(id);
        if (c == null) return Fail("Category not found.", 404);
        if (await _db.Facilities.AnyAsync(f => f.CategoryId == id) || await _db.Providers.AnyAsync(p => p.CategoryId == id))
            return Fail("Category is in use. Deactivate it instead.");
        _db.Categories.Remove(c);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
