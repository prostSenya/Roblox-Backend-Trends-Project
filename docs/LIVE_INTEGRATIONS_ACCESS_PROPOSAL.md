# Разрешённая live-приёмка и credential lifecycle — TASK 86

Дата: 2026-10-21. **Пользователь принял Drive pilot с внешним краткоживущим access token; OAuth/refresh сейчас не добавляется.** Trusted user decision передан root 2026-10-21. Пользователь дополнительно разрешил ровно два synthetic uploads из текущего manifest, без permissions changes; cleanup/trash не разрешён. Credentials и Drive owner/destination ещё отсутствуют, запуск не выполнялся. Подготовлены локальные synthetic files; owned Redis actual TCP/PG gate выполнен в [точном локальном scope](REDIS_NETWORK_ACCEPTANCE.md), YouTube/Drive live calls/uploads=0. Запросы чтения официальной документации не являются проверкой API/account. Root проверил лишь presence в shared User Secrets: YouTube key, Drive access token и Redis connection отсутствуют; значения не выводились. Это не аудит всех environment/server secret stores.

## Готовые безопасные для обзора файлы

Файлы сформированы **действующим `ExportFileBuilder.Build` из compiled Release output**, без network и без записи synthetic facts в пользовательскую БД:

| Файл | MIME | Размер | Содержимое |
| --- | --- | ---: | --- |
| [synthetic-report.json](fixtures/live-acceptance/synthetic-report.json) | application/json | 543 bytes | Один фиктивный game row, все метрики/scores null, явный synthetic algorithm marker |
| [synthetic-report.csv](fixtures/live-acceptance/synthetic-report.csv) | text/csv | 1621 bytes | Тот же row; начальный `=` в synthetic имени защищён CSV formula escaping |
| [manifest.json](fixtures/live-acceptance/manifest.json) | application/json | Bounded manifest | SHA-256, размеры, export names, fixed synthetic SnapshotId, external calls=0/uploads=0 |

Каждый файл ≤16 KiB; JSON parsed, CSV parsed как один row, SHA-256 обоих совпал с manifest, escape проверен. Это проверка payload/transport, **не** v7 analytics acceptance. SnapshotId `86000000-0000-4000-8000-000000000001`, UniverseId=1 — fixture identifiers, не утверждение о реальной Roblox-игре. Для будущего application export fixture snapshot нужно отдельно сохранить в disposable PostgreSQL с настоящим временем persistence/expiry; не подменять production report этим файлом.

## Предлагаемый первый live scope

| Интеграция | Разрешение/inputs до запуска | Один ограниченный run | Точное доказательство |
| --- | --- | --- | --- |
| Redis | Disposable instance или явный отдельный test namespace/database; endpoint/TLS/ACL передаются секретным server configuration | Один synthetic snapshot key `roblox:trends:v1:snapshots:<fixtureId>`, hit/miss, ≤30s cache TTL, corruption, controlled connection outage только этого test client | Payload/parent expiry, bounded PG fallback, восстановление; никаких FLUSHALL/изменений shared instance |
| YouTube | Владелец Google project, effective quota и свободный резерв ≥18 other units, server-side restricted API key, ≤3 явно разрешённых public Roblox-related video IDs | Один existing `source_collection` job с explicit IDs; `Query=null`, без automatic Search/recurrence | Current metadata/statistics, actual collected time, job terminal state, observed unit/adapter provenance; не выдуманная 7/14-day history |
| Drive | Выбранный credential lifecycle, Google owner и app-authorized destination, два synthetic uploads из manifest разрешены; cleanup не разрешён | Два existing export jobs одного synthetic report: JSON и CSV; два file IDs, без sharing/permissions changes | queued→completed URL либо точная ошибка; checkpointed file ID, размер/hash, отсутствие duplicate files при ambiguous retry |

YouTube existing path делает Discover+Collect: для ≤3 IDs это 2 `videos.list` calls в успешном run. Adapter допускает 3 HTTP attempts, обычный JobRequest default — 3 attempts: conservative ceiling **18 outbound calls/other units на этот один job**. Это не утверждение account quota и не разрешение сделать 18 запросов без budget review. Search=0. Долгие Retry-After нельзя провоцировать quota exhaustion: проверка 429/cooldown остаётся на fixture transport; реальный ответ, если возникнет сам, фиксируется без немедленного повтора. Второй реальный observation требует отдельного approved call/window; временная история не создаётся изменением timestamps.

