using System.Text.Json;
using System.Text.RegularExpressions;

namespace SalZol.Importer;

/// <summary>
/// The portal shared by most chains. The usernames are public and have no password: the law requires
/// the files to be open to everyone. Each instance needs its own HttpClient, because the login is a cookie.
/// </summary>
public partial class CerberusSource(HttpClient http, string chainId, string chainName, string username) : IPriceSource
{
    private static readonly Uri Portal = new("https://url.publishedprices.co.il");
    private List<RemoteFile>? _files;

    public string ChainId => chainId;
    public string ChainName => chainName;

    public async Task<RemoteFile?> FindStoresFileAsync(CancellationToken ct) => Latest(await ListAsync(ct), "Stores", null);

    public async Task<RemoteFile?> FindPriceFileAsync(string storeCode, CancellationToken ct) =>
        Latest(await ListAsync(ct), "PriceFull", storeCode);

    public Task DownloadAsync(RemoteFile file, string path, CancellationToken ct) => Http.DownloadAsync(http, file.Url, path, ct);

    private static RemoteFile? Latest(IEnumerable<RemoteFile> files, string kind, string? storeCode) => files
        .Where(f => f.Name.StartsWith(kind, StringComparison.OrdinalIgnoreCase) && f.StoreCode == storeCode)
        .MaxBy(f => f.Stamp, StringComparer.Ordinal);

    private async Task<List<RemoteFile>> ListAsync(CancellationToken ct)
    {
        if (_files is not null) return _files;

        var token = Token(await http.GetStringAsync(new Uri(Portal, "/login"), ct));
        await PostAsync("/login/user", new() { ["username"] = username, ["password"] = "", ["csrftoken"] = token }, ct);
        token = Token(await http.GetStringAsync(new Uri(Portal, "/file"), ct));
        var json = await PostAsync("/file/json/dir",
            new() { ["iDisplayStart"] = "0", ["iDisplayLength"] = "100000", ["cd"] = "/", ["csrftoken"] = token }, ct);

        using var doc = JsonDocument.Parse(json);
        return _files = doc.RootElement.GetProperty("aaData").EnumerateArray()
            .Select(row => row.GetProperty("fname").GetString()!)
            .Select(name => new RemoteFile(name, new Uri(Portal, "/file/d/" + Uri.EscapeDataString(name))))
            .ToList();
    }

    private async Task<string> PostAsync(string path, Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await http.PostAsync(new Uri(Portal, path), new FormUrlEncodedContent(form), ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    private static string Token(string html) => CsrfToken().Match(html) is { Success: true } m
        ? m.Groups[1].Value
        : throw new InvalidDataException("The portal page has no CSRF token; its layout may have changed.");

    [GeneratedRegex("name=\"csrftoken\" content=\"([^\"]+)\"")]
    private static partial Regex CsrfToken();
}
