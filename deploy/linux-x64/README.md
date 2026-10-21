# Linux x64 VPS — draft 87

2026-10-21. **Пользователь выбрал Linux x64 VPS и дополнительно принял Ubuntu 24.04 LTS/direct Kestrel HTTPS 8443/systemd для подготовки 87 (trusted user decision через root, 2026-10-21).** Эти локальные шаблоны подготовлены для review; сервер/доступ/DNS/сертификат неизвестны, deployment не разрешён и не выполнялся. Ubuntu 24.04 LTS x64 — принятый профиль; фактический VPS/image всё ещё не предоставлен. Новые reverse proxy, контейнерная платформа и сервисы не вводятся.

## Топология и файлы

Один VPS, direct Kestrel HTTPS на TCP 8443, одна существующая PostgreSQL БД; опциональный Redis после86. PG 5432 и Redis 6379 слушают только 127.0.0.1/::1, без публичного bind/port forwarding. Firewall допускает 8443 лишь от согласованных client IPs, когда они известны; текущий SSH port/адрес администратора сохраняется. До получения host facts firewall команды не подготовлены к исполнению.

| Unit/instance | Настройки в отдельном appsettings.json | Первый запуск |
| --- | --- | --- |
| roblox-trends-api | api template, real hashes/expiry/PG/TLS/hostname | После конфигурации и schema gate |
| roblox-trends-worker@analysis | Role=analysis, SourceId=roblox (для этой роли не используется) | После review queued analysis jobs |
| roblox-trends-worker@cleanup | Role=cleanup, SourceId=roblox (не используется) | После принятия retention/backup и preview expired rows |
| roblox-trends-worker@scheduler | Role=scheduler, SourceId=roblox | Только после authenticated подтверждения всех 4 control flags=false |
| roblox-trends-worker@collection-roblox | Role=collection, SourceId=roblox | Только отдельный разрешённый source scope/queue review |
| roblox-trends-worker@export | Role=export, SourceId=roblox (не используется) | Выключен до 86; GoogleDrive AccessToken хранится только здесь и при необходимости в API для enqueue gate |
| roblox-trends-worker@collection-youtube | Role=collection, SourceId=youtube | Выключен до 86 account/quota/API key gate |

В `WorkerSettings.Read` SourceId допускает provider IDs, а не google_drive; export job source определяется payload/queue. Worker config копируется для каждой включаемой instance и её Role/SourceId задаются по таблице. Сам template не запускается. Search/Recs/Developer/Lifecycle, DashboardHistory, alerts, catalog monitoring остаются disabled. SharedBudget=true лишь включает существующий fail-closed лимит всех Roblox attempts, само запросы не создаёт. И API, и Roblox workers используют одинаковую БД и policy 24 rpm/2500 ms; это локальный ceiling, не подтверждение provider quota.

Пути будущей поставки:

```text
/opt/roblox-trends/releases/<release-id>/api/       # self-contained linux-x64, root-owned read-only
/opt/roblox-trends/releases/<release-id>/worker/
/opt/roblox-trends/current -> releases/<release-id>
/etc/roblox-trends/api/appsettings.json            # root:roblox-trends-api 0640
/etc/roblox-trends/worker/<instance>/appsettings.json # root:roblox-trends-worker 0640
/etc/roblox-trends/tls/server.crt                  # real full-chain PEM
/etc/roblox-trends/tls/server.key                  # root:roblox-trends-api 0640
```

Родительские config/tls dirs: root:service-group 0750. Два непривилегированных системных пользователя без login: roblox-trends-api и roblox-trends-worker; release directories/files недоступны им для записи. Все workers имеют один Unix account: это изоляция процессов/restart, не отдельная security boundary между worker roles. API group не выдаётся workers, TLS private key им не нужен. PostgreSQL migrations выполняет оператор отдельно с DDL правами, runtime не получает superuser/CREATE DATABASE ради удобства.

Units используют отдельный ограниченный `--contentRoot /etc/...`: текущие CreateBuilder/CreateApplicationBuilder читают обычный appsettings.json из этой директории. Не требуется новый config provider. JSON templates содержат намеренно невалидные credential placeholders и пустую PG строку: их нельзя установить без provisioning. Secrets передаются оператором в config files с указанными правами, не через CLI/EnvironmentFile/Git/chat. Environment в units содержит только non-secret Production/forwarded settings. Existing User Secrets относятся локальной Development, не этой поставке. Переопределяющие environment/command line значения нужно проверить на сервере без вывода значений.

## TLS, auth и rotation

