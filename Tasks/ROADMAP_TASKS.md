# Roadmap backend задач 76–90

Текущая ветка 2026-10-22: [90](TASK_90_SIMPLE_VPS_INSTALLER.md) выполнена — новый ready archive/установщик и атомарный descriptor проверены (13 safety/resume, 11 archive, 6 handoff, 12 actual runtime checks PASS/cleanup=true) → оператор запускает Deploy-Server.cmd → [87](TASK_87_SERVER_PROFILE_READINESS.md) принимает реальный production certificate/renewal/systemd/API/БД/workers и подключение remote клиента. [Текущий отчёт](../docs/VPS_INSTALLER_VERIFICATION.md). Уже подтверждены Ubuntu/SSH/update/Docker/UFW/Certbot 5.8.0/staging IP dry-run/snap timer. Домен/DNS не используются, local user DB/Drive/YouTube не меняются. Actual VPS app deployment пока не выполнялся.

Ниже сохранён предыдущий общий roadmap2026-10-21; промежуточные ручные checkpoints вынесены в [историю](../docs/history/VPS_MANUAL_SETUP_CHECKPOINTS_2026_10_22.md).

Дата: 2026-10-21. **Исполнение в работе.** Parent — [TASK](TASK.md). Политики v7 pilot, двух technical singletons, отдельных researcher tokens, first-contour расписания и daily KPI history приняты пользователем. Deployment и live provider access имеют самостоятельные gates.

## Последовательность и gates

| Этап | Задачи | Ожидаемый результат | Зависимости и условие перехода | Статус |
| --- | --- | --- | --- | --- |
| A | [76](TASK_76_LOCAL_BACKEND_VERIFICATION.md) | Актуальная локальная build/unit/disposable-PG/readiness база | Не создавать пользовательскую БД автоматически; отдельно access/config vs code failure | Изолированная база принята; пользователь явно отложил rollout своей БД |
| B1 | [77](../docs/history/BACKEND_77_OPERATIONAL_RETENTION_ACCEPTANCE.md) | Принятая scope/retention политика двух operational singletons и ограниченная реализация | Decision параллельно 76; DDL/PG acceptance после 76. Exact-cutoff/reinit/revision/event ordering/cursors проверены | Выполнено, narrow scope принят и проверен |
| B2 | [78](TASK_78_ANALYTICS_POLICY.md) | Approved analytics definitions/calibration/reference cases | Может идти независимо 76. Gate — явные решения, не draft coefficients | v7 pilot принят; реальная calibration открыта |
| B3 | [82](TASK_82_SOURCE_CAPABILITIES_COVERAGE.md) | Source permission/capability/history/quota matrix | Может идти параллельно; manual/unavailable остаются допустимым результатом. Implement только approved access | Research выполнен; access gates открыты |
| C1 | [79](TASK_79_METADATA_CLASSIFICATION_COMPLETENESS.md) | Metadata/identity/categories и representative classification evidence | Metadata inventory независимо; новые types/independence ждут 78, storage tests — 76; package/legacy gate | Code/schema/tests/Contracts 1.1.0 PASS; real corpus открыт |
| C2 | [83](TASK_83_SOURCE_SCHEDULING_RESEARCH_HISTORY.md) | Durable source/capture cadence, quotas и наблюдаемая history |76/77 + согласованные cadence 78/access 82; concurrent/restart/TTL и live gates раздельны | First contour реализован/проверен; accumulated history не принята, YouTube recurrence отложен пользователем |
| D1 | [80](../docs/history/BACKEND_80_PRODUCT_SCORING_ACCEPTANCE.md) | Versioned scores/phases/confidence с explanations | Approved 78 + нужные 79/82 входы; missing остается null. Replay/boundaries/snapshot+CSV compatibility | Выполнено: pilot/Contracts/actual native и exact EXE PASS |
| D2 | [81](../docs/history/BACKEND_81_SNAPSHOT_RANKINGS_ACCEPTANCE.md) | Server product catalog/mechanic/theme rankings |80 и aggregation политика 78; metadata 79. Stable scope/order/pages/expiry before frontendF81 | Выполнено: snapshot rankings, actual wire/native и exact EXE PASS |
| E1 | [84](../docs/history/BACKEND_84_DASHBOARD_REPORTS_ACCEPTANCE.md) | Принятые read API slices для dashboard/cards/reports | Reports list независимо; daily KPI history отдельно от будущего общего score | Выполнено: reports/history HTTP/PG/Contracts, actual wire/native и exact EXE PASS |
| E2 | [86](TASK_86_LIVE_INTEGRATIONS_ACCEPTANCE.md) | Real Redis/Drive/provider acceptance и token lifecycle |76 + access 82; внешние writes/cleanup только в разрешённом scope, mocks не live | Redis TCP/PG PASS; новая работа и live-проверки Drive/YouTube отложены пользователем |
| R1 | [85](../docs/history/BACKEND_85_REMOTE_API_ACCEPTANCE.md) | Auth/profile/handshake и safe remote diagnostics | Model доступа сначала; local behavior сохраняется; isolated auth/compatibility tests доF82 | Выполнено и архивировано; actual VPS остаётся 87 |
| R2 | [87](TASK_87_SERVER_PROFILE_READINESS.md) | Minimal server profile/runbook/TLS/secrets/lifecycle policy |77/85; внешнее deployment permission/access отдельно | Локальная runtime 10.0.13 поставка/audit/8 HTTPS cases PASS; VPS доступа нет |
| R3 | [90](TASK_90_SIMPLE_VPS_INSTALLER.md) | Проверенный self-contained Linux архив и launcher descriptor | Accepted 87 topology / 85 auth; actual rollout отдельно после передачи оператору | Выполнено: publish/archive/safety/resume/runtime/cleanup PASS |
| F | [88](TASK_88_BACKEND_PRODUCT_ACCEPTANCE.md) | Актуальная conformance и scoped backend acceptance | Обязательные local gates + выбранные 84/86, явные исключения | Матрица/package/native handoff PASS; corpus/live/physical gates открыты |
| Будущее | [89](TASK_89_FIXED_REFERENCE_PRODUCT_HISTORY.md) | Общий historical product score с fixed reference | Отдельная политика до реализации, не часть принятой daily KPI history84 | Отложено по выбранному scope |

