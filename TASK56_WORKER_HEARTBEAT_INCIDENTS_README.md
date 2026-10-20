# Task 56 — Worker Heartbeat Incidents (phase 2)

Date: 2026-10-20. **Source-only code prepared; no .NET build, tests, SQL deployment or running services checked** (deferred by user). Supersedes the *heartbeat incident limitation* of the earlier Task 56 phase-1 README. It does not close the whole Task 56.

## Scope

- Extend the existing explicitly gated, **manual-only** `alerts_once` evaluator to read durable `monitoring_worker_heartbeats` captured by Task 50. No changes to the normal Scheduler, collection loops or WinForms.
- Rule `stale_worker_heartbeat`: only an **already observed, retained** worker incarnation (`instance_id`, role, nullable source) which has **not** recorded graceful stop and whose last pulse is at least **90 seconds** old. A 90-second timeout is the same as the runtime Task 50 diagnostic; nominal pulses arrive every 20 seconds. Role expectation/missing process cannot be inferred from an absent row. This means **overdue telemetry**, not confirmed process crash or absence of useful work.
- Correlate independently by `stale_worker_heartbeat:{instanceId:N}`. Job incidents still use `(rule, JobId)` and have no worker identity. Evaluators are serialized with the existing PostgreSQL transaction/advisory lock. Repeated evidence confirms the same *open* incident without duplicating it or extending its 45-day expiry.
- Resolve a stale-heartbeat incident **only** if the same retained worker `instance_id` provides a fresh pulse (`last_heartbeat_utc > evaluated_at_utc - 90s`) or is recorded as gracefully stopped. In the latter case the resolution reason is `same_worker_gracefully_stopped`, **not** a claim of resumed collection. A replacement process with a different incarnation ID does not automatically close the former alert. If the original row is missing/expired, the incident remains `unverified` rather than resolved.
- No background alert scheduler, no external notifications and no new Roblox API requests. Incident state is only advanced by a subsequent manual `alerts_once` run; without a recent evaluation, GET returns the last known manual state, not live health.

## Database / API

Migration `20261020235500_WorkerHeartbeatIncidents` (also appended to `Migrations/deploy.sql`) extends existing `monitoring_alert_incidents` with nullable worker identity/role, makes job identity nullable for worker-scoped incidents, and enforces mutually exclusive job-vs-worker evidence CHECK constraints. Previous job-alert records survive. New index `ix_monitoring_alert_worker` supports worker correlation; retained 45-day cleanup remains unchanged. Rollback of this **additive upgrade** deletes worker-specific episodes before reverting constraints and columns: preserve a backup before testing downgrade.

- `GET /api/v1/monitoring/alerts?status=open&ruleCode=stale_worker_heartbeat&workerRole=collection` — filter by worker role; optional `workerInstanceId` UUID. Filters are bound into the pagination cursor signature.
- `GET /api/v1/monitoring/alerts/{incidentId}` returns `workerInstanceId` and `workerRole` for worker incidents, while `jobId` becomes nullable in the response. For old job incidents `workerInstanceId=null` and `jobId` is present.
- `PolicyVersion = monitoring-incidents-v2`, bounded scan `<= 3000` candidates and open incidents; capacity error rolls back **all** writes. `UnsupportedEvidence` continues to include expected-worker inventory, observation due schedule, budget/provider health and the lack of automatic alert evaluation; it no longer claims the heartbeat rule is absent.
- Endpoints remain restricted to loopback local desktop profile; no remote diagnostic access without authentication and profile isolation.

## Remaining gaps / verification

The rules do not detect an incarnation that never sent its first pulse, do not infer expected/missing roles, cannot distinguish crash from PostgreSQL-network interruption, and do not determine whether observations are fresh or schedules run successfully. A truly unavailable PostgreSQL cannot persist its own outage. Current alert evaluation must be triggered manually. Retention may expire the original heartbeat evidence, leaving old open alerts `unverified` until their own 45-day expiry.

**Pending integration acceptance (not run):** .NET 10 build; migrate existing PostgreSQL 17 schema in test DB; pulse→overdue→same-instance recovery, repeated eval and dedup, graceful shutdown, crash/restart with new instance, missing/expired heartbeat, multiple instances per role, nullable JobId API, advisory locking and rollback, capacity guard, retention and rollback migration. Ensure normal job alerts and non-alert worker roles still work.

Related: [Task 50](Tasks/TASK_50_MONITORING_PROCESS_HEALTH.md), [Task 56](Tasks/TASK_56_MONITORING_ALERTS.md), [Task 50 heartbeat README](TASK50_WORKER_HEARTBEAT_README.md), [Task 56 phase 1](TASK56_MONITORING_ALERTS_README.md).
