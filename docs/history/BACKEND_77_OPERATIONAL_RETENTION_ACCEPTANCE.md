# TASK 77 — Политика retention operational singletons

Дата: 2026-10-21. **Статус: выполнено в принятом узком control-plane scope.** Родитель — [TASK](../../Tasks/TASK.md), порядок — [ROADMAP_TASKS](../../Tasks/ROADMAP_TASKS.md).

## Проблема

scheduler_control и monitoring_event_clock существуют как operational singletons без first-persist/expiry и не входят в cleanup. Требование «все прикладные строки ≤45 дней» не позволяет молча исключить их из области политики.

## Ожидаемый наблюдаемый результат

Явно согласованная классификация обеих таблиц и реализация соответствующего жизненного цикла, сохраняющая optimistic revision и commit-ordered event IDs.

Тип остатка: **Обязательное продуктовое/инфраструктурное решение, затем ограниченная реализация и миграция.**

## Границы

Только две таблицы, их читатели/писатели, event cursors, schema/deploy и тесты. Не менять глобальный предел 45 дней и не продлевать факты heartbeat/supervisor. Если таблица признана deployment/technical state, основание должно быть явным и согласованным.

## Критерии и объяснённый чек-лист

- [x] **Принять решение об области.** 2026-10-21 пользователь явно принял узкое technical control-plane исключение для двух singleton, без прикладных facts/payload/history. Полное содержимое, риски ABA/reset и основания сохранены в [решении](../OPERATIONAL_RETENTION_PROPOSAL.md). Все остальные application tables сохраняют TTL≤45d.

- [x] **Спроектировать переход.** Принято сохранять текущие singleton values/revisions/counter без rollover. Versioned migration добавляет исчерпывающие scope comments, не меняет shape/data и не применяется к пользовательской БД автоматически. TTL-альтернатива с generation-aware contracts рассмотрена и не выбрана; restore ограничение отдельно в решении.

- [x] **Реализовать принятую политику.** [ControlPlaneRetentionScope migration](../../src/Roblox.Trends.Infrastructure.Persistence/Migrations/20261021130000_ControlPlaneRetentionScope.cs) документирует точный технический scope без reset и без исключения прикладных таблиц. Existing bounded cleanup/read/event-lock paths уже соответствуют принятому варианту и не переписаны. Migration проверена в disposable PostgreSQL, пользовательская БД не затронута.

- [x] **Проверить конкуренцию и границу срока.** 2026-10-21 оба [OperationalControlStateRetentionTests](../../tests/Roblox.Trends.Persistence.Tests/OperationalControlStateRetentionTests.cs) PASS в targeted real-PG run (9/9 вместе с report/lease). Aging events46d скрываются до cleanup и удаляются; технические значения остаются, новый event ID больше прежнего watermark, старый cursor/stale revision отвергаются, concurrent ExpectedRevision получает одного победителя. При выбранном исключении reinitialization не выполняется. Полный актуальный PG run и existing exact-cutoff/commit-order suites собираются verification исполнителем76 отдельно; исторический результат не выдан за новый.

- [x] **Зафиксировать соответствие.** [ADR-0021](../../.agents/references/ARCHITECTURE_LOG.md#adr-0021--узкое-исключение-технических-singleton-из-прикладного-ttl), [INFRASTRUCTURE](../../.agents/references/INFRASTRUCTURE.md) и generated [deploy.sql](../../src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql) фактически обновлены root и перепроверены. [TRX](../../artifacts/verification/task76/postgres77-84-targeted-serial.trx) фиксирует targeted9/9, включая оба теста77. Drive/backups/logs остаются scope87, исключением singletons не принимаются.

## Исходные основания

- [src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql](../../src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql) — CREATE TABLE scheduler_control и monitoring_event_clock.
- [src/Roblox.Trends.Infrastructure.Persistence/PostgresSchedulerControl.cs](../../src/Roblox.Trends.Infrastructure.Persistence/PostgresSchedulerControl.cs) — singleton read/update и ExpectedRevision.
- [src/Roblox.Trends.Infrastructure.Persistence/PostgresRetentionCleanup.cs](../../src/Roblox.Trends.Infrastructure.Persistence/PostgresRetentionCleanup.cs) — закрытый список очищаемых таблиц не содержит эти singletons.
- [.agents/references/INFRASTRUCTURE.md](../../.agents/references/INFRASTRUCTURE.md) — 45d policy и открытый scope двух operational singletons.

## Зависимости и gates

[76](../../Tasks/TASK_76_LOCAL_BACKEND_VERIFICATION.md)

Decision-часть 77 допускается параллельно 76. Принятый scope/ADR обязателен до кода; disposable PostgreSQL gate 76 требуется перед DDL и storage-приёмкой.

## Будущие проверки

Disposable PostgreSQL migration/rollback по выбранной стратегии, exact-cutoff/46d visibility+cleanup, concurrent revision/event ordering/cursor tests; пока не выполнены.

## Фактический прогресс и точка продолжения

2026-10-21 принято явное решение пользователя; добавлены versioned comments migration и два поведенческих PG теста. Integrated Release build0 warnings/errors и targeted PG77/84/lease9/9 подтверждены verification исполнителем76; TRX/лог находятся в artifacts/verification/task76. Команда: `dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj -c Release --no-build --no-restore --settings artifacts/verification/task76/windows-pg.runsettings --filter "FullyQualifiedName~ReportReaderTests|FullyQualifiedName~OperationalControlStateRetentionTests|FullyQualifiedName~LeaseExpiryWhileWaitingForRowLockRejectsTransitionAndWrites" --logger "trx;LogFileName=postgres77-84-targeted-serial.trx" --results-directory artifacts/verification/task76 -m:1 /nodeReuse:false`. Общий full-PG run продолжается отдельно и не нужен как повторение accepted narrow gate. ADR/infra/deploy фактически перепроверены;77 завершена без внешнего deployment и без применения пользовательских migrations. Restore/recreate limitation сохранена в решении, external copies остаются87.

