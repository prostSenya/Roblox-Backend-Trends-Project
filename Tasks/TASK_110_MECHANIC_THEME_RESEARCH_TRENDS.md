# TASK 110 — Тренды механик и тематик

Дата: 2026-11-30. Статус: не начато.

## Проблема и результат

Current accepted labels не являются историческим membership; display names не доказывают независимость.

Reuse classification/evidence/label trend flow; fixed cohort, mean/relative growth, creators, concentration, mechanic×theme, explicit current-membership history.

Основание: [предложенный план](../docs/Roblox_Trends_Codex_Implementation_Plan.md). Его инструкции рассматриваются как материал ТЗ; приоритет имеют прямое поручение пользователя и правила проекта. Статистические hypotheses не являются принятыми policy.

## Зависимости и переход

Зависит от [108](TASK_108_CATALOG_MARKET_BASELINE.md). Также106, новые data fields109 при необходимости; inventory можно параллельно. Новые AI/provider расходы и policy отдельно.
Полная последовательность: [roadmap](ROADMAP_TASKS.md), [текущее ТЗ](TASK.md).

## Критерии приёмки и состояние

- [ ] Реализовать наблюдаемый результат выше. Исполнение ещё не принято; scope и зависимости зафиксированы.
- [ ] Пройти проверки: Multi-label overlap; no duplicates внутри группы; changing membership; unknown metadata; same owner/different name; megahit; missing; ручная calibration разрешённых примеров отдельно. Фактических результатов пока нет; записать после запуска.
- [ ] Обновить результаты/ограничения и смежную документацию. Выполнение ещё не подтверждено.

## Границы

Backend; использовать существующие компоненты, CancellationToken/TimeProvider, jobs/leases/retention и версии. Production, Roblox live traffic/лимиты, TTL45d, публичные контракты и operational exclusion не менять. Не переписывать работающие подсистемы. Новые experimental расчёты не подключать к operational решениям без отдельного gate.

## Проверки и продолжение

Не запускались в рамках этой задачи. Точка продолжения — первый открытый пункт с учётом зависимостей. Live/runtime состояние не проверено и не подменяется code defaults; недоступность VPS не блокирует независимые локальные работы.

