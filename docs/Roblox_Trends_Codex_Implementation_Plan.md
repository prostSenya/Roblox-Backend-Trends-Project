# Roblox Trends Analytics — план доработки аналитики трендов

Дата: 30.11.2026 · Статус: предлагаемое ТЗ для Codex, не отчёт о реализации.

## 0. Задача и контекст

Нужно превратить существующий Roblox Trends Analytics в инструмент раннего обнаружения растущих игровых механик, жанров и сеттингов. Основной сценарий: найти несколько независимо растущих игр, понять общую механику и тематику, обнаружить нишу до насыщения и выбрать идею небольшого прототипа. Исследовательские примеры: Cleaning, Christmas, Ragdoll, Animals, Throw. Не зашивать эти примеры в алгоритмы.

Текущая выгрузка каталога 1000+ CCU показывает последний CCU и изменение между двумя замерами примерно за сутки. Она не позволяет надёжно отделить тренд от суточной/недельной сезонности, событий, пропусков сбора и изменения состава каталога. Необходимо расширить существующую аналитику, не создавать второй независимый бэкенд и не ломать работающий сбор статистики.

**Ожидаемый результат:** достоверные средние CCU за окна, сравнение соседних окон, оценка качества истории, рост относительно сопоставимой когорты, прозрачная квалификация игр, тематические тренды и экспорт, достаточный для независимого анализа в Excel или AI-инструменте.

### 0.1. Инструкция агенту

- Начни с чтения `AGENTS.md`/`.agents/`, действующих project design, policy, `Tasks/TASK.md`, `Tasks/ROADMAP_TASKS.md` и последних задач, в особенности TASK 78, 91–95, 99–100, 103–104. Найди фактические расположения файлов и текущий HEAD; не предполагай, что присланный архив совпадает с текущей веткой или production.
- Приведённые ниже номера TASK 105–112 предложены исходя из последнего известного TASK 104. Если заняты — используй следующие свободные номера. Добавь отдельные задачи в существующую систему документации, укажи зависимости, исходно открытые чек-листы и gates. Не переписывай старые отчёты как завершённые новые задачи.
- Работай небольшими проверяемыми срезами: characterization/RED → минимальная реализация → GREEN → regression → отчёт. При отсутствии SDK/PG/части репозитория не симулируй результаты. Не останавливай все этапы из-за недоступного VPS: выполняй независимые локальные части и фиксируй блокеры.
- Не меняй production, не запускай live-запросы к Roblox, не деплой, не увеличивай квоты, не меняй секреты, TLS, настройки VPS, Redis, lifecycle cleanup или schema без отдельного разрешения и gates. Не выводи credentials в логи, отчёты или экспорт. Диагностика production — отдельно и только с разрешённым read-only доступом.
- Сохрани совместимость существующих API, desktop-клиента и контрактов. Не меняй значение существующего поля под тем же именем. Для несовместимого изменения — новый versioned contract и согласованный rollout. Не дублируй серверные алгоритмы на frontend.
- Работай по принципам минимального изменения, composition, DI, тестируемых pure-функций. Используй существующие TimeProvider, CancellationToken, job/lease/fencing, SQL helpers и политики качества. Не вводи новый фреймворк, сервис или брокер без доказанной необходимости.
- Константы, предложенные здесь, являются стартовыми гипотезами, а не утверждёнными статистическими порогами. Отличай technical correctness от calibration acceptance. Сохрани утверждённые в TASK 78 веса и семантику v7 pilot; не смешивай его оценки с новой Roblox-only аналитикой без отдельного policy gate.

### 0.2. Проверенные основания из архива

