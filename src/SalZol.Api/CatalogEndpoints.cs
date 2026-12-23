using Microsoft.EntityFrameworkCore;
using SalZol.Core;

namespace SalZol.Api;

public record StoreDto(int Id, string Chain, string Name, string? Address, DateTimeOffset? PricesAsOf);
public record ProductDto(string Barcode, string Name, string? Manufacturer, int Chains, decimal MinPrice, decimal MaxPrice);

public static class CatalogEndpoints
{
    public static void MapCatalog(this IEndpointRouteBuilder api)
    {
        api.MapGet("/health", async (SalZolDb db) => await db.Database.CanConnectAsync() ? Results.Ok() : Results.StatusCode(503));

        api.MapGet("/stores", (SalZolDb db) => db.Stores
            .OrderBy(s => s.Chain.Name).ThenBy(s => s.Name)
            .Select(s => new StoreDto(s.Id, s.Chain.Name, s.Name, s.Address, s.PricesAsOf))
            .ToListAsync());

        api.MapGet("/products", async (string? q, SalZolDb db) =>
        {
            q = q?.Trim() ?? "";
            if (q.Length is < 2 or > 100)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["q"] = ["Search with 2 to 100 characters."] });
            return Results.Ok(await SearchAsync(db, q));
        });
    }

    private static Task<List<ProductDto>> SearchAsync(SalZolDb db, string q)
    {
        var products = db.Products.AsQueryable();
        if (Barcode.Normalize(q) is { } barcode)
            products = products.Where(p => p.Barcode == barcode);
        else
            foreach (var word in q.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                products = products.Where(p => EF.Functions.ILike(p.Name, "%" + Escape(word) + "%", "\\"));

        var starts = Escape(q.Split(' ')[0]) + "%";
        return products
            .Select(p => new
            {
                Product = p,
                Chains = db.Prices.Where(x => x.Barcode == p.Barcode).Select(x => x.Store.ChainId).Distinct().Count(),
                Min = db.Prices.Where(x => x.Barcode == p.Barcode).Min(x => (decimal?)x.Amount),
                Max = db.Prices.Where(x => x.Barcode == p.Barcode).Max(x => (decimal?)x.Amount),
            })
            .Where(x => x.Min != null)
            // Names that begin with the first word come first: "milk" should find milk before milk chocolate.
            .OrderByDescending(x => EF.Functions.ILike(x.Product.Name, starts, "\\"))
            .ThenByDescending(x => x.Chains)
            .ThenBy(x => x.Product.Name).ThenBy(x => x.Product.Barcode)
            .Take(20)
            .Select(x => new ProductDto(x.Product.Barcode, x.Product.Name, x.Product.Manufacturer, x.Chains, x.Min!.Value, x.Max!.Value))
            .ToListAsync();
    }

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
