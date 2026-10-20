# Task 56 — Monitoring Alerts, backend phase 1 (2026-10-20)

**Status: source code prepared, not runtime-accepted.** This is an explicitly conservative *incident ledger for two job facts*, not a completed worker/observation/provider health alert system. WinForms, deployment, process management, automatic Scheduler, notifications, Roblox HTTP, and PostgreSQL instance were not touched or run.

## What is implemented

- New read-only loopback-only endpoints:
  - `GET /api/v1/monitoring/alerts?status=open&limit=50` (defaults `all`, max 100, keyset cursor tied to filters)
  - `GET /api/v1/monitoring/alerts/{incidentId}` (incident and actual open/resolved transitions).
- Dedicated, explicitly gated **one-shot producer**: `Worker__Role=alerts_once`, `Worker__AlertsOnce__Enabled=true`. It reads retained PostgreSQL `jobs` and writes *only* alert incident/evaluation/transition tables. It **does not run automatically**; an empty alert list does not indicate a healthy pipeline.
- Durable incident episodes: one **open** incident per `(rule, JobId)`, same incident on repeated confirmations; a new episode is possible only after proof that the previous issue ended. Alert IDs do not change during confirmations.
- 45-day fixed retention from first incident capture; update of `last_confirmed_at_utc` NEVER changes `expires_at_utc`. Open/resolved transition facts are stored separately. The cleanup worker removes expired transitions, evaluations, and incidents in dependency-safe order; FK cascades to retained transitions if needed.
- Each evaluation writes a retained timestamp; a capacity-overflowing pass **rolls back with zero incident changes**, avoiding mass false resolutions. Evaluation uses a PostgreSQL transaction and advisory lock to serialize concurrent workers.
- Safe facts only: rule, job ID, sanitized job-type/source token, reason code, timestamps, one-step follow-up. No connection strings, request payloads, exception messages or stack traces. No automatic external delivery or acknowledge/mute mutation.

### Evaluated incident rules (policy `monitoring-job-incidents-v1`)

| Rule | Open only when | Confirmation | Resolve only when | Meaning |
|---|---|---|---|---|
| `terminal_job_failure` | A retained job is explicitly `failed` | Same retained job remains `failed` | The **same job** is retained and no longer in `failed` | A terminal job failure was observed; another job succeeding does **not** resolve it |
| `expired_job_lease` | Retained job is `running` and `lease_until_utc <= now` | Same retained job still meets the condition | Same job has a renewed unexpired lease, or leaves `running` | A lease-recovery condition was observed; **not** proof that its worker crashed |

Do not interpret resolution of an expired lease as proof of a healthy producer. In the job-failure case, ordinary permanently failed jobs remain open until their evidence expires, unless that same job is explicitly transitioned. If its retained row is absent, an incident is **unverified**, not resolved. No claims are reconstructed about when the original failure began: `OpenedAtUtc` is the *first evaluation that recorded it*.

There are intentionally **no arbitrary time thresholds**. Lease expiry and terminal state have existing operational definitions. Allowed waiting, Retry-After, deferred jobs, queued future jobs, or the absence of workers do not create new incidents.

### Unsupported / still-open Task 56 work

- Process/role heartbeat, expected-role ownership and healthy tick evidence (Task 50) are **not instrumented**; no worker-down alerts.
- Monitoring cadence/due-by-game is not sufficiently proven; no CCU/Visits stale alarms from a bare observation timestamp. Active/reserve/probe must be treated separately.
- Shared HTTP quota/cooldown telemetry is incomplete; no false budget/provider-down alert from a 429 or waiting period.
- No calibrated error-rate thresholds, trend-based outage detection, or global PostgreSQL-down incident write (failed PostgreSQL cannot self-record). API readiness can return an explicit 503.
- No automatic hourly/daily evaluator, no WinForms visualisation, no external notifications, and no remote endpoint exposure until authentication.
- No .NET/EF/PostgreSQL compilation or runtime acceptance. In particular: transaction rollback, migration upgrade/downgrade, 45-day expiry, duplicate evaluator start, cursor and incident correlation need acceptance on an isolated DB.

## Installation and use

1. Backup database and apply *all pending* migrations, including `20261020233000_MonitoringAlertIncidents`, via the repository's existing migration/deploy mechanism. The corresponding additive SQL is appended to `Migrations/deploy.sql`. Do not mix this patch onto a deployment that lacks earlier Task 20/53 schema migrations.
2. In an isolated local environment, run an **explicit** one-shot worker with environment `Worker__Role=alerts_once`, `Worker__AlertsOnce__Enabled=true` and existing `ConnectionStrings__Trends` configuration. Do not put the role in the normal Scheduler or launcher by default.
3. Read `/api/v1/monitoring/alerts` from the **local desktop profile** only. `LastEvaluationAtUtc=null`/`never_evaluated` means there is no verified producer pass.

Read endpoints do not change incident state. Pagination is best-effort over a changing retained dataset, not a transactionally pinned snapshot; new episodes and retention may alter later pages. Consumers should re-query the first page after a producer pass.

## Implementation files

- `src/Roblox.Trends.Application/Monitoring/IMonitoringAlertStore.cs` — public contracts.
- `src/Roblox.Trends.Infrastructure.Persistence/PostgresMonitoringAlertStore.cs` — evaluator/transactional incident lifecycle.
- `src/Roblox.Trends.Infrastructure.Persistence/PostgresMonitoringAlertReader.cs` — safe bounded queries, keyset pagination and details.
- `src/Roblox.Trends.Infrastructure.Persistence/Migrations/20261020233000_MonitoringAlertIncidents.cs` — additive migration; updated `deploy.sql`.
- `src/Roblox.Trends.Worker/MonitoringAlertsOneShotWorker.cs` — manual role.
- `RobloxTrendsWebApi/Endpoints/MonitoringDiagnosticsEndpoints.cs` — GET endpoints.

## Open acceptance gates

Build .NET 10; apply migrations to a disposable PostgreSQL test database; run seed scenarios: terminal failure repeated, lease expiry/recovery, concurrent evaluators, failed DB transaction, absent evidence, capacity boundary, retention, nullable source, cursor filters, 503 on unavailable database. Confirm normal collection/scheduler/cleanup roles and existing query APIs remain unchanged. User opted to postpone these runtime tests during incremental coding.
