using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ZolKan.Api;
using ZolKan.Core;
using ZolKan.Importer;
using Shouldly;

namespace ZolKan.Tests;

public class ApiTests : IClassFixture<ApiTests.Server>
{
    private const string Cottage = "7290000041445";
    private readonly HttpClient _http;
    private readonly Server _server;

    public ApiTests(Server server) => (_server, _http) = (server, server.Factory.CreateClient());

    public class Server : IAsyncLifetime
    {
        public TestDatabase Database { get; } = new();
        public WebApplicationFactory<Program> Factory { get; private set; } = null!;

        public async Task InitializeAsync()
        {
            await Database.InitializeAsync();
            await using (var db = NpgsqlDataSource.Create(Database.ConnectionString))
                await new PriceImporter(db, _ => { }).RunAsync(
                    [FixtureSource.Shufersal(), FixtureSource.Yochananof(), FixtureSource.TivTaam()], City.BatYam, default);
            Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Db", Database.ConnectionString));
        }

        public async Task DisposeAsync()
        {
            await Factory.DisposeAsync();
            NpgsqlConnection.ClearAllPools();
            await Database.DisposeAsync();
        }
    }

    private async Task<BasketCreatedDto> CreateAsync() =>
        (await (await _http.PostAsync("/api/baskets", null)).Content.ReadFromJsonAsync<BasketCreatedDto>())!;

