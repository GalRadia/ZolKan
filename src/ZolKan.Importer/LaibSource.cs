using System.Text.Json;

namespace ZolKan.Importer;

/// <summary>laibcatalog.co.il, used by Victory. It stops answering for a few minutes around every full hour.</summary>
public class LaibSource(HttpClient http, string chainId, string chainName, Club club) : ListedSource(http, chainId, chainName, club)
{
    private static readonly Uri Site = new("https://laibcatalog.co.il");

    protected override async Task<List<RemoteFile>> ListAsync(CancellationToken ct) =>
        ParseListing(await Client.GetStringAsync(new Uri(Site, $"/webapi/api/getfiles?edi={ChainId}"), ct), ChainId);

    public static List<RemoteFile> ParseListing(string json, string chainId)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray()
            .Select(row => row.GetProperty("fileName").GetString()!)
            .Select(name => new RemoteFile(name, new Uri(Site, $"/webapi/{chainId}/{Uri.EscapeDataString(name)}")))
            .ToList();
    }
}