| Компонент | Состояние в предоставленном срезе |
|---|---|
| `Tasks/TASK_104_STATISTICS_SCHEDULING_DELIVERY.md` | 26.11.2026 подтверждено восстановление сохранения CCU/Visits после перерыва с 26.10; live-приёмка всего 5 мин 36 с; не доказывает текущую долгосрочную стабильность. |
| `Application/Growth/GameGrowthPolicy.cs` | Политика draft для шестичасовых наблюдений: freshness 8h, baseline ±3h, maximum gap 9h, slots 6h, min slot coverage 75%, окна 1/3/7d. |
| `Application/Growth/GameGrowthCalculator.cs` | `SampledMean` — обычное среднее наблюдений, изменения — point-to-point; имеются проверки конфликтов, пропусков и Visits reset. |
| `Application/Growth/GameQualificationPolicy.cs` | Rising от +50% среднего CCU и других условий либо +35% Visits rate; подтверждение по 3 CCU samples/2 Visits intervals. Политика experimental для 6h. |
| `Application/Monitoring/UniverseCandidatePolicy.cs` | `TrySummarize` уже содержит расчёт взвешенного по времени среднего; изучить условия покрытия и reuse, не копировать без проверки. |
| `Infrastructure.Persistence/PostgresDiscoveryCatalogBrowser.cs` | Последний CCU до 8h, point-to-point ~24h, отдельные SQL pages, qualification из сохранённого snapshot актуальной версии. |
| `Infrastructure.Persistence/PostgresGameGrowthReader.cs` | 15d horizon, лимит 10 000 ranking candidates, history page с cursor. |
| `Infrastructure.Persistence/PostgresCandidateMonitoring.cs` | Отдельный расчёт/хранение candidate monitoring snapshots. |
| `Infrastructure.Persistence/PostgresLabelTrendReader.cs` | Текущие retained accepted labels с актуальными доказательствами, не историческая membership as-of. |
| `Application/Mechanics/EarlyTrendSignals.cs` | Draft early signal: >=3 eligible/rising games, >=60% rising, >=2 developer names, >=2 recent games, concentration <=75%, 3 history snapshots и прочие gates. |
| `TrendsDbContext.cs`, `PostgresRetentionCleanup.cs`, TASK 94 | Immutable TTL до 45 суток, включая DB CHECK на 1080h; бессрочный реестр запрещён действующей политикой. |

Пути сокращены относительно `src/Roblox.Trends.*`. Фактические настройки VPS, исходники отдельного API/WinForms, полная тестовая инфраструктура и live БД не подтверждены этим архивом. Повторно проверь в рабочем репозитории. Не объявляй гипотезу о причине `undetermined` установленной без данных.

## 1. Приоритеты и зависимости

| Этап (предложенный ID) | Результат | Приоритет / gate |
|---|---|---|
| 105 — Analytics Diagnostics & Baseline | Диагностика качества данных, read-only история, причины unknown | P0, первый этап |
| 106 — Temporal Analytics V2 | Единый time-weighted calculation, окна и качество | P0, после baseline |
| 107 — Qualification & Freshness | Версионированный research signal, диагностика snapshots | P0, после 106 |
| 108 — Catalog Market Baseline | Сопоставимые когорты, относительный рост | P0, после 106 |
| 109 — Research Read Model & Export | Быстрый API/read model, расширенная выгрузка | P0, после 106/108; часть диагностики ранее |
| 110 — Mechanics & Theme Trends | Тематические группы, сочетания и supply/demand | P1, после 106/108; инвентаризация параллельно |
| 111 — Historical Aggregates & Retention Review | Агрегаты и политика хранения | Дизайн P0; долгий retention только после разрешения |
| 112 — Integration, Calibration & Delivery | Проверка под нагрузкой, интеграция клиента, пакет поставки | После принятых срезов; deploy отдельно |

Не требуется реализовать весь план одним патчем. Начать с 105–106; после их приёмки новые поля можно открыть через отдельный диагностический read model, не ожидая долгосрочного хранения и тематической классификации.

## 2. TASK 105 — Analytics Diagnostics & Baseline

**Цель:** выяснить, насколько регулярно реально собираются CCU и почему классификация становится `undetermined`.

### Реализация

1. Найти фактическую конфигурацию Worker roles, statistics scheduling, candidate monitoring, shared quota, активных источников. В отчёте отдельно показать code defaults и runtime overrides, если доступна обезличенная конфигурация. Не подменять отсутствие runtime evidence значениями defaults.
2. Создать безопасные read-only диагностические запросы/CLI или использовать существующие endpoints. Они должны работать с ограниченным временем выполнения, диапазоном дат, batch/page size и UniverseId. Не выгружать всю сырую БД. Проверить реальные индексы и план запроса на disposable PG, без нагрузочного EXPLAIN ANALYZE на production.
3. Диагностика статистики: last observed, observation age, median/p95/max interval, gaps, count, coverage, доля игр со свежими наблюдениями, active/reserve/probe, очередь completed/deferred/failed, возраст самой старой due job. Проверять отдельно CCU и Visits.
4. Диагностика классификации: latest snapshot time, snapshot age, policy version, status/reason, freshness predicate, expiry, количество записей current/stale/version mismatch/missing, очереди пересчёта. Разделить причины `undetermined`: нет результата, устарел, версия не совпала, нет свежих наблюдений, недостаточная история, другие подтверждённые причины. Точная логика должна соответствовать существующему SQL.
5. Вывести глубину реально retained истории, объёмы таблиц/индексов, скорости роста, состояние cleanup, количество accepted/current mechanic и theme labels, охват metadata/creator ID. Не читать секреты.
6. Создать экспорт наблюдений выбранных игр в CSV/JSON: `UniverseId`, `ObservedAtUtc`, `MetricKey`, `Value`, `UnitScale`, `DataQuality`, при необходимости `PersistedAtUtc`, явная версия/период. Включать только source-comparable, retained данные, действующие policy predicates. Не пропускать ошибки молча.

