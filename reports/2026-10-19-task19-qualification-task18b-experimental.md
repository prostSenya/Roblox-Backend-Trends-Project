# Task 19 qualification + Task 18/B experimental candidate lifecycle

**Date:** 2026-10-19. **Status:** implemented in source for offline/local acceptance, **not accepted** and **candidate scheduler disabled by default**. This patch does not perform live Roblox Search/Recommendations.

## Why this slice

A retained candidate is not an observed game. Previous Task 19 deliberately returned `QualificationStatus=undetermined`. This slice adds a transparent, versioned *experimental* threshold policy to the existing read-only growth report, and an opt-in stateful handoff for catalogue candidates. It does not silently turn the goal of a 10,000–50,000 candidate catalogue into a promise of 10,000 games measured every six hours.

## Qualification policy: `roblox-qualification-v1-experimental`

- Compare the sampled mean of the most recent *complete* 24 h CCU window to the previous complete 24 h. A CCU rise requires >=50% mean increase (or a zero previous mean), >=10 CCU absolute mean increase, mean >=10 CCU, and >=3 independent readings in the current 24 h each >=10 above the previous mean. A single spike is not confirmed.
- Independently compare actual Visits per 24 h from two complete, comparable daily periods (not the percentage growth of the cumulative Visits counter). A Visits-rate rise requires >=35% rate growth or a zero preceding rate, an increase of >=30 Visits/day and a recent rate >=50 Visits/day, and at least two separate six-hour Visit increments >=7.5 (30/4) to reject a single bulk spike.
- Either confirmed signal yields `rising`. No invented combined score, and no 100-CCU lower bound.
- `stable_low` requires a complete 1/3/7 d history for *both* metrics, valid 2-day evidence for checking growth, no confirmed rise, CCU sampled mean <=20 in 1/3/7 d and Visits/day <=100 in 1/3/7 d. Anything missing, stale, conflicted or reset does not justify calling a game stagnant.
- Otherwise `undetermined` or `observed_not_rising`. `undetermined` is not zero, and `observed_not_rising` is not the same as eligible for reserve.
- The analytic policy is explicitly experimental, with a separate version from the underlying `roblox-growth-observation-v1-draft` 1/3/7-day calculator. These product thresholds **must be calibrated** on real samples before production enablement.

## Candidate lifecycle: `candidate-observation-v1-experimental`

1. A retained `discovery_origins` UniverseId is considered *eligible* only while at least one fact is not expired. Provenance survives overlap and duplicates; a distinct candidate is enqueued at most once per current six-hour UTC slot regardless of origin count.
2. `active`: collect every 6 h. **No history/partial history remains active**, subject to an explicit scheduler capacity/deferred state.
3. `reserve`: after sufficient comparable low-activity history, collect every 24 h. A *coarse* new CCU jump or visits-rate increase triggers `probe` but **never directly confirms growth**.
4. `probe`: collect every 6 h for up to 72 h; return to `active` if either strict signal is confirmed. If no rise is confirmed and both metrics have valid daily windows, return to `reserve`. Failure/stale samples keep `probe` uncertain.
5. Legacy Charts Top Trending / Up-and-Coming monitoring **retains priority**. Actual `roblox_chart_tracking_snapshots` ownership causes the candidate scheduler to mark `charts` but **never enqueue another measurement** for it. Genre-only Charts and Search-/Recommendations-only candidates remain eligible for the new handoff.
6. One transaction under PostgreSQL advisory lock persists new job(s) and immutable state snapshots. At most **32 due candidates examined** and **8 candidate jobs enqueued per five-minute tick**. Excess due work is *deferred* and reselected on the next tick, not silently acknowledged. These are initial safety ceilings, not verified quotas.
7. `candidate_monitor_snapshots` are immutable, 45-day retained rows. Mode changes never extend old row TTL. Lookup and cleanup both enforce expiry. No cascade to `game_observations` or `discovery_origins`.
8. API: `GET /api/v1/monitoring/candidates/status` shows eligible/active/reserve/probe/charts-owned and due/deferred counts. `GET /api/v1/monitoring/candidates/games/{universeId}` shows retained origins, mode/reason/policy, next-due and latest observed snapshot. `GET /api/v1/roblox/growth/games/{universeId}` now also includes structured experimental qualification.

