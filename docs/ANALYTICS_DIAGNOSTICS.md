# TASK 105 — локальная диагностика истории

Дата: 2026-11-30. Production и Roblox API не вызывались. Реализован операторский read-only срез; полный production baseline ещё не получен. Сверка исходного аудита: [ANALYTICS_PLAN_AUDIT.md](ANALYTICS_PLAN_AUDIT.md).

## Запуск

Отдельный проект `tools/AnalyticsDiagnostics/AnalyticsDiagnostics.csproj` использует существующий Persistence/Npgsql. Передать connection string через `ROBLOX_TRENDS_DIAGNOSTIC_CONNECTION`, предпочтительно PostgreSQL роль с SELECT-only правами. Не сохранять connection string в репозитории или аргументах команды. Наличие CLI не разрешает подключение к production: оно требует отдельного согласования.

```powershell
dotnet run --project tools/AnalyticsDiagnostics -- '10774051115,10773059991,10772543706,10775447387,10421901778' '2026-11-16T00:00:00Z' '2026-11-30T00:00:00Z' 5 'analytics105.json'
```

Названия пяти игр требуют сверки с текущим каталогом; `selectedMetadata` показывает только реально retained metadata. Отсутствующая игра/метрика возвращает count=0, null timestamps/age, coverage=0 и один gap. Это отсутствие данных, а не нулевой CCU. Реальные нули сохраняются. JSON содержит версию, границы, явную cadence, полный экспорт выбранного ограниченного набора с UTC, ID, metric/value/unit/dataQuality/persisted/adapterVersion. Ошибки не превращаются в пустой успешный отчёт. После полного получения результата файл заменяется через временный файл в той же папке; connection strings/SQL exception text не печатаются.

Ограничения: 1–10 различных положительных IDs, UTC, не более 14 дней, as-of не в будущем, максимум 50000 строк. При 50001 строке операция завершается ошибкой без частичного экспорта. Собственная repeatable-read read-only transaction; statement timeout 10s, lock timeout 1s, общий CLI deadline 30s и CancellationToken. Существующая внешняя transaction отклоняется. Jobs/snapshots не создаются; schema/retention/API/Contracts не меняются.

## Что означает результат

`Metrics` раздельно для CCU и Visits: число уникальных timestamps, первая/последняя точка **в запрошенном периоде**, возраст последней точки, обычная медиана интервалов (среднее двух средних при чётном количестве), nearest-rank p95, максимальный внутренний интервал. Gaps включают внутренние интервалы длиннее cadence, а также начальную/конечную дыру длиннее cadence. Coverage — доля непустых cadence slots, привязанных к StartUtc; это sampling diagnostic, не time-weighted coverage и не средний CCU. Дубликаты timestamps не увеличивают coverage; исходные строки с разными ID экспортируются без потерь, conflicts не скрываются.

Observations повторяют predicates `PostgresGameGrowthReader`: Roblox/game, observed, корректная пара metric/unit, global region/language, instant window, nonnegative integer, observed/persisted <= as-of, retained на момент SQL. Нет интерполяции через октябрь–ноябрь и нет pre-window predecessor: temporal расчёт должен считать отсутствующее покрытие границы. Первая точка в окне не доказывает глубину всей retained БД.

`Qualifications` повторяет **текущую retained** выборку `PostgresDiscoveryCatalogBrowser`: latest nonexpired snapshot по persisted/id, свежесть 8h, версия `GameQualificationPolicy.Version`, broad fresh-observation predicate. Последний намеренно не равен growth comparability: unit/region/language/instant-window/integer/persisted-as-of в catalog freshness не проверяются. Причины разделены на missing_retained_snapshot, stale_snapshot, version_mismatch, no_fresh_observation, stored_undetermined и current; stored reason — причина monitoring mode, она не выдаётся за восстановленный qualification reason. Expired snapshots считаются missing, как в каталоге. `SnapshotAfterAsOfUtc` явно обнаруживает snapshot позднее заданного as-of. Это не историческая реконструкция membership/snapshot as-of: current retained metadata/labels также не реконструируются. Для текущего baseline использовать текущий as-of и учитывать отдельный флаг.

