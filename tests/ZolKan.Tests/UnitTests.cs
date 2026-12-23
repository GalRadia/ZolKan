using ZolKan.Core;
using ZolKan.Importer;
using Shouldly;

namespace ZolKan.Tests;

public class BarcodeTests
{
    [Theory]
    [InlineData("7290000041445", "7290000041445")]
    [InlineData("10900302814", "0010900302814")] // the feed dropped the leading zero
    [InlineData("010900302814", "0010900302814")]
    [InlineData("7290000041446", null)] // wrong check digit
    [InlineData("1022801", null)] // the chain's own number
    [InlineData("2000000000008", null)] // reserved for labels printed in the shop
    [InlineData("72900000414a5", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalizes(string? raw, string? expected) => Barcode.Normalize(raw).ShouldBe(expected);
}

public class BasketComparerTests
{
    private static readonly BasketLine[] Basket = [new("milk", 2), new("rice", 1)];

    [Fact]
    public void Multiplies_by_quantity_and_ranks_the_cheapest_first()
    {
        var result = BasketComparer.Compare(Basket, [1, 2], [new(1, "milk", 7m), new(1, "rice", 10m), new(2, "milk", 6m), new(2, "rice", 11m)]);
        result.Select(r => (r.StoreId, r.Rank, r.Total)).ShouldBe([(2, 1, 23m), (1, 2, 24m)]);
    }

    [Fact]
    public void A_store_with_missing_items_never_beats_a_complete_one()
    {
        var result = BasketComparer.Compare(Basket, [1, 2, 3], [new(1, "milk", 1m), new(2, "milk", 50m), new(2, "rice", 50m)]);
        result.Select(r => r.StoreId).ShouldBe([2, 1, 3]);
        result[1].Missing.ShouldBe(["rice"]);
        result[2].Missing.ShouldBe(["milk", "rice"]);
    }

    [Fact]
    public void Ties_share_a_rank_and_the_next_rank_is_skipped()
    {
        var result = BasketComparer.Compare([new("milk", 1)], [1, 2, 3], [new(1, "milk", 5m), new(2, "milk", 5m), new(3, "milk", 6m)]);
        result.Select(r => r.Rank).ShouldBe([1, 1, 3]);
    }
}

public class FeedTests
{
    [Theory]
    [InlineData("shufersal", "124")]
    [InlineData("yochananof", "29")]
    [InlineData("tivtaam", "6")]
    [InlineData("victory", "76")]
    public void Reads_each_chains_real_files(string chain, string storeCode)
    {
        var stores = FeedReader.ReadStores(FixtureSource.PathOf($"{chain}-stores.xml")).Stores;
        stores.Count.ShouldBe(3);
        stores.Where(City.BatYam.Contains).Select(s => s.Code).ShouldBe([storeCode]);

        var feed = FeedReader.ReadPrices(FixtureSource.PathOf($"{chain}-prices.xml.gz"));
        feed.StoreCode.ShouldBe(storeCode);
        feed.Rejected.ShouldBe(0);
        feed.Prices.ShouldContain(p => p.Barcode == "7290000041445" && p.Name.Contains("קוטג"));
    }

    [Fact]
    public void Leaves_out_produce_and_shop_only_codes()
    {
        var names = FeedReader.ReadPrices(FixtureSource.PathOf("yochananof-prices.xml.gz")).Prices.Select(p => p.Name).ToList();
        names.ShouldNotContain(n => n.Contains("תרומה") || n.Contains("גבינה צהובה"));
    }

    [Theory]
    [InlineData("---", null)]
    [InlineData("לא ידוע", null)]
    [InlineData("אסם", "אסם")]
    public void Placeholder_manufacturers_are_dropped(string written, string? expected)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $"""
            <Root><ChainId>1</ChainId><StoreId>2</StoreId><Items><Item><ItemCode>7290000041445</ItemCode><ItemType>1</ItemType>
            <ItemName>x</ItemName><ManufactureName>{written}</ManufactureName><ItemPrice>5</ItemPrice></Item></Items></Root>
            """);
        try { FeedReader.ReadPrices(path).Prices.Single().Manufacturer.ShouldBe(expected); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Israeli_file_times_become_utc()
    {
        var url = new Uri("https://example.test/f");
        new RemoteFile("PriceFull7290803800003-000-029-20261223-004032.gz", url).PublishedAt
            .ShouldBe(new DateTimeOffset(2026, 12, 22, 22, 40, 32, TimeSpan.Zero));
        new RemoteFile("PriceFull7290803800003-000-029-20260701-120000.gz", url).PublishedAt
            .ShouldBe(new DateTimeOffset(2026, 7, 1, 9, 0, 0, TimeSpan.Zero)); // summer time
    }

    [Fact]
    public void Victory_listing_becomes_download_links()
    {
        var file = LaibSource.ParseListing(
            """[{"branchNumber":76,"fileName":"PriceFull7290696200003-001-076-20261223-052505.gz","fileType":"pricefull"}]""", "7290696200003").Single();
        file.StoreCode.ShouldBe("76");
        file.Url.AbsoluteUri.ShouldBe("https://laibcatalog.co.il/webapi/7290696200003/PriceFull7290696200003-001-076-20261223-052505.gz");
    }

    [Fact]
    public void Shufersal_links_are_decoded()
    {
        var file = ShufersalSource.ParseListing(
            """<a href="https://x.test/pricefull/PriceFull7290027600007-002-124-20261223-030000.gz?sv=1&amp;sig=a%3D">x</a>""").Single();
        file.StoreCode.ShouldBe("124");
        file.Url.Query.ShouldBe("?sv=1&sig=a%3D");
    }
}
