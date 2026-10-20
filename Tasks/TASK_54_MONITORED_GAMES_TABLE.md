> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 54 — Серверная таблица найденных и наблюдаемых игр

Дата: 2026-10-19. **Статус: первая серверная реализация подготовлена 2026-10-20, интеграционная приёмка и полная спецификация остаются открытыми.**

## Проблема и ожидаемый результат

После discovery и включения регулярного сбора нужен список, который отвечает: какие игры недавно найдены, какие недавно успешно измерены, какие ожидают первый замер и когда будет следующий. Порядок добавления в каталог, время discovery, время измерения и режим наблюдения должны быть различимы. Список нельзя строить загрузкой всех runs и выполнением отдельного HTTP-запроса для каждой строки.

Результат backend — ограниченный серверный read API со стабильной пагинацией, фильтрами, сортировками и согласованным scope с обзором покрытия TASK 51. В отдельном WinForms-клиенте 33–39 это таблица с виртуализацией и переходом в карточку/историю. Frontend-код в этом backend-репозитории не создаётся; UI не становится источником расписания, квалификации или определения достаточности данных.

## Фактическая основа и пробелы API

`GET /api/v1/roblox/discovery/candidates` уже ограничивает страницы до 100 записей, использует `afterUniverseId` и `universe_id_ascending`. `DiscoveryCandidate` содержит ID, first/last seen внутри retained evidence, timestamps persistence и число origins. Это живой снимок на каждый запрос; в нём нет единой строки с именем, источниками, jobs, последними метриками, next due и qualification.

`GET /api/v1/roblox/discovery/candidates/{universeId}/origins`, `/api/v1/monitoring/candidates/games/{universeId}` и `/api/v1/roblox/growth/games/{universeId}` дают части карточки одной игры. Bounded history `/api/v1/roblox/growth/games/{universeId}/history` пригодна для детализации. Ни один из этих контрактов не является готовой серверной таблицей недавно проверенных игр с фильтрами и сортировками. Существующие run DTO различают source membership и game taxonomy; это разделение следует сохранить.

## Планируемый consumer-independent контракт

Ниже приведена **целевая полная спецификация**, реализована только её ограниченная часть `/api/v1/monitoring/games` (см. [отчёт](../TASK54_MONITORED_GAMES_README.md)). На этапе исполнения выбрать отдельный versioned read route либо совместимое расширение каталога и согласовать его в TASK 34; действующий `/candidates` не менять несовместимо. Простого добавления полей в клиентский DataGridView недостаточно.

| Поле/группа будущей строки | Семантика |
| --- | --- |
| Universe ID, root Place ID, имя | Universe ID — уникальный ключ строки. Имя/Place ID возвращаются только из доступных retained metadata; если их нет, nullable с reason, без дополнительного сетевого обращения к Roblox при чтении таблицы. |
| Источники и memberships | Distinct source IDs, ограниченное summary происхождения и доступный переход к paged origins. Membership содержит source sort ID/вид/контекст/время evidence; множественные origins не дублируют строку игры. |
| First seen | Самая ранняя находка среди доступного retained evidence, с `first_seen_basis` и границей доступной истории. Это не lifetime first discovery и не время первого запуска программы. |
| Last discovery seen | Последнее допустимое discovery observation/evidence для выбранной когорты, отдельно от времени ingestion/persistence и успешного измерения. |
| Last successful measurement | Время последнего допустимого успешного измерения, с явным определением job success и фактически сохранённых метрик. Retained success не гарантирует свежесть каждого поля; отсутствие всей старой истории не доказывает «никогда». |
| Next due и состояние работы | Серверный due для текущего владельца расписания, причина/версия, queued/running/failed/unknown и first-measurement state. UTC-слот Charts и индивидуальный candidate due приводятся к общему read-контракту без изменения scheduler. Неизвестное время не заполняется клиентским таймером. |
| Последние метрики | CCU, накопленные Visits и другие реально поддержанные значения по capability: value, unit, observedAtUtc, quality/freshness/reason каждой метрики. Timestamp одной метрики не переносится на остальные; `null` не заменяется нулём, Visits не называются DAU. |
| Monitoring mode | Active/reserve/probe/charts/not scheduled/unknown с причиной, временем и policy version. Это состояние наблюдения, а не результат аналитического отбора. |
| Qualification | Отдельные status/reason/policy version/as-of/freshness, совместимые с TASK 19/41/51. Недостаточная история, stale/expired и неподдержанная версия явно видны; active не означает rising. |

