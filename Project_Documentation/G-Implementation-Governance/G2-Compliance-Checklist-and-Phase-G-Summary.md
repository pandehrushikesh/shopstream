# G2: Compliance Checklist and Phase G Summary

| Field | Value |
|---|---|
| Phase | G |
| Version | 1.0 (Approved by sponsor, 2026-10-24) |
| Date | 2026-10-24 |
| Owner | Lead Architect |
| Inputs | G1, REQ-01 to REQ-35 (sources: A3, B4, C5, D6), P1 principles |

## 1. How to use this checklist

At each gate (G1 section 7) the Architect opens this document, updates the **Status** column from evidence and links the evidence in the pull request or gate note. Status values: Not started, In progress, Evidenced, Deviation (see section 4). A requirement is **Evidenced** only when the named evidence exists and passes.

## 2. Requirement compliance register

| Req | Requirement (short) | Evidence | Checked at | Status |
|---|---|---|---|---|
| REQ-01 | Browse and search under peak load | T-1, T-2 report | G-3 (spot), G-6 | Not started |
| REQ-02 | Checkout idempotent | T-8, integration test | G-7 | Not started |
| REQ-03 | No oversell | T-3, concurrency test | G-5, G-6 | Not started |
| REQ-04 | Order status visible, honest on failure | UI test, saga state test | G-7 | Not started |
| REQ-05 | All external calls authenticated, scopes for state changes | Gateway and service auth tests | G-2 | Not started |
| REQ-06 | Independent deployment | One service released alone in pipeline | G-3 | Not started |
| REQ-07 | Health and business metrics with alerts | Dashboards and alert test | G-2 | Not started |
| REQ-08 | No card data stored or logged | Log and database scan | G-2, G-7 | Not started |
| REQ-09 | Offers with quantity and per-customer limit | Catalogue and Inventory tests | G-5 | Not started |
| REQ-10 | Reservations expire | Time-based test | G-7 | Not started |
| REQ-11 | Customer cancellation before confirmation | Saga test | G-7 | Not started |
| REQ-12 | Daily reconciliation report | Report sample | G-7 | Not started |
| REQ-13 | Order timeline for support | Timeline view test | G-7 | Not started |
| REQ-14 | Notifications on confirm or cancel | Consumer test | G-7 | Not started |
| REQ-15 | Unknown payment outcomes resolved | Failure-injection test | G-6 | Not started |
| REQ-16 | Per-customer checkout key | T-8 | G-7 | Not started |
| REQ-17 | Outbox (atomic state and event) | Crash test from SP-1 | G-1 | Spike pass 2026-11-29 (crash test). Production build WP-09 pending |
| REQ-18 | Inbox (safe repeat consumers) | Duplicate delivery test | G-1 | Spike pass 2026-11-29 (3 duplicate tests). Production build WP-09 pending |
| REQ-19 | Degradation as specified | Failure injection F-1 to F-9 | G-6 | Not started |
| REQ-20 | Data classes enforced in logs and messages | Log review, schema review | G-2 | Not started |
| REQ-21 | Multi-region-ready design | Design review (global ids, UTC) | G-3, G-7 | Not started |
| REQ-22 | Versioned APIs and messages, contract tests | Contract test suite | G-3 | Not started |
| REQ-23 | Hot-item reservations without oversell | SP-2 result, T-3 | G-5, G-6 | Spike pass 2026-11-29 (zero oversold in every run, 1,447/s on one product). ADR-009 accepted. T-3 pending |
| REQ-24 | Liveness, readiness, correlation ids | Endpoint and trace check | G-2 | Not started |
| REQ-25 | Gateway limits with 429 and Retry-After | SP-3, T-4 | G-1, G-2 | In progress (SP-3 pass 2026-10-25: shared limits, 429, fail-safe. Production build WP-05 and T-4 pending) |
| REQ-26 | Services validate tokens and scopes | Test bypassing gateway | G-2 | Not started |
| REQ-27 | No secrets in source, images, logs | Secret scan in CI | G-0 | Evidenced (G-0: gitleaks job green, run 40114282554) |
| REQ-28 | Scanned, signed images with SBOM | Pipeline evidence | G-2 | Not started |
| REQ-29 | Non-root, default-deny network policy | Cluster policy check | G-2 | Not started |
| REQ-30 | T-1 to T-8 pass before first production release | Test report | G-6, G-8 | Not started |
| REQ-31 | Recovery drill meets RTO and RPO | T-7 report | G-6, G-8 | Not started |
| REQ-32 | SLOs, dashboards, alerts for Tier 1 | Dashboard inventory | G-2, G-7 | Not started |
| REQ-33 | Expand and contract changes | Change review sample | G-4, G-7 | Not started |
| REQ-34 | Infrastructure as code, reproducible | Rebuild environment from code | G-2 | Not started |
| REQ-35 | Supported LTS versions | Version check against D2 watchlist | G-0, every gate | In progress (G-0: .NET 10, MongoDB 8.0 checked; re-check each gate) |

