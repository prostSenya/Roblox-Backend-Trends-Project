# Roblox Backend Trends Project

Backend для исследования краткосрочных трендов Roblox: публичные измерения, проверяемые источники, история и воспроизводимые аналитические снимки. ASP.NET Core / .NET 10, PostgreSQL, изолированные worker-процессы, Redis-кэш и серверный экспорт CSV/JSON в Google Drive.

Новые аналитические снимки используют экспериментальную политику v7: Competition/Freshness/Confidence, фазы и Opportunity вычисляются при достаточных входных данных. Рейтинги имеют явный SnapshotId/период/cohort; текущий каталог остаётся отдельным read model. Реальная калибровка ещё не принята. Missing данные сохраняют null/reasons, manual/unavailable; Roblox-only research имеет отдельную политику.

## Документация

- [Сверка плана аналитики 105–112](docs/ANALYTICS_PLAN_AUDIT.md), [диагностика истории](docs/ANALYTICS_DIAGNOSTICS.md), [временные средние V2](docs/TEMPORAL_ANALYTICS_V2.md), [локальные проверки](docs/ANALYTICS_IMPLEMENTATION_CHECKS.md).
- [Локальная PostgreSQL, User Secrets, API/Worker и запуск из Rider](docs/LOCAL_DATABASE_SETUP.md).
- [Оставшиеся задачи и критерии завершения](Tasks/TASK.md), [порядок и зависимости](Tasks/ROADMAP_TASKS.md).
- [v7 pilot](docs/PRODUCT_ANALYTICS_V7_PILOT.md), [snapshot rankings](docs/PRODUCT_RANKINGS_API.md), [список отчётов](docs/REPORT_LIST_API.md), [daily KPI history](docs/DASHBOARD_HISTORY_API.md).
- [Private HTTPS API](docs/REMOTE_API_ACCESS.md), [opt-in source scheduling](docs/PERIODIC_RESEARCH_FIRST_CONTOUR.md).
- [Последовательный Universe ID scan и первичное наблюдение 7/14/30 дней](docs/UNIVERSE_SCAN.md).
- [Установка обновления Universe scan на существующий VPS](docs/VPS_UNIVERSE_SCAN.md).
- [Установка оптимизации SQL-запроса каталога на VPS](docs/VPS_CATALOG_READ.md).
- [Жёсткое ограничение CPU backend на VPS](docs/VPS_RESOURCE_GUARDRAIL.md).
- [Продление IP-сертификата VPS при работающем Caddy](docs/VPS_TLS_RENEWAL.md).
- [Восстановление статистики каталога на VPS, поставка 26 ноября](docs/VPS_STATISTICS_SCHEDULING.md).
- [Сохранённый результат завершённой диагностики TASK 75](docs/BACKEND_STARTUP_DIAGNOSTICS_REPORT.md).
- [Исходный дизайн](.agents/references/PROJECT_DESIGN_DOC.md), [правила инфраструктуры](.agents/references/INFRASTRUCTURE.md).

Работа этого репозитория ограничена backend. Native WinForms-клиент находится в соседнем [Roblox-Trends-WinForms](../Roblox-Trends-WinForms/README.md) и потребляет REST API и версионированный Contracts-пакет. `Build.cmd` собирает backend, `Run.cmd` запускает локальный API; браузер и Desktop из этих команд не запускаются. Прежняя web-статика и дубликаты клиента удалены в завершённом ТЗ миграции. Текущий план разделяет локальные product gaps, конфигурационную/внешнюю приёмку и отложенную remote/server эксплуатацию; наличие задачи не означает её реализацию.

Часть прежних guide/roadmap/reports отсутствует в этом checkout. Они не используются здесь как актуальная инструкция или доказательство; исторические результаты сохраняются в [бэклоге](.agents/references/BACKLOG.md), требования — в действующем source design.

## Сборка и запуск backend

Нужны .NET SDK из [global.json](global.json) и подготовленная PostgreSQL. Схема применяется управляемо по [deploy.sql](src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql), после проверки целевой БД и резервной копии. API/worker при старте миграции не применяют.

