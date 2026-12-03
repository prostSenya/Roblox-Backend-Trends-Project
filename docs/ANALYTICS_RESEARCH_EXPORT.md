# Исследовательская выгрузка TASK 105–106

Инструмент: `tools/AnalyticsResearchExport`. Это локальная промежуточная приёмка, не TASK107 и не новый operational алгоритм. Формулы берутся из существующих `TemporalCcuCalculator` и `TemporalVisitsCalculator`; v7, qualification, promotion/exclusion, квоты, API/Contracts, retention и production deployment не меняются.

## Выходные файлы

- `games-analytics.csv`: одна строка на distinct UniverseId без CCU-порога; metadata identity/name/description/genre/creator/developer/created/updated, текущий CCU с age/status/reason, последнее comparable наблюдение каждой метрики, stored monitoring mode, qualification и отдельные gate/stored-mode причины. Для6h/24h/3d/7d — quality-gated time-weighted mean, preliminary observed-time mean, adjacent equal-window growth%/absolute, current/previous coverage, count, covered seconds, longest gap, bounds/status/reason; VisitsPerDay с отдельными quality reasons.
- `cleaning-christmas-history.csv`: полный retained comparable raw CCU/Visits выбранных cleaning/christmas/winter игр за `[AsOf−14d,AsOf]`, UniverseId/**GameName**/UTC/value/unit/quality/persisted/adapter/ObservationId, matched themes и selection provenance. Carry-prelude до начала14d нужен только расчётам, в raw-файл не входит. Идентичные timestamps с разными IDs и конфликты сохраняются; CLI не интерполирует и не скрывает пропуски.
- `metadata.json`: общие AsOfUtc/visibility/history/carry bounds, точные counts, scope, policy/profile и thresholds, calibrated=false, тематические правила, ограничения и plain JSON EXPLAIN.

CSV: UTF-8 BOM, invariant decimals, ISO8601 UTC, RFC4180 quotes/newlines, blank для null. Формулы в текстовых ячейках экранируются апострофом; отрицательные числовые метрики остаются числами. Файлы сначала создаются в отдельной временной sibling-папке, затем весь каталог атомарно переименовывается. Существующий destination не перезаписывается. При ошибке/cancellation/capacity/неполном offline input итоговая папка не публикуется.

Тематический выбор — **исследовательский**: accepted/current mechanic/theme label с совпадением слова или keyword substring в name/description: cleaning=`clean,sweep`, christmas=`christmas,xmas`, winter=`winter,snow`. Каждое совпадение помечается `accepted_current_label:...` либо `keyword_heuristic:...`. Это не принятая классификация, не оценка тренда, не универсальный алгоритм группировки. False positives/negatives возможны. Примерные темы не добавлены в Domain/Application алгоритмы.

## Read-only локальная БД/копия

```powershell
dotnet run --project tools/AnalyticsResearchExport -- '2026-11-30T00:00:00Z' 15 0.85 0.85 'E:/Admin/Exports/analytics-105-106' 300
```

Connection string задаётся только через `ROBLOX_TRENDS_DIAGNOSTIC_CONNECTION`, вне репозитория/command line. Предпочтительна SELECT-only роль. Команда не разрешает production подключение сама по себе; доступ и cost/preflight согласует основной агент/оператор. На VPS инструмент не устанавливается без отдельной авторизации.

Параметры carry/minimum overall coverage/minimum quarter coverage обязательны и явны. Пример15min/85%/85% — гипотеза high-frequency research, не calibration acceptance и не operational default. Для coarse6h истории требуется отдельно выбранный профиль с честным названием и ограничениями.

Corpus reader: union retained `discovery_origins`, `games`, `roblox_chart_tracking_snapshots`, `universe_scan_candidates` с persisted≤AsOf; origins также fetched≤AsOf. Все retained scan statuses, включая excluded, сохраняются для аудита; eligibility и CCU не отфильтровывают игры. `CensusSources` объясняет происхождение. Scan candidates — зарегистрированные найденные игры, не диапазон отсутствующих Universe IDs. Origin-only/chart-only/scan-only игра без metadata остаётся в census. Orphan observations без любой записи в этих четырёх источниках не объявляются tracked games.

