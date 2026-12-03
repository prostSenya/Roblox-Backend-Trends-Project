# 98 — Диагностика таймаута каталога

Продолжение: пользователь поручил исправление после завершения диагностики; [99](TASK_99_CATALOG_READ_OPTIMIZATION.md) и [100](TASK_100_CATALOG_READ_DELIVERY.md) локально выполнены и проверены. Ниже сохранены исходные выводы диагностики до исправления.

Статус: read-only диагностика выполнена, production план/статистика получены от пользователя, 2026-10-25. Исправление продукта не входит в текущий запрос.

Пользователь показал таймаут накопленного каталога с rising и без фильтра динамики, minCCU=0. Требуется определить причину; изменение продукта, production-конфигурации и перезапуски этим запросом не поручены.

- [x] Зафиксировать симптом: WinForms timeout30s; HTTPS liveness200 за0,74s.
- [x] Воспроизвести read-only GET с локальным credential без раскрытия secrets: общий search без qualification/minCCU0 — timeout30,012s; universe_id/pageSize1 — timeout12,027s. Простой candidates/limit1 —200/0,750s; counts —200/0,352s,2545 retained игр; jobs summary —200/0,656s; runtime —200/0,497s. Тот же search с source=roblox_developer —200/0,617s,total12. [Наблюдения](../artifacts/verification/task98/observations.json).
- [x] Локализовать проблему и границы: работа search зависит от размера обрабатываемого корпуса; SQL вычисляет историю/статусы до пагинации, пять LATERAL на игру, filtered материализуется для total и страницы. Само добавление eligibility view как причина не доказано: owned PG18.6/3000 игр/18k observations, old259,876ms/current115,410ms. [Планы](../artifacts/verification/task98/sql-probe-v2/current.json). Sparse fixture не воспроизводит timeout; большой seed прерван, оба owned контейнера удалены. Production блокировки/индексы/нагрузка не подтверждены без доступа к плану/статистике.
- [x] Получить production план/статистику: пользователь выполнил [Diagnose-Catalog.cmd](../artifacts/verification/task98/Diagnose-Catalog.cmd) и передал [вывод](../artifacts/verification/task98/production-plan.txt). Только SELECT/EXPLAIN без ANALYZE, BEGIN READ ONLY, statement_timeout5s; SSH агентом не запускался.

## Production вывод

Schema24 присутствует. Статистика оценивает game_observations в2388422 строки, таблица с индексами2985MB; discovery_origins4411, universe_scan_candidates0. План рассчитывает историю/monitoring для примерно2544 игр до LIMIT25. Четыре metric LATERAL используют universe_id в Index Cond; у freshness SubPlan2 условия только metric/time, а индекс начинается с universe_id. Это широкий поиск истории по всем играм и главный кандидат для адресной оптимизации. В снимке единственный активный запрос ждал IO/AioIoCompletion29,14s без blockers; SQL текст этого PID не выводился, поэтому его связь с каталогом не доказана отдельно.

EXPLAIN без ANALYZE не даёт actual node timings/buffers. Стоимость155394 не миллисекунды;223,808ms — получение плана, не выполнение каталога. Обосновано исправление широкого freshness поиска с сохранением семантики и ограничением на конкретный Universe, затем performance regression на истории порядка миллионов измерений. Устранение лишних вычислений до страницы/total — дополнительное направление. Новый view отдельно виновником не доказан; миллионы измерений не приписываются новому scanner с пустой campaign table. [Структурированные выводы](../artifacts/verification/task98/production-findings.json).

Связи: [97](TASK_97_UNIVERSE_SCAN_DELIVERY.md) — пользователь подтвердил успешную установку в этом запросе; [сводное ТЗ](TASK.md). Probe находится в artifacts/verification/task98; он только читает API, использует существующий DPAPI credential текущего профиля в памяти. Product, production configuration, data и service states агентом не менялись. Диагностика завершена, рекомендации передаются пользователю; отдельное поручение на исправление ещё не поступило. Увеличение client timeout не обосновано как основное решение.