Набор для первоначального исследования (UniverseId; сверить названия по каталогу): Ballpit 10774051115; Bugs 10773059991; Sweep The Moon 10772543706; Deep Clean ASMR 10775447387; Clean Everything 10421901778. Период до 14 дней в пределах retention. Отсутствие истории из-за сбоя октября–ноября обозначить как gap, не интерполировать через него.

### Приёмка

- [ ] Документирован фактический путь от API до observations, затем до catalogue и qualification, с файлами/методами.
- [ ] Диагностика воспроизводима на тестовой PG с известными сценариями stale/missing/version mismatch/retention. Запросы read-only; не создают jobs и не меняют snapshots.
- [ ] Данные по пяти играм экспортируются без потерь/дубликатов, с UTC и понятным отсутствием истории; если live недоступен, локальный тест + инструкции оператору, а не ложный live PASS.
- [ ] В отчёте отдельно перечислены выявленные реальные причины и непроверенные гипотезы.

## 3. TASK 106 — Temporal Analytics V2

**Цель:** сделать единый корректный вычислитель временных рядов, не зависимый от плотности наблюдений.

### 3.1. Семантика вычислений

Сохранить старые point-to-point поля и контракты. Добавить новую версию временной политики (имя выбрать согласно conventions). Не использовать количество наблюдений как вес CCU.

Для окна `[startUtc, endUtc)` использовать piecewise constant (last known value) как прозрачное начальное правило интеграции. Каждый валидный sample покрывает от своего времени до следующего sample, конца окна или max carry, в зависимости от того, что наступает раньше. Для начала окна допустима предыдущая валидная точка только в рамках carry. Не экстраполировать через длинные пробелы, конфликт или за as-of; не принимать будущие наблюдения. Использовать полуоткрытые интервалы для исключения двойного учёта. Числа и UTC — deterministic, decimal для вычислений, округление только на границе представления.

```
coveredSeconds = сумма длительностей подтверждённых неперекрывающихся интервалов
weightedSum = сумма(CCU * coveredSeconds_i)
observedTimeMean = weightedSum / coveredSeconds (null при 0)
coverage = coveredSeconds / windowSeconds
meanForTrend = observedTimeMean только при пройденных quality gates
```

Возвращать coverage, sampleCount, longestGap, coveredSeconds, window bounds, maxCarry, observedAt bounds, status/reason, policy version. Partial average можно отображать как предварительный, но не использовать для подтверждённого роста или ранжирования по полному периоду. Отсутствующие значения не равны нулю. Нулевой CCU при реальном валидном ответе — валидная точка. Конфликтующие значения на одном timestamp не выбирать произвольно: сохранить прежнюю защиту и причину. Повтор идентичного sample дедуплицировать.

Carry и минимальное покрытие должны зависеть от утверждённой cadence policy (а не от фактических больших пропусков). Предлагаемый пилот: для активной 5-minute cadence max carry 15 минут; покрытие для сравнения окон >=85%, дополнительные проверки покрытия по крупным частям окна. Для более редкой cadence проектировать отдельные profiles. Старую 6h историю не объявлять эквивалентной новой: либо отдельный coarse профиль с явными ограничениями, либо insufficient для high-frequency сравнения. Все пороги документировать и тестировать. Точные значения требуют согласования, не применять автоматически к operational promotion/exclusion.

### 3.2. Показатели

- `CurrentCcu`, `CurrentObservedAtUtc`, `CurrentAgeSeconds` — как сейчас, с явной свежестью.
- `PointChange24hPercent`, actual baseline timestamp и elapsed — сохранить текущую логику ~24h, явно обозначить point-to-point.
- `MeanCcu6h`, `MeanCcu24h`, `MeanCcu3d`, `MeanCcu7d` — при качественном покрытии.
- `MeanGrowth24h`, `MeanGrowth3d`, `MeanGrowth7d` — соседние неперекрывающиеся окна одинаковой длины с единым as-of. Например, для 7d требуются две недели данных. `MeanGrowthPercent = (currentMean / previousMean - 1) * 100`; отдельно `MeanDeltaCcu`.
- `PeakObservedCcu24h`, `PeakObservedCcu7d` — максимум наблюдений, не гарантированный истинный пик; статус покрытия рядом. Min optional.
- При нулевом baseline процент null с reason `zero_baseline`, абсолютный рост сохраняется; отдельный признак new/emerging при необходимости. При неполноте любого сравниваемого окна не выдавать полноценный процент.
- Same weekday/time comparison: как отдельный показатель, при сопоставимой истории; для новых игр недоступен. Не сдвигать окно назад произвольно ради получения значения.
- Visits: отдельный вычислитель delta/time, не усреднять накопительные счётчики как CCU; учитывать фактическое время, counter reset, конфликты, отсутствие наблюдений. Не считать Visits/day уникальными пользователями. Соседние равные окна, comparable coverage, не выдавать reset за отрицательную популярность. Условия распределения дельты по границам окна документировать, не изобретать посещения в пробелах.

