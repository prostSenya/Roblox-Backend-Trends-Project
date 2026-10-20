# Task 58 — one-shot implementation report, 2026-10-20

Source: previously delivered Task 58 bounded adapter source-only archive, plus manual live `summary(3).json` evidence (Search 40+40, Recommendations 6+6 identical page two).

Changed: Application interfaces `IJobQueue`, `IDiscoveryWorkQueue`, new `IDiscoveryCatalogOverlapReader`; persistence `PostgresJobQueue`, `PostgresDiscoveryWorkQueue`, `PostgresDiscoveryCatalogOverlapReader`, registration; Roblox adapter `RobloxDiscoveryLivePageClient`, source registration; WorkerSettings, Program, new DiscoveryOneShotWorker. No migrations/API/scheduler/launcher changes.

**Risk control:** no execution without `Worker:Role=discovery_once`, `Roblox:Discovery:EnableOneShot=true`, `Roblox:SharedBudget:Enabled=true`. Manual input only; max 2 Search pages + 1 recommendation page; graph depth 0. Strict plan-scoped lease; no redirect/cookies/retry and shared PostgreSQL budget; stop on rate/error; persist origins and page continuations atomically; page novelty is compared only to retained catalog before commit.

**Evidence limitations:** user explicitly deferred tests. .NET SDK unavailable here; compiled behavior, PostgreSQL locking, worker lifecycle, Windows config and actual provider runtime are UNVERIFIED. Policy gate is open and default role disabled. No production-ready claim.

Operational instructions: `TASK58_ONESHOT_README.md`.
