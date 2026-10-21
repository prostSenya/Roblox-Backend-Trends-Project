# Локальная Linux x64 поставка — TASK 87

Дата: 2026-10-21. Пользователь принял Ubuntu 24.04 LTS/direct Kestrel HTTPS 8443/systemd **для подготовки**. VPS/DNS/TLS/доступа пока нет; разрешены только локальные artifacts/fixtures. Пользователь отдельно указал оставить пользовательскую БД без изменений: её backup/DDL/restore rehearsal не выполняются. [Runbook/config/units](../deploy/linux-x64/README.md) подготовлены; это не deployed acceptance.

## Release outputs

- API: `artifacts/linux-x64-runtime13/api/`, 372 files, 123268966 bytes.
- Worker: `artifacts/linux-x64-runtime13/worker/`, 362 files, 119904661 bytes.
- Existing SDK **10.0.301**, `net10.0`, self-contained `linux-x64`, included Microsoft.NETCore.App и Microsoft.AspNetCore.App **10.0.13**; explicit CLI RuntimeFrameworkVersion pin, SDK/TFM не менялись. Официальный [releases.json](https://raw.githubusercontent.com/dotnet/core/main/release-notes/10.0/releases.json), проверенный 2026-10-21: latest runtime 10.0.13, security release 2026-10-13. Прежние runtime9 outputs/evidence исторические; текущая поставка использует 13.
- API/Worker содержат одинаковый Contracts **1.1.0.0**, SHA256 `9cfca1a3ed2faefc7a3a2009226bf3f9e5c7cd4657c746abda3f9f5bbf6c51a0`. DTO/version/public package не менялись и не перепубликовывались.
- [linux-release-manifest.json](../artifacts/verification/task87/linux-release-manifest.json): SHA256 каждого output/input source file, aggregate fingerprint, HEAD и явное uncommitted workspace scope. HEAD сам по себе не описывает этот срез. Outputs ignored, `git check-ignore` подтверждён.

Две финальные publish команды PASS, warnings/errors в логах отсутствуют: [api-linux13-publish.log](../artifacts/verification/task87/servicing13/api-linux13-publish.log), [worker-linux13-apphost-publish.log](../artifacts/verification/task87/servicing13/worker-linux13-apphost-publish.log). Это cross-publish на Windows; Linux execution проверен ниже отдельно.

## Locked restore и исправление build configuration

`dotnet restore -r` передаёт `RuntimeIdentifiers`; исходная Directory.Build.props имела fallback RID-lock только для win-x64. Поэтому первоначальный Linux restore выбрал ordinary lock и дал NU1004. Последующий initial force-evaluate при sandbox DNS failure записал failed graph в 14 ordinary locks. Ошибка обнаружена заранее сохранёнными SHA256; **все 14 восстановлены до точных прежних hashes**, включая прежние пользовательские/параллельные 1.1.0 project refs. [existing-locks-before.json](../artifacts/verification/task87/existing-locks-before.json), [ordinary-lock-recovery.json](../artifacts/verification/task87/ordinary-lock-recovery.json). Неуспешные логи сохранены.

Минимальная правка Directory.Build.props выбирает `packages.<RID>.lock.json` также при одном непустом RuntimeIdentifiers без `;`; существующий explicit RuntimeIdentifier/custom NuGetLockFilePath сохраняют приоритет. Multi-RID списку не создаётся filename с `;`; actual MSBuild evaluation [multi-rid-lock-property.log](../artifacts/verification/task87/multi-rid-lock-property.log) даёт пустой NuGetLockFilePath для linux-x64;win-x64.

Созданы **15 отдельных packages.linux-x64.lock.json**, ordinary/win locks не заменены Linux graph. На Windows normal restore API/Worker также содержит host win-x64 apphost graph; это build metadata, выходной runtime остаётся linux-x64. Locks получены initial force-evaluate один раз, затем **обычные `-r linux-x64 --locked-mode` PASS**:

```powershell
dotnet restore RobloxTrendsWebApi/RobloxTrendsWebApi.csproj -r linux-x64 --locked-mode -p:SelfContained=true -p:RuntimeFrameworkVersion=10.0.13 -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low
dotnet publish RobloxTrendsWebApi/RobloxTrendsWebApi.csproj -c Release -r linux-x64 --self-contained true --no-restore -p:RuntimeFrameworkVersion=10.0.13 -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low -p:PublishSingleFile=false -p:RestoreLockedMode=true -o artifacts/linux-x64-runtime13/api
dotnet restore src/Roblox.Trends.Worker/Roblox.Trends.Worker.csproj -r linux-x64 --locked-mode -p:SelfContained=true -p:RuntimeFrameworkVersion=10.0.13 -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low
dotnet publish src/Roblox.Trends.Worker/Roblox.Trends.Worker.csproj -c Release -r linux-x64 --self-contained true --no-restore -p:RuntimeFrameworkVersion=10.0.13 -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low -p:PublishSingleFile=false -p:RestoreLockedMode=true -o artifacts/linux-x64-runtime13/worker
```

Restore/runtime downloads выполнены вне sandbox из-за подтверждённого NuGet DNS boundary; это existing build dependencies, без нового SDK/product service. Первый runtime9 проход выполнялся с audit=false и не считается финальным servicing gate. Текущий проход 13 выполнен с audit=true/all/low без NU190x/других warnings/errors: [graph evidence](../artifacts/verification/task87/servicing13/linux-audit-graph-evidence.json), [API locked audit](../artifacts/verification/task87/servicing13/api-linux13-locked-audit.log), [Worker locked audit](../artifacts/verification/task87/servicing13/worker-linux13-locked-audit.log). Actual CoreLib product version 13 и оба includedFrameworks 13 проверены в [runtime evidence](../artifacts/verification/task87/servicing13/actual-runtime-frameworks.json). После publish `dotnet restore RobloxTrendsWebApi.sln --locked-mode -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low` без глобального RuntimeFrameworkVersion **PASS**, обычные development assets восстановлены; **все 36 original normal/win SHA256 совпадают**. [ordinary-solution-locked-audit-final.log](../artifacts/verification/task87/servicing13/ordinary-solution-locked-audit-final.log). Source Contracts/DTO/deploy.sql не менялись.

## Проверка WSL и units

Root разрешил неинтерактивную локальную WSL проверку. Фактически: **Ubuntu 24.04.3 LTS x86_64, systemd 255.4**. `.NET 10` поддерживает Ubuntu 24.04/x64; self-contained всё равно требует native dependencies, включая ICU74/OpenSSL3t64/CA/tzdata. Primary sources повторно проверены 2026-10-21: [Microsoft Ubuntu support/dependencies](https://learn.microsoft.com/en-us/dotnet/core/install/linux-ubuntu-install?pivots=os-linux-ubuntu-2404&tabs=dotnet10), [официальная .NET10 OS matrix](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md). Не выбирался другой distro/SDK и не устанавливались OS packages.

Оба apphosts — **ELF64 x86-64**, не Windows exe. Original unit verification ожидаемо exit 1: `/opt/...` executables ещё не установлены; DrvFS показывает executable/world-writable mode исходных файлов. Это не замалчивается как original deployment PASS. Для unit syntax использованы owned temporary copies 0644 в /tmp с fixture path mapping к реальным artifacts; original service files не менялись. На VPS unit files должны быть root:root 0644, config/private keys — permissions из runbook.

[wsl-artifact13-verification-final.log](../artifacts/verification/task87/servicing13/wsl-artifact13-verification-final.log): fixture `systemd-analyze verify` **exit 0**. Два actual final runtime13 Linux fail-closed startup cases при чистом environment: API с placeholder hash/expiry отклоняет credentials **exit 134**, worker без PG configuration **exit1**. Это ожидаемые негативные границы до bind/DB, не успешное worker processing. Сохранён первый fixture-only FAIL из-за WorkingDirectory quoting; original units не затронуты. После исправления только fixture mapping повтор PASS.

Ни systemd units, ни Docker daemon/контейнеры, ни серверная конфигурация не устанавливались/не запускались/не изменялись.

## Положительная Linux HTTPS проверка

[linux-positive-https-result.json](../artifacts/verification/task87/servicing13/linux-positive-https-result.json), [runtime13 run.log](../artifacts/verification/task87/servicing13/linux-positive-https13-run.log), [sanitized server log](../artifacts/verification/task87/servicing13/linux-positive-https-server.log): **PASS, все 8 cases повторены на финальном runtime13 Release API**. Fixture перед запуском проверяет includedFrameworks 13 и сохраняет SHA256 apphost; прежний runtime9 smoke сохранён отдельно как исторический.

Один owned subprocess в WSL, Production remote profile, `https://127.0.0.1:0` с OS-assigned ephemeral port, empty PostgreSQL/Redis и без provider calls. Новая fixture CA/leaf SAN127.0.0.1, credentials — случайный token в Python memory, только SHA256 в private fixture config; `curl --config -` получает bearer через stdin, не argv/environment/files. Обычный curl доверяет только `--cacert` fixture CA; TLS validation не отключалась.

| Проверка | Фактический результат |
| --- | --- |
| Обычный curl без fixture CA | TLS rejected, exit 60 |
| Anonymous `/health/live` с `--cacert` | HTTP 200 |
| `/health/ready` без bearer | HTTP 401 |
| Authenticated capabilities, header 1.1.0 | HTTP 200, ContractsVersion=1.1.0, minimum 1.1.0, auth required |
| Authenticated `/api/v1/me` | HTTP 200, exact fixture subject/read+write scopes |
| Authenticated readiness, пустой PG | HTTP 503, отсутствие БД не выдаётся за ready |
| Неизвестный bearer корректной формы | HTTP 401 |
| Authenticated consumer version 2.0.0 | HTTP 409/client_contract_incompatible |

Baseline capabilities без PG — только capabilities/sources.catalog; persistence features не выдуманы. Tokens/hashes отсутствуют в response/server logs/evidence. После проверки **только owned Popen PID** остановлен SIGINT, exit 0; удалён только новый `/tmp/roblox-trends-task87-https-*` после проверки resolved parent/name/UID/ownership marker. Private keys/config не остались; cleanup результата true. Это разрешённый локальный fixture cleanup, не Drive/user data cleanup.

## Открытые gates

Дополнительная [native Linux worker acceptance](LINUX_WORKER_ACCEPTANCE.md) прошла на текущем release13: actual PG/schema23 processing, SIGINT/SIGKILL/SIGTERM, естественный 2-minute lease reclaim и idempotent snapshot PASS. Подробный scope отделяет Windows PG через WSL от deployed Linux PG/systemd; product binaries/Contracts этой проверкой не менялись.

Реальный VPS/DNS/trusted user certificate/secrets отсутствуют. Linux fixture не подтверждает remote firewall, real user credentials, server capacity, systemd restart/namespace behavior, deployed PG/schema/restore, source quotas или provider health. Пользовательская БД остаётся без изменений; backup/DDL/rehearsal её данных не выполняются. Внешние logs/backups/Drive retention остаются отдельным решением.

86: пользователь разрешил ровно два synthetic uploads из текущего manifest без permissions changes, но **Drive пока не настроен** и owner/destination/credentials не предоставлены; cleanup не разрешён. YouTube доступа/квоты нет. Inventory local Redis: первоначально в PATH/services/bundle не найден, но затем отдельный verification agent выполнил owned actual Redis86 acceptance; его точные результаты и resources описаны root/агентом отдельно. Эта Linux13 проверка Redis не запускала; real user/provider/Drive gates не заменяются Redis fixture.


Native apphost servicing также проверен отдельно: incremental Worker cache сначала сохранил bootstrap из 10.0.9, хотя shared frameworks/CoreLib уже были 13. Удалён только разрешённый untracked Worker RID intermediate apphost после workspace/track проверки, затем тот же locked audited pin 13 publish повторён. Финальные API/Worker ELF BuildID=e5f3d821a5f950a680680dda9429cf9713469963 совпадают с выбранным NuGet Host.linux-x64/10.0.13, старый 9 BuildID отличается. [Exact native evidence](../artifacts/verification/task87/servicing13/native-apphost-evidence.json); final unit/native smoke PASS. Другие intermediate/source/user files не очищались; после этого повторно restored ordinary locked/audited assets, 36 normal/win hashes совпадают. Для будущей смены servicing patch использовать чистый build cache либо проверять фактический apphost source/template вместе с includedFrameworks; один runtimeconfig не доказывает свежесть bootstrap.
