# Предложение расписания источников и captures — TASK 83

Дата: 2026-10-21. **Статус: пользователь явно принял first contour 2026-10-21; локальная реализация разрешена, activation выключена. YouTube ниже остаётся отдельным предложением.** Подтверждение передано root из прямого ответа пользователя. Это не включение сетевого доступа и не подтверждение provider quota. Задачи 78/82 сохраняют отдельные calibration/access gates.

## Предлагаемый первый opt-in контур

Все новые переключатели по умолчанию `false`. Код можно собрать и проверить на fixture transports и disposable PostgreSQL без активации пользовательского worker или provider.

| Путь | Cadence / UTC окно | Зафиксированный corpus одного окна | Максимум обычных HTTP GET без повторов | Условие активации |
| --- | --- | --- | --- | --- |
| Roblox Search | Каждые 6 часов: 00/06/12/18 UTC | До 3 явно заданных фраз и/или offline generated queries, суммарно 3; до 2 страниц на фразу | 6 за окно / 24 в сутки | Отдельный Search opt-in + существующий Roblox shared budget; пустой corpus — объяснённый пропуск |
| Roblox Recommendations | Каждые 6 часов | До 2 retained UniverseId roots; одна страница на узел, depth ≤1, максимум 6 узлов на план | 6 за окно / 24 в сутки | Отдельный Recommendations opt-in + существующий shared budget; неизвестные seeds не выдумывать |
| Roblox Developer | Каждые 24 часа с 00 UTC | До 2 retained **typed** creator seeds; одна creator page и один games metadata GET на seed | 4 в сутки | Отдельный Developer opt-in + существующий shared budget; имя разработчика не становится creator ID |
| Lifecycle capture | Ежедневно; начиная с 00:05 UTC, проверка существующим scheduler tick | Четыре комбинации: mechanic/theme × visits/ccu, `days=3` | 0 — чтение только PostgreSQL | Отдельный capture opt-in; текущая retained evidence, существующие quality gates |

Объём Roblox этого контура — **52 обычных GET для окон одних UTC суток до повторов**, сверх существующих Charts/metadata jobs. Это предел объёма планов, не объявленная квота Roblox и не физический календарный daily cap: выполнение может перейти на следующий день в пределах plan grace. Нынешняя discovery page сама HTTP retries не делает; persisted job допускает до пяти attempts, Developer делает до двух GET на attempt. Каждый outbound attempt проходит прежний coordinated fail-closed budget: по умолчанию 24/min, интервал ≥2500 ms, плюс provider Retry-After. При исчерпании общего бюджета план может остаться partial/expired; completeness не подменяется нулевыми результатами.

Принятое решение — этот ограниченный первый контур; YouTube recurrence остаётся отдельным обязательным остатком TASK 83 до согласования и реализации квот ниже. Одобрение таблицы разрешает локальную реализацию и fixture проверки; production opt-in/credentials/live run остаются отдельным действием оператора.

## Durable occurrence и сбои

1. Идентичность текущего окна: `source + approved policy version + normalized config hash + UTC bucket start`. Search session ID детерминирован из этой идентичности. Все корневые seeds и пути замораживаются **одной транзакцией** при первом успешном staging. Повторный tick не дополняет тот же occurrence новыми mutable seeds.
2. Добавить в существующий discovery port атомарное `StagePlanOnceAsync`: transaction-scoped advisory lock по plan key, проверка уже сохранённого плана, затем все roots и jobs в одной транзакции. Crash перед commit оставляет ноль roots; crash после commit оставляет весь первоначальный batch. Изменение sampled retained metadata внутри окна не меняет сохранённый batch.
3. План живёт до `bucket end + 1 hour`. Такой срок включает всё исходное окно: cleanup не может удалить occurrence внутри окна и разрешить повторный staging того же окна. Данные по-прежнему не живут дольше 45 дней. После истечения фактической истории пропуски становятся unknown.
4. Scheduler создаёт только текущее окно. После нескольких часов/дней простоя не воспроизводит пропущенные запросы и не сочиняет исторические captures. По завершении source plan retained plan status остаётся доказательством именно сделанного объёма до TTL.
5. Использовать нынешние PostgreSQL jobs, lease fencing и атомарный `CompletePageAsync`, без нового брокера/планировщика. Existing route cooldown не сбрасывается новым occurrence.
6. Opt-in исполнитель discovery работает рядом с существующим Roblox collection worker. Выбирает по очереди Search → Recommendations → Developer, не более одной bounded page за проход, с отдельным scope/exception boundary. Пустая/failed семья не останавливает другие. Между экземплярами работают общие leases; в пределах семьи сохраняется existing available-at ordering. Shared provider quota может ограничить throughput всех семей: гарантия ненулевого числа успешных ответов при исчерпанной внешней квоте не обещается.
7. Один live page имеет нынешний transport timeout 20 секунд и lease 2 минуты. Отменённый/упавший процесс не завершает чужой lease. Повторное выполнение ограничивается existing retries и finite plan, результаты фиксируются fenced transaction.
8. Lifecycle уникален по `(labelType, metric, days, actual UTC day)`. Уже существующий `ITrendLifecycleStore.CaptureAsync` и unique key дают idempotency/concurrent one winner. Неполный отчёт остаётся `not_captured`, старые пропуски не восстанавливаются сегодняшними значениями. Не требуется новая capture-таблица.

