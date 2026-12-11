# TASK 118/B — PostgreSQL compact-history lab

## Статус

Предыдущий патч TASK 118/111: пользователь сообщил успешную сборку .NET 10 и 44/44 тестов (`HistoricalCcuRollupCalculatorTests`, `TemporalCcuCalculatorTests`, `TemporalVisitsCalculatorTests`), 0 failed/skipped. Это подтверждает локальную сборку и выбранный набор тестов, но не production migration. Новый патч добавляет отдельную лабораторную модель PostgreSQL и две проверки. В среде подготовки нет запускаемого PostgreSQL и .NET SDK; новый набор ещё не выполнен. Никаких обращений к VPS.

## Цель и устройство

Исходный `PostgresObservationStore` сохраняет каждую метрику отдельной строкой с собственным UUID, двумя uppercase SHA-256 hex strings, numeric value, provenance, source, UTC-границами, persisted/expiry. `RobloxSourceAdapter.AddObservation` создаёт CCU/Visits/Favorites из одного instantaneous measurement; одинаковый observed timestamp, глобальный scope, фиксированные metric/unit и версия `roblox-games-v1.0`. Часть полей можно восстановить по профилю, но нельзя произвольно объединять индивидуальные идентичности и сроки хранения.

`tools/StorageLab/compact-roblox-history.sql` — SQL **для лаборатории**, не EF migration. Он работает только в отдельной БД с именем `trends_test_<32 hex>`. Создаёт собственную schema `compact_history_lab`:

- `raw`: точная копия структуры и индексов `public.game_observations` через `LIKE INCLUDING ALL`, без пользовательских триггеров. Содержит только синтетические данные теста.
- `samples`: одна строка на `(universe_id, observed_at_utc)` и до трёх nullable composite slots. В каждом slot сохраняются оригинальный UUID, целочисленное значение BIGINT, оба хеша в binary 32-byte форме, точный исходный provenance, собственные persisted и expiry. Common fields восстанавливаются только у строго подходящего профиля. Уникальные per-slot индексы по UUID и semantic key, общий history PK и индекс ближайшего expiry.
- `fallback`: остальные observations в прежнем полном формате, включая неизвестный source/version, нестандартные измерения, региональные/дробные значения и неоднозначные группы с повтором подходящей метрики. Нестандартные строки не перезаписываются и не превращаются в нули.
- `reconstructed`: read-only view восстанавливает все 21 поля исходной строки. `round_trip_mismatches` сравнивает исходную и восстановленную мультимножества в двух направлениях через `EXCEPT ALL`. Это равенство SQL-значений, не побайтовое равенство физических страниц или numeric textual scale.

Загрузка одноразовая, источник должен оставаться стабильным. SQL не меняет public таблицы, API, scheduler, retention, event cursor и operational qualification. Физическое удаление истёкших metric slots, блокировки live upserts, уникальность ключей глобально между slots и fallback, полноценная reader integration ещё не реализованы. Новый индексный дизайн не эквивалентен всем существующим контрактам live writer; не применять как production migration.

## Проверки

`CompactHistoryStorageTests` запускает две проверки на существующем PostgresFixture с настоящими миграциями в случайной disposable database. Дополнительный fixture отклоняет нелокальный host до создания базы. SQL тоже проверяет имя database. Оба теста заканчивают transaction rollback, существующий fixture удаляет только свою временную базу. Не направлять тестовую конфигурацию или SSH tunnel на VPS.

1. 12 synthetic observations по 4 играм: полная тройка, missing Favorites, duplicate CCU, unsupported region/fraction/version. Ожидается 2 compact samples + 7 fallback rows, 0 mismatches, нулевой CCU сохраняется, Visits >31 млрд, индивидуальная граница expiry сохраняется. Проверяется также число видимых метрик на точной границе expiry.
2. Storage measurement: default 1000 samples (3000 observations); проверяются row counts, пустой fallback и полное равенство строк. В stdout выводятся PostgreSQL version, seed/pack elapsed ms, `pg_table_size`, `pg_indexes_size`, `pg_total_relation_size` каждой таблицы. Это сравнение physical storage для синтетического официального профиля, а не end-to-end benchmark. `raw` и `samples` одновременно находятся в одной disposable DB; triggers, monitoring_events, WAL, peak temp/disk и concurrency не сравниваются. Скорости seed/pack включают разные операции и не являются сравнением ingestion throughput. `LIKE INCLUDING ALL` копирует индексы, не FK/trigger behavior. Измерения на 1000 строках искажены fixed overhead. Больший тест даёт более полезную оценку.

## Локальный запуск (Windows PowerShell)

Только локальная PostgreSQL 17/18 с достаточным запасом диска. Сначала небольшой запуск. Если существующая локальная конфигурация тестов отсутствует:

```powershell
.\scripts\Configure-TestPostgres.ps1 -SessionOnly
```

Существующий скрипт запросит локальный пароль, не выводя его. Не использовать production connection string. Затем:

```powershell
dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --filter "FullyQualifiedName~CompactHistoryStorageTests" --logger "console;verbosity=detailed"
```

Если оба теста прошли, измерить 100k samples на той же машине. Убедиться, что есть несколько ГБ свободного пространства для тестовых данных и WAL/temp files. База должна быть локальной; даже на локальной машине не запускать при заполненном диске.

```powershell
$env:ROBLOX_TRENDS_STORAGE_LAB_SAMPLES = '100000'
try {
    dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --filter "FullyQualifiedName~CompactHistoryStorageTests.MeasurePostgresStorageAndVerifyLosslessProjection" --logger "console;verbosity=detailed"
} finally {
    Remove-Item Env:ROBLOX_TRENDS_STORAGE_LAB_SAMPLES -ErrorAction SilentlyContinue
}
```

Поддерживаются 1–5 000 000 samples, но 1m/5m запускать только после 100k и оценки диска/времени. Для больших размеров EXCEPT ALL, aggregation, обе копии и WAL могут занять много места. Не использовать на VPS. Для сравнения с production впоследствии выполнить на PostgreSQL 18 и локально восстановленной, проверенной копии под согласованной retention-политикой, не подменяя её синтетической оценкой. Не добавлять архив данных в Git.

## Интерпретация и следующий gate

Суммарные compact bytes = `samples.total_bytes + fallback.total_bytes`. Экономия = `1 - compact_bytes / raw.total_bytes`. Указываем raw/compact bytes per logical sample, долю fallback и версию PostgreSQL. Не экстраполируем напрямую на 13 GiB event stream — он пока неизменён. Для migration нужны отдельные: полнота actual profile, transactional writer/fence/idempotency, exact expiry cleanup, global identity uniqueness, lossless API/readers incl. cursor and evidence IDs, monitoring_events contract, rollback/restart and WAL/latency. Без этих проверок патч не освобождает диск VPS и не разрешает удалять таблицы. Backup/restore и запас дискового пространства — обязательное условие production-перехода.
