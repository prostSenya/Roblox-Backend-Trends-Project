# Task 34 — первый read-only HTTP срез, 2026-10-20

**Текущий результат: частично реализовано; это не полная приёмка Task 34.** Основа — Task 35 Source.zip; в рабочем архиве **нет backend исходников, OpenAPI схем, реального Contracts NuGet и fixtures ответов**. Это не компенсируется вручную придуманными DTO/маршрутами.

## Подтверждённый маршрут и сценарий

| Операция | Метод / маршрут | Основание | Результат UI | Не означает |
| --- | --- | --- | --- | --- |
| HTTP readiness | GET `/health/ready` | Контракт упомянут в клиентском ТЗ 33 (lifecycle) | `Ready/NotReady/AuthenticationRequired/MissingEndpoint/Offline/TimedOut/UnexpectedResponse`; HTTP код, UTC и ограниченный correlation ID | Авторизация, совместимость API/schema, наличие игр или работа workers |
| Retained catalog | **Не определён в предоставленном source** | backend Task 32/34/59 | Не вызывается; таблица пуста | Число игр равно 0 |
| Game details/history | **Не определён** | backend Task 18/19/34/55 | Не вызывается | Игры/замеры отсутствуют |
| Version/capabilities | **Не определён** | backend Task 34 | Не вызывается; никакие мутации не разрешены | `/api/v1` само по себе совместимо |
| Jobs/monitoring/alerts | **Не определён** | backend Task 34/50–57 | Не вызывается | Workers работают либо не работают |

## Реализованные границы

- `IBackendProbe` проверяет единственный документированный путь при `Shown` и вручную с Overview/Settings/Sources. Каждый запрос отдельный, старый `CancellationTokenSource` отменяется, поздний ответ игнорируется по `revision`, закрытие отменяет запрос.
- `IBackendReadClient.GetAsync<T>` — generic read-only транспорт для **будущих DTO, поставляемых backend**. Использует `HttpClientFactory`, timeout/`CancellationToken`, 4 МиБ максимум на JSON ответ, безопасную десериализацию, `200/204/401/403/404/410/5xx`, не повторяет запрос автоматически. Разрешает только относительные `api/v1/...`, не принимает внешний origin. Пока потребителей с серверными DTO нет.
- `BackendProblemReader`: принимает только `application/problem+json` или `application/json`, не более 4 КиБ, выводит только ограниченный `title`, correlation ID очищается/ограничен длиной. Тела ошибок в логи не пишутся.
- Именованный HTTP handler отключает auto redirects (потенциальная утечка origin); loopback HTTP / remote HTTPS правило из Task 61 сохранено; auth/cookies/tokens не передаются.
- `BackendDiagnosticsScreen` различает частичную HTTP-готовность и проверенный контракт. Каталог/цифры, scheduler и `Start collection` намеренно выключены до серверной интеграции.

## Проверки

**Среда изменения — Linux, .NET 10 SDK/Windows Desktop Runtime здесь отсутствуют**: `dotnet restore`, компиляция WinForms и GUI smoke **не выполнялись**, результат не выдаётся за проверенную сборку.

На Windows из корня:

```powershell
.\Build.cmd
dotnet run --project tests/Roblox.Trends.Desktop.ContractTests --configuration Release
.\Run.cmd
```

Test runner без дополнительных NuGet test-пакетов проверяет 8 сценариев: ready/status, 503 ProblemDetails/correlation, 401/404, connection failure, JSON success/no retry, 410/204, oversized/cross-origin и отмену запроса. Проверяется на fake `HttpMessageHandler`, не на живом backend.

При работающем локальном API зайти в **Настройки → Проверить API**: `Ready`/HTTP 200 не должен переводить каталог в "загружено", а collection в "здоров". При выключенном API должен появиться `Offline` или `TimedOut`; при 404/401/503 — различимые состояния. Вручную проверить закрытие окна во время запроса, повторную проверку и отсутствие ошибок STA.

## Блокеры и точка продолжения

1. Приложить актуальный **backend** (отдельным source-only ZIP) или принятый OpenAPI и NuGet `Contracts`, зафиксировать версии/server schema, добавить matrix route/method/query/DTO/fixtures.
2. Проверить actual `/health/ready`, не считать его принятым только на основании клиентского документа. Добавить handshake по подтверждённому endpoint; без подтверждения capabilities все writes остаются выключенными.
3. Подключить один **bounded server-paged catalog** read (Task 32/59) к виртуальной таблице Task 36, проставить loading/empty/partial/expired, получить и проверить server filters/sorts; запретить клиентскую материализацию всего каталога.
4. Добавить тесты auth, profile switch, stale responses по catalog filters/game ID, version mismatch и production Windows smoke. Session IPC/secure credentials — backend 34/38 gate.


**Update (2026-10-20):** Backend-контракты получены и добавлен live catalog slice. Актуальная матрица: [TASK34_LIVE_BACKEND_CATALOG.md](TASK34_LIVE_BACKEND_CATALOG.md). Исходная матрица ниже историческая.
