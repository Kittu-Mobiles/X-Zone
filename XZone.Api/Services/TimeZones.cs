using System.Collections.Concurrent;

namespace XZone.Api.Services;

/// <summary>
/// Finds a country's time zone from the IANA id stored on it (e.g. "Asia/Kolkata").
/// .NET can only read IANA ids on Windows when the OS has ICU (Windows 10 1903 / Server 2019 and newer).
/// On older servers the lookup fails, and slot times were silently worked out in UTC (5:30 h behind India),
/// so finished slots showed as bookable. This class falls back to a built-in IANA -> Windows map.
/// </summary>
public static class TimeZones
{
    private static readonly ConcurrentDictionary<string, TimeZoneInfo?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The time zone for an IANA or Windows id, or null when it is blank or unknown.</summary>
    public static TimeZoneInfo? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : Cache.GetOrAdd(id.Trim(), Resolve);

    /// <summary>Current local time in that zone (UTC when the zone is blank or unknown).</summary>
    public static DateTime NowIn(string? id)
    {
        var tz = Find(id);
        return tz == null ? DateTime.UtcNow : TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
    }

    private static TimeZoneInfo? Resolve(string id)
    {
        // 1) works for Windows ids everywhere, and for IANA ids where ICU is available
        var tz = TryFind(id);
        if (tz != null) return tz;

        // 2) .NET's own IANA -> Windows conversion (also needs ICU, so may fail too)
        try
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var winId) && TryFind(winId) is { } converted) return converted;
        }
        catch
        {
            // no ICU on this server
        }

        // 3) built-in map, which needs nothing but the Windows registry
        return IanaToWindows.TryGetValue(id, out var mapped) ? TryFind(mapped) : null;
    }

    private static TimeZoneInfo? TryFind(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Common IANA ids and their Windows equivalents.</summary>
    private static readonly Dictionary<string, string> IanaToWindows = new(StringComparer.OrdinalIgnoreCase)
    {
        // South Asia
        ["Asia/Kolkata"] = "India Standard Time",
        ["Asia/Calcutta"] = "India Standard Time",
        ["Asia/Colombo"] = "Sri Lanka Standard Time",
        ["Asia/Kathmandu"] = "Nepal Standard Time",
        ["Asia/Katmandu"] = "Nepal Standard Time",
        ["Asia/Dhaka"] = "Bangladesh Standard Time",
        ["Asia/Karachi"] = "Pakistan Standard Time",
        ["Asia/Thimphu"] = "Bangladesh Standard Time",
        ["Indian/Maldives"] = "West Asia Standard Time",
        // Middle East
        ["Asia/Dubai"] = "Arabian Standard Time",
        ["Asia/Muscat"] = "Arabian Standard Time",
        ["Asia/Riyadh"] = "Arab Standard Time",
        ["Asia/Qatar"] = "Arab Standard Time",
        ["Asia/Kuwait"] = "Arab Standard Time",
        ["Asia/Bahrain"] = "Arab Standard Time",
        ["Asia/Baghdad"] = "Arabic Standard Time",
        ["Asia/Tehran"] = "Iran Standard Time",
        ["Asia/Jerusalem"] = "Israel Standard Time",
        ["Asia/Amman"] = "Jordan Standard Time",
        ["Europe/Istanbul"] = "Turkey Standard Time",
        // East / South-East Asia, Oceania
        ["Asia/Singapore"] = "Singapore Standard Time",
        ["Asia/Kuala_Lumpur"] = "Singapore Standard Time",
        ["Asia/Manila"] = "Singapore Standard Time",
        ["Asia/Bangkok"] = "SE Asia Standard Time",
        ["Asia/Jakarta"] = "SE Asia Standard Time",
        ["Asia/Ho_Chi_Minh"] = "SE Asia Standard Time",
        ["Asia/Shanghai"] = "China Standard Time",
        ["Asia/Hong_Kong"] = "China Standard Time",
        ["Asia/Taipei"] = "Taipei Standard Time",
        ["Asia/Tokyo"] = "Tokyo Standard Time",
        ["Asia/Seoul"] = "Korea Standard Time",
        ["Australia/Sydney"] = "AUS Eastern Standard Time",
        ["Australia/Melbourne"] = "AUS Eastern Standard Time",
        ["Australia/Brisbane"] = "E. Australia Standard Time",
        ["Australia/Perth"] = "W. Australia Standard Time",
        ["Australia/Adelaide"] = "Cen. Australia Standard Time",
        ["Pacific/Auckland"] = "New Zealand Standard Time",
        // Europe
        ["Europe/London"] = "GMT Standard Time",
        ["Europe/Dublin"] = "GMT Standard Time",
        ["Europe/Lisbon"] = "GMT Standard Time",
        ["Europe/Berlin"] = "W. Europe Standard Time",
        ["Europe/Amsterdam"] = "W. Europe Standard Time",
        ["Europe/Rome"] = "W. Europe Standard Time",
        ["Europe/Vienna"] = "W. Europe Standard Time",
        ["Europe/Zurich"] = "W. Europe Standard Time",
        ["Europe/Stockholm"] = "W. Europe Standard Time",
        ["Europe/Oslo"] = "W. Europe Standard Time",
        ["Europe/Paris"] = "Romance Standard Time",
        ["Europe/Madrid"] = "Romance Standard Time",
        ["Europe/Brussels"] = "Romance Standard Time",
        ["Europe/Copenhagen"] = "Romance Standard Time",
        ["Europe/Warsaw"] = "Central European Standard Time",
        ["Europe/Prague"] = "Central Europe Standard Time",
        ["Europe/Budapest"] = "Central Europe Standard Time",
        ["Europe/Athens"] = "GTB Standard Time",
        ["Europe/Bucharest"] = "GTB Standard Time",
        ["Europe/Helsinki"] = "FLE Standard Time",
        ["Europe/Kiev"] = "FLE Standard Time",
        ["Europe/Kyiv"] = "FLE Standard Time",
        ["Europe/Moscow"] = "Russian Standard Time",
        // Africa
        ["Africa/Johannesburg"] = "South Africa Standard Time",
        ["Africa/Cairo"] = "Egypt Standard Time",
        ["Africa/Nairobi"] = "E. Africa Standard Time",
        ["Africa/Lagos"] = "W. Central Africa Standard Time",
        ["Africa/Casablanca"] = "Morocco Standard Time",
        // Americas
        ["America/New_York"] = "Eastern Standard Time",
        ["America/Toronto"] = "Eastern Standard Time",
        ["America/Detroit"] = "Eastern Standard Time",
        ["America/Chicago"] = "Central Standard Time",
        ["America/Winnipeg"] = "Central Standard Time",
        ["America/Mexico_City"] = "Central Standard Time (Mexico)",
        ["America/Denver"] = "Mountain Standard Time",
        ["America/Edmonton"] = "Mountain Standard Time",
        ["America/Phoenix"] = "US Mountain Standard Time",
        ["America/Los_Angeles"] = "Pacific Standard Time",
        ["America/Vancouver"] = "Pacific Standard Time",
        ["America/Anchorage"] = "Alaskan Standard Time",
        ["Pacific/Honolulu"] = "Hawaiian Standard Time",
        ["America/Sao_Paulo"] = "E. South America Standard Time",
        ["America/Argentina/Buenos_Aires"] = "Argentina Standard Time",
        ["America/Bogota"] = "SA Pacific Standard Time",
        ["America/Lima"] = "SA Pacific Standard Time",
        ["America/Santiago"] = "Pacific SA Standard Time",
        // UTC
        ["UTC"] = "UTC",
        ["Etc/UTC"] = "UTC",
        ["Etc/GMT"] = "UTC",
    };
}
