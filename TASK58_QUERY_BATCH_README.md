# Task 58 — bounded query batch for manual Discovery (2026-10-20)

**Status: source change prepared; NOT compiled, tested or run against the database / Roblox.**

This extends the previously opt-in `Worker:Role=discovery_once` (never the launcher or Scheduler).
There is no recurring Search/Recommendations crawl and no unverified developer endpoint.

## What changed

- Up to **3 distinct Search phrases**, across manual input and existing `DiscoveryQueryGenerator` (which reads retained game titles/genres only). Legacy single `SearchQuery` remains supported.
- Search stays capped at **2 pages per phrase**, with **at most 6 Search GETs** in a single invocation; optional Recommendations seed stays **1 GET**, `MaximumDepth=0`. Absolute limit **7 requests**, no in-process retries. A smaller result set or cooldown may cause fewer requests.
- One fresh finite Search plan stages all selected query roots through the current PostgreSQL frontier. Plan-scoped claims prevent the worker from taking older plans, and the existing transaction persists origins/continuations. The number of allowed work items equals the maximum Search page count.
- Per-page logs identify the query, count existing retained UniverseIds, unique IDs within the current plan, repeated ID occurrences, inserted origin evidence and reason/coverage. Values tagged 'not retained at read' are **not** first-ever Roblox appearances, and concurrent writes may race that estimate.
- Exact duplicate manual/generated terms are removed case-insensitively; inputs must be <=128 chars, non-control, and the combined distinct input must be <=3 phrases. Supplying zero valid terms and no recommendations seed fails with a clear message.

## Example, Windows PowerShell 5.1

After examining the Roblox terms and determining your intended usage is permitted, from the project's root, with PostgreSQL and `ConnectionStrings__Trends` configured:

```powershell
$env:Worker__Role = 'discovery_once'
$env:Roblox__Discovery__EnableOneShot = 'true'
$env:Roblox__SharedBudget__Enabled = 'true'
$env:Worker__DiscoveryOnce__SearchQueries = 'obby;tycoon'
$env:Worker__DiscoveryOnce__GeneratedSearchQueries = '1'
$env:Worker__DiscoveryOnce__RecommendationSeedUniverseId = '994732206'
dotnet run --project .\src\Roblox.Trends.Worker\Roblox.Trends.Worker.csproj -c Release --no-launch-profile
```

The above permits **up to 7 GETs** (3 Search phrases x 2 pages + 1 Recommendation seed).
Generated terms require retained game origin evidence with valid, non-expired titles/genres in PostgreSQL. If none exists, that slot is simply unused. Terms are not fabricated when the seed table is empty.

Previous `Worker__DiscoveryOnce__SearchQuery='obby'` still works. When using `SearchQueries`, clear old `SearchQuery` if you do not want it to count toward the three-term cap:

```powershell
Remove-Item Env:Worker__DiscoveryOnce__SearchQuery -ErrorAction SilentlyContinue
```

To clear all one-shot flags after running:

```powershell
'Worker__Role','Roblox__Discovery__EnableOneShot','Roblox__SharedBudget__Enabled',
'Worker__DiscoveryOnce__SearchQuery','Worker__DiscoveryOnce__SearchQueries',
'Worker__DiscoveryOnce__GeneratedSearchQueries',
'Worker__DiscoveryOnce__RecommendationSeedUniverseId' | ForEach-Object {
    Remove-Item "Env:$_" -ErrorAction SilentlyContinue
}
```

Do **not** put these variables into the permanent launcher configuration. The normal Charts monitoring continues independently.

## Open gates

The user requested continuing implementation without running tests. **No build/tests/live HTTP/PG run performed**, and previous Task 58 one-shot also remains unverified in Windows.
Before a production workflow, validate .NET compile, migrations, plan-specific queue leases, HTTP error handling, real content identity and permitted source usage. Search results and all novelty counts are bounded by transient retention, not comprehensive Roblox reach or unique daily players. The developer/creator-games expansion remains a separate contract/policy gate, not implemented here.
