# Task 31/B — late multi-root path propagation (2026-10-19)

## Changes

- `DiscoveryPathContinuationProjector` derives child work from retained `UniverseId` page results independently for each root/path. A game that creates an ancestry cycle on root A can still be traversed on root B. Hop bounds 0–3, finite branching (8), cap detection and original pagination are retained; no depth/identity inference from Place IDs.
- `PostgresDiscoveryWorkQueue.CompletePageAsync` materializes evidence and enqueues continuations for *every* path that arrived before the first completion, atomically with the page/job checkpoint.
- `base_continuations_json` persists the original page's continuation templates. Adding a late path to a previously completed node immediately materializes evidence, while leaving the new path's propagation status pending (no child network refetch).
- `ProcessPendingPathReplaysAsync(1..100)` replays late paths in bounded, transactional iterations, without recursion or HTTP. One replay can schedule another completed node's path for a future batch. Both replay progress and child jobs survive process death; repeated invocation is idempotent. Original job/page identity remains shared across roots.
- Existing scheduler processes at most four batches of 32 pending paths per schedule tick. This is database-only work; it does **not** activate Search or Recommendations transport. `ReadPlanStatusAsync` exposes `PendingPathReplays` for diagnosis.
- EF migration `20261019180000_DiscoveryPathReplay` AND manual `Migrations/deploy.sql` are updated; old schemas require migration *before* running the new scheduler. The migration marks preexisting completed paths as propagated, because their continuation templates were never persisted and cannot be reconstructed in full. New bounded plans are required to restore those historical relationships.

## Files and tests

- `tests/Roblox.Trends.Tests/DiscoveryPathContinuationProjectorTests.cs`: per-root cycles, late shallower depth, pagination identity.
- `tests/Roblox.Trends.Persistence.Tests/DiscoveryLatePathReplayTests.cs`: first path 100→200→400→500, then late 300→200, restart between stages, replay 300→200→400→500, independent cycle 300→200→100, unchanged original network jobs, pending replay counts.
- Updated scripts: `scripts/Test-DiscoverySourcesOffline.ps1`, `scripts/Test-DiscoverySourcesIntegration.ps1`, `scripts/Test-DiscoveryFrontier.ps1`.

## Validation at authoring time

- `node --test tests/ui/data.test.mjs`: 10 passed, 0 failed.
- ZIP integrity and source/static inspections: performed.
- `.NET build`, xUnit, PostgreSQL integration, migration on an existing database: **NOT run** (required runtime unavailable). All new tests need to run on user's Windows machine.
- Provider response shapes/cursors/access policies: **not verified live**. No HTTP source workers enabled. Roblox official reference documents the no-cookie GET Recommendations endpoint but doesn't verify response JSON structure. Search endpoint is published in official DevForum, while response details remain candidates.

## Acceptance order (after installing cumulative patch)

1. Back up repo and PostgreSQL. Overlay the cumulative patch at the project root; confirm file versions.
2. `pwsh ./scripts/Test-DiscoverySourcesOffline.ps1` (new pure continuation projector tests).
3. `pwsh ./scripts/Test-DiscoveryFrontier.ps1` and `pwsh ./scripts/Test-DiscoverySourcesIntegration.ps1` with a dedicated `ROBLOX_TRENDS_TEST_CONNECTION` that can create **disposable** databases. The fixture creates/deletes `trends_test_*`; it must not point at a production/admin database with unsafe privileges.
4. Apply tested migrations to the *real* local DB using the established `deploy.sql` workflow before restarting the scheduler. Check read-only plan status and pending counts.
5. Only after consent/permission, schema and rate-budget validation: a bounded live Search/Recommendations test. Do not activate bulk collection or bypass limits.

## Still open

- Acceptance of real Roblox Search/Recommendation contracts and semantics; legitimate usage assessment; shared quota with Charts; HTTP worker/error policy (including 429/Retry-After).
- Task 18/A, 19, 23/B and 18/B: time-series monitoring, detection of growth, active/reserve lifecycle. No evidence of achieving 10k distinct Universe IDs yet.
- Any full Windows backend/database/UI system integration tests, and server rollout.
