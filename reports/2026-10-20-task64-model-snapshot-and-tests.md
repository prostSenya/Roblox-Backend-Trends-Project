# Task 64 — lifecycle snapshot и оставшиеся ошибки тестов

## Исправления

- В TrendsDbContext lifecycle mapping согласован с существующим SQL: PK `trend_lifecycle_captures_pkey`, индексы `ux_trend_lifecycle_capture_day` / `ix_trend_lifecycle_capture_expiry`, bounds constraint. Snapshot сгенерирован EF Core 10.0.10; добавляет только отсутствовавшую lifecycle entity.
- Временные scaffold migrations удалены после сверки DDL. Исторические миграции и deploy.sql не менялись; новой миграции для повторного создания таблицы нет.
- Nullable description в metadata upsert явно приведён к `text` уже при первом использовании параметра. Это устраняет PostgreSQL 42P08 (Unknown → varchar в первом контексте против text в следующем).
- В DI-тесте кэша зарегистрирована настоящая пустая IConfiguration; ValidateScopes/ValidateOnBuild сохранены.
- Growth fixture сохраняет данные не позже запрошенного asOfUtc. История AutomaticMonitoringTests читается после реального DB persistence, по времени PostgreSQL; исторические observed timestamps и дедуп проверяются как прежде.
- В четырёх capacity fixtures (шесть случаев) INSERT 49 970–50 001 наблюдений разделён на autocommit batches по 1000. Глобальные ID, timestamps, общее количество, reader limit и assertions сохранены. Triggers не отключались, timeout не увеличивался; суммарное число реально вставленных строк проверяется до reader.

## Воспроизведение и проверки

1. `artifacts/verification/task64/tools/dotnet-ef.exe migrations has-pending-model-changes --project src/Roblox.Trends.Infrastructure.Persistence/Roblox.Trends.Infrastructure.Persistence.csproj --context TrendsDbContext --configuration Release` до исправления — код 1, после исправления — код 0 / no changes.
2. Новый ModelSnapshotTests до исправления — Expected False / Actual True, без подключения к БД: [TRX](../artifacts/verification/task64/model-before.trx).
3. Первый полный прогон после snapshot выявил 18 ошибок: 1 Cache DI, 11 Persistence runtime/fixture и 6 capacity timeouts. General 722/722 и Export 52/52 прошли. Результаты сохранены в artifacts/verification/task64/after.
4. Изолированный capacity baseline тоже завершился timeout 30s на seed 50 001 строки: [TRX](../artifacts/verification/task64/capacity-before.trx). После batch подготовки все шесть capacity cases прошли с исходными проверками; вывод о производительности больших production-транзакций из этого не делается.
5. Второй полный прогон — 992/993; остался только AutomaticMonitoringTests с чтением на исторический asOfUtc. Результаты сохранены в artifacts/verification/task64/final. Этот test fixture затем исправлен.
6. Окончательная Release-сборка решения после всех правок: `dotnet build .\RobloxTrendsWebApi.sln -c Release --no-restore --nologo` — код 0, 0 предупреждений/ошибок.
7. Окончательный полный test run: `dotnet test .\RobloxTrendsWebApi.sln -c Release --no-build --no-restore --nologo --logger trx --results-directory .\artifacts\verification\task64\verified` — код 0, **993/993, без ошибок и пропусков**. Persistence 194/194 (примерно 1 мин 53 с), general 722/722, Cache 25/25, Export 52/52. Counters всех четырёх TRX проверены.

Окончательные TRX: [Persistence](../artifacts/verification/task64/verified/Admin_DESKTOP-DVDCT09_2026-10-20_20_09_07_net10.0.trx), [general](../artifacts/verification/task64/verified/Admin_DESKTOP-DVDCT09_2026-10-20_20_09_05_net10.0%5B1%5D.trx), [Cache](../artifacts/verification/task64/verified/Admin_DESKTOP-DVDCT09_2026-10-20_20_09_05_net10.0.trx), [Export](../artifacts/verification/task64/verified/Admin_DESKTOP-DVDCT09_2026-10-20_20_09_06_net10.0.trx).

## Границы

Миграции запускались штатными fixtures только в их disposable PostgreSQL-базах. Прикладные базы и внешние сервисы не изменялись, deployment/live Roblox не выполнялись. Прохождение существующего набора не означает полной продуктовой приёмки новых Tasks 20/50–56. Добавлены две проверки: согласованность snapshot без БД и наличие lifecycle schema objects после миграции. Независимые reviews snapshot/mapping, batch seeds и runtime/test-fixture правок замечаний не выявили. Diff и локальные ссылки проверены.

Подробности и связи: [Task 64](../Tasks/TASK_64_LIFECYCLE_MODEL_SNAPSHOT.md).
