using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using ShopStream.Spike.Messaging;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace ShopStream.Spike.Messaging.Tests;

/// <summary>One PostgreSQL and one RabbitMQ container for the whole test class. Each test gets its own database and virtual host.</summary>
public sealed class SpikeEnvironment : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder().WithImage("postgres:16").Build();
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder().WithImage("rabbitmq:3.13-management").Build();

    public async Task InitializeAsync() => await Task.WhenAll(_pg.StartAsync(), _rabbit.StartAsync());

    public async Task DisposeAsync()
    {
        await _pg.DisposeAsync();
        await _rabbit.DisposeAsync();
    }

    /// <summary>Creates an empty database (with the saga, inbox and outbox tables) and an empty virtual host.</summary>
    public async Task<Deployment> NewDeploymentAsync()
    {
        var name = "sp1_" + Guid.NewGuid().ToString("N")[..12];

        await using (var admin = new NpgsqlConnection(_pg.GetConnectionString()))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(_pg.GetConnectionString()) { Database = name }.ConnectionString;

        var optionsBuilder = new DbContextOptionsBuilder<SpikeDbContext>().UseNpgsql(connectionString);
        await using (var db = new SpikeDbContext(optionsBuilder.Options))
            await db.Database.EnsureCreatedAsync();

        var add = await _rabbit.ExecAsync(["rabbitmqctl", "add_vhost", name]);
        var perm = await _rabbit.ExecAsync(["rabbitmqctl", "set_permissions", "-p", name, "guest", ".*", ".*", ".*"]);
        if (add.ExitCode != 0 || perm.ExitCode != 0)
            throw new InvalidOperationException($"Could not create virtual host: {add.Stderr} {perm.Stderr}");

        return new Deployment(connectionString, new SpikeMessagingOptions
        {
            PostgresConnectionString = connectionString,
            RabbitHost = _rabbit.Hostname,
            RabbitPort = _rabbit.GetMappedPublicPort(5672),
            VirtualHost = name,
        });
    }
}

/// <summary>A database and a broker virtual host. Several hosts can run against it one after another (restart tests).</summary>
public sealed class Deployment(string connectionString, SpikeMessagingOptions options)
{
    public async Task<RunningHost> StartAsync(ScenarioControl control, bool runOutboxDelivery = true)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSpikeMessaging(options with { RunOutboxDelivery = runOutboxDelivery }, control);

        var host = builder.Build();
        await host.StartAsync();
        return new RunningHost(host);
    }

    public async Task<long> CountOutboxMessagesAsync()
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM \"OutboxMessage\"", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}

/// <summary>One running application instance. Disposing it stops the bus, like a process exit.</summary>
public sealed class RunningHost(IHost host) : IAsyncDisposable
{
    /// <summary>Publishes through the transactional outbox: the message is stored in the database and then delivered.</summary>
    public async Task PublishAsync<T>(T message, Guid? messageId = null) where T : class
    {
        using var scope = host.Services.CreateScope();
        var publish = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();
        var db = scope.ServiceProvider.GetRequiredService<SpikeDbContext>();

        if (messageId.HasValue)
            await publish.Publish(message, Pipe.Execute<PublishContext<T>>(ctx => ctx.MessageId = messageId));
        else
            await publish.Publish(message);

        await db.SaveChangesAsync();
    }

    /// <summary>Publishes many messages in one transaction (one database commit).</summary>
    public async Task PublishBatchAsync<T>(IEnumerable<T> messages) where T : class
    {
        using var scope = host.Services.CreateScope();
        var publish = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();
        var db = scope.ServiceProvider.GetRequiredService<SpikeDbContext>();

        foreach (var message in messages) await publish.Publish(message);
        await db.SaveChangesAsync();
    }

    public async Task<OrderState?> GetStateAsync(Guid orderId)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SpikeDbContext>();
        return await db.Set<OrderState>().AsNoTracking().SingleOrDefaultAsync(x => x.CorrelationId == orderId);
    }

    public async Task WaitForStateAsync(Guid orderId, string state, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        string? last = null;
        while (DateTime.UtcNow < deadline)
        {
            last = (await GetStateAsync(orderId))?.CurrentState;
            if (last == state) return;
            await Task.Delay(100);
        }
        throw new Xunit.Sdk.XunitException($"Order {orderId} did not reach '{state}' in time. Last state: {last ?? "(no saga instance)"}");
    }

    public async ValueTask DisposeAsync()
    {
        await host.StopAsync();
        host.Dispose();
    }
}

public static class Wait
{
    public static async Task UntilAsync(Func<bool> condition, string what, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        throw new Xunit.Sdk.XunitException($"Timed out waiting for: {what}");
    }
}
