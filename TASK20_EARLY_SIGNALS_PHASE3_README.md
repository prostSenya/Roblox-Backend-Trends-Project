# Task 20 — фаза 3: ранние сигналы механик и сеттингов (2026-10-20)

**Статус: код подготовлен, acceptance не проводилась.** Предыдущая фаза 1 требует миграцию `20261020210000_GameDescriptionEvidence`. Не включать на работающем экземпляре без сборки, миграции на тестовой БД и проверки результатов. В этом этапе нет новых миграций, внешних HTTP-вызовов, jobs и фонового Scheduler.

## Read-only API

`GET /api/v1/roblox/early-signals?labelType=mechanic&metric=visits&days=3`

Параметры: `labelType=mechanic|theme`, `metric=visits|ccu`, `days=1|3|7`, опциональный `asOfUtc` (строго UTC, не более 25 дней назад). По умолчанию mechanic/visits/3d. Возвращается `EarlySignalReport` с `status=complete|capacity_exceeded`, policy versions, `membershipScope`, `historyMethod`, `catalogGames`, `acceptedLabeledGames`, `signals[]`.

Каждая `signals[]`: `label`, `currentStatus`, `newlyEmergingComparedWithPreviousDay`, `history[3]` от `asOfUtc - 2d` до `asOfUtc`. Это **реконструкция дневных окон** из retained-наблюдений, а не запись о том, когда эти метки реально появились. Во все исторические дни применяется **текущий** состав `accepted + evidenceCurrent` (при сохранённом retention); невозможно заявить, что метка была известна в прошедшие дни. В дни до достоверного `CreatedAtUtc` игра не включается; при отсутствии даты создания остаётся с предупреждением.

## Сигналы

`status`: `insufficient_data` / `no_signal` / `watch` / `emerging_candidate`. `emerging_candidate` — **исследовательская гипотеза**, а не прогноз. Вычисление детерминировано, без LLM и самоподтверждения меток. Все пороги черновые, версия `roblox-early-label-signal-v1-draft`:

- Coverage: `eligible >= 3` и `eligible / total >= 0.5` для конкретной метрики, периода и исторического среза.
- Breadth: минимум 3 растущие игры, не менее 60% от eligible, медианный определённый % роста > 0; минимум 2 разных **имени** разработчиков среди растущих игр (имя — ненадёжный proxy для ownerId, поэтому `developer_display_names_not_verified_owner_ids` во всех ответах).
- Freshness: минимум 2 игры с достоверным `CreatedAtUtc` в последние 14 дней.
- Не один хит: доля крупнейшей положительной дельты <=75% от суммы положительных дельт внутри группы; отсутствие пригодной суммы блокирует emerging.
- Visits acceleration: минимум 2 игры, для которых Task 19 смог вычислить `VisitsRateChangePercent > 0` на полном текущем и предыдущем окне. Для CCU ускорение из rate не вычисляется; применяется breadth/freshness/concentration без этого условия, с явным caution.

Каждый дневной срез возвращает total/eligible/unknown, rising/falling/unchanged, медиану и её знаменатель, new games, известные даты создания, число поднявшихся игр с заполненным именем разработчика, количество различных имён (не подтверждённых субъектов), acceleration eligible/positive, долю ведущей игры, `evidence[]`, `blockingReasons[]`, `cautions[]`. Пустые/недостаточные данные **не считаются нулевым ростом**. Возможный сигнал `newlyEmergingComparedWithPreviousDay` означает лишь изменение вычисленного состояния **с нынешним составом меток**, не исторический alert.

## Операционные рамки

- Только текущий retained каталог до 20 000 игр, 100 000 связей `label—UniverseId`, 300 меток; превышение -> только `capacity_exceeded`, никаких неполных агрегатов.
- При чтении одна PostgreSQL `REPEATABLE READ` транзакция; пакетные запросы, фильтры source/quality/expiry, не смешиваются PlaceId и UniverseId.
- История: 18 дней наблюдений для 7d Task19 сравнения с предыдущим 7d окном и снимков от -2 до 0 дней. Вычисления CPU/PG затратны; НЕ опрашивать API на каждом кадре UI, перед частым использованием добавить материализацию/кэш на короткий TTL.
- Внешние Search/Recommendations/Creator API, YouTube/TikTok, Scheduler, миграции, серверное развёртывание и WinForms **не изменяются**.

## Приёмка (не проведена по желанию пользователя)

1. Обязательная миграция фазы 1 в тестовой PG после backup; `dotnet build` и unit/integration tests для фаз 1–3.
2. Проверить реализацию `current membership ≠ historical membership`, повторные метки, рост нескольких независимых UniverseId, дубликаты, отсутствующие developer names/created timestamps, один доминирующий хит, нулевую baseline, Reset Visits, редкие CCU-снимки, stale observations и empty/overflow/capacity cases.
3. Сравнить новые ответы с Task 19 и `/api/v1/roblox/label-trends` на одном UTC и группе. Замерить latency при 10k/20k играх.
4. Численные пороги откалибровать по нескольким неделям истории и вручную проверенным ложноположительным сигналам. Не называть draft policy принятой.

Нет новых таблиц: при необходимости настоящих исторических версий меток и подтверждённого creatorId потребуются отдельные поля/снимки; текущий API не подменяет их догадками.
