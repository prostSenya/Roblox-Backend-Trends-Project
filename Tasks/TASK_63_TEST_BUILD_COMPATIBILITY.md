> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# Task 63 — восстановление сборки тестовых проектов

**Статус: выполнено; выявленный интеграционный блокер устранён в Task 64.** Первоначальные результаты ниже сохранены.

## Проблема и ожидаемый результат

Release-сборка решения падает с 12 CS7036 и 4 xUnit2031. Тесты используют старые конструкторы мониторинга и worker, а четыре Assert.Single фильтруют коллекцию через Where. Нужно обновить тестовые вызовы и получить успешную сборку без изменения production-поведения.

## Критерии и чек-лист

- [x] Подтвердить исходный сбой: `dotnet build .\RobloxTrendsWebApi.sln -c Release --no-restore` воспроизвёл все 16 ошибок на этапе диагностики.
- [x] Передать зависимости deadlines и heartbeatState в существующих тестах: обновлены 10 вызовов мониторинга и 2 вызова TrendWorker. Реальный deadline store получает тот же DbContext и конфигурацию с выключенным opt-in; отдельный heartbeat каждого worker использует те же тестовые часы.
- [x] Заменить четыре Assert.Single с Where на перегрузку с predicate: условия и ожидаемые результаты сохранены, xUnit2031 больше не возникает.
- [x] Проверить Release-сборку решения: `dotnet build .\RobloxTrendsWebApi.sln -c Release --no-restore --nologo`, код 0, 0 предупреждений, 0 ошибок.
- [x] Проверить затронутые discovery-тесты: 16/16 пройдено, без пропусков; TRX (историческая ссылка: ../artifacts/verification/task63/discovery.trx; файл отсутствует в текущем checkout).
- [x] Подтвердить успешное выполнение 14 затронутых Persistence-тестов: исходный запуск остановлен на `PendingModelChangesWarning` (TRX (историческая ссылка: ../artifacts/verification/task63/persistence.trx; файл отсутствует в текущем checkout)); в продолжении [Task 64](TASK_64_LIFECYCLE_MODEL_SNAPSHOT.md) блокер и скрытые runtime/fixture дефекты исправлены, весь Persistence-набор 194/194 (включая эти 14) прошёл. Полный набор решения 993/993; [отчёт](../reports/2026-10-20-task64-model-snapshot-and-tests.md). Предупреждение не подавлялось.
- [x] Проверить diff и локальные ссылки, синхронизировать TASK.md и BACKLOG.md: `git diff --check` и проверка ссылок выполнены; независимый review 7 тестовых файлов замечаний не выявил.

## Связи и порядок

Зависимости появились в [Task 50](TASK_50_MONITORING_PROCESS_HEALTH.md) и [Task 56](TASK_56_MONITORING_ALERTS.md). Тестовое PostgreSQL-окружение описано в [Task 60](TASK_60_POSTGRES_TEST_STARTUP.md). Задача не означает общую приёмку этих функций. Порядок: обновление тестов → сборка → релевантные тесты → фиксация результатов. Отдельный roadmap для одной задачи не нужен; прежний roadmap сохраняет историю большого ТЗ.

## Границы и проверки

Изменены только 7 существующих тестовых файлов и документы прогресса; production-код, внешние сервисы и прикладные базы не изменялись. Интеграционные тесты используют временную БД, создаваемую и удаляемую штатным fixture. Live Roblox, развёртывание и полный прогон решения не выполнялись: для этих механических правок выбраны затронутые классы, а дальнейший PG-прогон блокируется общей миграционной проверкой.

Команды выполненных тестов (обе с `-c Release --no-build --no-restore --nologo` и `--results-directory .\artifacts\verification\task63`):

- `dotnet test .\tests\Roblox.Trends.Tests\Roblox.Trends.Tests.csproj --filter 'FullyQualifiedName~RobloxDiscoveryCandidateAdaptersTests|FullyQualifiedName~RobloxGenreDiscoveryTests' --logger 'trx;LogFileName=discovery.trx'` — код 0, 16/16.
- `dotnet test .\tests\Roblox.Trends.Persistence.Tests\Roblox.Trends.Persistence.Tests.csproj --filter 'FullyQualifiedName~AutomaticMonitoringTests|FullyQualifiedName~CandidateMonitoringTests|FullyQualifiedName~ChartsMonitoringSchedulerTests|FullyQualifiedName~RetainedQualificationSummaryTests|FullyQualifiedName~DiscoveryWorkQueueTests' --logger 'trx;LogFileName=persistence.trx'` — код 1, 14/14 с общей ошибкой подготовки EF.

Первоначальная точка продолжения была вынесена в отдельную [Task 64](TASK_64_LIFECYCLE_MODEL_SNAPSHOT.md): модель/snapshot согласованы, runtime/test-fixture дефекты исправлены, проверка завершена полным прогоном 993/993. Исторические SQL-миграции не менялись. Это подтверждает существующий набор тестов, не заменяя отдельную продуктовую/live-приёмку функций.
