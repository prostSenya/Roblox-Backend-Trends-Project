2026-11-17 — Эксплуатационный checkpoint [102](TASK_102_VPS_TLS_RENEWAL.md): исправлен реальный сбой renewal из-за Caddy на80; новый production certificate, штатный deploy-hook, staging dry-run с hook и trusted/authenticated API с Windows PASS. [Runbook](../docs/VPS_TLS_RENEWAL.md). Этот TLS-ремонт не закрывает остальные пункты общей серверной приёмки.

# TASK 87 — Готовность ограниченного серверного профиля

Обновление expanded modes 2026-10-23: оператор применил helper и получил три active. API подтвердил новые running worker instances, Recommendations29 игр, Developer0, Candidate server opt-in=true/eligible508. Control пока revision2/candidate=false — осталось включить Candidate в UI. [Факты и оставшийся шаг](../docs/VPS_EXPANDED_DISCOVERY.md); факт завершённого Developer обхода/замеров Candidate не заявляется.

2026-10-23: пользователь явно поручил включить Genre/Candidate/Recommendations/Developer. Genre уже входит в Charts Discovery. Для остальных подготовлены [операторский helper и команды](../docs/VPS_EXPANDED_DISCOVERY.md): три JSON с приватными backups/сохранением прав, перезапуск API+collection+scheduler, затем Candidate control через существующий UI. Локальный temp smoke helper PASS, независимый review без блокеров. Фактическое применение на VPS и новые live результаты ещё не подтверждены; текущие принятые Charts режимы сохраняются.

Актуальный checkpoint 2026-10-23: пользователь подтвердил remote Compatible/HTTP200 и 132 игры в исправленном WinForms каталоге, разрешил UFW8443 для любых IP и сохранил Scheduler revision2 (Charts Discovery/Measurements включены; Candidate/Catalog выключены). Read-only API в 06:26 UTC подтвердил новый автоматический Discovery completed, tracked132/pendingMeasurements132/failed0, очередь queued132/running1/completed2/failed0. Свежие heartbeat всех четырёх worker roles приняты; первые успешные collection measurements/CCU ещё ожидаются. [Live evidence и оставшиеся gates](../docs/VPS_LIVE_ACCEPTANCE_2026_10_23.md). Старые checkpoints ниже исторические, включая прежнее отсутствие auth в старом frontend checkout.

Дополнительная проверка 2026-10-22 из Windows агента: обычный `Invoke-WebRequest https://168.113.171.225:8443/health/live` без отключения TLS вернул HTTP200 и `{"status":"healthy"}`. Клиентский handoff требует уточнения: текущий соседний checkout `E:/Git/Roblox-Trends-WinForms` (main/ac1b665) содержит BackendOptions только ProfileName/BaseUrl/TimeoutSeconds и HttpClient без bearer; готового remote auth profile здесь нет, `E:/Git/BuildWinForms` отсутствует. Прежние ссылки на существующий готовый профиль не являются подтверждением текущего клиента. Для подключения нужен актуальный выпуск с auth либо отдельная реализация в frontend; клиент не изменялся в рамках backend scope.

Checkpoint пользователя 2026-10-22: recovery без повторного SCP выполнен; production ACME account зарегистрирован, сертификат IP получен (истекает 2026-10-29), simulated renewal и deploy-hook PASS. Все 6 этапов установщика завершились: `PASS: trusted HTTPS, database readiness, authentication, capabilities, identity, API and worker services.` Подтверждены собственная PostgreSQL, API/workers и UFW allowlist текущего клиентского IP по успешному выводу установщика. База пустая, source scheduling paused; локальная история не переносилась. Адрес `https://168.113.171.225:8443`, приватные credentials на VPS в `/root/roblox-trends-access`. Следующий шаг — trusted HTTPS из Windows и настройка/приёмка клиента. Фактическое плановое renewal, второй IP и backup/restore ещё не проверены. Старые checkpoints ниже исторические.