    private async Task<HttpStatusCode> PutAsync(string id, string? token, string barcode, int quantity)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/baskets/{id}/items/{barcode}") { Content = JsonContent.Create(new QuantityDto(quantity)) };
        if (token is not null) request.Headers.Add("X-Edit-Token", token);
        return (await _http.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task Searches_hebrew_names_and_barcodes()
    {
        (await SearchAsync("קוטג 250")).Products.ShouldContain(p => p.Barcode == Cottage && p.Chains == 3 && p.MinPrice == 5.90m && p.MaxPrice == 6.10m);
        (await SearchAsync(Cottage)).Products.Count.ShouldBe(1);
        (await SearchAsync("%%")).Products.ShouldBeEmpty(); // % is text, not a wildcard
        (await SearchAsync("()")).Products.ShouldBeEmpty();
        (await _http.GetAsync("/api/products?q=a")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private async Task<SearchDto> SearchAsync(string q) => (await _http.GetFromJsonAsync<SearchDto>("/api/products?q=" + Uri.EscapeDataString(q)))!;

    [Fact]
    public async Task Finds_products_despite_punctuation_and_typos()
    {
        var apostrophe = await SearchAsync("קוטג'"); // names are written without it
        apostrophe.Corrected.ShouldBeNull();
        apostrophe.Products.ShouldContain(p => p.Barcode == Cottage);

        await using (var db = _server.Database.Open()) // a common word needs ten uses
        {
            for (var i = 0; i < 10; i++) db.Products.Add(new() { Barcode = $"pasta{i}", Name = "פסטה" });
            await db.SaveChangesAsync();
        }
        var typo = await SearchAsync("פסתה");
        typo.Corrected.ShouldBe("פסטה");
        typo.Products.ShouldContain(p => p.Barcode == "7290000060217");
    }

    [Fact]
    public async Task Counts_promotions_in_the_total()
    {
        var basket = await CreateAsync();
        await PutAsync(basket.Id, basket.EditToken, "7290000060217", 1);
        await PutAsync(basket.Id, basket.EditToken, "7290000060248", 2);

        // Three packs of pasta: 6.50 each at Yochananof with 2 for 11, and 5.90 at Shufersal, where the deal needs 4.
        var result = (await _http.GetFromJsonAsync<List<ComparisonDto>>($"/api/baskets/{basket.Id}/comparison"))!;
        result.Select(r => (r.Store.Chain, r.Total)).ShouldBe([("yochananof", 17.50m), ("shufersal", 17.70m), ("tivtaam", 19.50m)]);
        result[0].Promos.Single().ShouldBe(new("פסטה אסם", 2, 11.00m, 1, 2.00m, false));
        result[0].Prices["7290000060217"].ShouldBe(6.50m); // the shelf price stays visible
    }

    [Fact]
    public async Task Club_prices_count_only_for_members_of_that_chain()
    {
        const string tivTaam = "7290873255550", pasta = "7290000060781";
        await using (var db = _server.Database.Open())
        {
            var promo = new Promotion
            {
                StoreId = db.Stores.Single(s => s.ChainId == tivTaam).Id, Code = "club", Description = "club deal", Quantity = 2, Amount = 8m,
                StartsAt = DateTimeOffset.UtcNow.AddDays(-1), EndsAt = DateTimeOffset.UtcNow.AddDays(1), ClubOnly = true,
            };
            db.PromotionItems.Add(new() { Promotion = promo, Barcode = pasta });
            await db.SaveChangesAsync();
        }
        var basket = await CreateAsync();
        await PutAsync(basket.Id, basket.EditToken, pasta, 2);

        async Task<ComparisonDto> TivTaamAsync(string query) =>
            (await _http.GetFromJsonAsync<List<ComparisonDto>>($"/api/baskets/{basket.Id}/comparison{query}"))!.Single(r => r.Store.ChainId == tivTaam);

        (await TivTaamAsync("")).Total.ShouldBe(13.00m);
        (await TivTaamAsync("?clubs=7290027600007")).Total.ShouldBe(13.00m); // another chain's card
        var member = await TivTaamAsync($"?clubs=7290027600007&clubs={tivTaam}");
        (member.Total, member.Rank, member.Promos.Single().ClubOnly, member.Store.ClubName).ShouldBe((8.00m, 1, true, "Tiv Taam club"));
    }

    [Fact]
    public async Task Serves_its_own_photo_copy_and_falls_back_to_the_original()
    {
        const string copied = "7290000060828", notCopied = "0010900302814", site = "https://images.openfoodfacts.org/images/";
        await using (var db = _server.Database.Open())
        {
            await db.Products.Where(p => p.Barcode == copied).ExecuteUpdateAsync(s => s.SetProperty(p => p.ImageUrl, site + "front.5.200.jpg"));
            await db.Products.Where(p => p.Barcode == notCopied).ExecuteUpdateAsync(s => s.SetProperty(p => p.ImageUrl, site + "other.jpg"));
            db.ProductPhotos.Add(new() { Barcode = copied, SourceUrl = site + "front.5.200.jpg", Jpeg = [0xFF, 0xD8, 7] });
            await db.SaveChangesAsync();
        }
        (await SearchAsync(notCopied)).Products.Single().ImageUrl.ShouldBe(site + "other.jpg");
        var address = (await SearchAsync(copied)).Products.Single().ImageUrl!;
        address.ShouldBe($"/photos/{copied}/front.5.200.jpg");

        var photo = await _http.GetAsync(address);
        photo.Content.Headers.ContentType!.MediaType.ShouldBe("image/jpeg");
        photo.Headers.CacheControl!.MaxAge.ShouldBe(TimeSpan.FromDays(365));
        (await photo.Content.ReadAsByteArrayAsync()).ShouldBe([0xFF, 0xD8, 7]);
        (await _http.GetAsync($"/photos/{copied}/front.4.200.jpg")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Compares_a_basket_and_reports_missing_items()
    {
        var basket = await CreateAsync();
        (await PutAsync(basket.Id, basket.EditToken, Cottage, 1)).ShouldBe(HttpStatusCode.NoContent);
        (await PutAsync(basket.Id, basket.EditToken, Cottage, 2)).ShouldBe(HttpStatusCode.NoContent); // replaces, does not add
        (await PutAsync(basket.Id, basket.EditToken, "0010900302814", 1)).ShouldBe(HttpStatusCode.NoContent); // not sold at Yochananof

        var result = (await _http.GetFromJsonAsync<List<ComparisonDto>>($"/api/baskets/{basket.Id}/comparison"))!;
        result.Select(r => (r.Store.Chain, r.Rank, r.Total)).ShouldBe([("shufersal", 1, 21.80m), ("tivtaam", 2, 29.10m), ("yochananof", 3, 12.20m)]);
        result[2].Missing.ShouldBe(["0010900302814"]);
        result[0].Prices.ShouldBe(new Dictionary<string, decimal> { [Cottage] = 5.90m, ["0010900302814"] = 10.00m }, ignoreOrder: true); // per unit
        result[2].Prices.Keys.ShouldBe([Cottage]);
    }

    [Fact]
    public async Task Only_the_edit_token_can_change_a_basket()
    {
        var basket = await CreateAsync();
        (await PutAsync(basket.Id, null, Cottage, 1)).ShouldBe(HttpStatusCode.Forbidden);
        (await PutAsync(basket.Id, basket.Id, Cottage, 1)).ShouldBe(HttpStatusCode.Forbidden);
        (await _http.DeleteAsync($"/api/baskets/{basket.Id}/items/{Cottage}")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await _http.GetStringAsync($"/api/baskets/{basket.Id}")).ShouldBe("[]"); // reading needs only the link, and leaks no token
    }

    [Fact]
    public async Task Rejects_bad_input()
    {
        var basket = await CreateAsync();
        (await PutAsync(basket.Id, basket.EditToken, Cottage, 0)).ShouldBe(HttpStatusCode.BadRequest);
        (await PutAsync(basket.Id, basket.EditToken, Cottage, 100)).ShouldBe(HttpStatusCode.BadRequest);
        (await PutAsync(basket.Id, basket.EditToken, "nope", 1)).ShouldBe(HttpStatusCode.NotFound);
        (await PutAsync("nope", basket.EditToken, Cottage, 1)).ShouldBe(HttpStatusCode.NotFound);
        (await _http.GetAsync("/api/baskets/nope/comparison")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await _http.GetAsync("/api/nope")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