Если PostgreSQL уже установлена, начните с [настройки локальной базы, User Secrets и запуска из Rider](docs/LOCAL_DATABASE_SETUP.md); там же описано, что изменить при последующем переносе на сервер.

```powershell
dotnet restore .\RobloxTrendsWebApi.sln --locked-mode
dotnet build .\RobloxTrendsWebApi.sln -c Release --no-restore
```

При обновлении checkout с прежним browser UI один раз выполните `dotnet clean .\RobloxTrendsWebApi.sln -c Release` перед сборкой: старые generated static-web-assets manifests могут ссылаться на удалённый `wwwroot` и мешать Development startup. `Build.cmd` включает управляемую очистку generated outputs. Исходники и данные PostgreSQL эта команда не удаляет.

Задайте ConnectionStrings__Trends для каждого процесса через окружение или локальную конфигурацию вне Git. Запускайте нужные роли в отдельных терминалах:

```powershell
.\scripts\Start-Local.ps1 -Role api
.\scripts\Start-Local.ps1 -Role collection -SourceId roblox
.\scripts\Start-Local.ps1 -Role analysis
.\scripts\Start-Local.ps1 -Role cleanup
```

Scheduler, YouTube collection и export запускаются отдельными процессами через выбранные роли [Start-Local.ps1](scripts/Start-Local.ps1) после проверки конфигурации. Scheduler может создавать реальные задания и внешние запросы collection-процессов; квоты и выбранный режим должны быть настроены осознанно. Google Drive и YouTube требуют серверных credentials. TikTok/Wordstat не имеют настроенного автоматического доступа; Google Trends поддерживает ручной импорт.

Локальный API: [http://127.0.0.1:5167](http://127.0.0.1:5167). Readiness проверяет PostgreSQL, liveness — процесс. Готовые HTTP-примеры: [RobloxTrendsWebApi.http](RobloxTrendsWebApi/RobloxTrendsWebApi.http).

LocalDesktop требует `RobloxTrends:LocalDesktop=true` и выключенный remote auth. Nonlocal profile требует валидный `RemoteAccess:AuthEnabled=true`/hashes/expiry/permissions и HTTPS; anonymous доступен только minimal liveness. Настройка private API, tokens и capabilities — в отдельном руководстве выше. Реальный Linux x64 VPS rollout ещё не выполнялся.

`Build-Release.cmd` готовит отдельную серверную поставку API/worker/schema и проверяет её границу через [Test-BackendPackage](scripts/Test-BackendPackage.ps1). Историческая приёмка пакета не заменяет текущую задачу76/88. Клиент собирается своим проектом. Backend опубликовал exact NuGet `Roblox.Trends.Contracts`1.1.0 и SHA-256 manifest в `artifacts/contracts/1.1.0`; клиент импортирует бинарный артефакт. Уже опубликованная версия immutable; новые DTO требуют следующей версии.

Обычные зависимости фиксируются в `packages.lock.json`, self-contained win-x64 graph — в отдельных `packages.win-x64.lock.json` каждого проекта. Release script выполняет locked runtime restore и publish без повторного restore; release не переписывает development locks.

## Проверки

Для PostgreSQL-тестов настройте ROBLOX_TRENDS_TEST_CONNECTION с правами создания/удаления одноразовых баз (можно через scripts/Configure-TestPostgres.ps1). Fixtures используют только собственные trends_test_<GUID>; целевая база подключения не изменяется. Секреты в команды/логи не выводите.

```powershell
dotnet test .\RobloxTrendsWebApi.sln -c Release --no-build --no-restore --logger trx --results-directory .\artifacts\verification\local -- xUnit.MaxParallelThreads=2
```

На текущей Windows машине PG collections проверены последовательно через runsettings; assertions и гонки внутри тестов не отключались. Актуальный Release:0 warnings/errors, main883/883 и PG299/299 PASS, Contracts33/33; поздние capability append и Drive Retry-After проверяются отдельными targeted наборами. Evidence — `artifacts/verification/integrated83-85`. Без PostgreSQL: scripts/Test-Local.ps1 -UnitOnly -Configuration Release. Live provider/Redis/Drive, real-corpus calibration и deployment имеют отдельные gates; пользовательская PostgreSQL этим прогоном не менялась.
