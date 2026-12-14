# ShopStream: project context

Handoff file for a new Claude chat or project. Last updated 2026-12-14 (HEAD at the time: `2110a75`). Source of truth is the repo; if this file and the repo disagree, the repo wins.

## Purpose
ShopStream is a production-style .NET 10 microservices e-commerce example. It is built the TOGAF way (documents first, then code) so that Hrush (Hrushikesh Pande, Senior Consultant, .NET, TOGAF 10 certified, Pune) can refresh API and microservices skills and prepare for Architect interviews. The company and its stakeholders are fictional, role-played case-study material. Repo: https://github.com/pandehrushikesh/shopstream

## Where things live
- `Project_Documentation/00-Index.md`: ADM index. Phases Preliminary to H are approved. Key documents: A5 RAID log (risks R-xx), D6 requirements REQ-01 to REQ-35, E1 work packages and spikes, F2 gates, G2 compliance and gate log, H1 change log (CH-xx).
- `docs/adr/`: ADR-001 to ADR-009. **All nine are Accepted.**
- `spikes/`: SP-1 messaging, SP-2 hot stock, SP-3 rate limiting. Spike code is not production code. Each has `RESULTS.md`.
- `src/`: `BuildingBlocks` and `Services/Catalog` only. Other services are not built yet.
- `Project_Documentation/Interview-Companion/`: three Word documents (01 TOGAF in practice, 02 API performance and scale, 03 microservices architecture).

## Status
- Architecture baseline approved (Phases Preliminary to H).
- **SP-1 closed (2026-11-29):** MassTransit v8 kept on .NET 10 with two required settings: `ReadCommitted` isolation for the saga repository and outbox, and the EF inbox/outbox applied on every receive endpoint through `AddConfigureEndpointsCallback`. Throughput smoke floor is 100 msg/s (CH-006). The 3,000 to 4,000 msg/s target is not proven and stays with test T-3.
- **SP-2 closed (2026-11-29):** ADR-009 accepted. Stock reservation uses one atomic conditional UPDATE plus a ledger INSERT in a single PostgreSQL statement (strategy A2, 1,447/s measured). The happy-path commit must not update the hot stock row. Escalate to a single writer per product when sustained rate passes about half the measured ceiling. Redis is rejected for the stock decision (it oversold after counter loss).
- **SP-3 closed:** gateway rate limiting and admission, pass.
- Gate G-0 and G-1 closed. Requirements and risks are traced in G2 and A5.

## Open items
1. SP-2 five-minute run (`SP2_SECONDS=300`), as E1 asks. Earlier runs were 20 s.
2. Re-run the SP-1 suite once to record a clean 10 of 10 after the floor change (`RESULTS.md` says the final run is not recorded).
3. Reply to Ivan (XERJ) about SP-3 in Corpus Hub. Recommendation: politely ask to leave it out for now.
4. Optional: "spike code, not production" header comments in the SP-3 files.
5. Consider adding the spikes to CI.
6. Remove the stale `GH_TOKEN` environment variable permanently.
7. A5 cosmetic: R-29 sits before R-28.
8. Not proven, carried as risks: T-3 load tests (capacity, commit path not touching the hot row, production hardware), R-15 patch window for MassTransit.
9. The next build work follows E1 and F1 (waves and work packages). Check E1 for the next unstarted WP before starting.

## Working rules
- **Documents first, evidence tagged.** Use IDs consistently: REQ, PR, BR, ADR, CH, G-0 to G-8, WP, SP, R-xx. Evidence tags: Designed, Proven in spike, Built, Planned.
- **CH-005:** every gate closure or ADR decision updates the G2 log, A5, H1, the spikes README, and the three Interview Companion Word documents (evidence tags, Q&As, update logs).
- **Findings are recorded, not hidden.** If a spike misses a criterion, record the result and change the criterion through a CH entry (as with CH-006), never silently.
- Claude writes code and documents but cannot compile or run .NET. Hrush runs `dotnet test` and pastes output or attaches files. A passing xUnit test prints nothing, so SP-2 writes `spikes/SP2-HotStock/last-run.md` after each run.
- Claude cannot `git push`. Hrush pushes from his own terminal.
- Word documents use the Aptos font.

## Environment notes
- Local repo: `C:\Users\Prachi\source\repos\shopstream` on the laptop "prachi-laptop", reached through the device bridge at `$HOME/mnt/shopstream`. The path `C:\Users\admin\Documents\GitHub\shopstream` is not connected.
- Deleting files in the connected folder is not permitted. After each commit made through the bridge, move the leftovers: `mv .git/HEAD.lock .git/stale-HEAD.lock-<n>` and the same for `index.lock`. Warnings like `unable to unlink tmp_obj_*` are harmless.
- Stack: .NET 10, MassTransit 8.5.x, PostgreSQL 16, RabbitMQ 3.13, Redis, MongoDB, Testcontainers, xUnit with FluentAssertions 6.12.1, Keycloak, YARP.
- Commit trailers used by Claude: `Co-Authored-By: Claude ...` and `Claude-Session: ...`.