Оператор предоставляет доверенный certificate для реального DNS name (полная цепочка PEM + private key PEM). API template имеет единственный HTTPS endpoint8443; HTTP listener/redirect/trust bypass не добавляются. AllowedHosts заменяется точным DNS. Certificate/key owner должен обеспечить renewal и контролируемый restart API до expiry; автоматический ACME процесс этим draft не заявляется. `ASPNETCORE_FORWARDEDHEADERS_ENABLED=false`, никакие proxy/forwarded headers не доказывают HTTPS. Требуется реальная TLS validation WinForms без bypass. [Kestrel endpoints](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/endpoints?view=aspnetcore-10.0), [поддерживаемый direct hosting](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/when-to-use-a-reverse-proxy?view=aspnetcore-10.0).

Два researcher tokens — утверждённый 85 профиль: каждый 32 random bytes, base64url; backend хранит только разные SHA256 hashes, subject/name/permissions и UTC expiry provisioning +90 days. Raw tokens передаются владельцам отдельно безопасным каналом, WinForms защищает DPAPI. Их не создаёт этот draft. Scheduler admin дополнительно требует отдельный SchedulerControl:WriteToken и expected revision; второй researcher не получает scheduler.control. При expiry/revoke/hash rotation перезапустить API, доказать старый401/новый200. Не хранить Google OAuth token в RemoteAccess credential. Actual semantics — [REMOTE_API_ACCESS](../../docs/REMOTE_API_ACCESS.md).

## Publish, schema, последовательность и recovery

