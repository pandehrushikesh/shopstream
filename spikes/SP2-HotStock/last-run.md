# SP-2 last run

Run: 2026-11-29 10:23:31Z. Scenario duration 20 s. CPUs: 16. Docker containers on the same machine as the load generator.

| Strategy | Scenario | Attempts | Reserved | Rejected | Errors | Dropped | Attempts/s | Reserved/s | p50 ms | p95 ms | p99 ms | Avg lock waiters |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| A single row | A diagnostic: synchronous_commit=off (never for production) | 3233 | 3233 | 0 | 0 | 0 | 211 | 211 | 216.2 | 879.6 | 1286.8 | 29.6 |
| A single row | capacity, 64 workers | 4073 | 4073 | 0 | 0 | 0 | 200 | 200 | 223.0 | 939.2 | 1446.6 | 31.0 |
| A single row | paced 500/s | 4062 | 4062 | 0 | 0 | 5933 | 203 | 203 | 2425.6 | 4294.8 | 5485.9 | 45.6 |
| A single row | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 315 | 205 | 105.3 | 741.3 | 1295.1 | 30.0 |
| B 8 buckets | 13 units over 8 buckets | 228 | 13 | 215 | 0 | 0 | 418 | 24 | 33.2 | 61.0 | 134.0 | 1.8 |
| B 8 buckets | capacity, 64 workers | 19079 | 19079 | 0 | 0 | 0 | 948 | 948 | 26.1 | 262.8 | 679.5 | 42.4 |
| B 8 buckets | paced 500/s | 9999 | 9999 | 0 | 0 | 0 | 500 | 500 | 8.4 | 16.9 | 23.2 | 2.5 |
| B 8 buckets | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 757 | 494 | 49.8 | 242.5 | 779.1 | 33.9 |
| C Redis counter | C: counter lost at 50% | 2363 | 2000 | 363 | 0 | 0 | 3929 | 3326 | 15.9 | 29.2 | 46.8 | 0.0 |
| C Redis counter | capacity, 64 workers | 76259 | 76259 | 0 | 0 | 0 | 3810 | 3810 | 15.9 | 26.5 | 38.0 | 0.0 |
| C Redis counter | paced 500/s | 9997 | 9997 | 0 | 0 | 0 | 500 | 500 | 5.8 | 7.2 | 10.0 | 0.0 |
| C Redis counter | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 5279 | 3447 | 13.3 | 25.2 | 33.3 | 0.0 |
| D single writer | capacity, 64 workers | 83083 | 83083 | 0 | 0 | 0 | 4151 | 4151 | 14.8 | 18.9 | 23.8 | 0.0 |
| D single writer | paced 500/s | 9999 | 9999 | 0 | 0 | 0 | 500 | 500 | 8.5 | 15.6 | 19.6 | 0.0 |
| D single writer | sell-out of 2000, 64 workers | 3063 | 2000 | 1063 | 0 | 0 | 5286 | 3451 | 16.5 | 21.5 | 23.9 | 0.0 |

## Notes

- B 8 buckets: 500/s criterion MET (500 reserved/s, 0 attempts dropped, p95 16.9 ms).
- D single writer: 500/s criterion MET (500 reserved/s, 0 attempts dropped, p95 15.6 ms).
- C Redis counter: 500/s criterion MET (500 reserved/s, 0 attempts dropped, p95 7.2 ms).
- A single row: 500/s criterion NOT MET (203 reserved/s, 5933 attempts dropped, p95 4294.8 ms).
- A: one reservation alone takes p50 7.2 ms (about 138/s if serialised). With synchronous_commit=off the same strategy does 211/s.
- C counter loss at 50%, 20 trials with 64 workers: oversold units per trial = [0, 1, 25, 1, 11, 42, 1, 5, 12, 8, 28, 24, 10, 11, 18, 1, 2, 5, 51, 1], max 51.
