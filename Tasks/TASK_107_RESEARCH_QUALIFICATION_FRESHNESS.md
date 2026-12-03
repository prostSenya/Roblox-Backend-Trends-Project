# TASK 107 — Research qualification и свежесть

Дата: 2026-11-30. Статус: не начато.

## Проблема и результат

Legacy qualification использует шестичасовые samples и не объясняет все missing/stale случаи.

Отдельная версия research signal, time-bucket confirmation, причины и диагностика throughput snapshots. Legacy eligibility сохранена.

Основание: [предложенный план](../docs/Roblox_Trends_Codex_Implementation_Plan.md). Его инструкции рассматриваются как материал ТЗ; приоритет имеют прямое поручение пользователя и правила проекта. Статистические hypotheses не являются принятыми policy.

## Зависимости и переход

Зависит от [106](TASK_106_TEMPORAL_ANALYTICS_V2.md). После106 и baseline105; новые статусы/пороги требуют policy/contract решения; подключение к exclusion отдельное согласование.
Полная последовательность: [roadmap](ROADMAP_TASKS.md), [текущее ТЗ](TASK.md).

## Критерии приёмки и состояние

- [ ] Реализовать наблюдаемый результат выше. Исполнение ещё не принято; scope и зависимости зафиксированы.
- [ ] Пройти проверки: Burst против sustained rise; stale/mismatch/missing/zero/reset; new games; observed_not_rising против decline; отсутствие operational side effects. Фактических результатов пока нет; записать после запуска.
- [ ] Обновить результаты/ограничения и смежную документацию. Выполнение ещё не подтверждено.

## Границы

Backend; использовать существующие компоненты, CancellationToken/TimeProvider, jobs/leases/retention и версии. Production, Roblox live traffic/лимиты, TTL45d, публичные контракты и operational exclusion не менять. Не переписывать работающие подсистемы. Новые experimental расчёты не подключать к operational решениям без отдельного gate.

## Проверки и продолжение

Не запускались в рамках этой задачи. Точка продолжения — первый открытый пункт с учётом зависимостей. Live/runtime состояние не проверено и не подменяется code defaults; недоступность VPS не блокирует независимые локальные работы.

