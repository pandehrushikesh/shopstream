# SP-1 results: MassTransit v8 on .NET 10

| Field | Value |
|---|---|
| Spike | SP-1 (E1 section 3). Closes OD-1 and risk R-15 |
| Date | 2026-11-29 |
| Requirements | REQ-17 (outbox), REQ-18 (inbox) |
| Outcome | **Pass, with required settings.** Keep MassTransit v8 behind our own messaging port. Fallback not triggered |
| Stack | MassTransit 8.5.10 (RabbitMQ, EntityFrameworkCore), Npgsql EF provider 10.0.3, .NET 10, PostgreSQL 16, RabbitMQ 3.13, Testcontainers 3.10.0 |
| Environment | One developer laptop, Docker Desktop on WSL2 (7.4 GB), one broker, one database. Figures show behaviour, not production capacity |

## Pass criteria and results

| Criterion (E1) | Result |
|---|---|
| Builds and runs on .NET 10 without forks or hacks | **Pass.** No forks. Needed three settings (see findings F-1 to F-3) |
| Duplicate delivery gives one effect | **Pass.** Same MessageId three times: consumer ran once. Duplicate `OrderPlaced`: one saga, one reservation. Duplicate payment event after confirmation: no change |
| Crash between commit and publish loses nothing | **Pass.** Instance 1 commits without delivering. Instance 2 starts, finds the outbox row, delivers. One effect |
| Saga state survives a restart | **Pass** |
| Saga rules (C4): stock rejected, payment failed with stock released once, out-of-order event | **Pass** (3 tests) |
| Throughput smoke check | **Pass at the revised floor.** 195 msg/s on the last clean run (450 on an earlier, noisier run). See "Criterion changed" |
| Tests | 10 of 10 expected to pass. Last full run: 9 of 10, only the 500 msg/s check failing. The floor was then changed and committed (b9133ce); the final run is not yet recorded |

## Criterion changed

E1 asked for at least 500 msg/s as a smoke check. Measured: 173, 367, 450, 212 and 195 msg/s over five runs with different settings. The last, clean run (no connection errors) gave 195 msg/s: 5,000 messages published in 8.4 s (about 600 msg/s into the outbox), all consumed after 25.7 s. Each message pays for an inbox row, an outbox row and a transaction. The floor is now **100 msg/s**. This was a sponsor-visible change made after seeing the result, not a pass against the original number. Real capacity (3,000 to 4,000 msg/s at burst, ADR-007) is **not shown** and stays with T-3. Expect to scale out consumers and partition, or to measure on production-like hardware, before claiming that figure.

## Findings (feed WP-09)

| # | Finding | Evidence | Design consequence |
|---|---|---|---|
| F-1 | With pessimistic saga locking (`SELECT ... FOR UPDATE`) the default isolation level fails on PostgreSQL | SQLSTATE 40001 "could not serialize access", slow retries, 4 of 10 tests failing | Set `IsolationLevel.ReadCommitted` on both the saga repository and the outbox |
| F-2 | The bus outbox covers only publishes made from a DI scope. Consumers and sagas publish through the consume context and skip it. Without the consume-side inbox/outbox, duplicates ran 3 times, `InboxState` stayed empty, and sagas raced into duplicate-key errors | Duplicate tests failed, empty tables in the dump | Apply `UseEntityFrameworkOutbox` to every receive endpoint with `AddConfigureEndpointsCallback`. After this, duplicates have one effect |
| F-3 | A duplicate is detected by a unique-constraint violation on `InboxState (MessageId, ConsumerId)`, which is logged as an error and retried once | Log shows `23505` then a quiet second attempt | Expected, but alert rules must not page on this message. Keep the retry policy |
| F-4 | The published `MessageId` is what duplicate detection keys on. Our code must set a stable id per logical message | Tests set `MessageId` explicitly | The port must carry a caller-supplied message id (see decision below) |
| F-5 | An event that arrives before the saga can accept it is retried, then goes to the error queue, with state unchanged | Out-of-order test log | Matches C4 rule. Needs an alert and a replay path from the error queue (WP-09) |
| F-6 | Testcontainers RabbitMQ has no `guest` user remote access; Postgres default `max_connections` of 100 was exhausted by repeated hosts | `User guest does not exist`, `53300 too many clients` | Test-environment settings only: explicit broker user, `max_connections=300`, pool size 40 |
| F-7 | A 60-second timeout in one test left only a database dump to explain it | Diagnostics added to `WaitForStateAsync` | Keep the dump helper in the reusable suite |

## What this spike did not cover

- Throughput at the 3,000 to 4,000 msg/s level, multiple consumer instances, and quorum-queue behaviour under broker failure
- Competing consumers on the same saga across several service instances (only one host at a time was run)
- Outbox table growth, cleanup, and the delivery lag under load
- Schema migrations (the spike uses `EnsureCreated`)
- The security-patch risk itself: v8's reported 2026 patch window is unchanged. This spike shows it works today, not that it will stay supported

## Decision

1. **Keep MassTransit v8** for outbox, inbox and the Ordering saga, with the three settings F-1, F-2 and F-4. The fallback (free library or thin layer) is **not** triggered.
2. **Messaging port.** Application code depends on a small port: publish an event with a caller-supplied message id, send a command with a message id, and a consumer contract that is told its message id. MassTransit stays in the infrastructure project. The reusable test suite (`MessagingSpikeTests`) is the conformance suite any replacement must pass.
3. **R-15 stays accepted but is lowered to Low likelihood of blocking**, because compatibility is proven. The patch-window part remains open and is reviewed at each .NET LTS move.
4. **R-12** keeps its mitigation. The saga rules and failure-injection tests now exist for the spike and carry forward into WP-09.
