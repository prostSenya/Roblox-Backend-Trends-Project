# 92 — Пакетное обновление статистики каталога

Статус: локальная реализация/поставка выполнены; операторское применение/live открыты, 2026-10-23. Пользователь поручил доделать обновление CCU/Visits/Favorites найденных игр с ориентиром до пяти минут для нескольких тысяч игр.

## Результат и границы

Отдельные statistics-only jobs по 50 Universe ID, без повторного metadata/icons HTTP на каждом замере. Планирование по свежести, отсутствующие/старые первыми, reserve раз в сутки. Controls ChartsMeasurements/CandidateMonitoring и shared budget 24/min/2500ms сохраняются. Default off, opt-in Worker:CatalogStatistics:Enabled; exact leases/retries/atomic SaveAndComplete и immutable TTL не меняются. Новые Jobs не должны дублировать legacy singleton measurements, candidate классификация сохраняется. Целевой срок зависит от provider ошибок/Retry-After/конкуренции; hard SLA не обещается.

## Приёмка

- [x] Batch handler, partial/no-zero, lease fence, metadata freshness и provider retries проверены; core11 targeted PASS, включая actual PG.
- [x] Scheduler batches50/5000IDs, UTC5min bucket, pending/restart exclusion, reserve24h даже при пустом ответе. Старые6h jobs обслуживают только metadata с freshness24h; сбор статистики не дублируется.
- [x] Worker opt-in/control/pause/routing:15 targeted PASS, main894 PASS.
- [x] Main894, Worker15, core11, Linux update fixture15 и final native runtime14 checks PASS/cleanup=true. Пакет V2 1,19МБ/22 файла, pinned launcher [Deploy-CatalogStatistics.cmd](../Deploy-CatalogStatistics.cmd); [runbook](../docs/VPS_CATALOG_STATISTICS.md).
- [ ] VPS operator применение и фактический цикл каталога — отдельно; сейчас не выполнены.

## Связи

[91](TASK_91_DAILY_DISCOVERY_BOOTSTRAP.md) — суточный поиск уже применён по сообщению пользователя; read-only API подтвердил каталог1041, measurements508, failed0 и capacity64. Deadline кампании не сбрасывается новым update. Клиент/Contracts/schema/DNS не изменяются. [87](TASK_87_SERVER_PROFILE_READINESS.md) хранит внешние эксплуатационные gates. Автоматическая остановка стартового поиска после24h и продолжающийся мониторинг91 требуют времени, их не выдаём за принятые.

## Проверки и продолжение

Main894 PASS, Worker15 PASS, core11 PASS; final Linux native14 checks PASS/cleanup=true, малый update fixture15 PASS, payload/launcher проверены. История не расширена, runtime/contracts/schema прежние. Прежняя поставка91 и её отчёты сохраняются, userDB/сервер этим локальным этапом не изменяются.
