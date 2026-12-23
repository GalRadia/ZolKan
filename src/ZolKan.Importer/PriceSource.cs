using System.Globalization;

namespace ZolKan.Importer;

/// <summary>A chain's club: its number in the promotion files, and what a shopper needs to belong.</summary>
public record Club(string Id, string Name);

/// <summary>One chain's published files. Each website layout gets one implementation.</summary>
public interface IPriceSource
{
    string ChainId { get; }
    string ChainName { get; }
    /// <summary>Null when the chain has no club that any shopper can join.</summary>
    Club? Club { get; }
    Task<RemoteFile?> FindStoresFileAsync(CancellationToken ct);
    Task<RemoteFile?> FindPriceFileAsync(string storeCode, CancellationToken ct);
    Task<RemoteFile?> FindPromoFileAsync(string storeCode, CancellationToken ct);
    Task DownloadAsync(RemoteFile file, string path, CancellationToken ct);
}

/// <summary>
/// A published file. Names look like PriceFull{chain}-{subchain}-{store}-{yyyyMMdd}-{HHmmss}.gz, and
/// store lists leave out the store part.
/// </summary>
public record RemoteFile(string Name, Uri Url)
{
    private static readonly TimeZoneInfo Israel = TimeZoneInfo.FindSystemTimeZoneById("Asia/Jerusalem");
    private readonly string[] _parts = Path.GetFileNameWithoutExtension(Name).Split('-');

    public string? StoreCode => _parts.Length == 5 ? TrimCode(_parts[2]) : null;

    /// <summary>Sorts by publication time. Shufersal's store lists end in a counter, not a time.</summary>
    public string Stamp => string.Join('-', _parts.TakeLast(2));

    public DateTimeOffset PublishedAt
    {
        get
        {
            return FromIsraelTime(DateTime.ParseExact(Stamp, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        }
    }

    public static DateTimeOffset FromIsraelTime(DateTime local) => new(TimeZoneInfo.ConvertTimeToUtc(local, Israel), TimeSpan.Zero);

    public static string TrimCode(string code) => code.Trim().TrimStart('0');
}
