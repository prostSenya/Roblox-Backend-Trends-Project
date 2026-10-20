# Task 18/A — Charts monitoring scheduler, первый программный срез

Дата: 2026-10-19. Статус: **код внесён, .NET/PostgreSQL/Windows не проверены; полная Task 18/A не принята**.

## Реализовано в исходниках

- Scheduler меняет старое ошибочное `5min = sample slot` на фиксированный UTC цикл: один Charts discovery в текущие сутки и максимум один collection-job для одного Universe ID на текущие 6 часов. Только текущий слот, без фиктивного backfill. Старые manual jobs и legacy discovery не заменяются.
- Добавление Universe ID в мониторинг происходит только из immutable legacy Charts `top-trending`/`up-and-coming`, при наличии завершённой discovery job. Другие источники ещё не подключены (Task 18/B); одна игра в обеих подборках = одно задание сбора.
- PostgreSQL advisory-lock на одну итерацию scheduler и детерминированные идентификаторы заданий подавляют повторные старты конкурирующих scheduler и повторное выполнение одного слота. Данные tracking и создание jobs фиксируются одной транзакцией.
- Tracking snapshots — независимые сохранённые строки с TTL ≤45 суток, копируются в **новую** строку примерно раз в 30 суток; срок старых не продлевается. GameObservations и Games остаются независимыми от жизненного цикла tracking (нет FK). Cleanup удаляет истёкшие tracking snapshots.
- Поскольку Charts срезы всегда `CanConfirmAbsence=false`, даже полный доступный Charts run **не доказывает** исчезновение. Система не прекращает наблюдение без достаточного доказательства и отражает unknown после 14 дней с момента последнего подтверждения. Это консервативная реализация, а не доказательство присутствия игры или обещание вечного 6h SLA.
- Защитный предел активных Charts-tracked игр 1000; если новый состав выше, overflow не включается в замеры и отражается через `CapacityReached`. Этот технический предел требует продуктового решения; он **не** применяется к retained discovery catalog и не является критерием популярности.
- API `GET /api/v1/monitoring/charts/status` — текущий/следующий UTC слот, версия планирования, число отслеживаемых/unknown игр, queued/failed и время последнего завершения Roblox collection/discovery. Не выдаёт притворный результат 1/3/7 day growth.
- `scripts/Manage-ChartsMonitor.ps1 -Action start|stop|status` — локальный Windows supervisor для четырех ролей (API, collection, scheduler, cleanup); не управляет посторонними PID, проверяет DB readiness и loopback bind. Пользователь должен сам вызвать `start`; никаких служб/автозапуска.
- Миграция `20261019200000_RobloxChartsMonitoring`, обновлённый `deploy.sql`, PG-тесты на дедуп, bootstrap, отсутствие синтетических слотов и retention rotation.

## Не закрыто

- Невыполненная проверка компиляции, PostgreSQL migration, тестов на Windows и live 6h расписания; сценарии Test-ProcessRecovery и процессной конкуренции требуют реального запуска. В этой среде нет `dotnet`/`psql`.
- Отдельное `last_success`, `lag/errors` по **каждой игре и каждому слоту**, текущая полная глубина доступных страниц/coverage, приоритетная глобальная квота 29, раздельное измерение quota/deferred — пока отсутствуют. Status API агрегатный.
- Подтверждение отсутствия в **обеих** подборках без `CanConfirmAbsence` принципиально неосуществимо из текущего Explore API; прекращение после 14 суток намеренно невозможно. Нужна новая проверенная полнота/политика; иначе рост списка ограничивается capacity guard.
- Долгий простой свыше 45 дней может уничтожить последние tracking snapshots и соответствующую исходную evidence; indefinite recovery из пустой БД не гарантирована. Для полноценного 18/A нужна отдельная проверка долговременного state/incarnation и поведение на границе retention.
- Действующий RobloxChartsLimiter in-process, не объединён с PostgreSQL budget Task 29; общий HTTP лимит пока не гарантирован.
- Task 18/B и Task 19 (growth, reserve, Search/recommendation handoff) не выполнялись.

## Проверка после распаковки патча

1. Сохранить резервную копию БД; выполнить `scripts/Apply-LocalMigrations.ps1` либо управляемый `deploy.sql` до запуска scheduler.
2. `scripts/Test-ChartsMonitoring.ps1` (создаёт тестовую временную БД); отдельно UI tests и прежние Task 17/23/A tests.
3. Только затем `pwsh -File scripts/Manage-ChartsMonitor.ps1 -Action start` и `pwsh -File scripts/Manage-ChartsMonitor.ps1 -Action status`.
4. Проверить `GET http://127.0.0.1:5167/api/v1/monitoring/charts/status`, `jobs` и `game_observations`: отсутствие дублей Universe ID на слот, один текущий слот после restart, новый слот через 6 часов, реальный CCU/Visits и failures.
5. `pwsh -File scripts/Manage-ChartsMonitor.ps1 -Action stop` завершает исключительно сохранённые подтверждённые процессы. Критерии Task 18/A требуют долгих эксплуатационных проверок отдельно.
