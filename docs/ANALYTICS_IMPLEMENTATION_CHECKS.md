# Проверки аналитики 105–106

Дата: 2026-11-30. Только локальное окружение, без production и Roblox HTTP. Рабочий HEAD `3ff6d34dabf6d1ed79f2b8928b931c46998e3cc8`; исходные незакоммиченные изменения сохранены.

## Исходная регрессия перед новой реализацией

- SDK `dotnet --version`: **10.0.402**, repo SDK policy10.0.100/latestFeature, target net10.0.
- `dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj --no-restore --filter 'FullyQualifiedName~GameGrowth|FullyQualifiedName~GameQualification|FullyQualifiedName~UniverseCandidatePolicy' --verbosity minimal`: **32 passed, 0 failed, 0 skipped**.
- Первый `dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj --no-build --no-restore --verbosity minimal`: **920 passed, 0 failed, 0 skipped**, 55s. Это промежуточная сборка во время независимой подготовки новых файлов, не финальный suite; разность количества тестов не используется для подсчёта новых cases.
- PostgreSQL17 service running, test connection задан вне репозитория. Credentials не выводились. Тесты должны создавать/удалять только disposable fixture databases.

## Текущая реализация

- Behavioral RED на настоящем legacy `SampledMean`: ожидалось4000, фактически8857.142857…;1 FAIL. После characterization сохраняется assert прежнего поведения и проверяется V2=4000. [Подробности](TEMPORAL_ANALYTICS_V2.md).
- Targeted temporal и legacy Growth/Qualification/UniverseCandidatePolicy: **60 passed, 0 failed, 0 skipped**, включая28 новых cases. Новые cases не суммируются с полным suite.
- Main перед добавлением Visits соседних rates: `dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj --no-build --no-restore --verbosity minimal`: **947 passed, 0 failed, 0 skipped**,34s.
- После9 дополнительных Visits cases focused temporal: **37/37 PASS0skip**; итоговый полный main той же командой: **956 passed, 0 failed, 0 skipped**,13s. Этот итог включает новые temporal и существующие tests; overlapping suites не складываются.
- Diagnostics actual PostgreSQL: `dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --no-restore --filter FullyQualifiedName~AnalyticsDiagnosticsTests --logger 'console;verbosity=normal'`: **6 passed, 0 failed, 0 skipped**,20s; includes nonuniform PG→calculator4000, cancellation, cap50001, no writes, retention/freshness/predicates и median/boundary gaps. Disposable databases удалены fixture.
- Первое расширение diagnostics:4 PASS/2 FAIL — timeout массового fixture INSERT из-за per-row telemetry и PG truncation timestamp до microseconds. Исправлены только fixtures: transactional trigger bypass при seed в disposable DB и microsecond-aligned bounds. Повтор6/6 PASS; production reader не ослаблялся. [Подробности](ANALYTICS_DIAGNOSTICS.md).
- CLI final build:0 warnings/errors; usage exit2; missing-connection exit1, без нового файла и без печати connection details.
- PG legacy regression: `dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --no-build --no-restore --filter 'FullyQualifiedName~GameGrowthReaderTests|FullyQualifiedName~CatalogBrowseOptimizationTests|FullyQualifiedName~CatalogStatisticsSchedulingOptimizationTests' --verbosity minimal`: **16 passed, 0 failed, 0 skipped**,10s. Existing growth reader, catalog SQL/freshness и scheduler103 проходят на disposable PostgreSQL.
- Финальная проверка документации:12 новых файлов задач/отчётов — локальные ссылки существуют; TASK105–112 присутствуют;7 новых source/test файлов без trailing whitespace; scoped `git diff --check` PASS. Копия предложенного плана совпадает с присланным файлом побайтно. Отсутствующая ссылка актуального roadmap в начале design doc исправлена на существующий Tasks/ROADMAP_TASKS.md; старые результаты и пользовательские изменения сохранены.

## Границы доказательств

Нет новых live данных по пяти Universe IDs, runtime overrides, текущей нагрузке или стабильности VPS. Synthetic fixtures доказывают техническую корректность и сохранение поведения, не калибровку research thresholds. Прежний TASK104 smoke 26 ноября не заменяет новый baseline30 ноября.
