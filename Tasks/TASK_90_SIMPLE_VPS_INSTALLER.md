# TASK 90 — Готовая поставка и установка backend на VPS

Актуальный handoff: устранён отсутствующий `artifacts/VPS-READY.json`, который остановил преждевременный запуск пользователя до SSH. Descriptor атомарно указывает на существующий server-linux-x64-20261022-125657-006.tar.gz, SHA25665b482c90890165c02fdeccf85729b40015905b655bd70503ac2516b5567191d. Текущий verifier с --repository PASS/717files/runtime13/Contracts1.1.0/SQL23, Windows PowerShell5 launcher -CheckOnly PASS без VPS connection. Следующий шаг — пользователь повторяет Deploy-Server.cmd; actual rollout в87. Прежние имена artifacts ниже исторические, текущий выбор определяется готовым descriptor.

Дата: 2026-10-22. Статус: выполнено в пределах локальной поставки и проверок. Родитель — [TASK](TASK.md), серверная приёмка — [87](TASK_87_SERVER_PROFILE_READINESS.md).

## Проблема и результат

Пользователь попросил простой запуск существующей программы вместо ручной настройки каждого компонента. Подготовить локальный Linux x64 архив с готовыми API/worker binaries и установщиком для нового выделенного VPS: новая PostgreSQL, конфигурация/credentials, systemd, HTTPS по IP и автоматическое продление. Оператор передаёт архив и запускает один установщик. Его реальные серверные результаты остаются отдельной приёмкой87.

## Критерии и прогресс

- [x] Подготовить проверяемый fresh-only/resumable установщик. Проверены ownership/manifest/path/secret guards, missing volume не заменяется пустым, completed rerun не сбрасывает настройки; секреты генерируются на VPS. [Отчёт](../docs/VPS_INSTALLER_VERIFICATION.md).
- [x] Автоматизировать TLS/renewal/systemd и первый health/auth check в поставке. Сохранены IP HTTPS8443, непривилегированные accounts, отдельные tokens, loopback PostgreSQL и paused controls. Скрипты и negative TLS handoff проверены локально; реальный production CA/systemd результат по-прежнему87, не заявляется выполненным.
- [x] Собрать текущую self-contained Linux поставку с manifest/SHA256 и минимальной инструкцией передачи/запуска. Main подтянут (`Already up to date`), открытых PR нет; пользователь подтвердил TASK 90. Новый [архив](../artifacts/server-linux-x64-task90-20261022.tar.gz), [SHA256](../artifacts/server-linux-x64-task90-20261022.tar.gz.sha256), [manifest](../artifacts/server-linux-x64-task90-20261022/package-manifest.json) и [descriptor](../artifacts/VPS-READY.json) готовы: runtime 10.0.13, Contracts 1.1.0, 23 миграции, 717 файлов, 103288451 bytes. Builder теперь атомарно публикует descriptor после независимой проверки архива; 37 ordinary/win locks сохранены. В архиве краткий README, Windows launcher — [Deploy-Server.cmd](../Deploy-Server.cmd).
- [x] Проверить локальные границы и реальные компоненты: 13 safety tests и 12 runtime checks PASS/cleanup=true на owned PostgreSQL 18.6/native Linux API/analysis, network без providers, неудачный первый harness сохранён. Full installer orchestration/systemd/реальный CA/VPS не тестировались агентом; [отчёт](../docs/VPS_INSTALLER_VERIFICATION.md) перечисляет limitations.

Drive/YouTube не включаются. Существующие source/capture opt-ins выключены. Новая пустая серверная БД не выдаётся за перенесённую пользовательскую историю. Backup/export/log-retention policy не принимается молча; её эксплуатационные gates87 сохраняются.

## Финальная проверка продолжения

- [x] Новый evaluated→locked restore/audit и API/worker publish PASS. [Проверка архива](../artifacts/server-linux-x64-task90-20261022.build-logs/archive-verification.json) сверяет hashes/размеры/пути/права, runtime/deps/Contracts/SQL и текущие source/build/deployment inputs. Реальная распаковка в isolated Linux tmpfs и проверка через installer `package_files` PASS — [manifest](../artifacts/verification/task90/archive-extracted.json).
- [x] [13 safety/TLS/resume tests](../artifacts/verification/task90/installer-safety.log), [11 archive tests](../artifacts/verification/task90/archive-unit.log) и [6 handoff checks](../artifacts/verification/task90/handoff-current/acceptance-manifest.json) PASS. Проверены сохранение operator config/secrets при resume/complete, tampering/traversal/missing descriptor, отказ повторного output без изменения descriptor. Настоящий launcher `-CheckOnly` проходит Windows PowerShell 5 и PowerShell 7 без VPS connection.
- [x] [12 runtime checks](../artifacts/verification/task90/runtime-current-attempt2/acceptance-manifest.json) PASS/cleanup=true на owned PostgreSQL 18.6 и native Linux API/analysis. [Первый неудачный harness](../artifacts/verification/task90/runtime-current/acceptance-manifest.json) сохранён: неверно предполагал per-user Docker path; runner теперь находит Docker через PATH. Пользовательская БД/providers/VPS не затронуты.

Все критерии локальной TASK 90 выполнены. Следующий шаг — оператор запускает `Deploy-Server.cmd`; реальный production certificate/renewal/systemd/firewall/health и remote client принимаются только в 87. Широкие C# suites повторно не запускались: C#/Contracts/schema не менялись, выполнены текущие publish и actual runtime smoke. Исторические результаты прежнего отчёта не суммируются с текущими.