Использовать существующие `GameGrowthCalculator`, `GameGrowthPolicy`, `UniverseCandidatePolicy` как точки интеграции. Сначала добавить pure calculation и покрытие. Затем заменить/адаптировать потребителей только с characterization tests и version gate. `UniverseCandidatePolicy` управляет жизненным циклом кандидатов, поэтому изменение его семантики — отдельная review; до неё сохранить operational behavior.

### 3.3. Тесты (обязательно)

- [ ] Постоянный CCU, регулярные/нерегулярные замеры, exact edges, previous carry-in.
- [ ] 18h по 2000 и 6h по 10000 дают 4000 при полном покрытии; дополнительные вечерние samples не меняют результат.
- [ ] Long gap, missed window, stale latest, будущая точка, одинаковые timestamps, duplicates/conflicts, реальные нули, baseline zero, overflow bounds.
- [ ] Сравнение двух соседних окон, 24h/3d/7d, одинаковое UTC as-of, разные sampling frequencies и DST/timezone presentation.
- [ ] Новая игра с 1–2 днями данных имеет short-window/early сигнал при достаточном покрытии, но не выдуманный 7d growth.
- [ ] Visits reset и разные интервалы; нет завышенной скорости из-за одного некорректного sample.
- [ ] Старые contract fixtures и operational promotion/exclusion semantics сохранены.
- [ ] Actual PG reader returns same result as pure calculator на тестовых наблюдениях.

## 4. TASK 107 — Qualification & Freshness

**Цель:** отделить research trend signal от operational monitoring eligibility и сделать причину каждого решения объяснимой.

- Сохранить существующий `Qualification` / operational policy v1 для совместимости до согласованной миграции. Добавить отдельную versioned research qualification либо V2 contract с явным переключением. Не превращать отсутствие rising в доказательство падения.
- Перевести подтверждение CCU с количества соседних samples на покрытие времени/независимых временных buckets. Например, подтверждение в >=3 различных часовых buckets на протяжении >=3 часов — лишь стартовая гипотеза; сравнить с прежними 6h gates, провести calibration. Не давать burst за 10 минут полноценный сигнал. Visits confirmation нормализовать по длительности интервала и независимым buckets, не использовать фиксированный divisor 4 для пятиминутного сбора.
- Предлагаемые состояния research: `emerging`, `rising`, `stable_or_no_confirmed_growth`, `declining`, `insufficient_data`, `stale`. Это новые семантические статусы, не автоматически совместимые со старыми. Различать короткий сигнал и подтверждённый рост. Возвращать метрики, reasons, confidence/quality без выдуманного вероятностного score, bounds, policy version, calculatedAtUtc.
- Исследовать scheduling throughput `candidate_monitor_snapshots`, freshness mismatch 8h, backlog и expected cycle. Сначала доказать проблему. Если нужен фикс — targeted scheduling/read model change; использовать existing leases, fencing, durable defer, bounded batches. Не просто повышать TTL, не считать старый результат свежим, не менять квоту и не увеличивать параллелизм вслепую.
- Для пилота исходные пороги роста CCU +50% и Visits +35% считать историческими hypotheses, а не новым универсальным критерием. Предусмотреть пользовательские фильтры +25/+50/+100% независимо от qualification.

**Приёмка:** test burst vs sustained rise, missing vs zero, stale/version mismatch, new game vs insufficient weekly history, reset, falling vs no confirmed growth; настоящий read model показывает explainable reason. Старые `rising/undetermined/observed_not_rising/stable_low` сохраняют старую семантику. Ни один новый сигнал не вызывает автоматическое изменение eligibility без отдельной задачи.

## 5. TASK 108 — Catalog Market Baseline

**Цель:** отделить рост конкретной игры от фоновой динамики сопоставимой части каталога.

