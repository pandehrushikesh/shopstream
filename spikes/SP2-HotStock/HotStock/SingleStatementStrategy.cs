using Npgsql;

namespace ShopStream.Spike.HotStock;

/// <summary>
/// A2. Same idea as A (one stock row, atomic conditional update, ledger row), but the update and the ledger insert are one SQL
/// statement. The row lock is held for one server-side statement instead of across three client round trips
/// (update, insert, commit). Added after the first SP-2 run, which showed A capping at about 200/s with sync commit on or off.
/// </summary>
public sealed class SingleStatementStrategy(NpgsqlDataSource ds) : IStockStrategy
{
    private const string Sql = """
        WITH u AS (
          UPDATE stock SET available = available - @q
          WHERE product_id = @p AND available >= @q
          RETURNING product_id)
        INSERT INTO reservation (id, product_id, qty)
        SELECT @id, product_id, @q FROM u
        """;

    public string Name => "A2 single statement";

    public async Task SeedAsync(Guid product, int units)
    {
        await using var c = await ds.OpenConnectionAsync();
        await using var cmd = c.Cmd(null, "INSERT INTO stock (product_id, initial, available) VALUES (@p, @u, @u)", ("p", product), ("u", units));
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<bool> ReserveAsync(Guid product, Guid reservationId, int qty, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = c.Cmd(null, Sql, ("p", product), ("id", reservationId), ("q", qty));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<int> RemainingAsync(Guid product)
    {
        await using var c = await ds.OpenConnectionAsync();
        await using var cmd = c.Cmd(null, "SELECT available FROM stock WHERE product_id = @p", ("p", product));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