Один repeatable-read/read-only snapshot, общий фиксированный visibility instant и AsOf, keyset по UniverseId, pages≤100, ≤100000 игр, ≤50000 comparable observations на игру, fail-closed без LIMIT-truncation. Read horizon14d+carry, carry≤24h; source/unit/quality/global scope/instant-window/nonnegative integer/persisted/as-of/retained predicates совпадают с growth reader. Last-observed timestamps запрашиваются отдельными bounded latest index seeks за весь retained горизонт. Mutable metadata/accepted labels отражают видимый текущий retained snapshot, не восстановленную историю изменений as-of. Stored mode не выдаётся за eligibility/trial override. StoredMonitoringReason относится к monitoring mode, не подменяет причины temporal quality.

Таймаут каждого statement10s, lock1s, cancellation; CLI deadline по умолчанию300s, явно1..1800s. Plain EXPLAIN FORMAT JSON initial catalog/history SELECT; ANALYZE не запускается. Local reader census union повторяется при keyset pages: на большом production corpus сначала операторский plain-plan/cost gate; для production используется отдельная ограниченная read-only extraction и локальный offline расчёт. Успех маленькой fixture не доказывает production latency.

CurrentCCU — последнее source-comparable значение с единственным значением на timestamp и возрастом≤явного carry; stale/missing/conflict дают blank с причиной. Средние по неполному окну доступны только как ObservedTimeMean; MeanCcu/MeanGrowth требуют quality gates. Нулевой baseline не превращается в бесконечный рост. Visits policy106 требует точные boundary samples и отсутствие reset/conflict/long gaps, поэтому при обычном асинхронном сборе VisitsPerDay часто blank с `boundary_observation_missing`; никаких дополнительных Visits интерполяций инструмент не вводит.

## Offline JSONL / JSONL.GZ

`ROBLOX_TRENDS_RESEARCH_INPUT` задаёт путь к локальной read-only выгрузке. При наличии этого пути connection string не используется. Та же CLI-команда и тот же writer/calculators создают итоговые CSV; .gz декодируется потоково. Удалённый backend не обновляется.

Первая JSONL строка — `ResearchReadSummary`: `Version=analytics-research-export-v1`, Scope, AsOfUtc, VisibilityUtc, HistoryStartUtc=AsOf−14d, CarryStartUtc≤HistoryStart−carry и≥AsOf−15d, точные Games/Pages/Observations, CatalogPlan/ObservationPlan (JSON arrays, допустимо[] при отдельно сохранённом preflight). Далее одна строка на `ResearchCatalogGame` в строго возрастающем UniverseId. Схема публичных record — `PostgresAnalyticsResearchReader.cs`; поля имён case-insensitive, даты UTC Z, decimal передавать JSON number без float-потери. Дополнительные optional поля LastCcuObservedAtUtc, LastVisitsObservedAtUtc, UpdatedAtUtc nullable.

Observations каждой игры — `DiagnosticObservation`: Id, UniverseId, ObservedAtUtc, MetricKey, Value, UnitScale, DataQuality, PersistedAtUtc, AdapterVersion. Все IDs уникальны, rows≤50000/game; значения/time/metric/unit/quality проверяются, итоговые counts обязаны совпасть с manifest. Прерванный JSONL не становится успешной partial выгрузкой. Source/entity/region/window/expiry predicates должен обеспечить read-only extractor: компактный offline формат не содержит этих полей и не может независимо доказать retention происхождение. Evidence extractor, общий source snapshot и SHA256 сохраняются рядом оператором.

