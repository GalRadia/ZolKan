using Microsoft.EntityFrameworkCore;
using Npgsql;
using ZolKan.Core;
using ZolKan.Importer;
using Shouldly;

namespace ZolKan.Tests;

public class ImporterTests : IAsyncLifetime
{
    private readonly TestDatabase _database = new();
    public Task InitializeAsync() => _database.InitializeAsync();
    public Task DisposeAsync() => _database.DisposeAsync();

    private async Task<int> ImportAsync(params IPriceSource[] sources)
    {
        await using var db = NpgsqlDataSource.Create(_database.ConnectionString);
        return await new PriceImporter(db, _ => { }).RunAsync(sources, City.BatYam, default);
    }

    private async Task<(int Products, List<Price> Prices, int Changes)> SnapshotAsync()
    {
        await using var db = _database.Open();
        return (await db.Products.CountAsync(),
            await db.Prices.AsNoTracking().OrderBy(p => p.StoreId).ThenBy(p => p.Barcode).ToListAsync(),
            await db.PriceChanges.CountAsync());
    }

    [Fact]
    public async Task Imports_every_chain_and_matches_products_between_them()
    {
        (await ImportAsync(FixtureSource.Shufersal(), FixtureSource.Yochananof(), FixtureSource.TivTaam())).ShouldBe(0);

        await using var db = _database.Open();
        (await db.Stores.CountAsync()).ShouldBe(3);
        (await db.Prices.Where(p => p.Barcode == "7290000041445").OrderBy(p => p.Amount).Select(p => p.Amount).ToListAsync())
            .ShouldBe([5.90m, 6.10m, 6.10m]);
        (await db.Products.SingleAsync(p => p.Barcode == "7290000041445")).Name.ShouldBe("גבינת קוטג מהדרין 5% 250 גרם"); // the fullest name wins
    }

    [Fact]
    public async Task Running_again_changes_nothing()
    {
        await ImportAsync(FixtureSource.Shufersal());
        var before = await SnapshotAsync();

        await ImportAsync(FixtureSource.Shufersal()); // same file: skipped
        var nextDay = FixtureSource.Shufersal();
        nextDay.Date = "20261224"; // new file, same prices
        await ImportAsync(nextDay);

        var after = await SnapshotAsync();
        after.Products.ShouldBe(before.Products);
        after.Changes.ShouldBe(before.Changes);
        after.Prices.Select(p => (p.StoreId, p.Barcode, p.Amount)).ShouldBe(before.Prices.Select(p => (p.StoreId, p.Barcode, p.Amount)));
    }

    [Fact]
    public async Task Records_a_changed_price_and_removes_an_item_no_longer_sold()
    {
        await ImportAsync(FixtureSource.Shufersal());
        var before = await SnapshotAsync();
        var gone = before.Prices.First(p => p.Barcode != "7290000041445").Barcode;
        await using (var db = _database.Open())
        {
            // Make yesterday differ from the file about to be imported.
            await db.Prices.Where(p => p.Barcode == "7290000041445").ExecuteUpdateAsync(s => s.SetProperty(p => p.Amount, 4m));
            db.Products.Add(new Product { Barcode = "discontinued", Name = "x" });
            db.Prices.Add(new Price { StoreId = before.Prices[0].StoreId, Barcode = "discontinued", Amount = 1m });
            await db.SaveChangesAsync();
        }

        var nextDay = FixtureSource.Shufersal();
        nextDay.Date = "20261224";
        await ImportAsync(nextDay);

        var after = await SnapshotAsync();
        after.Changes.ShouldBe(before.Changes + 1);
        after.Prices.Single(p => p.Barcode == "7290000041445").Amount.ShouldBe(5.90m);
        after.Prices.ShouldNotContain(p => p.Barcode == "discontinued");
        after.Prices.ShouldContain(p => p.Barcode == gone);
    }

