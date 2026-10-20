> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# Task 48 — планирование discovery и сквозной мониторинг

Статус: выполнено, 2026-10-19.

Проблема: daily scheduler обновляет только legacy Charts; genre-only сбор требует candidate opt-in и не покрыт сквозным worker-тестом. Ожидается идемпотентное суточное обновление обоих текущих Charts discovery и доказанный путь scheduler → queue → collection → history на временной БД.

- [x] Подтверждены отдельные legacy/candidate контуры, лимит 8 candidate jobs за tick и общий HTTP budget; Search/Recommendations не включаются.
- [x] Новый daily legacy+genre тест упал до правки на отсутствии GenreJobType (daily-discovery-red-code.trx); начальные инфраструктурные/сборочные препятствия устранены отдельно, не выдавались за этот RED.
- [x] Добавлена daily genre job с отдельным стабильным ID в прежней транзакции; legacy IDs/PolicyVersion и public contracts не менялись. Restart и пропуски дней не создают backfill.
- [x] Сквозной AutomaticMonitoringTests запускает настоящие scheduler/collection loops с fake sources на temporary PostgreSQL: legacy и genre discovery, жанровая игра300 вне Charts tracking, реальные jobs/CCU/Visits history, restart/dedup и следующий шестичасовой слот. Worker reference изолирован extern alias, чтобы не конфликтовали Program типов API и Worker.
- [x] Полный Release PostgreSQL-прогон: 190/190 прошли, 0 failed/skipped, код0 (29с); monitoring-persistence.trx в artifacts/verification/task48-monitoring. Новых policy thresholds/миграций нет. Существующее xUnit2031 не менялось.

Связи: [47](TASK_47_AUTOMATIC_MONITORING_RUNTIME.md) — роли release; [49](TASK_49_AUTOMATIC_MONITORING_ACCEPTANCE.md) — live-проверка; [roadmap](ARCHIVE_ROADMAP_BEFORE_AUDIT_2026_10_20.md#automatic-monitoring-acceptance). Миграции, policy thresholds и новые источники не меняются. Временные тестовые данные не выдаются за историю пользовательской базы. Точка продолжения — RED/правка/сквозная проверка.
