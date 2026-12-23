using ZolKan.Importer;

namespace ZolKan.Tests;

/// <summary>Serves saved files in place of a chain's website.</summary>
public class FixtureSource(string chainId, string name, string storeCode, Club? club = null) : IPriceSource
{
    public string ChainId => chainId;
    public string ChainName => name;
    public Club? Club => club;
    public string PriceFixture { get; set; } = $"{name}-prices.xml.gz";
    public string Date { get; set; } = "20261223";
    public bool StoresFail { get; set; }

    public static FixtureSource Shufersal() => new("7290027600007", "shufersal", "124");
    public static FixtureSource Yochananof() => new("7290803800003", "yochananof", "029");
    public static FixtureSource TivTaam() => new("7290873255550", "tivtaam", "006", new("1", "Tiv Taam club"));
    public static FixtureSource Victory() => new("7290696200003", "victory", "076");

    public Task<RemoteFile?> FindStoresFileAsync(CancellationToken ct) => StoresFail
        ? throw new HttpRequestException("The site is down.")
        : Task.FromResult<RemoteFile?>(File($"Stores{chainId}-000-{Date}-010000.xml", $"{name}-stores.xml"));

    public Task<RemoteFile?> FindPriceFileAsync(string code, CancellationToken ct) =>
        Task.FromResult<RemoteFile?>(File($"PriceFull{chainId}-000-{storeCode}-{Date}-030000.gz", PriceFixture));

    public Task<RemoteFile?> FindPromoFileAsync(string code, CancellationToken ct) =>
        Task.FromResult<RemoteFile?>(File($"PromoFull{chainId}-000-{storeCode}-{Date}-030000.gz", $"{name}-promos.xml.gz"));

    public Task DownloadAsync(RemoteFile file, string path, CancellationToken ct)
    {
        System.IO.File.Copy(file.Url.LocalPath, path, overwrite: true);
        return Task.CompletedTask;
    }

    public static string PathOf(string fixture) => Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture);
    private static RemoteFile File(string publishedName, string fixture) => new(publishedName, new Uri(PathOf(fixture)));
}
