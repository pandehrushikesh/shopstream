using MassTransit;

namespace ShopStream.Spike.Messaging;

/// <summary>
/// Ordering saga (C4), reduced to the states the spike needs:
/// Received -> AwaitingPayment -> Confirmed, or Cancelled with compensation.
/// Policy for events that arrive in the wrong state:
///  - duplicates of an event already handled are ignored (idempotent);
///  - an event that cannot happen yet (for example PaymentSucceeded while Received) is NOT handled,
///    so the library retries it and then moves it to the error queue. It never changes saga state.
/// </summary>
public sealed class OrderStateMachine : MassTransitStateMachine<OrderState>
{
    public State Received { get; private set; } = null!;
    public State AwaitingPayment { get; private set; } = null!;
    public State Confirmed { get; private set; } = null!;
    public State Cancelled { get; private set; } = null!;

    public Event<OrderPlaced> OnPlaced { get; private set; } = null!;
    public Event<StockReserved> OnStockReserved { get; private set; } = null!;
    public Event<StockRejected> OnStockRejected { get; private set; } = null!;
    public Event<PaymentSucceeded> OnPaymentSucceeded { get; private set; } = null!;
    public Event<PaymentFailed> OnPaymentFailed { get; private set; } = null!;

    public OrderStateMachine()
    {
        InstanceState(x => x.CurrentState);   // string state: names come from the State properties above

        Event(() => OnPlaced, x => x.CorrelateById(m => m.Message.OrderId));
        Event(() => OnStockReserved, x => x.CorrelateById(m => m.Message.OrderId));
        Event(() => OnStockRejected, x => x.CorrelateById(m => m.Message.OrderId));
        Event(() => OnPaymentSucceeded, x => x.CorrelateById(m => m.Message.OrderId));
        Event(() => OnPaymentFailed, x => x.CorrelateById(m => m.Message.OrderId));

        Initially(
            When(OnPlaced)
                .Then(ctx => ctx.Saga.CreatedUtc = DateTime.UtcNow)
                .Publish(ctx => new ReserveStock(ctx.Saga.CorrelationId))
                .TransitionTo(Received));

        During(Received,
            When(OnStockReserved)
                .Publish(ctx => new TakePayment(ctx.Saga.CorrelationId))
                .TransitionTo(AwaitingPayment),
            When(OnStockRejected)
                .Then(ctx => ctx.Saga.CancelReason = ctx.Message.Reason)
                .Publish(ctx => new OrderCancelled(ctx.Saga.CorrelationId, ctx.Message.Reason))
                .TransitionTo(Cancelled),
            Ignore(OnPlaced));

        During(AwaitingPayment,
            When(OnPaymentSucceeded)
                .Publish(ctx => new CommitStock(ctx.Saga.CorrelationId))
                .Publish(ctx => new OrderConfirmed(ctx.Saga.CorrelationId))
                .TransitionTo(Confirmed),
            When(OnPaymentFailed)
                .Then(ctx => ctx.Saga.CancelReason = ctx.Message.Reason)
                .Publish(ctx => new ReleaseStock(ctx.Saga.CorrelationId))
                .Publish(ctx => new OrderCancelled(ctx.Saga.CorrelationId, ctx.Message.Reason))
                .TransitionTo(Cancelled),
            Ignore(OnPlaced),
            Ignore(OnStockReserved));

        // Terminal states: every duplicate or late event is ignored.
        // Spike simplification: a payment that succeeds after cancellation would need a refund (C4 race rules). Not modelled here.
        During(Confirmed, Cancelled,
            Ignore(OnPlaced),
            Ignore(OnStockReserved),
            Ignore(OnStockRejected),
            Ignore(OnPaymentSucceeded),
            Ignore(OnPaymentFailed));
    }
}