1. Для каждого периода брать одно as-of и одинаковые соседние окна для всех игр; eligibility определяется наличием качественных данных в обоих окнах, а не только текущим CCU >=1000. Исключить look-ahead: состав когорты определять по baseline/предварительно фиксированной выборке, отдельно анализировать новые входы и выходы.
2. Рассчитать market baseline по медиане индивидуальных ratios/changes. Дополнительно показать median, eligible/total, exclusions, распределение, sum CCU и чувствительность к лидерам. Не называть baseline всей платформой Roblox: это наблюдаемый каталог.
3. Предложить сегменты baseline по размеру игры на предыдущем окне (например, 100–999, 1000–9999, >=10000 mean CCU), по возможности жанру/возрасту. При малом N вернуть insufficient или явно обозначенный fallback на более широкий cohort; minimum N вынести в policy (пилот 30, калибровать). Не использовать тестируемую игру/группу как часть собственного benchmark при возможности; для сравнений групп определять leave-group-out либо явно раскрыть пересечение.

```
relativeGrowthPercent = ((1 + gameGrowthPercent/100)
                         / (1 + marketGrowthPercent/100) - 1) * 100
```

При baseline -100%, undefined ratio, zero baseline или неполной истории относительный рост null с reason. Отдельно `growthPercentagePointDifference = gameGrowthPercent - marketGrowthPercent` при необходимости, не смешивать.

4. Для новой игры без предыдущего окна — абсолютный mean/peak, короткие окна, entry сигнал, но не фальшивый relative 7d. Показывать список comparable cohort или machine-readable definition/version.
5. Считать baseline один раз на cohort/as-of, не заново на каждую строку. Не смешивать с v7 pilot нормализацией/score без review.

**Приёмка:** рост игры +60%, рынка +50% => relative +6.666…%; при одинаковом росте +50% => 0%; массовый субботний подъём не вызывает искусственное опережение; мегахит не определяет медиану; changing cohort, zero, missing и small sample тестируются. Сравнение двух файлов, выгруженных в разное время, остаётся историческим срезом, не замещает этот показатель.

## 6. TASK 109 — Research Read Model & Export

**Цель:** дать пользователю один источник для анализа сотен/тысяч игр, не вызывать 1000 индивидуальных запросов к Growth API и не замедлять сбор.

### 6.1. API и persistence

- Найти `IDiscoveryCatalogBrowser`, DTO/Contracts, действительные маршруты, consumer клиента и механизм export. Архив содержит `PostgresDiscoveryCatalogBrowser`, но актуальные исходники API и WinForms необходимо получить из соответствующих репозиториев. Сохранять существующий `/api/v1/roblox/discovery/candidates/search` и его контракт; новый read model/versioned endpoint согласовать по conventions.
- Сначала реализовать bounded calculation и benchmark на realistic PG history. Если live расчёт всего каталога дорог, создать incremental/materialized research read model с атомарным publish поколений, freshness/coverage и immutable snapshot semantics в рамках TTL. Не добавлять N+1, full scans raw history на каждый page или на каждый запрос. Фильтры/сортировка до pagination, стабильный tie-breaker UniverseId, NULLS LAST и явные semantics unknown.
- Зафиксировать `AsOfUtc`, cohort, policy version, generation/snapshot ID на всю выгрузку. Отдельные страницы должны ссылаться на одно immutable поколение либо материализованный список/результаты; одинаковый timestamp сам по себе не защищает от обновлений БД. Не удерживать долгую PostgreSQL-транзакцию между HTTP запросами. Истёкший snapshot возвращает явную ошибку, а не смешивает поколения.
- Поддержать ограниченные pages, cancellation, timeout, reuse существующего auth, TTL и jobs, если применимо. Проверить capacity gates 10k/20k и фактическую стоимость; не убирать защитные caps без benchmark.

### 6.2. Экспорт: предложенный состав

| Группа | Поля (точные names согласовать с контрактами) |
|---|---|
| Identity | UniverseId как точный ID, Name, PlaceId/URL если есть, Genre, Subgenre если подтверждён, CreatedAtUtc, AgeDays, UpdatedAtUtc, CreatorId/Type/Name, Description |
| Current | CurrentCcu, CurrentObservedAtUtc, ObservationAge, PointChange24hPct, BaselineObservedAtUtc, PointElapsedHours |
| Mean/peak | MeanCcu6h, MeanCcu24h, MeanCcu3d, MeanCcu7d, PeakObserved24h/7d |
| Growth | MeanGrowth24h/3d/7dPct, MeanDelta24h/3d/7dCcu, MarketGrowth24h/3d/7d, RelativeGrowth24h/3d/7d, same-weekday comparison если доступно |
| Visits | VisitsPerDay (legacy), comparable VisitsRate/growth (новая версия), Favorites (если есть) |
| Quality | coverage отдельно для current/previous каждого окна; status/reason per metric, sample counts, longest gaps, policy version |
| Monitoring | MonitoringMode, LegacyQualification, ResearchQualification, QualificationReason, CalculatedAtUtc, SnapshotAge |
| Classification | MechanicTags, ThemeTags, classification status/evidence version, unclassified отдельно |

