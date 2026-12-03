# TASK 106 — Средние CCU по времени и соседние окна

Дата: 2026-11-30. Статус: локальный вычислительный срез выполнен; calibration и публичная интеграция отдельно.

## Проблема и результат

Обычное SampledMean зависит от плотности замеров; legacy point-to-point не сравнивает средние.

Отдельный deterministic calculator V2 с явным cadence profile, partial quality, adjacent 24h/3d/7d и Visits rate; сохранение legacy.

Основание: [предложенный план](../docs/Roblox_Trends_Codex_Implementation_Plan.md). Его инструкции рассматриваются как материал ТЗ; приоритет имеют прямое поручение пользователя и правила проекта. Статистические hypotheses не являются принятыми policy.

## Зависимости и переход

Зависит от [105](TASK_105_ANALYTICS_DIAGNOSTICS_BASELINE.md). После локального baseline105; policy thresholds experimental, operational подключение запрещено. Результат pure и actual PG должны совпасть.
Полная последовательность: [roadmap](ROADMAP_TASKS.md), [текущее ТЗ](TASK.md).

## Критерии приёмки и состояние

- [x] Подтвердить проблему legacy: code audit показывает арифметический SampledMean; отдельный V2 не меняет legacy API/qualification/exclusion.
- [x] Воспроизвести density bias на настоящем legacy path: behavioral RED1FAIL, expected4000/actual8857.142857…; после characterization старое поведение сохранено, V2 возвращает4000.
- [x] Реализовать pure `TemporalCcuCalculator` и `TemporalVisitsCalculator` на существующем GrowthPoint. Явный profile/version, bounded carry, half-open CCU windows, partial/complete/reasons, adjacent CCU mean и Visits rates. Никакого operational подключения.
- [x] Пройти37 новых temporal cases: 18h×2000+6h×10000=4000, oversampling invariance, duplicate/conflict/invalid, zero/missing, future/as-of, carry/coverage частей/stale, boundaries, 6h/DST, adjacent24h/3d/7d, coarse против5min, short history, numeric overflow; Visits exact boundaries/reset/irregular cadence/zero/neighboring rates. Final37/37 PASS0skip; предыдущий совместный прогон60/60 (28 новых+32 legacy) также PASS.
- [x] Проверить PostgreSQL equivalence после baseline105:6 actual-PG fixtures PASS, в том числе неравномерная история18h/6h даёт4000 и coverage1;16 legacy PG growth/catalog/scheduler tests PASS.
- [x] Сделать локальный запуск доступным: diagnostics CLI с optional explicit profile выводит mean6h и adjacent24h/3d/7d CCU с quality. [Инструкция](../docs/ANALYTICS_DIAGNOSTICS.md), [семантика](../docs/TEMPORAL_ANALYTICS_V2.md), [проверки](../docs/ANALYTICS_IMPLEMENTATION_CHECKS.md).
- [x] Обновить результаты и ограничения: TASK/roadmap/BACKLOG, ADR-0037 и runbooks; прочие веса/v7/Contracts/retention не менялись.
- [ ] Calibration на permitted real corpus, согласованный публичный research consumer и отдельный same-weekday показатель. Это следующие gates107/109/112; существующие API не заменялись. Exact-edge Visits консервативен: отсутствие реального endpoint означает insufficient, не fabricated delta.

## Границы

Backend; использовать существующие компоненты, CancellationToken/TimeProvider, jobs/leases/retention и версии. Production, Roblox live traffic/лимиты, TTL45d, публичные контракты и operational exclusion не менять. Не переписывать работающие подсистемы. Новые experimental расчёты не подключать к operational решениям без отдельного gate.

## Проверки и продолжение

Local gate105 пройден; pure calculations, JSON preview и actual PG parity проверены. До расширения Visits сравнения полный main947/947 PASS; после9 дополнительных tests финальный full main956/956 PASS0skip,13s. Результаты сохранены в общем отчёте. Новые thresholds остаются explicit draft profiles; это техническая корректность, не доказанная predictive/calibration accuracy. Для дальнейшего research сигнала — [107](TASK_107_RESEARCH_QUALIFICATION_FRESHNESS.md), когорты — [108](TASK_108_CATALOG_MARKET_BASELINE.md), публичное чтение/export — [109](TASK_109_RESEARCH_READ_MODEL_EXPORT.md).

