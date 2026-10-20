# Task 20 — фаза 4: Trend Lifecycle (2026-10-20)

**Статус: код подготовлен, runtime/.NET/PG/test acceptance НЕ проводилась по просьбе пользователя.** Базируется на фазах 1–3 и тех же `GameGrowthCalculator`, `EarlyTrendSignalEvaluator` и accepted/evidenceCurrent. Новых внешних вызовов к Roblox, автоматического Scheduler или миграций других источников нет. WinForms и deployment остаются отдельными параллельными ветками.

## Зачем новая таблица

3 daily `history[]` из фазы 3 — ретроспективная реконструкция по **текущим** accepted labels, а не фактическая история наблюдавшихся сигналов. Поэтому настоящий lifecycle можно показывать **только начиная со дня первой записи ежедневного снимка**. Новый append-once `trend_lifecycle_captures`: одна JSON-запись на комбинацию `(UTC day, labelType, metric, days)`, включая версии policy, охват каталога, membership scope и компактные доказательства каждой метки. Дубли одного дня не перезаписывают существующую запись. Пустой каталог допускает снимок с нулём меток. `capacity_exceeded` и payload >1MiB не сохраняются. Целевая retention 45 суток, как у других пользовательских данных.

Новая аддитивная миграция `20261020220000_TrendLifecycleCaptures` (вместе с миграцией фазы 1 `20261020210000_GameDescriptionEvidence`) добавлена **в EF Migration и в `Migrations/deploy.sql`**. Требует резервного копирования перед применением, сначала тестовая база; никаких миграций автоматически не запускалось.

## Одноразовая запись — только explicit opt-in

Новая worker role `lifecycle_once`. Она **НЕ вызывается** текущими Charts/Discovery/Scheduler workers и не делает HTTP запросов к Roblox. Нужно существующее подключение `ConnectionStrings__Trends` и применённые миграции.

Пример запуска через PowerShell из корня репозитория (при уже настроенной переменной подключения PostgreSQL):

```powershell
$env:Worker__Role = 'lifecycle_once'
$env:Worker__LifecycleOnce__Enabled = 'true'
$env:Worker__LifecycleOnce__LabelType = 'mechanic'
$env:Worker__LifecycleOnce__Metric = 'visits'
$env:Worker__LifecycleOnce__Days = '3'
dotnet run --project .\src\Roblox.Trends.Worker\Roblox.Trends.Worker.csproj -c Release
Remove-Item Env:Worker__Role,Env:Worker__LifecycleOnce__Enabled,Env:Worker__LifecycleOnce__LabelType,Env:Worker__LifecycleOnce__Metric,Env:Worker__LifecycleOnce__Days -ErrorAction SilentlyContinue
```

Это пример, **не просьба выполнять его сейчас**. Для другой комбинации меток/периода запускается отдельная ручная команда. Предусмотрены идемпотентная уникальность и ограничение одной записи в день по комбинации. Изменение стадии на протяжении дня не фиксируется; это намеренно — стабильная суточная гранулярность.

## Read-only API

`GET /api/v1/roblox/trend-lifecycle?labelType=mechanic&metric=visits&days=3&historyDays=30`

- `historyDays`: 1–45, по умолчанию 30. Данные читаются из **сохранённых снимков**, не пересчитываются из прошлого по сегодняшним меткам.
- `status`: `no_captures`, `partial_history` или `complete` в смысле полноты числа захваченных UTC-дней, **не гарантии научной достоверности**.
- Для метки: `currentStage`, `firstObservedAtUtc` (в пределах retained captures), `consecutiveObservedDaysInStage`, `observedDaysFromEmergingToAcceleration` (только если между этими этапами нет дыр), `history[]`, `transitions[]`, `cautions[]`.
- `not_captured`: в день вообще не записан снимок. `not_observed`: снимок есть, но метка не входит в текущий accepted/evidenceCurrent набор на момент записи. **Это не спад и не исчезновение тренда.**
- `observed_daily_change`: стадии различаются при двух подряд фактически захваченных днях; `observed_change_after_gap`: стадии отличаются через разрыв, точный день перехода неизвестен. `uncomparable_policy_change`: версии расчёта отличаются, численное изменение нельзя объявлять реальным переходом стадии. Каждый дневной элемент включает подпись политик (`capturePolicySignature`).

## Черновая политика стадий v1

- `insufficient_data`: не выполнены пороги достаточной истории.
- `quiet`: нет положительного сигнала и не выполнены прочие критерии.
- `watch`: ранний broad-positive сигнал, но недостаточно для emerging.
- `emerging`: достаточный текущий Early Signals кандидат.
- `accelerating`: Early Signals кандидат и в реконструированном предыдущем окне, текущая медиана выше предыдущей минимум на 5 процентных пунктов, число растущих не уменьшилось. **Это аналитический признак, не доказательство увеличения реальной аудитории каждой игры.**
- `broad_adoption`: достаточно широка **размеченная retained выборка** (>=15 игр, >=10 пригодных измерений, <2 недавно созданных), а не зрелость всего рынка Roblox.
- `declining_activity`: >=5 пригодных, >=3 падают, >=60% падающих, отрицательная медиана; **не утверждает, что ранее был пик**.

Порядок интерпретатора применяется к ранним статусам (insufficient -> declining -> accelerating/emerging -> broad_adoption -> watch -> quiet). Одинаковые статусы могут наблюдаться несколько суток подряд. Отдельной прогностической вероятности будущего пика нет. Версия всех алгоритмов сохраняется внутри снимков; в новой версии классификатора историю нельзя незаметно переписать.

## Ограничения / приёмка (НЕ выполнена)

1. `dotnet build` + compile всех изменённых DI/EF/worker/API файлов.
2. Миграции на **тестовой** базе после backup и проверка rollback; `psql`/EF script parity.
3. Проверить повторное выполнение в тот же UTC-день, конкурентный unique conflict, переполнение JSON и `capacity_exceeded`, missing days/labels, retention, корректность UTC и JSON-deserialization.
4. Двухдневный capture smoke, проверка переходов `emerging -> accelerating`, проверка ложной трактовки `not_observed` как decline, скорость endpoint для 300 меток x45 дней.
5. Калибровка черновых границ после нескольких недель истории; до этого стадии **экспериментальные**.

**Важное условие запуска:** фазы 1–3 и фаза 4 не проходили runtime-проверку. Не развёртывать автоматически на рабочей базе до интеграционной проверки. `deploy.sql` используется локальным скриптом миграций и теперь содержит обе миграции Task 20.
