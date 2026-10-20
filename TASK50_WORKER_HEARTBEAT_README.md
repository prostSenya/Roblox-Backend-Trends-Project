# Task 50 — Worker heartbeat producer (backend phase)

Date: 2026-10-20. **Code prepared; not compiled, migrated, or runtime-tested.**

## What changed

- `WorkerHeartbeatReporter` is a separate `BackgroundService` for continuously running roles (`collection`, `scheduler`, `cleanup`, `analysis`, `export`), not for `*_once` jobs. It records a process-incarnation GUID, role/source, database-stamped pulse every **20 seconds**, cycle vs successful useful work, and a closed set of safe error codes.
- Idle collectors still produce pulses. Scheduler with all schedules paused still reports a successful *control loop*, not a successful collection. Cleanup marks work only if it deleted rows. Collection/analysis/export mark work only when the handler returns ownership-confirmed completion. The observation timestamp is **unknown** until an observation-specific link is instrumented.
- `monitoring_worker_heartbeats` is an additive PostgreSQL table with one row per incarnation; active pulses extend the *current-state row's* 45-day expiry. Retention cleanup removes inactive expired rows. A crash leaves an overdue pulse; graceful shutdown records `stopped_at_utc` best effort. A stopped incarnation cannot be reactivated by delayed pulses.
- `GET /api/v1/monitoring/runtime` reads the retained facts without external HTTP calls or process discovery. `running` requires a fresh heartbeat (threshold **90 seconds**), `stale` means overdue **heartbeat**, not proven process death; `stopped` means confirmed graceful shutdown. It reports `lastSuccessfulCycleUtc`, `lastSuccessfulWorkUtc`, `heartbeatAgeSeconds`, `lastErrorCode`, `instanceId`, `startedAtUtc` and `readiness` independent of measurement freshness. All server time fields are UTC.
- Server still lacks an authoritative expected-role/owner-host inventory. Missing roles remain `unknown`, not `missing`; multiple running scheduler instances are observed but not killed or unconditionally called a conflict. API processing only proves API liveness, not worker work.
- Manual `alerts_once`, Scheduler settings and Task 56 incident rules are **unchanged**. Worker heartbeat evidence can support future **overdue-heartbeat** incident rules, but it cannot prove a Roblox outage. No Discord/email notifications.

## Files / integration

- New application contract `src/Roblox.Trends.Application/Monitoring/IWorkerHeartbeatStore.cs`.
- New PostgreSQL implementation `PostgresWorkerHeartbeatStore.cs`, registered in `PersistenceRegistration.cs`.
- New worker state and hosted reporter, hooked into `TrendWorker` and `Worker/Program.cs`.
- Runtime report `MonitoringRuntimeComponent` retains its original positional constructor and adds optional properties, preserving old consumer reads.
- Migration `20261020234500_WorkerHeartbeats`, mirrored in `Migrations/deploy.sql`; `PostgresRetentionCleanup.cs` includes this table.
- `/api/v1/monitoring/runtime` now performs the same readiness check as other monitoring endpoints. Like Tasks 50–56 APIs, it stays loopback-only for the local desktop profile; do not expose it remotely without auth/profile isolation.

## Migration and compatibility gate

Apply *all pending migrations* through the project's standard process on a test DB after backup, **before starting workers or updating the API**. Without this migration `runtime` will fail and the reporter will log unsuccessful pulse writes; those errors are not a proof the worker is dead.

## Still open

1. Owner/host capabilities and authoritative expected roles for actual `missing` diagnosis; profile isolation and remote access security.
2. Source-scoped observation freshness and next due timestamps, not inferred from a pulse.
3. Durable independent error-rate, rate-limit, quota and heartbeat alerts (Task 56 extension), with real evidence for resolution.
4. Build and tests, EF migrations on PostgreSQL, idle/pause/stop/crash/restart/clock-skew runtime scenarios, 45-day cleanup, duplicate scheduler scenario, UI integration and load validation. **None performed in this step per user's request.**

## Static checks actually performed

New and modified file presence, links between DI/reporting/schema/API/retention, migration ID and duplicate deploy marker, diff archive integrity. This does not establish .NET/SQL correctness.
