using System.Collections.Concurrent;
using Npgsql;
using ShopStream.Spike.HotStock;
using StackExchange.Redis;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace ShopStream.Spike.HotStock.Tests;

/// <summary>One PostgreSQL and one Redis for the whole class. Each test uses its own product id, so tests do not touch each other's rows.</summary>
public sealed class HotStockEnvironment : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder().WithImage("postgres:16").WithCommand("-c", "max_connections=300").Build();
    private readonly RedisContainer _redis = new RedisBuilder().WithImage("redis:7-alpine").Build();
    private readonly ConcurrentQueue<string> _rows = new();

    public NpgsqlDataSource Ds { get; private set; } = null!;
    public string ConnectionString { get; private set; } = null!;
    public IConnectionMultiplexer Redis { get; private set; } = null!;

    /// <summary>Seconds for the timed scenarios. Default 20. Use 300 for the five-minute run that E1 describes: SP2_SECONDS=300.</summary>
    public static TimeSpan ScenarioDuration =>
        TimeSpan.FromSeconds(int.TryParse(Environment.GetEnvironmentVariable("SP2_SECONDS"), out var s) && s > 0 ? s : 20);

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_pg.StartAsync(), _redis.StartAsync());
        var cs = new NpgsqlConnectionStringBuilder(_pg.GetConnectionString()) { MaxPoolSize = 150 }.ConnectionString;
        ConnectionString = cs;
        Ds = NpgsqlDataSource.Create(cs);
        Redis = await ConnectionMultiplexer.ConnectAsync(_redis.GetConnectionString());
        await Schema.CreateAsync(Ds);
    }

    public async Task DisposeAsync()
    {
        WriteResults();
        await Redis.DisposeAsync();
        await Ds.DisposeAsync();
        await _pg.DisposeAsync();
        await _redis.DisposeAsync();
    }

    public IStockStrategy Create(string code) => code switch
    {
        "A" => new SingleRowStrategy(Ds),
        "A2" => new SingleStatementStrategy(Ds),
        "B" => new BucketStrategy(Ds, 8),
        "C" => new RedisCounterStrategy(Ds, Redis),
        "D" => new SingleWriterStrategy(Ds),
        _ => throw new ArgumentOutOfRangeException(nameof(code)),
    };

    public void Record(RunResult r) => _rows.Enqueue(r.ToMarkdownRow());
    public void Note(string line) => _rows.Enqueue("NOTE: " + line);

    /// <summary>Writes spikes/SP2-HotStock/last-run.md so the figures survive a passing run (a passing test prints nothing).</summary>
    private void WriteResults()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "SP2-HotStock"))) dir = dir.Parent;
        var target = dir is null ? Path.Combine(AppContext.BaseDirectory, "last-run.md") : Path.Combine(dir.FullName, "SP2-HotStock", "last-run.md");

        var all = _rows.ToArray();
        var notes = all.Where(r => r.StartsWith("NOTE: ")).Select(r => "- " + r[6..]);
        var rows = all.Where(r => !r.StartsWith("NOTE: ")).OrderBy(r => r);
        File.WriteAllText(target,
            $"# SP-2 last run\n\nRun: {DateTime.UtcNow:u}. Scenario duration {ScenarioDuration.TotalSeconds:F0} s. CPUs: {Environment.ProcessorCount}. " +
            "Docker containers on the same machine as the load generator.\n\n" +
            RunResult.MarkdownHeader + "\n" + string.Join("\n", rows) + "\n\n## Notes\n\n" + string.Join("\n", notes) + "\n");
    }
}
