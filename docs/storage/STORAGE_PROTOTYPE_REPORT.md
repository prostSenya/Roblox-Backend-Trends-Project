# Компактная история Roblox — прототип TASK 118 / 111

## Scope

Изучен backend из `Roblox-Trends-SourceOnly.zip`, Web API и корневые файлы из двух дополнительных архивов. Все 20 solution projects присутствуют. Ссылочные документы `.agents/references` отсутствуют. Исходные архивы сохранены неизменными. Рабочие данные production не читались и не изменялись. .NET SDK, PostgreSQL и Docker в среде подготовки патча недоступны; не считать C# и PG проверенными.

## 1. Карта изменений и рисков

| Компонент | Зависимость | Решение для будущей интеграции |
|---|---|---|
| `RobloxSourceAdapter.AddObservation` | Три `ObservationDto`, общий observed/collected/window timestamp; per-metric provenance JSON | Специализированный sample только для подтверждённого семейства Roblox Games; unknown/legacy формы сохранить как отдельный путь |
| `PostgresObservationStore.SaveAsync` | Отдельный INSERT, semantic key из source/entity/metric/unit/windows/observed/region/language; payload hash включает value/quality/provenance/version; конфликт не равен повтору | Не заменять ключ одним `(universe,timestamp)` без проверки; сохранить identity и conflict, JobFence и атомарный completion |
| `ObservationRow`, `RetainedRow`, `TrendsDbContext` | ID, hashes, expiry/persisted, times, region/language, provenance; TTL и фильтры | Отдельно проверить полное поле-поле восстановление; metric-specific expiry/persisted не объединять произвольно |
| `PostgresCatalogStatisticsScheduler`, `PostgresCandidateMonitoring`, `PostgresUniverseCandidateRegistry` | Latest CCU, due, история, operational eligibility | Ускорить чтение после parity; не менять operational rules в этом патче |
| `PostgresGameGrowthReader`, `PostgresGameGrowthCardReader`, `PostgresAnalyticsResearchReader`, `PostgresAnalyticsDiagnostics` | История, курсоры, качество, разные вычислительные окна | Явное разделение raw/rollups; не выдавать rollup за raw sample |
| `PostgresDiscoveryCatalogBrowser`, `PostgresMonitoredGamesReader`, `PostgresTrendCatalog`, `PostgresMonitoringDiagnosticsReader` | Latest observations и freshness | Отдельный latest view/reader с parity |
| `PostgresLabelTrendReader`, `PostgresEarlyTrendSignalReader`, `PostgresMechanicThemeCombinationReader`, `PostgresContentClassification`, `PostgresAnalysisInputReader` | Evidence, рост, классификация и snapshots | Проверка семантики каждого потребителя; legacy arithmetic sample mean не подменять time-weighted без отдельной версии |
| `PostgresMonitoringAlertStore`, `PostgresRetentionCleanup` | Observations, expiry, alerts, bounded DELETE | Не удалять индекс expiry; проверить точное lineage и cleanup |
| `PostgresMonitoringEventReader`, `MonitoringDiagnosticsEndpoints` | `/api/v1/monitoring/events`; фильтры kind/source/universe/job/run; commit-ordered cursor, 410 expired cursor | Все пять filter indexes имеют потенциального потребителя, нулевой idx_scan после reset не доказательство. Отдельная versioned политика событий, без сброса clock/cursor |

Миграция `20261020230000_MonitoringEvents` создаёт AFTER INSERT trigger на `game_observations`, event key `observation:` + semantic key, корреляция по UUID observation, и singleton row lock. Поэтому отключение trigger, смена event cardinality или DROP indexes меняют контракт/производительность, а не только размер. Внешний WinForms-клиент не передан: его требования к event stream неизвестны. Для нового event model сначала отдельно подтвердить контракты и выгоду: сокращение detail, batch summary или queryable history без потери committed cursor semantics. Старые события нельзя произвольно удалять или продлевать.

## 2. Что реализовано

`Prototype-CompactHistory.py` принимает локальный тематический CSV TASK 113, сгруппированный по UniverseId. Требует неизменный as-of, UTC timestamps, известные metrics/units, observed quality и целые значения. Нормализует повторяющийся экспортный контекст одинаково для обоих вариантов. Wide sample группирует по точному timestamp, adapter, quality, контексту. Для каждой метрики сохраняет value, собственный persisted timestamp и ObservationId. Несколько значений одной метрики не перетираются, а раскладываются в дополнительные строки. Missing остаётся null. Для каждой игры восстановленные строки из записанной SQLite сравниваются как мультимножество исходных нормализованных полей. `PRAGMA integrity_check` всех файлов. Утилита создаёт только новый output-dir; существующий каталог не перезаписывается. При ошибке partial output не считать валидным: только успешный exit и summary.json обозначают конец прогона.

Агрегация CCU: half-open `[start,end)`, bounded carry 15 минут, 85% общей и каждой четверти, UTC aligned. Хранятся точный integer area (CCU × microseconds), covered time, coverage по четырём частям, leading/trailing/longest gap, first/last timestamp, count (без повторного учёта carry), observed min/peak, conflict/invalid. Среднее = area / covered_us, не среднее арифметическое средних. Непригодное окно не превращается в ноль. Six-hour merge проверяется against прямой raw calculation. Visit summaries хранят реальные endpoints, count, gaps, resets/conflicts; exact-edge delta только при выполнении условий TASK 106. Favorites — gauge endpoints и extrema, не Visits-like cumulative count. В этой выгрузке Favorites нет. Незаконченный последний час не агрегируется. Начальный час может быть partial. Rollups обоих уровней сохранены одновременно только для сравнения, не для production retention.