Локальные API/Worker self-contained Linux outputs собраны и проверены в WSL; exact commands/hashes и границы проверки — [отчёт87](../../docs/LINUX_RELEASE_VERIFICATION.md). Для воспроизводимого self-contained Linux publish используются отдельные RID locks, explicit servicing pin RuntimeFrameworkVersion=10.0.13 и locked restore с NuGet audit=true/all/low. Pin передаётся только этим CLI, global SDK/TFM не меняется. Runtime 10.0.13 — security release 2026-10-13 по [официальному releases.json](https://raw.githubusercontent.com/dotnet/core/main/release-notes/10.0/releases.json); прежняя локальная runtime 10.0.9 проверка историческая. Servicing13 final audit/publish/HTTPS acceptance PASS; актуальные outputs — artifacts/linux-x64-runtime13/api и worker:

```powershell
dotnet restore RobloxTrendsWebApi/RobloxTrendsWebApi.csproj -r linux-x64 --locked-mode -p:SelfContained=true -p:RuntimeFrameworkVersion=10.0.13 -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low
dotnet publish RobloxTrendsWebApi/RobloxTrendsWebApi.csproj -c Release -r linux-x64 --self-contained true --no-restore -p:RuntimeFrameworkVersion=10.0.13 -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low -p:PublishSingleFile=false -p:RestoreLockedMode=true -o artifacts/linux-x64-runtime13/api
dotnet restore src/Roblox.Trends.Worker/Roblox.Trends.Worker.csproj -r linux-x64 --locked-mode -p:SelfContained=true -p:RuntimeFrameworkVersion=10.0.13 -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low
dotnet publish src/Roblox.Trends.Worker/Roblox.Trends.Worker.csproj -c Release -r linux-x64 --self-contained true --no-restore -p:RuntimeFrameworkVersion=10.0.13 -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low -p:PublishSingleFile=false -p:RestoreLockedMode=true -o artifacts/linux-x64-runtime13/worker
```

Manifest с source scope/exact Contracts 1.1.0/SHA256 каждого output/input сохранён в artifacts/verification/task87/linux-release-manifest.json. Перед будущим rollout оператор сверяет actual revision/migration list с reviewed deployment script. SDK отсутствует на VPS при self-contained publish; native OS dependencies всё равно нужны. Для предложенной Ubuntu 24.04 сверить список Microsoft (включая ICU74/OpenSSL3t64/CA/tzdata) с actual image, не переносить список для 26.04. [Официальные dependencies](https://learn.microsoft.com/en-us/dotnet/core/install/linux-ubuntu-install?pivots=os-linux-ubuntu-2404&tabs=dotnet10), [.NET10 supported OS](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md).

Порядок будущего rollout после отдельной авторизации. **Сейчас пользовательская БД остаётся без изменений: её backup/DDL/rehearsal не разрешены и не выполняются.** Подготовка далее относится к будущему VPS и новому disposable test corpus, без копирования пользовательских данных:

1. Подтвердить host/distro/x64, capacity/free disk, DNS/certificate chain, UTC clock/NTP, PG version/schema, secret owners, backup/restore policy и сетевой allowlist. Recovery проверяется на отдельно созданном disposable corpus; пользовательская БД и её данные в этом плане не используются.
2. После отдельного server/data lifecycle решения проверить backup/restore нового test corpus. Просмотреть актуальный `src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql`, применить approved migrations отдельно; никакого startup Migrate. Для несовместимой схемы rollback требует reviewed restore, переключение старых binaries само схему не откатывает.
3. Установить release/config и units, проверить `systemd-analyze verify` на actual distro. `Type=simple` соответствует нынешнему host, Notify readiness не заявляется. Не включать worker supervisor вместе с этими direct units: systemd уже владеет restart отдельных процессов. Restart on-failure 10s и start-limit 5/300s останавливают бесконечный crash loop; SIGINT/90s дают текущим bounded operations завершиться или сохранить recoverable lease до expiry; остановка не обещает немедленного освобождения running job. [systemd service](https://www.freedesktop.org/software/systemd/man/255/systemd.service.html), [sandbox/config semantics](https://www.freedesktop.org/software/systemd/man/255/systemd.exec.html).
4. Поднять API; обычный TLS client проверяет /health/live 200, missing bearer /health/ready 401, researcher /health/ready 200 лишь при актуальной schema. GET capabilities/me с Contracts 1.1.0 должен вернуть нужные features/identity; expired/unknown 401, incompatible 409. Headers/токены не записывать в shell history/log evidence. Liveness не обещает provider health.
5. Через authenticated scheduler control остановить все 4 flags с правильной revision, подтвердить GET; просмотреть existing queues до включения collector. Запустить только согласованные analysis/cleanup/scheduler units; проверить heartbeats/role/source/leases. Для systemd direct owner launcher proof может быть unknown: не подделывать supervisor pulse/ExpectedWorkers как доказательство владения.
6. Подтверждённые 83/84 opt-ins включать отдельным config change; Search/Recs/Developer одинаково у scheduler и collector, DB-only captures только scheduler. Перезапуск не делает backfill. YouTube/Drive live 86 и новые источники 82 остаются отдельными gates.
7. На clone остановить конкретный worker во время owned job, после lease expiry доказать reclaim/нет duplicate result/checkpoint; проверить Postgres outage readiness503 и recovery, optional Redis outage fallback только на test resource. Источники degraded/manual отражаются текущей diagnostics, не healthy fiction.
8. Rollback: остановить затронутые units, проверить schema compatibility сохранённого release, переключить current на заранее проверенный release и restart. Не удалять старый release/backup до принятого срока; не делать destructive down migrations автоматически.

## Логи, backups, exports: отдельное решение перед deployment

Текущий draft направляет structured operational output в existing journald. Он **не настраивает** server-wide vacuum/retention и не выдаёт его defaults за принятую политику. Не логировать request/response bodies, Authorization/API keys, raw Google tokens, SQL sensitive parameters; metadata/logs не расширяют 77 узкое control-plane TTL исключение.

Конкретный вариант для review: service logs ≤7 days и ≤256 MiB в выделенном журнале; daily encrypted PG backups ≤7 days с отдельным операторским доступом, restore только изолированно, Drive pilot trash только 2 согласованных IDs после 86. Это **предложение**, не принятые сроки/разрешение удаления. Backup может содержать expired application rows до удаления самой копии:45-day online visibility не означает45-day physical erasure внешних copies. При требовании strict physical45d нужна другая approved backup/redaction схема до запуска; не молча вводить исключение. Disk/RPO/RTO и фактический backup tool ещё не выбраны; jobs/cron по draft не создаются.

## Локальная проверка и оставшиеся gates

JSON templates parsed и keys сверены с current source, source/capture opt-ins=false. API/Worker Linux runtime 10.0.13 publish + locked restores с NuGet audit=true/all/low PASS, все 36 ordinary/win lock SHA256 сохранены; ordinary solution assets восстановлены. WSL Ubuntu 24.04.3 x64/systemd 255: mapped fixture units verify0, negative startup boundaries PASS, positive Production remote HTTPS fixture 8 cases PASS через обычный curl --cacert без bypass. Fixture API остановлен, новые test keys/config удалены по ownership marker/UID/resolved path. Exact evidence и границы — [отчёт87](../../docs/LINUX_RELEASE_VERIFICATION.md). Original /opt units не установлены; VPS/DNS/реального TLS/доступа нет, server capacity/systemd deployment/recovery/restore и внешние lifecycle policies ещё открыты. Никаких OS packages/services/firewall/remote files не устанавливалось и не менялось. Drive пока не настроен; uploads 2 разрешены только из текущего manifest, cleanup не разрешён.

Дата primary-source проверки:2026-10-21. [Конфигурация/default precedence и content root](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/?view=aspnetcore-10.0); systemd не рекомендует Environment для secrets, поэтому draft использует current JSON-file binding с root-owned permissions.
