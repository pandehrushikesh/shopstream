# SP-2: Hot-item stock strategy

**Question (E1 section 3):** which method keeps one very popular product from capping the order rate at 500 orders/s while never overselling? (Risk R-11, REQ-23. Output: ADR-009.)

Spike code. Not production code. Results: [RESULTS.md](RESULTS.md). Not part of `ShopStream.sln` or CI.

## The candidates

| | Idea | Where contention goes |
|---|---|---|
| A single row | One atomic `UPDATE ... WHERE available >= qty`, ledger row in the same transaction | One row lock per product |
| A2 single statement | A, but the update and the ledger insert are one SQL statement (added after the first run) | One row lock, held for one statement |
| B buckets | Stock split into 8 rows. A reservation starts at a random bucket and moves on if it is empty | Eight row locks |
| C Redis counter | A Lua script decrements a counter in Redis. PostgreSQL records the reservation afterwards. Counter rebuilt from the ledger if lost | Redis (single thread) |
| D single writer | One queue and one writer per product. A batch of requests is decided in memory and written in one transaction | None (serialised by design) |

D uses an in-process channel here. In production it would be a RabbitMQ queue with one consumer per product, so this spike measures the batching idea, not the broker.

## Run

Docker Desktop must be running.

```
dotnet test spikes/SP2-HotStock/Tests/ShopStream.Spike.HotStock.Tests.csproj --logger "console;verbosity=normal"
```

Timed scenarios last 20 s by default (about 5 to 6 minutes for the whole suite). For the five-minute run that E1 describes, in PowerShell:

```
$env:SP2_SECONDS = 300
```

The figures are written to `spikes/SP2-HotStock/last-run.md` after every run, because a passing test prints nothing.

## Scenarios and what they check

| Scenario | Method | Checks |
|---|---|---|
| Capacity | 64 workers, back to back, 10 million units | Most reservations per second one product can take. Latency and lock waits |
| Paced 500/s | Fixed 500 attempts per second, 10 million units | At least 475 reserved per second, nothing dropped, no errors (the E1 criterion) |
| Sell-out | 2,000 units, 64 workers until 1,000 rejections | Exactly 2,000 reserved, never more |
| Buckets, 13 units over 8 buckets | 16 workers | Every unit sold (no stranded unit) |
| Counter loss (C only) | Redis counter deleted at 50% sold | Oversell is bounded by the reservations in flight |

Every run checks the ledger: reserved units never exceed the starting stock, and reserved plus remaining equals the starting stock.

## Known simplifications

- Load generator, PostgreSQL and Redis share one machine (Docker on WSL2). Compare strategies with each other; do not read absolute figures as production capacity.
- One product only. The question is the worst case, a flash sale on a single product.
- One unit per reservation (quantity 1). Multi-unit reservations would add stranding for B.
- Idempotency by reservation id (the ledger primary key) is not exercised here. WP-10 to WP-12 cover it with the saga.
- No replication, no failover, default PostgreSQL settings in a container.
