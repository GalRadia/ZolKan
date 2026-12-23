using Npgsql;
using NpgsqlTypes;
using ZolKan.Core;

namespace ZolKan.Importer;

public record City(string Name, string Code)
{
    /// <summary>6200 is the official statistics code. Yochananof leaves the code empty and only names the store.</summary>
    public static readonly City BatYam = new("בת ים", "6200");

    public bool Contains(FeedStore store) =>
        store.City == Code || store.City == Name || store.Name.Replace('-', ' ').Contains(Name);
}

public class PriceImporter(NpgsqlDataSource db, Action<string> log)
{
    private const int HistoryDays = 90;

    /// <summary>Imports every chain and returns how many files failed. A failure keeps that store's last good prices.</summary>
    public async Task<int> RunAsync(IEnumerable<IPriceSource> sources, City city, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        if (!(bool)(await Command(connection, "select pg_try_advisory_lock(734201)").ExecuteScalarAsync(ct))!)
            throw new InvalidOperationException("Another import is already running.");

        var failures = 0;
        foreach (var source in sources)
        {
            await Command(connection, """
                insert into chains (id, name, club_name) values ($1, $2, $3)
                on conflict (id) do update set name = excluded.name, club_name = excluded.club_name
                """, source.ChainId, source.ChainName, source.Club?.Name).ExecuteNonQueryAsync(ct);

            // If the store list is broken, the stores we already know can still be updated.
            failures += await TrackAsync(connection, source, null, run => ImportStoresAsync(connection, source, city, run, ct), ct);
            foreach (var (id, code) in await StoresAsync(connection, source.ChainId, ct))
            {
                failures += await TrackAsync(connection, source, id, run => ImportPricesAsync(connection, source, id, code, run, ct), ct);
                failures += await TrackAsync(connection, source, id, run => ImportPromosAsync(connection, source, id, code, run, ct), ct);
            }
        }
        await PruneAsync(connection, ct);
        return failures;
    }

