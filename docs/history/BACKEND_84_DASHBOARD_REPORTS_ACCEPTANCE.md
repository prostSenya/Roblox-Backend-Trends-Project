# TASK 84 — Read API для dashboard, score details и отчётов

Дата: 2026-10-21. **Статус: выполнено в принятом report-list/daily-KPI/explicit-snapshot scope.** Backend/Contracts 1.1.0, actual wire/native и exact EXE PASS. Общий historical score остаётся будущей 89. Родитель — [TASK](../../Tasks/TASK.md), порядок — [ROADMAP_TASKS](../../Tasks/ROADMAP_TASKS.md).

## Проблема

Для макета нет полного общей normalized historical series/KPI comparisons, live-card score breakdown, агрегированных search/video columns и списка всех retained reports. Existing research feed/API можно подключить независимо; демонстрационные значения не становятся backend requirement.

## Ожидаемый наблюдаемый результат

Принятые read-only contracts для действительно нужных блоков с source/window/unit/as-of/null/retention semantics и tested DTO. Каждый непринятый элемент остаётся явным gap, не реализуется произвольно.

Тип остатка: **Продуктовое расширение поверх сохранённой frontend parity; сначала контрактный gate.**

## Границы

Обязательность каждого UI gap согласовать отдельно от прежних рабочих функций. Не добавлять per-job ETA/cancel/retry или TikTok automation только ради изображения. GET не создаёт jobs/provider requests. Исходные snapshots/CSV/download остаются рабочими.

## Критерии и объяснённый чек-лист

- [x] **Принять API/UI data map выбранного контура.** Пользователь принял [daily KPI history](../DASHBOARD_HISTORY_PROPOSAL.md), report list — независимый slice, scores/explanation — explicit snapshot81. Общая fixed-reference серия отложена в89. Непринятые raw search/video group columns сохраняют явный gap в UI data map, не получают произвольную формулу и не выдаются за выбранный scope.

- [x] **Реализовать независимые read slices.** Report list/keyset/5min cursor и daily history7/14/30 с DB-only capture, без GET side effects. [Контракт reports](../REPORT_LIST_API.md), [history API](../DASHBOARD_HISTORY_API.md); source/SQL23 приняты.

- [x] **Сохранить time и null semantics.** UTC/calendar gaps, separate source clocks/units/window/denominators, zero-baseline null и соседние captured-day comparisons проверены. Нормализация raw CCU/Visits/views в общий ряд не введена; snapshot explanation сохраняет собственный context.

- [x] **Версионировать contract и проверить границы.** Contracts1.1.0/hash/33tests, exact client import/locked restore PASS; report8HTTP/3PG, history7unitHTTP/4PG, текущий main883/PG299 PASS. Первые query/fixture failures сохранены и исправлены без ослабления assertions.

- [x] **Передать frontend интеграционный gate.** [Actual wire examples](../../artifacts/verification/product-native-6aedf5c8dc0e47a6bce304afcc89eca6/current-wire-native-attempt2/) и [native run](../../artifacts/verification/current-wire-native-attempt2.log) проверили F80 history 7/14/30/UTC/count/gaps и F81 reports→точный snapshot→rankings/explanation. Exact Contracts 1.1.0 и [новый EXE](../../../Roblox-Trends-WinForms/artifacts/verification/final-build-manifest.json) проверены; offline/ready startup/graceful close PASS. Общий historical score остаётся будущей 89.

## Исходные основания

- [RobloxTrendsWebApi/Endpoints/TrendEndpoints.cs](../../RobloxTrendsWebApi/Endpoints/TrendEndpoints.cs) — существующие snapshots/status/export, без общего report list.
- [RobloxTrendsWebApi/Endpoints/ReportDownloadEndpoints.cs](../../RobloxTrendsWebApi/Endpoints/ReportDownloadEndpoints.cs) — существующий server download по известному reportId.
- [src/Roblox.Trends.Contracts/GameDetailsDto.cs](../../src/Roblox.Trends.Contracts/GameDetailsDto.cs) — нет live score explanation в карточке.
- [src/Roblox.Trends.Contracts/GameScoreExplanationDto.cs](../../src/Roblox.Trends.Contracts/GameScoreExplanationDto.cs) — snapshot explanation существует отдельно.
- [RobloxTrendsWebApi/Endpoints/TrendDiscoveryFeedEndpoints.cs](../../RobloxTrendsWebApi/Endpoints/TrendDiscoveryFeedEndpoints.cs) — существующий read-only research feed.

## Зависимости и gates

[78](../../Tasks/TASK_78_ANALYTICS_POLICY.md), [80](BACKEND_80_PRODUCT_SCORING_ACCEPTANCE.md), [81](BACKEND_81_SNAPSHOT_RANKINGS_ACCEPTANCE.md)

Это branching gate: report list и existing research feed не требуют завершения 80/81; score/normalized-series slices требуют утверждённой соответствующей policy и реализованных данных. Наличие пункта в плане не делает все KPI screenshot обязательными.

Потребители в отдельном frontend-репозитории:

- [F80](../../../Roblox-Trends-WinForms/docs/history/FRONTEND_80_DASHBOARD_ACCEPTANCE.md) — интеграция/приёмка после соответствующего server gate; клиентский код не входит в эту backend-задачу.
- [F81](../../../Roblox-Trends-WinForms/docs/history/FRONTEND_81_ANALYTICS_REPORTS_ACCEPTANCE.md) — интеграция/приёмка после соответствующего server gate; клиентский код не входит в эту backend-задачу.

## Будущие проверки

API/Contracts pagination/limits/expiry/partial/error/side-effect-free GET tests, PostgreSQL query bounds, exact frontend consumer fixtures после конкретного server slice. Полная 84 не блокирует независимый report-list/research-feed slice.

## Фактический прогресс и точка продолжения

Текущий checkpoint: source/SQL23/Contracts1.1.0 и backend tests приняты. Main883/PG299, model consistency, fresh-owned schema+idempotent replay PASS. Daily KPI read/client fixtures включены в общий WinForms runner PASS; fresh native actual API/worker/download gate выполняется. Пользовательская БД не менялась, production opt-ins выключены. Остаётся сохранить actual wire examples и завершить F80/F81 package/native handoff; один source файл не закрывает этот последний пункт.

2026-10-21, исполнение нового поручения: добавлены `ReportListItemDto`/`ReportPageDto`, `IReportReader`, PostgreSQL scalar projection, GET `/api/v1/reports`, keyset cursor с ingest boundary и временем жизни пять минут, отдельный индекс. [Контракт и ограничения](../REPORT_LIST_API.md) описывают read-only семантику и независимый rollout. Добавлены HTTP/query и real-PG/HTTP сценарии; их текущий процесс проверки ещё не завершён. Пакет пока не опубликован, frontend list ещё не подключён. Checklist не закрывается целиком по одному срезу.

При подготовке плана изучены действующие исходники и требования; это основание декомпозиции, не выполнение чек-листа. Код, сборка/тесты, пользовательские БД/секреты, providers и сервер этим документным поручением не менялись и не запускались. Следующий исполнитель начинает с первого незакрытого пункта после проверки зависимостей, сохраняет результаты в этом файле, TASK/roadmap и backlog. Номер 84 не заменяет завершённую 75 или прежние исторические задачи.

