using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ZolKan.Core;

namespace ZolKan.Api;

public record BasketCreatedDto(string Id, string EditToken);
public record BasketItemDto(string Barcode, string Name, string? Manufacturer, string? ImageUrl, int Quantity);
public record QuantityDto(int Quantity);
/// <param name="Total">After promotions.</param>
/// <param name="Prices">The shelf price of one unit, by barcode, for the items this store sells.</param>
public record ComparisonDto(StoreDto Store, int Rank, decimal Total, IReadOnlyList<string> Missing,
    IReadOnlyDictionary<string, decimal> Prices, IReadOnlyList<AppliedPromo> Promos);

public static class BasketEndpoints
{
    private const int MaxItems = 100;
    private const int MaxQuantity = 99;

    public static void MapBaskets(this IEndpointRouteBuilder api)
    {
        var baskets = api.MapGroup("/baskets");
        baskets.MapPost("/", CreateAsync).RequireRateLimiting("create");
        baskets.MapGet("/{id}", GetAsync);
        baskets.MapGet("/{id}/comparison", CompareAsync);
        baskets.MapPut("/{id}/items/{barcode}", PutItemAsync);
        baskets.MapDelete("/{id}/items/{barcode}", DeleteItemAsync);
    }

    private static async Task<IResult> CreateAsync(ZolKanDb db)
    {
        var token = RandomToken();
        var basket = new Basket { Id = RandomToken(), EditTokenHash = Hash(token), CreatedAt = DateTimeOffset.UtcNow };
        db.Baskets.Add(basket);
        await db.SaveChangesAsync();
        return Results.Created($"/api/baskets/{basket.Id}", new BasketCreatedDto(basket.Id, token));
    }

    private static async Task<IResult> GetAsync(string id, ZolKanDb db)
    {
        if (!await db.Baskets.AnyAsync(b => b.Id == id)) return Results.NotFound();
        return Results.Ok(await db.BasketItems.Where(i => i.BasketId == id)
            .OrderBy(i => i.Product.Name).ThenBy(i => i.Barcode)
            .Select(i => new BasketItemDto(i.Barcode, i.Product.Name, i.Product.Manufacturer,
                PhotoEndpoints.Address(i.Barcode, i.Product.ImageUrl, db.ProductPhotos.Any(c => c.Barcode == i.Barcode && c.SourceUrl == i.Product.ImageUrl)),
                i.Quantity))
            .ToListAsync());
    }

    /// <param name="clubs">Ids of the chains whose club the shopper belongs to.</param>
    private static async Task<IResult> CompareAsync(string id, string[]? clubs, ZolKanDb db)
    {
        if (!await db.Baskets.AnyAsync(b => b.Id == id)) return Results.NotFound();
        var lines = await db.BasketItems.Where(i => i.BasketId == id).Select(i => new BasketLine(i.Barcode, i.Quantity)).ToListAsync();
        if (lines.Count == 0) return Results.Ok(Array.Empty<ComparisonDto>());

        // shortcut: a closed store keeps its last prices and stays ranked, hide by age once one closes
        var stores = await db.Stores.Where(s => s.PricesAsOf != null)
            .Select(s => new StoreDto(s.Id, s.ChainId, s.Chain.Name, s.Chain.ClubName, s.Name, s.Address, s.PricesAsOf, s.PromosAsOf)).ToDictionaryAsync(s => s.Id);
        var barcodes = lines.Select(l => l.Barcode).ToList();
        var prices = await db.Prices.Where(p => barcodes.Contains(p.Barcode))
            .Select(p => new StorePrice(p.StoreId, p.Barcode, p.Amount)).ToListAsync();

        var now = DateTimeOffset.UtcNow;
        var clubStores = stores.Values.Where(s => clubs?.Contains(s.ChainId) == true).Select(s => s.Id).ToList();
        var promos = (await db.PromotionItems
                .Where(i => barcodes.Contains(i.Barcode) && i.Promotion.StartsAt <= now && i.Promotion.EndsAt > now
                    && (!i.Promotion.ClubOnly || clubStores.Contains(i.Promotion.StoreId)))
                .Select(i => new { i.Promotion, i.Barcode }).AsNoTracking().ToListAsync())
            .GroupBy(i => i.Promotion.Id, (id, items) => (items.First().Promotion, Barcodes: items.Select(i => i.Barcode).ToList()))
            .Select(g => new StorePromo(g.Promotion.StoreId, g.Promotion.Id, g.Promotion.Description, g.Promotion.Quantity,
                g.Promotion.Amount, g.Promotion.MaxUses, g.Barcodes, g.Promotion.ClubOnly));

        var byStore = prices.ToLookup(p => p.StoreId);
        return Results.Ok(BasketComparer.Compare(lines, stores.Keys, prices, promos)
            .Select(t => new ComparisonDto(stores[t.StoreId], t.Rank, t.Total, t.Missing,
                byStore[t.StoreId].ToDictionary(p => p.Barcode, p => p.Amount), t.Promos)));
    }

    private static async Task<IResult> PutItemAsync(string id, string barcode, QuantityDto body,
        [FromHeader(Name = "X-Edit-Token")] string? token, ZolKanDb db)
    {
        if (body.Quantity is < 1 or > MaxQuantity) return Invalid("quantity", $"Use a quantity from 1 to {MaxQuantity}.");
        if (await RefuseEditAsync(db, id, token) is { } refusal) return refusal;
        if (!await db.Products.AnyAsync(p => p.Barcode == barcode)) return Results.NotFound();

        var others = await db.BasketItems.CountAsync(i => i.BasketId == id && i.Barcode != barcode);
        if (others >= MaxItems) return Invalid("items", $"A basket holds up to {MaxItems} products.");

        // One statement, so two people adding the same product at once cannot collide.
        await db.Database.ExecuteSqlAsync($"""
            insert into basket_items (basket_id, barcode, quantity) values ({id}, {barcode}, {body.Quantity})
            on conflict (basket_id, barcode) do update set quantity = excluded.quantity
            """);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteItemAsync(string id, string barcode,
        [FromHeader(Name = "X-Edit-Token")] string? token, ZolKanDb db)
    {
        if (await RefuseEditAsync(db, id, token) is { } refusal) return refusal;
        await db.BasketItems.Where(i => i.BasketId == id && i.Barcode == barcode).ExecuteDeleteAsync();
        return Results.NoContent();
    }

    private static async Task<IResult?> RefuseEditAsync(ZolKanDb db, string id, string? token)
    {
        var hash = await db.Baskets.Where(b => b.Id == id).Select(b => b.EditTokenHash).SingleOrDefaultAsync();
        if (hash is null) return Results.NotFound();
        return CryptographicOperations.FixedTimeEquals(hash, Hash(token ?? "")) ? null : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static string RandomToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
