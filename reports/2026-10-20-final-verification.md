# Итоговая проверка аудита backend

**Статус: проверки завершены успешно (2026-10-20).** Release build: 0 ошибок/предупреждений; **1058/1058 backend-тестов**, без пропусков и cleanup failures, exit 0. Дополнительно **14/14 client contract scenarios** и реальный process crash/reclaim/isolation smoke. Это приёмка текущего аудита/исправлений, а не утверждение о готовности всего исходного продукта. [ТЗ](../Tasks/TASK.md), [аудит](2026-10-20-backend-audit.md), [матрица требований](2026-10-20-design-conformance.md), [roadmap](../docs/ROADMAP.md), [руководство](../docs/APPLICATION_GUIDE.md).

## Внесённые изменения

- 64 прежние задачи закрыты с сохранением истории; текущее ТЗ состоит из шести отдельных задач 65–70. Старые непроверенные пункты не объявлены выполненными.
- Catalog `CcuNow` проверяет Roblox/source, observed quality, entity identity, global instant scope, временные границы, 15m freshness и целое неотрицательное значение. Конфликт последнего timestamp даёт null; неподходящая новая строка не скрывает пригодную старую. Один eligibility query, SQL-пагинация, без запросов по одной игре.
- Heartbeat/supervisor pulse и stop сохраняют исходный expiry; старое expired evidence не оживает, после cleanup возможна новая retained строка. Supervisor не завершает живые children из-за expiry, но отвергает изменённую identity и stopped owner. Отдельный regression воспроизводит ожидание row lock через expiry; single upsert проверяет текущую tuple и сохраняет монотонные timestamps.
- Provider deadline проходит через source batch → application error → job worker. Retry не опережает переданный cooldown; свыше однодневного queue budget job завершается с явной диагностикой. Публичные positional SourceBatch constructor/deconstruct и прежний JobExecutionException constructor сохранены. Existing shared-route cap и coordination failure остаются явно перечисленными source policy gaps, а не обещанием универсальной quota-приёмки.
- Удалены семь неиспользуемых инструкций/manifest уже применённых ZIP overlays. README стал кратким входом в актуальную документацию. Используемые launcher/UI, ServerContracts manifest, migration history, quality/lease guards и предусмотренные дизайном snapshot_rows сохранены.
- Добавлены **65** содержательных backend regression checks: Catalog 39, Monitoring 15, RetryAfter 10, SnapshotReplay 1. Replay использует настоящий PG reader/handler/queue/store и parser-validated search batch; после live mutations весь сохранённый результат и explanation воспроизводятся из InputsJson. Importer отдельно покрыт исходным integration набором.

## Доказательства и порядок

1. Исходный Release build прошёл. Исходные assertions 993/993, но общая команда вернула 1 из-за DROP DATABASE timeouts при массовом параллельном teardown. Это не выдано за успешную приёмку. Логи/TRX: `artifacts/verification/audit/baseline`.
2. До исправлений новые regressions: 33 failed / 24 passed из 57. [TRX](../artifacts/verification/audit/regressions/before.trx), [вывод](../artifacts/verification/audit/regressions/before.log).
3. После первых исправлений Catalog/RetryAfter 49/49 и Monitoring/Replay 15/15; без cleanup errors. [Catalog/RetryAfter](../artifacts/verification/audit/regressions/catalog-retry-after.trx), [Monitoring/Replay](../artifacts/verification/audit/regressions/retention-replay-after.trx).
4. Независимый review нашёл CTE stale-snapshot race; отдельный observed-lock test дал Expected InvalidOperationException / no exception, replay 1/1. [TRX до исправления](../artifacts/verification/audit/regressions/concurrent-stop-before.trx). После этого CTE заменён одним upsert и запущен окончательный полный набор.
5. Итоговый Release build: 0 ошибок, 0 предупреждений. [Лог](../artifacts/verification/audit/final/build.log).
6. Итоговый полный backend test run: **1058/1058**, exit 0, без пропусков и ошибок fixture teardown; General 722, Cache 25, Export 52, Persistence 259. [Вывод](../artifacts/verification/audit/final/tests.log), [счётчики всех четырёх TRX](../artifacts/verification/audit/final/counters.json). В том числе новый concurrent-stop regression прошёл на окончательном single-upsert fix, детерминированный replay прошёл повторно. Ограничение `xUnit.MaxParallelThreads=2` не меняет assertions или конкурирующие операции внутри тестов; оно ограничивает число одновременно создаваемых fixtures. Durability/Fsync не отключались.
7. Дополнительные существующие контрактные проверки внешнего клиента: **14/14**, exit 0, без UI. [Вывод](../artifacts/verification/audit/desktop-contracts/run.log).
8. Отдельный реальный process smoke: 19 миграций применены только к собственной одноразовой БД; analysis worker убит во время наблюдаемого blocked snapshot INSERT. Новый процесс reclaimed job на попытке 2, сохранил ровно один snapshot с explanation. После остановки idle collection API остался ready и второй analysis completed; provider collection jobs = 0. Все созданные процессы остановлены, БД удалена, CleanupErrors пуст. [Итог JSON](../artifacts/verification/audit/process-smoke.json), [транскрипт](../artifacts/verification/audit/process-smoke.log). Первая попытка harness ожидала несуществующее полное Application Name после усечения PostgreSQL до 63 байт; её cleanup прошёл, исправлен только одноразовый artifacts script, затем smoke повторён успешно. Runtime-код для прохождения smoke не менялся.