Рейтинг лайков, subgenre и прочие поля выводить только из фактически доступных разрешённых источников; недоступное оставлять null с объяснением. Не подключать новый votes endpoint и не увеличивать HTTP budget в рамках этой задачи. Для 14/30d нужен отдельный history/retention gate.

Экспорт XLSX/CSV: читаемые названия, Excel numeric values/percentage format (10% = 0.10 в ячейке, контракт percent unit зафиксировать), ID без потери точности, UTC machine-readable, display local timezone опционально. Unknown не 0. Метаданные выгрузки: AsOfUtc, SnapshotId, CreatedAtUtc, filters, source scope, policy versions, row count, coverage limitations. Строки названия/описания экранировать от spreadsheet formula injection. CSV корректно quote/newlines, UTF-8. Если клиент строит XLSX локально, ему получать готовые показатели, не пересчитывать формулы.

### 6.3. UI / сценарии

- Сохранить текущий каталог и простой фильтр Current CCU >=1000.
- Добавить фильтр по mean CCU (период), growth period/threshold, relative growth, возрасту, quality, меткам, research qualification. Не смешивать Current CCU и mean CCU.
- Preset Main Research: mean CCU24h >=1000, рост сравнимых 3d/7d окон >=25% (выбранный период), положительный relative growth, приоритет свежим играм; если данных мало, явно предложить short window.
- Preset Early: CCU 100–999, короткая история с достаточным quality, положительный short-window signal. Порог +50/+100% — настройка, не hardcoded eligibility. Не исключать все старые игры.
- Preset Watchlist: ручные UniverseIds, включая Cleaning/Christmas референсы, независимо от падения ниже 1000.
- Export должен отражать те же фильтры/сортировку и snapshot, что UI. Предусмотреть исследовательский экспорт без порога CCU, включая известные малоактивные игры и missing отдельно, чтобы снижать survivorship bias.

**Приёмка:** seeded actual PG + API/contract + client integration при доступности; фильтры до pagination, стабильность под concurrent observations, нет дубликатов/пропусков, export counts/units совпадают, отдельный legacy compatibility test. Для 1000+ и 10k realistic cohort измерить p50/p95 latency, DB CPU/time, rows read, memory, размер экспорта. Не объявлять числовые SLA без измеренного baseline; предложить бюджет с владельцем.

## 7. TASK 110 — Mechanics & Theme Trends

**Цель:** искать группы независимо растущих игр по core mechanic, setting и их пересечениям.

1. Провести инвентаризацию существующих `PostgresContentClassification`, `PostgresLabelTrendReader`, `MechanicTrendPolicy`, `MechanicThemeCombinations`, `EarlyTrendSignals`, `TrendLifecycle`, `TrendOpportunities`. Не создавать параллельный классификатор там, где уже есть rules/proposal/accepted/evidence flow. Отдельно проверить, сколько принятых и актуальных меток реально доступно.
2. Мультиметки с нормализованными keys, раздельные оси: mechanic (Cleaning, Vacuum, Sorting, Throw, Ragdoll, Collection…), theme (Christmas, Winter, Animals, Horror, Space…), genre (официальный Roblox либо явно иной источник). Возможные core/meta loop tags отдельно, не считать title keyword доказательством. Примеры не закрытый список.
3. Классификация rules по title/description с evidence, source, confidence/reason, policy version; ambiguous → proposal/review, not automatically accepted. Если нужно AI-enrichment — отдельный opt-in, лимиты/стоимость/privacy/allowed provider и ручная валидация. Не считать неподтверждённое accepted. CreatorId/Type и reviewed owner groups использовать при оценке независимости, не только display name.
4. Существующую thematic analytics адаптировать к new mean-growth windows, относительному рынку, coverage. Показывать по группе: total tracked, classified coverage, eligible comparable, missing, median/aggregate growth, sum mean CCU (current/previous fixed cohort), growth vs market, absolute delta, rising count/share, concentration of positive growth top 1/top 3, distinct creators, game age, entrants/exits, новинки за 7/30d, долю достигших CCU thresholds при наблюдаемом denominator. Отдельно cohort of new games и fixed cohort; не выдавать долю успеха каталога за вероятность успеха всех релизов Roblox.
5. Показать топ механик, топ сеттингов и mechanic × theme combinations. Multi-label overlap допустим, но суммы между группами не складывать в общий рынок. Не считать два коррелирующих тега независимыми трендами. Для тематической группы применять достаточный sample N, breadth, concentration и независимость. Сохранить draft thresholds EarlyTrendSignals как отдельную legacy policy; калибровать новые, не выдавать их за доказанный predictor.
6. Историческая membership: `PostgresLabelTrendReader` использует current accepted labels. Не выдавать ретроспективное группирование по сегодняшним меткам за historical as-of. До разрешённого хранения истории — явно `current-membership historical view`; при новом snapshot хранить versioned group evidence/membership в рамках принятой retention.
7. Отдельно показывать growth vs competition: число новых отслеживаемых релизов, изменение доли успешных, распределение CCU, зависимость от лидера. Не вводить магический Opportunity Score; если нужен ranking, использовать explainable критерии или существующий draft `TrendOpportunities` с явными limitations.

