using Npgsql;

namespace ShopStream.Spike.HotStock;

/// <summary>
/// B. Stock split into N bucket rows. A reservation starts at a random bucket and moves on to the next one if that bucket
/// cannot cover it, so a unit is never reported sold out while another bucket still holds it (for one unit per reservation).
/// Contention is spread over N rows. Cost: more rows to read for the total, and a reservation of several units could be
/// refused while the units are spread thinly across buckets (stranding).
/// </summary>
public sealed class BucketStrategy(NpgsqlDataSource ds, int buckets = 8) : IStockStrategy
{
    public string Name => $"B {buckets} buckets";

    public async Task SeedAsync(Guid product, int units)
    {
        await using var c = await ds.OpenConnectionAsync();
        for (var b = 0; b < buckets; b++)
        {
            var share = units / buckets + (b < units % buckets ? 1 : 0);
            await using var cmd = c.Cmd(null, "INSERT INTO stock_bucket (product_id, bucket, available) VALUES (@p, @b, @a)", ("p", product), ("b", b), ("a", share));
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task<bool> ReserveAsync(Guid product, Guid reservationId, int qty, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);

        var start = Random.Shared.Next(buckets);
        for (var i = 0; i < buckets; i++)
        {
            var bucket = (start + i) % buckets;
            await using var update = c.Cmd(tx, "UPDATE stock_bucket SET available = available - @q WHERE product_id = @p AND bucket = @b AND available >= @q",
                ("p", product), ("b", bucket), ("q", qty));
            if (await update.ExecuteNonQueryAsync(ct) == 0) continue;

            await using var insert = c.Cmd(tx, "INSERT INTO reservation (id, product_id, qty) VALUES (@id, @p, @q)", ("id", reservationId), ("p", product), ("q", qty));
            await insert.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }

        await tx.RollbackAsync(ct);
        return false;
    }

    public async Task<int> RemainingAsync(Guid product)
    {
        await using var c = await ds.OpenConnectionAsync();
        await using var cmd = c.Cmd(null, "SELECT coalesce(sum(available), 0) FROM stock_bucket WHERE product_id = @p", ("p", product));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