Оболочка страницы содержит `AsOfUtc`, scope/filter signature, ordering, bounded limit, continuation cursor, consistency token, coverage/availability и сведения о неполных metadata. Все расчёты и фильтры выполняет сервер до materialization; полный корпус и полные histories в страницу не входят. Детальные origins и история загружаются по существующим bounded API при раскрытии одной игры.

### Сортировки, фильтры и согласованность

- Явно различать «недавно найдены» (`retained first seen`), «повторно замечены discovery» (`last discovery seen`) и «недавно проверены» (`last successful measurement`). Отдельно определить смысл сортировки по ingestion для поздно пришедшего evidence; её нельзя молча называть первой находкой. Каждая сортировка имеет направление, правило `nulls first/last` и Universe ID как стабильный tie-breaker.
- Минимальные фильтры: Universe ID/поддержанный ограниченный поиск имени; source/provenance и source sort membership; retained first-seen и last-discovery интервалы; last measurement/freshness; never measured/first queued/running/failed/missing metric; mode; qualification/reason; достаточность выбранной метрики за 1/3/7 суток. Уточнить поддержанную комбинацию и пределы параметров до реализации.
- Фильтры membership sort и taxonomy L1/L2 передаются разными параметрами. Игра из жанровой подборки может не иметь подтверждённого game genre, иметь конфликт taxonomy или несколько memberships. Ни отображение, ни серверная фильтрация не присваивают taxonomy из source sort автоматически.
- Keyset cursor включает выбранную сортировку, последнее sort value, null state, Universe ID и scope/filter signature; изменение фильтра/сортировки/снимка требует новой первой страницы. Использование cursor с другим scope отклоняется явной ошибкой. Offset-проход по 50 000 строк и клиентское объединение всех страниц для сортировки не допускаются.
- Выбрать ограниченный механизм снимка со стабильным составом и sort values при concurrent ingestion/обновлении метрик; одного `asOf` на изменяемых текущих данных недостаточно. Не держать длинную PostgreSQL-транзакцию на время пользовательского просмотра. Установить срок token/cursor и явный reset при expiry evidence или невозможности прежнего снимка; истёкшие данные скрываются до cleanup, TTL не продлевается ради пагинации.
- Обзор TASK 51 и таблица используют одинаковую когорту и фильтры; переход из карточки покрытия сохраняет metric/window/reason. Сервер возвращает UTC. Клиент может показывать локальное время с видимым поясом; локальная дата не меняет серверный порядок и UTC-границы фильтра.

## Критерии приёмки и оставшаяся работа

- [ ] Зафиксировать минимальные столбцы и точные семантики времени/отсутствия данных. Частично: строка API есть для retained discovery и CCU/Visits; остаются per-metric first-measurement, точный job success и Charts next due.
- [ ] Согласовать scope и first-measurement/per-metric/qualification states с TASK 51, без смешения режимов наблюдения и отбора. Частично: DTO и unknown/freshness разделены, но не выполнены PG-примеры genre-only, missing Visits, stale, never scheduled и единый snapshot scope Task 51.
- [ ] Спроектировать bounded endpoint, поддержанные фильтры, стабильные keyset orders и snapshot/reset semantics. Частично: новый отдельный route, keyset+signature+TTL и 5 порядков подготовлены; строгая стабильность изменяемого имени/metadata и согласование с TASK 34 остаются.
- [ ] Реализовать серверный список без N+1 и полной клиентской склейки. Частично: SQL-фильтры и сортировки до materialization, batched page growth без N+1 подготовлены; полные membership/jobs/window-фильтры и PG проверка остаются.
- [ ] Подтвердить план индексов для каждой поддержанной сортировки/фильтра на 10 000 и 50 000 fixtures. Не выполнено: запросов новой таблицы ещё нет; после реализации измерить планы, rows scanned, объём payload и согласованный latency budget. Индексы/миграции выбирать по результатам, не перечислять их как уже существующие.
- [ ] Описать отдельному WinForms-клиенту таблицу с серверной сортировкой/фильтрацией, виртуальными страницами, first-measurement причинами, раздельными mode/qualification и переходом в карточку TASK 55. Не выполнено: UI не реализован; передать контракт в TASK 36 и выполнить клиентскую часть вне backend-репозитория после готовности read API.
- [ ] Провести meaningful API/PG и клиентские проверки с сохранением evidence. Не выполнено: новой реализации нет; выполнить сценарии ниже после согласования контрактов. Наличие existing paged candidates не считается готовностью этой таблицы.

