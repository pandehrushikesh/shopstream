using Npgsql;

namespace ShopStream.Spike.HotStock;

/// <summary>
/// Tables shared by all four strategies. "reservation" is the ledger: one row per granted reservation.
/// Correctness for every strategy is judged from it: reserved units must never exceed the starting stock,
/// and reserved units plus remaining units must equal the starting stock.
/// </summary>
public static class Schema
{
    private const string Sql = """
        CREATE TABLE IF NOT EXISTS stock (product_id uuid PRIMARY KEY, initial integer NOT NULL, available integer NOT NULL);
        CREATE TABLE IF NOT EXISTS stock_bucket (product_id uuid NOT NULL, bucket integer NOT NULL, available integer NOT NULL, PRIMARY KEY (product_id, bucket));
        CREATE TABLE IF NOT EXISTS reservation (id uuid PRIMARY KEY, product_id uuid NOT NULL, qty integer NOT NULL, created timestamptz NOT NULL DEFAULT now());
        CREATE INDEX IF NOT EXISTS ix_reservation_product ON reservation (product_id);
        """;

    public static async Task CreateAsync(NpgsqlDataSource ds)
    {
        await using var c = await ds.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(Sql, c);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<int> ReservedUnitsAsync(NpgsqlDataSource ds, Guid product)
    {
        await using var c = await ds.OpenConnectionAsync();
        await using var cmd = c.Cmd(null, "SELECT coalesce(sum(qty), 0) FROM reservation WHERE product_id = @p", ("p", product));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    internal static NpgsqlCommand Cmd(this NpgsqlConnection c, NpgsqlTransaction? tx, string sql, params (string Name, object Value)[] args)
    {
        var cmd = new NpgsqlCommand(sql, c, tx);
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }
}
