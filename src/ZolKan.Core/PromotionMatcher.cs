namespace ZolKan.Core;

public record PricedLine(string Barcode, int Quantity, decimal Price);
public record StorePromo(int StoreId, long Id, string Description, int Quantity, decimal Amount, int? MaxUses, IReadOnlyList<string> Barcodes, bool ClubOnly = false);
public record AppliedPromo(string Description, int Quantity, decimal Amount, int Times, decimal Saving, bool ClubOnly);

public static class PromotionMatcher
{
    /// <summary>
    /// Spends the basket on the store's promotions. Each unit counts towards one promotion only.
    /// shortcut: takes the best saving per unit first, which can miss a better mix when promotions overlap;
    /// try every combination if that ever shows up in a real basket.
    /// </summary>
    public static IReadOnlyList<AppliedPromo> Apply(IReadOnlyCollection<PricedLine> lines, IReadOnlyCollection<StorePromo> promos)
    {
        var price = lines.ToDictionary(l => l.Barcode, l => l.Price);
        var left = lines.ToDictionary(l => l.Barcode, l => l.Quantity);
        var uses = promos.ToDictionary(p => p.Id, p => p.MaxUses ?? int.MaxValue);
        var applied = new Dictionary<long, AppliedPromo>();

        while (promos.Where(p => uses[p.Id] > 0).Select(p => Fill(p, price, left)).OfType<Bundle>().Where(b => b.Saving > 0)
                   .MaxBy(b => b.Saving / b.Promo.Quantity) is { } best)
        {
            var promo = best.Promo;
            // Bundles of a single product repeat identically, so take them all at once.
            var times = best.Units.Count == 1 ? Math.Min(uses[promo.Id], left[best.Units[0].Barcode] / promo.Quantity) : 1;
            foreach (var (barcode, count) in best.Units) left[barcode] -= count * times;
            uses[promo.Id] -= times;

            var before = applied.GetValueOrDefault(promo.Id);
            applied[promo.Id] = new(promo.Description, promo.Quantity, promo.Amount,
                (before?.Times ?? 0) + times, (before?.Saving ?? 0) + best.Saving * times, promo.ClubOnly);
        }
        return [.. applied.Values];
    }

    private record Bundle(StorePromo Promo, List<(string Barcode, int Count)> Units, decimal Saving);

    /// <summary>One use of the promotion, filled with the dearest units left, or null when too few are left.</summary>
    private static Bundle? Fill(StorePromo promo, Dictionary<string, decimal> price, Dictionary<string, int> left)
    {
        var needed = promo.Quantity;
        var units = new List<(string, int)>();
        var worth = 0m;
        foreach (var barcode in promo.Barcodes.Where(b => left.GetValueOrDefault(b) > 0).OrderByDescending(b => price[b]))
        {
            var count = Math.Min(needed, left[barcode]);
            units.Add((barcode, count));
            worth += count * price[barcode];
            needed -= count;
            if (needed == 0) return new(promo, units, worth - promo.Amount);
        }
        return null;
    }
}