    private async Task<int> TrackAsync(NpgsqlConnection connection, IPriceSource source, int? storeId, Func<ImportRun, Task> import, CancellationToken ct)
    {
        var run = new ImportRun { ChainId = source.ChainId, StoreId = storeId, StartedAt = DateTimeOffset.UtcNow };
        try
        {
            await import(run);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            run.Status = ImportStatus.Failed;
            run.Error = e.Message;
        }
        await Command(connection, """
            insert into import_runs (chain_id, store_id, file_name, started_at, finished_at, status, rows_read, rows_rejected, rows_changed, error)
            values ($1, $2, $3, $4, now(), $5, $6, $7, $8, $9)
            """, run.ChainId, run.StoreId, run.FileName, run.StartedAt, run.Status.ToString(), run.RowsRead, run.RowsRejected, run.RowsChanged, run.Error)
            .ExecuteNonQueryAsync(ct);
        log($"{source.ChainName} {(storeId is null ? "stores" : $"store #{storeId}")}: {run.Status}, read {run.RowsRead}, rejected {run.RowsRejected}, changed {run.RowsChanged} {run.FileName} {run.Error}");
        return run.Status == ImportStatus.Failed ? 1 : 0;
    }

    private static async Task ImportStoresAsync(NpgsqlConnection connection, IPriceSource source, City city, ImportRun run, CancellationToken ct)
    {
        var file = await source.FindStoresFileAsync(ct) ?? throw new InvalidDataException("The chain published no store list.");
        run.FileName = file.Name;
        var feed = await FetchAsync(source, file, FeedReader.ReadStores, ct);
        if (feed.ChainId != source.ChainId) throw new InvalidDataException($"The file belongs to chain {feed.ChainId}.");

        run.RowsRead = feed.Stores.Count;
        foreach (var store in feed.Stores.Where(city.Contains))
        {
            run.RowsChanged += await Command(connection, """
                insert into stores (chain_id, code, name, address, city) values ($1, $2, $3, $4, $5)
                on conflict (chain_id, code) do update set name = excluded.name, address = excluded.address, city = excluded.city
                where (stores.name, stores.address, stores.city) is distinct from (excluded.name, excluded.address, excluded.city)
                """, source.ChainId, store.Code, store.Name, store.Address, city.Name).ExecuteNonQueryAsync(ct);
        }
        run.Status = run.RowsChanged > 0 ? ImportStatus.Imported : ImportStatus.Unchanged;
    }

    private static async Task ImportPricesAsync(NpgsqlConnection connection, IPriceSource source, int storeId, string code, ImportRun run, CancellationToken ct)
    {
        var file = await source.FindPriceFileAsync(code, ct) ?? throw new InvalidDataException("The chain published no price file for this store.");
        run.FileName = file.Name;
        var asOf = await Command(connection, "select prices_as_of from stores where id = $1", storeId).ExecuteScalarAsync(ct);
        if (asOf is DateTime current && file.PublishedAt.UtcDateTime <= current)
        {
            run.Status = ImportStatus.Unchanged;
            return;
        }

        var feed = await FetchAsync(source, file, FeedReader.ReadPrices, ct);
        run.RowsRead = feed.RowsRead;
        run.RowsRejected = feed.Rejected;
        if (feed.ChainId != source.ChainId || feed.StoreCode != code)
            throw new InvalidDataException($"The file belongs to chain {feed.ChainId}, store {feed.StoreCode}.");

        await using var transaction = await connection.BeginTransactionAsync(ct);
        var known = (long)(await Command(connection, "select count(*) from prices where store_id = $1", storeId).ExecuteScalarAsync(ct))!;
        // A half-empty file is far more likely to be a broken export than a store dropping half its range.
        if (feed.Prices.Count == 0 || feed.Prices.Count < known / 2)
            throw new InvalidDataException($"Only {feed.Prices.Count} usable prices, against {known} before.");

        await StageAsync(connection, feed.Prices, ct);
        await Command(connection, """
            insert into products (barcode, name, manufacturer) select barcode, name, manufacturer from staging
            on conflict (barcode) do update set name = excluded.name, manufacturer = coalesce(excluded.manufacturer, products.manufacturer)
            where length(excluded.name) > length(products.name)
            """).ExecuteNonQueryAsync(ct);
        run.RowsChanged = await Command(connection, """
            with changed as (
                insert into prices (store_id, barcode, amount) select $1, barcode, amount from staging
                on conflict (store_id, barcode) do update set amount = excluded.amount where prices.amount <> excluded.amount
                returning barcode, amount)
            insert into price_changes (store_id, barcode, amount, changed_at) select $1, barcode, amount, $2 from changed
            """, storeId, file.PublishedAt).ExecuteNonQueryAsync(ct);
        await Command(connection, "delete from prices p where store_id = $1 and not exists (select from staging s where s.barcode = p.barcode)", storeId)
            .ExecuteNonQueryAsync(ct);
        await Command(connection, "update stores set prices_as_of = $2 where id = $1", storeId, file.PublishedAt).ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        run.Status = ImportStatus.Imported;
    }

    private static async Task ImportPromosAsync(NpgsqlConnection connection, IPriceSource source, int storeId, string code, ImportRun run, CancellationToken ct)
    {
        var file = await source.FindPromoFileAsync(code, ct) ?? throw new InvalidDataException("The chain published no promotion file for this store.");
        run.FileName = file.Name;
        var asOf = await Command(connection, "select promos_as_of from stores where id = $1", storeId).ExecuteScalarAsync(ct);
        if (asOf is DateTime current && file.PublishedAt.UtcDateTime <= current)
        {
            run.Status = ImportStatus.Unchanged;
            return;
        }

        var feed = await FetchAsync(source, file, path => FeedReader.ReadPromos(path, source.Club?.Id), ct);
        run.RowsRead = feed.RowsRead;
        if (feed.ChainId != source.ChainId || feed.StoreCode != code)
            throw new InvalidDataException($"The file belongs to chain {feed.ChainId}, store {feed.StoreCode}.");
        if (feed.RowsRead == 0) throw new InvalidDataException("The file holds no promotions.");

        await using var transaction = await connection.BeginTransactionAsync(ct);
        await Command(connection, """
            create temp table promo_staging (code text, description text, quantity int, amount numeric(10,2), max_uses int,
                starts_at timestamptz, ends_at timestamptz, club_only boolean, barcode text) on commit drop
            """).ExecuteNonQueryAsync(ct);
        await using (var copy = await connection.BeginBinaryImportAsync("copy promo_staging from stdin (format binary)", ct))
        {
            foreach (var item in feed.Items)
            {
                await copy.StartRowAsync(ct);
                await copy.WriteAsync(item.Code, ct);
                await copy.WriteAsync(item.Description, ct);
                await copy.WriteAsync(item.Quantity, ct);
                await copy.WriteAsync(item.Amount, NpgsqlDbType.Numeric, ct);
                if (item.MaxUses is { } uses) await copy.WriteAsync(uses, ct); else await copy.WriteNullAsync(ct);
                await copy.WriteAsync(item.StartsAt, NpgsqlDbType.TimestampTz, ct);
                await copy.WriteAsync(item.EndsAt, NpgsqlDbType.TimestampTz, ct);
                await copy.WriteAsync(item.ClubOnly, ct);
                await copy.WriteAsync(item.Barcode, ct);
            }
            await copy.CompleteAsync(ct);
        }
        // A "deal" at under a fifth of the shelf price is far more likely to be a typing error.
        await Command(connection, """
            delete from promo_staging s where max_uses = 0 or not exists (
                select from prices p where p.store_id = $1 and p.barcode = s.barcode
                and s.amount < p.amount * s.quantity and s.amount >= p.amount * s.quantity / 5)
            """, storeId).ExecuteNonQueryAsync(ct);
        await Command(connection, "delete from promotions where store_id = $1", storeId).ExecuteNonQueryAsync(ct);
        run.RowsChanged = await Command(connection, """
            insert into promotions (store_id, code, description, quantity, amount, max_uses, starts_at, ends_at, club_only)
            select distinct on (code, quantity, amount) $1, code, description, quantity, amount, max_uses, starts_at, ends_at, club_only
            from promo_staging order by code, quantity, amount, ends_at
            """, storeId).ExecuteNonQueryAsync(ct);
        await Command(connection, """
            insert into promotion_items (promotion_id, barcode) select distinct p.id, s.barcode
            from promo_staging s join promotions p on p.store_id = $1 and (p.code, p.quantity, p.amount) = (s.code, s.quantity, s.amount)
            """, storeId).ExecuteNonQueryAsync(ct);
        await Command(connection, "update stores set promos_as_of = $2 where id = $1", storeId, file.PublishedAt).ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        run.Status = ImportStatus.Imported;
    }

    private static async Task StageAsync(NpgsqlConnection connection, List<FeedPrice> prices, CancellationToken ct)
    {
        await Command(connection, "create temp table staging (barcode text primary key, name text, manufacturer text, amount numeric(10,2)) on commit drop")
            .ExecuteNonQueryAsync(ct);
        await using var copy = await connection.BeginBinaryImportAsync("copy staging from stdin (format binary)", ct);
        foreach (var price in prices)
        {
            await copy.StartRowAsync(ct);
            await copy.WriteAsync(price.Barcode, ct);
            await copy.WriteAsync(price.Name, ct);
            await copy.WriteAsync(price.Manufacturer, ct);
            await copy.WriteAsync(price.Amount, NpgsqlDbType.Numeric, ct);
        }
        await copy.CompleteAsync(ct);
    }

    private static async Task<T> FetchAsync<T>(IPriceSource source, RemoteFile file, Func<string, T> read, CancellationToken ct)
    {
        var path = Path.GetTempFileName();
        try
        {
            await source.DownloadAsync(file, path, ct);
            return read(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<List<(int Id, string Code)>> StoresAsync(NpgsqlConnection connection, string chainId, CancellationToken ct)
    {
        var stores = new List<(int, string)>();
        await using var reader = await Command(connection, "select id, code from stores where chain_id = $1 order by id", chainId).ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) stores.Add((reader.GetInt32(0), reader.GetString(1)));
        return stores;
    }

    /// <summary>Drops old history but keeps the newest change per item, so a steady price still has a starting point.</summary>
    private static async Task PruneAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        await Command(connection, """
            delete from price_changes c where changed_at < now() - make_interval(days => $1)
            and exists (select from price_changes n where n.store_id = c.store_id and n.barcode = c.barcode and n.changed_at > c.changed_at)
            """, HistoryDays).ExecuteNonQueryAsync(ct);
        await Command(connection, "delete from import_runs where started_at < now() - make_interval(days => $1)", HistoryDays).ExecuteNonQueryAsync(ct);
        // Without this Postgres ignores the search index after a bulk load: 37 ms a search instead of under 1 ms.
        await Command(connection, "vacuum analyze products").ExecuteNonQueryAsync(ct);
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, params object?[] values)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var value in values) command.Parameters.Add(new NpgsqlParameter { Value = value ?? DBNull.Value });
        return command;
    }
}
