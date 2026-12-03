# TASK 105 — Диагностика и качество исторических данных

Дата: 2026-11-30. Статус: локальный диагностический срез выполнен и проверен; полный runtime baseline открыт.

## Проблема и результат

103/104 подтверждают только короткий historical smoke; cadence и причины undetermined требуют измерений.

Аудит → bounded read-only diagnostics/экспорт CCU и Visits → disposable PG fixtures. Никаких live запросов.

Основание: [предложенный план](../docs/Roblox_Trends_Codex_Implementation_Plan.md). Его инструкции рассматриваются как материал ТЗ; приоритет имеют прямое поручение пользователя и правила проекта. Статистические hypotheses не являются принятыми policy.

## Зависимости и переход

Зависит от [104](TASK_104_STATISTICS_SCHEDULING_DELIVERY.md). Завершение локальных fixtures и документирование отсутствующего runtime evidence разрешают 106; live baseline остаётся отдельным gate.
Полная последовательность: [roadmap](ROADMAP_TASKS.md), [текущее ТЗ](TASK.md).

## Критерии приёмки и состояние

- [x] Сверить исходники и прежние TASK/ROADMAP: [аудит](../docs/ANALYTICS_PLAN_AUDIT.md) фиксирует data flow, comparable/catalog predicates, defaults и границы historical evidence104.
- [x] Получить исходную regression: legacy32/32 и промежуточный main920/920 PASS; итоговый main956/956 PASS после106. [Команды и ограничения](../docs/ANALYTICS_IMPLEMENTATION_CHECKS.md); количества overlapping suites не суммируются.
- [x] Реализовать безопасное чтение и JSON export: `PostgresAnalyticsDiagnostics`, `tools/AnalyticsDiagnostics`, 1..10 IDs/14d/50000 rows, RR READ ONLY, timeout/cancellation, atomic output. Snapshot/catalog freshness и strict comparable observation predicates раздельны. [Запуск и состав](../docs/ANALYTICS_DIAGNOSTICS.md).
- [x] Пройти actual PG проверки:6/6 PASS,0skip; missing/stale/version mismatch/expiry, пять fixture IDs, нули/missing, источники/units/scope/windows/future/late persistence, median/boundaries, cancellation и50001 capacity fail closed; actual SELECT plain EXPLAIN JSON и индексы доступны. Ненулевой PG fixture даёт V2 mean4000. CLI build0/0 и usage/no-connection smoke PASS.
- [x] Обновить результаты и ограничения: runbook/audit/checks, TASK/roadmap/BACKLOG и ADR-0037. Первый расширенный suite4PASS/2FAIL и fixture corrections сохранены в отчёте, не скрыты.
- [ ] Получить фактическую историю пяти production игр и сверить названия: production read не разрешён этим локальным исполнением; операторские команды готовы. Synthetic IDs проверяют механизм, не доказывают данные указанных игр.
- [ ] Полный corpus baseline: retained depth, full-catalog freshness/mode ratios, global oldest due, longitudinal table growth и application cleanup success. Нужны отдельное разрешённое runtime evidence и репрезентативные замеры; current selected-ID summary и системные estimates не выдаются за весь каталог.

## Границы

Backend; использовать существующие компоненты, CancellationToken/TimeProvider, jobs/leases/retention и версии. Production, Roblox live traffic/лимиты, TTL45d, публичные контракты и operational exclusion не менять. Не переписывать работающие подсистемы. Новые experimental расчёты не подключать к operational решениям без отдельного gate.

## Проверки и продолжение

Локальный gate105→106 пройден: actual PostgreSQL fixtures и воспроизводимый экспорт/quality evidence получены. Технический baseline подтверждает работу механизма, а не текущую production cadence. Продолжение локального расчёта — [106](TASK_106_TEMPORAL_ANALYTICS_V2.md). Для полного105 остаются два явно открытых runtime пункта выше; ни VPS, ни Roblox API не вызывались.

