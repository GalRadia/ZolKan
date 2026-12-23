using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace ZolKan.Core;

public class ZolKanDb(DbContextOptions<ZolKanDb> options) : DbContext(options)
{
    public DbSet<Chain> Chains => Set<Chain>();
    public DbSet<Store> Stores => Set<Store>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Price> Prices => Set<Price>();
    public DbSet<PriceChange> PriceChanges => Set<PriceChange>();
    public DbSet<ImportRun> ImportRuns => Set<ImportRun>();
    public DbSet<Basket> Baskets => Set<Basket>();
    public DbSet<BasketItem> BasketItems => Set<BasketItem>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasPostgresExtension("pg_trgm");

        model.Entity<Store>().HasIndex(s => new { s.ChainId, s.Code }).IsUnique();

        model.Entity<Product>(e =>
        {
            e.HasKey(p => p.Barcode);
            e.HasIndex(p => p.Name).HasMethod("gin").HasOperators("gin_trgm_ops");
        });

        model.Entity<Price>(e =>
        {
            e.HasKey(p => new { p.StoreId, p.Barcode });
            e.HasIndex(p => p.Barcode);
            e.HasOne<Product>().WithMany().HasForeignKey(p => p.Barcode);
            e.Property(p => p.Amount).HasPrecision(10, 2);
        });

        model.Entity<PriceChange>(e =>
        {
            e.HasIndex(p => new { p.StoreId, p.Barcode, p.ChangedAt });
            e.HasOne<Store>().WithMany().HasForeignKey(p => p.StoreId);
            e.HasOne<Product>().WithMany().HasForeignKey(p => p.Barcode);
            e.Property(p => p.Amount).HasPrecision(10, 2);
        });

        model.Entity<ImportRun>().Property(r => r.Status).HasConversion<string>();

        model.Entity<BasketItem>(e =>
        {
            e.HasKey(i => new { i.BasketId, i.Barcode });
            e.HasOne(i => i.Product).WithMany().HasForeignKey(i => i.Barcode);
        });

        // The importer writes raw SQL, where unquoted snake_case is far easier to live with.
        foreach (var entity in model.Model.GetEntityTypes())
        {
            entity.SetTableName(SnakeCase(entity.GetTableName()!));
            foreach (var property in entity.GetProperties()) property.SetColumnName(SnakeCase(property.Name));
        }
    }

    private static string SnakeCase(string name) =>
        Regex.Replace(name, "(?<=[a-z0-9])([A-Z])", "_$1").ToLowerInvariant();
}
