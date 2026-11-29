using System.Collections.Concurrent;
using System.Threading.Channels;
using Npgsql;

namespace ShopStream.Spike.HotStock;

/// <summary>
/// D. One writer per product. Requests go into a queue, one loop decides them against an in-memory counter, and the loop writes
/// a whole batch in one transaction (one multi-row ledger insert and one stock update). No row contention, strict order.
/// In production the queue would be a RabbitMQ queue with one consumer per product (consistent-hash routing); here it is an
/// in-process channel, so this measures the batching idea, not the broker. Cost: exactly one active writer per product, and
/// a crash loses nothing that was not acknowledged (the counter is reloaded from the database).
/// </summary>
public sealed class SingleWriterStrategy(NpgsqlDataSource ds, int maxBatch = 256) : IStockStrategy
{
    private readonly ConcurrentDictionary<Guid, Writer> _writers = new();

    public string Name => "D single writer";

    public async Task SeedAsync(Guid product, int units)
    {
        await using var c = await ds.OpenConnectionAsync();
        await using var cmd = c.Cmd(null, "INSERT INTO stock (product_id, initial, available) VALUES (@p, @u, @u)", ("p", product), ("u", units));
        await cmd.ExecuteNonQueryAsync();
    }

    public Task<bool> ReserveAsync(Guid product, Guid reservationId, int qty, CancellationToken ct) =>
        _writers.GetOrAdd(product, p => new Writer(ds, p, maxBatch)).EnqueueAsync(reservationId, qty, ct);

    public async Task<int> RemainingAsync(Guid product)
    {
        await using var c = await ds.OpenConnectionAsync();
        await using var cmd = c.Cmd(null, "SELECT available FROM stock WHERE product_id = @p", ("p", product));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var w in _writers.Values) await w.StopAsync();
    }

    private sealed record Request(Guid Id, int Qty, TaskCompletionSource<bool> Done);

    private sealed class Writer
    {
        private readonly NpgsqlDataSource _ds;
        private readonly Guid _product;
        private readonly int _maxBatch;
        private readonly Channel<Request> _queue = Channel.CreateBounded<Request>(new BoundedChannelOptions(20_000) { SingleReader = true });
        private readonly Task _loop;
        private int _counter = -1; // -1: load from the database before the next batch

        public Writer(NpgsqlDataSource ds, Guid product, int maxBatch)
        {
            _ds = ds;
            _product = product;
            _maxBatch = maxBatch;
            _loop = Task.Run(RunAsync);
        }

        public async Task<bool> EnqueueAsync(Guid id, int qty, CancellationToken ct)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _queue.Writer.WriteAsync(new Request(id, qty, done), ct);
            return await done.Task.WaitAsync(ct);
        }

        public async Task StopAsync()
        {
            _queue.Writer.TryComplete();
            await _loop;
        }

        private async Task RunAsync()
        {
            var batch = new List<Request>(_maxBatch);
            while (await _queue.Reader.WaitToReadAsync())
            {
                batch.Clear();
                while (batch.Count < _maxBatch && _queue.Reader.TryRead(out var r)) batch.Add(r);
                try
                {
                    await ProcessAsync(batch);
                }
                catch (Exception ex)
                {
                    _counter = -1;
                    foreach (var r in batch) r.Done.TrySetException(ex);
                }
            }
        }

        private async Task ProcessAsync(List<Request> batch)
        {
            await using var c = await _ds.OpenConnectionAsync();

            if (_counter < 0)
            {
                await using var load = c.Cmd(null, "SELECT available FROM stock WHERE product_id = @p", ("p", _product));
                _counter = Convert.ToInt32(await load.ExecuteScalarAsync());
            }

            var left = _counter;
            var granted = new List<Request>(batch.Count);
            foreach (var r in batch)
            {
                if (left < r.Qty) continue;
                left -= r.Qty;
                granted.Add(r);
            }

            if (granted.Count > 0)
            {
                await using var tx = await c.BeginTransactionAsync();
                await using (var insert = c.Cmd(tx,
                    "INSERT INTO reservation (id, product_id, qty) SELECT t.i, @p, t.q FROM unnest(@ids, @qtys) AS t(i, q)",
                    ("p", _product), ("ids", granted.Select(g => g.Id).ToArray()), ("qtys", granted.Select(g => g.Qty).ToArray())))
                    await insert.ExecuteNonQueryAsync();
                await using (var update = c.Cmd(tx, "UPDATE stock SET available = available - @n WHERE product_id = @p", ("p", _product), ("n", granted.Sum(g => g.Qty))))
                    await update.ExecuteNonQueryAsync();
                await tx.CommitAsync();
            }

            _counter = left; // only after the commit
            var grantedIds = granted.ToHashSet();
            foreach (var r in batch) r.Done.TrySetResult(grantedIds.Contains(r));
        }
    }
}
