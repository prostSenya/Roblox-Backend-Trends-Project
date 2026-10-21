# TASK 78 — Продуктовая аналитическая политика и калибровка

Дата: 2026-10-21. **Статус: в работе; v7 pilot принят пользователем, representative calibration ещё открыта.** Родитель — [TASK](TASK.md), порядок — [ROADMAP_TASKS](ROADMAP_TASKS.md).

## Проблема

Исходные пробелы definitions/phase thresholds закрыты принятой и реализованной v7 pilot policy. Осталась проверка качества на репрезентативных реальных примерах с независимыми reviewer; 22 синтетических граничных примера доказывают выполнение формул, но не их практическую точность. До этой приёмки API/UI/export сохраняют experimental/not_validated.

## Ожидаемый наблюдаемый результат

Согласованные определения входов, cohorts, нормализации, достаточности, независимости источников, фаз/аномалий и агрегации с эталонными примерами и методикой репрезентативной проверки.

Тип остатка: **Решения и методология до кода; формулы/пороги не выдумывать.**

## Границы

Сохранить утверждённые веса и прежние algorithm versions. Определить продуктовые решения и объём социальных форматов/ниш; не внедрять новый generic engine и не объявлять эвристический research результат вероятностью успеха.

## Критерии и объяснённый чек-лист

- [x] **Составить реестр решений.** [Policy proposal](../docs/ANALYTICS_POLICY_PROPOSAL.md) сопоставляет design/source и пробелы для Competition/Freshness/Confidence/phase/anomaly/aggregation/social taxonomy; принятые temporal/YouTube/GoogleTrends определения сохранены отдельно.

- [x] **Утвердить определения и совместимость.** 2026-10-21 пользователь явно принял [v7 pilot](../docs/ANALYTICS_POLICY_PROPOSAL.md) с experimental warnings и отдельной calibration acceptance. Указаны formula/cohort/as-of/missing/independence и version/compatibility; existing weights/retention/immutable snapshots сохранены.

- [ ] **Собрать и принять calibration corpus.** Пользователь разрешил implementation v7 pilot до отдельной representative acceptance. В policy определён план 60 distinct game/context cases и quality gates; реальные permitted inputs и независимые reviewer labels ещё не собраны. Synthetic boundaries не являются corpus реальных трендов, качество pilot не объявляется доказанным.

- [x] **Описать ожидаемые расчёты.** В принятом pilot приведены P01–P22: normalizer, missing Opportunity, freshness, confidence, exact phase/volume/anomaly/aggregation boundaries, immutable snapshots и page-independent cohort. Scores при нехватке входов остаются null, коэффициенты макета не использованы.

- [x] **Принять policy gate для pilot.** Явное решение пользователя от 2026-10-21 сохранено в policy; TASK80 использует версионированную реализацию с experimental warnings. Exact reviewed identities согласованы с владельцем79: owner_group/social_format на game; origin_group на game/external_entity; anomaly_review=confirmed_change на game. Search import без однозначного reviewed origin не получает independence credit. Calibration gate остаётся открытым.

## Исходные основания

- [.agents/references/PROJECT_DESIGN_DOC.md](../.agents/references/PROJECT_DESIGN_DOC.md) — §7.1–7.4 задают target analytics, weights, phases и confidence semantics.
- [src/Roblox.Trends.Infrastructure.Analysis/AnalysisSnapshotBuilder.cs](../src/Roblox.Trends.Infrastructure.Analysis/AnalysisSnapshotBuilder.cs) — null Competition/Freshness/Confidence, phase constants и limitations.
- [src/Roblox.Trends.Domain/Analytics/TrendScoreCalculator.cs](../src/Roblox.Trends.Domain/Analytics/TrendScoreCalculator.cs) — утверждённые веса и null без перераспределения.
- [src/Roblox.Trends.Application/Mechanics/TrendOpportunities.cs](../src/Roblox.Trends.Application/Mechanics/TrendOpportunities.cs) — Roblox-only draft triage и явные cautions.

## Зависимости и gates

Связанных обязательных предварительных задач нет; независимый этап можно начать после чтения сводного плана.

## Будущие проверки

Review reference cases и traceability к design выполнены для принятого pilot; его domain/builder/API/CSV tests выполняются в80. Representative corpus/reviewer agreement/quality ещё не проверены и остаются отдельным gate.

## Фактический прогресс и точка продолжения

2026-10-21 изучены design/source и подготовлен конкретный [policy](../docs/ANALYTICS_POLICY_PROPOSAL.md), явно принятый пользователем как pilot. Программный код этой policy-задачей не менялся, provider access не активирован. Продолжение:80 реализует approved pilot,79 добавляет accepted reviewed evidence;78 не считается полностью завершённой до representative calibration и отдельной фиксации фактического качества.

