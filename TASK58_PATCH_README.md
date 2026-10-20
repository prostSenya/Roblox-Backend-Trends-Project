# Task 58 — ограниченный Source Adapter (20.10.2026)

Эта версия основана на `sc_sources_only(1).zip` + Task 58 PowerShell 5.1 fix. Патч накладывается **поверх актуального корня репозитория** `E:\Git\Roblox-Backend-Trends-Project`. Он затрагивает только два C# production файла парсинга/планирования, один offline test файл, документы и этот README.

## Что изменилось

- Search: `searchResults`/`Game`/`universeId`, `rootPlaceId` (с fallback на старый `placeId`), дедуп внутри страницы, новые поисковые страницы по `nextPageToken` до максимума staged plan.
- Search/Recommendations: `PreviousPageFingerprint` — SHA256 сортированных UniverseId предыдущей страницы. Если следующая страница содержит тот же набор даже при новом cursor, она возвращает `partial` с `repeated_search_page` или `repeated_recommendation_page`; продолжения не ставятся.
- Recommendations: при создании **нового** staged plan `maximumPagesPerNode` обязан быть равен 1 (в присланном live-тесте page 2 полностью повторила page 1). Уже сохранённые multi-page work items могут быть разобраны и остановлены при повторе.
- Никакого фонового Search/Recommendations worker, периодических запросов, миграций, правок PostgreSQL или изменений существующего Charts pipeline.

## Проверка на Windows (.NET 10)

Из корня проекта в обычном PowerShell:

```powershell
dotnet test .\tests\Roblox.Trends.Tests\Roblox.Trends.Tests.csproj -c Release --filter "FullyQualifiedName~RobloxDiscoveryCandidateAdaptersTests" --nologo
```

При необходимости полный unit test:

```powershell
dotnet test .\tests\Roblox.Trends.Tests\Roblox.Trends.Tests.csproj -c Release --nologo
```

**Не запускать** unattended API Search/Recommendations до отдельной проверки правил использования, лимитов, identity metadata и сравнительного анализа уникальности с сохранённым каталогом. Live test summaries от 20.10.2026 — evidence одного окружения, но не гарантия разрешённого массового crawl. Контракт live JSON окончательно не подтверждён, потому что raw JSON не сохранялся в присланных summary.

Сборка/.NET тесты в среде генерации патча не выполнялись: установленного `dotnet` там нет. Выполнены проверки согласованности файлов и архивов.
