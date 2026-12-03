# 97 — Проверенная Linux поставка Universe scan

Статус: локальная поставка выполнена и проверена, 2026-10-25. На VPS не применена.

## Проблема и результат

Нужен конкретный локальный архив и один запускаемый пользователем установщик. Поставка должна содержать исправленные TASK94/95 и сохранённый quota defer93 поверх установленного92V2, с управляемой schema24. Подготовка не означает фактический VPS rollout.

## Приёмка

- [x] Locked Linux publish runtime10.0.13/Contracts1.1.0 — после [95](TASK_95_UNIVERSE_SCAN_REVIEW_FIXES.md), self-contained API/worker в `artifacts/task95-server-stage`, логи в соседней `.build-logs`; прежние поставки сохранены.
- [x] Delta archive собран: `artifacts/vps-universe-scan.tar.gz`, 10 application files, updateId `2d12b21e3136636a`, SHA256 `89352754fd0c862d7b80f4812ab70ace86fc7fa3693a9ebca59cbeb6c6ca4401`. Launcher закрепляет SHA/updateId; installer и staged hashes совпадают с архивом, включая неизменный Contracts DLL. Windows PowerShell5 syntax PASS.
- [x] Regression, migration/backup grants и native Linux smoke — main919/targeted105/quota7, installer21/builder22 и21 native checks PASS. Реальные проверки выполнены в owned Docker: schema23→24, runtime CRUD/view и DDL denied, custom pg_dump/catalog validation и restore в новую owned БД с marker/controls/grants, trusted TLS/API auth, native API и4 workers/heartbeats/graceful exit. Все controls paused; jobs=0, provider HTTP не наблюдался. [Native manifest](../artifacts/task95-linux-runtime-final/acceptance-manifest.json): passed=true, failures=[], cleanup=true.
- [x] Итоговый runbook/Task/backlog согласованы после PASS. [Ready manifest](../artifacts/VPS-UNIVERSE-SCAN-READY.json) фиксирует поставку и доказательства; VPS не изменяется подготовкой.

## Связи и продолжение

[94](TASK_94_UNIVERSE_SCAN.md) — feature, [95](TASK_95_UNIVERSE_SCAN_REVIEW_FIXES.md) — correctness, [96](TASK_96_UNIVERSE_SCAN_INSTALLER.md) — installer. [Roadmap](ROADMAP_TASKS.md), [runbook](../docs/VPS_UNIVERSE_SCAN.md). Локальная поставка готова к операторскому запуску `Deploy-UniverseScan.cmd`. Фактический systemd/VPS rollout, public CA и длительные Roblox/live volume не проверялись этой задачей. VPS, production services и пользовательская БД локальной подготовкой не менялись.
