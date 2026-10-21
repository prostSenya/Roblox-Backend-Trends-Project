# Предложение scope для двух operational singletons

Дата: 2026-10-21. **Статус: рекомендуемое узкое исключение явно принято пользователем в текущем чате 2026-10-21.** Решение передано исполнителю основным агентом. Исключение относится только к перечисленным техническим полям двух singleton; продуктовые данные остаются под TTL. Связь: [TASK77](history/BACKEND_77_OPERATIONAL_RETENTION_ACCEPTANCE.md), [design §10](../.agents/references/PROJECT_DESIGN_DOC.md), [инфраструктура](../.agents/references/INFRASTRUCTURE.md).

## Подтверждённое исходное состояние

| Таблица | Полное содержимое и lifetime | Использование и риск удаления |
| --- | --- | --- |
| scheduler_control | Единственный id=1; четыре enable flags, revision, updated_at_utc. Нет PersistedAtUtc/ExpiresAtUtc | [PostgresSchedulerControl](../src/Roblox.Trends.Infrastructure.Persistence/PostgresSchedulerControl.cs) читает singleton и выполняет optimistic UPDATE только по ExpectedRevision; отсутствие строки вызывает ошибку. Пересоздание revision=0 может принять давно устаревшую UI команду |
| monitoring_event_clock | Единственный singleton_id=1; last_id bigint≥0, без payload/events/PII | [MonitoringEvents migration](../src/Roblox.Trends.Infrastructure.Persistence/Migrations/20261020230000_MonitoringEvents.cs) блокирует singleton до commit при allocation. [Event reader](../src/Roblox.Trends.Infrastructure.Persistence/PostgresMonitoringEventReader.cs) использует watermark в cursor; reset counter может сделать старый cursor формально валидным для новых событий |

[Cleanup](../src/Roblox.Trends.Infrastructure.Persistence/PostgresRetentionCleanup.cs) их не удаляет. Прикладные `monitoring_events` имеют 1080h upper bound и read-before-cleanup expiry; jobs/observations/heartbeat/supervisor тоже остаются прикладными retained facts. Существующий source **не доказывает**, что исключение этих двух таблиц уже принято.

## Рекомендуемое решение для принятия

Классифицировать **только** эти две singleton как техническое deployment/control-plane состояние, на которое не распространяется бизнес-ограничение 45d. Design уже исключает deployment-конфигурацию, но применение исключения к этим именованным таблицам должно быть записано явно. Это не общая льгота любому operational record.

Допустимое содержимое исчерпывается текущими boolean flags, optimistic revision, техническим last-update и транзакционным allocation counter. Запрещено добавлять сюда game/source/job/export identity, тексты событий/ошибок, snapshots, counters с продуктовой статистикой или пользовательскую историю. Такие данные остаются отдельными retained facts ≤45d. В таблицах нет расширяющегося журнала: ровно одна строка и фиксированная схема.

Flags сохраняются между рестартами и cleanup. Ни cleanup, ни migration не сбрасывают revision/last_id. Counter монотонен в committed database history; транзакция rollback не оставляет опубликованного event ID. Retention событий и 45d expiry cursors продолжают применяться независимо. Изменение schema/roles не даёт обычному runtime роли право TRUNCATE/DROP этих таблиц.

## Альтернатива: применить TTL к обоим singleton

Это возможно, но не ограничивается добавлением expiry columns. Нужны incarnation/generation в scheduler DTO/ExpectedRevision и monitoring cursors, атомарный rollover после exact expiry, чтение с immediate expiry, новый event identity namespace и совместимость со старыми clients/cursors. Иначе revision/counter reset допускает ABA и смешение историй. Состояние scheduler после expiry должно явно переходить в безопасный disabled policy, а не молча включаться.

Такое решение меняет публичные contracts, миграцию и recovery; без требования стирать именно технический counter через45d оно добавляет сложность и риск. Увеличивать глобальный TTL или продлевать heartbeat не является допустимой альтернативой.

## Переход при принятии рекомендованного варианта

1. Записать accepted ADR с датой/решением пользователя и исчерпывающей классификацией; обновить infra/schema inventory. Пока approval отсутствует, этот документ остаётся proposal.
2. Добавить versioned migration с явными TABLE/COLUMN comments о технической семантике; сохранить исходные значения и все прикладные FK/retention constraints. Не редактировать уже применённую historical migration и не применять DDL к пользовательской БД автоматически.
3. В retention inventory явно разделить retained application tables и два ограниченных control-plane singleton; не создавать generic exemption по префиксу имени.
4. На disposable PG проверить migration при непустых revision/last_id, aging application rows46d и exact cutoff, read-before-cleanup, cleanup всех application facts при сохранении singleton values.
5. Проверить concurrent scheduler updates с одинаковым ExpectedRevision (ровно один успешный), event commit ordering/rollback, истёкший cursor и cursor до/после cleanup; новые events после удаления всех старых получают ID больше прежнего watermark.
6. При полном DB restore/recreate cursor из другой DB incarnation не считать доказанно совместимым. Отдельный restore runbook обязан инвалидировать клиентские cursors/контекст; loss/rollback counter нельзя исправлять автоматически подменой данных. Это limitation существующего протокола, не разрешение нарушить watermark.

Rollback schema comments не меняет данные. Если позже выбирается TTL-альтернатива, требуется отдельный reviewed migration/contract rollout; молчаливое включение singleton в обычный DELETE cleanup не допускается.

## Проверки и фактический результат

2026-10-21: решение принято пользователем; [ADR-0021](../.agents/references/ARCHITECTURE_LOG.md#adr-0021--узкое-исключение-технических-singleton-из-прикладного-ttl), infra и generated deploy.sql записаны. Versioned comments migration и два meaningful continuity/concurrency tests прошли disposable-PG gate: [targeted TRX9/9](../artifacts/verification/task76/postgres77-84-targeted-serial.trx), включая оба OperationalControlStateRetentionTests. Пользовательская БД не затронута. Детали/команда и границы проверки в [TASK77](history/BACKEND_77_OPERATIONAL_RETENTION_ACCEPTANCE.md); narrow scope принят, external backups/Drive/logs остаются отдельным gate87.
