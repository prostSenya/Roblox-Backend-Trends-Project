> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# Task 41 — Shared Roblox HTTP budget and retained qualification count

**Status: local runtime verified in Tasks 47–49; wider acceptance remains open (19 October 2026).** Scope: backend only, no automatic activation of Search/Recommendations. The packaged local launcher now enables candidate monitoring and shared HTTP budget for the user's requested automatic monitoring; separate backend-host defaults remain opt-in. [Current evidence](../reports/2026-10-19-automatic-monitoring.md): full PostgreSQL 190/190, all runtime roles, real collection/history. Multi-process contention/load/threshold calibration gates below are not replaced by this first local run.

## Problem and result

Charts pages and the `games.roblox.com/v1/games` source previously used independent network throttles. When candidate monitoring is enabled, two workers can exceed the intended global request cadence without coordinating. Separately, the retained catalogue exposed no bounded, honest count of analytically qualified games.

The implementation provides an **opt-in** PostgreSQL HTTP egress budget for BOTH existing Roblox HTTP adapters and a **read-only fresh lower-bound** qualification API. Genre-only Charts discoveries are already imported into `discovery_origins` and eligible for candidate scheduling; the new count exposes the confirmed genre provenance rather than inventing game classifications.

## Implemented in source

- [x] Both `RobloxSourceAdapter` and `RobloxChartsSourceAdapter` register a shared HTTP handler when `Roblox:SharedBudget:Enabled=true`. One route/scope, one PostgreSQL transactional permit per outgoing HTTP attempt, including retries. Existing local Charts throttle remains as an extra conservative delay.
- [x] A normal 2.5s spacing can be awaited briefly; long quota deferrals fail before network dispatch. HTTP 429 and valid rate-limit reset headers write shared cooldown; failed DB budget reservation **fails closed**.
- [x] `shared_rate_limited` and `shared_budget_unavailable` become retryable collection-job reasons; both Charts paths return explicit partial/failure reasons.
- [x] Worker configuration refuses `Worker:EnableCatalogMonitoring=true` unless the global Roblox budget flag is also enabled. New flag defaults OFF to preserve acceptance gates.
- [x] New `GET /api/v1/monitoring/candidates/qualification` counts distinct live retained candidates, fresh qualified rising decisions, fresh evaluated non-rising decisions, unknown/stale, genre-provenance candidates. Missing evidence is never reported as zero growth. No runtime recalculation of 50k histories.
- [x] No new PostgreSQL tables: reuses Task 29 `discovery_route_budgets`, Task 27 `discovery_origins`, Task 18/B `candidate_monitor_snapshots` and existing observations. Tests target separate HTTP clients, 429 cooldown, prohibited hosts and unknown candidates.

## Acceptance still open

- [x] .NET 10 build and focused tests on Windows: full PostgreSQL 190/190 in Task 48, including SharedBudget and worker-loop integration; API/worker Release publish successful. Other gates below remain open.
- [ ] PostgreSQL test fixture under `ROBLOX_TRENDS_TEST_CONNECTION` against an isolated disposable DB, including contention across independent processes, lease/retry and expiry.
- [ ] Confirm existing Charts scripts and genre-only discovery follow-up on the same installation with a 6-hour observation timeline.
- [ ] Load test 10k–50k retained candidates; inspect the query plan for qualification counts and ensure acceptable latency.
- [ ] Verify actual Roblox rate-limit contracts and platform terms before any large unattended collection. Numeric defaults (24/min, 2.5s) are a **local conservative policy hypothesis**, NOT official provider limits.
- [ ] Calibrate Task 19 qualification thresholds from real data before treating rising as a reliable launch signal.

## Configuration and validation

Both API and collection workers should share **the same** database and flag `Roblox__SharedBudget__Enabled=true`, otherwise the all-worker guarantee does not hold. Optional settings are `Roblox__SharedBudget__RequestsPerMinute=24` and `Roblox__SharedBudget__MinimumIntervalMs=2500` (strict bounds). Candidate monitoring remains separately off until explicitly enabled. New routes are not added to live network workers.

Run `scripts/Test-SharedRobloxBudget.ps1` with .NET 10 and a disposable PostgreSQL test connection. Then verify genre-only origins appear in `/api/v1/monitoring/candidates/qualification` and that a particular such Universe ID receives one candidate collection job when the scheduler is deliberately opted in. Avoid using production DB for tests.

Dependencies: [Task 18](TASK_18_LOCAL_MONITORING.md), [Task 19](TASK_19_ROBLOX_GROWTH.md), [Task 27](TASK_27_DISCOVERY_CATALOG.md), [Task 29](TASK_29_DISCOVERY_WORK_QUEUE.md), [Task 32](TASK_32_DISCOVERY_API_ACCEPTANCE.md).
