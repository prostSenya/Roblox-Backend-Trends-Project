# Порядок реализации backend

Срез: 2026-10-18. **Локальный backend MVP проверен; полная продуктовая приёмка частична.** Общее состояние — [TASK.md](TASK.md). Неизвестные правила аналитики и отсутствующие доступы не выдаются за реализованные возможности.

| Этап | Зависимости и проверенный результат | Фактическая проверка | Статус |
| --- | --- | --- | --- |
| [02 Foundation](TASK_02_FOUNDATION.md) | SDK, Domain/Contracts/Application/API | Контракты, HTTP, сборка | Выполнено |
| [03 Persistence/jobs](TASK_03_PERSISTENCE_JOBS.md) | После 02: 10 таблиц, миграции, очередь, retention | Реальный PostgreSQL: конкуренция, recovery, cutoff и блокировки lease | Выполнено |
| [04 Roblox](TASK_04_ROBLOX.md) | После 03: реальные метрики и отдельный worker | Fake HTTP и реальный pipeline source → DB → API | Локальный этап выполнен |
| [05 Analytics/cache](TASK_05_ANALYTICS_CACHE.md) | После 04: immutable snapshots и ограниченный Redis fallback | Расчёты, PostgreSQL, 25 cache-тестов; live Redis не проверен | Локальный этап выполнен; полный рейтинг остаётся |
| [06 Sources](TASK_06_SOURCES.md) | После 04, независимо от 05: YouTube и capabilities | 47 тестов адаптера, 16 внешнего PostgreSQL pipeline; live credentials отсутствуют | Локальный этап выполнен |
| [07 Export](TASK_07_EXPORT.md) | После 05: JSON/CSV, durable Drive jobs | 32 теста, включая 10 PostgreSQL; настоящий upload не выполнялся | Локальный этап выполнен |
| [08 Acceptance](TASK_08_ACCEPTANCE.md) | После 03–07: инструкция и автоматическая приёмка | 290 тестов, build/audit, реальный crash/restart worker | Локальная приёмка выполнена; полная частична |
| [09 Временные окна](TASK_09_TEMPORAL_ANALYTICS.md) | После локального MVP: свежесть, baseline, асинхронные когорты и объяснимый рост | v2, 42 snapshot/8 reader/27 export unit; полный прогон 324, build 0 warnings/errors | Выполнено |
| [10 Связи и классификация](TASK_10_CONTENT_CLASSIFICATION.md) | После 03/06/09: предложения, review, relatedVideos и provenance меток | Полный прогон 423, build 0 warnings/errors; HTTP/PostgreSQL, migrations/review/retention, локальная схема обновлена | Локальный этап выполнен |
| [11 Внешние индикаторы](TASK_11_EXTERNAL_INDICATORS.md) | После 09/10: metadata, accepted corpus, четыре согласованных показателя | 502 tests, build 0 warnings/errors; unit/fake/PostgreSQL, строгие пропуски, версии, expiry, JSON/CSV и локальная migration | Локальный этап выполнен |
| [12 Ускорение Visits](TASK_12_VISITS_ACCELERATION.md) | После 09/11: разность двух недельных скоростей, третья точка и evidence | 563 tests, build 0 warnings/errors; signed formula, история/expiry/capacity, legacy JSON/CSV | Локальный этап выполнен |
| [13 Google Trends import](TASK_13_GOOGLE_TRENDS_IMPORT.md) | После 06/12: ручной CSV, common context, bindings и immutable batch | 707 tests, build 0 warnings/errors; parser/API/PostgreSQL, replay/expiry/cleanup, migration локально | Локальный этап выполнен |
| [14 Search analytics](TASK_14_SEARCH_ANALYTICS.md) | После13: один explicit batch, недельные средние/delta и scores | 810 tests, build 0 warnings/errors; explicit batch/scores/provenance/expiry/capacity/legacy | Локальный этап выполнен |
| [15 External interest](TASK_15_EXTERNAL_INTEREST.md) | После 14: утверждённое среднее двух нормализованных внешних индикаторов | 836 tests, build 0 warnings/errors; domain/composition/PG/JSON/CSV/legacy | Локальный этап выполнен |
| [16 ТЗ мониторинга](TASK_16_ROBLOX_CHARTS_MONITORING.md) | Интервью и требования локального мониторинга, отдельного клиента и Linux | Основные ответы зафиксированы, задачи/ссылки/риски проверены; код не менялся | Подготовка выполнена |
| [17 Charts discovery](TASK_17_ROBLOX_CHARTS_DISCOVERY.md) | После 16: доступ, пагинация двух подборок, контекст и coverage | Реальный discovery smoke (155 Universe ID), immutable run/jobs/API/worker, bounded errors/throttle, additive 20 MiB migration и тестовый UI; после правок нужно повторить build/tests/smoke | Основной Windows smoke принят; полный регрессионный прогон ожидается |
| [18 Локальный мониторинг](TASK_18_LOCAL_MONITORING.md) | После 17: фоновый запуск, 24h/6h, follow-up 14d и retention | Start/stop/restart/scheduler/fencing, 14d и ротация через 45d без потери допустимой истории | Не начато |
| [19 Рост игр](TASK_19_ROBLOX_GROWTH.md) | После 18: политика 6h рядов, ранние результаты/1d/3d/7d, история/API | До кода определения окон/процентов; temporal/reset/coverage/PG/API/legacy | Не начато |
| [20 Механики](TASK_20_MECHANIC_MONITORING.md) | После 19 и существующего 10: описание/правила/review/агрегаты | Accepted-only, expiry, overlapping groups, denominators/median/PG/API | Не начато |
| [21 Браузерный клиент](TASK_21_MONITORING_WEB_CLIENT.md) | После API 19/20: отдельное размещение, таблица/графики/review/status | Пользовательский сценарий и визуальная проверка, доступ только через API | Не начато |
| [22 Подготовка Linux](TASK_22_LINUX_MONITORING_PORTABILITY.md) | После 18–20: перенос истории/настроек, config autostart/recovery | Disposable backup/restore/TTL/jobs и доступные Linux checks; внешний деплой отдельно | Не начато |
| [23 Жанры и рейтинги](TASK_23_ROBLOX_GENRE_DISCOVERY.md) | Отдельно от базового охвата: discovery после 17/18, рейтинги после 19; UI расширяет 21, от 20/22 не зависит | Проверить жанровые списки/coverage, dedup, genre changes, 1/3/7d API/PG; не считать каталог полным | Не начато |
| [24 Windows release](TASK_24_WINDOWS_RELEASE.md) | Независимый способ проверить 17/18/21 на Windows: publish из одного репозитория без исходников в дистрибутиве | Go unit/cross-build есть; Windows .NET publish и UI/PG acceptance ожидаются | Готов к локальной приёмке |
| [25 Каталог discovery UI](TASK_25_DISCOVERY_CATALOG_UI.md) | После 17/24: первый экран без Task 18–21, только persisted discovery | JS unit (5), Go unit/build; реальный Windows/UI smoke с PostgreSQL ожидает выполнения | Код готов к приёмке |

