namespace ShopStream.Spike.Messaging;

// Messages for the smallest checkout saga (C4). Plain records, so application code never depends on the library.

public record OrderPlaced(Guid OrderId);

public record ReserveStock(Guid OrderId);
public record StockReserved(Guid OrderId);
public record StockRejected(Guid OrderId, string Reason);

public record TakePayment(Guid OrderId);
public record PaymentSucceeded(Guid OrderId);
public record PaymentFailed(Guid OrderId, string Reason);

public record CommitStock(Guid OrderId);
public record ReleaseStock(Guid OrderId);

public record OrderConfirmed(Guid OrderId);
public record OrderCancelled(Guid OrderId, string Reason);

/// <summary>Used only by the throughput smoke test.</summary>
public record Ping(int Sequence);
