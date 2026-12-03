using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>
/// Live exchange rates for plan prices. Plans are priced in rupees; this fetches how many rupees one
/// unit of every other country's currency is worth (Country.AutoInrPerUnit). Uses the free
/// ExchangeRate-API endpoint (no key; updated daily). If the service is unreachable, the last rates
/// are kept. A rate the Super Admin fixes on a country always wins over the live one.
/// </summary>
public class ExchangeRateUpdater
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly IConfiguration _config;
    private readonly ILogger<ExchangeRateUpdater> _log;
    private readonly SemaphoreSlim _gate = new(1, 1);

    // the last rates fetched (1 INR = x units), so a country added soon after needs no new download
    private Dictionary<string, decimal>? _lastRates;
    private DateTime _lastFetchedAt;
    private static readonly TimeSpan CacheFor = TimeSpan.FromHours(6);

    public ExchangeRateUpdater(IConfiguration config, ILogger<ExchangeRateUpdater> log)
    {
        _config = config;
        _log = log;
    }

    public bool Enabled => _config.GetValue("ExchangeRates:Enabled", true);

    private string Url => _config["ExchangeRates:Url"] ?? "https://open.er-api.com/v6/latest/" + PlanCatalog.BaseCurrency;

    /// <summary>
    /// Gives a country that was just added (or switched to another currency) its live rate straight away,
    /// so every plan is priced there at once. Returns null when the country has a rate, else why not.
    /// The country must be tracked by <paramref name="db"/> and already saved.
    /// </summary>
    public async Task<string?> EnsureRateAsync(AppDbContext db, Country c, CancellationToken ct = default)
    {
        if (PlanCatalog.RateOf(c) != null) return null;
        var code = c.CurrencyCode.ToUpperInvariant();

        var cached = _lastRates;
        if (cached != null && DateTime.UtcNow - _lastFetchedAt < CacheFor && cached.TryGetValue(code, out var x) && x > 0)
        {
            c.AutoInrPerUnit = Math.Round(1m / x, 6);
            c.AutoRateUpdatedAt = _lastFetchedAt;
            await db.SaveChangesAsync(ct);
            return null;
        }

        // short wait: the admin is waiting on the Save button
        var (_, error) = await RefreshAsync(db, ct, TimeSpan.FromSeconds(8));
        if (error != null)
            return $"No live exchange rate for {code} yet: {error} Press Refresh live rates under Plans later, or set a fixed rate here.";
        return PlanCatalog.RateOf(c) != null ? null
            : $"The exchange-rate service has no rate for {code}. Check the currency code, or set a fixed rate here.";
    }

    /// <summary>Fetches today's rates and stores them on every country. Returns how many countries got a rate.</summary>
    public async Task<(int updated, string? error)> RefreshAsync(AppDbContext db, CancellationToken ct = default, TimeSpan? fetchTimeout = null)
    {
        if (!Enabled) return (0, "Live exchange rates are turned off (ExchangeRates:Enabled).");
        await _gate.WaitAsync(ct);
        try
        {
            Dictionary<string, decimal> perRupee; // 1 INR = x units of each currency
            try
            {
                using var fetchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (fetchTimeout != null) fetchCts.CancelAfter(fetchTimeout.Value);
                await using var stream = await Http.GetStreamAsync(Url, fetchCts.Token);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: fetchCts.Token);
                var root = doc.RootElement;
                if (!root.TryGetProperty("result", out var result) || result.GetString() != "success" ||
                    !root.TryGetProperty("rates", out var rates))
                    return (0, "The exchange-rate service sent an unexpected answer.");
                perRupee = rates.EnumerateObject()
                    .Where(p => p.Value.ValueKind == JsonValueKind.Number)
                    .ToDictionary(p => p.Name.ToUpperInvariant(), p => p.Value.GetDecimal());
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _log.LogWarning(ex, "Could not fetch exchange rates; keeping the last ones");
                return (0, "Could not reach the exchange-rate service. The last rates are kept.");
            }

            var now = DateTime.UtcNow;
            _lastRates = perRupee;
            _lastFetchedAt = now;
            var updated = 0;
            foreach (var c in await db.Countries.ToListAsync(ct))
            {
                var code = c.CurrencyCode.ToUpperInvariant();
                if (code == PlanCatalog.BaseCurrency || !perRupee.TryGetValue(code, out var x) || x <= 0) continue;
                c.AutoInrPerUnit = Math.Round(1m / x, 6); // rupees for 1 unit
                c.AutoRateUpdatedAt = now;
                updated++;
            }
            await db.SaveChangesAsync(ct);
            _log.LogInformation("Exchange rates updated for {Count} countries", updated);
            return (updated, null);
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>Refreshes the live exchange rates shortly after start and then every 12 hours.</summary>
public class ExchangeRateService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ExchangeRateUpdater _updater;

    public ExchangeRateService(IServiceScopeFactory scopes, ExchangeRateUpdater updater)
    {
        _scopes = scopes;
        _updater = updater;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_updater.Enabled) return;
        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); } // let database setup finish
        catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(12));
        do
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await _updater.RefreshAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), stoppingToken);
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                // logged inside; try again next round
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
