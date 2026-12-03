using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using XZone.Api.Data;

namespace XZone.Api.Services;

/// <summary>
/// The key that signs login tokens. Uses Jwt:Key when it is a real secret (32+ characters, not the
/// old placeholder). Otherwise a random key is generated once and kept in App_Data/jwt-signing.key,
/// which IIS never serves and a deploy zip never overwrites.
/// </summary>
public sealed class JwtSigningKey
{
    public byte[] Bytes { get; }
    /// <summary>Message to log at startup (null = nothing to report).</summary>
    public string? Note { get; }

    private JwtSigningKey(byte[] bytes, string? note)
    {
        Bytes = bytes;
        Note = note;
    }

    public static JwtSigningKey Resolve(IConfiguration config, string contentRoot)
    {
        var configured = config["Jwt:Key"];
        if (!string.IsNullOrWhiteSpace(configured) && configured.Length >= 32 &&
            !configured.Contains("Change-Me", StringComparison.OrdinalIgnoreCase))
            return new JwtSigningKey(Encoding.UTF8.GetBytes(configured), null);

        var file = Path.Combine(contentRoot, "App_Data", "jwt-signing.key");
        try
        {
            if (File.Exists(file))
            {
                var saved = Convert.FromBase64String(File.ReadAllText(file).Trim());
                if (saved.Length >= 32) return new JwtSigningKey(saved, null);
            }
            var bytes = RandomNumberGenerator.GetBytes(64);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, Convert.ToBase64String(bytes));
            return new JwtSigningKey(bytes, $"Jwt:Key is not set, so a random signing key was created in {file}. Everyone signs in again once.");
        }
        catch (Exception ex)
        {
            return new JwtSigningKey(RandomNumberGenerator.GetBytes(64),
                $"Could not read or save {file} ({ex.Message}). Using a temporary signing key: everyone is signed out whenever the app restarts. " +
                "Give the app pool identity Modify rights on the App_Data folder, or set Jwt:Key.");
        }
    }
}

/// <summary>Switches that differ between a developer machine and the live site.</summary>
public sealed class AppFlags
{
    /// <summary>
    /// The card payment gateway is a demo that takes no money. It is on in Development only,
    /// unless "Payments:DemoCardEnabled" says otherwise.
    /// </summary>
    public bool DemoCardPayments { get; }

    public AppFlags(IConfiguration config, IWebHostEnvironment env)
    {
        DemoCardPayments = config.GetValue<bool?>("Payments:DemoCardEnabled") ?? env.IsDevelopment();
    }
}

public sealed record AccountState(bool IsBlocked, int TokenVersion, bool MustChangePassword);

/// <summary>
/// Checks on every authenticated request that the account is not blocked and the token is still
/// current (TokenVersion goes up on password change/reset and on block). Cached for 30 seconds;
/// call Forget after changing those fields so the change applies at once.
/// </summary>
public sealed class AccountGuard
{
    /// <summary>Passwords published with the demo data. Signing in with one forces a password change on the live site.</summary>
    public static readonly HashSet<string> DemoPasswords = new(StringComparer.Ordinal) { "Admin@123", "Provider@123", "User@123" };

    private readonly IMemoryCache _cache;

    public AccountGuard(IMemoryCache cache) => _cache = cache;

    private static string Key(int userId) => "acct:" + userId;

    public async Task<AccountState?> GetAsync(AppDbContext db, int userId)
    {
        if (_cache.TryGetValue(Key(userId), out AccountState? state)) return state;
        state = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new AccountState(u.IsBlocked, u.TokenVersion, u.MustChangePassword))
            .FirstOrDefaultAsync();
        _cache.Set(Key(userId), state, TimeSpan.FromSeconds(30));
        return state;
    }

    public void Forget(int userId) => _cache.Remove(Key(userId));
}
