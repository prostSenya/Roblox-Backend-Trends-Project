# Сверка плана аналитики с рабочим backend

Дата: 2026-11-30. Проверен рабочий checkout на HEAD `3ff6d34dabf6d1ed79f2b8928b931c46998e3cc8`, включая существующие незакоммиченные изменения. HEAD сам по себе не описывает всё рабочее дерево и не доказывает состав production. Внешние подключения, запросы Roblox, изменение БД и deployment в рамках этой сверки не выполнялись.

Исходный документ прочитан из `E:/Admin/Downloads/Roblox_Trends_Codex_Implementation_Plan.md`: на старте файл `docs/Roblox_Trends_Codex_Implementation_Plan.md` отсутствовал. Это предлагаемое развитие и источник проверяемых утверждений, а не отчёт о выполнении и не самостоятельная авторизация на внешние действия. Поручение пользователя разрешает локальную реализацию 105–106 и декомпозицию дальнейших этапов; предложения документа о порогах не становятся утверждённой operational policy.

## Подтверждённые исходниками положения

Пути в таблице относятся к корню репозитория.

| Утверждение | Проверенный источник и результат |
| --- | --- |
| Legacy growth рассчитан под 6h cadence | `src/Roblox.Trends.Application/Growth/GameGrowthPolicy.cs`: `roblox-growth-observation-v1-draft`, latest 8h, baseline ±3h, gap 9h, bucket 6h, coverage 0.75, периоды 1/3/7d. Это явно draft. |
| Среднее зависит от sampling density | `GameGrowthCalculator.ComputeWindow`: `inside.Sum(point => point.Value / inside.Length)`; `SampledMean` — арифметическое среднее, coverage — доля различных шестичасовых buckets. `GrowthChange` сравнивает endpoints. Добавление samples при том же уровне может менять среднее: это подтверждённая формула, а не установленный масштаб ошибки на live данных. |
| Защита части temporal quality уже существует | `GameGrowthCalculator.Calculate/ComputeWindow`: идентичные timestamps группируются; conflicting values, stale latest, отсутствие baseline, interior gap, Visits reset и insufficient slot coverage мешают подтверждённому результату. Это нужно сохранить в legacy API. |
| Qualification имеет cadence assumptions | `src/Roblox.Trends.Application/Growth/GameQualificationPolicy.cs` содержит и policy, и `GameQualificationEvaluator.Evaluate`: CCU +50%, минимум +10 и 3 confirming samples; Visits +35%, минимум прироста 30/day, минимум rate 50/day, 2 intervals; confirmation использует `MinimumVisitsRateIncreasePerDay / 4m`. При более частом сборе такое подтверждение требует отдельной версии, без автоматического переноса порогов. |
| Есть существующее weighted mean | `src/Roblox.Trends.Application/Monitoring/UniverseCandidatePolicy.cs`, private `TrySummarize`: интегрирование duration-weighted CCU, carry/gap максимум 6h, требование baseline и полного допустимого интервала. `Decide` управляет promotion/exclusion. Выделение общего подхода возможно, но подмена этого operational алгоритма новым partial-coverage расчётом нарушила бы прежнюю семантику. |
| Каталог показывает point-to-point | `src/Roblox.Trends.Infrastructure.Persistence/PostgresDiscoveryCatalogBrowser.cs`, `MetricJoins/BaselineJoin/BaselineSeek`: latest CCU/Visits не старше 8h, nearest baseline к latest−24h в пределах 21–27h; индексные predecessor/successor seeks с прежними tie-breaks. Это не сравнение двух средних. |
| Каталог использует retained persisted qualification | В том же browser выбирается latest nonexpired `candidate_monitor_snapshots`, затем проверяются persisted age, `GameQualificationPolicy.Version` и наличие свежего observation. При непрохождении возвращается `undetermined`. Не всякий `undetermined` означает недостаточную CCU историю: возможны missing/stale/version mismatch или отсутствие freshness evidence. |
| Growth reader bounded лишь по horizon/cohort | `PostgresGameGrowthReader`: horizon 15d, ranking candidates cap 10000, batch 200; history cursor `(observed_at_utc,id)` и `limit+1`. Внутренняя `ReadAsync` не имеет общего row cap: нельзя считать её готовым bounded export всего каталога. |
| Thematic membership — current, не historic | `PostgresLabelTrendReader.ReadAsync`: retained games + accepted classifications с `EvidenceCurrent`; scope прямо `current_retained_accepted_labels_not_historical_asof`. Observation as-of не восстанавливает прежние review decisions. |
| Early signals уже существуют | `Application/Mechanics/EarlyTrendSignals.cs`: draft `roblox-early-label-signal-v1-draft`, 3 snapshots, ≥3 eligible/rising, rising-share gate в evaluator, ≥2 developer display names, ≥2 recent games, top positive share ≤75%. Display name не доказывает независимость владельцев. |
| Retention нельзя расширить агрегатом | `TrendsDbContext.Configure<T>`: SQL CHECK `expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'`, query filters; `PrepareRetention` задаёт до 45d и запрещает изменение timestamp. `PostgresRetentionCleanup` удаляет истёкшие данные. Derived history не даёт разрешения продлевать исходный срок. |

