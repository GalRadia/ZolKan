using Microsoft.EntityFrameworkCore;
using Npgsql;
using ZolKan.Core;

namespace ZolKan.Tests;

/// <summary>A throwaway database per test class. Needs `docker compose up -d`, or TEST_DB pointing at another server.</summary>
public class TestDatabase : IAsyncLifetime
{
    private static readonly string Server = Environment.GetEnvironmentVariable("TEST_DB")
        ?? "Host=127.0.0.1;Port=5434;Username=zolkan;Password=zolkan_dev_password";

    public string ConnectionString { get; } =
        new NpgsqlConnectionStringBuilder(Server) { Database = $"zolkan_test_{Guid.NewGuid():N}" }.ConnectionString;

    public ZolKanDb Open() => new(new DbContextOptionsBuilder<ZolKanDb>()
        .UseNpgsql(ConnectionString, o => o.MigrationsAssembly("ZolKan.Api")).Options);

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
