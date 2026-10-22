# Готовая серверная поставка — проверка 2026-10-22

## Результат

Локальная [TASK 90](../Tasks/TASK_90_SIMPLE_VPS_INSTALLER.md) выполнена. `git pull --ff-only origin main` вернул `Already up to date`; открытых PR в репозитории нет, пользователь подтвердил продолжение этой задачи. Реальный rollout остаётся в [87](../Tasks/TASK_87_SERVER_PROFILE_READINESS.md).

Готовы [архив](../artifacts/server-linux-x64-task90-20261022.tar.gz), [SHA256](../artifacts/server-linux-x64-task90-20261022.tar.gz.sha256), [manifest](../artifacts/server-linux-x64-task90-20261022/package-manifest.json), [отчёт сборки](../artifacts/server-linux-x64-task90-20261022.tar.gz.report.json) и [VPS-READY.json](../artifacts/VPS-READY.json). Размер архива — 103288451 bytes (98.50 MiB), 717 файлов; self-contained Linux x64 API/Worker, runtime 10.0.13, Contracts 1.1.0, SQL с 23 миграциями.

SHA256: `60f806503c3b33575577fb1f5f6d388389d2c4d14685cc26fcf831e9599d2ed5`.

Сборка новая, без повторного использования прежних binaries. Source revision — `ed48c7f193320c7e0a4f4d1473f4335b0b28f481`, рабочее дерево содержит текущие правки; точные source/build/deployment hashes записаны в manifest. Все 37 ordinary/Windows lock files сохранены. C#/DTO/Contracts/schema/product logic не менялись.

## Исправления

[Builder](../scripts/Build-LinuxServerPackage.ps1) раньше вообще не создавал descriptor, необходимый [launcher](../scripts/Deploy-Vps.ps1). Теперь он сначала проверяет фактический tar.gz независимым [verifier](../scripts/Verify-LinuxServerPackage.py), затем атомарно записывает descriptor. Ошибка сборки/проверки сохраняет прежний descriptor. Существующий output отвергается до запуска сборки. Параметр `-PythonExecutable` позволяет указать доступный Python вместо WindowsApps alias.

Verifier читает архив без извлечения и проверяет canonical paths, отсутствие duplicates/links/special files, owner/modes, все hashes/размеры и exact file sets SHA256SUMS/manifest, ELF apphosts, runtimeconfig/deps/Contracts, SQL migration IDs и соответствие текущим source/build/deployment inputs. Он не исполняет содержимое архива.

[Runtime runner](../scripts/Test-LinuxServerRuntime.py) теперь находит Docker CLI через PATH; прежний фиксированный путь предполагал per-user installation и не работал с установленным здесь Docker. README установщика различает незавершённый resume и completed rerun: завершённая установка проверяет health, сохраняя настройки, и сама не запускает остановленные службы.

## Фактические проверки этого продолжения