Drive normal path — generateIds+multipart POST на format, 4 HTTP calls для двух файлов. При 3 job attempts и worst-case 409→GET после ambiguous upload верхняя оценка — 7 calls/file, 14 total, без OAuth/token helper calls. Тест не создаёт native Docs/Sheets и не меняет чужие файлы. Generated ID фиксируется в durable checkpoint до POST, retry сохраняет тот же ID. Этот first run не требует специально ломать внешнюю сеть/вызывать quota; ambiguity/fault injection на fixture остаётся отдельным доказательством.

## Read-only доступ YouTube

Текущий adapter использует API key и GET публичных ресурсов. Для этого не требуется пользовательский OAuth consent. API key не имеет OAuth `scope`: граница read-only задаётся существующими GET endpoints и server API restriction; не добавлять upload/update/delete методы. Если позже нужны private user resources, отдельное решение — OAuth `youtube.readonly`, не `youtube.upload`/write scopes. Основание: [YouTube getting started](https://developers.google.com/youtube/data/getting-started), [OAuth private data](https://developers.google.com/youtube/data/guides/authentication).

Ключ остаётся у backend, передаётся `X-Goog-Api-Key` (existing implementation), не URL/WinForms/build artifact. Ограничить Google key YouTube Data API и допустимым server egress, где это поддерживается; неизвестный динамический IP не заменяется выдуманным restriction. [Официальные API-key practices](https://docs.cloud.google.com/docs/authentication/api-keys-best-practices). Для recurrence нужны отдельные account/scope/PT-day quota gates [предложения 83](YOUTUBE_RECURRENCE_QUOTA_PROPOSAL.md); этот single-run доступ их не активирует.

## Выбор Drive lifecycle

**Принятый первый bounded pilot — external short-lived access token, управляемый оператором.** Это соответствует нынешнему `GoogleDrive:AccessToken`; новый OAuth service по умолчанию не добавляется. Оператор получает token через разрешённый Google flow, подтверждает `drive.file` и достаточный оставшийся срок на test window, устанавливает его только на backend, перезапускает API/export worker для нового config binding. При 401 run останавливается, token меняется безопасным способом, новая попытка не выдаётся за успешную старую. Секрет не передаётся через чат, CLI argument/history или Git. Это **не** unattended refresh lifecycle для VPS; до отдельного решения Drive на unattended VPS остаётся выключен.

Для постоянного unattended Drive exports альтернатива — отдельный approved OAuth/refresh implementation: зарегистрированный клиент/consent, точный deployment type (server HTTPS callback либо desktop system-browser+loopback+PKCE), secure backend refresh store, expires_in-aware in-memory access token cache, serialized refresh, один forced refresh на 401 и bounded retry, invalid_grant→reconnect required, revoke/disconnect и отсутствие secret в payload/log/WinForms. Не смешивать authorization tokens приложения85 с Google OAuth. Refresh path ещё отсутствует; desktop OOB copy/paste flow использовать нельзя. [Desktop OAuth/PKCE](https://developers.google.com/identity/protocols/oauth2/native-app), [Google token practices](https://developers.google.com/identity/protocols/oauth2/resources/best-practices).

Scope по умолчанию **только `https://www.googleapis.com/auth/drive.file`**, как в existing options. Он даёт доступ к созданным приложением/явно выбранным для него файлам; знание чужого FolderId не расширяет grant. Для теста использовать app-authorized dedicated folder либо явно согласованный default My Drive destination. Не требовать all-Drive scope для обхода folder permission. [Официальные Drive scopes](https://developers.google.com/workspace/drive/api/guides/api-specific-auth). Тип аккаунта/Shared Drive policy неизвестен, Shared Drive/domain delegation не добавляются автоматически.

Refresh token также может истечь/быть отозван. Для external consent screen в Testing Google описывает 7-day refresh expiry, кроме ограниченного набора basic identity scopes; Drive туда не относится. Это нужно учитывать при выборе production lifecycle, не обещать вечный token. [Официальные expiry условия](https://developers.google.com/identity/protocols/oauth2/#expiration).

На dev shared User Secrets используются только как local-development transport; они не шифруют значения и не являются production secret vault. Для Linux87 нужны owner-managed secret files/secret provisioning с правами и отдельной rotation/restart процедурой. [Microsoft User Secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-10.0).

## Найденные prerequisites текущего кода

- `GoogleDriveOptions`/`IOptions` — внешний AccessToken без expiry metadata, refresh или автоматической rotation. Не называть существование непустой строки validated live access.
- `GoogleDriveClient` теперь сохраняет Retry-After delta/date для 429/5xx через existing `JobExecutionException.RetryNotBeforeUtc` и injected TimeProvider. Invalid/missing headers используют общий backoff; past dates не создают negative delay; >1day и огромные numeric deadlines не сокращаются, worker завершает job существующим source_retry_after_exceeds_job_budget. Это проверено fake transport/actual worker/owned PG; не разрешение провоцировать rate limits.
- Явная redaction Authorization добавлена в GoogleDrive HttpClient registration и проверена на actual HttpClientFactory Trace logs; YouTube уже явно redacts `X-Goog-Api-Key`. Logs/evidence содержат только status/reason/resource IDs/hash/byte count, без token/Authorization header/full credential URL.
- Existing Drive payload bound 4 MiB, metadata bound 64 KiB, 60s export timeout и checkpoint identity сохраняются. [Multipart uploads](https://developers.google.com/workspace/drive/api/guides/manage-uploads), [generateIds](https://developers.google.com/workspace/drive/api/reference/rest/v3/files/generateIds), [ошибки Drive](https://developers.google.com/workspace/drive/api/guides/handle-errors).

## Redis scope и cleanup

Runtime cache использует GET и TTL writes/invalidation одного prefix; pinned StackExchange.Redis 3.4.5 реально отправляет SETEX/PSETEX и UNLINK, что подтверждено [actual TCP/PG acceptance](REDIS_NETWORK_ACCEPTANCE.md), 1 MiB payload bound, 30s freshness и проверку authoritative PG expiry перед выдачей. Fallback limiter допускает ≤8 concurrent PG reads; cache connection/operations bounded 1s. Для теста отдельные credentials/namespace/instance; ACL учитывает реальные connection-handshake команды используемой библиотеки, а не выдаёт `+@all` ради удобства. [Redis ACL](https://redis.io/docs/latest/operate/oss_and_stack/management/security/acl/). Outage имитировать только выделенному test client/owned process, не останавливать общий Redis.

По завершении удаляются **только согласованные test Redis keys**. Drive cleanup требует отдельного выбора: рекомендован trash ровно двух file IDs после сверки hashes/URLs, без permanent delete/удаления folder/изменения shares. Два uploads из текущего manifest разрешены пользователем 2026-10-21, но не выполнены: credentials/owner/destination отсутствуют. Cleanup/trash не разрешён и не выполняется. Сроки всех остальных Drive exports/backups/logs — самостоятельный gate87, PostgreSQL TTL не удаляет внешние копии.

## Минимальные решения до следующего действия

1. Выбор external short-lived token pilot принят 2026-10-21; реализация OAuth/refresh сейчас не требуется. Два synthetic uploads из manifest уже разрешены, без permissions changes; предоставить owner/destination и credentials безопасным способом. Cleanup остаётся неразрешённым. Не передавать сам token в чат.
2. Owned Redis network acceptance PASS, production Redis scope остаётся отдельным deployment gate. Нужны YouTube Google project/effective quota/reserve/≤3 public video IDs; credentials установить выбранным server-side способом. При отсутствии inputs эти live пункты остаются access/config gate, а подготовленные local fixtures не выдаются за внешнюю приёмку.

Дата всех primary-source проверок: 2026-10-21. External token lifecycle и ровно два synthetic uploads из manifest приняты; аккаунты/credentials отсутствуют, cleanup не разрешён. YouTube quota/access отсутствуют, отдельный gate открыт. Retry-After/redaction code86 проверен: Export unit 66/66, actual worker 8/8, owned PG Export Integration 12/12 PASS; Release builds 0 warnings/errors. Evidence artifacts/verification/task86/{drive-unit1,drive-worker1,drive-pg1}.trx и *.log. External calls/uploads=0. Secrets не менялись.


Уточнение пользователя 2026-10-21: **Drive пока не настроен**, live gate остаётся открытым; разрешение ровно двух uploads не заменяет отсутствующие owner/destination/credentials. Cleanup не разрешён. VPS/DNS/TLS отсутствуют; подготовлена только локальная Linux поставка87. **Пользовательская БД остаётся без изменений; её backup/DDL/rehearsal не выполняются.** Owned fixtures используют отдельные ephemeral resources и не копируют пользовательские данные.
