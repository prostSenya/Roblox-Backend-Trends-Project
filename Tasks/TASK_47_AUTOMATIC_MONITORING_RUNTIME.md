> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# Task 47 — автоматический запуск ролей мониторинга

Статус: выполнено, 2026-10-19.

Проблема: release Go-лаунчер запускает только API и collection; scheduler отсутствует, плановые задания не создаются. Ожидается запуск API, collection, scheduler и cleanup одним лаунчером с единым завершением дочерних процессов и единым бюджетом Roblox.

- [x] Read-only диагностика подтвердила готовый API, 513 кандидатов (466 genre), trackedGames=0, отсутствие scheduler в коде и процессах.
- [x] Добавлены supervised collection/scheduler/cleanup, запускаемые после readiness API; отдельные logs, прежний Windows Job Object сохраняет владение и остановку детей.
- [x] Packaged launcher включает candidate monitoring/shared budget, явные opt-out сохраняются; backend defaults не менялись. Неверные bool и catalog=true/budget=false отклоняются до запуска.
- [x] Go-тесты порядка запуска/ошибок/общих flags/приоритета БД пройдены (10 top-level), новый launcher win-x64 собран Go 1.27.2 из официального архива с проверкой SHA256. Явный connection.json выбирается до portable state, чтобы сохранить текущую рабочую БД5432.
- [x] RELEASE_README/ONE_CLICK_README/INFRASTRUCTURE обновлены, launcher и API/worker опубликованы и после явного подтверждения пользователя установлены в текущий release. API, collection, scheduler и cleanup работают на прежней БД5432. Архитектурное основание — ADR-0015.

Связи: [48](TASK_48_AUTOMATIC_MONITORING_PIPELINE.md) — backend-планирование и сквозная проверка; [49](TASK_49_AUTOMATIC_MONITORING_ACCEPTANCE.md) — локальный запуск и фактические измерения; [roadmap](ARCHIVE_ROADMAP_BEFORE_AUDIT_2026_10_20.md#automatic-monitoring-acceptance). Проверка реальных наблюдений продолжается в 49. Внешний deployment и клиентский redesign не входят в объём.
