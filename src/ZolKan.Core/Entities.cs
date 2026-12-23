namespace ZolKan.Core;

public class Chain
{
    public required string Id { get; set; }
    public required string Name { get; set; }
}

public class Store
{
    public int Id { get; set; }
    public required string ChainId { get; set; }
    public Chain Chain { get; set; } = null!;
    /// <summary>The chain's own store number, without leading zeros: feeds disagree on padding.</summary>
    public required string Code { get; set; }
    public required string Name { get; set; }
    public string? Address { get; set; }
    public required string City { get; set; }
    public DateTimeOffset? PricesAsOf { get; set; }
}

public class Product
{
    /// <summary>13 digits, zero-padded. See <see cref="Core.Barcode"/>.</summary>
    public required string Barcode { get; set; }
    public required string Name { get; set; }
    public string? Manufacturer { get; set; }
}

public class Price
{
    public int StoreId { get; set; }
    public Store Store { get; set; } = null!;
    public required string Barcode { get; set; }
    public decimal Amount { get; set; }
}

public class PriceChange
{
    public long Id { get; set; }
    public int StoreId { get; set; }
    public required string Barcode { get; set; }
    public decimal Amount { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
}

public enum ImportStatus { Imported, Unchanged, Failed }

public class ImportRun
{
    public long Id { get; set; }
    public required string ChainId { get; set; }
    public int? StoreId { get; set; }
    public string? FileName { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public ImportStatus Status { get; set; }
    public int RowsRead { get; set; }
    public int RowsRejected { get; set; }
    public int RowsChanged { get; set; }
    public string? Error { get; set; }
}

public class Basket
{
    /// <summary>Random and unguessable: anyone holding it can read the basket.</summary>
    public required string Id { get; set; }
    /// <summary>SHA-256 of the edit token, so a leaked database does not hand out edit access.</summary>
    public required byte[] EditTokenHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<BasketItem> Items { get; set; } = [];
}

public class BasketItem
{
    public required string BasketId { get; set; }
    public required string Barcode { get; set; }
    public Product Product { get; set; } = null!;
    public int Quantity { get; set; }
}
