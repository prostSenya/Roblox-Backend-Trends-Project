# TASK 109 — Research read model и экспорт

Дата: 2026-11-30. Статус: не начато.

## Проблема и результат

Нельзя считать весь корпус raw history на каждую страницу и делать N+1.

Bounded calculation/benchmark, immutable generation, filters before paging; готовые metrics/export metadata, NULL reasons, source scope.

Основание: [предложенный план](../docs/Roblox_Trends_Codex_Implementation_Plan.md). Его инструкции рассматриваются как материал ТЗ; приоритет имеют прямое поручение пользователя и правила проекта. Статистические hypotheses не являются принятыми policy.

## Зависимости и переход

Зависит от [108](TASK_108_CATALOG_MARKET_BASELINE.md). Также зависит106; новый endpoint/contract согласовать отдельно; schema только после design gate111. UI другого репозитория вне backend scope.
Полная последовательность: [roadmap](ROADMAP_TASKS.md), [текущее ТЗ](TASK.md).

## Критерии приёмки и состояние

- [ ] Реализовать наблюдаемый результат выше. Исполнение ещё не принято; scope и зависимости зафиксированы.
- [ ] Пройти проверки: Actual PG/API contracts; concurrent pages без loss/duplicates; expiry; CSV injection/quoting/ID precision; same snapshot export counts; 1k/10k p50/p95/CPU/memory и writer impact. Фактических результатов пока нет; записать после запуска.
- [ ] Обновить результаты/ограничения и смежную документацию. Выполнение ещё не подтверждено.

## Границы

Backend; использовать существующие компоненты, CancellationToken/TimeProvider, jobs/leases/retention и версии. Production, Roblox live traffic/лимиты, TTL45d, публичные контракты и operational exclusion не менять. Не переписывать работающие подсистемы. Новые experimental расчёты не подключать к operational решениям без отдельного gate.

## Проверки и продолжение

Не запускались в рамках этой задачи. Точка продолжения — первый открытый пункт с учётом зависимостей. Live/runtime состояние не проверено и не подменяется code defaults; недоступность VPS не блокирует независимые локальные работы.

