namespace XZone.Api.Services;

/// <summary>Saves uploaded files to wwwroot/uploads/{folder} and returns the public URL path.</summary>
public class FileStorageService
{
    private static readonly string[] ImageExt = { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
    private static readonly string[] VideoExt = { ".mp4", ".webm", ".mov" };
    private static readonly string[] DocExt = { ".pdf", ".jpg", ".jpeg", ".png" };

    private readonly string _root;

    public FileStorageService(IWebHostEnvironment env)
    {
        _root = Path.Combine(env.ContentRootPath, "wwwroot", "uploads");
        Directory.CreateDirectory(_root);
    }

    public static bool IsImage(string fileName) => ImageExt.Contains(Path.GetExtension(fileName).ToLowerInvariant());
    public static bool IsVideo(string fileName) => VideoExt.Contains(Path.GetExtension(fileName).ToLowerInvariant());
    public static bool IsDocument(string fileName) => DocExt.Contains(Path.GetExtension(fileName).ToLowerInvariant());

    private static readonly string[] ReceiptExt = { ".jpg", ".jpeg", ".png", ".webp", ".pdf" };

    /// <summary>Payment receipts: JPG, PNG, WEBP or PDF, by file name.</summary>
    public static bool IsReceipt(string fileName) => ReceiptExt.Contains(Path.GetExtension(fileName).ToLowerInvariant());

    /// <summary>Checks the first bytes so a renamed file isn't accepted as a receipt (JPG, PNG, WEBP, PDF).</summary>
    public static bool LooksLikeReceipt(ReadOnlySpan<byte> h) =>
        (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) ||                                  // JPG
        (h.Length >= 4 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) ||                // PNG
        (h.Length >= 12 && h[0] == 0x52 && h[1] == 0x49 && h[2] == 0x46 && h[3] == 0x46 &&
                           h[8] == 0x57 && h[9] == 0x45 && h[10] == 0x42 && h[11] == 0x50) ||             // WEBP
        (h.Length >= 4 && h[0] == 0x25 && h[1] == 0x50 && h[2] == 0x44 && h[3] == 0x46);                  // PDF

    public static bool LooksLikeReceipt(MemoryStream ms) => LooksLikeReceipt(ms.GetBuffer().AsSpan(0, (int)Math.Min(ms.Length, 16)));

    public async Task<string> SaveAsync(IFormFile file, string folder)
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(dir);
        var name = $"{Guid.NewGuid():N}{Path.GetExtension(file.FileName).ToLowerInvariant()}";
        var path = Path.Combine(dir, name);
        await using (var stream = File.Create(path))
        {
            await file.CopyToAsync(stream);
        }
        return $"/uploads/{folder}/{name}";
    }

    /// <summary>Full disk path of an /uploads/... URL (null if it is not an uploads URL).</summary>
    public string? PathFor(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("/uploads/")) return null;
        var relative = url["/uploads/".Length..].Replace('/', Path.DirectorySeparatorChar);
        var path = Path.GetFullPath(Path.Combine(_root, relative));
        var root = Path.GetFullPath(_root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    public static string ContentTypeFor(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream",
    };

    public void Delete(string url)
    {
        var path = PathFor(url); // null for anything outside wwwroot/uploads
        if (path != null && File.Exists(path)) File.Delete(path);
    }
}
