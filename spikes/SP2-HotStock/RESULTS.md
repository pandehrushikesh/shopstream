# SP-2 results: hot-item stock reservation

| Field | Value |
|---|---|
| Spike | SP-2 (E1 section 3). Risk R-11, requirement REQ-23 |
| Date | 2026-11-29 |
| Outcome | **Pass.** Recommend **A2, one atomic statement on one stock row**, in plain PostgreSQL. Recorded as ADR-009 (accepted 2026-11-29) |
| Tests | 19 of 19 pass (third run). Raw figures: `last-run.md` |
| Environment | One developer laptop, 16 CPUs, Docker Desktop on WSL2. Load generator, PostgreSQL 16 and Redis 7 on the same machine. Compare strategies with each other. Do not read absolute figures as production capacity |
| Run length | 20 s per scenario, not the 5 minutes in E1. Set `SP2_SECONDS=300` for the long run (not done) |

## Results

Reservations per second on **one** product, 64 workers back to back, 10 million units (capacity), then a fixed 500 attempts per second (paced).

| Strategy | Capacity /s | Paced 500/s: p95 | 500/s criterion | Oversold | Notes |
|---|---|---|---|---|---|
| A single row, three statements in one transaction | 215 | 3,719 ms, 5,466 attempts dropped | **Not met** | 0 | Row lock held across three client round trips |
| **A2 single row, one statement** | **1,447** | **6.7 ms** | **Met** | 0 | 2.9 times the 500/s need |
| B 8 buckets | 881 | 17.5 ms | Met | 0 | Slower than A2 because each reservation is still a multi-statement transaction |
| C Redis counter | 3,477 | 7.7 ms | Met | **Yes, after counter loss** | See below |
| D single writer (in-process queue, batches of up to 256) | 4,056 | 15.3 ms | Met | 0 | Needs one consumer per product |

Every run checked the ledger: reserved units never exceeded the starting stock, and reserved plus remaining equalled the starting stock. Sell-out of 2,000 units with 64 workers sold exactly 2,000 for all five strategies. B with 13 units over 8 buckets sold all 13.

## Findings

| # | Finding | Evidence | Consequence |
|---|---|---|---|
| F-1 | The naive single-row version (A) is not limited by the disk flush | With `synchronous_commit=off` it did 213/s against 215/s | Do not blame the disk |
| F-2 | Collapsing update, ledger insert and commit into one statement (A2) made the same design 6.7 times faster | 215/s to 1,447/s. With the flush not awaited, A2 did 1,397/s, so the flush is not the limit for A2 either | The cost was holding the row lock across client round trips (consistent with the data, not isolated further). Reservation code must be one statement |
| F-3 | A Redis counter that is lost and rebuilt from the ledger oversells | 20 trials, counter deleted at 50% sold, 64 workers in flight: oversold 0 to 43 units of 2,000 (nonzero in 18 of 20 trials). A single trial earlier showed 0 and would have been misleading | Do not use C for the stock decision without a database guard on the total. A guard would put the hot row back in the path |
| F-4 | D is fastest and has no contention, but only as one active writer per product | 4,056/s, no lock waiters. The queue here is in-process, not RabbitMQ | Keep D as the escalation path for a product that outgrows A2 |
| F-5 | B did not beat A2 | 881/s against 1,447/s, 8 rows against 1 | Not worth the extra rows, imbalance handling and total-stock query. Not tried: B written as single statements (it might gain) |
| F-6 | The 500/s criterion is easy to misjudge in a closed loop | A closed-loop run at 64 workers hides queueing. The paced run exposed A's backlog (5,466 dropped, p95 3.7 s) | Keep the paced test in the reusable suite |

## What this spike did not cover

- **Commit and release writes.** The spike only decrements stock. In the real design, commit after payment and release after failure or expiry could also touch the hot row. If each order also writes the row once more, 500 orders/s becomes about 1,000 writes/s, close to A2's measured 1,447/s. ADR-009 therefore requires that commit does not update the hot row (it changes the ledger row only), to be proven in T-3.
- Production hardware, network and a real PostgreSQL deployment (replication, synchronous standby). A synchronous standby adds latency under the row lock.
- Several products at once, multi-unit reservations, reservation expiry sweeps, the 10-minute expiry load.
- Idempotent retries by reservation id (the ledger primary key would reject a repeat; not exercised).
- The 5-minute run in E1. Runs were 20 s.
- D through RabbitMQ with a consistent-hash exchange and consumer failover.

## Decision

1. **A2 for stock reservation** (ADR-009, accepted). One statement: conditional update plus ledger insert, plain PostgreSQL, no extra component.
2. **Escalation to D** for any product whose measured sustained reservation rate passes about half of A2's measured ceiling (roughly 700/s on this machine, to be re-measured on target hardware in T-3). Same port, same ledger.
3. **Rejected for now:** C (oversells after counter loss), B (slower than A2, more complexity).
4. **Assumption D4 (200 reservations/s per Inventory instance, 500/s total, 3 instances):** unchanged. The hot product is capped by the database row, not by the instance count. Measured 1,447/s for one product on a laptop.
