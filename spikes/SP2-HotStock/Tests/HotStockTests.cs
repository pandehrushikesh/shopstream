using ShopStream.Spike.HotStock;
using Xunit.Abstractions;

namespace ShopStream.Spike.HotStock.Tests;

public sealed class HotStockTests(HotStockEnvironment env, ITestOutputHelper output) : IClassFixture<HotStockEnvironment>
{
    public static IEnumerable<object[]> Strategies => [["A"], ["A2"], ["B"], ["C"], ["D"]];

    private const int Workers = 64;

    private async Task<(IStockStrategy Strategy, Guid Product)> NewProductAsync(string code, int units)
    {
        var strategy = env.Create(code);
        var product = Guid.NewGuid();
        await strategy.SeedAsync(product, units);
        return (strategy, product);
    }

    /// <summary>The ledger is the truth: nothing sold beyond the starting stock, and sold plus remaining equals the starting stock.</summary>
    private async Task<int> AssertConsistentAsync(IStockStrategy strategy, Guid product, int initial)
    {
        var reserved = await Schema.ReservedUnitsAsync(env.Ds, product);
        var remaining = await strategy.RemainingAsync(product);
        output.WriteLine($"{strategy.Name}: initial {initial}, reserved (ledger) {reserved}, remaining (strategy record) {remaining}");
        reserved.Should().BeLessThanOrEqualTo(initial, "no unit may be sold twice");
        (reserved + remaining).Should().Be(initial, "the strategy's own record must agree with the ledger");
        return reserved;
    }

    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task Capacity_on_one_product_with_plenty_of_stock(string code)
    {
        const int initial = 10_000_000;
        var (strategy, product) = await NewProductAsync(code, initial);
        await using var _ = strategy;

        var result = await Load.ClosedLoopAsync(strategy, env.Ds, product, $"capacity, {Workers} workers", Workers, HotStockEnvironment.ScenarioDuration);
        env.Record(result);
        output.WriteLine(result.ToString());

        var reserved = await AssertConsistentAsync(strategy, product, initial);
        reserved.Should().Be(result.Reserved);
        result.Errors.Should().Be(0);
    }

    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task Paced_500_reservations_per_second_on_one_product_is_recorded(string code)
    {
        const int initial = 10_000_000;
        var (strategy, product) = await NewProductAsync(code, initial);
        await using var _ = strategy;

        var result = await Load.OpenLoopAsync(strategy, env.Ds, product, "paced 500/s", 500, HotStockEnvironment.ScenarioDuration);
        env.Record(result);
        output.WriteLine(result.ToString());

        await AssertConsistentAsync(strategy, product, initial);
        result.Errors.Should().Be(0);

        // The E1 criterion is a finding, not a test failure: a strategy that cannot keep up is a result of the spike.
        var meets = result.Dropped == 0 && result.ReservedPerSecond >= 475;
        env.Note($"{strategy.Name}: 500/s criterion {(meets ? "MET" : "NOT MET")} ({result.ReservedPerSecond:F0} reserved/s, {result.Dropped} attempts dropped, p95 {result.P95Ms:F1} ms).");
    }

    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task Selling_out_never_oversells(string code)
    {
        const int initial = 2_000;
        var (strategy, product) = await NewProductAsync(code, initial);
        await using var _ = strategy;

        var result = await Load.ClosedLoopAsync(strategy, env.Ds, product, $"sell-out of {initial}, {Workers} workers", Workers,
            TimeSpan.FromSeconds(60), stopAfterRejects: 1_000);
        env.Record(result);
        output.WriteLine(result.ToString());

        var reserved = await AssertConsistentAsync(strategy, product, initial);
        reserved.Should().Be(initial, "all units are sold, none twice");
        result.Errors.Should().Be(0);
    }

    [Fact]
    public async Task Buckets_sell_every_unit_when_stock_does_not_divide_evenly()
    {
        const int initial = 13; // 13 units over 8 buckets: five buckets hold 2, three hold 1
        var (strategy, product) = await NewProductAsync("B", initial);
        await using var _ = strategy;

        var result = await Load.ClosedLoopAsync(strategy, env.Ds, product, "13 units over 8 buckets", 16, TimeSpan.FromSeconds(30), stopAfterRejects: 200);
        env.Record(result);

        var reserved = await AssertConsistentAsync(strategy, product, initial);
        reserved.Should().Be(initial, "a reservation moves on to the next bucket, so no unit is stranded for single-unit reservations");
    }

