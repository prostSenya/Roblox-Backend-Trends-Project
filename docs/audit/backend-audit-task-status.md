# Верификация TASK

Статус относится к заявленному объёму. Доказательства из исторической поставки датированы и не распространяются на текущий uptime. Нумерация после 113 продолжена аудиторской задачей 114. [Исторический roadmap](../../Tasks/ROADMAP_TASKS.md)

| TASK | Аудиторский статус | Фактическое состояние |
|---|---|---|
| [78](../../Tasks/TASK_78_ANALYTICS_POLICY.md) | Partially implemented | Действуют legacy политики, исследовательский V2 существует отдельно. Текущая cadence требует повторной калибровки. |
| [79](../../Tasks/TASK_79_METADATA_CLASSIFICATION_COMPLETENESS.md) | Partially implemented | Сохранение и review реализованы. На срезе нет классификаций и 1962 игр без Genre. |
| [82](../../Tasks/TASK_82_SOURCE_CAPABILITIES_COVERAGE.md), [83](../../Tasks/TASK_83_SOURCE_SCHEDULING_RESEARCH_HISTORY.md) | Partially implemented | Возможности и планировщики различаются по источникам. Живой выход новых игр из каждого маршрута не подтверждён. |
| [91](../../Tasks/TASK_91_DAILY_DISCOVERY_BOOTSTRAP.md) | Partially implemented | Bootstrap и контроль объёмов есть, каталог на трёх срезах имеет 3309 игр. Нужна проверка стадий плана. |
| [92](../../Tasks/TASK_92_BATCH_CATALOG_STATISTICS.md) | Implemented and operational | В декабре появляются наблюдения. Полный пятиминутный обход и стабильность каждого batch не подтверждены. |
| [93](../../Tasks/TASK_93_QUOTA_DEFERRAL.md) | Implemented and operational | Deferral наблюдался 26 ноября (30 jobs в кратком финальном окне 104). Текущий баланс по маршрутам неизвестен. |
| [94](../../Tasks/TASK_94_UNIVERSE_SCAN.md), [95](../../Tasks/TASK_95_UNIVERSE_SCAN_REVIEW_FIXES.md) | Not verified | Реализация и регрессии подтверждались локально. Нулевой registry и отсутствие активных scan jobs не дают установить эффективный флаг. |
| [96](../../Tasks/TASK_96_UNIVERSE_SCAN_INSTALLER.md), [97](../../Tasks/TASK_97_UNIVERSE_SCAN_DELIVERY.md) | Not verified | Локальный пакет с миграцией и native smoke существовал. Контроли были paused, подтверждения provider pipeline в production нет. |
| [98](../../Tasks/TASK_98_CATALOG_TIMEOUT_DIAGNOSIS.md) | Implemented and operational | Историческая диагностика найдена. Повторяемость таймаута и наличие исправления в текущем API выясняются по релизу и метрикам. |
| [99](../../Tasks/TASK_99_CATALOG_READ_OPTIMIZATION.md), [100](../../Tasks/TASK_100_CATALOG_READ_DELIVERY.md) | Not verified | Оптимизация проверялась локально на 3000/2,4 млн. Production deployment конкретного патча не доказан, последующий пакет 104 менял Persistence ради другой задачи. |
| [101](../../Tasks/TASK_101_SERVER_RESOURCE_GUARDRAIL.md) | Not verified | Профиль и тесты локальны, исторически 0,20 CPU для PostgreSQL наблюдались при 103. Текущий effective cgroup целиком неизвестен. |
| [102](../../Tasks/TASK_102_VPS_TLS_RENEWAL.md) | Implemented and operational | Восстановление TLS и dry-run подтверждены 17 ноября. Позднейшее автоматическое продление имеет собственный gate. |
| [103](../../Tasks/TASK_103_STATISTICS_SCHEDULING_FIX.md), [104](../../Tasks/TASK_104_STATISTICS_SCHEDULING_DELIVERY.md) | Implemented and operational | Исторические read timeout подтверждены, после поставки новые jobs и obs видны, декабрьский ряд продолжает расти. Приёмка долгого стабильного режима и изоляции Discovery остаётся открытой. |
| [105](../../Tasks/TASK_105_ANALYTICS_DIAGNOSTICS_BASELINE.md) | Partially implemented | Исследовательский baseline и выгрузки доступны. Нужны эксплуатационные метрики scheduler и cleanup. |
| [106](../../Tasks/TASK_106_TEMPORAL_ANALYTICS_V2.md) | Implemented but not integrated | Temporal CCU и Visits работают в исследовательском контуре. Публичные qualification и ранжирование используют прежние правила. |
| [107](../../Tasks/TASK_107_RESEARCH_QUALIFICATION_FRESHNESS.md)–[112](../../Tasks/TASK_112_ANALYTICS_CALIBRATION_DELIVERY.md) | Not verified | Существуют планы свежести, рынка, read model, тематических трендов, агрегации и калибровки. Наличие соседнего legacy API не завершает эти задачи. |
| [113](../../Tasks/TASK_113_INTERMEDIATE_ANALYTICS_ACCEPTANCE.md) | Implemented and operational | Верифицированные исследовательские артефакты воспроизведены на трёх срезах до 2 декабря. Ограничения выгрузки описаны в аналитике и БД. |

