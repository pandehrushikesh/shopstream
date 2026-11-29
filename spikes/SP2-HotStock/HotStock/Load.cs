using System.Collections.Concurrent;
using System.Diagnostics;
using Npgsql;

namespace ShopStream.Spike.HotStock;

public sealed record RunResult(
    string Strategy, string Scenario, int Attempts, int Reserved, int Rejected, int Errors, int Dropped,
    double Seconds, double P50Ms, double P95Ms, double P99Ms, double AvgLockWaiters)
{
    public double ReservedPerSecond => Reserved / Seconds;
    public double AttemptsPerSecond => Attempts / Seconds;

    public string ToMarkdownRow() =>
        $"| {Strategy} | {Scenario} | {Attempts} | {Reserved} | {Rejected} | {Errors} | {Dropped} | {AttemptsPerSecond:F0} | {ReservedPerSecond:F0} | {P50Ms:F1} | {P95Ms:F1} | {P99Ms:F1} | {AvgLockWaiters:F1} |";

    public static string MarkdownHeader =>
        "| Strategy | Scenario | Attempts | Reserved | Rejected | Errors | Dropped | Attempts/s | Reserved/s | p50 ms | p95 ms | p99 ms | Avg lock waiters |\n|---|---|---|---|---|---|---|---|---|---|---|---|---|";

    public override string ToString() => ToMarkdownRow();
}

public static class Load
{
    private sealed class Counters
    {
        public int Attempts, Reserved, Rejected, Errors, Dropped;
    }

    /// <summary>
    /// Closed loop: N workers each reserve one unit, then immediately the next. Shows the most the strategy can do on one product.
    /// Stops after maxDuration, or once stopAfterRejects rejections were seen (used to run on past sell-out).
    /// </summary>
    public static async Task<RunResult> ClosedLoopAsync(
        IStockStrategy strategy, NpgsqlDataSource ds, Guid product, string scenario, int workers,
        TimeSpan maxDuration, int? stopAfterRejects = null, Func<Task>? sideEffect = null)
    {
        var counters = new Counters();
        var latencies = new ConcurrentBag<double>();
        using var cts = new CancellationTokenSource(maxDuration);
        using var sampler = new LockSampler(ds);
        var clock = Stopwatch.StartNew();

        async Task Worker()
        {
            var mine = new List<double>(4096);
            while (!cts.IsCancellationRequested)
            {
                var t0 = Stopwatch.GetTimestamp();
                try
                {
                    var ok = await strategy.ReserveAsync(product, Guid.NewGuid(), 1, CancellationToken.None);
                    Interlocked.Increment(ref counters.Attempts);
                    if (ok) Interlocked.Increment(ref counters.Reserved);
                    else if (Interlocked.Increment(ref counters.Rejected) >= stopAfterRejects) cts.Cancel();
                }
                catch
                {
                    Interlocked.Increment(ref counters.Attempts);
                    Interlocked.Increment(ref counters.Errors);
                }
                mine.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            }
            foreach (var m in mine) latencies.Add(m);
        }

        var side = sideEffect?.Invoke() ?? Task.CompletedTask;
        await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Run(Worker)));
        clock.Stop();
        await side;
        return Build(strategy, scenario, counters, latencies, clock.Elapsed.TotalSeconds, sampler.Average);
    }

    /// <summary>
    /// Open loop: a fixed number of attempts per second, whatever the latency. Attempts beyond maxInFlight are counted as dropped.
    /// This is the real test of "500 reservations per second on one product".
    /// </summary>
    public static async Task<RunResult> OpenLoopAsync(
        IStockStrategy strategy, NpgsqlDataSource ds, Guid product, string scenario, int ratePerSecond,
        TimeSpan duration, int maxInFlight = 500)
    {
        var counters = new Counters();
        var latencies = new ConcurrentBag<double>();
        var tasks = new List<Task>();
        using var sampler = new LockSampler(ds);
        var inFlight = 0;
        long scheduled = 0;
        var clock = Stopwatch.StartNew();

        while (clock.Elapsed < duration)
        {
            while (scheduled / (double)ratePerSecond <= clock.Elapsed.TotalSeconds && clock.Elapsed < duration)
            {
                scheduled++;
                if (Volatile.Read(ref inFlight) >= maxInFlight)
                {
                    Interlocked.Increment(ref counters.Dropped);
                    continue;
                }
                Interlocked.Increment(ref inFlight);
                tasks.Add(Task.Run(async () =>
                {
                    var t0 = Stopwatch.GetTimestamp();
                    try
                    {
                        var ok = await strategy.ReserveAsync(product, Guid.NewGuid(), 1, CancellationToken.None);
                        if (ok) Interlocked.Increment(ref counters.Reserved); else Interlocked.Increment(ref counters.Rejected);
                    }
                    catch
                    {
                        Interlocked.Increment(ref counters.Errors);
                    }
                    finally
                    {
                        Interlocked.Increment(ref counters.Attempts);
                        latencies.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                        Interlocked.Decrement(ref inFlight);
                    }
                }));
            }
            await Task.Delay(1);
        }

        await Task.WhenAll(tasks);
        clock.Stop();
        // Rate is judged over the scheduled window, not over the time the stragglers needed to finish.
        return Build(strategy, scenario, counters, latencies, duration.TotalSeconds, sampler.Average);
    }

    private static RunResult Build(IStockStrategy s, string scenario, Counters c, ConcurrentBag<double> lat, double seconds, double lockWaiters)
    {
        var sorted = lat.OrderBy(x => x).ToArray();
        double Pct(double p) => sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(p * sorted.Length) - 1)];
        return new RunResult(s.Name, scenario, c.Attempts, c.Reserved, c.Rejected, c.Errors, c.Dropped, seconds, Pct(0.50), Pct(0.95), Pct(0.99), lockWaiters);
    }

    /// <summary>Samples how many database sessions wait on a lock, every 100 ms. The average is the "contention" figure.</summary>
    private sealed class LockSampler : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _task;
        private long _sum, _samples;

        public LockSampler(NpgsqlDataSource ds) => _task = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    await using var c = await ds.OpenConnectionAsync(_stop.Token);
                    await using var cmd = new NpgsqlCommand("SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND datname = current_database()", c);
                    Interlocked.Add(ref _sum, Convert.ToInt64(await cmd.ExecuteScalarAsync(_stop.Token)));
                    Interlocked.Increment(ref _samples);
                    await Task.Delay(100, _stop.Token);
                }
                catch (OperationCanceledException) { }
                catch { /* sampling is best effort */ }
            }
        });

        public double Average => Interlocked.Read(ref _samples) == 0 ? 0 : (double)Interlocked.Read(ref _sum) / Interlocked.Read(ref _samples);

        public void Dispose()
        {
            _stop.Cancel();
            try { _task.Wait(2000); } catch { }
            _stop.Dispose();
        }
    }
}
