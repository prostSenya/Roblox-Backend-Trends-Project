# Tasks 30, 31 and read-only part of 32: prepared, not activated (2026-10-19)

## Precisely what has been implemented

- **Task 30 (Search candidate):** `DiscoverySourcePlanner.StageSearchAsync` stages bounded work from Task 28's retained-metadata generator into Task 29's PostgreSQL frontier. A typed, deterministic search request represents query key, generator version, session, opaque cursor, page number and maximum pages. The adapter builds a URL *preview* and parses the **candidate** `searchResults[] -> Game.contents[] -> universeId` shape, discarding User/Group results; it rejects malformed/Place-only identity, enforces <=100 game results and <=2MB responses, marks repeated cursor and reached page limit as `partial`, and stores name/genre/place ID (if provided) as context, not as a substitute for Universe ID.
- **Task 31 (Recommendations candidate):** bounded stage from the most recently observed retained Universe IDs (not smallest IDs); explicit hop depth (0..3), per-node page cap (1..3), page-result cap (100), outbound branch cap (8). Shared-node work identity is independent of seed; provenance paths preserve root seed and chain. The adapter parses the **candidate** `{games:[{universeId,...}],nextPaginationKey}` shape, prevents self-follow and ancestry cycles, and flags bounds as partial. Graph result names or genres are not inferred from seed. Late multi-path **descendant propagation remains incomplete**: the Task 29 frontier materializes evidence for late paths but currently does not replay previously produced continuations for those paths. Do not enable graph traversal before fixing and testing this.
- **Fixture integration:** `RobloxDiscoveryFixtureExecutor` binds the adapters' parsed page/continuations to Task 29's transactional completion. A new disposable PostgreSQL test exercises Charts evidence -> automatically generated Search -> Search-only candidate -> recommendation-only candidate -> retained catalog. Other tests use synthetic JSON covering shape errors, place/universe IDs, cursor cycles and graph depth.
- **Task 32 (backend read API, partial):** `GET /api/v1/roblox/discovery/candidates?limit=25&afterUniverseId=...`, `/candidates/{universeId}/origins?limit=25`, `/candidates/counts?fromUtc=...&untilUtc=...` and `/plans/{planKey}/status`. No write endpoints are exposed. Counts report retained distinct ID, first-seen-within-retained-window and **null** qualified analytics count with reason `task19_growth_qualification_not_implemented`. Read pages are not a cross-request snapshot; 45-day maximum retention. No WinForms changes.
- No automatic worker registration, no timed Search/Recommendations calls, no bulk HTTP, no credentials or cookie code, no changes to Charts/YouTube/TikTok data pipelines, no change to retention schema or migration beyond previous cumulative patch.

## Evidence versus assumptions

Search URL is endorsed by Roblox staff in a 2024 developer announcement; typed grouping and `nextPageToken` are observed in unofficial implementations, **not a live confirmed contract here**. Recommendation endpoint is listed in the Roblox official games API catalog with Cookie None, but its `games`/`nextPaginationKey` structure comes from third-party typings. The parser is intentionally restrictive so changes fail, not silently return an empty list.

Primary and corroborating references:
- https://devforum.roblox.com/t/official-list-of-deprecated-web-endpoints/62889/59
- https://create.roblox.com/docs/cloud/reference/domains/games
- https://greasyfork.org/mr/scripts/523727-rolocate/code
- https://app.unpkg.com/openblox%401.0.59/files/dist/apis/classic/games/games.types.d.ts
- https://en.help.roblox.com/hc/en-us/articles/52986438082068-Roblox-is-Updating-our-Terms-of-Use

Roblox announced updated Creator Terms effective **2026-11-01**, including app-metrics aggregation/use restrictions relevant to market/competitive analysis. An endpoint being publicly GET-accessible does **not** imply permission for automated, continuous market-wide monitoring. Before enabling any network worker, establish acceptable policy scope, actual schema/cursors/identity, a conservative approved rate, and shared budget coordination with the existing Charts collector. No proxy rotation or rate-control circumvention.

## Run on user's Windows machine after applying cumulative patch

1. Back up existing working tree and local PostgreSQL DB. Overlay the cumulative patch (same relative root); do **not** drop/change current DB to run tests.
2. `pwsh ./scripts/Test-DiscoverySourcesOffline.ps1` runs offline C# provider-contract/API tests (no PostgreSQL).
3. With a dedicated disposable test-database credential assigned in `ROBLOX_TRENDS_TEST_CONNECTION`, run `pwsh ./scripts/Test-DiscoverySourcesIntegration.ps1`; its test fixture creates/destroys **separate temporary databases**. Review existing PostgresFixture behaviour/privileges first.
4. Then check all Task 23/A/27/28/29 tests and existing Charts UI tests. Do not turn on automatic Search/Recommendations solely because fixture tests pass.
5. Task 26 controlled real request samples are in `scripts/Test-DiscoverySources.ps1`. Only run after policy/access approval. Record returned status/header, schema, cursor, anonymized Universe IDs and Charts overlap. If response differs, update source-specific adapters using verified saved fixtures.

## Tested here (not elsewhere)

- `node --test tests/ui/data.test.mjs`: **10 passed**, 0 failed.
- This environment has no .NET SDK, PowerShell or PostgreSQL: **C# compilation, xUnit tests and DB integration not executed**. This package must not be reported as end-to-end tested.

## Work remaining before final acceptance

1. Fix graph multi-parent/late-path propagation: child jobs need independent provenance per ancestor path, even when shared recommendation node was already completed. Test shared child/late ancestry and retry across restart.
2. Confirm actual live response shapes, valid cursor flows, semantic UniverseId, and permissions; update parser fixtures and generated URLs if necessary.
3. Build opt-in network transport plus fault-handling worker **only after** the gate; coordinate 429/Retry-After and Charts throttling across processes. Graph jobs in frontier will remain unclaimed until then.
4. Expand Task 32 read API if needed for source-level coverage/rate use; perform full local Windows review: migration, backend, workers, DB, UI smoke and actual novelty-vs-Charts measurements. Real qualified analytic count waits for Task 18/A + 19.
