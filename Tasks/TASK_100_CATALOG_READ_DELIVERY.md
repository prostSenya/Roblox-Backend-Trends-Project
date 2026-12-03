# 100 — Поставка оптимизации каталога

Статус: локальная поставка готова и проверена, 2026-10-25. На VPS этот патч не применялся.

Пользователю нужен готовый локальный патч после успешной установки Universe97. Incremental binaries поверх exact97, runtime10.0.13/Contracts1.1.0/schema24. Миграции, удаление данных, изменение credentials/controls/budget/TTL не входят в поставку.

- [x] Fail-closed builder/installer для exact97: полная цепочка archive/inventory/schema, config bytes и TLS symlink сохраняются; durable исходный service active set и binary rollback/resume. Схема читается в READ ONLY транзакции, DB write/migrate/restore методов нет.
- [x] Installer21 Linux fixtures PASS, builder/extraction16 PASS после pin; Windows PowerShell5 syntax PASS. Проверены tamper, incomplete state, partial switch, rollback health/services, inactive/extra workers, config preservation и exact schema. [Fixtures acceptance](../artifacts/verification/task99/shipping/acceptance.json) сохраняет первоначальные хеши до pin; сам pinned launcher отдельно проверен после сборки.
- [x] После [99](TASK_99_CATALOG_READ_OPTIMIZATION.md) Linux publish завершён. Архив `artifacts/vps-catalog-read.tar.gz`,595041 bytes/2 Persistence DLL; updateId `3ba04b322d4317a6`, SHA256 `4e0ff021e1e683c30227c7e710cd23bbcd1e5f80208b843e2b54fc908564b1c4`. [Deploy-CatalogRead.cmd](../Deploy-CatalogRead.cmd) использует закреплённые SHA/ID.
- [x] [Ready manifest](../artifacts/VPS-CATALOG-READ-READY.json) и [runbook](../docs/VPS_CATALOG_READ.md) готовы. [Native smoke](../artifacts/verification/task100/native-final/acceptance-manifest.json):23 checks PASS/failures[]/cleanup=true, exact final DLLs, actual trusted HTTPS/catalog growth+last_seen GET, роль trends_runtime, API/4 workers, owned backup/restore/grants, provider0/jobs0. Большой benchmark отдельно в99; tiny native fixture проверяет runtime/binding, не production latency. Actual VPS rollout выполняет оператор отдельно.

Связи: [97](TASK_97_UNIVERSE_SCAN_DELIVERY.md) — exact predecessor, установка подтверждена пользователем в98; [99](TASK_99_CATALOG_READ_OPTIMIZATION.md) — correctness/performance gate. [Roadmap](ROADMAP_TASKS.md). Внешний запуск агентом не выполняется.
