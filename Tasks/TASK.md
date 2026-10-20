# Текущее задание — Task 64: lifecycle model snapshot

**Статус: выполнено (2026-10-20).** Lifecycle EF-модель и generated snapshot согласованы с существующим SQL, pending changes отсутствуют. Исправлены выявленные при прогоне nullable SQL-parameter 42P08, DI/test timestamps и массовый seed capacity fixtures; assertions сохранены. Release-сборка: 0 ошибок/предупреждений; полный прогон: **993/993 без пропусков**, включая Persistence 194/194. [Задача и критерии](TASK_64_LIFECYCLE_MODEL_SNAPSHOT.md), [отчёт и TRX](../reports/2026-10-20-task64-model-snapshot-and-tests.md). Порядок red regression → mapping/snapshot → runtime corrections → проверки → итог завершён; независимые reviews, diff и ссылки прошли. Прикладные БД и исторический DDL не менялись. Общая продуктовая приёмка прежних функций остаётся отдельной; история ниже сохранена.

---

# Task 63: исправление сборки тестов — предыдущий срез

**Статус: сборка исправлена; интеграционная проверка заблокирована (2026-10-20).** Устранены 12 CS7036 после добавления deadlines/heartbeatState и 4 xUnit2031 в 7 тестовых файлах. Release-сборка решения: 0 ошибок, 0 предупреждений; discovery-тесты: 16/16. Все 14 выбранных Persistence-тестов остановлены при подготовке временной БД с `PendingModelChangesWarning`: текущая EF-модель расходится со снимком миграций. Production-код и миграции не менялись, предупреждение не подавлялось. [Конкретная задача, команды и TRX](TASK_63_TEST_BUILD_COMPATIBILITY.md). Порядок выполнен до интеграционного блокера; следующий шаг — отдельное согласование EF-модели и миграций. Review без замечаний, diff и ссылки проверены. Общая приёмка прежних задач остаётся открытой; их история ниже сохранена.

---

**Срез 2026-10-20 — Tasks 50/51/56, operator hints + measurement freshness:** добавлены expiring декларации ожидаемых ролей (не аттестация launcher, `missing` не выводится), новый bounded read API `GET /api/v1/monitoring/measurements/freshness` с настоящими timestamps CCU/Visits и отдельной контрольной точкой Scheduler. Нет новых alert rules, миграций или изменения workers. Source-only, build/PG/tests отложены. [Описание](../TASK50_56_EXPECTED_FRESHNESS_README.md).

## Task 50 — независимый heartbeat workers (2026-10-20)

**Статус: код подготовлен, приемка отложена.** Producer для постоянных workers и read-only runtime API с фактическими heartbeat `running/stale/stopped` (missing — только unknown без host inventory), цикл vs полезная работа и 45d PostgreSQL retention. EF/deploy migration подготовлена. Task 56 alerts не расширены автоматически, Scheduler/WinForms/server не затронуты. Build/test/PG не запускались. [Task 50](TASK_50_MONITORING_PROCESS_HEALTH.md) · [описание](../TASK50_WORKER_HEARTBEAT_README.md).

# Текущее задание — Tasks 50–56, backend диагностика

**Статус: в работе, исходники подготовлены, общая интеграционная приёмка отложена по решению пользователя.**

**Срез 2026-10-20, Task 56 phase 3:** подготовлен явно включаемый автоматический evaluator в существующем scheduler-процессе: `Worker:Alerts:Enabled=true`, период 60–3600с (по умолчанию 300с), независим от создания jobs, manual `alerts_once` сохранён. Миграций нет, build/PG/runtime пока не проверялись. [Описание](../TASK56_AUTOMATIC_ALERT_EVALUATOR_README.md).

**Предыдущий срез, Task 56 phase 2:** подготовлен heartbeat incident evaluator по уже сохранённым Task 50 worker instances: stale 90s, open/confirm/resolve по тому же instanceId, новый nullable worker-scope в схеме и local API-фильтры. Нужна миграция `20261020235500_WorkerHeartbeatIncidents`; тесты и build не запускались. [Описание](../TASK56_WORKER_HEARTBEAT_INCIDENTS_README.md).

Главная цель: достоверно отвечать, что реально произошло в сборе/очереди/каталоге и почему, не выдавая отсутствие сигналов за исправное состояние. WinForms и серверный перенос — параллельно.

- [Task 50 — Process Health](TASK_50_MONITORING_PROCESS_HEALTH.md): минимальный local API, worker heartbeat подготовлен, требуется приёмка.
- [Task 51 — Catalog Coverage](TASK_51_MONITORING_CATALOG_COVERAGE.md): первое read-only покрытие; first-measurement и полноценные окна ещё открыты.
- [Task 52 — Job Queue](TASK_52_MONITORING_JOB_QUEUE.md): подготовлены локальные API очереди/сводки; нет runtime/remote-auth приёмки.
- [Task 53 — Monitoring Event Feed](TASK_53_MONITORING_EVENT_FEED.md): подготовлены DB-триггеры, миграция, feed API и retention; проверка сборки/БД/cursor concurrency и WinForms не завершена. [Описание](../TASK53_MONITORING_EVENT_FEED_README.md).
- [Task 54 — Monitored Games Table](TASK_54_MONITORED_GAMES_TABLE.md): подготовлен bounded local read API с фильтрами, курсором и ростом 1/3/7d; строгие snapshots/достаточность фильтра/PG приёмка открыты. [Описание](../TASK54_MONITORED_GAMES_README.md).
- [Task 55 — Game Growth Visualization](TASK_55_GAME_GROWTH_VISUALIZATION.md): backend Growth Card API + chart data подготовлены; WinForms rendering, PG/HTTP и приёмка открыты. [Описание](../TASK55_GAME_GROWTH_CARD_README.md).
- [Task 56 — Monitoring Alerts](TASK_56_MONITORING_ALERTS.md): подготовлен manual evaluator jobs + stale heartbeat instances и миграция; опциональный авто-evaluator подготовлен, host-attested expected roles/обязательные measurement due/quota/PG/WinForms открыты. [Описание](../TASK56_MONITORING_ALERTS_README.md).

**Обязательный gate:** применить миграции Task 20 и Task 53 к тестовой PostgreSQL, затем проверить компиляцию, API, transactional rollback, ретенцию и cursor concurrency. Пока по просьбе пользователя тесты и build не запускаем.

**Текущая точка 2026-10-20:** Task 56 первая backend-фаза подготовлена в исходниках, общая приёмка Tasks 50–56 и правила ожидаемых ролей/свежести данных открыты. Автоматический evaluator добавлен только как opt-in и пока не проверен в runtime. Тесты и сборка отложены по просьбе пользователя.

**Срез 2026-10-20, joint Tasks 50/56:** В одном патче реализован отдельный opt-in .NET supervisor (прямой владелец порождённых дочерних workers, fresh owner proof, строгое `missing`) и opt-in контроль новых расписанных collection jobs (сохраняемый due contract, только completed-job отсутствие квалифицированных CCU/Visits). Добавлены два правила alert и миграция `20261021010000_SupervisorAndObservationDeadlines`, но Go launcher не модифицирован. Ни компиляции, ни тестов, ни PostgreSQL миграций/runtime не было. [Описание](../TASKS50_56_SUPERVISOR_AND_DUE_CONTRACTS_README.md).
