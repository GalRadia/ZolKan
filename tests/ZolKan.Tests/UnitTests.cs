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
        var result = BasketComparer.Compare(Basket, [1, 2], [new(1, "milk", 7m), new(1, "rice", 10m), new(2, "milk", 6m), new(2, "rice", 11m)], []);
        result.Select(r => (r.StoreId, r.Rank, r.Total)).ShouldBe([(2, 1, 23m), (1, 2, 24m)]);
    }

    [Fact]
    public void A_store_with_missing_items_never_beats_a_complete_one()
    {
        var result = BasketComparer.Compare(Basket, [1, 2, 3], [new(1, "milk", 1m), new(2, "milk", 50m), new(2, "rice", 50m)], []);
        result.Select(r => r.StoreId).ShouldBe([2, 1, 3]);
        result[1].Missing.ShouldBe(["rice"]);
        result[2].Missing.ShouldBe(["milk", "rice"]);
    }

    [Fact]
    public void Ties_share_a_rank_and_the_next_rank_is_skipped()
    {
        var result = BasketComparer.Compare([new("milk", 1)], [1, 2, 3], [new(1, "milk", 5m), new(2, "milk", 5m), new(3, "milk", 6m)], []);
        result.Select(r => r.Rank).ShouldBe([1, 1, 3]);
    }

    [Fact]
    public void A_promotion_counts_only_in_its_own_store_and_can_change_the_winner()
    {
        var result = BasketComparer.Compare([new("milk", 2)], [1, 2], [new(1, "milk", 7m), new(2, "milk", 6m)],
            [new(1, 10, "2 for 10", 2, 10m, null, ["milk"])]);
        result.Select(r => (r.StoreId, r.Total, r.Promos.Count)).ShouldBe([(1, 10m, 1), (2, 12m, 0)]);
    }
}

public class PromotionMatcherTests
{
    private static decimal Saving(PricedLine[] lines, params StorePromo[] promos) => PromotionMatcher.Apply(lines, promos).Sum(p => p.Saving);
    private static StorePromo Deal(long id, int quantity, decimal amount, int? maxUses, params string[] items) => new(1, id, "deal", quantity, amount, maxUses, items);

    [Theory]
    [InlineData(1, 0)] // not enough units
    [InlineData(2, 2)]
    [InlineData(3, 2)] // the third unit pays full price
    [InlineData(4, 4)]
    public void Applies_to_every_full_bundle(int quantity, decimal saving) =>
        Saving([new("milk", quantity, 6m)], Deal(1, 2, 10m, null, "milk")).ShouldBe(saving);

    [Fact]
    public void Stops_at_the_purchase_limit() =>
        Saving([new("milk", 10, 6m)], Deal(1, 2, 10m, 2, "milk")).ShouldBe(4m);

    [Fact]
    public void Mixes_products_and_discounts_the_dearest_units() =>
        Saving([new("cola", 1, 6m), new("zero", 1, 8m), new("lemon", 1, 7m)], Deal(1, 2, 10m, null, "cola", "zero", "lemon")).ShouldBe(5m);

    [Fact]
    public void A_unit_is_never_discounted_twice() =>
        Saving([new("milk", 3, 6m)], Deal(1, 1, 5m, null, "milk"), Deal(2, 2, 8m, null, "milk")).ShouldBe(5m); // 2 for 8, then 1 for 5

    [Fact]
    public void Ignores_a_deal_dearer_than_the_shelf_price() =>
        PromotionMatcher.Apply([new("milk", 2, 6m)], [Deal(1, 2, 13m, null, "milk")]).ShouldBeEmpty();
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

    [Theory]
    [InlineData("shufersal", 4, 22)]
    [InlineData("yochananof", 2, 11)]
    [InlineData("victory", 3, 16.9)]
    public void Reads_each_chains_real_promotions(string chain, int quantity, decimal amount)
    {
        var pasta = FeedReader.ReadPromos(FixtureSource.PathOf($"{chain}-promos.xml.gz"), null).Items.Where(p => p.Barcode == "7290000060217").ToList();
        pasta.ShouldHaveSingleItem(); // Shufersal lists five coupons for it too
        (pasta[0].Quantity, pasta[0].Amount, pasta[0].MaxUses).ShouldBe((quantity, amount, null));
        pasta[0].EndsAt.ShouldBe(new DateTimeOffset(2099, 1, 1, 21, 59, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Leaves_out_coupons_and_gifts_even_for_club_members()
    {
        var feed = FeedReader.ReadPromos(FixtureSource.PathOf("tivtaam-promos.xml.gz"), "1");
        feed.RowsRead.ShouldBe(10);
        feed.Items.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("0 - כלל הלקוחות", "2 ב 10", "", "open")]
    [InlineData("0", "2 ב 10", "<Remarks>ימי שלישי</Remarks>", null)]
    [InlineData("0", "2 ב 10", "<PromotionDays>1,2</PromotionDays>", null)]
    [InlineData("0", "2 ב 10", "<RedemptionLimit>0.5</RedemptionLimit>", null)]
    [InlineData("0", "2 ב 10 מועדון", "", null)] // says club, but not which
    [InlineData("1 - המועדון החדש", "2 ב 10 מועדון", "", "club")]
    [InlineData("1 - המועדון החדש", "קופון אישי", "", null)]
    [InlineData("2 - מועדון עובדים", "2 ב 10", "", null)] // someone else's club
    public void Keeps_open_and_club_promotions_without_conditions(string club, string description, string extra, string? kept)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $"""
            <Root><ChainID>1</ChainID><StoreID>2</StoreID><Promotions><Promotion><PromotionID>1</PromotionID><PromotionDescription>{description}</PromotionDescription>
            <PromotionStartDateTime>2026-01-01T00:00:00</PromotionStartDateTime><PromotionEndDateTime>2027-01-01T00:00:00</PromotionEndDateTime>
            <ClubID>{club}</ClubID><AdditionalIsCoupon>0</AdditionalIsCoupon>{extra}<Groups><Group><PromotionItems><PromotionItem>
            <ItemCode>7290000041445</ItemCode><ItemType>1</ItemType><RewardType>3</RewardType><MinQty>1</MinQty><DiscountedPrice>5</DiscountedPrice>
            </PromotionItem></PromotionItems></Group></Groups></Promotion></Promotions></Root>
            """);
        try { FeedReader.ReadPromos(path, "1").Items.Select(i => i.ClubOnly ? "club" : "open").SingleOrDefault().ShouldBe(kept); }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Photos_come_only_from_the_known_sites()
    {
        using var file = new MemoryStream();
        await using (var zip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Compress, leaveOpen: true))
            await zip.WriteAsync(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', "code\tname\timage_small_url",
                "7290000041445\tcottage\thttps://images.openfoodfacts.org/images/a.200.jpg", "10900302814\twrap\thttps://evil.test/a.jpg",
                "7290000060217\tno photo\t", "short line")));
        file.Position = 0;
        var photos = new List<(string, string)>();
        await foreach (var photo in PhotoImporter.ReadAsync(file, default)) photos.Add(photo);
        photos.ShouldBe([("7290000041445", "https://images.openfoodfacts.org/images/a.200.jpg")]);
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
