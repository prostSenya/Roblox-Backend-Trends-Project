# Daily KPI history: API и приёмка

Дата: 2026-10-21. Принятый scope — [решение пользователя](DASHBOARD_HISTORY_PROPOSAL.md), реализация — [TASK84](history/BACKEND_84_DASHBOARD_REPORTS_ACCEPTANCE.md). Contracts1.1.0 опубликован с SHA256 `52db0453701a9db2f081f0f20a83e2aafdfd400b14ae0cd1fdcbf81b95ef4281`.

`GET /api/v1/dashboard/history?historyDays=7|14|30` возвращает DashboardHistoryDto. По умолчанию7; другие окна —400 до обращения к storage. Ответ no-store; отсутствующая persistence —503, ошибка БД не становится пустой историей. GET не создаёт captures/jobs/provider requests. Remote доступ использует общую read permission; capability `dashboard.kpi_history` объявляется при настроенной persistence.

Ответ содержит server PolicyVersion/AsOfUtc/HistoryDays, ровно указанное число UTC дней и Limitations. `Status=not_captured` имеет Capture=null; сохранённый день содержит immutable capture со StartedAtUtc/CompletedAtUtc и четырьмя значениями:

| Key | Value / scope |
| --- | --- |
| retained_games | Количество Universe IDs с живыми discovery origins, retained observed sources |
| newly_seen_7d | Earliest unexpired origin попал в предыдущие7дней; WindowStartUtc/WindowEndUtc сохранены явно; не lifetime first-seen |
| qualified_rising | Fresh confirmed lower bound из существующего qualification reader; Denominator и UnknownOrStale сохраняются |
| active_monitoring | Только retained candidates в режиме active; reserve/probe/charts не включены |

Unit всегда count. Каждый элемент сохраняет собственные PolicyVersion/Scope/AsOfUtc/Reasons. Count reader использует clock завершения чтения, помеченный `read_completion_clock`; это граница наблюдения, не общая MVCC фотография четырёх запросов. Capture сообщает весь интервал. Значения0 и null различаются.

Changes возвращает серверные AbsoluteChange/PercentChange/PreviousDayUtc/Reasons по каждому key. Сравниваются только соседние записанные UTC дни с одинаковой capture policy, source policy, scope и unit. Missing day, unknown value и смена policy дают null и причину. При previous=0 абсолютная разница сохраняется, процент=null/zero_baseline. Числа относятся к двум captures; их нельзя подписывать как изменение сегодняшнего live KPI. Клиент только отображает эти поля.

## Создание и хранение

`Worker:DashboardHistory:Enabled=true` включает отдельный DB-only hosted loop только для роли scheduler. Default=false. Loop проверяет существующие четыре operational flags: при общей паузе новый capture не создаётся. Он работает с обычным5min scheduler tick; первая допустимая запись текущего UTC дня —00:05. Никакой backfill после простоя не выполняется. Источник — существующие PostgreSQL readers; provider и новые jobs не используются.

Внутренний IDashboardHistory.CaptureCurrentDayAsync сериализует экземпляры transaction-scoped advisory lock и unique(policyVersion,dayUtc). Все reads/save проходят одной короткой транзакцией; неуспех до commit не создаёт capture. После lock/reads UTC day проверяется вновь. Replay не обновляет JSON/first-persist/expiry. Новая таблица dashboard_captures включена в обычный cleanup и query visibility, expiry≤1080часов от первой записи. Это прикладные данные без исключения из retention.

Read выбирает последнюю сохранённую policy запись каждого дня через параметризованный DISTINCT ON на сервере. Range≤31дня с одним дополнительным baseline; LIMIT≤31 до materialization. Нужные пользователю7/14/30дней возвращаются с явными пробелами. Истёкшая строка скрывается непосредственно при чтении. JSON с неверной identity/формой даёт unavailable, не подменяется нулевым capture.

## Проверки

- DashboardHistoryTests:7unit/HTTP PASS внутри общего policy28набора и актуального main883; UTC/zero/null/gap/policy/baseline/validation/no-store/no GET side effects.
- DashboardHistoryPersistenceTests:4real-PG PASS в `artifacts/verification/integrated83-85/history-periodic-pg2.trx`: concurrent winner, immutable replay/TTL, rollback/restart/no-backfill, latest policy/exact expiry, actual-clock cleanup и cancellation.
- Первый PG прогон сохранил3ошибки EF10 projection translation `EmptyProjectionMember`. DISTINCT ON исправляет server query, assertions/границы сохранены; повтор4PASS. Отдельные2ошибки83 heartbeat error allowlist исправлены и сохранены в том же failed TRX.
- Release build3:0warnings/errors. EF compiled model и migration snapshot согласованы; forward SQL23 дважды применён к новой owned migration_smoke55879. Пользовательская БД1234 не изменялась.
- WinForms F80 использует exact1.1.0, выбирает history window на сервере и отображает отдельный count metric; новые transport/presenter/native/capture проверки выполняются отдельно.

Общий historical product-score0..1 требует fixed cohort/reference policy и остаётся отдельной отложенной [TASK89](../Tasks/TASK_89_FIXED_REFERENCE_PRODUCT_HISTORY.md). Daily counts не объявляются этим score.