Текущая точка: ready descriptor90 восстановлен/опубликован после сообщения пользователя о missing VPS-READY.json; действующий архив проверен текущим verifier и Windows PowerShell5 -CheckOnly без контакта с VPS. Повторить Deploy-Server.cmd; фактическую серверную установку по-прежнему выполняет пользователь, её результат ещё не получен.

## Актуальный checkpoint 2026-10-22

Пользователь выполняет команды на VPS сам. Подтверждены Ubuntu24.04/x86_64, kernel6.8.0-147, SSH168.113.171.225:22, Docker/Compose/hello-world, синхронизированный UTC/NTP, UFW active+startup/allow22+80 IPv4/IPv6 и новый SSH login. Домен/DNS явно исключены; целевой API — https://168.113.171.225:8443.

- [x] Certbot5.8.0 установлен по повторной snap попытке; ошибка отменённой загрузки больше не повторилась.
- [x] Пользователь подтвердил IP standalone shortlived certonly --dry-run: `The dry run was successful`. Учетная запись staging зарегистрирована самим оператором; email/согласие не автоматизировались и в репозитории не хранятся.
- [x] Подтверждён snap.certbot.renew.timer → snap.certbot.renew.service, следующий запуск на скриншоте 2026-10-22 16:20UTC. Это наличие таймера, не доказательство фактического production renewal/handoff.
- [x] Выполнить готовый установщик [90](TASK_90_SIMPLE_VPS_INSTALLER.md): по выводу пользователя все 6 этапов PASS, production IP certificate получен, simulated renewal/hook PASS, HTTPS/DB/auth/capabilities/identity/API/workers приняты на VPS. Клиентская и последующая эксплуатационная приёмка отдельно.
- [ ] Подключить существующий клиент через его remote profile (URL/личный token), подтвердить реальные действия/историю и остальные критерии87 ниже. Local user DB не переносится и не меняется, Drive/YouTube не включаются.

По просьбе пользователя вместо пошагового администрирования подготовлен простой запуск через Deploy-Server.cmd; локальная 90 выполнена, [новый архив и результаты](../docs/VPS_INSTALLER_VERIFICATION.md) готовы. Точка продолжения — выполнение проверенного пакета 90 пользователем. [История ручной подготовки/ошибок](../docs/history/VPS_MANUAL_SETUP_CHECKPOINTS_2026_10_22.md) сохранена отдельно. Первичный план 2026-10-21 ниже исторический; локальные и deployed gates различаются.

Дата: 2026-10-21. **Статус: в работе; локальная Linux runtime 10.0.13 поставка принята, deployed acceptance открыта.** Пользователь выбрал Linux x64 VPS и принял Ubuntu 24.04 LTS/direct Kestrel HTTPS 8443/systemd 2026-10-21; это не авторизация deployment. Родитель — [TASK](TASK.md), порядок — [ROADMAP_TASKS](ROADMAP_TASKS.md).

## Проблема

Ubuntu 24.04/direct Kestrel HTTPS 8443/systemd topology приняты для локальной поставки; auth85 реализован и проверен. Фактические VPS/DNS/TLS/доступ, provisioning/rotation, deployed recovery и lifecycle logs/backups/Drive exports отсутствуют либо ещё не согласованы. Пользователь попросил подготовить локальную поставку; local package/fixtures не объявляются эксплуатацией сервера.

## Ожидаемый наблюдаемый результат

Минимальный reviewable план и проверенный выбранный server profile для существующих API/worker roles, с явными external deployment/configuration gates.

Тип остатка: **Отложенная server/production эксплуатация; подготовка не означает deployment.**

## Границы

Не добавлять Kubernetes/service mesh/новый платный cloud stack. Не выполнять deployment, изменять аккаунты/сервер или удалять external files/backups по поручению только на документацию.

## Критерии и объяснённый чек-лист

