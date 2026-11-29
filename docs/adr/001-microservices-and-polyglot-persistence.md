# ADR-001: Microservices with database-per-service (polyglot persistence)

- **Status:** Accepted (sponsor decision, 2026-11-29). Service split validated by ADR-004; stores per service settled by ADR-006
- **Date:** 2026-10-24

## Context
ShopStream is a learning/portfolio system that must demonstrate gateway routing, service-level authorization, rate limiting, sagas, and operating many moving parts. Its workloads differ sharply: a read-heavy catalog (~95% reads), a contention-heavy inventory, a transactional order lifecycle, and ephemeral carts.

## Decision
Split by business capability into independently deployable services. **Each service owns its database and nobody else touches it.** Pick the store per access pattern:

| Service | Store | Reason |
|---|---|---|
| Catalog | MongoDB | Flexible product attributes, read-heavy, document-shaped |
| Basket | Redis-compatible store | TTL, in-memory speed |
| Inventory | PostgreSQL | Atomic conditional update on stock (ADR-009, proven in SP-2) |
| Ordering | PostgreSQL (originally SQL Server; changed by ADR-006) | Transactions, outbox table, saga state |
| Payment | PostgreSQL | Idempotency-key store |
| Identity | Keycloak (PostgreSQL) | Managed, see ADR-002 |

## Consequences
- (+) Independent scaling and deployment; failures are contained; each store fits its workload.
- (+) Forces explicit contracts (HTTP, events) between services.
- (-) No cross-service joins or ACID transactions: we need sagas, the outbox pattern and idempotent consumers (Phases 4-5).
- (-) Much higher operational cost (observability, deployment, local dev). Mitigated with Docker Compose now, Aspire/Kubernetes later.
- (-) For a real product of this size, a modular monolith would often be the better first step. We choose microservices here deliberately to exercise the concepts, and we say so.

## Refinements since 2026-10-24 (for acceptance)
- **ADR-004** (Accepted) validates the split into capability-aligned services, which settles the first half of this decision.
- **ADR-006** (Accepted) settles the store per service: PostgreSQL for Ordering, Inventory, Payment and Keycloak; MongoDB for Catalogue; a Redis-compatible store for Basket and cache. SQL Server is not used. The table above is corrected to match.
- **ADR-007** (messaging) and **ADR-009** (stock reservation) add the saga, outbox and stock-reservation mechanics that the Consequences section anticipated. Redis is not used for the stock decision.
- Nothing in these refinements reverses the decision. The consequence about a modular monolith being the better first step for a real product still stands.
