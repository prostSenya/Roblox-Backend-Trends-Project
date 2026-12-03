# TASK 103 — Восстановление планирования статистики каталога

Дата: 2026-11-19; продолжение 2026-11-26. Статус: выполнено; production поставка TASK104 также завершена.

## Проблема и результат

Пользователь поручил исправить остановку статистики и восстановить CCU/Visits на VPS. Последние production jobs catalog_statistics создавались 2026-10-26 23:10 UTC, последние observations — 23:14 UTC. Флаги scheduler/collection включены; журнал подтверждает повторные Npgsql read timeouts в PostgresCatalogStatisticsScheduler. Активный SELECT ждёт I/O без blockers.

Диагностика: план выбирает MAX через Bitmap Heap Scan истории на каждую игру. На известной игре читаются 376 строк вместо одной. Семантически эквивалентный ordered last lookup и локальная planner policy в read-only транзакции выбрали 3111 игр за 11.795 s при прежних CPU 0.2 / RAM 1 GiB. Это не измерение production исправления; jobs во время диагностики не создавались. JIT в исходном измеренном плане отсутствовал, не объявляется причиной сбоя.

## Границы и приёмка

Сохранить все predicates наблюдений, expiry, eligibility, reserve 24h, 5min round, pending fences, batches <=50 / candidates <=5000, idempotency и атомарность enqueue. API, Contracts, schema, quotas и CPU/RAM не менять. Planner policy должна оставаться в собственной транзакции, без утечки в pooled session после успеха/ошибки.

- [x] Причина локализована read-only на VPS: production log, activity I/O/no blockers, plain EXPLAIN, component ANALYZE с ограничением, полный диагностический variant. Evidence переносится в artifacts/verification/task103.
- [x] RED подтверждён на исходной реализации: 2/2 FAIL (off expected / on actual в реальном enqueue). Добавлен отдельный CatalogStatisticsSchedulingOptimizationTests.cs; evidence artifacts/verification/task104-tests/statistics-optimization-red.trx.
- [x] В PostgresCatalogStatisticsScheduler заменён MAX на ordered timestamp/id LIMIT 1 с теми же predicates; после advisory lock применены SET LOCAL enable_bitmapscan=off и jit=off в собственной транзакции. Схема/DTO/лимиты не менялись.
- [x] GREEN: focused PG 18/18 и worker/handler/limits 29/29 PASS, 0 skip; Release compile PASS. Проверены comparable predicates/invalid/future/expiry/ties/reserve, порядок/pending/TTL, settings restoration и rollback после commit/fault/cancellation. Evidence artifacts/verification/task104-tests/{statistics-optimization-green,statistics-related-green}.trx. Linux locked publish завершён 2026-11-19; обе опубликованные Persistence DLL SHA256 `267ba8daa50c26469b1704aa542aa90b368a8303cfaff8d6fbd1a9aa049d830f`. 2026-11-26 source fingerprint сверка подтвердила: из сохранённого production source set изменён только этот scheduler.
- [x] Итоговый source/payload diff проверен, exact Linux overlay передан в TASK104. Изменяются только две копии Persistence DLL; native smoke 2026-11-26 PASS: 53 кандидата → 2 атомарных batch jobs (max50), API/Contracts/schema24/auth/cleanup PASS. Archive `vps-statistics-scheduling.tar.gz`, update `d0a1a783ccc73847`, SHA256 `cd94e958d5cc9a706e48211a9daadb181c65d16d4f48c15c30682888794a193a`. Серверная приёмка отдельно в TASK104.

## Зависимости и прогресс

Поставка зависит от [TASK 104](TASK_104_STATISTICS_SCHEDULING_DELIVERY.md): переход после GREEN и locked publish. Основания прежнего поведения — [TASK 92](TASK_92_BATCH_CATALOG_STATISTICS.md), источник действующего VPS baseline — [TASK 100](TASK_100_CATALOG_READ_DELIVERY.md). Порядок в [roadmap](ROADMAP_TASKS.md).

До исправления полное время исходного запроса не измерялось: есть production timeouts и ограниченная diagnostic cancellation 5s. Коэффициент ускорения не заявляется. Замена MAX без planner policy сама по себе продолжала выбирать bitmap+sort. Временный SSH-ключ диагностики 19 ноября был удалён. 26 ноября новый доступ использован для завершённой поставки TASK104 и также отозван.

Критерии выполнены. Установка и live-приёмка TASK104 завершены 26 ноября; старые незакоммиченные изменения других задач сохранены.
