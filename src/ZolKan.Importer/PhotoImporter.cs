using System.IO.Compression;
using Npgsql;
using ZolKan.Core;

namespace ZolKan.Importer;

/// <summary>
/// Finds product photos in the nightly files of Open Food Facts and its sister sites, which ask for bulk
/// users to download those instead of calling the API. Only the photo's address is stored.
/// </summary>
public class PhotoImporter(NpgsqlDataSource db, Action<string> log)
{
    private static readonly string[] Files =
    [
        "https://static.openfoodfacts.org/data/en.openfoodfacts.org.products.csv.gz",
        "https://static.openbeautyfacts.org/data/en.openbeautyfacts.org.products.csv.gz",
        "https://static.openproductsfacts.org/data/en.openproductsfacts.org.products.csv.gz",
        "https://static.openpetfoodfacts.org/data/en.openpetfoodfacts.org.products.csv.gz",
    ];

    public async Task RunAsync(HttpClient http, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        var ours = new HashSet<string>();
        await using (var reader = await new NpgsqlCommand("select barcode from products", connection).ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) ours.Add(reader.GetString(0));

        var photos = new Dictionary<string, string>();
        foreach (var file in Files)
        {
            await using var stream = await http.GetStreamAsync(file, ct); // over 1 GB, so it is read as it arrives
            await foreach (var (barcode, url) in ReadAsync(stream, ct))
                if (ours.Contains(barcode)) photos.TryAdd(barcode, url);
            log($"{file}: {photos.Count} photos so far");
        }
        await SaveAsync(connection, photos, ct);
        log($"{photos.Count} of {ours.Count} products have a photo");
    }

    public static async IAsyncEnumerable<(string Barcode, string Url)> ReadAsync(
        Stream gzip, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var text = new StreamReader(new GZipStream(gzip, CompressionMode.Decompress));
        var columns = (await text.ReadLineAsync(ct) ?? "").Split('\t');
        int code = Array.IndexOf(columns, "code"), image = Array.IndexOf(columns, "image_small_url");
        if (code < 0 || image < 0) throw new InvalidDataException("The photo file has no code or image column; its layout may have changed.");

        while (await text.ReadLineAsync(ct) is { } line)
        {
            var fields = line.Split('\t');
            if (fields.Length > Math.Max(code, image) && Barcode.Normalize(fields[code]) is { } barcode &&
                Uri.TryCreate(fields[image], UriKind.Absolute, out var url) && url.Scheme == "https" && PhotoSites.Hosts.Contains(url.Host))
                yield return (barcode, url.AbsoluteUri);
        }
    }

    public static async Task SaveAsync(NpgsqlConnection connection, IReadOnlyDictionary<string, string> photos, CancellationToken ct)
    {
        var known = (long)(await new NpgsqlCommand("select count(image_url) from products", connection).ExecuteScalarAsync(ct))!;
        if (photos.Count < known / 2) throw new InvalidDataException($"Only {photos.Count} photos, against {known} before.");

        await using var command = new NpgsqlCommand("""
            update products p set image_url = n.url
            from products o left join unnest($1::text[], $2::text[]) n(barcode, url) on n.barcode = o.barcode
            where p.barcode = o.barcode and p.image_url is distinct from n.url
            """, connection);
        command.Parameters.Add(new() { Value = photos.Keys.ToArray() });
        command.Parameters.Add(new() { Value = photos.Values.ToArray() });
        await command.ExecuteNonQueryAsync(ct);
    }
}