Эксплуатационная готовность Cleanup остаётся Not verified. Classification pipeline имеет статус Partially implemented. Аудит ограничен backend и наблюдаемостью его интеграции с API. [Retention](backend-audit-database.md), [Classification](backend-audit-analytics.md)

## Повторная локальная проверка

`dotnet test RobloxTrendsWebApi.sln --logger 'trx;LogFilePrefix=audit'` завершился с кодом 0. SDK 10.0.402. Рабочее дерево скопировано во временный каталог без `.git`, старых `bin/obj`, результатов и эксплуатационных артефактов. Persistence suite использовал PostgreSQL 17 по loopback и случайные disposable databases из `PostgresFixture`, который применяет миграции и удаляет свои тестовые БД.

| Suite | Успех | Ошибки | Пропущено |
|---|---:|---:|---:|
| Roblox.Trends.Tests | 956 | 0 | 0 |
| Roblox.Trends.Persistence.Tests | 454 | 0 | 0 |
| Roblox.Trends.Contracts.Tests | 33 | 0 | 0 |
| Roblox.Trends.Cache.Tests | 25 | 0 | 1 |
| Roblox.Trends.Export.Tests | 78 | 0 | 0 |
| Итого .NET | 1546 | 0 | 1 |

`python scripts/Test-AnalyticsOfflineSnapshot.py` — 14/14. Отдельные `dotnet build` для AnalyticsDiagnostics и MigrationFixture — 0 ошибок, 0 предупреждений. Opt-in Redis TCP / PostgreSQL fixture требует отдельно подготовленной Linux/WSL среды и закреплённого Redis бинарника. В этом прогоне проверены cache fixtures; сетевой сценарий пропущен.

| Что покрыто | Что остаётся после успешного прогона |
|---|---|
| PostgreSQL migration, claim, fencing, deferral и Retry-After | Нужен lifecycle replay с перекосом production потока, настоящим рестартом Linux-процесса и общей квотой. |
| Catalog Statistics scheduler/handler, Discovery frontier, bootstrap, Universe Scan | Fixtures подтверждают сохранение и обработку synthetic payload. Нужен непрерывный проход всех enabled маршрутов с реальными upstream ответами и persisted origins. |
| MonitoringRetention, OperationalControlStateRetention, UniverseCandidateRetention, DiscoveryBootstrapRetention | Малые наборы проверяют отбор и связи. Сохранение ёмкости cleanup при одновременной записи миллионов строк требует измерений. |
| Temporal CCU/Visits, qualification и diagnostics/export | Проверены формулы, границы и export fixtures. Нет production-replay с естественным шумом времени замеров и статистикой влияния на долю ранних трендов. |
| Contracts, API, Cache, Export | Необходимы отдельная верификация exact release, сетевой Redis и пользовательская приёмка меток. |
