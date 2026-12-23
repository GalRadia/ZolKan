using Microsoft.EntityFrameworkCore;
using Npgsql;
using SalZol.Core;

namespace SalZol.Tests;

/// <summary>A throwaway database per test class. Needs `docker compose up -d`, or TEST_DB pointing at another server.</summary>
public class TestDatabase : IAsyncLifetime
{
    private static readonly string Server = Environment.GetEnvironmentVariable("TEST_DB")
        ?? "Host=127.0.0.1;Port=5434;Username=salzol;Password=salzol_dev_password";

    public string ConnectionString { get; } =
        new NpgsqlConnectionStringBuilder(Server) { Database = $"salzol_test_{Guid.NewGuid():N}" }.ConnectionString;

    public SalZolDb Open() => new(new DbContextOptionsBuilder<SalZolDb>()
        .UseNpgsql(ConnectionString, o => o.MigrationsAssembly("SalZol.Api")).Options);

    public async Task InitializeAsync()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = Open();
        await db.Database.EnsureDeletedAsync();
    }
}