- [x] **Собрать локальные Linux outputs и проверить HTTPS.** API/Worker self-contained linux-x64 с explicit RuntimeFrameworkVersion=10.0.13, audit=true/all/low, separate RID locks, preserved normal/win SHA256 и final runtime13 positive HTTPS 8-case PASS; [отчёт](../docs/LINUX_RELEASE_VERIFICATION.md). Это локальная приёмка, VPS rollout остаётся открытым.
- [x] **Подготовить конкретный локальный профиль.** [Unit/config/runbook](../deploy/linux-x64/README.md) сохранены, ключи сверены с текущим кодом; primary sources датированы 2026-10-21. Это подготовка для root review, не server acceptance.
- [x] **Проверить native Linux analysis-worker lifecycle локально.** [Отчёт](../docs/LINUX_WORKER_ACCEPTANCE.md): actual PG/schema 23, два synthetic jobs, SIGINT/SIGKILL/SIGTERM, естественный 2-minute lease reclaim attempt 2 и ровно один snapshot на job PASS. Все owned процессы/PG остановлены. Windows PG через WSL не объявляется deployed Linux PG/systemd acceptance.

- [ ] **Ограничить topology и ownership.** Выбрать host/OS/process isolation/roles/start-stop/recovery и владельца конфигурации; определить минимальные requirements, не расширяя автоматически до общей платформы. **Состояние:** локальная подготовка описана ниже; server facts/approval/deployed evidence ещё отсутствуют.

- [ ] **Определить TLS/auth/secrets rollout.** Согласовать remote политика 85, provisioning/rotation и migration compatibility/backup restore; production secrets никогда не входят в repository/package/log. **Состояние:** локальная подготовка описана ниже; server facts/approval/deployed evidence ещё отсутствуют.

- [ ] **Решить внешние lifecycle policies.** Явно определить хранение технических логов/backups/Drive files и связь с 45d application data; не удалять и не освобождать от retention молча. **Состояние:** локальная подготовка описана ниже; server facts/approval/deployed evidence ещё отсутствуют.

- [ ] **Подготовить операционную проверку.** Readiness/liveness/source degraded, source isolation/quotas, telemetry destination, restart/crash/reclaim и rollback оценить на выбранном controlled profile. **Состояние:** local API HTTPS и native analysis-worker signals/natural reclaim PASS; deployed systemd/Linux PG, telemetry, rollback и server facts/approval ещё открыты.

- [ ] **Разделить подготовку и развёртывание.** Сохранить reviewed config/runbook без secrets, результаты controlled smoke и отдельный статус фактического серверного rollout. Без доступа/разрешения deployment остаётся открытым. **Состояние:** локальная подготовка описана ниже; server facts/approval/deployed evidence ещё отсутствуют.

## Исходные основания

- [.agents/references/PROJECT_DESIGN_DOC.md](../.agents/references/PROJECT_DESIGN_DOC.md) — §2/3/5/12 target AdminVPS и изолированные workers.
- [.agents/references/INFRASTRUCTURE.md](../.agents/references/INFRASTRUCTURE.md) — observability/deployment/secrets и внешние retention decisions.
- [scripts/Start-Local.ps1](../scripts/Start-Local.ps1) — существующая локальная operational entry point.
- [src/Roblox.Trends.Worker/WorkerProcessSupervisor.cs](../src/Roblox.Trends.Worker/WorkerProcessSupervisor.cs) — существующий supervisor, не доказательство серверного rollout.
- [docs/LOCAL_DATABASE_SETUP.md](../docs/LOCAL_DATABASE_SETUP.md) — разделение локальной БД и будущего сервера.

## Зависимости и gates

[77](../docs/history/BACKEND_77_OPERATIONAL_RETENTION_ACCEPTANCE.md), [85](../docs/history/BACKEND_85_REMOTE_API_ACCEPTANCE.md)

Потребители в отдельном frontend-репозитории:

