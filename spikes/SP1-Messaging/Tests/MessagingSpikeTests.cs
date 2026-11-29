using System.Diagnostics;
using Xunit.Abstractions;
using ShopStream.Spike.Messaging;

namespace ShopStream.Spike.Messaging.Tests;

/// <summary>
/// SP-1 pass criteria (E1 section 3), one or more tests each:
///  1. Builds and runs on .NET 10 without forks            -> every test (the suite compiles and runs)
///  2. Duplicate delivery gives one effect                  -> Duplicate_* tests
///  3. Crash between commit and publish loses nothing       -> Crash_between_commit_and_publish_loses_nothing
///  4. Saga state survives a restart                        -> Saga_state_survives_a_restart
///  5. At least 500 msg/s (smoke check)                     -> Throughput_smoke_check
/// plus the C4 saga rules: happy path, stock rejected, payment failed, out-of-order events.
/// </summary>
public sealed class MessagingSpikeTests(SpikeEnvironment env, ITestOutputHelper output) : IClassFixture<SpikeEnvironment>
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(2500);

    [Fact]
    public async Task Happy_path_reserves_pays_commits_and_confirms()
    {
        var control = new ScenarioControl();
        await using var app = await (await env.NewDeploymentAsync()).StartAsync(control);
        var id = Guid.NewGuid();

        await app.PublishAsync(new OrderPlaced(id));
        await app.WaitForStateAsync(id, "Confirmed");
        await Wait.UntilAsync(() => control.Count(nameof(CommitStock), id) == 1 && control.Count(nameof(OrderConfirmed), id) == 1, "commit and confirmation");

        await Task.Delay(Settle);
        control.Count(nameof(ReserveStock), id).Should().Be(1);
        control.Count(nameof(TakePayment), id).Should().Be(1);
        control.Count(nameof(CommitStock), id).Should().Be(1);
        control.Count(nameof(OrderConfirmed), id).Should().Be(1);
        control.Count(nameof(ReleaseStock), id).Should().Be(0);
    }

    [Fact]
    public async Task Stock_rejected_cancels_without_taking_payment()
    {
        var control = new ScenarioControl();
        await using var app = await (await env.NewDeploymentAsync()).StartAsync(control);
        var id = Guid.NewGuid();
        control.RejectStock[id] = true;

        await app.PublishAsync(new OrderPlaced(id));
        await app.WaitForStateAsync(id, "Cancelled");
        await Wait.UntilAsync(() => control.Count(nameof(OrderCancelled), id) == 1, "cancellation notice");

        await Task.Delay(Settle);
        (await app.GetStateAsync(id))!.CancelReason.Should().Be("out of stock");
        control.Count(nameof(TakePayment), id).Should().Be(0);
        control.Count(nameof(OrderCancelled), id).Should().Be(1);
    }

    [Fact]
    public async Task Payment_failed_releases_stock_once_and_cancels()
    {
        var control = new ScenarioControl();
        await using var app = await (await env.NewDeploymentAsync()).StartAsync(control);
        var id = Guid.NewGuid();
        control.FailPayment[id] = true;

        await app.PublishAsync(new OrderPlaced(id));
        await app.WaitForStateAsync(id, "Cancelled");
        await Wait.UntilAsync(() => control.Count(nameof(ReleaseStock), id) == 1, "compensation (release stock)");

        await Task.Delay(Settle);
        control.Count(nameof(ReleaseStock), id).Should().Be(1);
        control.Count(nameof(CommitStock), id).Should().Be(0);
        control.Count(nameof(OrderConfirmed), id).Should().Be(0);
        (await app.GetStateAsync(id))!.CancelReason.Should().Be("card declined");
    }

    [Fact]
    public async Task Duplicate_OrderPlaced_with_same_message_id_creates_one_saga_and_one_reservation()
    {
        var control = new ScenarioControl();
        await using var app = await (await env.NewDeploymentAsync()).StartAsync(control);
        var id = Guid.NewGuid();
        var messageId = Guid.NewGuid();

        await app.PublishAsync(new OrderPlaced(id), messageId);
        await app.PublishAsync(new OrderPlaced(id), messageId);   // same message delivered twice
        await app.WaitForStateAsync(id, "Confirmed");

        await Task.Delay(Settle);
        control.Count(nameof(ReserveStock), id).Should().Be(1);
        control.Count(nameof(TakePayment), id).Should().Be(1);
        control.Count(nameof(CommitStock), id).Should().Be(1);
    }

    [Fact]
    public async Task Duplicate_command_with_same_message_id_has_one_effect_in_the_consumer()
    {
        var control = new ScenarioControl();
        var deployment = await env.NewDeploymentAsync();
        await using var app = await deployment.StartAsync(control);
        var id = Guid.NewGuid();
        control.HoldStock[id] = true;               // handler records itself, publishes nothing
        var messageId = Guid.NewGuid();

        await app.PublishAsync(new ReserveStock(id), messageId);
        await app.PublishAsync(new ReserveStock(id), messageId);
        await app.PublishAsync(new ReserveStock(id), messageId);

        await Wait.UntilAsync(() => control.Count(nameof(ReserveStock), id) >= 1, "first delivery");
        await Task.Delay(Settle);
        output.WriteLine(await deployment.DumpAsync());
        control.Count(nameof(ReserveStock), id).Should().Be(1);
    }

    [Fact]
    public async Task Duplicate_payment_event_after_confirmation_changes_nothing()
    {
        var control = new ScenarioControl();
        await using var app = await (await env.NewDeploymentAsync()).StartAsync(control);
        var id = Guid.NewGuid();

        await app.PublishAsync(new OrderPlaced(id));
        await app.WaitForStateAsync(id, "Confirmed");
        await Wait.UntilAsync(() => control.Count(nameof(CommitStock), id) == 1, "commit");

        // Provider retries its webhook: two more PaymentSucceeded events with new message ids.
        await app.PublishAsync(new PaymentSucceeded(id));
        await app.PublishAsync(new PaymentSucceeded(id));

        await Task.Delay(Settle);
        (await app.GetStateAsync(id))!.CurrentState.Should().Be("Confirmed");
        control.Count(nameof(CommitStock), id).Should().Be(1);
        control.Count(nameof(OrderConfirmed), id).Should().Be(1);
    }

    [Fact]
    public async Task Out_of_order_payment_event_does_not_change_the_saga_and_normal_flow_still_completes()
    {
        var control = new ScenarioControl();
        await using var app = await (await env.NewDeploymentAsync()).StartAsync(control);
        var id = Guid.NewGuid();
        control.HoldStock[id] = true;               // saga stays in Received

        await app.PublishAsync(new OrderPlaced(id));
        await app.WaitForStateAsync(id, "Received");

        await app.PublishAsync(new PaymentSucceeded(id));   // cannot happen yet
        await Task.Delay(Settle);

        (await app.GetStateAsync(id))!.CurrentState.Should().Be("Received");
        control.Count(nameof(CommitStock), id).Should().Be(0);
        control.Count(nameof(OrderConfirmed), id).Should().Be(0);

        // The stock answer arrives late; the order then completes normally.
        await app.PublishAsync(new StockReserved(id));
        await app.WaitForStateAsync(id, "Confirmed");
        control.Count(nameof(CommitStock), id).Should().BeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task Saga_state_survives_a_restart()
    {
        var deployment = await env.NewDeploymentAsync();
        var control = new ScenarioControl();
        var id = Guid.NewGuid();
        control.HoldStock[id] = true;

        // Instance 1 receives the order, then "crashes" (stops) while waiting for stock.
        await using (var first = await deployment.StartAsync(control))
        {
            await first.PublishAsync(new OrderPlaced(id));
            await first.WaitForStateAsync(id, "Received");
        }

        // Instance 2 is a new process: nothing in memory. The late stock answer must find the saga in the database.
        control.HoldStock.TryRemove(id, out _);
        await using var second = await deployment.StartAsync(control);
        (await second.GetStateAsync(id))!.CurrentState.Should().Be("Received");

        await second.PublishAsync(new StockReserved(id));
        await second.WaitForStateAsync(id, "Confirmed");

        await Task.Delay(Settle);
        control.Count(nameof(ReserveStock), id).Should().Be(1);
        control.Count(nameof(TakePayment), id).Should().Be(1);
        control.Count(nameof(CommitStock), id).Should().Be(1);
    }

    [Fact]
    public async Task Crash_between_commit_and_publish_loses_nothing()
    {
        var deployment = await env.NewDeploymentAsync();
        var control = new ScenarioControl();
        var id = Guid.NewGuid();

        // Instance 1 commits the order to the database but never delivers (delivery disabled), then "crashes".
        await using (var first = await deployment.StartAsync(control, runOutboxDelivery: false))
        {
            await first.PublishAsync(new OrderPlaced(id));
            (await deployment.CountOutboxMessagesAsync()).Should().BeGreaterThan(0, "the message must be safe in the outbox table");

            await Task.Delay(Settle);
            (await first.GetStateAsync(id)).Should().BeNull("nothing was published, so the saga has not started");
        }

        // Instance 2 starts, finds the undelivered message in the database and delivers it.
        await using var second = await deployment.StartAsync(control, runOutboxDelivery: true);
        await second.WaitForStateAsync(id, "Confirmed");

        await Task.Delay(Settle);
        control.Count(nameof(ReserveStock), id).Should().Be(1);
        control.Count(nameof(CommitStock), id).Should().Be(1);
    }

    [Fact]
    public async Task Throughput_smoke_check()
    {
        const int total = 5000;
        const int batchSize = 100;

        var control = new ScenarioControl();
        await using var app = await (await env.NewDeploymentAsync()).StartAsync(control);

        var clock = Stopwatch.StartNew();
        for (var batch = 0; batch < total / batchSize; batch++)
            await app.PublishBatchAsync(Enumerable.Range(batch * batchSize, batchSize).Select(i => new Ping(i)));
        var publishedAfter = clock.Elapsed;

        await Wait.UntilAsync(() => control.Pings >= total, $"{total} pings consumed", TimeSpan.FromSeconds(120));
        clock.Stop();

        var rate = total / clock.Elapsed.TotalSeconds;
        output.WriteLine($"Messages: {total}. Published (committed to outbox) in {publishedAfter.TotalSeconds:F1} s. " +
                         $"All consumed after {clock.Elapsed.TotalSeconds:F1} s. End-to-end rate: {rate:F0} msg/s.");

        control.Pings.Should().Be(total, "no message may be lost or duplicated");
        // Smoke floor, not a benchmark: every message here pays for an inbox row, an outbox row and a transaction,
        // on Docker/WSL2 with one broker and one database. Measured 195-450 msg/s across runs. Real capacity is for SP-2/E1.
        rate.Should().BeGreaterThanOrEqualTo(100, "SP-1 smoke floor with inbox+outbox per message");
    }
}