## YouTube — точное отдельное решение, пока не активировать

Существующий `ExternalCollectionJobHandler` вызывает Discover и Collect. Для explicit IDs это **два** `videos.list` на каждый batch до 50 видео; для 100 IDs — четыре GET на job, до HTTP/job repeats. Поэтому планирование только из числа Collect-запросов недооценивает расход вдвое.

Предлагаемая следующая политика: opt-in retained accepted/current game-linked corpus ≤500 unique video IDs; 10-минутные окна, до 100 IDs/job, frozen corpus occurrence и детерминированные job IDs. При 500 видео полный суточный обычный объём — `ceil(500/50) × 2 × 144 = 2880` `videos.list` calls. Независимые retries также расходуют quota. >500 eligible IDs — явный capacity gate, а не молчаливое исключение части corpus.

Перед такой recurrence нужны:

- Явные effective Google project quotas и общий non-secret quota scope для всех процессов этой установки; одна API key не является доказательством свободной quota. Использование того же проекта внешними клиентами остаётся известным ограничением.
- Отдельные coordinated counters для `search.list` и other methods, календарный день **Pacific Time** с DST (23/25 часов), durable Retry-After и request-time charging для каждого HTTP attempt, включая ручные jobs. Нынешний rolling route window не выдаётся за provider calendar-day quota.
- Предлагаемые локальные потолки — 80 `search.list` calls/day и 9000 other units/day при подтверждённых effective quotas как минимум 100/10000 соответственно. Это запас этой установки, не автоматическое разрешение пользоваться аккаунтом. Recurring Search на первом этапе выключен; отсутствие accepted game links не заменяется поиском по совпавшему названию.
- При исчерпании бюджета job откладывается до реального provider-day boundary; при конфликте credentials/access — fail closed. Ни quotaExceeded, ни неизвестная статистика не создают нулевые observations.

Основание текущих provider numbers: [официальная quota table YouTube](https://developers.google.com/youtube/data/determine_quota_cost), [search.list](https://developers.google.com/youtube/data/reference/rest/v3/search/list), [videos.list](https://developers.google.com/youtube/data/reference/rest/v3/videos/list); checked 2026-10-21. Документация от 2026-10-15 отделяет 100/day Search calls от 10000/day other units. Effective account limits не проверялись. Детали доступа остальных источников — [матрица 82](SOURCE_CAPABILITIES_2026_10_21.md).

## План локальных изменений и ownership

Исполнитель 83 владеет новыми `PeriodicResearch*` файлами Application/Worker, новым atomic staging методом в `DiscoveryWorkContracts.cs` и `PostgresDiscoveryWorkQueue.cs`, registration в **Worker** `Program.cs`, opt-in settings, новыми unit/PG tests и отдельными docs83. Root владеет API `Program.cs`, Contracts publication и общими TASK/roadmap/backlog/защищёнными `.agents`. Изменение public Contracts для первого контура не требуется; не менять согласованный package 1.1.0.

Подтверждение таблицы cadence/limits и semantics skips получено 2026-10-21. Реальные фразы/seeds остаются operator configuration и disabled. Для локальной реализации не нужны секреты/платные вызовы. 79 metadata migration/source stable; 80/81 code ownership не затрагивается. Сборки согласовывать с текущим verification agent.

## Проверки и критерий честного закрытия

- Unit: UTC bucket boundaries, deterministic config identity, upper bounds, disabled defaults, invalid settings, stable Search session, no source HTTP from lifecycle path.
- Disposable PostgreSQL: concurrent staging one winner, roots freeze despite resampled metadata, transaction rollback/crash boundary, repeated ticks/restart, next bucket, expiry-before-cleanup, bounded fan-out and lease reclaim; no unbounded reads/backfill.
- Fixture transport: round-robin progress при busy/empty/error одной семьи, общие budget/cooldown across processes, Retry-After and timeout; ни один тест не вызывает реальный provider.
- Daily capture: concurrent winner, повторный tick, missing day gap, failed capture retries только текущего дня.
- YouTube quota/corpus/collection не закрываются этим first contour. Длительный **реальный разрешённый** accumulated-history run и продуктовая calibration также не закрываются fixture run или количеством найденных IDs. Если live access не предоставлен, этот последний acceptance остаётся явно открытым в TASK 83.

Пользователь утвердил first-contour таблицу (Search/Recommendations каждые 6 ч, Developer и четыре DB-only capture ежедневно, opt-in по умолчанию off, без backfill). YouTube recurrence оставлена отдельным следующим шагом с явным quota gate; это не выдаётся за её утверждение.
