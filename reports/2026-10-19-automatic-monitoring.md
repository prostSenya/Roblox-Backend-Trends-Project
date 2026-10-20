# Автоматический мониторинг — Tasks 47–49

Локальный release обновлён с согласия пользователя. API, collection, scheduler и cleanup работают на прежней базе PostgreSQL 17 / порт 5432. Автоматический discovery создаёт новые задания, реальные CCU/Visits/favorites сохраняются, история доступна через API. Полноценная оценка роста требует дальнейшего накопления данных.

## Причины исходного состояния

1. Go launcher запускал только API и collection. Сборщик не создаёт периодические задания, поэтому trackedGames/pending оставались 0.
2. Жанровые игры обслуживаются отдельным candidate monitoring; его opt-in и общий HTTP budget не были включены. `trackedGames` — legacy-контур, не число всего каталога.
3. Суточный scheduler ставил только legacy discovery. Для обновления genre origins в пределах 45 дней хранения требовалось добавить genre discovery.
4. Одновременно присутствовали connection.json (рабочая БД 5432 с 513 кандидатами) и portable dev-state.json (тестовый 55432 без прикладной схемы). Явная конфигурация теперь имеет приоритет над portable; environment остаётся первым.

## Изменения

- Go launcher проверяет готовность API/схемы, затем запускает collection, scheduler, cleanup под общим Windows Job Object. Все процессы получают одну БД и shared budget; отдельные логи сохраняются в `%LOCALAPPDATA%/RobloxTrends/logs`.
- У packaged local launch defaults candidate monitoring/shared budget=true; явные opt-out поддерживаются, несовместимая конфигурация завершается ошибкой до действий с БД. Backend defaults для отдельного host не менялись. Границы local runtime и экспериментальная policy сохранены.
- PostgresChartsMonitoring ставит по одной stable-ID daily job для legacy и genre. Legacy IDs/PolicyVersion/шестичасовые measurement IDs сохранены. Restart и пропущенные дни не создают synthetic backfill.
- Сквозной PostgreSQL-тест запускает настоящие TrendWorker loops с offline sources, проверяет два слота, restart/dedup и genre-only историю отдельно от legacy tracking.
- Инструкции релиза, инфраструктура и [ADR-0015](../.agents/references/ARCHITECTURE_LOG.md#adr-0015) актуализированы. Изменений schema/порогов роста/Search/Recommendations нет.

## Проверки

| Проверка | Результат |
| --- | --- |
| Новый daily-genre regression до production-правки | RED: GenreJobType отсутствовал |
| Полный Release PostgreSQL после правки | 190/190, 0 failed/skipped, код 0, без cleanup errors |
| Go launcher | 10 top-level tests passed; win-x64 EXE собран |
| API и worker publish | Release / win-x64 / self-contained / single-file: успешно |
| Независимый review | Launcher configuration/lifecycle и daily scheduling/offline loop test — без замечаний |
| Рабочая БД | Сохранена native 5432/roblox_trends; секреты и история не переносились в пакет |

Предыдущие 717 unit и 10 PostgreSQL export не перезапускались: их production-контуры не менялись. Существующее предупреждение xUnit2031 в DiscoveryWorkQueueTests.cs:103 не исправлялось. Ссылки документов и scoped whitespace-проверка затронутых файлов пройдены; широкая проверка всего накопленного diff также показала старое смешение отступов в нетронутом deploy.sql, которое не исправлялось в этом поручении.

## Фактический runtime

До обновления: API ready, 513 кандидатов (466 с жанровым происхождением), 0 tracking/measurement jobs/observations. Исходные JSON сохранены.

Первая команда остановки/обновления была отклонена automatic approval review (`blocked by policy`, без подробностей). После явного ответа пользователя «Да, перезапусти приложение» выполнена проверка пути/PID старого owner 8312; обновлены только его release-процессы. Старые бинарники сохранены в `artifacts/verification/task49-rollback`. Настройки/пароли не менялись.

Новый launcher PID 28456; API 11408, collection 25424, scheduler 18216, cleanup 7164. Логи подтверждают ту же БД 5432, readiness и общий budget/catalog=true. Первый tick: 152 legacy tracked, 152 новых Charts measurements + 8 candidate jobs. Catalog tick рассмотрел 32 due candidates (3 Charts-owned, 21 deferred); ограничения сохранены.

Контрольный SQL-снимок 19.10.2026 20:24:59 UTC+05:00:

- Каталог автоматически обновлён до 542 кандидатов.
- 15 игр получили по 3 реальные метрики: CCU, Visits, favorites; 45 наблюдений.
- 15 collection jobs завершены, 145 ещё queued/running, 0 failed.
- Daily legacy и genre discovery успешно завершены. Итоговое количество genre jobs за день включает ранее созданный ручной запуск; stable-ID automated daily job одна, как доказано regression-тестом.
- API истории для Universe 5578556129: CCU 54647, Visits 2087337043, timestamp `2026-10-19T15:24:59.104092Z`; совпадает с реальными сохранёнными наблюдениями. Это одна точка, не доказанный тренд роста.

Повторный пятиминутный tick также выполнен в работающем приложении: Charts tracking вырос до 163 после свежего discovery; добавлены 11 замеров только для новых legacy-игр и ещё 8 candidate jobs. Прежние 152 Charts jobs повторно не создавались. SQL-снимок 20:28:38 UTC+05:00 подтвердил 179 collection jobs для 179 различных Universe IDs: 58 завершены, 121 queued/running, 0 failed; 58 измеренных игр и 174 реальных наблюдения. Candidate monitoring включён, 16 active кандидатов; legacy Charts-owned учитываются отдельно.

Артефакты второго tick: [SQL-сводка](../artifacts/verification/task49-runtime/second-tick-summary.json), [сообщения scheduler](../artifacts/verification/task49-runtime/scheduler-ticks.txt). Мониторинг оставлен работающим в фоне. Числа продолжают меняться; снимки приведены с временем, не как фиксированное состояние всего каталога.

## Ограничения и следующие наблюдения

Первая очередь ограничена HTTP budget 24 requests/min, минимум 2500 ms между разрешёнными попытками; на игру текущий handler делает два запроса. Candidate scheduler добавляет максимум 8 jobs за пятиминутный tick, поэтому охват каталога не мгновенный. HTTP 429/Retry-After и временная недоступность источника приводят к deferral/retry, не к фиктивному нулю.

Само приложение должно оставаться запущенным, компьютер — включённым. Windows Service/автозапуск ОС не добавлены. Рост вычисляется по реальной истории на чтении API и due ticks candidate monitoring; недостаток наблюдений остаётся unknown/undetermined. Многодневная live-калибровка, реальный следующий шестичасовой слот и оценка всех 542 игр не объявляются выполненными по первому запуску. Эти переходы покрыты offline-тестом отдельно от live-данных.

Артефакты: [PostgreSQL TRX](../artifacts/verification/task48-monitoring/monitoring-persistence.trx), [RED TRX](../artifacts/verification/task48-monitoring/daily-discovery-red-code.trx), [runtime SQL snapshot](../artifacts/verification/task49-runtime/database-summary.json), [CCU history](../artifacts/verification/task49-runtime/history-ccu.json), [Visits history](../artifacts/verification/task49-runtime/history-visits.json), [статус Charts](../artifacts/verification/task49-runtime/after-charts-status.json), [статус кандидатов](../artifacts/verification/task49-runtime/after-candidates-status.json), [qualification](../artifacts/verification/task49-runtime/after-candidates-qualification.json), [владелец процесса](../artifacts/verification/task49-runtime/owner.json), [SHA256 пакета](../artifacts/verification/task49-runtime/package-sha256.json).