## Будущие проверки

Для каждой сортировки проверить одинаковые timestamps, null metadata/timestamps, положительные Universe ID, first/next/last page и отсутствие пропусков/дублей. Проверить смену фильтра с чужим cursor, плохой/истёкший token, лимиты, отмену и ошибки БД. При concurrent ingestion/новом измерении не смешивать sort values разных снимков; при expiry до cleanup выполнить оговорённый reset, не возвращать истёкшую строку.

Проверить различие недавно найденной игры и давно найденной, но недавно успешно измеренной; late evidence; несколько source origins одной игры; отсутствие имени; game taxonomy, отличную от source sort; successful job с одной отсутствующей метрикой; stale последнюю CCU при свежих Visits; отсутствие lifetime history после retention; next due при Charts ownership и candidate reserve/probe. Результат фильтра из TASK 51 должен совпасть с соответствующим агрегатом в одном scope/snapshot.

Для 10 000/50 000 fixture IDs подтвердить ограниченный размер страницы, отсутствие N+1 и полного чтения histories, SQL-планы и приемлемую стоимость каждой разрешённой сортировки. Это проверка производительности на fixtures, без обещания реального discovery-охвата. В отдельном WinForms-клиенте проверить виртуализацию, отмену устаревшего запроса после смены фильтра, сохранение UTC semantics, открытие карточки и обработку expired ID после restart.

## Зависимости, границы и точка продолжения

Основания: [TASK 27](TASK_27_DISCOVERY_CATALOG.md)/[32](TASK_32_DISCOVERY_API_ACCEPTANCE.md) — каталог и bounded read APIs; [18](TASK_18_LOCAL_MONITORING.md) — ownership/режимы/расписание; [19](TASK_19_ROBLOX_GROWTH.md)/[41](TASK_41_SHARED_ROBLOX_BUDGET_AND_QUALIFICATION.md) — наблюдения и квалификация. Согласование контракта — [34](TASK_34_WINFORMS_CONTRACTS.md), клиентская таблица — [36](TASK_36_WINFORMS_CATALOG_MONITORING.md), клиентская приёмка — [39](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md).

Контракт покрытия [51](TASK_51_MONITORING_CATALOG_COVERAGE.md) проектируется параллельно с общей семантикой scope/filter/token. Связанные наблюдения: [50](TASK_50_MONITORING_PROCESS_HEALTH.md) — процессы, [52](TASK_52_MONITORING_JOB_QUEUE.md) — job details, [53](TASK_53_MONITORING_EVENT_FEED.md) — события, [55](TASK_55_GAME_GROWTH_VISUALIZATION.md) — карточка/графики, [56](TASK_56_MONITORING_ALERTS.md) — уведомления. Ни один из этих экранов не требует запускать новую collection при GET таблицы. Search/Recommendations, новая taxonomy и численные пороги qualification этим ТЗ не включаются.

Фактическая работа по текущему поручению: создан только документ на основании существующих endpoints/DTO и связанных ТЗ. Серверный и клиентский код не менялся, сборки/тесты/процессы/БД не запускались. Проверку ссылок и согласованности пакета фиксировать в TASK.md. Точка продолжения после отдельного поручения на реализацию — примеры строк и сортировок, затем контракт снимка совместно с TASK 51 и обоснованный PostgreSQL query/index plan.

## Реализация 2026-10-20 — этап bounded read API

Подготовлены `IMonitoredGamesReader`, `PostgresMonitoredGamesReader`, `MonitoredGamesEndpoints` и локальная DI/маршрутизация. Источники: retained Discovery origins (строка по UniverseId), сохранённые metadata, совместимые CCU/Visits observations, candidate monitor snapshots. Серверная SQL сортировка/фильтрация/keyset cursor: 1..100 записей, 5-минутный TTL, pinned ingest cutoff; групповой batch для Growth policy 1/3/7d. No N+1 и no network. 

**Текущее состояние acceptance чекбоксов выше намеренно `[ ]`:** не реализован snapshot изменяемых metadata и полный набор source-sort taxonomy/jobs/freshness-фильтров, нет EXPLAIN/PG/.NET/WinForms приёмки, а scope Task 51 не гарантирует точное равенство при TTL gate. Не считать задачу полностью завершённой. Пользователь отложил тесты и предыдущие этапы, продолжение на общем gate.
