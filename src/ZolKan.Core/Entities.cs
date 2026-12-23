namespace ZolKan.Core;

public class Chain
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    /// <summary>What a shopper needs to get the chain's club prices, or null when no club is open to the public.</summary>
    public string? ClubName { get; set; }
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
    public DateTimeOffset? PromosAsOf { get; set; }
}

public class Product
{
    /// <summary>13 digits, zero-padded. See <see cref="Core.Barcode"/>.</summary>
    public required string Barcode { get; set; }
    public required string Name { get; set; }
    public string? Manufacturer { get; set; }
    /// <summary>Filled in by the database: name and manufacturer without quotes or punctuation, so קוטג' finds קוטג.</summary>
    public string SearchText { get; private set; } = null!;
    /// <summary>A photo hosted by Open Food Facts or one of its sister sites.</summary>
    public string? ImageUrl { get; set; }
}

/// <summary>Our copy of a product photo. The original site can take many seconds to answer.</summary>
public class ProductPhoto
{
    public required string Barcode { get; set; }
    /// <summary>The <see cref="Product.ImageUrl"/> it was copied from. When they differ, the copy is out of date.</summary>
    public required string SourceUrl { get; set; }
    public required byte[] Jpeg { get; set; }
}

public class Price
{
    public int StoreId { get; set; }
    public Store Store { get; set; } = null!;
    public required string Barcode { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>"Buy Quantity of these items, in any mix, for Amount", at one store.</summary>
public class Promotion
{
    public long Id { get; set; }
    public int StoreId { get; set; }
    /// <summary>The chain's own number. One number can hold several deals.</summary>
    public required string Code { get; set; }
    public required string Description { get; set; }
    public int Quantity { get; set; }
    public decimal Amount { get; set; }
    /// <summary>How many times one purchase can use it. Null means no limit.</summary>
    public int? MaxUses { get; set; }
    /// <summary>Only for shoppers who hold the chain's <see cref="Chain.ClubName"/>.</summary>
    public bool ClubOnly { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
}

public class PromotionItem
{
    public long PromotionId { get; set; }
    public Promotion Promotion { get; set; } = null!;
    public required string Barcode { get; set; }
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
