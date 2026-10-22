# TASK 90 — Готовая поставка и установка backend на VPS

Дата: 2026-10-22. Статус: в работе. Родитель — [TASK](TASK.md), серверная приёмка — [87](TASK_87_SERVER_PROFILE_READINESS.md).

## Проблема и результат

Пользователь попросил простой запуск существующей программы вместо ручной настройки каждого компонента. Подготовить локальный Linux x64 архив с готовыми API/worker binaries и установщиком для нового выделенного VPS: новая PostgreSQL, конфигурация/credentials, systemd, HTTPS по IP и автоматическое продление. Оператор передаёт архив и запускает один установщик. Его реальные серверные результаты остаются отдельной приёмкой87.

## Критерии и прогресс

- [x] Подготовить проверяемый fresh-only/resumable установщик. Проверены ownership/manifest/path/secret guards, missing volume не заменяется пустым, completed rerun не сбрасывает настройки; секреты генерируются на VPS. [Отчёт](../docs/VPS_INSTALLER_VERIFICATION.md).
- [x] Автоматизировать TLS/renewal/systemd и первый health/auth check в поставке. Сохранены IP HTTPS8443, непривилегированные accounts, отдельные tokens, loopback PostgreSQL и paused controls. Скрипты и negative TLS handoff проверены локально; реальный production CA/systemd результат по-прежнему87, не заявляется выполненным.
- [ ] Собрать текущую self-contained Linux поставку с manifest/SHA256 и минимальной инструкцией передачи/запуска. Старые Linux outputs в checkout отсутствуют, требуется новый publish; обычные/win lock files сохранить. Делегирован builder.
- [x] Проверить локальные границы и реальные компоненты: safety11PASS, runtime12checksPASS/cleanup=true на owned PostgreSQL18.6/native Linux API/analysis, network без providers, неудачный первый harness сохранён. Full installer orchestration/systemd/реальный CA/VPS не тестировались агентом; [отчёт](../docs/VPS_INSTALLER_VERIFICATION.md) перечисляет limitations.

Drive/YouTube не включаются. Существующие source/capture opt-ins выключены. Новая пустая серверная БД не выдаётся за перенесённую пользовательскую историю. Backup/export/log-retention policy не принимается молча; её эксплуатационные gates87 сохраняются.

Проверки пока не завершены; точка продолжения — реализация install/configuration/certificate handoff и publish.
