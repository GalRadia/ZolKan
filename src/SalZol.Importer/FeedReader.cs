using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using SalZol.Core;

namespace SalZol.Importer;

public record FeedStore(string Code, string Name, string? Address, string? City);
public record FeedPrice(string Barcode, string Name, string? Manufacturer, decimal Amount);
public record StoreFeed(string ChainId, List<FeedStore> Stores);
/// <param name="RowsRead">Every item in the file, including those left out.</param>
/// <param name="Rejected">Malformed items. Produce and shop-only codes are left out without counting here.</param>
public record PriceFeed(string ChainId, string StoreCode, List<FeedPrice> Prices, int RowsRead, int Rejected);

/// <summary>Reads the official XML files. Chains vary the packing, the text encoding and the case of tag names.</summary>
public static class FeedReader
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
