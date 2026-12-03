# Восстановление статистики каталога — TASK103/104

Исправление установлено 2026-11-26 на действующий VPS `168.113.171.225`.
Последние замеры до установки были от 2026-10-26: включённый scheduler повторно
получал Npgsql read timeout до создания заданий `catalog_statistics`.

## Состав исправления

Поиск последнего сопоставимого CCU выполняется через `ORDER BY observed_at_utc DESC,
id DESC LIMIT 1`. `enable_bitmapscan=off` и `jit=off` применяются через `SET LOCAL`
в собственной атомарной транзакции планирования. Условия eligibility, freshness,
reserve24h, pending fences, пятиминутные rounds, идемпотентность, max50 IDs/batch и
max5000 candidates сохранены. Изменяются только две одинаковые копии Persistence DLL.

| Параметр | Проверенное значение |
| --- | --- |
| Предыдущий release | `catalogread99-3ba04b322d4317a6` |
| Новый release | `statistics104-d0a1a783ccc73847` |
| Archive | `artifacts/vps-statistics-scheduling.tar.gz` |
| Archive SHA256 | `cd94e958d5cc9a706e48211a9daadb181c65d16d4f48c15c30682888794a193a` |
| Persistence SHA256 API/worker | `267ba8daa50c26469b1704aa542aa90b368a8303cfaff8d6fbd1a9aa049d830f` |
| Runtime / Contracts / schema | `10.0.13` / `1.1.0` / 24 |

API contracts, схема, credentials, scheduler controls, TLS, лимиты запросов Roblox
и ресурсы PostgreSQL не менялись. Все пять прежде активных application services
восстановлены. Полная проверка deployed binary inventory и configuration hashes PASS.

## Проверки поставки

- Содержательные PostgreSQL regressions: 18/18 и связанные worker/handler/limits: 29/29 PASS.
- Linux builder fixtures: 15/15; installer fixtures: 25/25 PASS, включая rollback/retry.
  Windows-прогоны этих POSIX fixtures не проходили проверки owner/mode/symlink;
  повторные запуски в Linux выполнены без ослабления production checks.
- Native Linux exact-stage smoke: PASS; 53 fixture-кандидата → 2 атомарных batch jobs,
  max50 IDs, trusted HTTPS/auth, Contracts, catalog API, schema/backup/restore,
  все worker roles и cleanup. Внешние providers в этом smoke не вызывались.
- Launcher закрепляет SHA/updateId; `-CheckOnly` PASS до подключения к VPS.
- Production installer завершён успешно, проверены trusted HTTPS readiness/auth и
  исходный набор services; автоматический rollback на production не потребовался.

Сразу после запуска scheduler создал 65 batch jobs для 3247 игр. В 09:24:57 UTC
(14:24:57 Екатеринбург) API подтвердил `observation_saved` и новые CCU=6446,
Visits=10232860 для Universe10772359919. Это пример фактического сохранения;
он не утверждает завершение обновления всего каталога. Растущие игры после
месячного перерыва требуют новых сравнимых временных окон.

На 09:28:47 UTC: 81 новое задание, completed51/deferred30/failed0; deferred ждут
прежней shared Roblox quota. В 09:28:23 UTC для Universe10769420234 сохранены
CCU5889/Visits55097103, история содержит и точку 09:24:47 UTC. Интервал наблюдения
09:23:58–09:29:34 UTC (5min36s): 0 scheduling failures и 0 Npgsql read timeouts.
Отдельные внешние TCP connect timeouts продолжают встречаться; повторная Windows
trusted HTTPS проверка вернула200. Сетевой причиной это исправление не занимается.

## Резервная копия и восстановление

Закрытая копия существующих API/worker configs, deployment state и application
systemd units: `/root/roblox-trends-statistics-backups/20261126T092258Z/private-configuration.tar.gz`.
В том же каталоге `preflight.json` содержит прежний release, active services и
configuration hashes. Каталог доступен только root; backup не скачивался в репозиторий.
Database/schema этим binary-only обновлением не мигрировались.

Installer при ошибке переключения/start/health возвращает предыдущий release и
исходный active-service set. Для ручного восстановления сначала сохранить журнал,
затем в согласованное окно остановить перечисленные в `statistics104.json`
application services, атомарно вернуть `/opt/roblox-trends/current` на
`catalogread99-3ba04b322d4317a6` и запустить только прежние active services.
Возврат старого binary возвращает известный SQL timeout; не запускать старый
installer и не применять миграции ради отката этой поставки.

## Evidence и границы

Локальные артефакты находятся в `artifacts/verification/task104-delivery/`:
`builder-fixtures-20261126.log`, `installer-fixtures-20261126.log`,
`native-20261126/acceptance-manifest.json`, `preflight-backup-20261126.log`,
`production-apply-20261126.log`, `live-before-20261126.log`,
`live-after-20261126.log`, `postflight-initial-20261126.log`.
Финальная приёмка: `live-final-20261126.log`, `postflight-final-20261126.log`,
`acceptance-20261126.json`. Временный SSH key удалён на сервере и локально,
повторный вход им отклонён; evidence `cleanup-{server,local,rejected}-20261126.*`.
Полные исторические suites не выдаются за повторённые после этой поставки.
Долговременная стабильность, покрытие всего каталога и остальные provider/access
gates остаются отдельными критериями проекта.

Связанные задачи: [TASK103](../Tasks/TASK_103_STATISTICS_SCHEDULING_FIX.md),
[TASK104](../Tasks/TASK_104_STATISTICS_SCHEDULING_DELIVERY.md).
