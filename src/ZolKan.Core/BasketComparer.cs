namespace ZolKan.Core;

public record BasketLine(string Barcode, int Quantity);
public record StorePrice(int StoreId, string Barcode, decimal Amount);
public record StoreTotal(int StoreId, int Rank, decimal Total, IReadOnlyList<string> Missing);

public static class BasketComparer
{
    /// <summary>
    /// Orders stores by fewest missing items, then by total. A store missing half the list would
    /// otherwise look cheapest. Stores that tie on both share a rank.
    /// </summary>
    public static IReadOnlyList<StoreTotal> Compare(
        IReadOnlyCollection<BasketLine> basket, IEnumerable<int> storeIds, IEnumerable<StorePrice> prices)
    {
        var amounts = prices.ToDictionary(p => (p.StoreId, p.Barcode), p => p.Amount);
        var totals = storeIds.Select(id =>
        {
            var missing = basket.Where(l => !amounts.ContainsKey((id, l.Barcode))).Select(l => l.Barcode).ToList();
            var total = basket.Sum(l => amounts.GetValueOrDefault((id, l.Barcode)) * l.Quantity);
            return new StoreTotal(id, 0, total, missing);
        }).ToList();

        return totals
            .Select(t => t with
            {
                Rank = 1 + totals.Count(o =>
                    o.Missing.Count < t.Missing.Count || (o.Missing.Count == t.Missing.Count && o.Total < t.Total)),
            })
            .OrderBy(t => t.Rank).ThenBy(t => t.StoreId)
            .ToList();
    }
}
