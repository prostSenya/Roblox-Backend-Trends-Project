# Task 53 — Monitoring Event Feed (backend, 2026-10-20)

**Status: source changes prepared. No .NET build, PostgreSQL migration, worker execution, HTTP calls, or tests were run at the user's request.**

## Endpoints / access

- `GET /api/v1/monitoring/events?limit=50[&kind=job_failed][&sourceId=roblox][&universeId=123][&jobId=<uuid>][&runId=<uuid>][&cursor=<opaque>]`
- Only registered for `RobloxTrends:LocalDesktop=true` on the existing loopback-bound local desktop host. No remote mode until Task 34/38 authentication and profile isolation.
- `limit=1..100`, bounded PostgreSQL `LIMIT` and `event_id` index ordering. All predicates apply in SQL. No broker, Redis cache, ingestion API, or WinForms changes.
- First call: latest committed events, **descending** `event_id`. `nextCursor` walks older events with a fixed high-water mark. `pollCursor` from a drained page polls for newer events **ascending** `event_id`. During a multi-page newer poll, `nextCursor` drains up to the same upper bound before another `pollCursor` is offered. Zero new events returns empty items and a resumable `pollCursor`.
- Cursor: opaque, versioned, bound to exact source/kind/universe/job/run filters, 45-day lifetime, unique transactional ID rather than timestamps; changing page size doesn't change identity. Malformed/changed-scope => 400; expired or no-longer-retained cursor => HTTP 410, explicit resync. A cursor is not an authentication token.
- Response: `schemaVersion`, `eventId`, kind/severity/reason safe code, occurredAtUtc vs recordedAtUtc, sourceId, universeId/jobId/runId when provable, attemptNumber and correlationId. `earlierHistoryUnknown=true` and `historyAvailableFromUtc` are explicit; this is not a full lifetime audit.

## Producer / transaction semantics

New migration **`20261020230000_MonitoringEvents`** and identical gated addition to `Migrations/deploy.sql`:

- `monitoring_events` with immutable key (unique `event_key`), strictly bounded 45-day expiry from first `recorded_at_utc`, useful read indexes; `monitoring_event_clock` singleton counter row.
- PostgreSQL `AFTER INSERT` triggers: `discovery_origins` -> `discovery_origin_saved` (only a new **retained origin**, not a globally new game); `game_observations` -> `observation_saved` (persisted metric fact).
- PostgreSQL `AFTER INSERT OR UPDATE` trigger: `jobs` -> `job_queued`, `job_deferred`, `job_started`, `job_retry_scheduled`, `job_failed`, `job_completed`, `job_recovered`. `job_recovered` means success after multiple attempts of this job, not verified recovery of an entire worker service.
- Existing jobs, observation saves and origin inserts need **no code changes**: triggers share exactly the caller's DB transaction, including fencing. Rollback produces no events. ON CONFLICT no-op and lease renewals do not emit a new business event. Stable event keys prevent repeating the same fact.
- `monitoring_event_clock` row is locked *before* creating an event and held until commit/rollback. IDs are therefore gap-free across committed inserts (until old rows expire) and **commit-ordered**. A regular `bigserial` sequence would not guarantee this and could silently skip a late commit. This intentionally serializes producers and must be profiled under high-write workloads.
- Successful measurement event is per **metric row**, not a claim that an entire UniverseId has a complete measurement set. No replay/backfill from existing jobs/observations/origins: history starts at migration deployment.
- Safe reason codes are a fixed or validated token; raw job errors, leases, HTTP payload, cookies, secrets and stack traces are never copied into event rows.

## Retention and known limitations

- Retention cleanup includes `monitoring_events` in the same bounded cycle as other retained tables; on reads `expires_at_utc > now` is enforced even before cleanup completes. No 45-day TTL extension on polling, duplicate job upserts or retries of identical facts.
- Deleting expired events removes a chronological **prefix** of event IDs because `recorded_at_utc` is stamped within the serialized write lock. Out-of-range polling cursors return 410. The API returns a low-water timestamp and never backfills invented pre-migration history.
- A missing/discarded observation due to conflict yields no event. Job retry history before migration and arbitrary legacy logs cannot be reconstructed. Discovery runs with zero saved origins have only job transitions, if any; run provenance of the `discovery_origin_saved` event is from the origin.
- This feed is retained business facts, not worker heartbeat, alert incidents, reliable notification delivery or all possible job attempts from other tables. It cannot close Task 50, 51, 52 or 56 by itself.
- Lock contention/deadlocks under simultaneous multi-entity writes, impact on throughput, migration prerequisites, cursor behaviors with concurrent cleanup, SQL plan and HTTP schema are **not runtime verified**. Next shared integration review must include rollback/fencing/dedupe/late-commit tests, EXPLAIN, and cursor handling across expiry/lock waits.

## Applying changes

Apply earlier Task 20 migrations and the new `20261020230000_MonitoringEvents` migration in order to an **isolated test DB**, after a backup, before starting the updated writer binaries. `deploy.sql` includes the same guarded migration. Running updated binaries against older schema may fail during ingestion or cleanup, so do **not** deploy code without schema.

## State

Task 53 has source for event contracts, producer, storage, pagination, retention and local read-only API. It is **not accepted** until C#/Postgres/runtime verification, Task 34 remote security, and future separate WinForms binding. Tasks 54–56 remain open.
