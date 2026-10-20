# Tasks 50/56 — supervised process ownership + scheduled-observation due contracts

**2026-10-20 — Source only. NOT compiled, migrated, tested or activated.** Applies on top of `RobloxTrends_Tasks50_56_ExpectedFreshness_SOURCES.zip`.

## Part A: verified launcher-style process ownership

The current backend snapshot contains **no Go Windows launcher sources**. This patch **does not modify or automatically integrate with the existing Go launcher**. Instead, it includes an **optional .NET worker role `supervisor`** (`WorkerProcessSupervisor`), which can become an alternative launcher for a chosen set of children. It starts only configured child commands, creates a GUID for each child **before** Process.Start, passes it as `Worker__InstanceId`, checks that exact child `Process.HasExited` on every 20-second loop, and persists an owner-bound attestation. It does not infer the state of any other worker instance.

`monitoring_supervisor_children` is a durable 45-day roster, keyed by child GUID and owner GUID. The owner's pulse is considered current only within 90 seconds. The existing `GET /api/v1/monitoring/runtime` adds `Expected=true`, evidence `active_process_owner_attestation`, and `missing` **only** if an actually launched child exited while its owner remains fresh. A supervisor that disappears, an expired operator hint, or missing heartbeat without owner proof are still **unknown**, not missing. The owner intentionally kills only its own child processes on normal shutdown, then writes `owner_stopped_at_utc`; other workers are unaffected. Unexpected owner crashes cannot attest further missing processes.

### Example opt-in local configuration

Set these on a **dedicated worker process**, not on each existing collection worker:

```powershell
$env:Worker__Role='supervisor'
$env:Supervisor__Enabled='true'
$env:Supervisor__Children__0__Role='collection'
$env:Supervisor__Children__0__SourceId='roblox'
$env:Supervisor__Children__0__FileName='dotnet'
$env:Supervisor__Children__0__Arguments='Roblox.Trends.Worker.dll'
$env:Supervisor__Children__1__Role='scheduler'
$env:Supervisor__Children__1__FileName='dotnet'
$env:Supervisor__Children__1__Arguments='Roblox.Trends.Worker.dll'
```

Run this from a directory containing the published `Roblox.Trends.Worker.dll` and with the **same** intended PostgreSQL connection as its children. The supervisor is **opt-in** and should **not** be started alongside an external launcher already managing the same roles. The child process receives `Worker__Role`, `Worker__SourceId` and `Worker__InstanceId` from the supervisor; all other environment configuration is inherited. Paths and arguments are trusted **local operator configuration**, not caller-supplied HTTP inputs. Maximum eight distinct role/source children. A separate Go launcher integration would still have to reuse the same owner-identity semantics, not merely assert an expected role name.

New incident rule `supervised_worker_missing`: triggered only by a freshly observed supervisor-owned child exit, not by missing heartbeats or a configured role alone. Existing `stale_worker_heartbeat` remains separate. When an owner scope is explicitly stopped, the old episode can close with `supervisor_scope_ended_not_worker_recovered`, **not** a recovery signal; restart is a new child GUID. An owner vanishing without a clean stop does not automatically close old incidents.

## Part B: explicit actual-queue observation deadlines

New opt-in `Monitoring:ObservationDeadlines:Enabled=true` and configurable `Monitoring:ObservationDeadlines:GraceMinutes` **30–1440 (default 120)**. Only newly scheduled Charts and Candidate *collection* jobs record a deadline, **within the same PostgreSQL transaction** as `IJobQueue.EnqueueAsync`. The deadline is `max(job.available_at_utc, recording time) + GraceMinutes`. No deadline is inferred from candidate `next_due_at_utc`, from the 8-hour GrowthPolicy threshold, or from an ordinary absence of observations. Idempotence is by job GUID; mismatched identity aborts the transaction. Existing jobs do not gain invented retrospective deadlines.

New alert `measurement_due_missed` is allowed only when a due-contract is expired, its **same** collection job is `completed`, and the database lacks qualified *both CCU and Visits* observations captured **on/after the dispatch obligation**. Queued, running, retrying, rate-limited, provider-cooldown and terminally failed jobs are **not** counted as missing measurements by this rule (separate job alerts cover failures). A late persisted qualifying observation can resolve the incident with an explicit reason; losing evidence to retention is **not** resolution. Due rows are retained up to 45 days. This is a deliberately narrow **completed-job contract**, not yet proof that every game on an enabled scheduler cadence was actually queued or every provider supported a measurement.

### Opt in

```powershell
$env:Monitoring__ObservationDeadlines__Enabled='true'
$env:Monitoring__ObservationDeadlines__GraceMinutes='120'
# Independent automatic evaluator, opt in on scheduler if desired:
$env:Worker__Alerts__Enabled='true'
$env:Worker__Alerts__IntervalSeconds='300'
```

The new due policy is read **by the scheduler process**; the separate alert evaluator reads persisted due facts. No new Roblox HTTP fetches are added.

## Database and API

- Migration `20261021010000_SupervisorAndObservationDeadlines` and corresponding appended `deploy.sql`: `monitoring_supervisor_children`, `monitoring_observation_deadlines`, permitted incident rules + checks. All prior migrations, particularly `20261020235500_WorkerHeartbeatIncidents`, must be applied in order after backup on a disposable PostgreSQL DB.
- Retention cleanup includes both new tables.
- Additive existing API `GET /api/v1/monitoring/measurements/freshness`: `LastScheduledJobId`, `ObservationDeadlineUtc`, `ObservationDeadlineState`, and `BothMetricsPersistedForJob` show the newest retained explicit obligation (if any) per returned candidate game. Status distinguishes a pending job from a completed job with no evidence; it does not invent a deadline for a game without a due contract. Charts-only games not in candidate snapshots remain outside this particular paging cohort.
- Additive existing APIs: `GET /api/v1/monitoring/runtime`, `GET /api/v1/monitoring/alerts` (filters `ruleCode=supervised_worker_missing` / `measurement_due_missed`) and alert detail. No new remote management endpoint, no remote process execution interface.
- No change to WinForms, Go launcher, original collection network limits, existing Scheduler cadence or default opt-in switches. This patch's optional **supervisor does start/stop processes** only when explicitly invoked.

## Remaining work / must-not-overclaim

- Existing Go launcher is not patched. Using its default launch path gives only previously implemented process heartbeats, **not supervisor-confirmed missing roles**. To use owned child attestation now, run the optional .NET supervisor as the single owner, or later integrate the Go launcher.
- A missing CCU or Visits value after a `completed` job can result from Roblox returning partial data, and is evidence of incomplete measurement, not proof that a server or network went down.
- SLA control covers explicit **new jobs**, not future expected jobs never scheduled at all. Such a capability would need durable scheduler slot commitments and enabled-job/suspension evidence.
- The current alert evaluator's bounded capacity policy is unchanged; a high number of due obligations may trigger `capacity_exceeded` and no mutation.
- **Deferred:** .NET build, PostgreSQL migration/runtime tests, Windows process spawn/exit and shutdown, same-owner recovery, observed data contract on real jobs, tuning grace and SQL query plan for 10k+ games. Run all these before enabling supervisor or deadlines in production.