- API и Worker: evaluated restore → locked restore с NuGet audit=true/all/low → Release self-contained publish PASS. Логи находятся в [build-logs](../artifacts/server-linux-x64-task90-20261022.build-logs/api-publish.log) (также worker-publish и четыре restore-лога в той же папке). Ordinary/Windows locks сохранены.
- [Проверка готового архива](../artifacts/server-linux-x64-task90-20261022.build-logs/archive-verification.json) PASS с `--repository`. [Реальная распаковка](../artifacts/verification/task90/archive-extracted.json) в tmpfs одноразового Linux-контейнера без сети: installer `package_files`, executable modes обоих apphosts и `bash -n` трёх shell scripts PASS.
- [13 safety/TLS/resume tests](../artifacts/verification/task90/installer-safety.log) PASS, 0 skipped. Linux/Python/OpenSSL: чужие resources, missing initialized volume, symlinks/path traversal/tampering, сохранение config/secrets при interrupted/complete rerun, mismatch IP/private key и atomic valid TLS pair/0640. [Воспроизводимый suite](../scripts/Test-VpsInstaller.py).
- [11 archive regression tests](../artifacts/verification/task90/archive-unit.log) PASS: tampering, traversal/noncanonical paths, duplicates, links, unsafe modes, missing files, runtime/deps Contracts/schema mismatch, incomplete manifest и корректный пакет. [Suite](../scripts/test_linux_server_package.py).
- [6 launcher handoff checks](../artifacts/verification/task90/handoff-current/acceptance-manifest.json) PASS: valid descriptor/CheckOnly, archive tampering, invalid digest, outside-artifacts path, missing descriptor и existing output refusal с сохранением настоящего descriptor. [Воспроизводимый runner](../scripts/Test-VpsPackageHandoff.ps1) работает только с локальным fixture и `-CheckOnly`. Настоящий launcher дополнительно проверен в Windows PowerShell 5 и PowerShell 7; VPS connections — 0.
- [12 runtime checks](../artifacts/verification/task90/runtime-current-attempt2/acceptance-manifest.json) PASS на owned internal Docker network: настоящая PostgreSQL 18.6 / SQL 23 / bootstrap_sql, runtime role без superuser/createdb/createrole, DDL denied и DML разрешён, все scheduler controls paused; native Linux API с synthetic trusted-IP TLS, live/ready/auth/unknown bearer, две identities и Contracts capabilities, untrusted TLS rejected; native analysis-worker heartbeat и SIGINT/stopped heartbeat; jobs=0. Cleanup=true, failures=[]; тестовых контейнеров/сети после проверки нет. Секреты fixture удалены, пользовательская БД/providers/VPS не затронуты.
- [Первый неудачный runtime harness](../artifacts/verification/task90/runtime-current/acceptance-manifest.json) сохранён: WinError 2 из-за предположения о пути Docker. Он остановился до создания Docker-ресурсов; после исправления PATH последовал успешный отдельный run выше. Этот запуск не считается PASS.
- Финальная [локальная проверка](../artifacts/verification/task90/final-local-verification.json) PASS: Python syntax четырёх scripts, PowerShell AST трёх scripts, 56 добавленных Markdown links без отсутствующих целей, descriptor/archive SHA256, runtime cleanup и отсутствие C#/Contracts/schema diff. `git diff --check` PASS. Широкие C# suites повторно не запускались: C# не менялся; актуальные publish и native runtime/PG smoke выполнены.

Прежний отчёт содержал исторические 11 safety / 12 runtime checks, repackage review и ссылки на прежние task90 artifacts, отсутствовавшие в этом checkout. Они не объявляются новой проверкой и не складываются с текущими результатами. Текущее доказательство — новые файлы выше.

## Запуск оператором

На Windows запустить [Deploy-Server.cmd](../Deploy-Server.cmd) из checkout. Он использует проверенный descriptor, сверяет SHA256, передаёт архив через SCP и запускает установщик по SSH. Пароль VPS вводится в стандартном SSH prompt; Certbot может запросить email/согласие с условиями. Для ручной передачи внутри архива есть краткий README и `bash install.sh`.

Цель — подготовленный Ubuntu 24.04/x64, API `https://168.113.171.225:8443`. Установщик создаёт новую собственную PostgreSQL, секреты/конфигурацию и systemd units, получает production IP certificate и проверяет trusted HTTPS/auth/paused controls. Прежняя локальная история не переносится. Существующая пользовательская БД не изменяется, Drive/YouTube и новые source/capture opt-ins выключены.

После успешной установки URL и личный bearer берутся на VPS из `/root/roblox-trends-access/researcher-1.json` и вводятся в существующий remote profile клиента; второму исследователю предназначен отдельный файл. Секретные файлы/токены не отправляются в чат и репозиторий.

Реальный production CA, полная orchestration на VPS/systemd/UFW, renewal/handoff, remote client, второй client IP и эксплуатационные backup/log/Redis gates остаются приёмкой 87. Выполненные локальные проверки подтверждают готовность пакета к передаче; сервер в этом продолжении не изменялся.
