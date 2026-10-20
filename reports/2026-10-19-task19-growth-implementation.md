# Task 19 — first implementation slice (2026-10-19)

## Scope delivered in source

- New pure calculator, `GameGrowthCalculator` with separate 1/3/7-day values for CCU (`concurrent_players`) and cumulative Visits (`count`); no external sources or synthetic samples.
- Existing metric records are read as timestamped observations from PostgreSQL with the current retention filter. No schema changes, no migrations, no synthetic backfill, no mutation of existing analysis snapshots.
- A single observation exposes only current value. Two observations expose actual-point-to-point duration/delta (if consistent); a named 1/3/7-day result requires a fresh latest value and a baseline near the desired anchor, adequate coverage, no excessive holes and no contradictory readings.
- CCU: signed endpoint delta and percent, sampled mean over available six-hour slots (not unique users, retention or true continuous time-average). Visits: cumulative delta, percent of cumulative baseline, normalized visits/day; compared normalized visits/day versus preceding equal-length window only with sufficient older history. Simple visits percentage is **not** velocity acceleration.
- Explicit `zero_baseline`, `latest_stale`, `baseline_outside_tolerance`, `interior_gap`, `insufficient_slot_coverage`, `conflicting_observations`, `counter_reset`, `previous_window_insufficient` and related reason codes. No null-to-zero substitution.
- New read-only API: `/api/v1/roblox/growth/games/{universeId}`, `/games/{universeId}/history`, `/rankings` (prefix `/api/v1/roblox/growth`). History is bounded (limit ≤ 100) with `(ObservedAtUtc, Id)` cursor; rankings page size ≤ 50 and reject >10k candidate-cohort size with an explicit `capacity_exceeded` status and no misleading partial rank.
- `PolicyVersion = roblox-growth-observation-v1-draft`; output timestamps and sample counts facilitate reproducible UI reads.

## Candidate temporal parameters (not yet product-approved)

| Parameter | Value | Rationale |
|---|---:|---|
| Windows | 1, 3, 7 days | Independent comparisons, not two-week prerequisite for 7d change |
| Maximum age of the latest value | 8 hours | 6h collection + 2h slack |
| Baseline tolerance | ±3 hours | Half of six-hour cadence |
| Maximum interior gap | 9 hours | 6h cadence + 3h slack |
| Minimum six-hour-slot coverage | 75% | Initial conservative completeness threshold |
| Older history for comparing two rates | 2 × selected window | For 7d acceleration only; basic 7d delta needs 7d |

Window anchors are relative to the **latest actual observation**, not wall-clock as-of. `AsOfUtc` is the read cutoff, and may be supplied for deterministic recomputation; retention is still enforced at request time. Six-hour-slot coverage is `unique occupied UTC six-hour buckets` in the period divided by expected buckets; it does not measure continuous play. Period results are returned as `complete`, `partial`, `insufficient`; `change` remains null for partial/insufficient 1/3/7-day windows even when other samples exist. `sincePreviousSample` remains the factual interval-to-interval display value.

## Deliberately not completed

- A versioned **analytical qualification** or 18/B reserve/rejoin rule: numeric CCU/Visits growth thresholds, minimum active observation volume, and anti-one-spike confirmation criteria have not been approved. API says `QualificationStatus=undetermined`, not `false` and not a fabricated count. The second count in Task 32 remains unknown.
- Comparison of sampled CCU means across two equal-length windows is not yet implemented; sampled mean within an individual window is available.
- UI charts and cohort-wide unbounded rankings beyond 10k measured games; no automatic selection/promotions.
- No new PostgreSQL index added; inspect EXPLAIN on real-scale data before increasing the ranking capacity.

## Actual verification in this environment

- `node --test tests/ui/data.test.mjs`: 10/10 passed (legacy UI regressions).
- Added growth calculator unit tests and PostgreSQL/HTTP integration tests; not executed because .NET SDK and PostgreSQL are unavailable here.
- Script `scripts/Test-GameGrowth.ps1` provides reproducible Windows build and targeted test commands. The script requires an independently configured disposable PostgreSQL test connection with permission to create/drop a disposable database.

## Acceptance remaining

1. Windows `.NET 10` build and both new test suites.
2. PostgreSQL/Npgsql translation, cursor tie handling, 45-day retention invisibility and API validation.
3. Cross-check the temporal tolerances and selection policy with real six-hour collection cadence; historical gaps must remain visible, not backfilled.
4. Validate ranking performance with expected cohort sizes and ensure the proposed thresholds are approved before reserve/return logic in Task 18/B.