`OperationalSummary`: состояния jobs, error_code и oldest available в **запрошенном периоде**; deferred можно отличать по сохранённому error_code/status. Это не полный глобальный backlog и не гарантированная история всех deferrals. Metadata/creator-ID и accepted/current mechanic/theme labels относятся только к выбранным IDs. Table sizes/index sizes и `pg_stat_user_tables` estimates/dead tuples/autovacuum/analyze относятся к пяти указанным таблицам. Autovacuum не доказывает application cleanup success. Индексы и plain `EXPLAIN (FORMAT JSON)` реального bounded observation SELECT включены в отчёт. EXPLAIN ANALYZE не запускается. Tiny fixtures могут закономерно выбирать Seq Scan; actual production latency этим не доказана.

## Путь данных и defaults

`CatalogStatisticsPeriodicWorker.ExecuteAsync` (scheduler) → `PostgresCatalogStatisticsScheduler.RunOnceAsync` (5-minute rounds, batches до50) → persisted jobs → collection `TrendWorker` → `CatalogStatisticsJobHandler` → `RobloxSourceAdapter` → `PostgresObservationStore` → `game_observations`. Чтение: `PostgresGameGrowthReader` → `GameGrowthCalculator`/`GameQualificationEvaluator`; scheduler `PostgresCandidateMonitoring` сохраняет `candidate_monitor_snapshots`; catalog browser использует сохранённую qualification с freshness/version gates. Dashboard/research v7 scores отдельно.

`WorkerSettings.Read`: role default collection, source roblox, poll2s/lease2min/schedule5min; catalog monitoring/statistics и universe scan требуют explicit flags, shared budget; значения runtime overrides не получены. `CatalogStatisticsPeriodicWorker` проверяет scheduler controls каждые30s. `GameGrowthPolicy`: coarse6h slots, current freshness8h, baseline±3h, max gap9h, minimum coverage75%. Свежий5min scheduler не превращает прежнюю coarse qualification policy в high-frequency policy. Реальная частота, quota pressure и причины undetermined пяти игр без разрешённой live выгрузки неизвестны.

## Отдельный temporal preview TASK 106

Добавить три явных аргумента после output: max-carry minutes, minimum coverage0..1, minimum quarter coverage0..1. Например `15 0.85 0.85` — **неутверждённая исследовательская гипотеза**, не operational default. Тогда JSON обёртка содержит `Diagnostics`, `Temporal`: mean6h и соседние24h/3d/7d CCU comparisons. Каждый результат сохраняет draft policy/profile, bounds, quality, coverage/reason. Данных до StartUtc нет; windows за его пределами и отсутствующая boundary carry остаются неполными. API/rankings/qualification/promotion/exclusion не используют эти результаты.

## Проверки и открытые gates

CLI build: PASS, 0 warnings/0 errors. Первый disposable PostgreSQL suite:2 PASS; расширение filters:3 PASS; median/boundaries:4 PASS. Финальный suite **6/6 PASS,0 skips,20s**: source/unit/scope/window/future/late-persistence filters; missing/stale/version/freshness reasons; retained expiry и реальные нули; median/boundary gaps; actual PostgreSQL→temporal nonuniform18h×2000+6h×10000 =4000 при coverage1; cancellation;50001-row capacity fail-closed без jobs и потери строк. Проверены реальные history indexes и plain JSON plan. Все тесты используют существующий `PostgresFixture`, который создаёт/удаляет отдельную disposable DB; исходная пользовательская DB не меняется. Docker недоступен, установленный PostgreSQL17 доступен через настроенный test connection.

Команда: `dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --no-restore --filter FullyQualifiedName~AnalyticsDiagnosticsTests --logger 'console;verbosity=normal'`.

Первый расширенный6-test запуск:4 PASS/2 FAIL. Выявлены проблемы fixture: bulk INSERT50001 с per-row telemetry превысил30s; timestamps .NET100ns против PostgreSQL1µs дали расхождение среднего4000 на~2.78e-8. Fixture исправлена: UTC bounds выровнены до microsecond, telemetry insert-trigger выключается/восстанавливается **только в seed transaction собственной disposable DB**, с transactional rollback при ошибке; reader этого не делает. Эти результаты не интерпретируются как production performance или ошибка формулы.

Финальный CLI build после temporal preview:PASS0 warnings/0 errors; invalid usage возвращает exit2, missing connection — exit1, output-файл отсутствует; исключение печатается только как категория без connection details.

Открыто: разрешённая read-only production выгрузка пяти игр/названия, actual retained depth всего корпуса, full-catalog freshness/mode ratios, global oldest due, longitudinal growth rate (нужны минимум два снимка), application cleanup success и планы/latency на representative corpus. Локальные tests не доказывают production причины и текущую стабильность сбора. Результаты нового temporal preview не являются calibration acceptance.
