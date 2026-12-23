using System.IO.Compression;
using Npgsql;
using ZolKan.Core;

namespace ZolKan.Importer;

/// <summary>
/// Finds product photos in the nightly files of Open Food Facts and its sister sites, which ask for bulk
/// users to download those instead of calling the API. Then copies the photos, one at a time as they ask.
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
        await CopyAsync(connection, http, TimeSpan.FromHours(5), ct); // a GitHub job may run for 6
    }

    /// <summary>Copies new and changed photos, starting with the products most chains sell. The next run carries on from here.</summary>
    public async Task CopyAsync(NpgsqlConnection connection, HttpClient http, TimeSpan budget, CancellationToken ct)
    {
        await new NpgsqlCommand("delete from product_photos c using products p where p.barcode = c.barcode and p.image_url is null", connection)
            .ExecuteNonQueryAsync(ct);
        var waiting = new List<(string Barcode, string Url)>();
        await using (var reader = await new NpgsqlCommand("""
            select p.barcode, p.image_url from products p left join product_photos c on c.barcode = p.barcode
            where p.image_url is not null and c.source_url is distinct from p.image_url
            order by (select count(distinct s.chain_id) from prices x join stores s on s.id = x.store_id where x.barcode = p.barcode) desc, p.barcode
            """, connection).ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) waiting.Add((reader.GetString(0), reader.GetString(1)));

        var clock = System.Diagnostics.Stopwatch.StartNew();
        int copied = 0, failed = 0, failedInARow = 0;
        foreach (var (barcode, url) in waiting.TakeWhile(_ => clock.Elapsed < budget))
        {
            try
            {
                var jpeg = await http.GetByteArrayAsync(url, ct);
                if (jpeg is not [0xFF, 0xD8, ..] || jpeg.Length > 200_000) throw new InvalidDataException("Not a small JPEG.");
                await using var save = new NpgsqlCommand("""
                    insert into product_photos (barcode, source_url, jpeg) values ($1, $2, $3)
                    on conflict (barcode) do update set source_url = excluded.source_url, jpeg = excluded.jpeg
                    """, connection) { Parameters = { new() { Value = barcode }, new() { Value = url }, new() { Value = jpeg } } };
                await save.ExecuteNonQueryAsync(ct);
                failedInARow = 0;
                if (++copied % 250 == 0) log($"{copied} of {waiting.Count} photos copied in {clock.Elapsed:h\\:mm\\:ss}");
            }
            catch (Exception e) when (e is HttpRequestException or InvalidDataException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                failed++;
                if (++failedInARow == 20) throw new InvalidDataException($"20 photos in a row failed, so the site is probably down. Last: {url}", e);
            }
        }
        log($"Copied {copied} photos, {failed} failed, {waiting.Count - copied - failed} left for the next run");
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