## Gating / limitations

- **OFF by default.** After migrations and local acceptance, the scheduler can be separately enabled using `Worker__EnableCatalogMonitoring=true` in the worker process. The API reads `Worker__EnableCatalogMonitoring`; its field indicates local API configuration, **not proof** that the worker process is alive. Do not enable for mass collection until shared Charts/Search/Recommendations budgets and actual Roblox API/legal constraints are verified.
- Existing Charts 18/A remains unchanged. Its 1,000-game cap and its still-open obligation to confirm comparable absence are NOT solved by this extension; the new scheduling capacity is an independent cap, **not a guaranteed 6 h SLA** for all retained candidates.
- No global rate-limiter enforcement between Charts collection and catalogue measurements; this is a release gate. The new 8-jobs/tick ceiling is not a substitute for route quotas, retries or provider RateLimit handling.
- Queue / frontend data cannot claim candidates whose measurements are not yet completed. The per-game status reports the latest *observed* timestamp; it does not claim that an enqueued job succeeded.
- History visibility remains at most 45 days. When evidence expires, candidate eligibility disappears even if a snapshot remains for cleanup. Old jobs/observations preserve their own independent retention semantics.
- `GetStatusAsync` aggregates live origins and snapshots; query plan / performance for 10k–50k candidates needs EXPLAIN and load test. Status `DeferredGames` is a lower-bound instantaneous approximation (`due - 8`), not a full accounting of worker capacity.
- Task 19's requested **cohort-wide qualified count** is not implemented: the endpoint still requires a defined retained scope, an as-of cutoff, a complete/unknown denominator, and bounded aggregation. Never report an `approved=0` count from missing data.
- Task 18/B is **not production-complete** without baseline .NET 10 build, fake-clock unit tests, PostgreSQL concurrency/restart/expiry tests, real six-hour history, shared source quotas and policy calibration.

## Verification

- `node --test tests/ui/data.test.mjs` — **10/10 passed** (legacy UI regression only).
- Added `GameQualificationEvaluatorTests` and `CandidateMonitoringTests` with low-history, CCU spike, Visits-only recovery, deduped origins, bounded scheduling, genre-only Charts and Charts-owned cases. **NOT executed** in this environment because .NET SDK and PostgreSQL are unavailable.
- `scripts/Test-CandidateMonitoring.ps1` performs .NET 10 restore/build/unit tests and optional PostgreSQL tests with `ROBLOX_TRENDS_TEST_CONNECTION` set to a disposable-db-authorized connection. `scripts/Test-GameGrowth.ps1` retains the first Task 19 test set.
- Before applying migrations: backup DB. Existing deployments use `src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql`; do not assume migrations run automatically at API startup. Test on an independent PostgreSQL DB first.

## Remaining acceptance actions

1. Build the entire solution and execute the new tests on Windows with .NET 10 SDK; fix compile/PG defects before enabling the feature.
2. Run a source-neutral ingestion (Search-only, recommendation-only, genre-only, overlap and Charts-owned), verify one job/slot and retry/lease behavior; stress overlapping schedulers and validate 45-day retention.
3. Use several weeks of real 6-hour samples to tune thresholds, show rise / low / indeterminate examples, and validate probe returns from 24-hour reserve sampling.
4. Coordinate provider quotas across Charts and candidate collection using PostgreSQL budget, status/deferred transparency, request cancel/Retry-After, then deliberately opt in.
5. Later implement the Task 19 / 32 retained cohort qualified-count contract (complete vs unknown population) and richer client presentation.
