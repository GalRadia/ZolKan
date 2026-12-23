using Microsoft.EntityFrameworkCore;
using ZolKan.Core;

namespace ZolKan.Api;

/// <param name="ClubName">What gives access to the chain's club prices, if anything does.</param>
public record StoreDto(int Id, string ChainId, string Chain, string? ClubName, string Name, string? Address, DateTimeOffset? PricesAsOf, DateTimeOffset? PromosAsOf);
public record ProductDto(string Barcode, string Name, string? Manufacturer, string? ImageUrl, int Chains, decimal MinPrice, decimal MaxPrice);

/// <param name="Corrected">The spelling searched as well, when what was typed found next to nothing.</param>
/// <param name="Narrow">Words worth adding when there are more matches than fit.</param>
public record SearchDto(IReadOnlyList<ProductDto> Products, string? Corrected, IReadOnlyList<string> Narrow);

public static class CatalogEndpoints
{
    public static void MapCatalog(this IEndpointRouteBuilder api)
    {
        api.MapGet("/health", async (ZolKanDb db) => await db.Database.CanConnectAsync() ? Results.Ok() : Results.StatusCode(503));

        api.MapGet("/stores", (ZolKanDb db) => db.Stores
            .OrderBy(s => s.Chain.Name).ThenBy(s => s.Name)
            .Select(s => new StoreDto(s.Id, s.ChainId, s.Chain.Name, s.Chain.ClubName, s.Name, s.Address, s.PricesAsOf, s.PromosAsOf))
            .ToListAsync());

        api.MapGet("/products", async (string? q, ZolKanDb db) =>
        {
            q = q?.Trim() ?? "";
            if (q.Length is < 2 or > 100)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["q"] = ["Search with 2 to 100 characters."] });
            return Results.Ok(await SearchAsync(db, q));
        });
    }

    private const int PageSize = 20;

    /// <summary>Units and filler, which would be poor suggestions for narrowing a search.</summary>
    private static readonly string[] Filler =
        ["גרם", "ליטר", "יחידות", "יחידה", "שומן", "של", "עם", "ללא", "נטול", "בטעם", "בתוספת", "מותכת", "מארז"];

    private static async Task<SearchDto> SearchAsync(ZolKanDb db, string q)
    {
        if (Barcode.Normalize(q) is { } barcode)
            return new(await Rows(db, db.Products.Where(p => p.Barcode == barcode)).ToListAsync(), null, []);

        q = await db.Database.SqlQuery<string>($"select search_text({q}) as \"Value\"").SingleAsync();
        if (q.Length == 0) return new([], null, []);

        var found = await MatchAsync(db, q);
        if (found.Count == PageSize) return new(found, null, await NarrowAsync(db, q));
        if (found.Count >= 3) return new(found, null, []);

        var corrected = await CorrectAsync(db, q);
        if (corrected == q) return new(found, null, []);
        var more = await MatchAsync(db, corrected);
        return more.Count == 0 ? new(found, null, []) : new([.. found.UnionBy(more, p => p.Barcode)], corrected, []);
    }

    private static Task<List<ProductDto>> MatchAsync(ZolKanDb db, string q)
    {
        var words = q.Split(' ').Select(Escape).ToArray();
        var matches = db.Products.AsQueryable();
        foreach (var word in words) matches = matches.Where(p => EF.Functions.Like(p.SearchText, "%" + word + "%", "\\"));

        // "Milk" should find milk before milk chocolate, and plain milk before a long specialty name.
        string phrase = Escape(q), first = words[0];
        return Rows(db, matches
            .OrderByDescending(p => EF.Functions.Like(p.SearchText + " ", phrase + " %", "\\"))
            .ThenByDescending(p => EF.Functions.Like(p.SearchText, first + "%", "\\"))
            .ThenByDescending(p => EF.Functions.Like(" " + p.SearchText + " ", "% " + phrase + " %", "\\"))
            .ThenByDescending(p => db.Prices.Where(x => x.Barcode == p.Barcode).Select(x => x.Store.ChainId).Distinct().Count())
            .ThenBy(p => p.Name.Length).ThenBy(p => p.Barcode)).ToListAsync();
    }

    /// <summary>
    /// Swaps a word the products hardly use for a common one spelled almost the same: שוקלד becomes שוקולד.
    /// shortcut: counts every word on each call, about 0.2 s; store the counts once the catalogue grows well past 30,000 products.
    /// </summary>
    private static async Task<string> CorrectAsync(ZolKanDb db, string q)
    {
        var words = q.Split(' ');
        return string.Join(' ', await db.Database.SqlQuery<string>($"""
            with vocabulary as (
                select w, count(*) n from (select unnest(string_to_array(search_text, ' ')) w from products) x
                where w ~ '^[א-תa-z]+$' and length(w) between 3 and 30 group by w)
            select coalesce((
                select v.w from vocabulary v
                where t.w ~ '^[א-תa-z]+$' and length(t.w) between 3 and 30
                and levenshtein_less_equal(v.w, t.w, 2) <= case when length(t.w) > 5 then 2 else 1 end
                and v.n >= 10 * greatest(1, (select n from vocabulary where w = t.w))
                order by levenshtein(v.w, t.w), left(v.w, 1) <> left(t.w, 1), v.n desc limit 1), t.w) as "Value"
            from unnest({words}) with ordinality t(w, position) order by position
            """).ToListAsync());
    }

    private static IQueryable<ProductDto> Rows(ZolKanDb db, IQueryable<Product> products) => products
        .Where(p => db.Prices.Any(x => x.Barcode == p.Barcode))
        .Take(PageSize)
        .Select(p => new ProductDto(p.Barcode, p.Name, p.Manufacturer,
            PhotoEndpoints.Address(p.Barcode, p.ImageUrl, db.ProductPhotos.Any(c => c.Barcode == p.Barcode && c.SourceUrl == p.ImageUrl)),
            db.Prices.Where(x => x.Barcode == p.Barcode).Select(x => x.Store.ChainId).Distinct().Count(),
            db.Prices.Where(x => x.Barcode == p.Barcode).Min(x => x.Amount),
            db.Prices.Where(x => x.Barcode == p.Barcode).Max(x => x.Amount)));

    /// <summary>The words that most often appear next to the search, such as "instant" and "Turkish" for coffee.</summary>
    private static Task<List<string>> NarrowAsync(ZolKanDb db, string q)
    {
        var words = q.Split(' ').Select(Escape).ToArray();
        var first = words[0] + " %";
        var all = words.Select(w => "%" + w + "%").ToArray();
        return db.Database.SqlQuery<string>($"""
            select w as "Value" from (
                select distinct p.barcode, w from products p, unnest(string_to_array(search_text(p.name), ' ')) w
                where p.search_text like {first} and p.search_text like all ({all})) x
            where w ~ '^[א-ת]+$' and length(w) > 2 and w <> all ({Filler}) and position(w in {q}) = 0
            group by w having count(*) > 1 order by count(*) desc, w limit 6
            """).ToListAsync();
    }

    // Quotes, underscores and backslashes are already gone after search_text.
    private static string Escape(string text) => text.Replace("%", "\\%");
}