Дополнительные lineage guards: VisibilityUtc≥AsOfUtc; все переданные metadata timestamps — UTC; qualification snapshot≤AsOf. Optional LastCcu/LastVisits должны быть UTC≤AsOf и совпадать с max timestamp соответствующей непустой истории. Если история метрики пуста, optional last timestamp может находиться только **до** read horizon: недавняя заявленная точка при пустых rows означает неполную/несогласованную копию и отклоняется. Это предотвращает отрицательный CurrentAgeSeconds и ложную полноту offline данных.

## Проверки

Первый CLI build0 warnings/0 errors PASS. Initial test build выявил конфликт top-level Program с API Program, устранён именованным ResearchExportProgram; следующее compile выявило неоднозначность target-typed `new(db)` после source delegate overload, тесты исправлены явным reader constructor. Начальная PG проверка4/4 PASS: весь census106 игр/2pages, concurrent insert исключён тем жеRR snapshot; weighted18h×2000+6h×10000=4000; raw14d/selection provenance; CSV escaping; cancellation/no partial directory.

Focused PostgreSQL suite сначала **5/5 PASS,0 skips**:106-game all-source census/2pages/singleRR concurrent insert; weighted4000 и current/previous window quality; field/header count; UTF8 CSV escaping; local PG→offline **JSONL.GZ CSV byte parity**; truncated JSONL rejection; cancellation cleanup; per-game50001 capacity fail-closed без partial directory. Capacity bulk seed отключает telemetry trigger только transactionally в disposable fixture, reader/tool никогда этого не делает. CLI usage smoke exit2 PASS.

После peer review lineage и добавления GameName/итоговых имён файлов — **11/11 PASS,0 skips,7.45s**. Шесть дополнительных malformed fixtures проверяют future CCU/Visits latest timestamps, non-UTC latest/metadata, VisibilityUtc<AsOf и несоответствие latest фактической истории; каждая проверяет отсутствие опубликованной partial directory. Команда: `dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --no-restore --filter FullyQualifiedName~AnalyticsResearchExportTests --logger 'console;verbosity=normal'`.

Production факты/экспорт основного агента фиксируются отдельно, не подменяются локальными fixture результатами. JSON timestamps extractor обязан нормализовать до UTC `Z`: строки PostgreSQL `+00:00` могут десериализоваться в .NET DateTimeKind.Local, поэтому без нормализации строгая UTC-проверка их отклонит.

## Безопасный запуск на VPS и воспроизведение

На VPS при приёмке обнаружен release statistics104-d0a1a783ccc73847. TASK105–106 доступны как отдельные инструменты .NET 10. Для этой выгрузки использован операторский read-only снимок и локальный запуск. Достаточно передать локальному CLI подтверждённый снимок. Установка в действующий release, остановка службы и миграции ему не требуются.

1. Проверьте ограниченный план чтения и состояние коллектора. Для повторного полного извлечения согласуйте окно. На данном размере базы запросы по всей таблице и чтение случайными индексными блоками на пробе упирались в таймауты.
2. С доверенной локальной машины запустите контролируемое извлечение с операторским доступом. Утилита сохраняет один временной срез и прекращает работу при ошибке. Команда зависит от проверенного VPS и текущей схемы. Для другого окружения сначала проверьте адрес, роли, таблицы и план.
3. Соберите снимок командой `python scripts/Assemble-AnalyticsOfflineSnapshot.py <compact.jsonl.gz> <offline.jsonl.gz>`. Запустите локальный CLI по инструкции выше. Для отчёта используйте `python scripts/Build-AnalyticsAcceptanceReport.py --snapshot <offline.jsonl.gz> --export-dir <delivery> --evidence-dir <evidence>`.
4. Если понадобится выполнить CLI на Linux, сначала отдельно опубликуйте и проверьте операторский бинарник на тестовой PostgreSQL той же схемы. После согласования разместите пакет в изолированном каталоге, проверьте контрольную сумму и передайте источнику только read-only доступ. Для полного каталога используйте проверенный путь через снимок. Для возврата достаточно удалить отдельный пакет.
