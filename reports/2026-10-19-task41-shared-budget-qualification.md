# Implementation report — Task 41 (2026-10-19)

**Code prepared; not accepted.** Built from the cumulative Task 19/18B archive. No changes to existing UI, YouTube, TikTok or .NET dependencies; no new database migrations. User agreed to conduct combined Windows acceptance after preparatory implementation.

## Backend changes

- `RobloxSharedBudgetHandler`: after opting in, checks HTTPS Roblox domains, reserves a permit using the existing `PostgresDiscoveryWorkQueue` (one shared `roblox-http-shared-v1/all-workers` row); short waits for 2.5s pacing are bounded, long deferrals fail before HTTP. Every provider retry is a separate paid permit. Default 24 requests / 60s and 2500ms spacing are configuration hypotheses; NOT Roblox-authorized or verified provider allowances.
- `Retry-After` on 429 and valid `x-ratelimit-*` headers extends the PG cooldown. If PG quota storage fails, reject the request. New request failures are named and collection failures are retryable.
- Both live HTTP clients (`games.roblox.com` and Explore Charts at `apis.roblox.com`) may share the gate. Search/Recommendations are only offline parsers today, not wired to this HTTP pipeline: all future live sources **must reuse this gate** before enabling any network worker.
- `WorkerSettings` refuses candidate scheduling when shared budget is disabled. Experimental candidate scheduler remains OFF by default.
- `GET /api/v1/monitoring/candidates/qualification`: exact retained-identity denominator and only fresh *known evaluated* rising/non-rising counts based on Task 19/18B snapshots and recent observations. Other candidates count as unknown/stale. `GenreDiscoveryCandidates` includes validated `Kind=genre` Charts evidence; being a genre candidate does not automatically classify its own genre.
- Existing `/api/v1/roblox/discovery/candidates/counts` keeps the qualified value null; it points to the new dedicated API to avoid silently changing its performance characteristics and time semantics.

## Testing and release gate

- `node --test tests/ui/data.test.mjs`: 10/10 passed, unrelated UI regression.
- Added PostgreSQL-backed tests (separate client quotas, 429 cooldown, unexpected host, retained genre+unknown count). **Not run** here, lacking .NET SDK/PostgreSQL.
- **Not executed:** full solution build, migrations, six-hour sample schedule, live provider responses, provider/legal authorization, multi-process load tests.
- Do **not** enable candidate collection automatically as a consequence of patch application. For gradual acceptance set the same `Roblox__SharedBudget__Enabled=true` in worker processes and API, verify SharedQuota handler exercises real PG budget and inspect queue/partial reasons.
- If all egress includes Roblox's old in-process throttle, it remains an additional conservative limit; shared PG rate counter takes precedence for cross-process fairness.

## Known limitations

1. The shared budget currently governs the **two registered HTTP clients**, not disabled Search/Recommendations network workers or unrelated applications on the same IP.
2. Fresh rising is a **lower bound**, never a claim of complete market coverage; unknown includes never-processed or stale games. The status is `partial_unknown` until all retained candidates have fresh comparable histories.
3. No calibrated numerical thresholds and no real rate-limit evidence; only local configuration policy.
4. In large overloaded installations, the 5s max short permit wait and small scheduler batch can lead to deferred work; throughput and worker concurrency require acceptance measurements before deployment.
