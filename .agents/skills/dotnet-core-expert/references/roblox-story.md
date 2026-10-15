# Roblox Backend Trends Project: implementation profile

Applies to this repository (`RobloxTrendsWebApi`), covering Roblox Story and Roblox Trends. Read the current [PROJECT_DESIGN_DOC.md](../../../references/PROJECT_DESIGN_DOC.md) and relevant materials referenced by `AGENTS.md` first. The design document and explicit user decisions take precedence over this implementation guide. Section references below point to the design document; read its current contracts and formulas instead of treating this profile as a second specification.

## Accepted architecture and boundaries (sections 2, 3, 11, 12)

- The chosen stack is .NET 10, ASP.NET Core REST API, EF Core/Npgsql, PostgreSQL and Redis on AdminVPS. Inspect actual project/package versions and implement the accepted design incrementally; an initial API scaffold does not supersede it.
- Preserve Clean/Onion dependencies inward: pure Domain calculations, Application/Contracts ports and use cases, Infrastructure integrations, API transport, and a separate WinForms client. Keep configuration data-only and use ASP.NET Core DI for backend composition.
- WinForms uses MVP and a thin asynchronous HTTP client. It communicates only with the backend REST API, never directly with PostgreSQL, Redis or external sources. Provider secrets stay on the backend. This backend skill does not define standalone WinForms UI implementation.
- PostgreSQL is the sole source of truth for application data. Redis is required in the target deployment as a recomputable cache; its loss or unavailability may reduce performance but must not change result correctness. Plan bounded fallback and cache invalidation accordingly.
- Each source adapter has a separate `.csproj`. Source execution is isolated in separate worker processes/containers so one source cannot stop others. Separate adapter projects and separate processes do not require a distinct worker executable project for every source; follow the approved worker composition.

## Source adapters and observations (sections 3, 6, 9.4)

- Use the `ITrendSourceAdapter` boundary with `SourceId`, `DiscoverAsync` and `CollectAsync`. Adapters return observations; they do not write directly to domain tables. Application/worker orchestration validates, normalizes and persists results.
- Use Universe ID as the primary Roblox game identifier; keep root/start Place ID as additional metadata. Visits are not unique users. Do not invent DAU, retention, revenue or other unavailable metrics.
- Follow the current `ObservationDto` contract: preserve source/entity identity and kind, metric key, `decimal` value, unit/scale, measurement window, observation and collection timestamps, region/language, data quality, provenance and adapter version. A reduced sample entity in another reference is not the project schema.
- Derive observation identity and database uniqueness from actual metric/window/region/language semantics. A key containing only source, entity and timestamp can merge distinct observations. Repeated ingestion and job retries must not create duplicates.
- Check permitted APIs/exports, quotas, available history and source capabilities. A listed website or visible chart does not establish permission to scrape. An unsupported/restricted source must expose `unavailable/manual`; missing history must remain explicit rather than becoming fabricated measurements or zero values.
- Isolate concurrency, timeouts, HTTP clients, retry/backoff, circuit breakers and checkpoints per source. Propagate cancellation and honor applicable `Retry-After`. Derive collection cadence and analysis periods from product requirements and source quotas.

## Explainable analytics (sections 7, 14)

- Keep statistical calculations deterministic and reproducible for the same input snapshot and algorithm version. Preserve the input period, provenance, algorithm parameters/version and confidence needed to explain a result.
- Normalize within each metric's scale before combining sources. Do not add raw CCU, Visits, views and search interest. Use the documented 0..1 indicators, score weights, phases and confidence rules; consult the current document rather than copying formulas into this profile.
- Inspect approved definitions for normalization, missing-data handling, windows and classification thresholds. Surface consequential gaps instead of inventing a statistical policy. Preserve `insufficient_history`, `unavailable` and `manual` semantics in the approved contracts.

## Server jobs, API and export (sections 5, 8, 9, 10)

- Persist scheduled/analysis/export jobs and status in PostgreSQL according to the current contracts. Creation of analysis and Google Drive export jobs returns `202 Accepted` with the specified job identifier; status/result endpoints expose progress, completed results or a diagnostic error.
- Keep long-running collection, analysis and export outside the HTTP request lifetime. Use bounded execution, explicit failure handling and restart/checkpoint recovery. Preserve job/ingestion idempotency; do not substitute an in-memory timer for the persisted job model or introduce a message broker by default.
- Export CSV/JSON/reports to Google Drive on the server. Drive is an export destination; PostgreSQL remains authoritative. Return the export job status and final URL or safe diagnostic error through the API.
- Preserve the documented `/api/v1` routes, DTO field names/types/nullability, pagination and status codes. Do not expose EF entities or provider credentials. Inspect project decisions before adding an authentication provider or a new client authentication flow.

## Application retention and cache visibility (sections 4, 5, 10, 12, 14)

- **All application rows live no more than 45 days.** This includes every application table and related rows, such as metadata, classifications, snapshots, jobs, export jobs and notes. This is an upper bound, not a freely extendable default. If retention is configurable, validate it against the approved limit; longer history requires a separately approved policy change.
- PostgreSQL system catalogs and deployment configuration are outside this business retention domain. Do not silently exempt application records. The document does not establish deletion rules for already exported Drive files or backups; resolve their scope before claiming complete deletion or deleting external copies.
- Establish the retention-start timestamp for each entity and exact UTC cutoff semantics from approved rules. The document does not define every such field; a Roblox game's creation date is not automatically the application row's retention start. Do not silently choose timestamps or renewal behavior for metadata.
- API reads must exclude expired rows immediately, even before cleanup runs. Apply visibility rules before pagination/aggregation and to detail/status/snapshot reads as applicable. Cached API payloads must also respect their rows' expiry; cache hits cannot bypass the retention boundary.
- Make cleanup idempotent, bounded and observable, with reviewed FK order/cascades, transaction boundaries and Redis invalidation. Redis TTL controls cache freshness and does not replace PostgreSQL retention. Keep EF migrations versioned and managed by deployment; do not run an unapproved production purge.

## Relevant acceptance checks (section 14)

Select checks for the behavior being changed; do not run the entire list for every task. Use the repository's existing framework and meaningful failure/boundary scenarios:

- Failure of one source leaves other sources running; retries/restarts do not duplicate observations or results.
- Scores, phases and confidence reproduce from the same snapshot and algorithm version; unavailable metrics/access and insufficient history remain explicit.
- WinForms API contracts remain compatible; analysis/export jobs return the specified identifiers, statuses and result URL or error.
- Artificially age rows to 46 days in each application table: cleanup removes them, and the API excludes expired data even before cleanup, including cached responses. Also test the approved exact cutoff semantics.
- Redis invalidation/expiry/outage preserves correctness; cancellation and restart recovery follow the job model. Classification changes receive the documented representative manual review.

Report which checks actually ran and any blockers. Documentation-only changes need instruction/link validation rather than a backend test run.
