# Task 20 — фаза 5: Opportunity Detection (исходники, 2026-10-20)

**Состояние: backend-код подготовлен; .NET-компиляция, xUnit, PostgreSQL и HTTP-проверка сознательно отложены по просьбе пользователя.** Работа основана на Task 20 фазах 1–4: `IEarlyTrendSignalReader`, `ITrendLifecycleStore`, принятых актуальных метках (`accepted + evidenceCurrent`) и реально сохранённых дневных снимках. WinForms, внешнее развёртывание, Charts Scheduler, автоматические уведомления и сетевые запросы к Roblox не изменены.

## Что добавлено

- Чистая, версия `roblox-opportunity-triage-v1-draft`, `TrendOpportunityEvaluator` в Application/Mechanics.
- Композиция существующих читателей `PostgresTrendOpportunityReader`: **последовательное** чтение одной scoped EF Core БД без новых SQL-таблиц/миграций и без новых HTTP-запросов.
- Read-only endpoint `GET /api/v1/roblox/opportunities?labelType=mechanic&metric=visits&days=3&historyDays=30&limit=50`, `labelType=mechanic|theme`, `metric=visits|ccu`, `days=1|3|7`, `historyDays=1..45`, `limit=1..100`.
- Выводит исследовательские кандидаты по **текущим принятым меткам**, source-status, положение в сохранённом Lifecycle, видимую метрику и полноту, evidence / blockingReasons / cautions. Сортировка: ordinal priority → число растущих игр → число недавних игр → имя метки; нет скрытого балла. В ответе есть `totalCurrentLabels`, `returnedItems`, `truncated`, totals **по всем**, включая не вошедшие в `limit`.

## Правила приоритета (экспериментальные)

| Priority | Условие | Смысл |
| --- | --- | --- |
| `research_now` | сегодняшний Early Signal = `emerging_candidate` **и** два последовательных фактически сохранённых снимка одной версии политики, оба `emerging` либо `accelerating`, последний <=1 календарных UTC суток | Исследовать игры и возможность малого прототипа; **не** прогноз успеха |
| `watch` | сейчас emerging/watch, но недостаточно подтверждённых снимков, либо ранее был свежий positive stage, а сегодняшний сигнал ослаб | Следить за следующим срезом, изучать игровые примеры |
| `defer` | нет текущего положительного сигнала при достаточной истории | Не приоритизировать сейчас; `broad_adoption` и `declining_activity` — наблюдения внутри retained каталога, не рынок целиком |
| `insufficient_evidence` | недостаточно сопоставимых окон Task 19/20 | Сначала накопить историю и coverage |

- Последний capture считается свежим не позже вчерашнего UTC-дня; дополнительно требуется та же версия Lifecycle/Early/Growth policy **как у текущего чтения**. Разрыв между двумя capture-днями или смена версии не подтверждают `research_now`.
- `NewlyEmergingComparedWithPreviousDay` — реконструкция по **текущим** accepted labels. Она выводится с предупреждением, но сама по себе не даёт высокого приоритета.
- Количество независимых разработчиков сейчас оценивается по **отображаемым именам**, а не надёжным owner IDs. Неполная дата создания/метрики также отражается в cautions.
- Метка, которая существовала в истории, но больше не входит в **текущий** accepted/current набор, не включается как возможность; число таких меток возвращается в `pastLabelsNotCurrentlyAccepted`.
- Если дневных capture пока нет, status=`lifecycle_not_started`; все текущие emerging остаются `watch`. Это ожидаемо до ручного `lifecycle_once` и как минимум двух последовательных суток захвата.
- `capacity_exceeded` из Early Signals пробрасывается как неуспешный статус без частичного ранжирования.

## Никакого числового Opportunity Score — намеренно

В дизайн-документе Opportunity Score требует **Growth Score + External Interest Score + Competition Score + Freshness Score + Confidence Score** с нормализацией и объявленными весами. Здесь доступны только Roblox-only evidence и фрагменты свежести. Мы **не** подставляем нули, неизвестные числа или нормализацию на малой выборке. Поле `opportunityScore` всегда `null`, `scoreStatus=unavailable_missing_external_interest_competition_and_calibrated_confidence`, уверенность низкая или отсутствует. Нет оценки будущего пика/ROI или гарантии успеха прототипа.

## Важные ограничения

- `partial_history` / `lifecycle_not_started` различают историю от сегодняшнего сигнала. Read-only endpoint **никогда** не создаёт дневные записи.
- В ответе объединяются два отдельных чтения БД с немного разными моментами `AsOfUtc`: снапшотной атомарности между ними нет. Эти ограничения явно отражаются в `cautions`.
- `confidence=low_roblox_only` не соответствует high/medium cross-source confidence. Принятые механики основаны на ручных решениях, а не полностью верифицированных игровых действиях.
- Thresholds и статусы — черновая политика для исследования. Перед автоматическими уведомлениями/прототипированием нужна калибровка на репрезентативных накопленных данных.
- Не подключён никакой массовый обход Roblox; правила допустимого использования его API остаются отдельным ограничением Task 58.

## Acceptance НЕ проведена

1. `dotnet build` + unit checks чистого evaluator и endpoint DI; никаких проверок от текущей работы не заявлено.
2. На тестовой PostgreSQL после backup применить миграции фаз 1 и 4, запустить `lifecycle_once` минимум в два последовательных UTC-дня и проверить endpoint (пока это нельзя симулировать реальной одно-дневной записью без смены даты в базе).
3. Разобрать no captures/partial, новый кандидат без history, stale captures, gap, смену policy, label исчез из accepted, capacity exceeded, truncation и стабильность порядка.
4. Проверить согласованность статусов с фактическими наблюдениями и пересмотреть пороги через несколько недель данных. До этого — **код подготовлен, runtime не принят**.