## Допустимая параллельная работа

- 76 выполняет verification/configuration; 78 принимает analytics decisions; 82 исследует permitted capabilities; 77 принимает scope policy. Они могут идти параллельно до зависимого DDL/code.
- 79 может независимо инвентаризировать определённую metadata; categories/independence ждут 78. 83 использует принятые источник/cadence/quota gates, не включает сетевой worker автоматически.
- 80 реализует утверждённые расчёты, 81 потребляет их в read models. 84 получает только готовые конкретные inputs; report-list и existing feed wiring не ждут всей аналитики.
- 85/87 — отдельная remote/server ветка. Приёмка локального ядра 88 может честно оставить её отложенной, сохранив target requirements в плане.
- Изменения общего Contracts/DI/schema имеют согласованный rollout. Ни одна frontend задача не получает копии backend algorithms/DTO.

## Cross-repo integration

[Frontend F80](../../Roblox-Trends-WinForms/docs/history/FRONTEND_80_DASHBOARD_ACCEPTANCE.md) ждёт конкретного 84 slice; существующий research feed может использовать уже доступный API. [F81](../../Roblox-Trends-WinForms/docs/history/FRONTEND_81_ANALYTICS_REPORTS_ACCEPTANCE.md) ждёт нужных 79/80/81/84: metadata/classification, scores/rankings или reports принимаются отдельными срезами. [F82](../../Roblox-Trends-WinForms/docs/history/FRONTEND_82_REMOTE_PROFILE_ACCEPTANCE.md) ждёт 85. [F78](../../Roblox-Trends-WinForms/docs/history/FRONTEND_78_REMAINING_ACTIONS_ACCEPTANCE.md) и [F79](../../Roblox-Trends-WinForms/Tasks/TASK_79_UI_ACCEPTANCE.md) — независимые клиентские действия/приёмка; их наличие не требует новых неподдержанных backend функций.

## Проверки переходов и сохранение прогресса

Для каждого этапа выполнять проверки из конкретного TASK и сохранять фактические команды/exit/logs/limitations. Принятый source-doc не равен implementation, build не равен runtime, fixture не равен live, readiness не равен source health/auth/Contracts compatibility. Все чек-листы исходно открыты; статусы TASK/roadmap/backlog актуализируются по факту.

Текущий integrated checkpoint: Release 0 warnings/errors, 883 unit/API, 33 Contracts и 299 real-PG PASS, 0 skip; recurrence83/history84/auth85 включены. Поздние capabilities/Drive проверки перечислены отдельно в [матрице](../docs/BACKEND_PRODUCT_ACCEPTANCE_2026_10_21.md). Schema 23 повторно применена на disposable PG, exact 1.1.0 опубликован и импортирован; actual wire/native package handoff PASS. Исторический 75 сохранён в [отчёте](../docs/BACKEND_STARTUP_DIAGNOSTICS_REPORT.md).
