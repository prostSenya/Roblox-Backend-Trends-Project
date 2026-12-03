# TASK 104 — Поставка исправления статистики и live-проверка

Дата: 2026-11-19; продолжение 2026-11-26. Статус: выполнено. Exact production поставка и восстановление сбора подтверждены; границы наблюдения ниже.

## Проблема и ожидаемый результат

Установить проверенное исправление [TASK 103](TASK_103_STATISTICS_SCHEDULING_FIX.md) на действующий VPS и доказать восстановление измерений, а не только HTTP readiness или завершённых metadata jobs.

Baseline: catalogread99-3ba04b322d4317a6; pinned tar SHA256 4e0ff021e1e683c30227c7e710cd23bbcd1e5f80208b843e2b54fc908564b1c4. Фактический worker Persistence SHA256 8ba356584221a6a07f1c0e9bd3df4d607c14ed109cb66e6ef8477855448f06a3 совпал с pinned manifest. Runtime 10.0.13, Contracts 1.1.0, schema 24.

## Приёмка и чек-лист

- [x] Подготовлен strict binary-only overlay двух одинаковых Persistence DLL. Archive SHA256 `cd94e958d5cc9a706e48211a9daadb181c65d16d4f48c15c30682888794a193a`, update `d0a1a783ccc73847`, launcher pinned/CheckOnly PASS; runtime10.0.13/Contracts1.1.0/schema24 сохранены.
- [x] Locked Linux publish готов; 2026-11-26 Linux Docker builder15/installer25 PASS, native exact-stage smoke PASS и cleanup=true. Реальный scheduler: 53 кандидата → 2 batch jobs. Evidence: `artifacts/verification/task104-delivery/{builder-fixtures-20261126.log,installer-fixtures-20261126.log,native-20261126/acceptance-manifest.json}`. Первые прогоны fixtures под Windows не прошли из-за POSIX mode/symlink ограничений; корректные Linux прогоны прошли без изменения production checks.
- [x] 2026-11-26 preflight подтвердил exact baseline/inventory/schema24/owned PG topology. На VPS сохранены закрытый backup `/root/roblox-trends-statistics-backups/20261126T092258Z/private-configuration.tar.gz` и исходные 5 active services/config hashes; evidence `artifacts/verification/task104-delivery/preflight-backup-20261126.log`. Installer rollback проверен Linux fixtures; credentials/TLS/budgets/ресурсы не менялись.
- [x] Exact payload установлен 2026-11-26: release `statistics104-d0a1a783ccc73847`, installer PASS. Trusted HTTPS ready/capabilities/me HTTP200; config hashes, полная binary inventory, schema24 и все 5 исходных active services сверены. Внешний Windows HTTPS также HTTP200; отдельные сетевые connect timeouts до успешной проверки сохранены как прежняя нестабильность. Evidence: production-apply, postflight-initial и external-https в `artifacts/verification/task104-delivery/`.
- [x] Live GET в 09:27 UTC: 78 новых statistics jobs, completed33/running1/queued44/failed0. Сразу после старта — 3247 игр/65 batches. Свежие observation_saved и CCU/Visits через actual API: Universe10772359919 в 09:24:57Z CCU6446/Visits10232860; Universe10769925758 в 09:27:03Z CCU108/Visits10760200. До поставки последние замеры были 2026-10-26. Проверено локальными assertions по captured JSONL; evidence `live-before/live-after/live-recovery-20261126.log`. Это восстановление сбора, не завершённый refresh всего каталога.
- [x] Интервал 2026-11-26 09:23:58–09:29:34 UTC (5min36s): 0 statistics scheduling failures, 0 Npgsql read timeouts после старта нового scheduler; несколько успешных циклов. Финальный HTTP summary 09:28:47Z: total81/completed51/deferred30/failed0. Deferred jobs ждут shared Roblox quota, лимиты не увеличивались. Evidence: `postflight-final-20261126.log`, `live-final-20261126.log`, `cleanup-server-20261126.log`; это короткая live-приёмка, не long-running acceptance.
- [x] Временный SSH key удалён из authorized_keys; повторный вход именно им отклонён (exit255/Permission denied); локальная private/public copy удалена. Итог в TASK/BACKLOG и [runbook](../docs/VPS_STATISTICS_SCHEDULING.md); machine-readable receipt `artifacts/verification/task104-delivery/acceptance-20261126.json`.

## Границы, зависимости и продолжение

Зависит от GREEN/сборки [TASK 103](TASK_103_STATISTICS_SCHEDULING_FIX.md); поставка готовится параллельно, production выполняется последовательно после завершения зависимости. [Roadmap](ROADMAP_TASKS.md) хранит gates. Другие серверные acceptance из [TASK 87](TASK_87_SERVER_PROFILE_READINESS.md) отдельно не закрываются.

Рост не должен искусственно форсироваться: после длительного перерыва для подтверждённого rising нужны новые сравнимые суточные окна. Успешная установка считается восстановлением только при реальных новых измерениях. При отказах Roblox нужно продолжить разрешённую диагностику adapter/response и сохранить данные; не подменять missing нулями.

## Итог и оставшиеся границы

Поставка и восстановление автоматического сбора завершены. Полный refresh каталога ещё идёт с прежними квотами; отсутствующие у provider игры не превращаются в нулевые измерения. Долговременная стабильность, прежняя intermittent внешняя сеть, calibration/рост после новых суточных окон и другие gates TASK87 не закрываются этой поставкой. После двух внешних TCP connect timeouts Windows trusted HTTPS вернул200; root loopback trusted health/auth/API работали. Финальный sample Universe10769420234: CCU5889/Visits55097103 в 09:28:23Z; предыдущая точка этого же утра 09:24:47Z сохранена в API history.
