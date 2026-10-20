# Task 36 — Analytical catalog / growth detail (2026-10-20)

Source: validated against user-provided backend ZIP, **read-only**. This cut does **not** close the full Task 36 (run parity, monitoring state, export, full acceptance remain open).

## UI / API behavior

- Catalog retains backend SQL paging (25 / page). Columns: name, UniverseId, latest CCU, confirmed Visits/day rate, comparable ~24h CCU%, server qualification, UTC last discovery, retained origin count. It never local-sorts the page when the user expects a whole-cohort sort. Clickable headers map only to server-supported sorts. Default preset unchanged.
- Table gets full width below 1530px content area, instead of surrendering 298px to the redundant preview. Column widths and horizontal scroll prevent invisible/squashed headings.
- Detail: /api/v1/games/{id} metadata (legacy analytics coverage may be 404); /api/v1/roblox/discovery/candidates/{id}/origins; **separate** /api/v1/roblox/growth/games/{id} report. Independent error/loading states, no invented zeros or KPIs.
- Report includes policy, asOf UTC, qualification reason and *server* windows 1/3/7 days with slot coverage and only confirmed changes. A `complete` window is required before a percentage is shown.
- History tab: CCU and cumulative Visits **observations**, period 1/7/30d. Reads GET /api/v1/roblox/growth/games/{id}/history?metric=ccu|visits&limit=100 using server-owned DTOs. Up to 3 cursor pages per metric (<=300 observations), 2 metrics in parallel, lazy reload when period changes; the client only draws samples and lists timestamps, and never derives retention/revenue/growth or visit speed from points. An explicit warning appears if the read cap is reached before requested range. No unbounded 10k/50k local materialization.
- History cancellation/revision guards cover period/game navigation and form disposal. Old requests are not allowed to change the new detail screen.
- All source DTO files are SHA-256 snapshotted from backend; growth files joined the manifest. `tools/Sync-BackendContracts.ps1` now includes them verbatim. The backend remains untouched.

## Smoke checklist (Windows)

1. `Build.cmd`; then `dotnet run --project tests/Roblox.Trends.Desktop.ContractTests -c Release` (expected 14 fake-HTTP tests). Tests are **not** executed in this Linux environment.
2. Start local backend + PostgreSQL, run `Run.cmd`, open «Игры» and press «Сбросить». Confirm server count, page Next/Back, name/CCU/last seen and proper horizontal scrolling at 1280×720.
3. Click CCU/growth/Visits headers; confirm new server request and page resets to first. Search and filter; navigate detail/back without losing edits.
4. Open a game with history; on «История CCU / Visits» choose 24ч/7д/30д. Confirm distinct point counts, UTC timestamps, real-line chart and table; never a fake point at zero.
5. Open a newly discovered game with only one snapshot: growth reason should say insufficient history and plot may show one dot, not an invented percent. Try both a Discovery-only id and one with legacy analytics metadata.
6. Switch game or periods rapidly while API is slow, then close the app. Check that stale replies do not override a newer selection and no crashes occur.
7. Stop backend, refresh, confirm server/API errors (not fabricated empty catalog). Then restart backend and retry.

## Still open

Task 34 version/capabilities/auth handshake; Task 36 job-run comparison / legacy discovery parity, monitoring candidate state, verified collection end-to-end and fixture load checks; dashboard KPI / full design parity. Nothing in this cut asserts those features work.