- [F82](../../Roblox-Trends-WinForms/docs/history/FRONTEND_82_REMOTE_PROFILE_ACCEPTANCE.md) — интеграция/приёмка после соответствующего server gate; клиентский код не входит в эту backend-задачу.

## Будущие проверки

JSON/source-key static review, Linux publish/locked restore, WSL unit fixture syntax и actual Production loopback HTTPS 8-case smoke PASS. На VPS ещё необходимы real TLS/auth/readiness/worker recovery/migration/restore acceptance; доступа нет, пользовательская БД не изменяется и её backup/DDL/rehearsal не выполняются. Внешний rollout — отдельный явно разрешённый gate, не выполнялся.

## Фактический прогресс и точка продолжения

2026-10-21 подготовлен [reviewable Linux x64 profile/runbook](../deploy/linux-x64/README.md): direct Kestrel HTTPS 8443, PostgreSQL/optional Redis loopback, два непривилегированных Unix accounts, существующие отдельные roles под systemd; новые source/capture opt-ins false. Два unit templates и два JSON templates используют нынешний host/config binding через отдельный --contentRoot; нет новых services/frameworks, environment/CLI secrets, proxy trust либо certificate bypass. Ubuntu 24.04 LTS/direct Kestrel HTTPS 8443/systemd приняты пользователем для подготовки; official .NET 10 support проверен повторно 2026-10-21. Локальная WSL Ubuntu 24.04.3 LTS x64/systemd 255 доступна, фактический VPS не предоставлен. JSON placeholders намеренно fail closed до provisioning. Есть последовательность schema/backup/controlled start/reclaim/rollback и чёткие gates 82/83/85/86; external logs/backups/Drive retention предложены отдельно и не считаются принятыми. Static validation и exact evidence фиксируются в artifacts/verification/task87. Локальные API/Worker Linux publish/locked restore PASS; обычные 36 normal/win locks SHA256 сохранены, ordinary solution assets восстановлены. WSL fixture unit syntax verify0, fail-closed startup и actual positive HTTPS loopback 8 cases PASS (ordinary curl --cacert, untrusted TLS rejected; noauth401/auth200/emptyPG503/incompatible409). Owned API остановлен, test keys/config удалены с UID/marker/resolvedpath проверкой. [Exact report](../docs/LINUX_RELEASE_VERIFICATION.md), manifest и evidence в artifacts/verification/task87. Реальные VPS/DNS/TLS/capacity/systemd service runtime/backup/restore/deployment не проверялись. Пользовательская БД остаётся без изменений; её backup/DDL/rehearsal запрещены текущим решением. Root рассматривает конкретные файлы; до server inputs остаётся локальный подготовленный результат.



Servicing gate 2026-10-21 закрыт локально: official latest/security runtime 10.0.13 выбран через CLI pin только для self-contained Linux, existing SDK 10.0.301/TFM net10.0/DTO не менялись. API/Worker regenerate Linux locks→audit=true/all/low locked restore→publish PASS; оба includedFrameworks и actual CoreLib version=10.0.13. Final HTTPS 8/8 PASS, owned process stopped/temp removed. Ordinary solution locked audit restore PASS без RuntimeFrameworkVersion pin, все 36 normal/win SHA256 совпали со snapshot. Текущий manifest/report указывают artifacts/linux-x64-runtime13; старые runtime9 artifacts исторические. Реального VPS/Drive/YouTube доступа и разрешения менять user DB по-прежнему нет.

Финальный native bootstrap дополнительно проверен: оба ELF apphosts совпали с Host.linux-x64/10.0.13 template BuildID; Worker stale incremental apphost9 исправлен только verified untracked RID cache removal + pinned publish. После fix native/unit smoke PASS, ordinary locked audit assets восстановлены,36 normal/win hashes целы. Exact evidence/report обновлены; build graph terminal, дальнейших build/obj изменений не планируется.
