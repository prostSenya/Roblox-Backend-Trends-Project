# 99 — Оптимизация чтения каталога

Статус: локально выполнено и проверено, 2026-10-25.

После [98](TASK_98_CATALOG_TIMEOUT_DIAGNOSIS.md) пользователь поручил оптимизировать чтение данных. История production содержит около2,39млн измерений; общий search timeout30s. Требуется сохранить все фильтры, сортировки, freshness/qualification, totals и пагинацию, уменьшив объём чтения истории. Данные, TTL и API Contracts не меняются.

- [x] Baseline сохранён в `artifacts/verification/task99/catalog-before.cs`. Четыре новых смысловых теста прошли до изменения; добавлены четыре случая границ nearest baseline и проверка JIT/transaction isolation. Семантика проверяется настоящим BrowseAsync/Npgsql.
- [x] Freshness ограничен текущим Universe с LIMIT1, до страницы считаются только необходимые фильтрам/сортировке поля; полная проекция — после LIMIT в том же SQL snapshot. Nearest baseline заменён двумя индексными поисками с прежними границами/UUID tie-breaks. Собственная read-only транзакция временно отключает JIT через SET LOCAL; внешняя транзакция/сессия не меняется.
- [x] Финальная сборка0 warnings/errors,24 адресных PG tests PASS/0skip; [acceptance](../artifacts/verification/task94/f04365a1f9624b2897f0d1bd7f7aec14/acceptance.json). SQL24 на owned PostgreSQL применён дважды, PgStopped=true, providers0/user DB=false. [Большой benchmark](../artifacts/verification/task99/perf-large-04/acceptance.json):3000 игр/2400000 измерений,14 сравнений результатов идентичны, bounded observation scans и page display work подтверждены, cleanup=true.
- [x] Locked Linux publish10.0.13 в `artifacts/task100-server-stage-final`; [100](TASK_100_CATALOG_READ_DELIVERY.md) собрана и проверена. Production rollout отдельно.

## Производительность и ограничения

Локальный tmpfs: growth2279→805ms, rising2463→869ms, latestCCU2319→586ms, visits2152→703ms, universe_id2240→32ms. Growth shared buffers228209→82752. Синтетические строки компактнее production, таблица с индексами1089MB вместо2985MB; порядок before/after и cache влияют на замеры. Это доказательства совпадения результатов и уменьшения работы, не VPS SLA. [Подробности и воспроизведение](../artifacts/verification/task99/PERFORMANCE.md), [provenance](../artifacts/verification/task99/final-query-runtime-policy.json).

Промежуточные результаты сохранены:02 — исправленная ошибка сравнения пустой sentinel-строки в harness;03 —14 сравнений PASS с bounded seeks, но JIT не дал равномерного ускорения. Финальный04 включает измеренную локальную JIT policy. Дополнительные индексы/миграции не понадобились. Native Linux API23 checks PASS в100, включая actual catalog HTTP и least-privilege runtime role. Длительная live-нагрузка и production latency пока не проверены.

Product SQL — основной агент; regression tests, owned performance harness и поставка выполняются независимо. Первоначальный production EXPLAIN сохраняется в98; cost не называется временем, local benchmark не объявляется VPS SLA. Production БД/службы не изменяются локальными проверками.
