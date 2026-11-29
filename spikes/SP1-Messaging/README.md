# SP-1: Messaging library (MassTransit v8 on .NET 10)

**Question (E1 section 3):** does MassTransit v8 on .NET 10 with RabbitMQ deliver outbox, inbox, retry and the Ordering saga well enough, or do we switch to a free alternative? (Closes OD-1, risk R-15.)

Spike code. Not production code. Results: [RESULTS.md](RESULTS.md). Not part of `ShopStream.sln` or CI.

## What is here

| Path | Content |
|---|---|
| `Messaging/` | Message records, the saga state machine (Received, AwaitingPayment, Confirmed, Cancelled), EF Core model, simulated Inventory, Payment and Notification consumers, MassTransit setup |
| `Tests/` | xUnit tests against a real PostgreSQL and a real RabbitMQ started by Testcontainers. Each test has its own database and its own RabbitMQ virtual host |

## Run

Docker Desktop must be running. The first run downloads `postgres:16` and `rabbitmq:3.13-management`.

```
dotnet test spikes/SP1-Messaging/Tests/ShopStream.Spike.Messaging.Tests.csproj --logger "console;verbosity=detailed"
```

The throughput test prints its measured rate in the detailed output.

## Pass criteria and the tests that check them

| Criterion (E1) | Test |
|---|---|
| Builds and runs on .NET 10 without forks | The suite builds and runs |
| Duplicate delivery gives one effect | `Duplicate_OrderPlaced_...`, `Duplicate_command_...`, `Duplicate_payment_event_...` |
| Crash between database commit and publish loses nothing | `Crash_between_commit_and_publish_loses_nothing` |
| Saga state survives a restart | `Saga_state_survives_a_restart` |
| At least 500 msg/s, smoke check only | `Throughput_smoke_check` |
| C4 saga rules | `Happy_path_...`, `Stock_rejected_...`, `Payment_failed_...`, `Out_of_order_...` |

## Known simplifications

- "Duplicate delivery" is simulated by publishing the same message id twice. A true broker redelivery after a consumer crash is not separately tested.
- Time-outs (stock wait, reservation expiry) are not modelled; they need the scheduler decision in WP-09.
- A payment that succeeds after cancellation (refund path in C4) is not modelled.
- The port interface that application code will use is not part of this spike. WP-09 defines it, and these tests become its contract suite.
