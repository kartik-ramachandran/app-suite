using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using KitchenManager.Api.Data.Repositories;
using KitchenManager.Api.Services;
using KitchenManager.Api.Services.Security;

namespace KitchenManager.Api.Controllers;

internal static class StoredImages
{
    /// <summary>
    /// Serve a stored photo to its signed-in owner or to the holder of a valid
    /// signed URL. Everything else is 404, so ids can't be probed. Only raster
    /// image types are served inline; the stored type came from the client.
    /// </summary>
    public static IActionResult Serve(ControllerBase c, SignedMediaUrls media, string kind, int id, StoredImageRow? row, long exp, string? sig)
    {
        if (row == null) return c.NotFound();
        var isOwner = c.User.Identity?.IsAuthenticated == true
                      && c.User.FindFirstValue(ClaimTypes.NameIdentifier) == row.UserId;
        if (!isOwner && !media.Verify(kind, id, row.UserId, exp, sig)) return c.NotFound();
        if (!AiChatText.TryDecodeDataUri(row.ImageData, out var bytes, out var mime)) return c.NotFound();

        c.Response.Headers.CacheControl = "private, max-age=3600";
        c.Response.Headers.XContentTypeOptions = "nosniff";
        return mime.ToLowerInvariant() is "image/jpeg" or "image/jpg" or "image/png" or "image/webp" or "image/gif"
            ? c.File(bytes, mime)
            : c.File(bytes, "application/octet-stream", $"{kind}-{id}");
    }
}
