# Task 58 — Developer Discovery: provenance + contract gate (2026-10-20)

**Status: source changes prepared; no compile, tests, live creator HTTP, or PostgreSQL execution performed.**

The current Roblox documentation lists unauthenticated GET routes:

- User-owned experiences: `https://games.roblox.com/v2/users/{userId}/games`
- Group-owned experiences: `https://games.roblox.com/v2/groups/{groupId}/gamesV2`

Documentation: https://create.roblox.com/docs/cloud/reference/domains/games

These routes are **not** currently scheduled, registered as a live Discovery source, or used for catalog writes. Live JSON shape, page cursor, ownership, and which item field is a Universe ID require a user-side contract probe plus independent `/v1/games?universeIds=...` metadata validation. Public access is not permission to run market-wide collection. Review the applicable terms before any live request; creator terms change effective 2026-11-01.

## Code change

1. Search/Recommendations `DiscoveryOrigin.EvidenceJson` now retains optional `CreatorId` and `CreatorKind` alongside existing `Name`, `Genre`, `ProviderUniverseId` and `ProviderPlaceId`. `CreatorId` comes from an explicit provider game field only. `CreatorKind` is `User` or `Group` only when the provider explicitly supplied that string; no inference from names, IDs, or search hits. Old JSON rows remain valid, and missing kind is null.
2. `IDiscoveryCreatorSeedSource` + `PostgresDiscoveryCreatorSeedSource` return at most 100 **typed, retained** creators from Search/Recommendations evidence. Unknown owner kinds and expired rows are excluded; no API call or job staging occurs. An origin from Charts is not assumed to carry creator identity. A typed owner seed is not proof of a current owner relationship.
3. `RobloxCreatorGamesPageInspector` provides a strictly bounded **offline** JSON shape check for `data[]`, provider `id`, optional explicit `universeId`, cursor existence, and conflicting IDs. Its result intentionally always says `ValidatedForCatalogIngestion=false`. It creates no `DiscoveryOrigin` and cannot promote a `placeId` or unverified `data[].id` to `universeId`.
4. `scripts/Test-RobloxCreatorGames.ps1` is a separate Windows PowerShell 5.1-compatible, anonymous, one-page-per-creator **manual probe**. It never starts a worker, follows a cursor, writes PostgreSQL, uses cookies, or retries. It reads at most 1 MiB and has a 20-second timeout per request; no external request was executed while preparing this patch.

## One-time probe (only after checking whether your proposed use is allowed)

From the repository root with existing Windows PowerShell 5.1; use **known** creator IDs of the correct types (not UniverseIds or place IDs):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-RobloxCreatorGames.ps1 -UserId 123456 -GroupId 654321
```

Those numbers are **placeholders, not validated creator identities**. Use a real known user or group ID, and omit a parameter if only one is known. For example:

```powershell
$groupId = [long](Read-Host 'Known Roblox GroupId')
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-RobloxCreatorGames.ps1 -GroupId $groupId
```

Produces: `TestResults/task58-creators/summary.json`. Report stores status code, response size, root keys, `data` item key names, provider ID samples, optional `universeId` presence and cursor presence. It does **not** assert that `data[].id` is a Universe ID.

`-SaveRawResponses` writes raw JSON locally for debugging only; use only after reviewing the privacy and data-handling implications and do not share raw JSON before checking its content. Without that switch, raw HTTP body and opaque page cursor are not persisted.

## Remaining acceptance gates

- Confirm `UserId` versus `GroupId`, route parameters, JSON `data[]`, and `nextPageCursor` against a **real** bounded response from each chosen route.
- Verify the claimed Universe identity with a separate bounded first-party games metadata lookup and check returned ownership. `data[].id` must not enter the catalog until this check.
- Determine permitted scope under Roblox's current creator/third-party terms, including announced 2026-11-01 changes; unauthenticated endpoints and observed HTTP 200 do not authorize unattended competitor tracking.
- Add a bounded creator work type through existing plan-scoped queue, shared HTTP budget, and origin paths *only after* the contract and policy gates. Never automatically walk all creators or silently enable launcher/Scheduler.
- Compile and run relevant tests plus PostgreSQL/Windows smoke before accepting the prepared changes. **Explicitly skipped for this continuation at the user's request.**

No changes to API contracts, scheduler, launcher, database migrations, or YouTube/TikTok.
