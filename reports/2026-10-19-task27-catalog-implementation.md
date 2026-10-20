# Task 27 — retained discovery catalog: implementation notes (2026-10-19)

## Actual status

Source code, additive EF migration, idempotent `deploy.sql`, automatic atomic indexing of future Charts completions, scheduler replay of retained historical Charts runs, source-neutral ingestion, reads, expiry cleanup and PostgreSQL regression tests are prepared. **C# build, PG integration and migration upgrade/downgrade are not verified in this environment** (no .NET SDK/PostgreSQL). The UI tests were rerun: 10 passed. Task 23/A live acceptance and Task 26 provider/terms gates remain open.

## Identity, incarnation and retention

- `discovery_origins` is the canonical set of confirmed retained findings. Its immutable `origin_key` (SHA-256 from run/sort/UniverseId for Charts) deduplicates retries. Future Search and recommendation adapters must construct stable unique keys for each independent work result and path; graph path, depth and seed are nullable until known.
- Candidate identity is `UniverseId`. `discovery_candidates` stores the current incarnation's first persistence and expiry, but **is not a parent** of evidence or metadata. Candidates are queried by grouping **live origins** so evidence can remain visible if the candidate-index row expires before younger origins. Expired candidate rows are *deleted* before insertion of a new incarnation; timestamps are never rewritten on old rows.
- Origins are never updated. Their expiry is the minimum of 45 days after original fetch, 45 days after insert, and supplied source/run expiry. Source-side historical facts are never re-stamped as current data. Only confirmed retained evidence enters the first/last-seen aggregation. When a chart has no fetch timestamp, the run's completedAt is used as the confirmed end-of-run detection bound with `FetchedTimeBasis=run_completed_at_utc` in evidence; it is not misrepresented as an actual HTTP fetch timestamp.
- `discovery_catalog_imports` is a per-run checkpoint and expires no later than its immutable Charts run, never lifetime deduplication. All three new tables have a 45-day retention CHECK, cleanup, and no cascade foreign keys to other retained tables. Source-neutral input can supply `sourceExpiresAtUtc`.
- `firstSeenAtUtc` / `lastSeenAtUtc` are computed from *currently retained origins*, not claimed to represent all time. `firstEvidencePersistedAtUtc` and nullable `candidatePersistedAtUtc` are separate read fields. `newlySeenWithinRetainedEvidence` counts games whose **earliest currently retained** origin is in `[fromUtc, untilUtc)`; as old evidence expires that number can change. Missing/expired evidence is not zero CCU, and disappearance from a slice never deletes origins.

## Transaction and replay semantics

- `PostgresRobloxDiscoveryRunStore.SaveAndCompleteAsync` now indexes memberships and run import checkpoint inside the **same job-fenced transaction** as immutable run persistence and completed job status. An error rolls the whole completion back. Existing `Games`/`GameObservations` are not touched.
- `PostgresDiscoveryCatalog.ImportRetainedChartsAsync(maximumRuns)` imports at most 50 already persisted live runs per invocation without changing old JSON; the existing scheduler runs a batch of 20. It does *not* schedule CCU collection of catalog candidates: 18/B must implement that separately.
- One source-neutral `IngestAsync` batch accepts at most 2,000 provenances and writes immutable origins and candidate index in a database transaction. The unique origin key and run checkpoint handle concurrency and at-least-once retries. It has no network provider calls; 30 and 31 are still gated on 26 and 29.
- Source-specific claimed genre (chart `sortGenre`) is stored separately from the game's own `Genre`/`GenreL2`; source requested and applied contexts are separate JSON values. Null metadata is unknown.

## Schema and deployment

- EF migration: `20261019140000_DiscoveryRetainedCatalog` (raw-SQL-managed tables, intentionally absent from EF's existing tracked entity model snapshot).
- Update existing PostgreSQL with the **full updated** `src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql` before starting an updated API or worker. The app does **not** automatically migrate; `Build-Release.cmd` packages this SQL. Do not apply on production without a backup/maintenance plan.
- Future migrations that add EF entities for these raw-SQL-managed catalog tables must intentionally coordinate mapping to avoid generating duplicate `CREATE TABLE` statements.

## Required verification on Windows

1. Stop API/workers and back up the local database. Run `scripts/Apply-LocalMigrations.ps1 -Confirm` (or the existing launcher SQL deployment) against the intended DB and check the migration-history row, table/indexes/triggers.
2. Run `scripts/Test-DiscoveryCatalog.ps1` (uses a **disposable test database**, requires `ROBLOX_TRENDS_TEST_CONNECTION`). Confirm build and all relevant tests pass.
3. Run one bounded legacy/v2 Charts job and verify one catalog candidate for a repeated UniverseId, all memberships preserved, immutable run unchanged. Restart scheduler and verify 20-run replay batches/checkpoints without duplicated origins. Inspect near-expiry cases; check no writes to game observations.
4. Verify existing 23/A genre tests, rate limits, and real 16-sort smoke separately. No live Roblox Search/recommendations worker is enabled by Task 27.

## Still open

- PostgreSQL concurrency, migration upgrade from a real deployed DB, clock/expiry boundaries, and restart checks are unverified until local tests actually run.
- A public paginated API, source-specific Search/recommendation integration, durable work queue/quotas and live provider access belong to Tasks 29–32.
- Daily CCU measurement and active/reserve policy belong to 18/A → 19 → 18/B. The analytical-quality counter is **unknown**, not the retained candidate count.
