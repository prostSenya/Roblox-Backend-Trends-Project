# Task 63 — восстановление сборки тестовых проектов

**Статус: ошибки сборки исправлены; интеграционная проверка заблокирована отдельным расхождением EF-модели и снимка миграций.**

## Проблема и ожидаемый результат

Release-сборка решения падает с 12 CS7036 и 4 xUnit2031. Тесты используют старые конструкторы мониторинга и worker, а четыре Assert.Single фильтруют коллекцию через Where. Нужно обновить тестовые вызовы и получить успешную сборку без изменения production-поведения.

## Критерии и чек-лист

- [x] Подтвердить исходный сбой: `dotnet build .\RobloxTrendsWebApi.sln -c Release --no-restore` воспроизвёл все 16 ошибок на этапе диагностики.
- [x] Передать зависимости deadlines и heartbeatState в существующих тестах: обновлены 10 вызовов мониторинга и 2 вызова TrendWorker. Реальный deadline store получает тот же DbContext и конфигурацию с выключенным opt-in; отдельный heartbeat каждого worker использует те же тестовые часы.
- [x] Заменить четыре Assert.Single с Where на перегрузку с predicate: условия и ожидаемые результаты сохранены, xUnit2031 больше не возникает.
- [x] Проверить Release-сборку решения: `dotnet build .\RobloxTrendsWebApi.sln -c Release --no-restore --nologo`, код 0, 0 предупреждений, 0 ошибок.
- [x] Проверить затронутые discovery-тесты: 16/16 пройдено, без пропусков; [TRX](../artifacts/verification/task63/discovery.trx).
- [ ] Подтвердить успешное выполнение 14 затронутых Persistence-тестов: запуск выполнен, все 14 остановлены в PostgresFixture.InitializeAsync на `PendingModelChangesWarning` до выполнения сценариев; [TRX](../artifacts/verification/task63/persistence.trx). Нужно отдельно согласовать актуальную модель и историю миграций, затем повторить фильтр ниже. Предупреждение не подавлялось, production и миграции не изменены.
- [x] Проверить diff и локальные ссылки, синхронизировать TASK.md и BACKLOG.md: `git diff --check` и проверка ссылок выполнены; независимый review 7 тестовых файлов замечаний не выявил.

## Связи и порядок

Зависимости появились в [Task 50](TASK_50_MONITORING_PROCESS_HEALTH.md) и [Task 56](TASK_56_MONITORING_ALERTS.md). Тестовое PostgreSQL-окружение описано в [Task 60](TASK_60_POSTGRES_TEST_STARTUP.md). Задача не означает общую приёмку этих функций. Порядок: обновление тестов → сборка → релевантные тесты → фиксация результатов. Отдельный roadmap для одной задачи не нужен; прежний roadmap сохраняет историю большого ТЗ.

## Границы и проверки

Изменены только 7 существующих тестовых файлов и документы прогресса; production-код, внешние сервисы и прикладные базы не изменялись. Интеграционные тесты используют временную БД, создаваемую и удаляемую штатным fixture. Live Roblox, развёртывание и полный прогон решения не выполнялись: для этих механических правок выбраны затронутые классы, а дальнейший PG-прогон блокируется общей миграционной проверкой.

Команды выполненных тестов (обе с `-c Release --no-build --no-restore --nologo` и `--results-directory .\artifacts\verification\task63`):

- `dotnet test .\tests\Roblox.Trends.Tests\Roblox.Trends.Tests.csproj --filter 'FullyQualifiedName~RobloxDiscoveryCandidateAdaptersTests|FullyQualifiedName~RobloxGenreDiscoveryTests' --logger 'trx;LogFileName=discovery.trx'` — код 0, 16/16.
- `dotnet test .\tests\Roblox.Trends.Persistence.Tests\Roblox.Trends.Persistence.Tests.csproj --filter 'FullyQualifiedName~AutomaticMonitoringTests|FullyQualifiedName~CandidateMonitoringTests|FullyQualifiedName~ChartsMonitoringSchedulerTests|FullyQualifiedName~RetainedQualificationSummaryTests|FullyQualifiedName~DiscoveryWorkQueueTests' --logger 'trx;LogFileName=persistence.trx'` — код 1, 14/14 с общей ошибкой подготовки EF.

Точка продолжения: установить точный diff текущей EF-модели и snapshot и проверить полноту существующих миграций; этот самостоятельный production-дефект выходит за механическое исправление 16 ошибок компиляции. Исправление сборки подтверждено независимо от этого блокера; общая PG-приёмка не заявляется.