Есть важное различие predicates. `PostgresGameGrowthReader` требует source/entity/metric/unit/observed quality/global scope/instant window/nonnegative integer, `observed_at <= asof`, `persisted_at <= asof` и неистёкшие строки. Каталожный freshness `EXISTS` намеренно проверяет более узкий набор условий: Universe ID, Roblox/game, CCU либо Visits, observed quality, expiry и свежий observed timestamp. Он не проверяет unit, scope, instant window, integer value или persisted-as-of. Диагностика обязана отдельно воспроизводить точный catalog predicate и отдельно показывать качество comparable истории. Незаметно усилить freshness при добавлении диагностики означало бы изменить existing behavior.

## Фактический путь данных и переиспользование

1. `CatalogStatisticsPeriodicWorker.ExecuteAsync` работает только в scheduler role при включённом `Worker:CatalogStatistics:Enabled`; проверяет scheduler controls, вызывает `ICatalogStatisticsScheduler`, ожидает 30s (при ошибке 10s). `WorkerSettings.Read` проверяет shared-budget prerequisite. Это code behavior, не доказательство текущих runtime flags.
2. `PostgresCatalogStatisticsScheduler.RunOnceAsync` использует durable PG очередь, advisory transaction lock, 5-minute round, cap 5000 games и batches до 50. Учитывает pending jobs, attempts, eligibility и reserve 24h. Локальные planner settings `enable_bitmapscan=off`, `jit=off` ограничены транзакцией TASK103.
3. Collection worker исполняет `CatalogStatisticsJobHandler.ExecuteAsync`: Roblox adapter `CollectAsync` возвращает observations. Omitted universe остаётся unknown, произвольный zero не создаётся. `PostgresObservationStore.SaveAndCompleteAsync` проверяет lease/fencing и атомарно сохраняет observations/завершает job. `CollectionJobHandler` сохраняет legacy collection путь.
4. `PostgresCandidateMonitoring.RunOnceAsync` отдельно выбирает due games, читает 15d comparable CCU/Visits, вызывает legacy qualification и сохраняет monitoring snapshots. Частота statistics jobs сама по себе не доказывает своевременный пересчёт snapshots.
5. `RobloxDiscoveryCatalogEndpoints` → `/api/v1/roblox/discovery/candidates/search` → `PostgresDiscoveryCatalogBrowser.BrowseAsync`; `GameGrowthEndpoints` → `/api/v1/roblox/growth/games/{universeId}` и `/history` → `PostgresGameGrowthReader` → existing calculators. Для первой локальной V2 достаточно нового вычислителя и отдельного диагностического чтения; менять прежние DTO/routes не требуется.
6. Classification, accepted evidence и thematic readers уже существуют (`PostgresContentClassification`, `PostgresLabelTrendReader`, `MechanicThemeCombinations`, `TrendLifecycle`, `TrendOpportunities`). TASK110 должен адаптировать эти компоненты, а не вводить вторую систему классификации.

## Проверка TASK и ROADMAP

На старте максимальный номер — 104; диапазон 105–112 свободен. Действующий сводный порядок находится в `Tasks/ROADMAP_TASKS.md`; `docs/ROADMAP.md`, на который ссылается старый дизайн-документ, отсутствует. Старая ссылка не заменяет текущий roadmap. Верхние checkpoints `Tasks/TASK.md`, roadmap и BACKLOG новее оставленных ниже исторических записей: старое «не установлено» нельзя читать как актуальное состояние после TASK104.

