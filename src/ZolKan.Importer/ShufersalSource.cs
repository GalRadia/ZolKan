using System.Net;
using System.Text.RegularExpressions;

namespace ZolKan.Importer;

public partial class ShufersalSource(HttpClient http) : IPriceSource
{
    private const string Listing = "https://prices.shufersal.co.il/FileObject/UpdateCategory";

    public string ChainId => "7290027600007";
    public string ChainName => "שופרסל";
    public Club? Club { get; } = new("2", "כרטיס אשראי שופרסל");

    public Task<RemoteFile?> FindStoresFileAsync(CancellationToken ct) => LatestAsync($"{Listing}?catID=5&storeId=0", null, ct);

    public Task<RemoteFile?> FindPriceFileAsync(string storeCode, CancellationToken ct) =>
        LatestAsync($"{Listing}?catID=2&storeId={Uri.EscapeDataString(storeCode)}", storeCode, ct);

    public Task<RemoteFile?> FindPromoFileAsync(string storeCode, CancellationToken ct) =>
        LatestAsync($"{Listing}?catID=4&storeId={Uri.EscapeDataString(storeCode)}", storeCode, ct);

    // The links carry a signature that expires within the hour, so they are used straight away.
    public Task DownloadAsync(RemoteFile file, string path, CancellationToken ct) => Http.DownloadAsync(http, file.Url, path, ct);

    private async Task<RemoteFile?> LatestAsync(string listing, string? storeCode, CancellationToken ct) =>
        ParseListing(await http.GetStringAsync(listing, ct)).Where(f => f.StoreCode == storeCode).MaxBy(f => f.Stamp, StringComparer.Ordinal);

    public static IEnumerable<RemoteFile> ParseListing(string html) =>
        from Match m in FileLink().Matches(html)
        let url = new Uri(WebUtility.HtmlDecode(m.Groups[1].Value))
        select new RemoteFile(url.Segments[^1], url);

    [GeneratedRegex("href=\"(https://[^\"]+\\.gz[^\"]*)\"")]
    private static partial Regex FileLink();
}
