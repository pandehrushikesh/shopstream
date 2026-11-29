using ShopStream.Spike.HotStock;
using Xunit.Abstractions;

namespace ShopStream.Spike.HotStock.Tests;

public sealed class HotStockTests(HotStockEnvironment env, ITestOutputHelper output) : IClassFixture<HotStockEnvironment>
{
    public static IEnumerable<object[]> Strategies => [["A"], ["B"], ["C"], ["D"]];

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
    public async Task Paced_500_reservations_per_second_on_one_product(string code)
    {
        const int initial = 10_000_000;
        var (strategy, product) = await NewProductAsync(code, initial);
        await using var _ = strategy;

        var result = await Load.OpenLoopAsync(strategy, env.Ds, product, "paced 500/s", 500, HotStockEnvironment.ScenarioDuration);
        env.Record(result);
        output.WriteLine(result.ToString());

        await AssertConsistentAsync(strategy, product, initial);
        result.Errors.Should().Be(0);
        result.Dropped.Should().Be(0, "the strategy must keep up with 500 attempts per second without a backlog");
        result.ReservedPerSecond.Should().BeGreaterThanOrEqualTo(475, "E1 SP-2: sustain 500 reservations per second on one product (95% tolerance for ramp-up)");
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
        var (strategy, product) = await NewProductAsync("C", initial);
        await using var _ = strategy;

        // Lose the counter after half the stock is sold (a Redis restart without persistence, a failover that lost writes).
        async Task LoseCounterAtHalfway()
        {
            while (await Schema.ReservedUnitsAsync(env.Ds, product) < initial / 2) await Task.Delay(5);
            await env.Redis.GetDatabase().KeyDeleteAsync($"stock:{product:N}");
        }

        var result = await Load.ClosedLoopAsync(strategy, env.Ds, product, "C: counter lost at 50%", Workers,
            TimeSpan.FromSeconds(60), stopAfterRejects: 1_000, sideEffect: LoseCounterAtHalfway);
        env.Record(result);

        var reserved = await Schema.ReservedUnitsAsync(env.Ds, product);
        var oversold = Math.Max(0, reserved - initial);
        output.WriteLine($"C after counter loss: reserved {reserved} of {initial}, oversold {oversold} (workers in flight: {Workers})");
        env.Note($"C counter loss at 50%: {reserved} reserved of {initial}, oversold {oversold} (bound: {Workers} workers in flight).");

        oversold.Should().BeLessThanOrEqualTo(Workers * 2, "only reservations granted by Redis but not yet in the ledger can be forgotten by the rebuild");
    }
}
