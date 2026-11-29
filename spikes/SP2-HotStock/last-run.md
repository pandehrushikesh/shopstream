# SP-2 last run

Run: 2026-11-29 10:16:31Z. Scenario duration 20 s. CPUs: 16. Docker containers on the same machine as the load generator.

| Strategy | Scenario | Attempts | Reserved | Rejected | Errors | Dropped | Attempts/s | Reserved/s | p50 ms | p95 ms | p99 ms | Avg lock waiters |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| A single row | capacity, 64 workers | 4229 | 4229 | 0 | 0 | 0 | 208 | 208 | 207.1 | 906.1 | 1459.1 | 29.8 |
| A single row | paced 500/s | 4377 | 4377 | 0 | 0 | 5623 | 219 | 219 | 2214.4 | 3843.3 | 5126.8 | 52.0 |
| A single row | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 322 | 210 | 91.3 | 717.1 | 1103.9 | 31.8 |
| B 8 buckets | 13 units over 8 buckets | 228 | 13 | 215 | 0 | 0 | 402 | 23 | 34.6 | 67.6 | 100.7 | 0.6 |
| B 8 buckets | capacity, 64 workers | 18764 | 18764 | 0 | 0 | 0 | 931 | 931 | 26.4 | 268.3 | 700.9 | 43.8 |
| B 8 buckets | paced 500/s | 10000 | 10000 | 0 | 0 | 0 | 500 | 500 | 8.4 | 16.6 | 22.9 | 1.7 |
| B 8 buckets | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 777 | 508 | 47.2 | 271.0 | 767.0 | 31.2 |
| C Redis counter | C: counter lost at 50% | 3063 | 2000 | 1063 | 0 | 0 | 5226 | 3412 | 12.6 | 23.9 | 45.5 | 0.0 |
| C Redis counter | capacity, 64 workers | 74665 | 74665 | 0 | 0 | 0 | 3729 | 3729 | 16.2 | 26.8 | 39.8 | 0.1 |
| C Redis counter | paced 500/s | 9999 | 9999 | 0 | 0 | 0 | 500 | 500 | 5.7 | 7.1 | 9.5 | 0.0 |
| C Redis counter | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 5552 | 3625 | 13.1 | 22.5 | 26.4 | 0.0 |
| D single writer | capacity, 64 workers | 83057 | 83057 | 0 | 0 | 0 | 4148 | 4148 | 14.7 | 18.9 | 26.1 | 0.0 |
| D single writer | paced 500/s | 9993 | 9993 | 0 | 0 | 0 | 500 | 500 | 8.3 | 15.0 | 21.0 | 0.0 |
| D single writer | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 4952 | 3234 | 17.6 | 24.9 | 27.3 | 0.0 |

## Notes

- C counter loss at 50%: 2000 reserved of 2000, oversold 0 (bound: 64 workers in flight).
