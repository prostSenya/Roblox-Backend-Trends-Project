# Список сохранённых отчётов

Дата: 2026-10-21. Срез [TASK 84](history/BACKEND_84_DASHBOARD_REPORTS_ACCEPTANCE.md). Маршрут добавлен в исходники; результаты проверки и версия опубликованного пакета фиксируются ниже по факту.

## Контракт

`GET /api/v1/reports?pageSize=25&cursor=...` возвращает `ReportPageDto` с `Items`, `PageSize`, `AsOfUtc` и nullable `NextCursor`. `pageSize` — 1..100, по умолчанию 25. Первый запрос не передаёт cursor; продолжение отправляет строку `NextCursor` без разбора и изменений. `NextCursor=null` означает конец текущего обхода. Нет искусственного общего количества строк или списка только из текущей сессии клиента.

Каждый `ReportListItemDto` содержит `SnapshotId`, `AlgorithmVersion`, `CreatedAtUtc`, `PeriodStartUtc`, `PeriodEndUtc`, `ExpiresAtUtc`. Все времена UTC. `SnapshotId` одновременно является report ID в существующих маршрутах GET snapshot, download JSON/CSV и явного Drive export. Analysis Job ID и Export Job ID клиент хранит отдельно. Список не читает и не пересоздаёт JSON/CSV снимка и не запускает анализ.

Порядок: `CreatedAtUtc DESC, SnapshotId DESC`, включая устойчивое разрешение одинаковых timestamps. Keyset-продолжение использует ту же пару ключей и исходную границу `AsOfUtc`. SQL выбирает не более `pageSize+1` лёгких строк metadata; содержимое `GamesJson`/`InputsJson` не десериализуется. Составной индекс добавляется отдельной [миграцией](../src/Roblox.Trends.Infrastructure.Persistence/Migrations/20261021120000_ReportListIndex.cs), без изменения или продления retained данных.

Курсор действует строго меньше пяти минут от первого запроса. Он непрозрачен для потребителя и не является доказательством авторизации: сейчас scope — вся настроенная локальная БД, как у существующего snapshot API. Для будущего remote/auth среза применяется [TASK 85](history/BACKEND_85_REMOTE_API_ACCEPTANCE.md); добавление курсора не заменяет его.

Первое чтение фиксирует ingest-границу: в последующих страницах исключены строки с `PersistedAtUtc > AsOfUtc` или `CreatedAtUtc > AsOfUtc`. Retention проверяется заново при каждом запросе, поэтому истёкший отчёт может исчезнуть между страницами. Это bounded обход живых retained данных, **не** долгоживущая REPEATABLE READ транзакция и не материализованный снимок списка. Поздний commit строки с более ранним persisted timestamp также не превращает этот маршрут в строгий transactional snapshot. Для обновления списка клиент начинает новый обход.

## Состояния и границы

- HTTP 200 с пустым `Items` и `NextCursor=null` — в текущем retained scope нет отчётов.
- HTTP 400 — pageSize вне диапазона, malformed/unknown/future cursor, non-UTC timestamps, пустой ID либо истёкшее продолжение. Клиент может явно обновить список с первой страницы; нельзя незаметно привязать выбранный отчёт к другому ID.
- HTTP 503 — persistence не настроен либо недоступен. Это не пустая история. Существующий общий ProblemDetails pipeline сохраняет безопасные error codes.
- Ответ имеет `Cache-Control: no-store`. Серверный Redis snapshot cache в этом маршруте не участвует.
- GET выполняет только чтение PostgreSQL, не вызывает provider, не создаёт jobs/export jobs, не меняет clipboard и не сохраняет файлы. Download/Drive export остаются отдельными явными действиями пользователя.
- Если выбранный отчёт истёк после выдачи страницы, последующий snapshot/download возвращает существующий 404; клиент не экспортирует предыдущий успешный snapshot под новым ID.

## Проверки и rollout

Текущий checkpoint:8ReportListTests и3ReportReaderTests PASS; общий main883/PG299 PASS. Exact Contracts1.1.0 SHA256 `52db0453701a9db2f081f0f20a83e2aafdfd400b14ae0cd1fdcbf81b95ef4281` опубликован/импортирован, normal locked restore и native list fixtures PASS. Actual seeded wire example и финальный клиентский пакет принимаются отдельно.

[ReportListTests](../tests/Roblox.Trends.Tests/ReportListTests.cs) проверяет HTTP/валидацию/UTC/границу пяти минут/неподменённую недоступность persistence. [ReportReaderTests](../tests/Roblox.Trends.Persistence.Tests/ReportReaderTests.cs) проверяет настоящий PostgreSQL keyset, tie-order, pinned ingest, exact retention cutoff между страницами и read-only HTTP. Результаты текущего прогона сохраняются после завершения test process; наличие тестов само по себе не означает PASS.

Публичные DTO additive. Backend выпускает новую exact Contracts версию с manifest; frontend [F81](../../Roblox-Trends-WinForms/docs/history/FRONTEND_81_ANALYTICS_REPORTS_ACCEPTANCE.md) импортирует её штатным инструментом, затем подключает list/read/open с отдельными loading/empty/error/expired/cancel состояниями. Старые известные snapshot ID, payloads и download маршруты не меняются. Миграция применяется сначала на disposable БД; пользовательская БД этим исходным изменением не модифицируется.
