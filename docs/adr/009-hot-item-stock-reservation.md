# ADR-009: Hot-item stock reservation by one atomic statement on one row

- **Status:** Proposed (for sponsor decision). Evidence: SP-2, 2026-11-29
- **Date:** 2026-11-29
- **Reference:** `Project_Documentation/C-Information-Systems-Architecture/C1 section 7`, `E1 SP-2`, `spikes/SP2-HotStock/RESULTS.md`

## Context
A flash sale can send 500 reservation attempts per second to one product. Overselling is the worst failure (O3). C1 section 7 listed three options and deferred the choice to a load test. SP-2 compared four on one product, with PostgreSQL 16 and Redis 7 in Docker on one laptop.

## Decision
- Inventory reserves stock with **one SQL statement**: a conditional `UPDATE stock ... WHERE available >= qty` and the ledger `INSERT` together (a data-modifying CTE), auto-committed. PostgreSQL only.
- The **happy path commit** (after payment) changes the reservation ledger row only. It does not update the hot stock row. Release (payment failure, expiry) adds units back to the row.
- If a product's measured sustained reservation rate passes about **half the ceiling** measured on target hardware, move that product to **a single writer per product** (RabbitMQ queue, one consumer, batched writes). Same port, same ledger.
- A Redis counter is **not** used for the stock decision.

## Consequences
- (+) Measured on one product: 1,447 reservations/s (2.9 times the 500/s need), p95 6.7 ms at 500/s, zero oversold units in every run, no new component.
- (+) Correct by construction: the database decides, and the ledger is the record.
- (-) One row is one lock queue. The ceiling is real (about 1,400/s on a laptop). Contention is visible in lock waits and must be alerted on.
- (-) The same design written as three statements in one transaction reached only 215/s. Reviewers must reject a rewrite into several statements under the lock (add a review check and a test).
- (-) Commit writes to the hot row would double the writes. T-3 must prove that the commit path leaves the row alone.
- (-) Not measured: production hardware, synchronous standby, expiry load, multi-unit reservations.

## Failure behaviour (E1 asked for it)
| Candidate | Failure | Result |
|---|---|---|
| A2 (chosen) | Database slow or down | Reservations fail or wait. Nothing is oversold. Ledger and row change together |
| C Redis counter | Counter lost, rebuilt from the ledger | **Oversold 0 to 43 of 2,000** in 20 trials (64 reservations in flight). Rejected |
| B buckets | Uneven buckets | Nothing stranded for one-unit reservations (13 over 8 buckets sold all 13). Multi-unit reservations could strand units. Not chosen: slower than A2 |
| D single writer | Writer crashes | Unacknowledged requests are retried. The counter reloads from the database. Needs exactly one active writer per product |

## Alternatives considered
A (three statements in a transaction): fails the criterion, 215/s. B: 881/s, more rows. C: fastest after D but oversells after counter loss. D: 4,056/s, kept as the escalation path.