    [Fact]
    public async Task A_broken_file_keeps_the_last_good_prices_and_does_not_stop_other_chains()
    {
        await ImportAsync(FixtureSource.Shufersal());
        var before = await SnapshotAsync();

        var broken = FixtureSource.Shufersal();
        broken.Date = "20261224";
        broken.PriceFixture = "broken-prices.xml";
        (await ImportAsync(broken, FixtureSource.TivTaam())).ShouldBe(1);

        await using var db = _database.Open();
        var shufersal = await db.Stores.SingleAsync(s => s.ChainId == "7290027600007");
        shufersal.PricesAsOf.ShouldBe(new DateTimeOffset(2026, 12, 23, 1, 0, 0, TimeSpan.Zero));
        (await db.Prices.CountAsync(p => p.StoreId == shufersal.Id)).ShouldBe(before.Prices.Count);
        (await db.Prices.CountAsync(p => p.StoreId != shufersal.Id)).ShouldBeGreaterThan(0);
        (await db.ImportRuns.SingleAsync(r => r.Status == ImportStatus.Failed)).Error.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Refuses_a_file_that_lost_most_of_its_items()
    {
        await ImportAsync(FixtureSource.Shufersal());
        await using (var db = _database.Open())
        {
            var store = await db.Stores.SingleAsync();
            for (var i = 0; i < 50; i++)
            {
                db.Products.Add(new Product { Barcode = $"extra{i}", Name = "x" });
                db.Prices.Add(new Price { StoreId = store.Id, Barcode = $"extra{i}", Amount = 1m });
            }
            await db.SaveChangesAsync();
        }
        var before = await SnapshotAsync();

        var nextDay = FixtureSource.Shufersal();
        nextDay.Date = "20261224";
        (await ImportAsync(nextDay)).ShouldBe(1);
        (await SnapshotAsync()).Prices.Count.ShouldBe(before.Prices.Count);
    }

    [Fact]
    public async Task Promotions_are_replaced_not_piled_up()
    {
        await ImportAsync(FixtureSource.Shufersal());
        var nextDay = FixtureSource.Shufersal();
        nextDay.Date = "20261224";
        await ImportAsync(nextDay);

        await using var db = _database.Open();
        (await db.PromotionItems.Where(i => i.Barcode == "7290000060217").Select(i => new { i.Promotion.Quantity, i.Promotion.Amount }).SingleAsync())
            .ShouldBe(new { Quantity = 4, Amount = 22m });
        (await db.Stores.SingleAsync()).PromosAsOf.ShouldBe(new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Photos_are_updated_removed_and_protected_from_a_short_file()
    {
        await ImportAsync(FixtureSource.Shufersal());
        await using var source = NpgsqlDataSource.Create(_database.ConnectionString);
        await using var connection = await source.OpenConnectionAsync();
        await PhotoImporter.SaveAsync(connection, new Dictionary<string, string> { ["7290000041445"] = "a", ["7290000060217"] = "b", ["7290000060248"] = "c" }, default);
        await PhotoImporter.SaveAsync(connection, new Dictionary<string, string> { ["7290000041445"] = "a2", ["unknown"] = "x" }, default);
        await Should.ThrowAsync<InvalidDataException>(async () =>
        {
            await PhotoImporter.SaveAsync(connection, new Dictionary<string, string> { ["7290000060217"] = "b", ["7290000060248"] = "c" }, default);
            await PhotoImporter.SaveAsync(connection, new Dictionary<string, string>(), default);
        });

        await using var db = _database.Open();
        (await db.Products.Where(p => p.ImageUrl != null).OrderBy(p => p.ImageUrl).Select(p => p.ImageUrl).ToListAsync()).ShouldBe(["b", "c"]);
    }

    private class FakePhotoSite : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var name = request.RequestUri!.Segments[^1];
            Asked.Add(name);
            return Task.FromResult(name == "missing.jpg"
                ? new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
                : new() { Content = new ByteArrayContent(name == "page.jpg" ? "<html>"u8.ToArray() : [0xFF, 0xD8, 1]) });
        }
    }

    [Fact]
    public async Task Photos_are_copied_once_and_again_only_when_they_change()
    {
        await ImportAsync(FixtureSource.Shufersal());
        await using var source = NpgsqlDataSource.Create(_database.ConnectionString);
        await using var connection = await source.OpenConnectionAsync();
        var site = new FakePhotoSite();
        async Task<List<string>> CopyAsync(string cottage)
        {
            site.Asked.Clear();
            await PhotoImporter.SaveAsync(connection, new Dictionary<string, string>
            {
                ["7290000041445"] = "https://photos.test/" + cottage, ["7290000060217"] = "https://photos.test/missing.jpg", ["7290000060248"] = "https://photos.test/page.jpg",
            }, default);
            await new PhotoImporter(source, _ => { }).CopyAsync(connection, new HttpClient(site, disposeHandler: false), TimeSpan.FromMinutes(1), default);
            return site.Asked;
        }

        (await CopyAsync("a.jpg")).ShouldBe(["a.jpg", "missing.jpg", "page.jpg"], ignoreOrder: true);
        (await CopyAsync("a.jpg")).ShouldNotContain("a.jpg");
        (await CopyAsync("b.jpg")).ShouldContain("b.jpg");

        await using var db = _database.Open();
        var kept = await db.ProductPhotos.SingleAsync(); // neither the missing one nor the web page
        (kept.Barcode, kept.SourceUrl, kept.Jpeg.Length).ShouldBe(("7290000041445", "https://photos.test/b.jpg", 3));
    }

    [Fact]
    public async Task Known_stores_still_update_when_the_store_list_is_down()
    {
        await ImportAsync(FixtureSource.Shufersal());
        var nextDay = FixtureSource.Shufersal();
        nextDay.Date = "20261224";
        nextDay.StoresFail = true;
        (await ImportAsync(nextDay)).ShouldBe(1);

        await using var db = _database.Open();
        (await db.Stores.SingleAsync()).PricesAsOf.ShouldBe(new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.Zero));
    }
}
