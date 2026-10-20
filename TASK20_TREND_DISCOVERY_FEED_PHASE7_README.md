# Task 20 — фаза 7: Trend Discovery Feed (2026-10-20)

**Статус: код подготовлен; .NET build/xUnit/PostgreSQL/runtime не проверены по просьбе пользователя.** Это финальная *кодовая фаза аналитики* Task 20, но не пройденная приёмка Task 20 в рабочей БД.

## Назначение и API

`GET /api/v1/roblox/trend-discovery-feed?metric=visits&days=3&historyDays=30&limit=50`

- `metric=visits|ccu`, `days=1|3|7`, `historyDays=1..45`, `limit=1..100`.
- По запросу синтезирует одну подборку из **двух** current accepted/current-evidence opportunity reports (mechanic и theme), двух реально сохранённых lifecycle histories и одного отчёта mechanic×theme pairs. Не пишет в БД и не обращается к Roblox или внешним источникам.
- Приоритеты **не являются общей числовой шкалой**: `research_now` для label, только после подтверждённого двухдневного Lifecycle; `research_candidate` для перспективной пары по **одному** выбранному окну, не подтверждённой отдельным pair-lifecycle; `watch` для наблюдения; `context` для наблюдавшегося перехода стадии без текущего положительного сигнала.
- Карточки содержат `id`, `kind` (`label|mechanic_theme_pair|stage_change`), метки, статус исходного сигнала, количество игр/пригодных окон/растущих/недавних игр, медианный процент, evidence, blockingReasons, cautions и предложенное действие.
- Для пар `exampleUniverseIds` = до пяти ID из результатов Phase 6, **не** отдельный рейтинг крупнейших драйверов роста. Для одиночных меток список примеров пуст: их read model не предоставляет individual UniverseId и выдумывать эти значения нельзя.
- `recentObservedTransition` доступен только если в действительно сохранённых дневных снимках есть `observed_daily_change`, дата последнего перехода сегодня/вчера по UTC и текущая стадия совпадает с последним переходом. Приоритет label берётся из текущего accepted/current opportunity; переход не является новым самодостаточным сигналом роста.
- Порядок детерминирован: ordinal priority, наличие свежего перехода, число растущих/новых игр, устойчивый ID. Никакого скрытого Opportunity Score, прогноза пика/ROI или рекомендаций для запуска проекта.

## Корректность/ограничения

- Если **любой** из фазовых источников возвращает `capacity_exceeded` либо opportunity source unavailable — `capacity_exceeded/source_unavailable` и **пустая подборка**, без ложной частичной рейтинговой выдачи.
- Если внутренние источники сами усечены (максимум 100 opportunity items на тип метки и 100 пар) — статус `partial_source_limit`, `truncated=true` и явное предупреждение; карточки допустимы для исследования, но рейтинг нельзя считать полным.
- Нет реально сохранённых Lifecycle-снимков — `provisional_missing_lifecycle_captures`; есть gaps — `partial_lifecycle_history`. Отсутствие снимка не трактуется как падение и никогда не создаёт `research_now`.
- Отсутствуют текущие перспективные сигналы, сочетания и переходы — `no_findings` (не утверждение об отсутствии трендов на всём Roblox).
- Членство в классификации — **текущее**, current retained accepted/evidence; охват ограничен наблюдаемыми UniverseId. Статистическая причинность сочетания и независимость разработчиков не подтверждены; имена разработчиков являются proxy.
- Внутренние источники читаются последовательно с общим UTC anchor, но без единой сквозной repeatable-read транзакции; sampling-time mismatch отражён в cautions. Daily feed **не сохраняется**, не является уведомлением и не означает автоматического task/прототипа.
- Проверки `asOfUtc`, доступности источников, миграций Task 20 phase 1/4, retention и полноты таблиц должны быть выполнены при приёмке. Данные из `lifecycle_once` надо накапливать в последовательные дни; historical captures backfill не вводится.

## Изменённые файлы

- `src/Roblox.Trends.Application/Mechanics/TrendDiscoveryFeed.cs` — DTO, политика и чистый evaluator.
- `src/Roblox.Trends.Infrastructure.Persistence/PostgresTrendDiscoveryFeedReader.cs` — read-only composition с имеющимися читателями/хранилищем.
- `RobloxTrendsWebApi/Endpoints/TrendDiscoveryFeedEndpoints.cs` — endpoint + validation.
- `src/Roblox.Trends.Infrastructure.Persistence/PersistenceRegistration.cs`, `RobloxTrendsWebApi/Program.cs` — DI и endpoint mapping.
- Бэклог, дорожная карта, задача 20 и журнал решений — статус «код готов, приёмка открыта».

## Приёмка (ещё НЕ проведена)

1. `dotnet build .\RobloxTrendsWebApi.sln -c Release --nologo` на Windows/.NET 10; затем целевые xUnit и тестовый PostgreSQL.
2. Миграции phase 1/4 на **тестовой** БД после бэкапа, затем API smoke по параметрам 1/3/7 дней и обеим метрикам.
3. Ручные кейсы: нет меток, нет captures, отсутствующий день, старый policy signature, переход после gap, пересечение меток, пара с недостающим baseline, zero visits baseline, усечение 100, exceed 20k/100k/300/3000, отсутствие partial ranking, JSON serialization.
4. Калибровка порогов на накопленной реальной истории, отдельная проверка правомерности использования Roblox API и включения новых scheduled sources (не входят в этот патч).

**До выполнения этих пунктов Task 20 закрыт как этап написания кода, но не как работающее проверенное решение.** WinForms и серверное развёртывание — отдельные параллельные направления.
