# Локальная проверка backend — TASK 76

Дата: 2026-10-21. Статус: изолированный baseline принят; rollout пользовательской схемы остаётся отдельным gate. Родитель — [TASK 76](../Tasks/TASK_76_LOCAL_BACKEND_VERIFICATION.md).

## Окружение и границы

- Исходный HEAD: `ead2b57c1010b0e0956a15a555c4dfa0fd13c35e`; незакоммиченные документы и параллельная реализация отмечены в `artifacts/verification/task76/inventory.json`. Это проверка текущего рабочего дерева, а не чистого HEAD.
- `global.json`: .NET `10.0.100`, `rollForward=latestFeature`, без preview. Использован SDK `C:/Users/kuv99/.dotnet/dotnet.exe` версии `10.0.301`; runtime `10.0.10`. Глобальный SDK `10.0.302` в sandbox завершал MSBuild с кодом 1 без диагностики; `dotnet --info` также получил отказ доступа к Windows Service Control Manager. Никакие SDK не устанавливались и не обновлялись.
- Nullable, deterministic build, warnings-as-errors и lock graphs сохранены. Общего `Directory.Packages.props` нет; версии задаются в существующих `.csproj`.
- Shared User Secrets только прочитан в памяти для read-only сверки цели. Секрет не выводился и не изменялся. API/Worker имеют общий `UserSecretsId`; Development launch profiles не переносились в Production.
- Внешние Roblox/YouTube/Drive/Redis не включались. Результаты fixtures не являются проверкой реальных providers.

## Реальная пользовательская PostgreSQL

С `default_transaction_read_only=on` успешно сверены `127.0.0.1:1234`, база `roblox_trends_dev`, роль `trends_dev`, сервер PostgreSQL `18.4`. Найдены 19 миграций до `20261021010000_SupervisorAndObservationDeadlines`; SQL и результат находятся в `artifacts/verification/task76/user-target-readonly.log`.

Роль, база, схема, пользовательские настройки и данные не изменены. Новые миграции задач 77/84 пока не применялись к этой базе: её прежняя готовность не доказывает готовность нового кода. Перед последующим rollout сверить полный список pending migrations и применять их отдельным согласованным шагом.

## Выполненные проверки

| Проверка | Результат | Доказательство |
| --- | --- | --- |
| Locked restore решения, NuGet audit включён | PASS, exit 0 | `artifacts/verification/task76/restore.log` |
| Release solution build, `--no-restore -m:1 /nodeReuse:false -p:UseSharedCompilation=false` | PASS: 0 warnings, 0 errors | `artifacts/verification/task76/build.log` |
| Основные unit/API tests, `--no-build --no-restore --filter Category!=Integration` | PASS: 753/753, 0 skipped | `Roblox.Trends.Tests.trx` и `.log` в той же папке |
| Contracts tests | PASS: 31/31, 0 skipped | `Roblox.Trends.Contracts.Tests.trx` и `.log` |
| Cache fixtures | PASS: 25/25, 0 skipped; реальный Redis не проверен | `Roblox.Trends.Cache.Tests.trx` и `.log` |
| Export unit fixtures | PASS: 42/42, 0 skipped; реальный Drive не проверен | `Roblox.Trends.Export.Tests.trx` и `.log` |

Итого исходный unit baseline: **851 PASS, 0 failed, 0 skipped**. Основные API fixtures подтверждают liveness, явную `persistence_not_configured` readiness и LocalDesktop boundary; это не заменяет PostgreSQL и worker-role проверки.

Первый restore внутри sandbox завершился NU1900 из-за недоступности NuGet vulnerability index. Повтор с тем же locked graph вне sandbox прошёл; audit не отключался. Unit testhost запущен вне sandbox с учётом ранее подтверждённого ограничения среды. Продуктовый код для обхода окружения не менялся.

## Изолированная PostgreSQL и продолжение

Создан отдельный принадлежащий прогону PostgreSQL18-кластер под `artifacts/verification/task76/pg18-…`, на свободном loopback-порту, с ролью `trends_task76`. К существующей пользовательской PostgreSQL он не относится. Адрес и lifecycle находятся в `artifacts/verification/task76/disposable-pg.json`; test fixtures создают и удаляют только базы с проверяемым именем `trends_test_<GUID>`.

Первый initdb внутри sandbox завис при автоматическом подборе shared buffers. Проверены command line и parent PID двух принадлежащих этому пути initdb, остановлены только эти процессы. Повторный initdb вне sandbox завершился успешно; SQL подтвердил PostgreSQL18.4 и выбранную disposable identity. Незавершённый первый каталог сохранён как evidence, пользовательские PostgreSQL-процессы не останавливались.

