# TASK 111 — Проектирование агрегатов и review хранения

Дата: 2026-11-30. Статус: не начато.

## Проблема и результат

Raw history дорога; долгий retention сейчас запрещён TTL45d и constraints.

Сначала design/capacity report raw/hourly/daily, expiry lineage, incremental rebuild/late data; реализация лишь после design/policy gate.

Основание: [предложенный план](../docs/Roblox_Trends_Codex_Implementation_Plan.md). Его инструкции рассматриваются как материал ТЗ; приоритет имеют прямое поручение пользователя и правила проекта. Статистические hypotheses не являются принятыми policy.

## Зависимости и переход

Зависит от [105](TASK_105_ANALYTICS_DIAGNOSTICS_BASELINE.md). Дизайн параллельно; equivalence зависит106. Сроки сверх45d, schema/cleanup/backup изменения требуют отдельного согласования.
Полная последовательность: [roadmap](ROADMAP_TASKS.md), [текущее ТЗ](TASK.md).

## Критерии приёмки и состояние

- [ ] Реализовать наблюдаемый результат выше. Исполнение ещё не принято; scope и зависимости зафиксированы.
- [ ] Пройти проверки: Design: реальные объёмы отдельно от upper bounds, tradeoffs. После approval: actual PG raw equivalence, expiry, late/duplicate/reset, retry/crash/idempotency, concurrent rebuild/rollback benchmark. Фактических результатов пока нет; записать после запуска.
- [ ] Обновить результаты/ограничения и смежную документацию. Выполнение ещё не подтверждено.

## Границы

Backend; использовать существующие компоненты, CancellationToken/TimeProvider, jobs/leases/retention и версии. Production, Roblox live traffic/лимиты, TTL45d, публичные контракты и operational exclusion не менять. Не переписывать работающие подсистемы. Новые experimental расчёты не подключать к operational решениям без отдельного gate.

## Проверки и продолжение

Не запускались в рамках этой задачи. Точка продолжения — первый открытый пункт с учётом зависимостей. Live/runtime состояние не проверено и не подменяется code defaults; недоступность VPS не блокирует независимые локальные работы.

