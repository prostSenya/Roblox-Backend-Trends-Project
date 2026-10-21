# TASK 86 — Реальная приёмка Redis, Drive и provider доступов

Дата: 2026-10-21. **Статус: локальная Redis TCP/PG приёмка выполнена; работа над Drive/YouTube отложена пользователем.** Родитель — [TASK](TASK.md), порядок — [ROADMAP_TASKS](ROADMAP_TASKS.md).

## Актуальное решение пользователя

2026-10-21: «логику Drive/YouTube — сейчас не нужно реализовывать». Новая логика, recurrence и live-проверки этих интеграций исключены из текущего исполнения. Существующий код и прежние проверки сохраняются; два ранее разрешённых uploads не выполняются. Открытые ниже пункты описывают отложенную приёмку и не являются текущими задачами программирования. Возвращение к ним требует нового указания пользователя.

## Проблема и ожидаемый результат

Snapshot Redis cache, Drive export/checkpoints и YouTube adapter реализованы, но fake/disposable acceptance не доказывает реальные доступы/квоты/токены. Нужны разрешённые bounded live checks с правильными scopes/retention/idempotency, управляемой credential lifecycle и честным статусом отсутствующего доступа.

## Границы

Пользователь 2026-10-21 принял **Drive pilot с external short-lived token, без OAuth/refresh implementation сейчас** (trusted decision через root). Дополнительно 2026-10-21 пользователь разрешил ровно два synthetic uploads из текущего manifest, без permissions changes. Cleanup/trash не разрешён; owner/destination и credentials не предоставлены. Пользовательские БД, shared secrets, provider configuration не менялись; external calls/uploads=0. Drive cleanup/backups/log retention не выводятся из PostgreSQL TTL.

## Критерии и объяснённый чек-лист

- [x] **Подготовить reviewable live scope и bounded payload.** [Предложение](../docs/LIVE_INTEGRATIONS_ACCESS_PROPOSAL.md) содержит точные Redis/YouTube/Drive inputs, разрешения и call ceilings. JSON 543 bytes/CSV 1621 bytes созданы действующим ExportFileBuilder из Release output, parsed/hash/formula safety проверены; manifest хранит hashes. Synthetic fixture не выдаётся за реальный report/analytics acceptance.
- [x] **Принять credential lifecycle.** External short-lived token pilot выбран пользователем; existing IOptions provisioning/restart/401 rotation описаны. Автоматический refresh не требуется для выбранного pilot и не заявляется как реализованный unattended lifecycle. Сами credentials ещё отсутствуют.
- [x] **Исправить выявленные локальные prerequisites.** GoogleDriveClient сохраняет delta/date Retry-After для 429/5xx через injected TimeProvider и JobExecutionException; invalid/missing→обычный backoff, past→now, >1day/overflow→существующий отказ worker без сокращения cooldown. Authorization явно redacted, trace logging проверен. Checkpoint/file ID, bounded response/payload/timeouts не менялись.
- [ ] **Подготовить разрешённый реальный доступ.** Для local Redis root разрешил owned disposable process, его network acceptance выполнен без shared credentials. Root проверил только presence в shared User Secrets: YouTube key и Drive access token отсутствуют; значения не выводились. Нужны Google owner/quota/reserve/≤3 public video IDs/app-authorized Drive destination и secret provisioning вне чата. Проверка не охватывает неизвестные environment/server stores; production Redis отдельно остаётся deployment gate.
- [x] **Проверить Redis реально.** [Отчёт actual TCP/PG](../docs/REDIS_NETWORK_ACCEPTANCE.md): официальный Ubuntu Redis 7.0.15 revision `.5` извлечён только в ignored owned artifacts без установки службы; настоящий Redis TCP + PostgreSQL 51467/random fixture database. Один dedicated scenario **PASS 1/1, 0 skipped**, включает hit/miss, PTTL ≤30s/native31.2s expiry, corruption/oversize, exact PG parent expiry, propagation authority failure, owned PID outage/recovery и24 scoped reads с heavy SQL max8. Обычные fake cache tests **25 PASS**, opt-in test отдельно skipped без fixture flag. Shared Redis/user DB/services не менялись, FLUSH реально отвергнут ACL. Протокол выявил exact scoped SETEX/PSETEX/UNLINK prerequisites pinned клиента; production не менялся.
- [ ] **Проверить Drive и YouTube реально.** Два synthetic uploads из текущего manifest разрешены; credentials/Drive owner/destination отсутствуют, cleanup/trash не разрешён. YouTube quota/access отсутствуют. Offline/fake cooldown и real disposable PG checkpoint доказательства ниже не заменяют live upload/URL/provider observations. Историю не фабриковать timestamps.
- [ ] **Сохранить live evidence и точный cleanup.** Для Redis сохранены actual TRX/package/process evidence; audit всех8 записанных process generations подтвердил отсутствие owned Redis и listeners, successful PG fixture disposal выполнен. Drive/YouTube live run ещё отсутствует; Drive cleanup/trash только двух IDs не разрешён, credentials/owner/destination не предоставлены. Поэтому общий пункт остаётся открыт; tokens не попадают в evidence/logs/package.

