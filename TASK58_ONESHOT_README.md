# Task 58 — manual one-shot live Discovery (20.10.2026)

**Implementation prepared but not compiled or exercised.** New `Worker:Role=discovery_once` is completely opt-in. The normal Windows launcher, Charts, scheduler, candidate monitoring, YouTube and TikTok do **not** invoke this role. No schema changes or migrations.

## Scope

- Up to three manual and/or retained-metadata generated Search queries (maximum **2** pages each) and/or one Recommendation UniverseId (maximum **1** page). No scheduled keyword crawler and no graph expansion (`MaximumDepth=0`). At most **7 HTTP GET requests** per invocation, no automatic retry in-process. See `TASK58_QUERY_BATCH_README.md` for configuration.
- Search/Recommendations payload parsed by the existing `RobloxDiscoveryPageAdapter` with explicit Universe IDs, `rootPlaceId` support, deduplication, cursor and page fingerprint validation.
- Root work and continuations are saved in **the existing PostgreSQL discovery-work plan queue**. Plan-specific claims prevent accidentally consuming historical queued plans. Page origins and continuations are committed atomically via the existing `CompletePageAsync`/retained catalog. Additional deduplication takes place in persistence.
- All outgoing requests use `RobloxSharedBudgetHandler` with **the same PostgreSQL budget route/scope** as Charts, regardless of whether source registration's legacy budget opt-in is enabled. This mode also **requires** `Roblox:SharedBudget:Enabled=true`, so normal Charts/Details egress shares the limit while one-shot runs. Timeout 20 seconds/request, body 1 MiB, no cookies, no redirects, no retries, 429 cooldown through the budget handler.
- Logs show `ID count`, `already in retained catalog`, `not previously retained`, inserted origins and continuation count. **Not previously retained is not proof of first appearance on Roblox.** A concurrent worker may change the catalog between overlap check and commit.
- No raw provider JSON is saved; durable page evidence contains accepted game metadata, cursors are stored in source request records for the short finite work plan.

## Prerequisites

1. Review Roblox API policy and permissible data use. Anonymous HTTP 200 does not imply permission for ongoing competitor research; the current Task 58 policy gate remains open.
2. Keep one-shot disabled until a deliberate manual run. Existing launcher already controls automatic monitoring separately.
3. A running PostgreSQL configured via `ConnectionStrings__Trends`. Existing discovery migrations must already be applied.
4. .NET 10, as required by this repository.

## Single manual execution (Windows PowerShell 5.1)

From the root of the project, preferably with your usual worker connection-string configuration available:

```powershell
$env:Worker__Role = 'discovery_once'
$env:Roblox__Discovery__EnableOneShot = 'true'
$env:Roblox__SharedBudget__Enabled = 'true'
$env:Worker__DiscoveryOnce__SearchQuery = 'obby'
$env:Worker__DiscoveryOnce__RecommendationSeedUniverseId = '994732206'
dotnet run --project .\src\Roblox.Trends.Worker\Roblox.Trends.Worker.csproj -c Release --no-launch-profile
```

This stages **new, unique plan(s)** and processes up to 2 Search pages + 1 Recommendation page with this legacy single-query example. Use `TASK58_QUERY_BATCH_README.md` for a bounded query batch. On completion the worker process exits. Supply only Search or only Recommendation by removing the other environment variable. **Do not put these flags into your permanent launcher configuration.** To clear manual settings from the current PowerShell session:

```powershell
'Worker__Role','Roblox__Discovery__EnableOneShot','Roblox__SharedBudget__Enabled',
'Worker__DiscoveryOnce__SearchQuery','Worker__DiscoveryOnce__RecommendationSeedUniverseId' | ForEach-Object {
    Remove-Item "Env:$_" -ErrorAction SilentlyContinue
}
```

Potential transient errors stop the current manual run. Jobs may remain queued/deferred in PostgreSQL until their plan expires (1 hour); re-running the command makes a **new** plan and will not claim those old jobs. The retained-origin index is deduplicated so this doesn't silently promote duplicates, but it is not a durable resumption command yet.

## Acceptance deferred at user's request

The user requested moving to implementation **without running tests**. No dotnet build, unit tests, PostgreSQL integration tests, Windows execution or live HTTP were performed here. Until those checks pass, do not call this production-ready or include the opt-in role in scheduled startup. Also still open: independent legal/policy review, metadata identity reconciliation, and robust operational status/explicit resume/cancel for manual plans.
