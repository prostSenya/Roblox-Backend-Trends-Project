# Исправление PostgreSQL-тестов — 2026-10-19

Поручение выполнено: полный Release-прогон Persistence.Tests завершился с кодом 0 — 189/189 прошли, 0 упало, 0 пропущено, длительность тестов 26 с. Runner не сообщил ошибок cleanup. Production-код и миграции не менялись.

## Причины и изменения

- `RobloxDiscoveryStoreTests`: OriginCount для игры из двух legacy-подборок и 15 genre-подборок исправлен на 17. Сами 16 Charts по-прежнему проверяются отдельно. Rollback/reapply использует явный ID `20261017212958_GoogleTrendsManualImports`, предшествующий discovery-миграциям, вместо индекса от конца списка; сохраняются проверка 11 таблиц на этой границе, сохранность игры и повторное применение всех миграций.
- `PersistenceTests`: список ключей cleanup сравнивается с актуальными таблицами PostgreSQL, имеющими `expires_at_utc`. Проверки bounded deletion и суммарного удаления 12 действительно засеянных строк сохранены; новые таблицы не объявляются засеянными этим тестом.
- `GoogleTrendsImportTests`: вместо устаревшего числа всех таблиц проверяется ровно одна удалённая строка по всему результату; отдельно сохранены проверка search_imports и двух оставшихся импортов.
- `GrowthApiFactory`: `UseSetting` передаёт connection string до чтения конфигурации в Program.cs, как в соседних рабочих factories. Это устранило оба HTTP 503. Следующий assert выявил устаревшее ожидание `undetermined`: seed даёт полные 14 дней данных, CCU +4 за сутки (ниже порога 10), Visits 24/day без ускорения (ниже порога 50). Тест теперь проверяет `observed_not_rising`, причину `growth_not_confirmed` и оба сигнала `not_confirmed`; policy не менялась.
- `PostgresFixture`: старый TRX подтвердил timeout `DROP DATABASE`. Перед DROP закрывается только pool этой fixture через `NpgsqlConnection.ClearPool`; глобальной очистки пулов нет. При ошибке миграции выполняется cleanup; если ошибочны оба этапа, сохраняются оба исключения. Ошибка DROP содержит имя своей временной базы и исходное исключение. После успеха `_created` сбрасывается, таймауты не увеличивались.

## Проверки и артефакты

1. Исходные шесть падений и cleanup timeout сохранены в [отчёте Task 45](2026-10-19-task45-postgres-tests.md).
2. Первый диагностический replay встретил остановленный локальный PostgreSQL: [cleanup-baseline.trx](../artifacts/verification/task46-postgres/cleanup-baseline.trx). После штатного запуска PostgreSQL 17.11 проверки продолжены.
3. [Целевой прогон](../artifacts/verification/task46-postgres/targeted.trx): 7/8 прошли, затем исправлено описанное ожидание qualification. Ошибок cleanup в этом прогоне не было.
4. Полный итоговый прогон:

```powershell
dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj -c Release --nologo --no-restore --logger 'trx;LogFileName=persistence-fixed.trx' --results-directory artifacts/verification/task46-postgres
```

[Итоговый TRX](../artifacts/verification/task46-postgres/persistence-fixed.trx): 189 выполнено, 189 прошло, 0 failed/error, код 0. В stdout нет `Cleanup Failure`.

Read-only SQL до и после прогонов подтвердил одинаковый список временных баз: одна существовавшая ранее `trends_test_9c8fbe850cb641d59b5a7fa69fb72f20`, новых оставшихся нет. Исходный список — [databases-before.txt](../artifacts/verification/task46-postgres/databases-before.txt), итог — [databases-after.txt](../artifacts/verification/task46-postgres/databases-after.txt). Старая база с неподтверждённой принадлежностью не удалялась. PostgreSQL оставлен запущенным.

Существующее предупреждение xUnit2031 в DiscoveryWorkQueueTests.cs:103 не менялось. Export PostgreSQL ранее прошёл 10/10 в Task 45; его отдельный fixture и production-код не затронуты, повторный export-прогон не требовался. Основные 717 тестов из Task 44 также не перезапускались. Live Roblox/Drive, production-миграции и deployment не выполнялись. Один успешный полный прогон подтверждает текущий результат, но не является стресс-тестом всех возможных DDL-задержек.

Подробный текущий статус — [Task 46](../Tasks/TASK_46_POSTGRES_FAILURE_FIXES.md).