## Выполненные проверки

Два targeted Release builds Export.Tests/Persistence.Tests: **PASS, 0 warnings/errors**. Tests выполнялись вне sandbox из-за ранее подтверждённой testhost IPC boundary, без provider HTTP:

- [drive-unit1.trx](../artifacts/verification/task86/drive-unit1.trx): **66/66 PASS**, 0 skip; 42 прежних +24 новых cases (generate/upload/409→GET paths, date/delta/invalid/duplicate/past/oversized headers, permanent statuses, actual HttpClientFactory trace redaction).
- [drive-worker1.trx](../artifacts/verification/task86/drive-worker1.trx): **8/8 PASS**, 0 skip; настоящий TrendWorker и GoogleDriveExportHandler, fixture HTTP/queue, exact24h admitted и >24h/overflow fail closed, immutable reserved file ID.
- [drive-pg1.trx](../artifacts/verification/task86/drive-pg1.trx): **12/12 PASS**, 0 skip, serial; 10 прежних +2 новых Export Integration cases, PostgreSQL 18 owned loopback 51467, identity trends_task76/port проверены до запуска, только fixture trends_test_GUID. Deferred available_at не раньше provider deadline, claim до deadline отсутствует; controlled eligibility advance только disposable job, новый lease повторяет тот же file ID без generateIds, completion сохраняет URL. HTTP fake.
- [redis-network7.trx](../artifacts/verification/task86/redis/redis-network7.trx): **1/1 actual TCP+PG PASS, 0 skip**, 39s; отдельный сценарий с перечисленными real resource assertions, не ещё fake unit. [cache-final.trx](../artifacts/verification/task86/redis/cache-final.trx): **25 fake unit PASS +1 явный opt-in skip** при отсутствии ресурсов; эти два результата не смешиваются. Cache build9 —0warnings/errors, новых dependencies/production edits нет. Failed attempts1–6 и их реальные fixture/ACL причины сохранены и объяснены в отчёте.

Логи рядом с TRX: drive-unit1.log, drive-worker1.log, drive-pg1.log; build evidence export-build1.log/persistence-build1.log. Полные unrelated suites после этого узкого изменения не повторялись; предшествующие main 883/PG 299 root принадлежат предыдущему срезу.

## Основания и зависимости

[GoogleDriveClient](../src/Roblox.Trends.Infrastructure.GoogleDrive/GoogleDriveClient.cs), [GoogleDriveRegistration](../src/Roblox.Trends.Infrastructure.GoogleDrive/GoogleDriveRegistration.cs), [handler/checkpoint](../src/Roblox.Trends.Infrastructure.GoogleDrive/GoogleDriveExportHandler.cs), [RedisSnapshotStore](../src/Roblox.Trends.Infrastructure.Cache/RedisSnapshotStore.cs), [YouTube adapter](../src/Roblox.Trends.Adapters.YouTube/YouTubeSourceAdapter.cs). Связанные задачи: [76](TASK_76_LOCAL_BACKEND_VERIFICATION.md) локальная доказательная база, [82](TASK_82_SOURCE_CAPABILITIES_COVERAGE.md) доступы источников, [83](TASK_83_SOURCE_SCHEDULING_RESEARCH_HISTORY.md) отдельный recurrence quota gate, [87](TASK_87_SERVER_PROFILE_READINESS.md) серверный lifecycle.

## Точка продолжения

Локальный код/fixtures готовы; owned Redis network gate закрыт в точном локальном scope, production Redis/TLS/cloud/service lifecycle им не доказаны. Redis PID завершены, fixture database удалена, evidence сохранено. Drive/YouTube отложены по последнему указанию пользователя; доступы сейчас не запрашиваются, их отсутствие не блокирует локальный WinForms выпуск. Пользовательский PostgreSQL 1234 rollout явно deferred и не затрагивается.

Уточнение пользователя 2026-10-21: **Drive пока не настроен**, live gate остаётся открытым; разрешение ровно двух uploads не заменяет отсутствующие owner/destination/credentials. Cleanup не разрешён. VPS/DNS/TLS отсутствуют; подготовлена только локальная Linux поставка87. **Пользовательская БД остаётся без изменений; её backup/DDL/rehearsal не выполняются.** Owned fixtures используют отдельные ephemeral resources и не копируют пользовательские данные.
