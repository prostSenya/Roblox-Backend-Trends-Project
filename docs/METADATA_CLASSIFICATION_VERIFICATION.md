# TASK79 — metadata/classification verification

Дата: 2026-10-21. Родитель — [TASK79](../Tasks/TASK_79_METADATA_CLASSIFICATION_COMPLETENESS.md), semantics — [completeness matrix](METADATA_CLASSIFICATION_COMPLETENESS.md).

Проверен совместный текущий source срез 79/80/81 и preparatory staging83. Сборка использует SDK10.0.301 (`C:\Users\kuv99\.dotnet\dotnet.exe`), Release, locked restore предыдущего baseline сохранён. Тесты запускаются вне sandbox из-за известного testhost IPC ограничения TASK76; это не отключает assertions или vulnerability audit.

| Проверка | Результат | Evidence в `artifacts/verification/task79/` |
| --- | --- | --- |
| Solution Release build | PASS, 0 warnings/errors, 34s | `solution-build-attempt2.log` |
| Main unit/HTTP suite | 825/825 PASS, 0 skip, 10s | `main-integrated79-81-attempt2.trx` / `.log` |
| Contracts | 33/33 PASS, 0 skip | `contracts79-attempt2.trx` / `.log` |
| Полный PostgreSQL suite | 282/282 PASS, 0 skip, 3m36s | `postgres-integrated79-81-attempt2.trx` / `.log` |
| Точные бинарные identities этого прогона | SHA256 API/Application/Persistence/Contracts/test DLL | `binary-fingerprints-attempt2.json` |

Команды относительно корня репозитория (переменная test connection задаётся только на owned fixture cluster; credential здесь synthetic trust role без пароля):

```powershell
$env:MSBuildEnableWorkloadResolver='false'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true'
$sdk='C:\Users\kuv99\.dotnet\dotnet.exe'
& $sdk build RobloxTrendsWebApi.sln -c Release --no-restore --nologo -m:1 /nodeReuse:false -p:UseSharedCompilation=false
& $sdk test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj -c Release --no-build --no-restore --logger 'trx;LogFileName=main-integrated79-81-attempt2.trx' --results-directory artifacts/verification/task79
& $sdk test tests/Roblox.Trends.Contracts.Tests/Roblox.Trends.Contracts.Tests.csproj -c Release --no-build --no-restore --logger 'trx;LogFileName=contracts79-attempt2.trx' --results-directory artifacts/verification/task79
$env:ROBLOX_TRENDS_TEST_CONNECTION='Host=127.0.0.1;Port=51467;Database=postgres;Username=trends_task76;Timeout=5;CommandTimeout=30'
& $sdk test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj -c Release --no-build --no-restore --settings artifacts/verification/task76/windows-pg.runsettings --logger 'trx;LogFileName=postgres-integrated79-81-attempt2.trx' --results-directory artifacts/verification/task79
```

SQL перед PG запуском подтвердил `trends_task76`, port51467, PostgreSQL18.4. Каждый fixture создаёт/удаляет свою `trends_test_{GUID}` database; реальные providers, Redis и Drive не вызываются. Последовательные collections исключают установленную в TASK76 конкуренцию Windows CREATE/Migrate/DROP; product assertions/timeouts не ослаблены.

19 новых adapter/HTTP cases проверяют creator/icon identity, completed allowlisted HTTPS icon, unknown malicious/missing icon, полные YouTube поля, null/zero/empty semantics, неверные durations и классификационные target/scope bounds. Шесть `MetadataCompletenessTests` проверяют ordered metadata/current DTO/TTL/same-clock conflict, независимый video clock, manual accepted/stale evidence и точную anomaly pair с отвержением foreign/fractional counters. Отдельный `RobloxSharedBudgetTests.OptionalIconThrottlePreservesCompletedCoreCollectionAndStillBlocksTheNextSharedRequest` доказывает real PG atomic completion и сохранение двух counters после icon429; следующий общий Roblox запрос не попадает в сеть во время cooldown.

В прогон также вошли additive old-schema upgrade/down/reapply, читатели v7 и stored snapshot benchmarks81, пять staging83 transaction/concurrency cases. Сохранены первые неуспешные попытки `main-integrated79-81.trx` (823 PASS/2 устаревших v6 ожидания) и `postgres-integrated79-81.trx` (268 PASS/6 fixture/order ожиданий): исправлены v7 lookback boundaries, microsecond fixture clock, учёт optional HTTP и old-schema SQL seed. Повторный прогон выполнен после terminal исходных handles; failed evidence не удалено.

Package1.1.0/deploy.sql rollout выполняет root. Живой API77/84 из TASK76 имеет другой binary fingerprint и не подтверждает этот новый runtime. Реальные provider samples и экспертная точность классификации не проверены; corpus acceptance остаётся отдельным открытым gate.
