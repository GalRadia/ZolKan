namespace ZolKan.Importer;

/// <summary>A chain whose site gives one list of all its files. The list is fetched once per run.</summary>
public abstract class ListedSource(HttpClient http, string chainId, string chainName, Club? club) : IPriceSource
{
    private List<RemoteFile>? _files;

    protected HttpClient Client => http;
    public string ChainId => chainId;
    public string ChainName => chainName;
    public Club? Club => club;

    protected abstract Task<List<RemoteFile>> ListAsync(CancellationToken ct);

    public Task<RemoteFile?> FindStoresFileAsync(CancellationToken ct) => LatestAsync("Stores", null, ct);
    public Task<RemoteFile?> FindPriceFileAsync(string storeCode, CancellationToken ct) => LatestAsync("PriceFull", storeCode, ct);
    public Task<RemoteFile?> FindPromoFileAsync(string storeCode, CancellationToken ct) => LatestAsync("PromoFull", storeCode, ct);
    public Task DownloadAsync(RemoteFile file, string path, CancellationToken ct) => Http.DownloadAsync(http, file.Url, path, ct);

    private async Task<RemoteFile?> LatestAsync(string kind, string? storeCode, CancellationToken ct) => (_files ??= await ListAsync(ct))
        .Where(f => f.Name.StartsWith(kind, StringComparison.OrdinalIgnoreCase) && f.StoreCode == storeCode)
        .MaxBy(f => f.Stamp, StringComparer.Ordinal);
}
