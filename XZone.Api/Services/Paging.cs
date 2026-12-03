using Microsoft.EntityFrameworkCore;

namespace XZone.Api.Services;

/// <summary>One page of a list plus the total, so the screen can show "21–40 of 345" and page links.</summary>
public record PagedResult<T>(List<T> Items, int Total, int Page, int PageSize);

public static class Paging
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>
    /// Counts the (already filtered and ordered) query and returns one page of it. page is 1-based;
    /// a page past the end returns the last page, so deleting the last row of a page never shows an empty list.
    /// </summary>
    public static async Task<PagedResult<T>> ToPageAsync<T>(this IQueryable<T> query, int page, int pageSize, CancellationToken ct = default)
    {
        pageSize = pageSize <= 0 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);
        var total = await query.CountAsync(ct);
        var lastPage = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        page = Math.Clamp(page, 1, lastPage);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<T>(items, total, page, pageSize);
    }
}
