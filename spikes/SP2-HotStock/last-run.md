# SP-2 last run

Run: 2026-11-29 10:30:58Z. Scenario duration 20 s. CPUs: 16. Docker containers on the same machine as the load generator.

| Strategy | Scenario | Attempts | Reserved | Rejected | Errors | Dropped | Attempts/s | Reserved/s | p50 ms | p95 ms | p99 ms | Avg lock waiters |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| A single row | A diagnostic: synchronous_commit=off (never for production) | 3260 | 3260 | 0 | 0 | 0 | 213 | 213 | 210.7 | 845.1 | 1330.9 | 27.9 |
| A single row | capacity, 64 workers | 4381 | 4381 | 0 | 0 | 0 | 215 | 215 | 213.8 | 867.8 | 1262.6 | 30.2 |
| A single row | paced 500/s | 4534 | 4534 | 0 | 0 | 5466 | 227 | 227 | 2124.8 | 3719.0 | 4830.0 | 47.0 |
| A single row | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 312 | 204 | 92.5 | 760.7 | 1143.9 | 29.1 |
| A2 single statement | A2 diagnostic: synchronous_commit=off (never for production) | 21014 | 21014 | 0 | 0 | 0 | 1397 | 1397 | 32.0 | 133.9 | 211.4 | 38.1 |
| A2 single statement | capacity, 64 workers | 29026 | 29026 | 0 | 0 | 0 | 1447 | 1447 | 31.9 | 126.5 | 189.6 | 37.2 |
| A2 single statement | paced 500/s | 9997 | 9997 | 0 | 0 | 0 | 500 | 500 | 4.8 | 6.7 | 7.5 | 2.0 |
| A2 single statement | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 1447 | 945 | 22.7 | 143.8 | 282.7 | 25.5 |
| B 8 buckets | 13 units over 8 buckets | 228 | 13 | 215 | 0 | 0 | 410 | 23 | 34.9 | 51.2 | 160.5 | 2.4 |
| B 8 buckets | capacity, 64 workers | 17693 | 17693 | 0 | 0 | 0 | 881 | 881 | 28.4 | 280.1 | 730.8 | 42.7 |
| B 8 buckets | paced 500/s | 10000 | 10000 | 0 | 0 | 0 | 500 | 500 | 8.5 | 17.5 | 24.6 | 2.1 |
| B 8 buckets | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 608 | 397 | 55.9 | 225.2 | 1457.7 | 37.2 |
| C Redis counter | C: counter lost at 50% | 2363 | 2000 | 363 | 0 | 0 | 3718 | 3147 | 16.6 | 32.9 | 53.1 | 1.0 |
| C Redis counter | capacity, 64 workers | 69637 | 69637 | 0 | 0 | 0 | 3477 | 3477 | 17.1 | 31.2 | 47.0 | 0.0 |
| C Redis counter | paced 500/s | 9998 | 9998 | 0 | 0 | 0 | 500 | 500 | 5.8 | 7.7 | 10.7 | 0.0 |
| C Redis counter | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 3614 | 2360 | 17.2 | 38.8 | 55.4 | 0.0 |
| D single writer | capacity, 64 workers | 81179 | 81179 | 0 | 0 | 0 | 4056 | 4056 | 15.3 | 19.6 | 26.3 | 0.0 |
| D single writer | paced 500/s | 9997 | 9997 | 0 | 0 | 0 | 500 | 500 | 8.2 | 15.3 | 17.7 | 0.0 |
| D single writer | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 3325 | 2171 | 19.3 | 24.4 | 236.3 | 0.0 |

## Notes

- A: one reservation alone takes p50 6.6 ms (about 153/s if serialised). With synchronous_commit=off the same strategy does 213/s.
- B 8 buckets: 500/s criterion MET (500 reserved/s, 0 attempts dropped, p95 17.5 ms).
- D single writer: 500/s criterion MET (500 reserved/s, 0 attempts dropped, p95 15.3 ms).
- C Redis counter: 500/s criterion MET (500 reserved/s, 0 attempts dropped, p95 7.7 ms).
- A2 single statement: 500/s criterion MET (500 reserved/s, 0 attempts dropped, p95 6.7 ms).
- A single row: 500/s criterion NOT MET (227 reserved/s, 5466 attempts dropped, p95 3719.0 ms).
- C counter loss at 50%, 20 trials with 64 workers: oversold units per trial = [0, 11, 4, 22, 26, 34, 43, 29, 5, 1, 9, 18, 15, 26, 2, 8, 0, 14, 4, 20], max 43.
