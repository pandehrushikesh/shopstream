namespace ShopStream.Spike.HotStock;

/// <summary>One way of reserving stock for a hot product (E1 SP-2, candidates A to D).</summary>
public interface IStockStrategy : IAsyncDisposable
{
    string Name { get; }

    /// <summary>Creates the product with the given number of units.</summary>
    Task SeedAsync(Guid product, int units);

    /// <summary>True if the units were reserved, false if there is not enough stock. Throws on infrastructure failure.</summary>
    Task<bool> ReserveAsync(Guid product, Guid reservationId, int qty, CancellationToken ct);

    /// <summary>Units left according to the strategy's own record (not the ledger).</summary>
    Task<int> RemainingAsync(Guid product);
}
