# TASK 79 — Полнота metadata, идентичностей и классификации

Дата: 2026-10-21. **Статус: в работе; код/schema/Contracts 1.1.0 и actual API/native/EXE приняты, осталась экспертная приёмка corpus.** Родитель — [TASK](TASK.md), порядок — [ROADMAP_TASKS](ROADMAP_TASKS.md).

## Проблема

Metadata/identity и новые classification types реализованы, опубликованы в Contracts 1.1.0 и приняты через actual API/native/JSON/CSV. Открыта экспертная проверка реальных неоднозначных названий, metadata changes, independent owner/origin evidence и ложных links. Display names и provider creator/channel IDs сами по себе не доказывают независимость.

## Ожидаемый наблюдаемый результат

Согласованная и реализованная матрица metadata/categories/identity с provenance, accepted review и проверенным качеством на репрезентативной выборке. Недоступные публичные поля остаются unknown.

Тип остатка: **Экспертная corpus приёмка качества; принятые code/schema/contract изменения и wire handoff выполнены.**

## Границы

Adapter→SourceEntity/observations→storage→DTO/evidence и migrations только для принятых полей. Не получать новые данные запрещённым способом, не выводить canonical identity из имени и не переписывать исторические snapshots.

## Критерии и объяснённый чек-лист

- [x] **Утвердить completeness matrix.** [Матрица](../docs/METADATA_CLASSIFICATION_COMPLETENESS.md) сопоставляет official Roblox/YouTube metadata с adapter/storage/DTO и принятыми v7 pilot social_format/owner_group/origin_group/anomaly_review. Canonical provider IDs не заменяют accepted independence evidence; unknown metadata остаётся nullable. Live provider access и expert quality этим не объявлены выполненными.

- [x] **Сохранить metadata и identity.** Roblox updated/creator/icon/canonical Place link и полные YouTube description/tags/duration проведены через adapter → storage → DTO. Два независимых metadata clocks сохраняют неизвестные поля и возраст ранее наблюдённых details; nullable миграция не продлевает first-persist TTL. Adapter fixtures, реальные PostgreSQL late/conflict/rollback/TTL и old-schema upgrade/down/reapply проверки PASS. Подробности: [матрица](../docs/METADATA_CLASSIFICATION_COMPLETENESS.md), [проверки](../docs/METADATA_CLASSIFICATION_VERIFICATION.md).

- [x] **Расширить classification там, где принято.** Manual social_format/owner_group/origin_group/anomaly_review проходят validator, proposal/review и accepted/current reads; metadata fingerprint и точная retained Roblox visits pair защищают scope. Автоматические rules не создают identity/review labels, CreatorId/ChannelId не подменяют independence. Совместный PostgreSQL прогон 282/282 включает reader/snapshot gates TASK80 и новые metadata/review cases; expectedStatus, stale evidence и новая anomaly window проверены.

- [x] **Завершить wire handoff.** Legacy/null/zero и Contracts 1.1.0/33 tests, main 883/PG 299 PASS; exact import и locks проверены. [Actual API/native](../artifacts/verification/current-wire-native-attempt2.log) проверил новые game/video metadata и classification через REST на schema 23, v7 snapshot и JSON/CSV. Новый exact self-contained EXE прошёл offline/ready startup и graceful close; [manifest](../../Roblox-Trends-WinForms/artifacts/verification/final-build-manifest.json). Пользовательская БД не менялась.

- [ ] **Выполнить экспертную приёмку.** Проверить реальные representative samples, неоднозначные названия/metadata changes/independence и ложные links; результаты качества отделить от synthetic tests. До corpus acceptance точность не заявлять. **Состояние:** не выполнялось; необходимо выполнить описанное действие и сохранить доказательство перед закрытием пункта.

## Исходные основания

- [src/Roblox.Trends.Infrastructure.Persistence/Entities/GameRow.cs](../src/Roblox.Trends.Infrastructure.Persistence/Entities/GameRow.cs) — текущая сохраняемая Roblox metadata.
- [src/Roblox.Trends.Infrastructure.Persistence/Entities/ExternalEntityRow.cs](../src/Roblox.Trends.Infrastructure.Persistence/Entities/ExternalEntityRow.cs) — текущая external metadata.
- [src/Roblox.Trends.Application/Classification/ClassificationRequestValidator.cs](../src/Roblox.Trends.Application/Classification/ClassificationRequestValidator.cs) — допустимые types/targets/rules.
- [src/Roblox.Trends.Infrastructure.Persistence/PostgresContentClassification.cs](../src/Roblox.Trends.Infrastructure.Persistence/PostgresContentClassification.cs) — evidence/review/accepted use cases.
- [src/Roblox.Trends.Contracts/README.md](../src/Roblox.Trends.Contracts/README.md) — wire package release/compatibility.

## Зависимости и gates

[78](TASK_78_ANALYTICS_POLICY.md)

Metadata inventory/сохранение уже определённых полей допускается до полного 78; новые types/independence/aggregation ждут соответствующего принятого подпункта. Runtime 76 требуется перед DB-приёмкой.

Потребители в отдельном frontend-репозитории:

- [F81](../../Roblox-Trends-WinForms/docs/history/FRONTEND_81_ANALYTICS_REPORTS_ACCEPTANCE.md) — интеграция/приёмка после соответствующего server gate; клиентский код не входит в эту backend-задачу.

## Будущие проверки

Исторический source checkpoint: Release solution build PASS, 0 warnings/errors; main825/825, Contracts33/33 и full disposable PostgreSQL282/282 PASS, 0skip. Новые metadata adapter/API cases:19; PG metadata/evidence cases:6 плюс отдельный icon429/core-save/shared-cooldown case. [Verification report](../docs/METADATA_CLASSIFICATION_VERIFICATION.md) содержит evidence paths, команды и сохранённые предыдущие неуспешные попытки. Последующие main883/PG299, exact Contracts1.1.0 и actual API/native handoff приняты по чек-листу выше. Будущая representative manual corpus acceptance остаётся открытой.

## Фактический прогресс и точка продолжения

Backend implementation первоначально проверена на schema22 owned PostgreSQL18.4 `127.0.0.1:51467`; позднее seeded actual API/worker/native/JSON/CSV handoff принят на schema23, exact Contracts1.1.0 опубликован и импортирован. Новый WinForms EXE принят в указанном выше scoped объёме. Пользовательская БД остаётся на19 миграциях по решению пользователя; disposable fixtures остановлены после проверок. Следующее действие TASK79 — собрать и принять реальные representative samples с экспертными labels/evidence, включая неоднозначные названия, metadata changes, независимость и ложные links. До этого не заявлять точность классификации и не закрывать весь TASK79.