    [Fact]
    public async Task Redis_counter_loss_midway_oversell_is_bounded_by_the_reservations_in_flight()
    {
        const int initial = 2_000;
        const int trials = 20;
        var oversoldPerTrial = new List<int>();

        for (var trial = 0; trial < trials; trial++)
        {
            var (strategy, product) = await NewProductAsync("C", initial);
            await using var _ = strategy;
            var p = product;

            // Lose the counter after half the stock is sold (a Redis restart without persistence, a failover that lost writes).
            async Task LoseCounterAtHalfway()
            {
                while (await Schema.ReservedUnitsAsync(env.Ds, p) < initial / 2) await Task.Delay(1);
                await env.Redis.GetDatabase().KeyDeleteAsync($"stock:{p:N}");
            }

            var result = await Load.ClosedLoopAsync(strategy, env.Ds, product, "C: counter lost at 50%", Workers,
                TimeSpan.FromSeconds(60), stopAfterRejects: 300, sideEffect: LoseCounterAtHalfway);
            if (trial == 0) env.Record(result);

            var reserved = await Schema.ReservedUnitsAsync(env.Ds, product);
            oversoldPerTrial.Add(Math.Max(0, reserved - initial));
        }

        output.WriteLine($"C counter loss, oversold units per trial: {string.Join(", ", oversoldPerTrial)}");
        env.Note($"C counter loss at 50%, {trials} trials with {Workers} workers: oversold units per trial = [{string.Join(", ", oversoldPerTrial)}], max {oversoldPerTrial.Max()}.");

        oversoldPerTrial.Max().Should().BeLessThanOrEqualTo(Workers * 2, "only reservations granted by Redis but not yet in the ledger can be forgotten by the rebuild");
    }

    [Fact]
    public async Task A_diagnostic_does_the_disk_flush_set_the_ceiling()
    {
        // Hypothesis 1: the disk flush at commit, with the row lock held, sets the ceiling. Test: same strategy with the flush not awaited.
        // (First run: it did not move the figure, 211/s against 200/s. Kept so the evidence stays reproducible.)
        var a = new SingleRowStrategy(env.Ds);
        var product = Guid.NewGuid();
        await a.SeedAsync(product, 1_000_000);

        var sequential = new List<double>();
        for (var i = 0; i < 200; i++)
        {
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            await a.ReserveAsync(product, Guid.NewGuid(), 1, CancellationToken.None);
            sequential.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        sequential.Sort();
        var p50 = sequential[sequential.Count / 2];

        // Diagnostic only: the same strategy with the flush not awaited. Never acceptable for stock (a crash could lose reservations).
        var fastCs = new Npgsql.NpgsqlConnectionStringBuilder(env.ConnectionString) { Options = "-c synchronous_commit=off", MaxPoolSize = 150 }.ConnectionString;
        await using var fastDs = Npgsql.NpgsqlDataSource.Create(fastCs);
        var fast = new SingleRowStrategy(fastDs);
        var product2 = Guid.NewGuid();
        await fast.SeedAsync(product2, 10_000_000);

        var result = await Load.ClosedLoopAsync(fast, fastDs, product2, "A diagnostic: synchronous_commit=off (never for production)", Workers, TimeSpan.FromSeconds(15));
        env.Record(result);
        env.Note($"A: one reservation alone takes p50 {p50:F1} ms (about {1000 / p50:F0}/s if serialised). With synchronous_commit=off the same strategy does {result.ReservedPerSecond:F0}/s.");
        output.WriteLine(result.ToString());

        var ledger = await Schema.ReservedUnitsAsync(env.Ds, product2);
        ledger.Should().Be(result.Reserved);
    }

    [Fact]
    public async Task A2_diagnostic_flush_not_awaited_shows_what_is_left()
    {
        // Diagnostic only: A2 with synchronous_commit=off. If it jumps, the flush at commit matters for A2. Never acceptable for stock.
        var fastCs = new Npgsql.NpgsqlConnectionStringBuilder(env.ConnectionString) { Options = "-c synchronous_commit=off", MaxPoolSize = 150 }.ConnectionString;
        await using var fastDs = Npgsql.NpgsqlDataSource.Create(fastCs);
        var fast = new SingleStatementStrategy(fastDs);
        var product = Guid.NewGuid();
        await fast.SeedAsync(product, 10_000_000);

        var result = await Load.ClosedLoopAsync(fast, fastDs, product, "A2 diagnostic: synchronous_commit=off (never for production)", Workers, TimeSpan.FromSeconds(15));
        env.Record(result);
        output.WriteLine(result.ToString());

        var ledger = await Schema.ReservedUnitsAsync(env.Ds, product);
        ledger.Should().Be(result.Reserved);
    }
}
