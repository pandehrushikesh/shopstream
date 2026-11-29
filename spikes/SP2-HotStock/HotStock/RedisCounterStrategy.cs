using Npgsql;
using StackExchange.Redis;

namespace ShopStream.Spike.HotStock;

/// <summary>
/// C. A Redis counter decides, PostgreSQL records. The counter is decremented by one Lua script (atomic, no row lock).
/// The ledger row is written afterwards. If the ledger write fails the counter is given back.
/// If the counter is lost it is rebuilt from the ledger: initial minus reserved. A reservation that was granted by Redis but
/// not yet written to the ledger at that moment is invisible to the rebuild, so a loss can oversell by at most the number
/// of reservations in flight. That is the weakness this spike measures.
/// </summary>
public sealed class RedisCounterStrategy(NpgsqlDataSource ds, IConnectionMultiplexer redis) : IStockStrategy
{
    // -1 means "no counter yet" (never initialised, or lost).
    private const string DecrementLua = """
        local v = redis.call('GET', KEYS[1])
        if not v then return -1 end
        if tonumber(v) >= tonumber(ARGV[1]) then
          redis.call('DECRBY', KEYS[1], ARGV[1])
          return 1
        end
        return 0
        """;

    public string Name => "C Redis counter";

    private static string Key(Guid product) => $"stock:{product:N}";

    public async Task SeedAsync(Guid product, int units)
    {
        await using (var c = await ds.OpenConnectionAsync())
        await using (var cmd = c.Cmd(null, "INSERT INTO stock (product_id, initial, available) VALUES (@p, @u, @u)", ("p", product), ("u", units)))
            await cmd.ExecuteNonQueryAsync();
        await redis.GetDatabase().StringSetAsync(Key(product), units);
    }

    public async Task<bool> ReserveAsync(Guid product, Guid reservationId, int qty, CancellationToken ct)
    {
        var db = redis.GetDatabase();
        var key = Key(product);

        var result = (int)await db.ScriptEvaluateAsync(DecrementLua, [(RedisKey)key], [(RedisValue)qty]);
        if (result == -1)
        {
            await RebuildCounterAsync(product, ct);
            result = (int)await db.ScriptEvaluateAsync(DecrementLua, [(RedisKey)key], [(RedisValue)qty]);
        }
        if (result != 1) return false;

        try
        {
            await using var c = await ds.OpenConnectionAsync(ct);
            await using var insert = c.Cmd(null, "INSERT INTO reservation (id, product_id, qty) VALUES (@id, @p, @q)", ("id", reservationId), ("p", product), ("q", qty));
            await insert.ExecuteNonQueryAsync(ct);
        }
        catch
        {
            await db.StringIncrementAsync(key, qty);
            throw;
        }
        return true;
    }

    /// <summary>Counter = initial stock minus everything in the ledger. SETNX so concurrent rebuilds do not overwrite each other.</summary>
    private async Task RebuildCounterAsync(Guid product, CancellationToken ct)
    {
        await using var c = await ds.OpenConnectionAsync(ct);
        await using var cmd = c.Cmd(null,
            "SELECT s.initial - coalesce((SELECT sum(r.qty) FROM reservation r WHERE r.product_id = s.product_id), 0) FROM stock s WHERE s.product_id = @p",
            ("p", product));
        var left = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        await redis.GetDatabase().StringSetAsync(Key(product), Math.Max(0, left), when: When.NotExists);
    }

    public async Task<int> RemainingAsync(Guid product)
    {
        var v = await redis.GetDatabase().StringGetAsync(Key(product));
        return v.HasValue ? (int)v : -1;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
