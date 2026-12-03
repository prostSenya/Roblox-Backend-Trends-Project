# TASK 112 — Интеграция, калибровка и локальная поставка

Дата: 2026-11-30. Статус: не начато.

## Проблема и результат

Синтетические unit tests и прежний short smoke не доказывают production readiness.

Scoped full regression, realistic PG load with writers, permitted calibration corpus; reproducible package/runbook; live отдельно.

Основание: [предложенный план](../docs/Roblox_Trends_Codex_Implementation_Plan.md). Его инструкции рассматриваются как материал ТЗ; приоритет имеют прямое поручение пользователя и правила проекта. Статистические hypotheses не являются принятыми policy.

## Зависимости и переход

Зависит от [109](TASK_109_RESEARCH_READ_MODEL_EXPORT.md). Все принятые105–110 и утверждённый scope111; внешние deployment/WinForms и production gates отдельно. TASK78 calibration не закрывается автоматически.
Полная последовательность: [roadmap](ROADMAP_TASKS.md), [текущее ТЗ](TASK.md).

## Критерии приёмки и состояние

- [ ] Реализовать наблюдаемый результат выше. Исполнение ещё не принято; scope и зависимости зафиксированы.
- [ ] Пройти проверки: Build/unit/PG/API/Contracts; regressions103/93/94/99; weekend/spike/gap/cohort scenarios; 1k/5k/10k memory/time/concurrency/export; compatibility matrix и local backup/restore. Фактических результатов пока нет; записать после запуска.
- [ ] Обновить результаты/ограничения и смежную документацию. Выполнение ещё не подтверждено.

## Границы

Backend; использовать существующие компоненты, CancellationToken/TimeProvider, jobs/leases/retention и версии. Production, Roblox live traffic/лимиты, TTL45d, публичные контракты и operational exclusion не менять. Не переписывать работающие подсистемы. Новые experimental расчёты не подключать к operational решениям без отдельного gate.

## Проверки и продолжение

Не запускались в рамках этой задачи. Точка продолжения — первый открытый пункт с учётом зависимостей. Live/runtime состояние не проверено и не подменяется code defaults; недоступность VPS не блокирует независимые локальные работы.

