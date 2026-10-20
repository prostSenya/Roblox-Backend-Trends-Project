# Roblox Backend Trends Project

Backend для исследования краткосрочных трендов Roblox: публичные измерения, проверяемые источники, история и воспроизводимые аналитические снимки. ASP.NET Core / .NET 10, PostgreSQL, изолированные worker-процессы, Redis-кэш и серверный экспорт CSV/JSON в Google Drive.

Исходный аналитический продукт реализован частично: базовый каталог ещё не является рейтингом; фазы и confidence остаются заглушками, Opportunity Score не вычисляется. Отсутствующие данные возвращаются как null, insufficient_history, unavailable или manual. Поздние Roblox-only исследовательские сигналы имеют отдельную политику.

## Документация

- [Как работает приложение и как им пользоваться](docs/APPLICATION_GUIDE.md).
- [Оставшиеся требования и критерии готовности](docs/ROADMAP.md).
- [Аудит концепции и сложности](reports/2026-10-20-backend-audit.md), [матрица исходных требований](reports/2026-10-20-design-conformance.md).
- [Текущее ТЗ и результаты проверок](Tasks/TASK.md).
- [Исходный дизайн](.agents/references/PROJECT_DESIGN_DOC.md), [правила инфраструктуры](.agents/references/INFRASTRUCTURE.md).

Работа этого репозитория ограничена backend. Native WinForms-клиент находится в соседнем [Roblox-Trends-WinForms](../Roblox-Trends-WinForms/README.md) и потребляет REST API и версионированный Contracts-пакет. `Build.cmd` собирает backend, `Run.cmd` запускает локальный API; браузер и Desktop из этих команд не запускаются. Прежняя web-статика и дубликаты клиента удалены после native parity gate [Task 73](Tasks/TASK_73_API_ONLY_CUTOVER.md). Исторические TASK* README описывают отдельные срезы кода; актуальное поведение сверяется с руководством и roadmap.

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

Scheduler, YouTube collection и export включаются отдельными процессами по руководству. Scheduler может создавать реальные задания и внешние запросы collection-процессов; квоты и выбранный режим должны быть настроены осознанно. Google Drive и YouTube требуют серверных credentials. TikTok/Wordstat не имеют настроенного автоматического доступа; Google Trends поддерживает ручной импорт.

Локальный API: [http://127.0.0.1:5167](http://127.0.0.1:5167). Readiness проверяет PostgreSQL, liveness — процесс. Готовые HTTP-примеры: [RobloxTrendsWebApi.http](RobloxTrendsWebApi/RobloxTrendsWebApi.http).

`Build-Release.cmd` готовит отдельную серверную поставку API/worker/schema и проверяет её границу через [Test-BackendPackage](scripts/Test-BackendPackage.ps1). Чистый self-contained win-x64 пакет прошёл эту проверку; native runtime evidence и пределы приёмки сохранены в [отчёте](reports/2026-10-20-api-only-cutover.md). Клиент собирается и поставляется своим проектом. [Публикация Contracts](tools/Publish-Contracts.ps1) создаёт NuGet `Roblox.Trends.Contracts` 1.0.0 и SHA-256 manifest; клиент импортирует бинарный артефакт, а не backend source.

Обычные зависимости фиксируются в `packages.lock.json`, self-contained win-x64 graph — в отдельных `packages.win-x64.lock.json` каждого проекта. Release script выполняет locked runtime restore и publish без повторного restore; release не переписывает development locks.

## Проверки

Для PostgreSQL-тестов настройте ROBLOX_TRENDS_TEST_CONNECTION с правами создания/удаления одноразовых баз (можно через scripts/Configure-TestPostgres.ps1). Fixtures используют только собственные trends_test_<GUID>; целевая база подключения не изменяется. Секреты в команды/логи не выводите.

```powershell
dotnet test .\RobloxTrendsWebApi.sln -c Release --no-build --no-restore --logger trx --results-directory .\artifacts\verification\local -- xUnit.MaxParallelThreads=2
```

Ограничение параллелизма снижает конкуренцию создания/удаления баз на локальном диске; оно не меняет assertions и проверки гонок внутри тестов. Без PostgreSQL: scripts/Test-Local.ps1 -UnitOnly -Configuration Release (не заменяет интеграционные проверки). Live Roblox/YouTube/Drive, реальный Redis и экспертная приёмка классификации требуют отдельных проверок по roadmap.
