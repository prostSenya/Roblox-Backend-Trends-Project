# TASK 115 — Production Diagnostics

2026-12-02. Статус — локальный этап и fallback готовы, эксплуатационный этап остановлен из-за отсутствия действующего доступа. Аудит 114 принят владельцем.

Критерии приёмки — два сопоставимых read-only среза VPS, разделение состояний очереди, проверяемая локализация причин Discovery и Qualification, разложение роста БД, отчёт и приоритизация. Сохраняются текущие схема, retention, конфигурация, HTTP budget и operational policies.

- [x] Сравнить три исторические выгрузки. Установлены одинаковый набор 3309 игр, отсутствие видимого сдвига последних discovery origins и рост очереди collection на 6049 записей. [Очередь](../docs/audit/queue-throughput-analysis.md)
- [x] Воспроизвести Q-07. Три теста PostgreSQL прошли, включая локальное подтверждение потери видимости и eligibility после expiry Search-плана. [Discovery](../docs/audit/discovery-pipeline-status.md)
- [x] Локализовать общий обрыв записи qualification во времени. Последняя запись для discovery cohort — 28 ноября 18:32:31 UTC, точный блокирующий этап требует данных VPS. [Qualification](../docs/audit/qualification-root-cause.md)
- [x] Подготовить fallback и семь итоговых материалов. Локально прошли все 22 SQL probes мигрированной PostgreSQL, CLI и allowlist. Production host collector ждёт первого запуска. [Сводка и инструкции](../docs/audit/production-diagnostics-summary.md)
- [x] Подготовить отдельный [TASK 122](TASK_122_ADAPTIVE_MONITORING.md) и проверить прореживание существующей истории. Включение tiered monitoring ждёт независимой приёмки и измерений бюджета.
- [ ] Получить два свежих среза. Временный доступ TASK 113 отозван, и новая сессия недоступна. Остались effective flags/release, disk/inode/WAL, CPU/RAM/I/O/cgroup, состав runnable backlog, фактические throughput/permit share, потери origin, состояние cleanup и триггер остановки writer. Сравнение исторических метрик перечислено в [JSON](../docs/audit/production-diagnostics-metrics.json).

Связи — принятый [TASK 114](TASK_114_BACKEND_AUDIT.md), [roadmap](ROADMAP_TASKS.md), результаты 113 как исторический источник. Следующая точка — согласованный запуск сборщика и рассмотрение результатов 115 перед 116–123.
