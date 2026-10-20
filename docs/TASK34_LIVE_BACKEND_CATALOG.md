# Task 34/36 — проверенный backend catalog contract subset

**Срез:** 2026-10-20, источник — пользовательский `RobloxTrends_Backend_SourceOnly.zip` (505 files). В этом срезе изменён только отдельный проект WinForms; API/DB/workers не менялись.

## Рабочие маршруты (из реального backend source)

| Method/route | DTO | Реализация клиента | Ограничения |
|---|---|---|---|
| `GET /health/ready` | readiness probe | да, Task34 ранее | не означает compatibility/worker ready |
| `GET /api/v1/roblox/discovery/candidates/search` | `DiscoveryBrowsePage` | да, Task34/36 | page 1..10000, pageSize 1..100, source/qualification/sort whitelist; SQL фильтрует до offset |
| `GET /api/v1/games/{universeId}` | `GameDetailsDto` | да, read-only | охват *аналитического* каталога, `404` для Discovery-only допустим |
| `GET /api/v1/roblox/discovery/candidates/{universeId}/origins` | anonymous envelope of `DiscoveryOrigin` | да, 25 origins | evidence не полная lifetime-история; возвращённая коллекция ограничена |
| `GET /api/v1/roblox/growth/games/{universeId}` | `GameGrowthReport` | **ещё нет UI** | отдельная история ростовой политики; нельзя считать UI-рост самостоятельно |
| `GET /api/v1/roblox/growth/games/{universeId}/history?metric=ccu\|visits` | `GrowthHistoryPage` | **ещё нет UI** | bounded cursor 1..100, на backend есть |
| `GET /api/v1/sources` | `SourceCapabilityDto[]` | transport готов, UI не подключён | не равен version/capabilities handshake |

## Контрактная дисциплина

`src/Roblox.Trends.ServerContracts` включает 53 оригинальных `Roblox.Trends.Contracts/*.cs` и два неизменённых серверных файла `IDiscoveryCatalogBrowser.cs` / `DiscoveryOrigin.cs`. Их содержимое **копируется byte-for-byte**; `SOURCE_MANIFEST.json` хранит SHA-256 на каждый файл. Воспроизвести с соседним checkout backend:

```powershell
.\tools\Sync-BackendContracts.ps1
```

Это **временный зафиксированный source snapshot**, а не NuGet release или handshake. Перед обновлением backend обязательно сравнить файлы, запустить contract tests и проверить совместимость. После появления официально версионированного NuGet контракты следует заменить на package reference, убрать snapshot. `DiscoveryOriginsResponse` — только client-envelope для анонимного JSON-объекта серверного маршрута, а не новая копия серверного DTO.

## Фильтры и достоверность

- По умолчанию все источники + `minCcu=50` + `qualification=rising` + `sortBy=ccu_growth`. Это **поиск по свежим квалифицированным играм**; может честно вернуть ноль. «Сбросить» выбирает `all`/0/`last_seen` для широкого каталога.
- Окно CCU growth сравнивается сервером с ближайшей базой примерно за 24 часа; `null` — нет сопоставимого измерения. Поле `VisitsPerDay` — скорость посещений, **не суммарные Visits**; отсутствие наблюдения отображается «—».
- `Genre` — жанровый контекст из retained evidence, не подтверждённая классификация игры.
- Серверный endpoint допускает `source=all|roblox_charts|roblox_search|roblox_recommendations`, а SQL слой также знает `roblox_developer`: **backend gap** между validator и storage; UI пока не предлагает недопустимое значение.
- Не пытаться получать 10 000 игр через 400 последовательных страниц ради локальной сортировки; только текущая страница по фильтру backend.

## Состояния и границы

- `loading`, `empty`, `offline`, `timeout`, `HTTP 404/503`, incompatible JSON отображаются раздельно; backend errors и correlation ID включены в диагностику. `CancellationToken` + revision защищают от старых ответов после смены страницы, фильтра, игры и раздела.
- Локальная авторизация/session IPC, удалённый HTTPS профиль с токенами, version handshake, mutations/job controls, графики и реальные source capabilities **не выполнены**, Task 34 и Task 36 **частичные**.
- Для настоящего endpoint smoke нужен включённый local backend с PostgreSQL и retained evidence. В Linux текущего runtime нет `dotnet`/WinForms — сборка и запущенный end-to-end здесь не проверялись.

## Windows smoke

1. Из корня клиента: `Build.cmd`.
2. `dotnet run --project tests/Roblox.Trends.Desktop.ContractTests --configuration Release` (11 HTTP/DTO сценариев).
3. С запущенным local backend проверить `/health/ready`, затем `Run.cmd` и каталог. По умолчанию комбинация `rising + min 50` может быть пуста: нажать «Сбросить», убедиться, что появились реальные Universe ID и страничный total.
4. Нажать «Вперёд», «Назад», сменить Search/Qualification/Sort и убедиться, что сервер вернул другую страницу. Включить offline, проверить явное состояние и восстановление по «Обновить каталог».
5. Дважды нажать игру, проверить живые Origins; отсутствие legacy `/api/v1/games/{id}` должно отобразиться без ложного «игра не существует». Вернуться с прежними фильтрами.
6. В Rider протестировать сборку с warnings-as-errors; отдельно проверить DPI/compact layout, частый Enter/смену фильтров, закрытие окна во время запроса.
