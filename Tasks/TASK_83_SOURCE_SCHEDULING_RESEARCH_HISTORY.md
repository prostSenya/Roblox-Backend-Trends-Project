# TASK 83 — Durable расписание источников и research history

Дата: 2026-10-21. **Статус: first contour реализован и проверен; открыта приёмка реальной accumulated history, YouTube recurrence отложен пользователем.** Родитель — [TASK](TASK.md), порядок — [ROADMAP_TASKS](ROADMAP_TASKS.md).

Последнее указание пользователя 2026-10-21 исключает реализацию Drive/YouTube сейчас. Ветка YouTube cadence/quota/recurrence ниже сохранена как отложенная; её код и live-проверки не выполняются. Это не blocker принятого Roblox/DB-only first contour или локального WinForms выпуска.

## Проблема

Принятый opt-in first contour Search/Recommendations/Developer и DB-only captures реализован поверх durable queue и проверен. Открыты отдельный account/quota gate YouTube recurrence и длительное накопление реальной разрешённой истории. Default switches выключены; пользовательскую систему и её БД автоматически не активируем.

## Ожидаемый наблюдаемый результат

Согласованные persisted расписания разрешённых sources и captures с квотами, checkpoint/restart/idempotency и наблюдаемой свежестью; неподдержанный путь остаётся явно выключенным.

Тип текущего остатка: **Приёмка накопленной истории принятого first contour.** Дополнительная YouTube автоматизация отложена; неподтверждённая внешняя активация не выполняется.

## Границы

Не включать opt-in network на пользовательской системе автоматически. Не вводить broker/scheduler framework без необходимости. Existing monitoring pools, queue leases, shared budget и Retry-After сохраняются.

## Критерии и объяснённый чек-лист

- [ ] **Утвердить cadence и quota gates полностью.** Пользователь явно принял 2026-10-21 [first contour](../docs/SOURCE_SCHEDULING_PROPOSAL.md): Search/Recommendations каждые 6 часов, Developer ежедневно, четыре ежедневных DB-only capture; opt-in выключен по умолчанию, без backfill. До 52 обычных GET для окон одних UTC суток до retries, existing coordinated budget и Retry-After. Подтверждение передано root из прямого ответа пользователя. YouTube recurrence остаётся отдельным gate: [точное quota предложение](../docs/YOUTUBE_RECURRENCE_QUOTA_PROPOSAL.md) включает PT/DST day counters, общий project scope, frozen corpus и finite job expiry; его account limits/активация не утверждены.

- [x] **Добавить durable расписание и принять выбранный first contour.** `PeriodicDiscoveryPolicy`/`PeriodicDiscoveryPlanner`, отдельные DB-only `ResearchSchedulePeriodicWorker` и network `DiscoveryPeriodicWorker` реализованы; конфигурация/семантика в [отчёте](../docs/PERIODIC_RESEARCH_FIRST_CONTOUR.md). Атомарный `StagePlanOnceAsync` сохраняет весь первый root batch (или пустой occurrence), повтор не дополняет его mutable seeds. 21 policy, 9 settings, 5 atomic staging и 4 actual PG/fixture scheduling cases PASS, latest build 0 warnings/errors. Внешняя активация не выполнялась. YouTube recurrence остаётся отдельным quota gate, этот пункт ограничен принятым first contour.

- [x] **Сохранить fairness и failure boundaries first contour.** Round-robin/one page/iteration, shared route cap/cooldown и scopes/error boundaries проверены real-PG fixture. Claim ограничен current/previous-in-grace recurring plans, unrelated manual job остаётся AttemptCount=0. Первый run выявил ошибку heartbeat allowlist; production catch исправлен без расширения safe codes, fail-fast ожидание ExecuteTask сохраняет точное исключение. [Повтор 8/8 PASS](../artifacts/verification/integrated83-85/history-periodic-pg2.trx) включает все 4 scheduling scenarios: Search 500 не блокирует другие семьи, бюджет считает все реальные fixture outbound calls. Zero-throughput при внешней общей исчерпанной квоте не выдаётся за гарантированную fairness.

