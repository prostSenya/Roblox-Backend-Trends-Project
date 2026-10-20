# Task 50/56 — expiring expected-worker hints and retained observation freshness (phase 4)

Date: 2026-10-20. **Source-only prepared; not compiled, not exercised against PostgreSQL.** Applies on top of `RobloxTrends_Task56_AutomaticEvaluator_SOURCES.zip`. No migration, no change to collection, Scheduler, API providers, alerts evaluator, retention or Windows client.

## What has been added

1. **Task 50: explicit expected-role declarations in API process configuration.** `Monitoring:ExpectedWorkers:{index}:{Role,SourceId?,ExpiresAtUtc}`. Roles: `collection`, `scheduler`, `cleanup`, `analysis`, `export`; SourceId only for `collection`. Hard limit 20 distinct declarations, UTC expiry within seven days, reject invalid input early. A declaration is an operator assertion, *not* an attested host/launcher process inventory. Each unexpired declaration is visible as `Expected=true`, `ExpectationReason=operator_declared_owner_not_attested`, `ExpectationExpiresAtUtc`. If no matching heartbeat exists, the row is `processState=unknown` and `evidenceKind=operator_declaration_only`, **never `missing`**. A matching retained incarnation keeps its independent heartbeat-based state (`running/stale/stopped`). Expired declarations are not active and contribute the partial reason `expected_worker_declarations_expired`; no automatic inference of stopped or absent process. `api` is still the only directly observed request-bound role.
2. **Task 51/56: retained observation freshness read API** `GET /api/v1/monitoring/measurements/freshness?mode=active&limit=50&afterUniverseId=...` (all parameters optional). The query chooses the newest currently retained `candidate_monitor_snapshots` row **before** filtering modes, avoiding old `active` snapshots coming back after a switch to `reserve`. Returns one `UniverseId` per row, mode, latest retained snapshot, `NextSchedulerCheckAtUtc`, `SchedulerCheckpointState`, actual latest observed CCU and Visits timestamps, age in hours, `ObservationFreshnessState`, reason. Bounded keyset of 1–100 (default 50); `NextAfterUniverseId` allows the next page; cursor is a simple UniverseId marker, not a cryptographic frozen snapshot. Clock/version and retention limitations are explicit.
3. Uses `GameGrowthPolicy.MaximumLatestAgeHours` (currently 8 hours) to label recently measured vs old retained evidence. **This is a growth-window freshness threshold, not a guaranteed measurement SLA.** `candidate_monitor_snapshots.next_due_at_utc` is a **scheduler decision/checkpoint**, not a successful-observation deadline, so passing it creates `scheduler_checkpoint_passed_unverified`, **not an alert**. A stale timestamp or missing retained point does not prove collection failure. Task 56 evaluator is deliberately unchanged.

## Example local API process config (PowerShell)

Set only after verifying the local host actually intends to run these roles. Use a UTC expiry no more than seven days ahead of process startup:

```powershell
$env:Monitoring__ExpectedWorkers__0__Role='collection'
$env:Monitoring__ExpectedWorkers__0__SourceId='roblox'
$env:Monitoring__ExpectedWorkers__0__ExpiresAtUtc=([DateTime]::UtcNow.AddHours(2).ToString('yyyy-MM-ddTHH:mm:ssZ'))
$env:Monitoring__ExpectedWorkers__1__Role='scheduler'
$env:Monitoring__ExpectedWorkers__1__ExpiresAtUtc=([DateTime]::UtcNow.AddHours(2).ToString('yyyy-MM-ddTHH:mm:ssZ'))
```

Restart **API** for updated declarations. Their TTL is not refreshed automatically; expired hints revert to unverified. No `missing` incident is generated because the actual launcher is not included in this source-only package and no authoritative owner heartbeat/child inventory exists. Do not use config as a substitute for launcher attestation.

## Read endpoints and semantics

- `GET /api/v1/monitoring/runtime` — existing endpoint, additive fields in `MonitoringRuntimeComponent`: `ExpectationReason`, `ExpectationExpiresAtUtc`; only `Expected` changes from null to true where explicitly declared. `Coverage=partial` remains. No process-kill or restart operation.
- `GET /api/v1/monitoring/measurements/freshness` — local-only read endpoint, uses saved PostgreSQL data only; it does not claim/queue any work, generate incidents, or contact Roblox. Query modes: `active`, `reserve`, `probe`, `charts`, absent for all. 1..100 limit; cursor is a strictly positive UniverseId. Response explicitly states observation and scheduler evidence have different meanings.
- Alert APIs and rules (`terminal_job_failure`, `expired_job_lease`, `stale_worker_heartbeat`) remain unchanged. Automatic alert evaluator remains **opt-in**, not enabled by this patch.

## Remaining acceptance criteria

- Implement a **real owner/launcher identity and attested expected-process manifest**, and grant `missing` only while an up-to-date supervisor proves it owns the complete worker set. Current operator hints are not such proof.
- Build a versioned **measurement due contract** from actual enabled scheduler, per-source cadence and durable expected observation slots, including job attempts and provider cool-down. Only after verifying this may Task 56 generate `stale_measurement` incidents. The current 8h metric freshness and `next_due_at_utc` cannot be treated as an incident deadline.
- A true consistent dataset snapshot across pages, server-side cohort filters for 10k–50k UniverseIds, first-ever-measurement guarantees and remote authentication remain separate unfinished work.
- Deferred at user's request: .NET build, xUnit, PG17 migration/runtime tests, two-process outage/return, mode switch, expired hints, concurrent ingestion/pagination, query-plan measurements. This archive contains *prepared source code*, not a tested runtime release.