| Задача | Что документально установлено и что остаётся |
| --- | --- |
| 78 | v7 pilot принят 2026-10-21; representative calibration открыта. Новая Roblox-only temporal policy не должна менять v7 weights, scores, immutable snapshots. |
| 91–92 | Широкий discovery bootstrap и batch statistics уже реализованы; code path переиспользуется. 5-minute target не является фактическим cycle SLA при shared quota. |
| 93 | Durable local quota deferral уже есть; failed attempts нельзя снова расходовать при shared budget wait. Его регрессию сохранять. |
| 94–95 | Universe scan, retained campaign и correction первого failed auto-seed / late promotion уже реализованы. Кампания ограничена 30d, promotion не получает post-deadline факты. Сохранять exclusion/eligibility. |
| 99–100 | Catalog indexed seeks/условные joins/page projection и exact package проверены локально, включая 2.4m-observation benchmark. TASK104 указывает этот пакет как фактический production baseline; старое «не применено» в TASK100 — история на дату локальной сдачи. |
| 103–104 | Исправлен scheduler MAX/bitmap history lookup и transaction planner policy; TASK104 сообщает completed51/deferred30/failed0 и fresh CCU/Visits за 2026-11-26 09:23:58–09:29:34 UTC. Это 5min36s, не проверка стабильности на 30 ноября. |

Сбой 26 октября–26 ноября подтверждён сохранённым отчётом TASK103/104, но текущая глубина retained истории и конкретные gaps пяти исследуемых игр без новых данных неизвестны. Факт repair не восстанавливает отсутствующие наблюдения.

## Разделение фактов и гипотез

Подтверждены исходниками: density-dependent legacy mean, шестичасовые qualification assumptions, различные predicates и отдельные pipelines statistics/qualification, bounded horizon/cohort, текущая membership, неизменяемый TTL. Подтверждено исторической документацией: предыдущий collection outage и краткое восстановление 26 ноября. Это разные виды evidence.

Не проверены в этой сверке: сегодняшние worker overrides/roles, quota utilization, actual cadence/coverage, scheduler backlog, число stale/version-mismatch snapshots, metadata/creator coverage, количество accepted current labels, table/index sizes, cleanup lag и названия пяти Universe IDs. Без разрешённого read-only runtime evidence нельзя утверждать, что именно snapshot scheduling или слабая история сейчас являются причиной `undetermined`. Никакие calibration thresholds или числовой SLA отсюда не следуют.

## Порядок и gates

- 105: ограниченная read-only диагностика, export пяти IDs и seeded actual-PG cases для missing/stale/version mismatch/retention. Technical baseline открывает независимый локальный calculator 106; отсутствие live данных отмечается явно и не подменяется synthetic evidence.
- 106: отдельная versioned temporal calculation с explicit cadence parameters; weighted coverage, conflict barriers, соседние равные окна и meaningful tests. Actual-reader parity проверяет, что PG отбор и pure calculator используют одни и те же retained comparable points. Legacy calculator/contracts/eligibility остаются прежними.
- 107 и 108 после 106: research qualification и fixed comparable market cohort. Пороговые решения и calibration отдельно; operational exclusion не получает новый сигнал автоматически.
- 109 после 106/108: bounded read model/export, согласованный контракт, immutable generation, benchmark до снятия caps. Существующий browser не заменяется до доказанного соответствия.
- 110 после 106/108: thematic metrics на существующих classifications с membership limitations и overlap/owner evidence.
- 111: дизайн можно вести независимо; schema/retention implementation только после отдельного решения. Aggregates raw-equivalence, expiry, late arrivals и retry обязательны.
- 112: regression scheduling/quota/scan/catalog + realistic PG load + calibration + package; production rollout отдельным поручением.

Проверки этого отчёта: исходники и перечисленные существующие TASK прочитаны локально; пути и методы сверены поиском. Backend tests, PG execution и runtime measurements этим документальным срезом не выполнялись; их фактические результаты ведутся в TASK105/106. Никаких новых PASS на основании старого suite не заявляется.
