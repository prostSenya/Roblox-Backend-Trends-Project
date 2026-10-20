# Task 55 — Game Growth Card (backend subset, 2026-10-20)

**Status: source code prepared; NOT accepted in .NET/PostgreSQL/HTTP runtime.** Native WinForms charts are outside this backend repository (Tasks 33–39).

## Added read API

Local desktop (`RobloxTrends:LocalDesktop=true`, loopback only):

```http
GET /api/v1/monitoring/games/123456789/growth-card?historyLimit=100
GET /api/v1/monitoring/games/123456789/growth-card?historyLimit=50&asOfUtc=2026-10-20T12:00:00Z
```

- `universeId`: positive Roblox Universe ID, independently addressable; does not require the Task 54 listing.
- `historyLimit`: 1..100 inclusive, default 100 *per metric*. Must not be interpreted as a full history export.
- `asOfUtc`: optional server UTC instant; if omitted, captured once per request. Allowed last 45 days, up to one minute future following existing Growth contract convention.
- `404 no_retained_game_evidence`: neither usable retained metadata/discovery/monitoring nor compatible CCU/Visits points. **Not evidence that the game does not exist on Roblox.**
- `503`: existing API readiness gate; invalid query uses existing validation response.
- No Roblox fetch, no jobs, no writes, no migrations, no Scheduler changes.

Response `GameGrowthCard` combines mutable retained metadata (`Name`, `RootPlaceId`), retained discovery sources/count, candidate-monitor mode snapshot or `unknown`, Task 19 `GameGrowthReport` with `Qualification` (`Status`, `Reason`, `CcuSignal`, `VisitsSignal`, `PolicyVersion`), fresh/stale/no-observation explanation and measured ages, plus first pages `CcuChart` / `VisitsChart` of **real persisted points**.

A chart slice contains `FirstPage` (including `Items` with actual timestamps, values and expiry), `HasEarlierPage`, `Completeness`, `Breaks` and `ContinuationRoute`. These are data contracts for WinForms; this patch DOES NOT render graphs. The first page is newest-first, ordered by `(observedAtUtc, id)`; display layers may reverse the page for charting but must not interpolate missing samples. Breaks between adjacent points are explicitly emitted when:

- actual separation exceeds Task 19 `MaximumSampleGapHours` (9 hours);
- conflicting values have the same timestamp;
- cumulative Visits decrease between samples (possible counter reset).

`GrowthReport.Ccu.Windows` and `GrowthReport.Visits.Windows` already supply days 1/3/7 coverage, status/reason, actual start/end, change, Visits/day, previous rate, and experimental qualification. No new growth/qualification math, no invented success probability. **Visits** is a cumulative counter, NOT DAU/unique users.

## Continuation and consistency

For older CCU/Visits data request existing paged API:

```http
GET /api/v1/roblox/growth/games/123456789/history?metric=ccu&asOfUtc=2026-10-20T12:00:00Z&limit=100&beforeObservedAtUtc=...&beforeId=...
```

Read `NextBeforeObservedAtUtc` AND `NextBeforeId` from the prior `FirstPage`; keep unchanged UniverseId/metric/`asOfUtc`/profile between requests. Discard late responses after selection changes. Both existing reader methods now filter `persisted_at_utc <= asOfUtc` as well as `observed_at_utc <= asOfUtc`, avoiding later-ingested backdated data appearing in pinned past pages. **This is not a durable snapshot across retention expiry:** a saved point may be deleted after 45 days or expire between pages. Metadata is mutable and does not have historical versions; `metadataConsistency` and `limitations` expose this. A break at a page boundary can only be determined after loading the adjoining older page; the first page cannot claim full continuity.

Client obligations (not done here): separate CCU/Visits graphs with text/table accessibility, loading/stale/partial/error states, time zone localization with explicit label, merge page breaks, no lines across gaps or reset, label policy versions, cancel requests on profile/universe changes, refresh expired evidence.

## Modified files

- `src/Roblox.Trends.Application/Growth/GameGrowthCardContracts.cs` — read-only interface and DTOs.
- `src/Roblox.Trends.Infrastructure.Persistence/PostgresGameGrowthCardReader.cs` — bounded composition, current metadata and retention SQL.
- `RobloxTrendsWebApi/Endpoints/GameGrowthCardEndpoints.cs` — local guarded read API.
- `src/Roblox.Trends.Infrastructure.Persistence/PostgresGameGrowthReader.cs` — as-of persisted-time cutoff on existing report/history queries.
- `src/Roblox.Trends.Infrastructure.Persistence/PersistenceRegistration.cs` / `RobloxTrendsWebApi/Program.cs` — DI and local route registration.

## Outstanding acceptance

1. Restore a backup into a dedicated test PostgreSQL; run pending *earlier* migrations (Task 20/53), then .NET solution build and GET smoke. This patch has **no schema changes**.
2. Exercise no data, 1/2 points, zero baseline, reset, same-time conflicting points, 9h threshold, incomplete 1/3/7 windows, stale/expiry, cursor tie, as-of/backfilled write, cancellation, and disappearing retention evidence.
3. Compare Task 54 table row with this GameGrowthReport for the same as-of and evidence; profile-specific current metadata can differ (not versioned).
4. Measure real PostgreSQL plans/latency for cards with 45-day retained data. `HistoryAsync` currently paginates on descending time/ID but later pages are separate queries (not transactionally pinned as a DB snapshot).
5. Wire actual WinForms rendering and interaction in Tasks 35/36/39. Do not declare Task 55 fully completed until client/runtime acceptance.

**Validation during this change:** source-level inspection and archive integrity only. User requested no intermediate .NET/test/DB execution; nothing has been deployed or migrated by this step.
