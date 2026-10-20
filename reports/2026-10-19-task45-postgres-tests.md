# PostgreSQL-тесты — 2026-10-19

Поручение на проверку выполнено. PostgreSQL-приёмка не пройдена: основной integration-проект содержит падения. Исходники и тесты не исправлялись.

## Среда и команды

Локальный PostgreSQL 17.11 на 127.0.0.1:55432 запущен штатным `scripts/Start-Postgres.ps1`; до проверки этот экземпляр не отвечал. После проверки оставлен запущенным. Подключение fixtures прочитали из локального dev-state.json; секреты не выводились и в отчёт не записывались. Каждый fixture использует собственную базу `trends_test_<GUID>`; исходная прикладная база не изменялась.

```powershell
dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj -c Release --nologo --logger 'trx;LogFileName=persistence.trx' --results-directory artifacts/verification/task45-postgres
dotnet test tests/Roblox.Trends.Export.Tests/Roblox.Trends.Export.Tests.csproj -c Release --nologo --filter FullyQualifiedName~PostgresExportTests --logger 'trx;LogFileName=export-postgres.trx' --results-directory artifacts/verification/task45-postgres
```

| Проект / набор | Всего | Прошло | Упало | Пропущено | Код процесса |
| --- | ---: | ---: | ---: | ---: | ---: |
| Persistence.Tests | 189 | 183 | 6 | 0 | 1 |
| Export.Tests / PostgresExportTests | 10 | 10 | 0 | 0 | 0 |

Итого 199 выполненных тестов: 193 прошли, 6 упали. Дополнительно runner сообщил об ошибке очистки fixture; она не входит отдельным тестом в эти 199.

## Падения Persistence.Tests

| Тест | Наблюдение | Результат чтения кода |
| --- | --- | --- |
| RobloxDiscoveryStoreTests.GenreRunPersists16MembershipSlicesAlongsideLegacyRows | OriginCount: ожидалось 16, получено 17; строка 296 | Legacy fixture содержит игру в двух подборках; 2 legacy origin + 15 genre origin объясняют 17. Проверка 16 Charts ранее в тесте прошла. |
| RobloxDiscoveryStoreTests.DiscoveryMigrationCanBeRemovedAndReappliedWithoutChangingExistingGames | Последняя миграция ожидалась DiscoveryRetainedCatalog, получена CandidateMonitoring; строка 250 | После Catalog добавлены четыре миграции. Предположение о последней миграции и индекс rollback устарели. |
| PersistenceTests.AllTablesHideExpiredRowsAndCleanupDeletesInBoundedBatches | Число ключей cleanup: ожидалось 12, получено 21; строка 292 | Cleanup перечисляет 21 таблицу, а тест засевает старый набор из 12. Число таблиц и число удалённых строк — разные проверки; нельзя механически заменить все 12 на 21. |
| GoogleTrendsImportTests.BatchContentsCannotBeUpdatedThroughEfOrSqlButCleanupDeletesBoundedly | Число ключей cleanup: ожидалось 12, получено 21; строка 222 | Аналогичное расхождение с текущим числом таблиц cleanup. |
| GameGrowthReaderTests.ReadOnlyApiReturnsPeriodsHistoryRankingsAndValidation | HTTP 503; строка 28 | Причина не подтверждена. Вероятное место — GrowthApiFactory: connection задаётся только через ConfigureAppConfiguration, без UseSetting, используемого соседними API-тестами. |
| GameGrowthReaderTests.ExpiredEvidenceIsInvisibleEvenBeforeCleanup | HTTP 503; строка 59 | Та же factory; нужен разбор тела ответа и регистрации IGameGrowthReader. |

Гипотеза по 503 не доказана: TRX не содержит ни `growth_reader_not_configured`, ни `persistence_unavailable`. Падения сами по себе не доказывают дефект PostgreSQL или потерю данных.

## Очистка и ограничения

Runner сообщил `[Test Class Cleanup Failure (Roblox.Trends.Persistence.Tests.DiscoveryLatePathReplayTests)] Npgsql.NpgsqlException`. Уточнение при Task 46: в stdout внутри TRX найден подробный стек — timeout чтения результата `DROP DATABASE` в PostgresFixture.DisposeAsync; первоначальный просмотр только RunInfo пропустил эти сведения. После обоих прогонов read-only запрос обнаружил одну базу `trends_test_9c8fbe850cb641d59b5a7fa69fb72f20`. Список временных БД до запуска не снимался, поэтому её принадлежность именно этому прогону не подтверждена; вручную база не удалялась. Нужно отдельно установить принадлежность и причину сбоя cleanup.

Сборка Persistence.Tests также выдала существующее предупреждение xUnit2031 в DiscoveryWorkQueueTests.cs:103. Новые unit-тесты, live Roblox/Drive, Redis, production-миграции и deployment не запускались.

## Артефакты и продолжение

- [Persistence TRX](../artifacts/verification/task45-postgres/persistence.trx)
- [Export PostgreSQL TRX](../artifacts/verification/task45-postgres/export-postgres.trx)
- [Task 45](../Tasks/TASK_45_POSTGRES_TEST_RUN.md)

Следующее отдельное поручение: исправить устаревшие предположения, диагностировать HTTP 503 и cleanup, затем повторить затронутые проверки. Полная функциональная приёмка связанных backend-задач остаётся открытой.
