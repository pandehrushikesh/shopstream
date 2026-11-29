using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;

namespace ShopStream.Spike.Messaging;

/// <summary>
/// One database for the saga table and the library's inbox and outbox tables, so a state change and the
/// messages it produces commit in the same local transaction (the outbox pattern).
/// </summary>
public class SpikeDbContext(DbContextOptions<SpikeDbContext> options) : SagaDbContext(options)
{
    protected override IEnumerable<ISagaClassMap> Configurations
    {
        get { yield return new OrderStateMap(); }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
    }
}
