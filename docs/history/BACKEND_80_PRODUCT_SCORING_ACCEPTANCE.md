# TASK 80 — Полные продуктовые scores, фазы и confidence

Дата: 2026-10-21. **Статус: выполнено в принятом v7 experimental pilot scope.** Main 883/883, Contracts 33/33, PostgreSQL 299/299 и actual API/native/download/exact EXE PASS. Real calibration остаётся отдельной 78. Родитель — [TASK](../../Tasks/TASK.md), порядок — [ROADMAP_TASKS](../../Tasks/ROADMAP_TASKS.md).

## Проблема

Исходный builder не рассчитывал Competition/Freshness/Confidence/Opportunity и сохранял константную phase. Теперь применяется принятый v7 experimental pilot: результат воспроизводится из сохранённого input/evidence, а недостающие обязательные данные дают null с причиной. Реальная corpus calibration остаётся отдельной 78.

## Ожидаемый наблюдаемый результат

Новый воспроизводимый algorithm version с согласованными компонентами, phase/confidence и полным объяснением либо корректной причиной отсутствия результата.

Тип остатка: **Реализация после утверждённой policy; существующий builder/формулы не переписывать без основания.**

## Границы

Domain calculations и snapshot assembly/evidence/export для политика 78; без клиентских формул, без пересчёта старых snapshots, без нормализации сырых несопоставимых шкал.

## Критерии и объяснённый чек-лист

- [x] **Проверить входной policy gate.** Пользователь2026-10-21 принял [v7 pilot](../ANALYTICS_POLICY_PROPOSAL.md) с experimental warnings и отдельной calibration acceptance78. Owner/origin/social/anomaly review types согласованы с79; новые source permissions не требуются, missing inputs остаются null. Табличные P01–P22 задают deterministic boundaries.

- [x] **Реализовать минимально.** Pure ProductAnalyticsPolicy, reviewed ProductEvidenceBuilder, official creation map, previous YouTube history/cache и snapshot assembly реализованы в существующих слоях; подробности [отчёта](../PRODUCT_ANALYTICS_V7_PILOT.md). Non-null Opportunity=.845/phase/confidence подтверждены unit fixture полного approved scope; incomplete competition/history не подменяются нулями. Research triage и веса не переписаны.

- [x] **Завершить версионирование/экспорт handoff.** ProductPolicy/ProductEvidence, matching provenance и v7-only CSV columns проверены в main 883/Contracts 33/PG 299. Exact Contracts 1.1.0 опубликован/импортирован. [Actual API/analysis worker/native](../../artifacts/verification/current-wire-native-attempt2.log) и server JSON/CSV PASS на schema 23. [Новый BuildWinForms](../../../Roblox-Trends-WinForms/artifacts/verification/final-build-manifest.json) прошёл offline/ready startup и graceful close. Старые snapshots не переписывались.

- [x] **Проверить deterministic pilot boundaries.** [Targeted TRX232/232](../../artifacts/verification/task80/product-targeted-attempt3.trx) включает35 новых domain/snapshot scenarios80: signed/volume/Hot/anomaly boundaries, missing/zero/partial, reviewed identity expiry/incarnation/same-origin, previous history gaps, matching anomaly window, reorder/JSON/CSV. Это synthetic acceptance принятой формулы, не real corpus calibration; последняя остаётся78 по явному решению пользователя. Последние defensive guards/reader изменения входят в ещё выполняемый integrated suite.

- [x] **Подтвердить контрактный результат.** Actual v7 snapshot/read/rankings/download содержат version/experimental context и null reasons; native Reports открывает тот же Snapshot ID. Wire examples сохранены в [current-wire-native-attempt2](../../artifacts/verification/product-native-6aedf5c8dc0e47a6bce304afcc89eca6/current-wire-native-attempt2/), exact package consumer 5 checks PASS. Retention min родителей проверен PG; source provider/corpus не выдаются за live acceptance.

## Исходные основания

- [src/Roblox.Trends.Infrastructure.Analysis/AnalysisSnapshotBuilder.cs](../../src/Roblox.Trends.Infrastructure.Analysis/AnalysisSnapshotBuilder.cs) — неполные opportunity components и phase/confidence constants.
- [src/Roblox.Trends.Domain/Analytics/TrendScoreCalculator.cs](../../src/Roblox.Trends.Domain/Analytics/TrendScoreCalculator.cs) — текущие weights и null semantics.
- [src/Roblox.Trends.Contracts/AnalysisExplanationDto.cs](../../src/Roblox.Trends.Contracts/AnalysisExplanationDto.cs) — explanation contract.
- [src/Roblox.Trends.Infrastructure.GoogleDrive/ExportFileBuilder.cs](../../src/Roblox.Trends.Infrastructure.GoogleDrive/ExportFileBuilder.cs) — server JSON/CSV bytes и versioned evidence.

## Зависимости и gates

[78](../../Tasks/TASK_78_ANALYTICS_POLICY.md), [79](../../Tasks/TASK_79_METADATA_CLASSIFICATION_COMPLETENESS.md), [82](../../Tasks/TASK_82_SOURCE_CAPABILITIES_COVERAGE.md)

Зависимость 82 относится к фактически используемым данным/definitions: допустимые manual/unavailable не блокируют реализацию остальных approved components. Недостаточные входы остаются null.

Потребители в отдельном frontend-репозитории:

- [F81](../../../Roblox-Trends-WinForms/docs/history/FRONTEND_81_ANALYTICS_REPORTS_ACCEPTANCE.md) — интеграция/приёмка после соответствующего server gate; клиентский код не входит в эту backend-задачу.

## Будущие проверки

Targeted domain/builder/JSON/CSV и integrated reader/PG replay/expiry/legacy проверки выполнены; доказательства/область/ограничения в [отчёте](../PRODUCT_ANALYTICS_V7_PILOT.md). API/download/exact package consumer gate координирует root и подтверждает отдельными результатами.

## Фактический прогресс и точка продолжения

Финальный handoff и exact package PASS; задача завершена в принятом pilot scope. EXE SHA-256 `7d01eb0dd26f1693100adbb081e8c4efbc991a3b89378c295451934551b64558`, Contracts 1.1.0. Пользовательская БД остаётся без изменений по явному решению пользователя. Ни calibration78, ни live providers86 не закрыты этим результатом.

### Предыдущий checkpoint

2026-10-21 v7 pilot реализован; 35 новых unit 80 и 9 ranking 81 вместе с existing groups дали 232 PASS вне sandbox. Первое compile failure на промежуточном 79 и sandbox testhost IPC aborted не скрыты, логи сохранены. Актуальный общий run 79/80/81: build 0 warnings/errors; main 825/825, Contracts 33/33, serial PostgreSQL 282/282 PASS, 0 skipped. Новые guards/reader/legacy checks вошли в этот run. Exact Contracts rollout и API/download consumer координирует root; source и build outputs не выдаются за законченный consumer gate. Пользовательская БД/providers не затронуты. Продолжение: записать фактические API/download/package consumer результаты и обновить сводные статусы; calibration остаётся 78.

