# Task 58 — bounded Recommendations Graph (2026-10-20)

**Статус: код подготовлен, приёмка НЕ выполнена.** Пользователь попросил двигаться дальше без запуска тестов. Ни компиляция .NET 10, ни xUnit, ни PostgreSQL, ни live HTTP не запускались. Допустимость систематического мониторинга чужих игр по правилам Roblox остаётся открытым условием; ничего не запускается автоматически.

## Что добавлено

- В существующей роли `Worker:Role=discovery_once` появился **отдельный opt-in** `Worker:DiscoveryOnce:EnableRecommendationGraph=true`. Без этого флага прежний `RecommendationSeedUniverseId` по-прежнему означает ровно одну страницу и глубину 0.
- Можно передать один явный `RecommendationSeedUniverseId` либо выбрать 1–2 свежих UniverseId из retained каталога через `RecommendationGraphSeedsFromCatalog`; общий предел корневых seed — **2**, со стабильной дедупликацией.
- `RecommendationGraphDepth`: от 0 до **2** переходов от корня (по умолчанию 1). `RecommendationGraphMaxPages`: **1–6** GET за план (по умолчанию 6); лимит обязан покрывать число корней. Каждый узел запрашивается **только на странице 1**, потому что live-проба показала повтор рекомендаций на page 2.
- Ветка графа для этого типа плана — максимум **2 потомка на узел** (остальные видимые связи сохраняются как найденные origins, но не планируются для HTTP). Это ограничение действует и при повторной проекции сохранённых путей. Граф наследует защиту от циклов по trail, исключение самоссылок, сохранение различных путей и дедупликацию work items по UniverseId в рамках плана.
- Работа и provenance (`roblox_recommendations`) записываются через существующую `IDiscoveryWorkQueue` и `CompletePageAsync` без новой схемы или второго каталога. Все GET идут через `RobloxDiscoveryLivePageClient` и общий PostgreSQL HTTP budget; HTTP клиент не использует cookies/redirects/retries.
- Для каждого выполненного узла сохраняется лог количества IDs, пересечений с retained-каталогом, повторов внутри плана, новых origins и jobs. Итоговый лог включает **число различных UniverseId, которых не было в каталоге на момент их чтения**, и остаток pending/partial. Это **не** Roblox-wide coverage и не lifetime novelty.

Важно: `MaximumWorkItems` ограничивает **работы, поставленные в очередь**, а `RecommendationGraphMaxPages` ограничивает **GET этого конкретного ручного запуска**. При исчерпании бюджета план может оставить pending items до своего срока жизни (1 час), которые не будут автоматически выполнены обычным worker; это видимо в статусе. Поздние общие пути могут требовать DB-only path replay (однократный режим его не запускает). Это ограничение нужно учитывать при приёмке полноты графа.

## Параметры и ручной запуск

Следующий пример — **только после подтверждения допустимости использования API и runtime-проверок на отдельной базе**. Существующий `discovery_once` не меняет конфигурацию production Scheduler/launcher. Ничего из этого не включено по умолчанию.

```powershell
$env:Worker__Role = 'discovery_once'
$env:Roblox__Discovery__EnableOneShot = 'true'
$env:Roblox__SharedBudget__Enabled = 'true'
$env:Worker__DiscoveryOnce__EnableRecommendationGraph = 'true'
$env:Worker__DiscoveryOnce__RecommendationGraphSeedsFromCatalog = '1'
$env:Worker__DiscoveryOnce__RecommendationGraphDepth = '1'
$env:Worker__DiscoveryOnce__RecommendationGraphMaxPages = '4'
Remove-Item Env:Worker__DiscoveryOnce__RecommendationSeedUniverseId,Env:Worker__DiscoveryOnce__SearchQuery,Env:Worker__DiscoveryOnce__SearchQueries,Env:Worker__DiscoveryOnce__GeneratedSearchQueries,Env:Worker__DiscoveryOnce__CreatorsFromCatalog -ErrorAction SilentlyContinue
# Only after the outstanding checks:
# dotnet run --project .\src\Roblox.Trends.Worker\Roblox.Trends.Worker.csproj -c Release --no-launch-profile
```

Явный seed вместо каталога: задать `Worker__DiscoveryOnce__RecommendationSeedUniverseId=994732206`, обнулить `RecommendationGraphSeedsFromCatalog`. Если оба источника заданы, seed сохраняется первым; общая квота — два. При пустом каталоге без явного seed запуск завершается ошибкой до HTTP. Глубина `0` означает только корни, `1` — корни и рекомендованные ими игры, `2` — ещё один уровень. Глубина не гарантирует, что каждый уровень будет пройден до исчерпания страниц.

После ручной сессии убрать новые переменные, иначе они сохранятся в текущем терминале:

```powershell
Remove-Item Env:Worker__DiscoveryOnce__EnableRecommendationGraph,Env:Worker__DiscoveryOnce__RecommendationGraphSeedsFromCatalog,Env:Worker__DiscoveryOnce__RecommendationGraphDepth,Env:Worker__DiscoveryOnce__RecommendationGraphMaxPages -ErrorAction SilentlyContinue
```

## Границы и оставшаяся работа

- Весь task58 Search/Recommendations/Developer-HTTP код до сих пор **не проверен в компиляторе**. Нельзя считать этот архив рабочим release.
- Нужны sandbox/local PostgreSQL smoke, C# тесты, проверка сроков lease и устойчивости при бюджете/429, оценка качества данных и сравнение с retained catalog.
- Систематическое извлечение рыночных метрик чужих игр требует отдельной проверки применимых правил Roblox. Сам факт HTTP 200 и наличия токенов не является разрешением.
- Штатные Collection/Scheduler/Charts, миграции и модули YouTube/TikTok не менялись. Бесконечный BFS, обход второй страницы Recommendations, фоновое расписание и повторные попытки не добавлены.

**Зависимости:** [Task 58](Tasks/TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md), [Developer Queue](TASK58_DEVELOPER_QUEUE_README.md), [Task 31](Tasks/TASK_31_DISCOVERY_RECOMMENDATIONS.md), [общая политика задач](.agents/references/TASK_RULES.md).
