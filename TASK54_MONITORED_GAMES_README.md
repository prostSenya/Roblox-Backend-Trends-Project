# Task 54 — Monitored Games Table (backend, source-only)

**Дата:** 2026-10-20. **Состояние:** реализован ограниченный read-only backend-срез; полная приёмка и ряд требований Task 54 остаются открытыми.

## Установка

`RobloxTrends_Task54_MonitoredGames_PATCH.zip` накладывается на полный `RobloxTrends_Task53_EventFeed_SOURCES.zip` или на уже обновлённый проект с Task 53. `RobloxTrends_Task54_MonitoredGames_SOURCES.zip` — полный актуальный исходный срез.

Новых миграций и правок Scheduler/worker нет. Миграции Task 20/Task 53 из предыдущих фаз всё ещё должны быть установлены перед запуском полной версии backend.

## API (локальный desktop-профиль)

`GET /api/v1/monitoring/games?source=all&mode=all&qualification=all&measurement=all&sortBy=last_discovered&limit=50`

Фильтры:
- `source`: `all`, `roblox_charts`, `roblox_search`, `roblox_recommendations`, `roblox_developer`;
- `search`: до 80 символов, case-insensitive подстрока названия; SQL wildcard ввод экранирован;
- `mode`: `all`, `active`, `reserve`, `probe`, `charts`, `unknown`;
- `qualification`: `all`, `rising`, `stable_low`, `observed_not_rising`, `undetermined`;
- `measurement`: `all`, `measured`, `unmeasured` — *только сохранённые совместимые значения CCU/Visits*;
- `sortBy`: `last_discovered`, `first_seen`, `last_measured`, `latest_ccu` (все DESC NULLS LAST), `universe_id` (ASC); UniverseId — обязательный tie-breaker;
- `limit`: от 1 до 100, `cursor`: токен следующей страницы; курсор привязан к фильтрам, сортировке и limit.

Неверный cursor/filter: HTTP 400. Истёкший cursor через 5 минут: HTTP 410 с обязательным перезапуском просмотра.

## Семантика строки

- Одна строка на **UniverseId** по живому retained discovery evidence; `sources` — distinct source IDs, `retainedOriginCount` — число retained origins **в выбранном source-scope**.
- `firstRetainedSeenAtUtc` — минимум fetched-at среди сохранённых origins в выбранном scope; **не lifetime дата первой находки**. `lastDiscoverySeenAtUtc` — максимум fetched-at. Persisted-at применяется отдельно для фиксации границы курсора.
- `name`, `rootPlaceId` — только сохранённые metadata, без сетевого запроса к Roblox. Значения могут отсутствовать или обновляться между страницами (таблица `games` не версионируется).
- `lastRetainedMeasurementAtUtc` — последнее **совместимое валидное** наблюдение CCU/Visits, а не доказательство удачного завершения collection job. `no_retained_measurement` не означает «никогда не измерялась».
- `ccu` и `visits` имеют независимые `value`, `observedAtUtc`, `availability`, `freshness`. Их расчёты и окна `window1Day/window3Days/window7Days` делаются через тот же `GameGrowthCalculator`/`GameGrowthPolicy`, что и Task 19. `window.status != complete` нельзя интерпретировать как нулевой рост.
- `monitoringMode`, `nextDueAtUtc` и `qualification` берутся из latest сохранившегося candidate snapshot, только при совместимой версии/достаточной свежести. При отсутствии mode будет `unknown`, при отсутствии due — `null`. Это **не** вычисление next Charts due и не проверка liveness Scheduler.
- `qualification` — независимый аналитический статус, не синоним `monitoringMode`.

## Пагинация и известные ограничения

В SQL фильтрация выполняется **до LIMIT** и до выдачи страницы. Источники дедуплицируются в самой БД. Первая страница привязывает `asOfUtc`; последующие не видят факты, впервые сохранённые после этой отметки (`persisted_at_utc <= asOfUtc`). Учитываются лишь факты, чьё `expires_at_utc` превышает конец жизни курсора (5 минут), чтобы в середине просмотра не исчезали доказательства по TTL. Вся история одного запроса собирается только для не более 100 UniverseId одной страницей дополнительного batch SQL, без N+1.

**Это не строгий durable database snapshot**: таблица `games` содержит изменяемые name/rootPlaceId, а фильтрация по имени может пересчитать состав при конкурентном обновлении. Как отмечено в `consistency`, полная стабильность имени/порядка и согласованность с одним scope Task 51 потребуют versioned metadata либо отдельного persisted snapshot. UI обязан обрабатывать reset/reload; не следует выдавать это за выполненную строгую приёмку Task 54.

Не включены: source-sort membership и отделение от game taxonomy в фильтрах; status/first-queued/running/failed collection jobs по UniverseId; истинный Charts next due; поиск/фильтрация по полноте окон 1/3/7 *до пагинации*; индексная оптимизация 10k/50k; точный токен неизменяемых metadata; интеграционные проверки PG/HTTP.

## Безопасность, проверки и дальнейшие шаги

- Маршрут регистрируется только при `RobloxTrends:LocalDesktop=true` (локальный loopback); не открывать его публично без Task 34 auth/profile isolation.
- Не инициирует Roblox HTTP, сбор, перераспределение очереди или изменения данных.
- Проверено локально: содержимое архива, относительные зависимости/DI/route, простые статические структурные инварианты.
- **НЕ проверено:** dotnet build, PostgreSQL схемы/EXPLAIN/конкурентные курсоры, HTTP-тесты, 10k/50k perf/WinForms. По решению пользователя приемка отложена.
- Продолжение: Task 55 — детализация измерений одной игры, Task 56 — alerts; полная Task 54 дорабатывается на общем integration gate.