**Приёмка:** набор игр с несколькими метками, пропусками, одной компанией/разными display names, мегахитом, новыми играми и changing membership; проверка агрегатов без двойного учёта внутри группы; корректные ранги/качество; ручная проверка нескольких реальных permitted examples после согласования. Неполные данные не превращаются в `no_signal` без причины.

## 8. TASK 111 — Historical Aggregates & Retention Review

**Цель:** снизить нагрузку на PostgreSQL и в перспективе дать долгосрочные сезонные сравнения.

В текущем проекте TTL <=45 суток — явное требование и database constraint. TASK 94 запрещает бессрочный registry. **Не обходить эту политику с помощью новых агрегатных таблиц, экспортов, snapshots, backups или продления persistedAtUtc.** Не продлевать срок исходных данных через derived records без разрешённой политики. Сначала изучить design/retention/source requirements, условия использования данных, требования владельца и оценку хранения. Сроки 90 дней/несколько лет из обсуждения — предложение, не принятое решение. Долгосрочный retention и миграции требуют отдельного policy gate.

### Дизайн (можно начать сразу)

- Сравнить raw history, hourly и daily aggregates, incremental recompute. Предложить logical tables/read models `game_hourly_statistics`, `game_daily_statistics`, `market_daily_statistics`, `label_daily_statistics` (имена предварительные). Для первой версии, если утверждён дизайн, агрегаты только внутри действующей retention с совместимым expiry; изменения schema через обычную migration процедуру, не production.
- Хранить `UniverseId`, bucketStartUtc, coveredSeconds, weightedCcuSum (с единицами), observedMin/Max, count, coverage/gaps/quality, visits delta/rate information, source, policy version, provenance/expiry. Недельные средние считать из сумм и coverage, а не average of hourly averages. Агрегаты должны согласовываться с raw calculation. Edge windows, late arrivals, conflicts, deduplication, correction/finalization и boundary carry — явно определить. Rebuild idempotent, crash-safe, bounded, без повторного начисления.
- Для as-of соблюдать observed/persisted time, version и expiry. Не позволять поздно сохранённому sample менять уже опубликованный immutable snapshot; выпускать новое поколение. Backfill только существующей retained истории с gates; не восстанавливать отсутствующие данные октября–ноября.
- Защитить cleanup: не удалять нужные валидные исходные наблюдения раньше разрешённого срока; контролировать lag и expiry. Не задерживать обязательное удаление истёкших данных. Если агрегат не готов к expiry, фиксировать gap/insufficient, не удерживать raw сверх политики.
- Рассчитать строки/диск/индексы/WAL/CPU на фактической частоте. Теоретический upper bound для 5000 игр, каждые 5 мин, 3 строки метрик: 4.32 млн строк/сутки, 194.4 млн/45d. Это не фактический объём базы. Для 10k игр × 365 дней одна daily row/game = 3.65 млн строк/год, только после разрешения долгой истории.
- После отдельного согласования долгой retention: schema/policy/cleanup/backup/export/auth/visibility gates, 14d/30d growth, seasonal year-over-year при реально накопленной истории. Не заявлять, что прошлогодние данные уже существуют.

**Приёмка дизайна:** отчёт с фактическим retention scope, вариантами хранения, расчётами нагрузки, tradeoffs, требуемыми решениями владельца. **Приёмка реализации после approval:** migration idempotency, exact expiration, raw-vs-aggregate equivalence, late/duplicate/reset/partial cases, crash/retry, concurrent processing, rollback plan и benchmark на disposable PG.

## 9. TASK 112 — Integration, Calibration & Delivery

