# TASK 26 — Search / recommendations source research (2026-10-19)

**Status: source/documentation research completed; LIVE API verification unavailable in this environment.**
This is evidence of candidate interfaces, **not** evidence of real responses, throughput, new IDs, permissions for bulk collection, or suitability for unattended crawling.

## Source and capability matrix

| Property | Keyword Search | Game-based recommendations |
| --- | --- | --- |
| First-party reference | Roblox staff DevForum announcement (2024-05-29) [1] | Current Creator Hub games domain reference [2] |
| Candidate public GET | `https://apis.roblox.com/search-api/omni-search?searchQuery=obby&sessionId=<GUID>` | `https://games.roblox.com/v1/games/recommendations/game/{universeId}` |
| Authentication | Unauthenticated according to public third-party implementation [3]; MUST verify with anonymous request | `Cookie None` per official reference [2]; MUST verify with anonymous request |
| Query/context | `searchQuery`, `sessionId` named in staff announcement; language/region/device/applied context not proven | Path universe ID; request context not proven |
| Continuation | `nextPageToken` -> `pageToken` is community-reported [4]; not a confirmed official contract or live-tested | `nextPaginationKey` -> `paginationKey` is historical third-party type [5]; not live-tested |
| Identity | Presence/shape/location of Universe ID and Place ID is not live-proven | Endpoint path accepts *Universe* ID by definition; returned game ID fields not live-proven |
| Max result count/depth | Not documented/verified | Not documented/verified (possibly optional `maxRows` per historic wrapper [5]) |
| Rate limits/429 | No source-specific rate limit confirmed; follow Roblox 429 and Retry-After guidance [6] | Same; community explicitly asks about rate limit with no confirmed number [7] |
| Current evidence | Documentation/community references only; direct HTTP responses unavailable | Documentation/community references only; direct HTTP responses unavailable |
| Decision | **Conditional candidate**, do not enable scheduled job | **Conditional candidate**, do not enable queued traversal |

**Do not confuse** in-experience `RecommendationService` (requires own recommendation system/content) with Roblox's `GET /v1/games/recommendations/game/{universeId}`. The former does not enumerate Roblox games globally.

Deprecated alternatives: Roblox staff explicitly deprecates `/v1/games/sorts`, `/v1/games/list` and `games/list-json`, and recommends Explore+Search replacements [1]. No automated HTML scraping or third-party proxy is required by the candidate contracts.

## Safety / scope review gate

- The Roblox May 19, 2026 user terms require using APIs only as described by their docs [8]. Staff DevForum endorsement of Search does not establish an Open Cloud bulk harvesting contract.
- Roblox third-party app policy restricts handling/retaining user data; **never track individual users** or enrich user behavioural profiles [9]. Experience-level IDs and anonymous game aggregates only, after scope review.
- Future Roblox Creator Terms dated **2026-11-01** (not current as of this report) explicitly restrict use of aggregated app metrics to study Roblox's business/operations [10]. Automated market-wide competitive tracking should receive explicit policy review before any persistent/high-volume collection. Distinguish a developer's own-game analytics from Roblox-wide analysis. Do not interpret a public unauthenticated response as blanket permission.
- Rate limits are service- and authentication-specific, can include unpublished enforcement, and require proper 429 handling; no invented QPS budget [6]. Do not rotate identities, proxies, IPs or bypass rate controls.

## Limited reproducible protocol (Windows + PowerShell 7)

Use `scripts/Test-DiscoverySources.ps1` on a machine with network egress to Roblox, **after reviewing usage policy**. Defaults: two anonymous GET requests, 1 search query (`obby`) and 1 recommendation seed (Blox Fruits Universe ID `994732206`), a 20-second per-request timeout, no retries; optional one additional page per source, only if a known cursor was returned. No cookies, no user tokens, no randomized keyword generation, no browser simulation. Output is stored locally as redacted summary/schema evidence. Do not include API credentials.

For each source capture (1) HTTP status, timestamp and duration, (2) `Retry-After`, `x-ratelimit-*` if offered, (3) a bounded JSON shape preview and candidate IDs, (4) requested and returned context, (5) first page and optional one continuation, (6) endpoint auth/region restrictions, and (7) duplicate/unique overlap with a contemporaneous persisted Charts run. Do not conclude exhaustion of results just because the second page is empty or token absent; source may return truncated slices.

**2026-10-19 attempted check:** Hosted source browser did not provide accessible JSON for direct endpoint URLs; local container DNS lookup of `games.roblox.com` failed with `Temporary failure in name resolution`. Thus: **HTTP codes, response JSON, cursors, universe identity, new IDs and overlap are NOT VERIFIED**. No external traffic was generated by the source-checking script in this environment, and the script has not been executed on Windows.

## Decision and transfer to Tasks 27–31

1. **Task 27 Catalog:** Data-model the evidence of where each Universe ID came from (sort, query or recommendation seed), discovery time, source endpoint/context, and unresolved `placeId` values. Never promote unverified Place ID to Universe ID.
2. **Task 28 Queries:** Can design bounded, versioned search phrases with language/source lineage, but cannot assume broad reach or any guaranteed keyword ranking before live verification.
3. **Task 29 Queue:** Store one cursor per `(source, normalized query/seed, context)` only after proven, cap depth/cycles, deduplicate IDs, shared backoff, require explicit rate/policy go/no-go before enabling jobs.
4. **Task 30 Search / 31 Recommendations:** Gate adapters on working anonymous GET, parseable source ID, verified cursor, known provenance, allowable usage and duplicate/novelty measurements on disposable local samples.
5. **Target 10,000+ IDs:** **Unproven**. Do not estimate result count or velocity by multiplying guessed pages/queries/seeds. No conclusion can be made about market coverage or 100+ daily users from two candidate endpoints.

**Blocking prerequisites for Task 26 acceptance:** bounded real request per source; validate IDs against games metadata, demonstrate second page where offered, compare IDs against a real persisted Charts run, record status/headers; resolve permitted scope for unattended catalog/competitor analytics. Until then report is a candidate-source decision, not an accepted API integration.

## References (read 2026-10-19)

1. Roblox staff deprecated endpoints + search replacements: https://devforum.roblox.com/t/official-list-of-deprecated-web-endpoints/62889/59
2. Official games API domain reference, recommendations, creator games and metadata: https://create.roblox.com/docs/cloud/reference/domains/games
3. Public tool's API inventory, supporting anonymous search use (third-party, not authority): https://github.com/IvanKuria/bloxscout/blob/main/docs/Roblox-Data-Sources.md
4. Community search pagination description, 2026-05-08: https://devforum.roblox.com/t/is-there-a-way-to-search-a-game-inside-another-game/4624781/10
5. Historical third-party game recommendation contract: https://bloxy.js.org/modules/client_apis_gamesapi/
6. Open Cloud rate limiting / backoff: https://create.roblox.com/docs/cloud/reference/rate-limits
7. Recommendation endpoint community discussion, 2026-04: https://devforum.roblox.com/t/roblox-api-issue/4596661/2
8. Roblox Terms of Use (current May 19, 2026 version): https://www.roblox.com/termsofuse
9. Roblox Creator Third Party App Policy: https://en.help.roblox.com/hc/en-us/articles/37924211313044-Creator-Third-Party-App-Policy
10. **Future** Creator Terms, effective Nov 1 2026, clause 3.8.2: https://en.help.roblox.com/hc/en-us/articles/52986438082068-Roblox-is-Updating-our-Terms-of-Use
