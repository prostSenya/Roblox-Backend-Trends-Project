# Task 58 — opt-in Developer Discovery через существующую очередь (2026-10-20)

**Статус: код подготовлен, но НЕ собран и НЕ проверен в runtime.** По просьбе пользователя тесты и локальные live/DB проверки пропущены. Никакой production Scheduler/launcher не включает новый источник автоматически.

## Изменения

- Новый `roblox_developer` source в прежних `discovery_work_plans`, `discovery_work_items`, `jobs`, `discovery_origins` и retained-каталоге. **Без миграций**; стандартный `TrendWorker` и общая выборка `ClaimAsync(null)` не берут `discovery_developer` jobs. Получение только через `ClaimPlanAsync` для свежего одноразового плана.
- `CreatorDiscoveryPayload`/`DiscoverySourcePlanner.CreatorWork` создают отдельный корневой job для каждого **типизированного** автора из `IDiscoveryCreatorSeedSource`, с родительским `OriginKey` и примером `UniverseId`. Без вывода типа автора по имени или числу ID.
- `RobloxCreatorGamesLivePageClient` выполняет не более **двух** HTTPS GET на выбранного автора: первую страницу `/v2/users/{id}/games` либо `/v2/groups/{id}/gamesV2` (`limit=10`), и, если есть кандидаты, отдельный GET `/v1/games?universeIds=...` (максимум 10). Тело каждого ответа до 1 MiB, таймаут 20 секунд, без cookies, redirects и автоматических retries. Оба запроса проходят через существующий `RobloxSharedBudgetHandler`/PostgreSQL global budget.
- Перед записью `RobloxCreatorGamesIdentityVerifier` требует совпадения числового ID с `games metadata data[].id` и одновременно `creator.type` и `creator.id` с известным owner. Конфликты, пропуски или другой владелец не превращаются в `DiscoveryOrigin`. `RobloxCreatorGamesOriginProjector` выдаёт только подтверждённые `roblox_developer` записи.
- Результаты коммитятся через существующий `CompletePageAsync`: та же транзакция, дедупликация, lineage, сохранение в каталог и логирование пересечения. Режим не создаёт продолжений для второй страницы или рекомендаций; `partial` при необработанном cursor, превышении лимита и отказе identity verification.
- Backend browser допускает `source=roblox_developer` для выборки результатов.

## Включение (только после live-contract и policy review)

Новый режим по умолчанию **выключен**. Для отдельного ручного запуска требуются ВСЕ три условия:

1. `Worker__Role=discovery_once`, `Roblox__Discovery__EnableOneShot=true` и `Roblox__SharedBudget__Enabled=true` (прежние глобальные opt-in).
2. `Worker__DiscoveryOnce__EnableDeveloperSource=true` (**новый отдельный** opt-in).
3. `Worker__DiscoveryOnce__CreatorsFromCatalog=1` или `2`, чтобы выбрать до двух явно типизированных авторов из retained Search/Recommendations evidence.

Если нет авторов с подтверждённым `CreatorKind`, запросов не будет. Если указан только `CreatorsFromCatalog`, Search и Recommendations в этом запуске не запрашиваются — если их прежние env-переменные не остались установленными в терминале.

```powershell
# Образец ТОЛЬКО после проверки применимых условий Roblox и JSON-контрактов creator endpoints.
$env:Worker__Role = 'discovery_once'
$env:Roblox__Discovery__EnableOneShot = 'true'
$env:Roblox__SharedBudget__Enabled = 'true'
$env:Worker__DiscoveryOnce__EnableDeveloperSource = 'true'
$env:Worker__DiscoveryOnce__CreatorsFromCatalog = '1'
Remove-Item Env:Worker__DiscoveryOnce__SearchQuery,Env:Worker__DiscoveryOnce__SearchQueries,Env:Worker__DiscoveryOnce__GeneratedSearchQueries,Env:Worker__DiscoveryOnce__RecommendationSeedUniverseId -ErrorAction SilentlyContinue
# После проверок:
# dotnet run --project .\src\Roblox.Trends.Worker\Roblox.Trends.Worker.csproj -c Release --no-launch-profile
```

Новые переменные следует очистить после ручного запуска:

```powershell
Remove-Item Env:Worker__DiscoveryOnce__EnableDeveloperSource,Env:Worker__DiscoveryOnce__CreatorsFromCatalog -ErrorAction SilentlyContinue
```

## Незакрытые пункты

- Не получены пользовательские реальные `summary.json` для creator-games + metadata; наблюдение формы `data[].id`, owner и публичности игр осталось предварительным. Не включать ручной HTTP до анализа этих результатов и terms/scope.
- Нет .NET 10 SDK в среде подготовки; по просьбе пользователя **не запускались** сборка, xUnit, PostgreSQL интеграция, PowerShell и live HTTP. Код нельзя считать протестированным или production-ready.
- Нет автоматического scheduler, developer BFS, batch-сборов или многодневной статистики уникальности. Следующим этапом — live fixture contract acceptance, отдельный UX/status для ручных планов, затем строго ограниченный граф рекомендаций (при разрешённом использовании).