- Провести full build/test существующих проектов и targeted unit/actual PostgreSQL/API/Contracts/WinForms tests по новым задачам. Использовать существующие скрипты, locked versions и runbooks. Не заменять actual PG тесты in-memory. Проверить отсутствие регрессии TASK 103 SQL scheduling, quota deferral TASK 93, Universe Scan TASK 94 и catalog read optimization TASK 99.
- Провести synthetic scenarios: weekend surge всей когорты, истинный sustained rise нескольких independent games, одиночный event spike, изменяющийся состав выборки, пропущенная неделя, нулевой baseline, неравномерный sampling, ложные keyword classifications. Отдельно calibration corpus permitted real examples согласно принятым policy docs. Не менять production-правила без evidence и approval.
- Локальный интеграционный тест под нагрузкой: realistic retained observations и catalog 1k/5k/10k+ с worker-like inserts, concurrency, pagination/export, cleanup. Сравнить до/после планы и runtime; убедиться, что аналитика не блокирует statistics writer, не увеличивает Roblox traffic, соблюдает memory/timeout limits.
- Собрать reproducible package, versioned schema/Contracts compatibility matrix и migration/rollback/runbook. Не устанавливать на VPS без отдельной команды пользователя и production preflight. Проверить backup/restore на тестовой среде, exact artifacts, auth/readiness/source health, job progress, fresh observations после rollout — в отдельной live-приёмке. Старый short smoke не выдавать за длительный мониторинг.

## 10. Что пока не делаем

- Не переписываем Discovery, Universe Scan, batch collection, очереди и весь backend.
- Не подключаем автоматически TikTok/YouTube/Wordstat/Drive или новые внешние источники; их текущие отдельные gates сохраняются.
- Не меняем 24 req/min, 2500 ms spacing и cadence/active eligibility без измерений и одобрения. Адаптивный monitoring возможен отдельной задачей после диагностики: fast for growing/new, slower stable, reserve; проверить влияние на coverage. Не считать это обязательным условием для первой аналитики.
- Не меняем действующую политику хранения 45d, не вводим бессрочный registry без approval.
- Не создаём новый произвольный AI trend score, не объявляем рост гарантией успеха, не используем цифры из демонстрационных графиков как реальные данные.
- Не требуем ручного пользовательского теста после каждой мелкой правки, но автоматические проверки и обязательные policy/production gates не пропускаем.

## 11. Definition of Done для каждого этапа

1. Отдельный TASK с scope, non-goals, dependencies, tests, acceptance; roadmap/backlog обновлены по факту.
2. Зафиксированы baseline, список изменённых файлов, policy/contract versions и reasoning для совместимости. Если менялась schema, отдельная миграция и безопасный rollback план.
3. Test commands, exit codes, actual pass/fail/skip counts, evidence paths и реальные ограничения в отчёте. Нет неподтверждённых PASS.
4. Критичные граничные случаи покрыты, старое поведение проверено. Пропуски не нули; unknown не false; old results не fresh; no fake data.
5. Документация API/export/units/quality/period semantics и короткая инструкция пользователю. Новые поля воспроизводимы по исходным observations.
6. Нет несанкционированных изменений VPS, пользовательской БД, квот, credentials, retention или production deploy.

## 12. Первая команда для Codex

> Прочитай этот документ и действующие инструкции репозитория. Сверь описанные находки с текущим HEAD, проверь существующие TASK и предложенные номера. Создай последовательные задачи в формате проекта, не закрывая их заранее. Начни с TASK 105 (диагностика, baseline, characterization tests, ограниченный экспорт истории пяти игр), затем выполни локальный независимый срез TASK 106 (time-weighted CCU и сравнение соседних окон) с тестами. Не меняй production, retention, Roblox quotas, действующую qualification/eligibility и существующие контракты без отдельного согласования. Если API/frontend или VPS недоступны, не выдумывай их реализацию: зафиксируй блокер и продолжай независимые backend работы. В конце каждого этапа сообщи, что реально сделано, какие проверки прошли, какие остались, и какие решения требуют владельца. Не реализуй остальные задачи одним неконтролируемым патчем.

## 13. Целевой пользовательский результат

Пользователь открывает программу, выбирает период 24h/3d/7d, минимальный mean/current CCU, порог роста, relative growth и quality. Получает ранжированные игры, видит фактическую историю и причины статусов, экспортирует единую воспроизводимую выборку. Далее выбирает mechanic/theme, смотрит число независимых растущих проектов, их распределение, входы/выходы и спрос относительно сопоставимого рынка. Может сравнить Cleaning с Ragdoll или Christmas с Animals, не принимая выходной день за рост ниши. Это инструмент для принятия решений, не обещание коммерческого успеха.
