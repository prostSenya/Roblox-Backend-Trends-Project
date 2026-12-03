# 96 — Установщик Universe scan поверх VPS92

Статус: локально выполнено и проверено, 2026-10-25. На VPS не применено.

## Проблема и результат

У TASK94 нет установочной поставки, а существующие launchers91/92/93 не применяют schema24. Пользователь поручил подготовить один Windows launcher и проверенный incremental update. Результат — устанавливаемый пакет поверх точного92V2, сохраняющий runtime10.0.13, Contracts1.1.0, credentials, quotas, deadlines и пользовательские данные.

## Приёмка

- [x] Installer с exact predecessor/inventory/path/manifest/schema проверками — реализованы проверки точного92V2, полного inventory, ownership и запрет symlink/traversal; несовпадение останавливает применение.
- [x] Остановка всех writers, private pg_dump backup, additive migration23→24 и новые точные runtime grants — реализованы в DockerDatabase/SystemdServices. До миграции сохраняется проверенный custom-format dump с SHA/размером и private config backups; writers останавливаются, inactive services остаются inactive. Actual owned PostgreSQL проверяется отдельно в97.
- [x] Resume/rollback binaries/config/services — 21 fixture test PASS, включая сбои backup/migration/health, прерывание, повторный запуск, tampering, orphan dump и дополнительные workers. При rollback сохраняется additive schema24; разрушительный restore/downmigration не выполняется.
- [x] Builder и cmd/PowerShell launcher — 22 builder/extraction fixture tests PASS после SHA pin; реальный архив собран, SHA/updateId закреплены. Windows PowerShell5 syntax PASS, native acceptance завершена в97.

## Проверки и ограничения

[Installer fixtures](../scripts/Test-VpsUniverseScanUpdate.py):21 PASS на локальном Linux Docker без сети; [лог](../artifacts/universe-installer-tests.log). [Builder fixtures](../scripts/Test-VpsUniverseScanBuild.py):22 PASS. Проверки охватывают инъекции сбоев через service/database seams и не являются реальным запуском systemd на VPS. [Native acceptance97](../artifacts/task95-linux-runtime-final/acceptance-manifest.json):21 checks PASS, включая native Linux binaries, действительные pg_dump/restore и права runtime role; cleanup=true, failures=[]; пользовательская БД/VPS не затронуты.

## Связи и продолжение

[95](TASK_95_UNIVERSE_SCAN_REVIEW_FIXES.md) — обязательные исправления продукта выполнены; [97](TASK_97_UNIVERSE_SCAN_DELIVERY.md) — финальная сборка/приёмка реальной поставки. [Roadmap](ROADMAP_TASKS.md), [операторская инструкция](../docs/VPS_UNIVERSE_SCAN.md). Внешний запуск не выполнялся.
