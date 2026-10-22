# Готовая серверная поставка — проверка 2026-10-22

## Результат и границы

Подготовлены Windows launcher [Deploy-Server.cmd](../Deploy-Server.cmd)/[Deploy-Vps.ps1](../scripts/Deploy-Vps.ps1), Linux [установщик](../deploy/linux-x64/configure.py), [entrypoint](../deploy/linux-x64/install.sh), certificate hook/status и [builder](../scripts/Build-LinuxServerPackage.ps1). Это новая установка на выделенном Ubuntu24.04/x64 с текущими Docker/Certbot; существующая пользовательская БД не переносится/не изменяется. [TASK90](../Tasks/TASK_90_SIMPLE_VPS_INSTALLER.md) отделяет локальную готовность от реальной серверной приёмки [87](../Tasks/TASK_87_SERVER_PROFILE_READINESS.md).

Архив содержит текущие self-contained Linux API/Worker runtime10.0.13, Contracts1.1.0 и SQL23. Нативные ELF apphost fingerprints фактически проверенных runtime binaries совпадают с переупакованными без повторного publish. Обычные/win36 lock files сохранены; затронутые build-generated tracked obj возвращены к исходному состоянию. Клиент/DTO/product logic не менялись.

## Выполненные проверки

- [Safety manifest](../artifacts/verification/task90/installer-safety-manifest.json):11 tests PASS в отдельном Linux/Python/OpenSSL контейнере. Проверены отказ при изменённом бинарнике/лишнем файле/path traversal/symlink directory, запрет follow secret symlink, отказ чужому контейнеру/каталогу и отсутствующему initialized volume, отсутствие raw bearer в API config. Реальный OpenSSL проверяет неправильный IP/private key; valid pair устанавливается через atomic symlink с0640. [Воспроизводимый тест](../scripts/Test-VpsInstaller.py).
- [Runtime manifest](../artifacts/verification/task90/runtime-smoke-20261022-124548/acceptance-manifest.json):12 checks PASS на owned internal Docker network. Реальная PostgreSQL18.6/SQL23, bootstrap_sql установщика, NOSUPERUSER/NOCREATEDB/NOCREATEROLE runtime, DDL denied/DML работает, controls paused. Native Linux API даёт trusted synthetic-IP HTTPS/live200/unauth ready401/auth ready200/unknown401, обе researcher identities/Contracts1.1.0. Отдельный клиент отвергает недоверенный TLS. Native analysis-worker пишет heartbeat и корректно завершает SIGINT/stopped heartbeat, jobs0. [Воспроизводимый runner](../scripts/Test-LinuxServerRuntime.py).
- Cleanup runtime fixture PASS: удалены только owned контейнеры/сеть, synthetic secrets очищены; пользовательская БД/провайдеры не вызывались. Первый failed harness run сохранён: [manifest](../artifacts/verification/task90/runtime-smoke-20261022-124308/acceptance-manifest.json); ошибка публикации порта internal Docker network исправлена клиентом в namespace API, изоляция providers сохранена.
- Builder: audited evaluated→locked Linux restores/publish PASS; package SHA256SUMS/exact file list/runtime/Contracts/schema/ELF/modes проверяются; повтор существующего output отвергается до build. Repackage проверяет исходный пакет и неизменность C#/project/SQL inputs, копирует те же app/db bytes и новые reviewed installer files, не запускает повторный publish. `VPS-READY.json` публикуется локально только после финальной проверки архива.
- Независимый read-only review обнаружил и исправил реальные проблемы до выдачи пакета: OpenSSL x509-checkip exit0 при mismatch заменён verify-verify_ip; refusal при missing DB volume; TCP pg_isready вместо временного init socket; проверки unit/hook/vendor collisions; pinned image/mount/loopback invariants; exact migration IDs при resume; единая certificate-handoff lock; сохранение operator config на rerun. Второе review не выявило release blockers.
- Python/PowerShell AST и git diff --check PASS. Повторные широкие C# suites не запускались: product code не менялся, проверена актуальная Linux поставка на реальном runtime/PG и новые privileged deployment boundaries.

## Что выполняется на VPS после запуска оператором

Оператор уже подтвердил Ubuntu/update/reboot/SSH/Docker/UFW/Certbot5.8.0, successful IP staging dry-run и snap.certbot renewal timer. Production certificate ещё не выпущен. Полный installer orchestration на реальном systemd/VPS/реальном CA и реальное продление не выполнялись агентом.

Установщик: проверяет archive/ownership, создаёт только свой PostgreSQL18.6 (immutable image digest, loopback55432/root-only password file), применяет вложенную схему и pauses controls до workers. Создаёт раздельные непривилегированные API/worker accounts/configs и operator credential files0600. Получает доверенный production IP certificate через интерактивный Certbot, проверяет SAN/chain/expiry/matched key/leaf, ставит atomically matched pair и root deploy-hook. Тестирует renewal/deploy-hook, запускает native services и проверяет обычный trusted HTTPS/identity/readiness/auth/paused controls. Windows launcher дополнительно проверяет внешний HTTPS live без bypass после завершения SSH.

Фактический вывод VPS может обнаружить проблемы provider firewall/ACME/пакетов. При ошибке прогресс сохраняется, тот же пакет можно повторить; чужие resources/upgrades/lost volume не изменяются автоматически. До полученного PASS реальный deployment готовым не объявляется. Естественное последующее production renewal остаётся эксплуатационной приёмкой87, startup dry-run его не подменяет.

## Подключение клиента и открытые пункты

WinForms автоматически не переключается: после успешной установки пользователь вводит URL и свой bearer из `/root/roblox-trends-access/researcher-1.json` в существующий remote profile. Второму исследователю предназначен отдельный файл. Нельзя отправлять эти файлы/токены в чат. Шаблон backend не зависит от конкретного UI клиента.

Новая БД первоначально пустая, scheduler paused; ручные Roblox/analysis jobs обслуживаются workers. Автоматические source/capture opt-ins, Drive/YouTube и перенос локальной истории не включаются скрыто. Redis в первом запуске не настроен (логическая корректность сохранена), restore/backups/log/export lifecycle, второй client IP и реальные accumulated history/provider acceptance сохраняют свои отдельные gates.