Независимые направления выполнялись с субагентами; переходы подтверждены проверками. Пользователь разрешил исправлять ошибки без остановок по исключению в [TASK_RULES.md](../.agents/references/TASK_RULES.md). Внешнее deployment не выполнялось.

Временные когорты/baseline реализованы в TASK 09, предложения/проверяемые связи и метки — в TASK 10. Четыре YouTube-индикатора реализованы в TASK 11, ускорение Visits — в TASK 12, ручной импорт Google Trends — в TASK 13, поисковые mean/delta и использование в scores — в TASK 14. Сводный внешний интерес реализован в TASK 15. Следующая продуктовая последовательность: competition/freshness, репрезентативная проверка качества; недостающие формулы/пороги/confidence; разрешённые доступы и реальные Redis/YouTube/Drive; безопасность и отдельно разрешённое deployment. Это открытая работа из [BACKLOG.md](../.agents/references/BACKLOG.md), а не результат завершённой локальной приёмки.

Текущий приоритет пользователя — TASK 17–22 по подготовленному ТЗ TASK 16: автоматическое обнаружение и накопление Roblox-истории. Начало накопления разрешается проверенным переходом после 18, не дожидаясь 21; перенос 22 не требует публикации клиента. Проектирование API и экранов допускает параллельную подготовку, зависимая приёмка выполняется после реализации оснований. Ранее перечисленные недостающие компоненты Opportunity сохраняются в бэклоге, но не блокируют это направление.

По дополнению пользователя жанровое обнаружение/рейтинги оформлены отдельно в TASK 23: исследование можно вести параллельно 17, базовое накопление после 18 не ждёт этого расширения. Номер 23 не устанавливает зависимость от Linux-этапа 22.
