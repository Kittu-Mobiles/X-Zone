using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;

namespace XZone.Api.Services;

public class NotificationService
{
    private readonly AppDbContext _db;
    public NotificationService(AppDbContext db) => _db = db;

    /// <summary>
    /// Queues the same notification for every active customer in a country (customers who have not chosen a
    /// country yet get it too). Each one is pushed to the customer's phone / browser after SaveChangesAsync.
    /// Returns how many customers it was queued for. Caller is responsible for SaveChangesAsync.
    /// </summary>
    public async Task<int> AddForCustomersAsync(int countryId, string title, string message, string? link = null)
    {
        var ids = await _db.Users
            .Where(u => u.Role == UserRole.User && !u.IsBlocked && (u.CountryId == countryId || u.CountryId == null))
            .Select(u => u.Id)
            .ToListAsync();
        foreach (var id in ids) Add(id, title, message, link);
        return ids.Count;
    }

    /// <summary>Queues a notification. Caller is responsible for SaveChangesAsync.</summary>
    public void Add(int userId, string title, string message, string? link = null)
    {
        _db.Notifications.Add(new Notification
        {
            UserId = userId,
            Title = title,
            Message = message,
            Link = link,
        });
    }
}