## 3. Principle checks (applied at every gate)

| Principle | Question to ask |
|---|---|
| PR-01 | Does each new service map to a business capability? |
| PR-02 | Is any new component justified by an objective? |
| PR-03 | Does each data set have one owner, and does no service read another's tables? |
| PR-04 | Is personal and payment data minimised and kept out of logs? |
| PR-05 | Is there a contract and a contract test before the code depends on it? |
| PR-06 | What happens when each dependency fails? Is it tested? |
| PR-07 | Can the operation be repeated safely? |
| PR-08 | Do state changes across boundaries travel asynchronously? |
| PR-09 | Is every boundary authenticated and authorised? |
| PR-10 | Is it observable and automated end to end? |
| PR-11 | Did we adopt before building commodity and security-critical parts? |
| PR-12 | Are decisions recorded and are dates for revisiting set? |

## 4. Deviation log

| ID | Date | Deviation | Requirement or ADR | Type | End date or ADR | Approved by |
|---|---|---|---|---|---|---|
| (none yet) | | | | | | |

## 4a. Gate log

| Gate | Date | Outcome | Evidence | Notes |
|---|---|---|---|---|
| G-0 (after TA-0) | 2026-10-24 | **Go** | CI run [40114282554](https://github.com/pandehrushikesh/shopstream/actions/runs/40114282554) green (build with warnings as errors, 25 unit and 8 integration tests, secret scan). Commit 3d8e3b7 | Advisories on transitive packages (SharpCompress, Snappier, SSH.NET) fixed by pins in `Directory.Packages.props`. Condition: remove pins when parent packages update. ADR-001 still Provisional (H1 section 8.1) |
| G-1 (SP-3 done 2026-10-25) | 2026-10-25 | **Go for SP-3** | `spikes/SP3-RateLimiting/RESULTS.md`: shared limit 659 vs about 660, admission 18,076 vs about 18,100, reject p95 4.56 ms, outage fallback with max latency 196 ms, 7 of 7 tests | Two defects found and fixed in the spike (client timeout, breaker herd). Findings F-1 to F-6 feed WP-05. Gate G-1 closes after SP-1 |
| G-1 (closed, SP-1) | 2026-11-29 | **Go for SP-1: keep MassTransit v8** | `spikes/SP1-Messaging/RESULTS.md`: 10 tests on real RabbitMQ and PostgreSQL (duplicates one effect, crash loses nothing, restart, out-of-order), throughput 195 msg/s against a revised floor of 100 | Criterion changed after measuring (500 to 100 msg/s, smoke only). Settings F-1 and F-2 required. Capacity at 3,000 to 4,000 msg/s not shown (T-3). ADR-007 note added. **G-1 closed** |
| Event (before WP-10) | 2026-11-29 | **SP-2 pass, ADR-009 accepted** | `spikes/SP2-HotStock/RESULTS.md`: 19 tests; one atomic statement 1,447/s vs 500/s needed, p95 6.7 ms; Redis counter oversold up to 43 of 2,000 after counter loss | A single row written as three statements reached only 215/s. Commit must not touch the hot row (T-3). ADR-009 accepted by the sponsor 2026-11-29 |

## 5. Phase G summary

### 5.1 Risks and assumptions

R-26 and R-27 are added to A5 (v1.5). No new assumptions.

### 5.2 Phase G exit criteria

| Criterion | Status |
|---|---|
| Governance roles, contracts and definition of done set (G1) | Approved |
| Decision, change and deviation rules set (G1) | Approved |
| Gates G-0 to G-8 defined (G1) | Approved |
| Compliance register covering all 35 requirements (G2) | Approved |

### 5.3 Hand-off to Phase H and Requirements Management

| To | Content |
|---|---|
| Phase H (Architecture Change Management) | Triggers for revisiting the architecture: runtime or library end of support (D2 watchlist), load-test results contradicting D4, merge triggers from ADR-004, spike failures, licence changes, new regions |
| Requirements Management | The register in section 2 is the live trace from requirement to evidence |

## 6. Decisions requested from the sponsor

| # | Decision | Recommendation |
|---|---|---|
| 1 | Approve the compliance register and principle checks (sections 2, 3) | **Approved** |
| 2 | Approve G1 and G2, and close Phase G | **Approved** |

## Revision history

| Version | Date | Author | Change |
|---|---|---|---|
| 0.1 | 2026-10-24 | Lead Architect | First draft |
| 1.0 | 2026-10-24 | Lead Architect | Approved by sponsor (all three governance roles) |
| 1.1 | 2026-11-29 | Lead Architect | G-1 closed after SP-1. REQ-17, REQ-18 status |
| 1.2 | 2026-11-29 | Lead Architect | SP-2 event logged. REQ-23 status |
| 1.3 | 2026-11-29 | Lead Architect | ADR-009 accepted by sponsor |
| 1.4 | 2026-11-29 | Lead Architect | ADR-001 accepted by sponsor (G-0 note on ADR-001 Provisional is historical) |