C# `HistoricalCcuRollupCalculator` — isolated Application calculator, uses original `TemporalCcuCalculator` with optional integral capture. `BuildHour`, `MergeHours` (6,12,24 UTC-aligned hours) preserve coverage and carry, check matching as-of/policy. `Calculate` uses no capture allocation. New component not registered in DI nor used by live reads. C# tests added, not run; decimal precision for extreme artificial values remains to validate. No persistence of C# rollups yet.

## 3. Измерение

Input: локальная `cleaning-christmas-history(2).csv`, as-of 2026-12-02T16:03:48.0105850Z. 170 distinct games with rows, 259 894 CCU + 259 894 Visits, no Favorites. Python 9/9 PASS, 200 seeded random merges within test. Real replay 17.804 seconds; 519 788/519 788 fields round-trip rows. 4 077/4 077 six-hour CCU matches (area/coverage/part coverage/gaps/first-last/count/peak/min/flags). Complete CCU: 24 530/25 650 1h, 3 922/4 077 6h. Exact-edge Visits complete 0/25 650 and 0/4 077: expected limitation of current policy, not fabricated zeros.

| Local SQLite file | Rows | Physical bytes |
|---|---:|---:|
| raw.sqlite | 519 788 observations | 135 131 136 |
| compact.sqlite | 259 894 samples | 76 046 336 |
| rollups.sqlite | 25 650 hourly + 4 077 six-hour | 21 311 488 |

44% savings (43.7%) in compact-vs-normalized-raw SQLite experiment. Not a PG benchmark: SQLite layout, index set, constraints and storage differ, original production provenance/semantic/payload hashes/expiry/collected/window/source are absent in the CSV. Raw SQLite has per-observation uniqueness and history index; compact SQLite uses composite group identity, not equivalent independent per-metric ID indexes. Round-trip validates this exported dataset, not the full PostgreSQL row semantics. Rollups are lossy in raw time detail; no deletion in experiment. Database files not included in patch. Only aggregate measurement JSON is shared.

## 4. Recommended staged production design (not DDL)

1. Save and restore verified PG18 backup off VPS. Current 2.6 GiB free is not suitable for in-place full copy, VACUUM FULL, index rebuild or large migration. Preserve other service DoubleTrouble. Use separate disposable PG18/local machine and existing retention constraints. No storage capacity claim until benchmark.
2. Group only known Roblox official sample identity. Source version, common timestamp/window, source/quality + explicit per-metric actual value, own UUID, persist/expire, provenance and semantic/payload identity must remain recoverable. Keep separate fallback for unsupported values, versions, regions, conflicts and mixed-source history. Consider dictionary-coded invariant fields and binary SHA-256 after measuring representation and verifying byte/semantic equivalence. Numeric type must support actual range (e.g. observed Visits > 31 billion). Use nullable metrics; no invented zero.
3. Evaluate event detail independently. Measure event-by-kind bytes and index/query usage on stable stats; benchmark batch/sample events and compatibility for filter/cursor/alerts. Retain clock monotonicity and commit order; do not silently repurpose existing v1 cursor.
4. Initial design: latest 7 days compact raw; days 7–14 hour aggregates; days 14–45 six-hour aggregates. These are candidate age tiers, not approved retention changes. Need expiry lineage per contributing evidence and carry from preceding bucket; never restart TTL from aggregation time. Cannot keep derived information beyond permitted source expiry; if evidence expires within a bucket, use earliest applicable expiry or rebuild with remaining eligible evidence. No backup/rollup retention extension by copying. Maintain correct visibility for arbitrary as-of and late arrivals or restrict published rollups to final, versioned snapshots with explicit quality. Keep raw until parity and policy acceptance, do not mix both representations as double-counted data. Need warm raw horizon >= 14 days if exact arbitrary adjacent 7d windows required; 7d proposal is insufficient for exact rolling 7d growth. Alternative: 14d compact raw + 14–45d hourly or 6h summaries, evaluate disk before choosing. Fixed-aligned rollups do not answer arbitrary partial bucket queries exactly.
5. Actual PG18 benchmark on disposable data 100k / 1m / 5m samples, same constraints and event semantics; measure table/index bytes, WAL, write latency and CPU/RAM, history queries, ranking, qualification, cleanup, reader parity, restart/rebuild/crash. No deployment until owner reviews retention, parity, disk budget, client and rollback.

## 5. Reproduction (local workstation only)

```powershell
python scripts/Test-CompactHistoryPrototype.py
python scripts/Prototype-CompactHistory.py --input "E:\path\cleaning-christmas-history(2).csv" --output-dir "E:\RobloxBackups\storage-prototype-01"
dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj --filter "FullyQualifiedName~HistoricalCcuRollupCalculatorTests|FullyQualifiedName~TemporalCcuCalculatorTests|FullyQualifiedName~TemporalVisitsCalculatorTests"
```

Python stdlib 3.10+; allow sufficient local disk, do not run on full VPS. Use a new output directory. Output includes original-data SQLite files subject to existing access/retention policy. The C# command is a pending gate, not evidence of passing. Follow with full solution regression before integrating. No build/release binaries, production configuration or raw research data in the patch.
