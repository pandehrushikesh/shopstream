using System.Data;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ShopStream.Spike.Messaging;

public sealed record SpikeMessagingOptions
{
    public required string PostgresConnectionString { get; init; }
    public required string RabbitHost { get; init; }
    public required ushort RabbitPort { get; init; }
    public required string VirtualHost { get; init; }
    public string User { get; init; } = "guest";
    public string Password { get; init; } = "guest";

    /// <summary>
    /// False simulates a process that has committed to the database but never gets to publish
    /// (the "crash between commit and publish" case). The outbox rows stay in the database.
    /// </summary>
    public bool RunOutboxDelivery { get; init; } = true;
}

public static class MessagingSetup
{
    public static IServiceCollection AddSpikeMessaging(this IServiceCollection services, SpikeMessagingOptions options, ScenarioControl control)
    {
        services.AddSingleton(control);
        services.AddDbContext<SpikeDbContext>(o => o.UseNpgsql(options.PostgresConnectionString));

        services.Configure<MassTransitHostOptions>(o => o.WaitUntilStarted = true);

        services.AddMassTransit(x =>
        {
            x.SetKebabCaseEndpointNameFormatter();

            // Saga state in PostgreSQL. Pessimistic locking (SELECT ... FOR UPDATE) serialises events for one order.
            x.AddSagaStateMachine<OrderStateMachine, OrderState>()
                .EntityFrameworkRepository(r =>
                {
                    r.ConcurrencyMode = ConcurrencyMode.Pessimistic;
                    // FOR UPDATE waits for the lock. Under a snapshot isolation level PostgreSQL then fails with 40001
                    // instead of re-reading the row. Read committed is the correct level for pessimistic locking.
                    r.IsolationLevel = IsolationLevel.ReadCommitted;
                    r.LockStatementProvider = new PostgresLockStatementProvider();
                    r.ExistingDbContext<SpikeDbContext>();
                });

            x.AddConsumer<ReserveStockConsumer>();
            x.AddConsumer<TakePaymentConsumer>();
            x.AddConsumer<CommitStockConsumer>();
            x.AddConsumer<ReleaseStockConsumer>();
            x.AddConsumer<OrderConfirmedConsumer>();
            x.AddConsumer<OrderCancelledConsumer>();
            x.AddConsumer<PingConsumer>();

            // Inbox (duplicate detection) and outbox (publish after commit) in the same database.
            x.AddEntityFrameworkOutbox<SpikeDbContext>(o =>
            {
                o.UsePostgres();
                o.IsolationLevel = IsolationLevel.ReadCommitted;
                o.DuplicateDetectionWindow = TimeSpan.FromMinutes(30);
                o.QueryDelay = TimeSpan.FromMilliseconds(100);
                o.QueryMessageLimit = 500;
                o.UseBusOutbox(b =>
                {
                    if (!options.RunOutboxDelivery) b.DisableDeliveryService();
                });
            });

            // The bus outbox only covers publishes made from DI scopes (controllers, tests). Receive endpoints need the
            // consume-side inbox/outbox applied explicitly: it records InboxState per MessageId+consumer (duplicate
            // detection) and holds everything a consumer/saga publishes until its transaction commits.
            x.AddConfigureEndpointsCallback((context, name, cfg) =>
            {
                cfg.UseEntityFrameworkOutbox<SpikeDbContext>(context);
            });

            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.PrefetchCount = 64;
                cfg.Host(options.RabbitHost, options.RabbitPort, options.VirtualHost, h =>
                {
                    h.Username(options.User);
                    h.Password(options.Password);
                });

                cfg.UseMessageRetry(r => r.Interval(2, TimeSpan.FromMilliseconds(200)));
                cfg.ConfigureEndpoints(context);
            });
        });

        return services;
    }
}
