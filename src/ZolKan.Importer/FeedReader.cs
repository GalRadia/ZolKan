using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ZolKan.Core;

namespace ZolKan.Importer;

public record FeedStore(string Code, string Name, string? Address, string? City);
public record FeedPrice(string Barcode, string Name, string? Manufacturer, decimal Amount);
public record StoreFeed(string ChainId, List<FeedStore> Stores);
/// <param name="RowsRead">Every item in the file, including those left out.</param>
/// <param name="Rejected">Malformed items. Produce and shop-only codes are left out without counting here.</param>
public record PriceFeed(string ChainId, string StoreCode, List<FeedPrice> Prices, int RowsRead, int Rejected);

public record FeedPromo(string Code, string Description, int Quantity, decimal Amount, int? MaxUses, DateTimeOffset StartsAt, DateTimeOffset EndsAt, bool ClubOnly, string Barcode);
/// <param name="RowsRead">Every promotion in the file. Many are left out: other clubs, coupons, minimum purchases.</param>
public record PromoFeed(string ChainId, string StoreCode, List<FeedPromo> Items, int RowsRead);

/// <summary>Reads the official XML files. Chains vary the packing, the text encoding and the case of tag names.</summary>
public static partial class FeedReader
{
    private static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        MaxCharactersInDocument = 500_000_000, // stops a small archive from unpacking without end
        IgnoreWhitespace = true,
    };

    public static StoreFeed ReadStores(string path)
    {
        var stores = new List<FeedStore>();
        var header = Read(path, "Store", e =>
        {
            if (Text(e, "StoreID") is { } code && Text(e, "StoreName") is { } name)
                stores.Add(new(RemoteFile.TrimCode(code), name, Text(e, "Address"), Text(e, "City")));
        });
        return new(header["chainid"], stores);
    }

    public static PriceFeed ReadPrices(string path)
    {
        var prices = new Dictionary<string, FeedPrice>();
        int read = 0, rejected = 0;
        var header = Read(path, "Item", e =>
        {
            read++;
            if (Text(e, "ItemCode") is not { } code || Text(e, "ItemName") is not { } name ||
                !decimal.TryParse(Text(e, "ItemPrice"), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ||
                amount is <= 0 or >= 100_000)
            {
                rejected++;
                return;
            }
            // ItemType 0 marks the chain's own numbering, which can look like a barcode by accident.
            if (Text(e, "ItemType") == "0" || Text(e, "bIsWeighted") == "1" || Barcode.Normalize(code) is not { } barcode) return;

            // Some chains cut ItemName at 20 characters and keep the full text in the description.
            var description = Text(e, "ManufactureItemDescription");
            var maker = Text(e, "ManufactureName");
            prices[barcode] = new(barcode, description?.Length > name.Length ? description : name,
                maker == "לא ידוע" || maker?.Any(char.IsLetter) != true ? null : maker, // some feeds write "---"
                 decimal.Round(amount, 2));
        });
        return new(header["chainid"], RemoteFile.TrimCode(header["storeid"]), [.. prices.Values], read, rejected);
    }

    /// <summary>
    /// Keeps only "N units for X shekels" promotions that apply by themselves at the till, one row per product.
    /// They are open to everyone or to the club numbered <paramref name="clubId"/>, and marked accordingly.
    /// Anything conditional is left out, so a total is never lower than what the shopper will pay.
    /// </summary>
    public static PromoFeed ReadPromos(string path, string? clubId)
    {
        var items = new List<FeedPromo>();
        var read = 0;
        var header = Read(path, "Promotion", e =>
        {
            read++;
            if (Text(e, "PromotionID") is not { } code || Text(e, "PromotionDescription") is not { } description) return;
            var club = Text(e, "ClubID")?.Split(' ')[0]; // "1 - club name", or several joined with &
            var clubOnly = club != "0";
            if (club is null || clubOnly && club != clubId || !clubOnly && ClubWords().IsMatch(description)) return;
            if (Text(e, "AdditionalIsCoupon") != "0" || Conditional().IsMatch(description)) return;
            string[] conditions = ["AdditionalRestrictions", "Remarks", "PromotionDays", "PromotionStartHour", "PromotionEndHour"];
            if (conditions.Any(c => Text(e, c) is not null)) return;
            if (!Time(e, "PromotionStartDateTime", out var starts) || !Time(e, "PromotionEndDateTime", out var ends)) return;
            var limit = Number(e, "RedemptionLimit") ?? 0;
            if (limit % 1 != 0) return;

            // Two groups mean "buy one of these and one of those", which needs more than a price.
            var groups = e.Descendants().Where(d => d.Name.LocalName == "Group").ToList();
            if (groups.Count != 1 || Text(groups[0], "MinPurchaseAmount") is not null) return;

            foreach (var item in groups[0].Descendants().Where(d => d.Name.LocalName == "PromotionItem"))
            {
                // 1, 3 and 10 carry the full price of the bundle. The rest are percentages, gifts and coupons.
                if (Text(item, "RewardType") is not ("1" or "3" or "10") || Text(item, "ItemType") != "1" || Text(item, "bIsWeighted") == "1") continue;
                if (Number(item, "MinQty") is not { } quantity || quantity is < 1 or > 99 || quantity % 1 != 0) continue;
                if (Number(item, "DiscountedPrice") is not { } amount || amount is <= 0 or >= 100_000) continue;
                if (Barcode.Normalize(Text(item, "ItemCode")) is not { } barcode) continue;

                var maxUses = limit > 0 ? (int)limit : Number(item, "MaxQty") is { } max and > 0 ? (int)(max / quantity) : (int?)null;
                items.Add(new(code, description, (int)quantity, decimal.Round(amount, 2), maxUses, starts, ends, clubOnly, barcode));
            }
        });
        return new(header["chainid"], RemoteFile.TrimCode(header["storeid"]), items, read);
    }

    // Some chains mark coupons and club deals only in the text.
    [GeneratedRegex("קופון|שובר|פיצוי|תו זהב|ח\"ע|אישי|עובד|משלוח|מנוי")]
    private static partial Regex Conditional();

    [GeneratedRegex("מועדון|אשראי")]
    private static partial Regex ClubWords();

    private static decimal? Number(XElement record, string name) =>
        decimal.TryParse(Text(record, name), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static bool Time(XElement record, string name, out DateTimeOffset time)
    {
        var ok = DateTime.TryParse(Text(record, name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var local);
        time = ok ? RemoteFile.FromIsraelTime(local) : default;
        return ok;
    }

    /// <summary>Hands each record to <paramref name="onRecord"/> and returns the simple values around them.</summary>
    private static Dictionary<string, string> Read(string path, string record, Action<XElement> onRecord)
    {
        var header = new Dictionary<string, string>();
        using var file = File.OpenRead(path);
        using var content = Unpack(file);
        using var xml = XmlReader.Create(content, Settings);

        xml.Read();
        while (!xml.EOF)
        {
            if (xml.NodeType != XmlNodeType.Element)
            {
                xml.Read();
            }
            else if (xml.LocalName.Equals(record, StringComparison.OrdinalIgnoreCase))
            {
                onRecord((XElement)XNode.ReadFrom(xml)); // moves past the record by itself
            }
            else
            {
                var name = xml.LocalName.ToLowerInvariant();
                if (xml.Read() && xml.NodeType == XmlNodeType.Text) header.TryAdd(name, xml.Value.Trim());
            }
        }
        return header;
    }

    private static Stream Unpack(FileStream file)
    {
        Span<byte> magic = stackalloc byte[2];
        file.ReadAtLeast(magic, 2, throwOnEndOfStream: false);
        file.Position = 0;
        return magic switch
        {
            [0x1f, 0x8b] => new GZipStream(file, CompressionMode.Decompress),
            [(byte)'P', (byte)'K'] => new ZipArchive(file).Entries[0].Open(), // some ".gz" files are really zips
            _ => file,
        };
    }

    private static string? Text(XElement record, string name)
    {
        var value = record.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
