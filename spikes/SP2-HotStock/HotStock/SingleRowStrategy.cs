using Npgsql;

namespace ShopStream.Spike.HotStock;

/// <summary>
/// A. One stock row, one atomic conditional UPDATE, ledger insert in the same transaction.
/// Correct by construction. Every reservation of one product queues on the same row lock.
/// </summary>
public sealed class SingleRowStrategy(NpgsqlDataSource ds) : IStockStrategy
{
    public string Name => "A single row";

    public async Task SeedAsync(Guid product, int units)
    {
        await using var c = await ds.OpenConnectionAsync();
        await using var cmd = c.Cmd(null, "INSERT INTO stock (product_id, initial, available) VALUES (@p, @u, @u)", ("p", product), ("u", units));
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<bool> ReserveAsync(Guid product, Guid reservationId, int qty, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);

        await using (var update = c.Cmd(tx, "UPDATE stock SET available = available - @q WHERE product_id = @p AND available >= @q", ("p", product), ("q", qty)))
        {
            if (await update.ExecuteNonQueryAsync(ct) == 0)
            {
                await tx.RollbackAsync(ct);
                return false;
            }
        }

        await using (var insert = c.Cmd(tx, "INSERT INTO reservation (id, product_id, qty) VALUES (@id, @p, @q)", ("id", reservationId), ("p", product), ("q", qty)))
            await insert.ExecuteNonQueryAsync(ct);

        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<int> RemainingAsync(Guid product)
    {
        await using var c = await ds.OpenConnectionAsync();
        await using var cmd = c.Cmd(null, "SELECT available FROM stock WHERE product_id = @p", ("p", product));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
