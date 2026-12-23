using Microsoft.EntityFrameworkCore;
using ZolKan.Core;

namespace ZolKan.Api;

public static class PhotoEndpoints
{
    public static void MapPhotos(this IEndpointRouteBuilder app) =>
        // The file name is only there to change the address when the photo changes, so browsers can keep it for good.
        app.MapGet("/photos/{barcode}/{file}", async (string barcode, string file, ZolKanDb db, HttpResponse response) =>
        {
            var photo = await db.ProductPhotos.Where(p => p.Barcode == barcode).Select(p => new { p.SourceUrl, p.Jpeg }).SingleOrDefaultAsync();
            if (photo is null || !photo.SourceUrl.EndsWith("/" + file)) return Results.NotFound();
            response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.Bytes(photo.Jpeg, "image/jpeg");
        }).RequireRateLimiting("photos");

    /// <summary>Our copy when there is an up-to-date one, or else the original, which works but is slow.</summary>
    public static string? Address(string barcode, string? original, bool copied) =>
        copied && original is not null ? $"/photos/{barcode}/{original[(original.LastIndexOf('/') + 1)..]}" : original;
}
