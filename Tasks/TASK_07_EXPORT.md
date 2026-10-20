> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 07 — Серверный экспорт

Последующее изменение [TASK 09](TASK_09_TEMPORAL_ANALYTICS.md) дополняет JSON/CSV временными пояснениями v2. Первые 17 CSV-колонок сохраняются; добавлены реальные endpoints, duration, offset, velocity, признак приблизительного окна, политика и полный temporalEvidenceJson. Прежние результаты ниже относятся к начальному этапу экспорта.

## Проблема и ожидаемый результат

Исходно отсутствовали модель отчёта и серверный экспорт. Локальный этап должен формировать JSON/CSV из готового snapshot, надёжно сохранять export job до `202`, обеспечивать повтор без дубликатов Drive-файла и выдавать status/URL/безопасную диагностику через API.

## Статус и границы приёмки

Статус на 2026-10-18: **локальный этап выполнен**. HTTP-протокол проверен только fake Google Drive, транзакции — реальным PostgreSQL. Авторизованный upload в пользовательский Drive не выполнялся. Контракт и запуск — [README](../README.md), решение — [ADR-0004](../.agents/references/ARCHITECTURE_LOG.md#adr-0004).

## Выполнено и проверено

- [x] Определить минимальный отчёт и форматы. В MVP `reportId = snapshotId`, допустимы `format=json|csv`. JSON сохраняет DTO с Explanation, CSV — табличные поля с идентичностью/периодом snapshot. Выбрана capability `drive.file`; токен и необязательный FolderId поступают из серверной конфигурации.
- [x] Реализовать [export jobs](../src/Roblox.Trends.Infrastructure.GoogleDrive/PostgresExportJobs.cs). Queue job и `export_jobs` сохраняются атомарно до accepted response. Нет credentials — диагностический `503`, нет действующего snapshot — not found. Статус читается из live join; authority — `jobs.Status`, даже если export row после неуспешного выполнения остаётся queued.
- [x] Реализовать [формирование файлов](../src/Roblox.Trends.Infrastructure.GoogleDrive/ExportFileBuilder.cs). JSON сохраняет decimal/null, CSV экранирует RFC 4180-текст, использует invariant decimal и обезвреживает формулы в текстовых ячейках. Размер multipart-файла ограничен 4 MiB.
- [x] Реализовать [Google Drive handler](../src/Roblox.Trends.Infrastructure.GoogleDrive/GoogleDriveExportHandler.cs). До upload file ID из `generateIds` сохраняется в checkpoint через Renew под lease fence; повтор использует этот же ID. `409` разрешается чтением metadata. HTTP ограничен фиксированным HTTPS origin и timeout, ошибки 429/5xx повторяемы, 401/403 — безопасные неповторяемые коды. Caller cancellation пробрасывается.
- [x] Оградить фиксацию результата. [Completion store](../src/Roblox.Trends.Infrastructure.GoogleDrive/PostgresExportCompletionStore.cs) проверяет действующий lease/token и live report, объединяет URL/status export-row с queue Complete в одной транзакции. Потеря fence откатывает локальные записи; ранее сохранённый checkpoint остаётся для следующей попытки.
- [x] Подключить exporter к API и отдельной роли `export` worker. Endpoint сохраняет контракт `POST /api/v1/reports/{reportId}/exports/google-drive?format=json|csv`, статус читается через `GET /api/v1/exports/{jobId}`. Секреты отсутствуют в job payload, provenance и возвращаемых ошибках; Drive не становится прикладным источником истины.
- [x] Проверить fake HTTP и реальные PostgreSQL-транзакции. **32 export-теста прошли: 22 unit/fake HTTP и 10 PostgreSQL integration**, включая checkpoint перед upload, повтор/409, формат/точность, ошибки/отмену, rollback enqueue/completion, reclaimed lease, expiry во время upload и обе стороны status join.

## Что не выполнено для полного дизайна

- [ ] Выполнить авторизованный upload и чтение metadata в реальном Google Drive с пользовательскими credentials. Токен не предоставлен; тестовый транспорт не делает внешних запросов и не подтверждает доступы пользовательского аккаунта.
- [ ] Выбрать управление жизненным циклом credentials для эксплуатации. Сейчас используется внешний access token; автоматическое получение/refresh OAuth-токена не реализовано. Продуктовая authentication/authorization API и production TLS также остаются открытыми общими решениями.
- [ ] Утвердить внешнюю retention-политику для уже созданных Drive-файлов, резервных копий и технических логов. Локальная очистка прикладных строк через 45 суток не трактуется как разрешение удалять внешние файлы или как подтверждение их удаления.
- [ ] Завершить содержательную модель рейтинга экспортируемого snapshot. Базовые связи/классификации реализованы последующей [TASK 10](TASK_10_CONTENT_CLASSIFICATION.md), но внешние индикаторы, качество, thresholds/confidence остаются открытыми в [TASK 05](TASK_05_ANALYTICS_CACHE.md) и [TASK 06](TASK_06_SOURCES.md). Временные когорты и baseline реализованы TASK 09 и раскрыты в экспорте v2.

## Проверки и сохранённый прогресс

[GoogleDriveExportTests](../tests/Roblox.Trends.Export.Tests/GoogleDriveExportTests.cs) проверяют протокол через fake HTTP; [PostgresExportTests](../tests/Roblox.Trends.Export.Tests/PostgresExportTests.cs) создают, мигрируют и удаляют только собственную временную PostgreSQL БД. Реальный Google Drive не вызывался; доступы и upload не отмечаются выполненными.

Итоговый solution-прогон: **290 passed, 0 failed, 0 skipped** — 184 general, 49 persistence, 25 cache, 32 export. Сборка — без предупреждений и ошибок; аудит NuGet всех 19 проектов чист. Дополнительный live API smoke отклонён автоматической проверкой команд и не включён в успешные результаты; подробности в [TASK 08](TASK_08_ACCEPTANCE.md).

Код, контракты и подтверждённые результаты сохранены. Точка продолжения — отдельная авторизованная live-приёмка и эксплуатационные решения о токенах/внешнем retention. Внешнее deployment и изменения пользовательского Drive в рамках этих проверок не выполнялись.

## Связи и условие перехода

Зависимость: [TASK 05 — snapshots](TASK_05_ANALYTICS_CACHE.md), предоставляющая immutable snapshot с корректным expiry; транзакции и lease fencing основаны на [TASK 03](TASK_03_PERSISTENCE_JOBS.md). Локальный exporter готов к итоговой [TASK 08](TASK_08_ACCEPTANCE.md); общий порядок — [roadmap](ROADMAP_TASKS.md), сводка — [TASK.md](TASK.md).


Уточнение после этого исторического этапа: [TASK 11](TASK_11_EXTERNAL_INDICATORS.md) реализовала четыре согласованных YouTube-индикатора, metadata/as-of и evidence в snapshots/JSON/CSV. Прежние счётчики и ограничения выше отражают состояние именно этого этапа; актуальная локальная проверка — 502 теста. Search-компоненты, прочие формулы, пороги/confidence, реальные внешние доступы и экспертная оценка остаются открытыми.
