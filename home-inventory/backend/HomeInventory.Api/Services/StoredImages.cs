using Microsoft.AspNetCore.Mvc;

namespace HomeInventory.Api.Services;

/// <summary>
/// A stored photo (a data: URI in the row) served to its owner. The caller has
/// already scoped the query to the signed-in user, so a missing row is 404 and
/// ids can't be probed. Only raster image types are served inline.
/// </summary>
internal static class StoredImages
{
    public static IActionResult Serve(ControllerBase c, string kind, int id, string? dataUri)
    {
        if (!TryDecode(dataUri, out var bytes, out var mime)) return c.NotFound();
        c.Response.Headers.CacheControl = "private, max-age=3600";
        c.Response.Headers.XContentTypeOptions = "nosniff";
        return mime is "image/jpeg" or "image/jpg" or "image/png" or "image/webp" or "image/gif"
            ? c.File(bytes, mime)
            : c.File(bytes, "application/octet-stream", $"{kind}-{id}");
    }

    public static bool TryDecode(string? dataUri, out byte[] bytes, out string mime)
    {
        bytes = [];
        mime = "application/octet-stream";
        if (string.IsNullOrEmpty(dataUri) || !dataUri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return false;
        var comma = dataUri.IndexOf(',');
        if (comma < 6) return false;
        var header = dataUri[5..comma];
        if (!header.EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return false;
        mime = header[..^7].ToLowerInvariant();
        try { bytes = Convert.FromBase64String(dataUri[(comma + 1)..]); return bytes.Length > 0; }
        catch (FormatException) { return false; }
    }

    /// <summary>
    /// The URL of a row's photo, with a version so the browser re-fetches a
    /// replaced photo, or null when the row has none.
    /// </summary>
    public static string? Url(string path, long length) => length > 0 ? $"{path}?v={length}" : null;
}