- [x] **Проверить restart и пропуски first contour.** Atomic concurrent/crash/replay/empty/expiry, application restart/current-window-only staging и actual worker pause/failure recovery/daily uniqueness/missing calendar day прошли PG runtime. Старые окна не enqueue, пропущенный день не заполняется вымышленными значениями. Actual permitted accumulated-history acceptance отдельно ниже и не закрыта fixture time advance.

- [ ] **Принять длительный ограниченный run.** Изолированно накопить реальную допустимую историю, оценить новизну/дубли/квоты/резерв и freshness, зафиксировать границы automatic activation. Продуктовая калибровка не закрывается числом найденных игр. **Состояние:** не выполнялось; необходимо выполнить описанное действие и сохранить доказательство перед закрытием пункта.

## Исходные основания

- [src/Roblox.Trends.Worker/TrendWorker.cs](../src/Roblox.Trends.Worker/TrendWorker.cs) — нынешний scheduler Charts/candidate/DB-only catch-up.
- [src/Roblox.Trends.Worker/Program.cs](../src/Roblox.Trends.Worker/Program.cs) — one-shot discovery/lifecycle и opt-in alert evaluator.
- [src/Roblox.Trends.Worker/WorkerSettings.cs](../src/Roblox.Trends.Worker/WorkerSettings.cs) — opt-in gates и source/role settings.
- [src/Roblox.Trends.Infrastructure.Sources/RobloxSharedBudgetHandler.cs](../src/Roblox.Trends.Infrastructure.Sources/RobloxSharedBudgetHandler.cs) — existing coordinated fail-closed budget/cooldown.
- [src/Roblox.Trends.Application/Mechanics/TrendLifecycle.cs](../src/Roblox.Trends.Application/Mechanics/TrendLifecycle.cs) — captured-only history и missing capture semantics.

## Зависимости и gates

[76](TASK_76_LOCAL_BACKEND_VERIFICATION.md), [77](../docs/history/BACKEND_77_OPERATIONAL_RETENTION_ACCEPTANCE.md), [78](TASK_78_ANALYTICS_POLICY.md), [82](TASK_82_SOURCE_CAPABILITIES_COVERAGE.md)

## Будущие проверки

Disposable PostgreSQL concurrent scheduling/idempotency/recovery/capture/retention; quota/cooldown/failure injection; bounded permitted accumulated-history run отдельно от unit tests. Перечисленные ниже проверки первого контура выполнены; YouTube recurrence/live-history остаются открытыми.

## Фактический прогресс и точка продолжения

2026-10-21 пользователь принял bounded first contour с disabled defaults; решение/root handoff сохранены в [предложении](../docs/SOURCE_SCHEDULING_PROPOSAL.md). Независимый `StagePlanOnceAsync` и 5 `DiscoveryPlanStagingTests` вошли в общий serial PG run 282/282 PASS. Согласованные policy/planner/settings и hosted loops реализованы. Актуальная общая build 0 warnings/errors; новый unit filter 28/28 PASS включает 21 periodic policy case. Первый PG filter: 9 settings +5 staging +2 planner scenarios PASS; два worker scenarios обнаружили и зафиксировали дефект heartbeat allowlist. Production catch исправлен без увеличения timeout. Повтор artifacts/verification/integrated83-85/history-periodic-pg2.trx: 8/8 PASS, 0 skip, включая все четыре PeriodicResearchSchedulingTests и четыре history84 scenarios, 7 seconds. Подробные TRX/причина в [отчёте](../docs/PERIODIC_RESEARCH_FIRST_CONTOUR.md). Пользовательские БД/секреты/providers и реальные opt-ins не менялись. Исправление подтверждено теми же worker scenarios; сводные статусы обновляет root. Длительный разрешённый accumulated-history run, YouTube quota implementation и реальная calibration остаются открытыми.

