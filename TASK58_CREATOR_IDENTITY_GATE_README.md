# Task 58 — Creator-games identity verification gate (2026-10-20)

**Status: code prepared; .NET/PowerShell/runtime tests skipped at user request.**
No automated creator crawling, PostgreSQL writes, Scheduler or launcher changes.

## Problem addressed

The creator-games endpoints return `data[].id`, whose role as a **UniverseId** cannot be assumed merely from its name. A creator ID can refer either to a user or a group. Neither a place ID nor a numeric owner ID can be used as the other type.

This patch adds an explicit second independent games metadata check before any developer-source `DiscoveryOrigin` can be projected:

- `RobloxCreatorGamesIdentityVerifier.Verify`: accepts bounded creator JSON and `/v1/games?universeIds=...` metadata JSON, requires an exact `data[].id` match **and** exact metadata `creator.type` and `creator.id` match. A conflicting optional `universeId`, missing metadata, wrong owner, duplicate metadata rows or unknown ownership can never yield a verified ID. Each input is capped at 1 MiB and 100 rows. This class is **offline**, with no HTTP/DB side effects.
- `RobloxCreatorGamesOriginProjector.Project`: takes an explicitly typed `DiscoveryCreatorSeed` and both JSON bodies, creates `roblox_developer` origins **only** for verified IDs, with stable keys and ancestor provenance; does not write to the catalog. These components are not connected to a live worker.
- `scripts/Test-RobloxCreatorGames.ps1`: optional `-VerifyMetadata` performs **at most one extra metadata GET per creator** (max 10 IDs) in addition to the existing one-page user/group probes. It records only a bounded summary by default. It does not change the source defaults, save raw response bodies, follow cursors, retry or use cookies.

## How to use the manual probe (only after confirming permissible use)

Open built-in Windows PowerShell 5.1 in the repository root; substitute your **known valid UserId / GroupId**, NOT a UniverseId or PlaceId. Use only the parameter for the owner type you know:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-RobloxCreatorGames.ps1 -UserId <KNOWN_USER_ID> -VerifyMetadata -OutputDirectory '.\TestResults\task58-creator-identity'
```

Or:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-RobloxCreatorGames.ps1 -GroupId <KNOWN_GROUP_ID> -VerifyMetadata -OutputDirectory '.\TestResults\task58-creator-identity'
```

The script emits `TestResults/task58-creator-identity/summary.json`: look for `MetadataVerification.StatusCode`, `VerifiedUniverseIds`, `MissingMetadata`, `WrongOrUnknownOwner`, and `IdentityConflictsInSource`. The top-level `ProviderIdIsVerifiedUniverseId=false` is deliberate: the **whole source contract** is not verified globally; only explicitly listed IDs in a successful metadata check carry proof for that response. Skip `-SaveRawResponses` unless you independently need them and have reviewed the data they may contain.

Important: the source is marked Experimental in Roblox documentation. Endpoint availability/HTTP 200 and this technical verification do **not** grant permission to perform competitor analytics or large-scale crawling. Before enabling an automated creator collector, separately review Roblox's current applicable terms and restrictions (including changes due 2026-11-01).

## Remains open

1. Live user and group JSON shapes and ownership must be checked on Windows (not executed here).
2. A real bounded metadata response must be reviewed to confirm `data[].id`, `creator.id`, `creator.type` for both owner kinds; live pagination/coverage not proven.
3. Integration into the existing scoped queue/HTTP budget/transactional catalog is intentionally **not enabled**; production code needs independent policy approval, operational limits and smoke verification first.
4. Compile, xUnit, PowerShell execution, database smoke and live HTTP were **not run** by request. ZIP integrity and source-only file changes were inspected only.

References:
- Roblox games API docs: https://create.roblox.com/docs/cloud/reference/domains/games
- Roblox Cloud reference caution on Experimental/legacy endpoints: https://create.roblox.com/docs/cloud