Локальные Markdown-ссылки проверены: 1271 ссылка в 87 изменённых/новых документах и 66 якорей, отсутствующих целей нет. Исторические ссылки после смены ТЗ направлены в сохранённый архив roadmap; отсутствующие старые артефакты не восстановлены фиктивно, а помечены текстом. Структура Tasks: 64 closure notes, 6 отдельных текущих задач, номера не дублируются. `git diff --check` прошёл.

Команды итоговой сборки и тестов:

```powershell
dotnet build RobloxTrendsWebApi.sln -c Release --no-restore --nologo -v minimal
dotnet test RobloxTrendsWebApi.sln -c Release --no-build --no-restore --nologo --logger trx --results-directory artifacts/verification/audit/final -- xUnit.MaxParallelThreads=2
dotnet run --project tests/Roblox.Trends.Desktop.ContractTests/Roblox.Trends.Desktop.ContractTests.csproj -c Release --no-launch-profile
```

## Границы доказательства

SDK 10.0.302, .NET 10, отдельный PostgreSQL 18.4 на loopback; fsync/durability не отключались. Кластер и все его БД созданы только для этого аудита. Прикладные БД, production migrations и внешние providers не менялись; deployment не выполнялся. Существующие продлённые ранее heartbeat строки в пользовательской БД не переопределялись: исправление меняет будущие записи/обновления, deployment data remediation требует собственной проверки.

После завершения проверок созданный кластер остановлен через pg_ctl; две его одноразовые data directories удалены только после проверки абсолютных путей внутри artifacts/verification/audit и отсутствия postmaster.pid. Тестовые логи, TRX, counters, smoke JSON/scripts сохранены; пользовательские серверы/БД не затронуты.

Автоматические проверки подтверждают проверенные сценарии, а не полную готовность исходного продукта. Числовой confidence/фазы/competition/freshness/Opportunity Score, настоящие catalog rankings, полный набор metadata/источников, scope двух operational singletons и live Redis/Drive/provider/экспертная classification приёмка остаются в roadmap. Shared Roblox route cooldown сейчас ограничен сутками; поведение при больших headers и сбое сохранения deferral требует отдельного согласования quota policy. Долгосрочная история, внешние файлы Drive и backup retention не объявляются закрытыми этим ТЗ.

## Проверка каждого пункта ТЗ

| Требование пользователя | Артефакт/проверка | Состояние |
| --- | --- | --- |
| Закрыть прежние задачи, новые вынести в отдельные файлы и связать | Tasks/TASK.md, TASK_65–70, два ARCHIVE файла, closure notes в прежних 64 файлах | Выполнено |
| Проверить концепцию, правильность и оверинжиниринг | Сводный и три независимых аудита, конкретные кодовые сценарии/consumer searches | Выполнено |
| Запустить имеющиеся и добавить недостающие логические тесты | Исходный прогон, red/green regressions, 65 новых cases; финальные 1058/1058 + 14 client contract checks | Выполнено |
| Очистить после изучения/тестирования | Семь удалений, единый CCU query, forwarding whole SourceBatch, согласованный README; финальный build/tests | Выполнено |
| Сверить исходную документацию, gaps в roadmap | Матрица 126 требований и docs/ROADMAP.md, без обязательности поздних расширений | Выполнено |
| Документация логики приложения для пользователя в docs | docs/APPLICATION_GUIDE.md, явные ограничения вместо обещания полного продукта | Выполнено |
| Финальные тесты и подтверждение работы/неработы | Итоговый build/test, дополнительный process smoke, ссылки/diff/статусы; ограничения продукта указаны явно | Выполнено |