## Проверки интеграции 77/84 и ограничение Windows fixture

Общая Release сборка с TASK77/84 повторно прошла с 0 warnings/errors (`build-integrated77-84.log`); targeted `ReportListTests` — 8/8 (`report-list84.trx`).

Первый PostgreSQL suite с default collection parallelism завершился exit1: 235 passed, 32 failed, 0 skipped (`postgres77-84.trx`). Наблюдались class-fixture connection/CREATE/Migrate/DROP timeouts и lease-test cancellation под параллельной нагрузкой. После terminal у owned cluster оставались 23 fixture DB и 0 активных fixture sessions; сервер отвечал на identity/SQL. Failed evidence сохранён, он не считается успешной приёмкой.

По официальной [xUnit RunSettings](https://xunit.net/docs/config-runsettings) только в настройках этого прогона ограничены test collections: `ParallelizeTestCollections=false`, `MaxParallelThreads=1` (`windows-pg.runsettings`). Product code, asserts и timeout приложения не ослаблялись. Минимальный сценарий ReportReaderTests + OperationalControlStateRetentionTests + LeaseExpiryWhileWaitingForRowLockRejectsTransitionAndWrites прошёл **9/9**, 25s (`postgres77-84-targeted-serial.trx`). Затем тот же полный PG suite на тех же compiled binaries и cluster прошёл **267/267**, 0 failed/skipped, 3m23s (`postgres77-84-serial.trx`); export PostgreSQL fixtures — **10/10**, 2s (`postgres-export-serial.trx`). Это включает реальные migrations/retention/readiness, queue leases, analysis, review и server-byte export boundaries; внешние providers в этих suites подменены fixtures.

Воспроизводимые команды: user SDK `dotnet test <project> -c Release --no-build --no-restore --settings artifacts/verification/task76/windows-pg.runsettings -m:1 /nodeReuse:false`; PostgreSQL connection передан через `ROBLOX_TRENDS_TEST_CONNECTION` только owned cluster. Filter export — `Category=Integration`; минимальный filter сохранён в evidence и TASK77.

## Actual API и worker roles

`artifacts/verification/task76/Invoke-OwnedRuntimeSmoke.ps1` создал отдельную `task76_smoke_<GUID>` DB только в owned cluster, применил актуальный reviewed deploy.sql (21 migration), выключил все четыре scheduler control flags и запустил копии API/Worker binaries проверки 77/84. Hashes и точная identity записаны в `runtime-smoke.json`.

Результат: PASS. Kestrel `/health/live` и `/health/ready` вернули 200 healthy/ready; bounded empty game catalog и report list прочитаны; LocalDesktop `/api/v1/monitoring/runtime` доступен. Отдельно запущены реальные процессы `collection`, `analysis`, `export`, `scheduler`, `cleanup`: в PostgreSQL наблюдены heartbeat всех пяти ролей, jobs осталось 0. Внешние providers/Redis/Drive не вызывались. Logs каждого процесса и `runtime-diagnostics.json` сохранены.

Первый smoke harness ожидал динамический порт, хотя действующий LocalDesktop host принудительно bind5167; failed probe/log сохранены как `.attempt1`, own API остановлен в finally. Исправлен только harness: проверка свободного порта5167 и использование реального profile. Посторонние процессы не останавливались. Успешный API на `http://127.0.0.1:5167` временно оставлен для frontend acceptance; ownership/PID/DB находятся в manifest. Пять owned worker-процессов после empty-queue проверки force-stopped; этот шаг не выдаётся за graceful shutdown. Асинхронный StopAsync/restart проверяется соответствующими PG fixtures.

После этих проверок код 79/80 продолжил меняться: baseline 77/84 и fingerprints не доказывают работу последующих binaries. Нужные новые проверки выполняются после принятой сборки новых изменений; нельзя переносить этот PASS автоматически.

## Оставшиеся gates

Пользовательская база лишь read-only сверена: новую схему21+ туда не применяли и actual API с новой пользовательской схемой не принимали. PostgreSQL17, внешний Redis/Drive/providers, production topology, последующая client/API совместимость и новые 79/80 binaries этим этапом не доказаны. Изолированный PostgreSQL18 baseline позволяет продолжать локальные задачи без изменения пользовательской БД; полный rollout требует отдельного управляемого шага и новой readiness.
