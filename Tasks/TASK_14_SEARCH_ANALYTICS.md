> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 14 — Поисковые индикаторы одной выгрузки Google Trends

Статус: **локальный этап выполнен**, 2026-10-18. Пользователь явно утвердил формулы, freshness и выбор одной выгрузки по ID.

## Проблема и согласованный результат

Ручные выгрузки сохраняются, но search_interest/search_delta всегда null. Новый optional GoogleTrendsImportId выбирает ровно один immutable batch. Автоматического latest selection и смешивания batches/Wordstat нет; без выбора search остаётся null. Несуществующий/expired выбранный batch завершает job явной ошибкой, без подмены другой выгрузкой. Несовпадение incarnation/отсутствие mapping исключает только соответствующую игру.

Search interest — арифметическое среднее 7 индексов завершённых UTC-суток; delta — это среднее минус среднее предыдущих 7 суток. Общий конец окна E определяется последним завершённым bucket выбранного batch, не последним удачным значением отдельной игры; E не позже comparison anchor, возраст до 48 часов включительно. При partial последнем bucket E=RangeEnd−1d, иначе RangeEnd. Любой 0/<1/missing/partial в нужных 7 точках даёт null этому компоненту; предыдущая плохая неделя не обнуляет пригодный текущий interest. Никакой интерполяции, нулевой подстановки или отката к более старому удачному окну.

Окна [E−7d,E) и [E−14d,E−7d) общие для всех игр; публичный период отчёта не меняется. Region='' совместим с пустым request.Regions; региональный batch — с одним точно совпадающим регионом. Languages не поддерживается. Минимальный expiry учитывает batch/родителей/наблюдения, все точки batch входят в прежний общий limit 50000. Manual_reported не превращается в observed, ручное сопоставление не объявляется независимо проверенным.

## Критерии приёмки

- [x] Optional request/input/evidence и validation сохраняют совместимость старых jobs/JSON; выбор ID требует google_trends в sourceIds, Guid.Empty запрещён.
- [x] RR reader читает одну live/as-of batch и bounded parents/incarnations, включает полное содержимое в capacity и срок снимка. Missing/expired/invalid batch не заменяется автоматически.
- [x] Чистый calculator реализует два независимых средних/разность, общие UTC окна и 48h freshness, strict missing/zero/partial, scope/identity/incarnation/provenance и deterministic diagnostics.
- [x] Отдельная нормализация по import/context/window/scope подключена к прежним весам Popularity/Growth в новой версии; прочие пропуски/фазы/confidence не выдумываются.
- [x] Snapshot/InputsJson/JSON/CSV сохраняют выбранный batch, параметры, сырой результат и evidence; старые снимки остаются неизменными и читаемыми.
- [x] Проверены unit/API/PostgreSQL/export, meaningful полный scoring pipeline, legacy, capacity/retention и сборка; документы обновлены фактическими результатами.

## Границы и зависимости

Основа — [TASK 13](TASK_13_GOOGLE_TRENDS_IMPORT.md) и [TASK 12](TASK_12_VISITS_ACCELERATION.md), выполнены локально. Новых migration/dependencies/автоматического API-доступа не требуется. Отзыв batches, межвыгрузочная калибровка, Wordstat, confidence/пороги и реальная экспертная приёмка остаются отдельно. Предыдущая проверка — 707 тестов; полный итог TASK 14 приведён ниже. Сводка — [TASK.md](TASK.md), порядок — [roadmap](ROADMAP_TASKS.md), дальнейшая работа — [бэклог](../.agents/references/BACKLOG.md). Выключение компьютера отменено.


## Реализация и фактические проверки

**605 general + 132 PostgreSQL + 25 cache + 48 export = 810 passed, 0 failed, 0 skipped**. Сборка всех 19 проектов — **0 warnings, 0 errors**. Доказательства: четыре TestResults/search-score-final-*.trx, соответствующие логи, search-score-build.log и search-score-summary.json. Target general 605 и PostgreSQL 132 также прошли. Новых application dependencies и миграций нет; прежний package audit не выдаётся за повторный.

Проверены общий E, обе границы freshness 48h, completed/partial day, независимость средних, negative/zero delta, 0/<1/missing/raw conflicts, scope/incarnation, отсутствие выбора/автовыбора/value fallback, порядок входов, 8 games и legacy DTO. API проверяет EmptyGuid/source dependency до backend и сохраняет явный ID. RR reader проверен на выбранную/expired/future/corrupt batch, parent lookup вне фильтра, changed incarnation, общий budget manual+game+YT и min expiry, неизменные окна при 7d/14d/30d.

Сквозной PostgreSQL pipeline сохраняет вычисленные Popularity/Growth 0/1, SearchIndicators/SearchPolicy, исходную batch и provenance с ограниченным expiry; последующий импорт не меняет прежний snapshot. Для YT fixture публикация current−7d+5m предшествует baseline current−7d+10m, который допустим по ранее согласованной tolerance: фиктивной истории до публикации нет. Отдельный composition regression даёт scores 0.10/0.90, доказывая существующий вес 0.10 поиска в обоих scores без перераспределения. Opportunity остаётся null, phase/confidence — insufficient_history/low.

JSON/CSV сохраняют manual provenance/query/context/полную series, policy, raw means/delta и usable counts. Сохранены первые 49 CSV-колонок, добавлено 12; historical optional fields дают пустые новые колонки. V1–v4 snapshots не пересчитываются. Независимый review не выявил существенных проблем. Ссылки документации и git diff --check проверены; синтетические данные находились только во временных fixtures. Реальных пользовательских CSV, API провайдеров и deployment не было.

Следующая работа: внешняя сводная оценка интереса, competition/freshness, confidence и пороги фаз, репрезентативная ручная оценка, реальные внешние доступы и эксплуатация. Отзыв batch/межвыгрузочная калибровка и Wordstat отдельно не реализованы; явный выбор и утверждённые Google Trends формулы закрыты этим этапом. Основания — [ADR-0010](../.agents/references/ARCHITECTURE_LOG.md#adr-0010).

Последующее состояние: [TASK 15](TASK_15_EXTERNAL_INTEREST.md) реализовал утверждённую сводную оценку внешнего интереса. Competition/freshness/confidence и пороги фаз остаются открытыми.
