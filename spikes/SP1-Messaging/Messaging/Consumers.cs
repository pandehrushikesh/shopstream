using System.Collections.Concurrent;
using MassTransit;

namespace ShopStream.Spike.Messaging;

/// <summary>
/// Test control panel shared by the consumers that stand in for Inventory, Payment and Notification.
/// Records how many times each handler really ran, so tests can prove "one effect".
/// </summary>
public sealed class ScenarioControl
{
    public ConcurrentDictionary<Guid, bool> RejectStock { get; } = new();
    public ConcurrentDictionary<Guid, bool> FailPayment { get; } = new();
    /// <summary>Stock handler runs and records itself but publishes no answer (simulates a slow service).</summary>
    public ConcurrentDictionary<Guid, bool> HoldStock { get; } = new();

    private readonly ConcurrentDictionary<string, int> _effects = new();
    private int _pings;

    public void Record(string handler, Guid orderId) => _effects.AddOrUpdate($"{handler}:{orderId}", 1, (_, v) => v + 1);
    public int Count(string handler, Guid orderId) => _effects.TryGetValue($"{handler}:{orderId}", out var v) ? v : 0;

    public void RecordPing() => Interlocked.Increment(ref _pings);
    public int Pings => Volatile.Read(ref _pings);
}

public sealed class ReserveStockConsumer(ScenarioControl control) : IConsumer<ReserveStock>
{
    public async Task Consume(ConsumeContext<ReserveStock> context)
    {
        var id = context.Message.OrderId;
        control.Record(nameof(ReserveStock), id);
        if (control.HoldStock.ContainsKey(id)) return;

        if (control.RejectStock.ContainsKey(id)) await context.Publish(new StockRejected(id, "out of stock"));
        else await context.Publish(new StockReserved(id));
    }
}

public sealed class TakePaymentConsumer(ScenarioControl control) : IConsumer<TakePayment>
{
    public async Task Consume(ConsumeContext<TakePayment> context)
    {
        var id = context.Message.OrderId;
        control.Record(nameof(TakePayment), id);

        if (control.FailPayment.ContainsKey(id)) await context.Publish(new PaymentFailed(id, "card declined"));
        else await context.Publish(new PaymentSucceeded(id));
    }
}

public sealed class CommitStockConsumer(ScenarioControl control) : IConsumer<CommitStock>
{
    public Task Consume(ConsumeContext<CommitStock> context)
    {
        control.Record(nameof(CommitStock), context.Message.OrderId);
        return Task.CompletedTask;
    }
}

public sealed class ReleaseStockConsumer(ScenarioControl control) : IConsumer<ReleaseStock>
{
    public Task Consume(ConsumeContext<ReleaseStock> context)
    {
        control.Record(nameof(ReleaseStock), context.Message.OrderId);
        return Task.CompletedTask;
    }
}

public sealed class OrderConfirmedConsumer(ScenarioControl control) : IConsumer<OrderConfirmed>
{
    public Task Consume(ConsumeContext<OrderConfirmed> context)
    {
        control.Record(nameof(OrderConfirmed), context.Message.OrderId);
        return Task.CompletedTask;
    }
}

public sealed class OrderCancelledConsumer(ScenarioControl control) : IConsumer<OrderCancelled>
{
    public Task Consume(ConsumeContext<OrderCancelled> context)
    {
        control.Record(nameof(OrderCancelled), context.Message.OrderId);
        return Task.CompletedTask;
    }
}

public sealed class PingConsumer(ScenarioControl control) : IConsumer<Ping>
{
    public Task Consume(ConsumeContext<Ping> context)
    {
        control.RecordPing();
        return Task.CompletedTask;
    }
}
