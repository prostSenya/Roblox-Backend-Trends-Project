# Как работает Roblox Trends backend

Инструкция по текущему коду на 20 октября 2026 года. Итоговые проверки аудита: 1058/1058 backend-тестов, 14/14 client contract scenarios и реальный process crash/reclaim smoke; [результаты и границы](../reports/2026-10-20-final-verification.md). Продукт реализован частично: наличие API и успешно выполненного задания не означает готовность всех аналитических рейтингов. Открытые исходные требования перечислены в [roadmap](ROADMAP.md), результаты исследования — в [аудите API](../reports/2026-10-20-audit-api.md).

## Назначение и поток данных

Backend помогает исследовать публичные Roblox-игры, их наблюдаемый рост, механики, темы и связанные внешние сигналы. Universe ID — основной ID игры; Place ID используется как дополнительный идентификатор/ссылка. Visits — счётчик посещений, а не уникальные игроки. CCU — одновременное число игроков в момент измерения. Программа не получает из них достоверные DAU, retention или доход.

Работа состоит из отдельных операций:

1. Discovery находит кандидатов и сохраняет происхождение находки. Наличие в Charts, Search или Recommendations само по себе не является измерением CCU/Visits.
2. Collection worker получает текущие метаданные и публичные метрики. Backend проверяет входные факты, сохраняет UTC-время, единицы, качество, источник и provenance в PostgreSQL.
3. Исследователь предлагает и подтверждает классификации и связи видео с игрой. Только принятые актуальные метки участвуют в каталоге и анализе.
4. Analysis worker читает сохранённые данные выбранного периода и создаёт неизменяемый snapshot с объяснениями и версией алгоритма.
5. REST API отдаёт каталог, историю, результаты и статусы. Redis может ускорять чтение snapshots; PostgreSQL остаётся источником истины.
6. Export worker по отдельному заданию формирует CSV/JSON из snapshot и отправляет файл в Google Drive.
7. Cleanup worker удаляет просроченные записи. API скрывает их уже по сроку, даже если физическая очистка ещё не прошла.

HTTP-клиент, desktop-приложение и исследовательские интерфейсы работают через API. Простое открытие карточки не запускает новый запрос к Roblox или аналитический расчёт.

## Запуск из исходников

Нужны .NET 10 SDK, PostgreSQL и применённая схема из репозитория. SDK выбирается через [global.json](../global.json). Настройки подключения и ключи задаются вне Git. Все процессы должны использовать одну и ту же прикладную базу.

Пример переменных для PowerShell; замените значения своими. Эти значения должны присутствовать в каждом терминале, где запускается нужный процесс:

```powershell
$env:ConnectionStrings__Trends = 'Host=127.0.0.1;Port=5432;Database=roblox_trends;Username=trends;Password=YOUR_LOCAL_PASSWORD'
$env:RobloxTrends__LocalDesktop = 'true'
```

Миграции — отдельная управляемая операция перед запуском новой версии. API и worker автоматически не исправляют схему. [deploy.sql](../src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql) содержит версионированные миграции; применяйте его к выбранной базе после проверки SQL и резервной копии нужных данных. Например, установленным `psql`:

```powershell
psql -h 127.0.0.1 -p 5432 -U trends -d roblox_trends -v ON_ERROR_STOP=1 -f src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql
```

[Apply-LocalMigrations.ps1](../scripts/Apply-LocalMigrations.ps1) — альтернативный инструмент именно для portable dev-конфигурации `%LOCALAPPDATA%\RobloxTrends\dev-state.json`; он не выбирает произвольную базу из переменной окружения. [Start-Postgres.ps1](../scripts/Start-Postgres.ps1) управляет уже настроенным portable PostgreSQL, а не устанавливает PostgreSQL заново.

В корне репозитория выполните команды в отдельных терминалах:

```powershell
./scripts/Start-Local.ps1 -Role api
./scripts/Start-Local.ps1 -Role collection -SourceId roblox
./scripts/Start-Local.ps1 -Role analysis
./scripts/Start-Local.ps1 -Role scheduler
./scripts/Start-Local.ps1 -Role cleanup
```

Каждая строка запускает долгоживущий процесс. `-NoBuild` подходит, когда соответствующие binaries уже собраны в текущей конфигурации. API запускается на `http://127.0.0.1:5167` в Development; `RobloxTrends__LocalDesktop=true` также включает локальные monitoring endpoints. Для внешнего размещения нужна отдельно определённая граница доступа: основной API сейчас не имеет общей пользовательской authentication/authorization системы. HSTS/HTTPS не определяют, кто вправе запускать jobs или подтверждать классификации.

Проверка старта:

```powershell
$base = 'http://127.0.0.1:5167'
Invoke-RestMethod "$base/health/live"
Invoke-RestMethod "$base/health/ready"
Invoke-RestMethod "$base/api/v1/sources"
```

`live=healthy` подтверждает работу API-процесса. `ready=ready` означает доступность PostgreSQL и отсутствие неприменённых миграций. Это не проверка жизни collection/analysis/export workers и не проверка доступа к внешним провайдерам. Development OpenAPI доступен по `/openapi/v1.json`; на обычном Production host он не публикуется.

Текущий Windows release можно собрать [Build-Release.cmd](../Build-Release.cmd). Он публикует API/worker и копирует Go launcher в `artifacts/RobloxTrends-win-x64`. Launcher запускает API, затем Roblox collection, scheduler и cleanup; analysis, YouTube collection и export нужно запускать отдельно. Он включает общий Roblox budget и candidate monitoring по умолчанию, сохраняя явное выключение в окружении. Детали подключения и migration path — в [RELEASE_README](../RELEASE_README.md). Новый [Run.cmd](../Run.cmd) относится к отдельному desktop-проекту; он не является заменой ручному запуску всех backend-ролей.

## Какие процессы выполняют задания

| Роль `Worker:Role` | Работа |
| --- | --- |
| `collection`, `Worker:SourceId=roblox` | Явные Roblox collections и legacy/genre Charts jobs. |
| `collection`, `Worker:SourceId=youtube` | YouTube discovery/collection jobs при настроенном API key. |
| `analysis` | Расчёт и сохранение immutable snapshots. |
| `export` | Google Drive export jobs. |
| `scheduler` | Tick каждые пять минут: Charts scheduling, каталожное обслуживание и разрешённый candidate monitoring. |
| `cleanup` | Удаление expired rows ограниченными порциями. |
| `discovery_once` | Явно включаемый ограниченный Search/Recommendations/Developer проход; после прохода завершается. |
| `lifecycle_once` | Явно включаемая однократная запись дневных lifecycle captures. |
| `alerts_once` | Явно включаемая однократная оценка monitoring incidents. |
| `supervisor` | Дополнительный opt-in надзор за указанными дочерними worker-процессами. |

Точные допустимые значения и opt-in проверки находятся в [WorkerSettings](../src/Roblox.Trends.Worker/WorkerSettings.cs). `Start-Local.ps1` поддерживает первые шесть основных ролей. Остальные запускаются напрямую через worker project с соответствующей конфигурацией. Для `discovery_once` обязательны `Roblox__Discovery__EnableOneShot=true` и `Roblox__SharedBudget__Enabled=true`; также нужно выбрать входы прохода. Search/Recommendations/Developer не добавляются scheduler автоматически. Их доступность и разрешение использования не следуют из наличия адаптера.

Один обычный job worker выполняет одно задание за раз, опрашивает очередь раз в две секунды, получает lease на две минуты и продлевает его каждые 30 секунд. После завершения процесса незавершённое задание допускает восстановление по истёкшему lease; количество попыток ограничено. Старый владелец не может завершить задание с уже заменённым lease token. После принятого HTTP `202` закрытие клиентского окна не отменяет durable job.

Временные ошибки получают backoff и переданный провайдером `Retry-After`; более длинный cooldown не должен сокращаться до обычной задержки. Если deadline превышает поддерживаемый очередью однодневный retry budget, задание завершается диагностикой `source_retry_after_exceeds_job_budget`. `failed` следует исследовать по errorCode, а не бесконечно пересоздавать задания.

Для общего автоматического режима провайдера запреты дольше суток и ошибки координации квот ещё требуют отдельной приёмки по [roadmap](ROADMAP.md). Успешная локальная проверка одного задания не подтверждает неограниченный поток запросов от нескольких workers.

## Как получить первые факты

Ручной сбор Roblox принимает положительный Universe ID. Пример ставит задание, а затем читает его состояние:

```powershell
$id = 994732206
$accepted = Invoke-RestMethod -Method Post "$base/api/v1/games/$id/collections"
Invoke-RestMethod "$base/api/v1/collection/jobs/$($accepted.jobId)"
Invoke-RestMethod "$base/api/v1/games/$id"
```

Дождитесь `completed` перед оценкой новых фактов; при отсутствии collection worker job останется `queued`. Состояния основной очереди: `queued`, `running`, `completed`, `failed`. Повторяемая ошибка может вернуть job в `queued` с diagnostic code. Одна новая collection даёт текущие точки, но не создаёт историю за прошедшую неделю.

Список `/api/v1/games?page=1&pageSize=25` поддерживает `search`, `mechanic`, `theme`. Page size — 1..100; строковые фильтры — до 200 символов. `CcuNow` содержит только подходящее global observed Roblox instant measurement не старше 15 минут, без future timestamps и конфликтующих значений в последнем timestamp. `null` здесь не означает нулевую аудиторию. Исторические факты с временем доступны отдельно в `observationsSummary` и growth/history API.

### Discovery и автоматический мониторинг

`POST /api/v1/roblox/discovery/jobs` ставит legacy discovery по двум Charts; `/jobs/genres` — по каталогу жанровых подборок. Результаты доступны через `/api/v1/roblox/discovery/jobs/{jobId}`, `/runs`, `/runs/{runId}` и `/runs/{runId}/games`. `/api/v1/roblox/discovery/catalog` описывает поддерживаемые подборки.

Retained-каталог кандидатов: `/api/v1/roblox/discovery/candidates`, `/candidates/search`, `/candidates/{universeId}/origins`, `/candidates/counts`. Он объединяет сохранённые находки и provenance. Поиск по этому каталогу не выполняет новый live Roblox Search. Кандидат может ещё не иметь метаданных, измерений, квалификации или истории.

Scheduler раз в сутки ставит Charts discovery, а для tracked legacy Charts игр — измерения по шестичасовым UTC-слотам; это не гарантия исполнения точно на границе слота. Текущий предел Charts tracking — 1000 игр. Отсутствие игры в ограниченной выдаче не доказывает её реальное исчезновение: 14-дневный follow-up обозначается как непроверенное отсутствие, а не автоматическое подтверждение выхода из тренда.

Candidate monitoring — отдельная экспериментальная политика: `active` и `probe` обычно проверяются раз в шесть часов, `reserve` — раз в сутки. За scheduler tick рассматривается не более 32 кандидатов и создаётся не более восьми новых candidate jobs. Для его включения вручную нужны обе переменные:

```powershell
$env:Roblox__SharedBudget__Enabled = 'true'
$env:Worker__EnableCatalogMonitoring = 'true'
```

Общий budget координирует Roblox HTTP между процессами через PostgreSQL. Настройки по умолчанию — 24 запроса в минуту и минимум 2500 мс между выдачами разрешений; это внутренние консервативные ограничения, а не утверждённая квота провайдера. `shared_rate_limited` означает отложенную попытку, `shared_budget_unavailable` — невозможность безопасно получить разрешение.

GET `/api/v1/monitoring/scheduler/control` возвращает четыре switches и revision. PUT того же маршрута меняет только будущую постановку jobs; уже принятые и работающие jobs продолжаются. Запись требует серверного `SchedulerControl__WriteToken` длиной минимум 24 символа и заголовка `X-Roblox-Trends-Control-Token`. Передавайте полный объект с полями `chartsDiscoveryEnabled`, `chartsMeasurementsEnabled`, `candidateMonitoringEnabled`, `catalogMaintenanceEnabled`, `expectedRevision`; revision берётся из GET. Неверный token даёт 403, ненастроенный — 503, устаревшая revision — 409. Candidate switch не отменяет обязательный opt-in флаг worker.

### YouTube и ручные источники

Для YouTube настройте `Sources__YouTube__ApiKey` на backend и запустите `Start-Local.ps1 -Role collection -SourceId youtube`. POST `/api/v1/sources/youtube/collections` принимает либо `externalEntityIds` (Video IDs), либо `query`; вместе их задавать нельзя. `limit` — 1..100, query — до 256 символов. Пример тела:

```json
{"externalEntityIds":[],"query":"Roblox tycoon","limit":10}
```

Статус: `/api/v1/sources/collection/jobs/{jobId}`. Сохранённые объекты: `/api/v1/content?sourceId=youtube`; наблюдения: `/api/v1/sources/youtube/observations`. Метрики являются текущими global counters, а не полной историей платформы.

TikTok, Wordstat и автоматический Google Trends сейчас имеют `manual` capability. Это честное обозначение отсутствующего настроенного автоматического канала; backend не обходит доступ и не создаёт числовые заглушки. Для Google Trends существует отдельный ручной CSV import, а не автоматический crawler. Универсального ручного импорта всех источников здесь нет.

## Метки, связи и Google Trends import

Классификация работает в состояниях `suggested`, `accepted`, `rejected`. POST `/api/v1/classifications/suggestions` генерирует предложения по явно заданным phrase rules и выбранным сохранённым объектам; `/classifications/proposals` сохраняет ручное предложение. GET `/classifications/suggestions` позволяет изучить evidence, затем POST `/classifications/{id}/review` принимает `decision`, `expectedStatus`, `reviewer`, `note`.

Связь YouTube video → game требует подтверждённой классификации `game_link`; совпадение текста само по себе не доказывает связь. Новые предложения не влияют на рейтинг до принятия. Изменение исходной metadata может сделать evidence устаревшим и исключить метку из текущего чтения. Старый готовый snapshot при исправлении классификации не переписывается. Имя `reviewer` — введённая исследователем строка, не аутентифицированная подпись. Репрезентативная ручная проверка качества классификации остаётся отдельным критерием приёмки.

Google Trends CSV загружается через `POST /api/v1/search-imports/google-trends` или [Import-GoogleTrends.ps1](../scripts/Import-GoogleTrends.ps1). Нужны стабильный непустой `ImportId`, UTC диапазон 30..45 дней, исходный URL, время экспорта, автор, явный признак неполного последнего bucket и mapping колонок к Universe IDs. Поддерживаемый контекст: UTC, `web`, category 0; колонки должны принадлежать одному comparison export. Mapping содержит `columnIndex` (1 — первая data column после даты), точный `header`, `universeId`, `queryKind` (`search_term`/`topic`) и `query`.

CSV ограничен 64 KiB, HTTP request — 512 KiB; до восьми series и 360 daily points. Повтор того же `ImportId` с тем же содержимым возвращает прежний batch, изменение содержимого с этим ID — конфликт. Для коррекции создайте новый import. В анализе выбирается один конкретный `googleTrendsImportId`; соседние выгрузки автоматически не склеиваются. Индексы разных comparison exports не считаются общей абсолютной шкалой. Список и детали: `GET /api/v1/search-imports` и `/{id}`.

## Аналитический snapshot

API не запускает collection автоматически перед анализом. Сначала получите и накопите подходящие факты, при необходимости подтвердите labels/video links и импортируйте Google Trends. Затем создайте job:

```powershell
$request = @{
    periodPreset = '7d'
    sourceIds = @('roblox')
    regions = @()
    languages = @()
    filters = @{ universeIds = @($id); mechanic = $null; theme = $null }
    priority = 'normal'
} | ConvertTo-Json -Depth 6
$analysis = Invoke-RestMethod -Method Post "$base/api/v1/analysis/jobs" -ContentType 'application/json' -Body $request
$status = Invoke-RestMethod "$base/api/v1/analysis/jobs/$($analysis.jobId)"
```

Когда status станет `completed`, используйте возвращённый `snapshotId`:

```powershell
$snapshot = Invoke-RestMethod "$base/api/v1/snapshots/$($status.snapshotId)"
```

Допустимы `periodPreset=7d|14d|30d`, `priority=low|normal|high`, известные source IDs, до 100 выбранных Universe IDs. Пустой массив Universe IDs выбирает подходящий сохранённый корпус, пока он укладывается в capacity. Непустые regions/languages фильтруют факты, но не превращают global Roblox/YouTube измерения в региональные: при отсутствии подходящего scope значение останется неизвестным. Для Google Trends добавьте `google_trends` в sourceIds и `googleTrendsImportId` в request.

Snapshot хранит входной период, algorithm version, рассчитанные поля и `explanation`: нормализованные компоненты, missing components, limitations, temporal evidence, provenance, классификации и search policy. Чтение существующего snapshot воспроизводит сохранённый результат. Новый job может увидеть другие факты или время и дать другой результат.

Текущий алгоритм `v6-external-interest` нормализует каждую сравнимую шкалу отдельно в 0..1. Сырые Visits, CCU, views и search indices напрямую не складываются. Одна игра или одинаковые значения всех игр не образуют достаточную сравнительную выборку; нормализованный компонент может остаться null. Вес отсутствующей компоненты не перераспределяется: неполный score остаётся null.

Popularity использует CCU, недельную Visits velocity, YouTube activity, search interest и breadth каналов. Growth использует недельную Visits delta, изменение недельной скорости, new content, изменение creator breadth и search delta. YouTube считается по выбранным сохранённым видео с принятыми game links; это исследуемая выборка, а не все ролики об игре. Разные channel IDs не доказывают независимых авторов. External interest комбинирует нормализованные YouTube activity и search interest с весами 0.5/0.5, если обе известны.

**Полный Opportunity Score ещё не получается:** входы competition, freshness и числовой confidence не определены и остаются null. **Phase всегда `insufficient_history`, confidence всегда `low`** в основном snapshot builder: политики их полноценного расчёта ещё отсутствуют. Это текущие консервативные константы, а не доказанный вывод о конкретной игре. Основные `/games`, `/mechanics`, `/themes` также не подставляют snapshot scores: score-поля и VisitsDelta7d в каталоге остаются null; mechanics/themes показывают accepted-label counts. Дополнительные research endpoints не устраняют этот исходный пробел автоматически.

## Почему snapshot и monitoring дают разные значения

| Контур | Политика времени | Как читать |
| --- | --- | --- |
| Snapshot и `CcuNow` основного каталога | Текущая точка не старше 15 минут; snapshot ищет baseline Visits около current−7d с допуском ±15 минут; для acceleration нужна предыдущая неделя около current−14d. | Строгая текущая сравнительная аналитика. Фактические timestamps/длительность сохраняются, интерполяции нет. |
| Monitoring growth | Collection по шестичасовым слотам; latest допускается до 8 часов, baseline tolerance — ±3 часа, проверяются coverage и разрывы; окна 1/3/7 суток. | Динамика дискретных измерений, policy `roblox-growth-observation-v1-draft`. |

После обычного шестичасового collection значение `CcuNow` уже через 15 минут может стать null, пока monitoring growth продолжает показывать сохранённую динамику. Это различие действующих политик; scheduler не поддерживает автоматически 15-минутную свежесть snapshot. Не следует объявлять сбой сбора только из-за null в snapshot или без анализа policy/version и observed time.

Growth API: `/api/v1/roblox/growth/games/{universeId}`, `/{universeId}/history?metric=ccu|visits`, `/rankings?metric=ccu|visits&days=1|3|7`. History отдаёт cursor в виде пары timestamp/ID, ranking использует собственные допустимые sort keys. Это рейтинги наблюдаемой динамики, не исходные cross-source Popularity/Growth/Opportunity scores.

Дополнительные read APIs: `/api/v1/roblox/label-trends`, `/early-signals`, `/trend-lifecycle`, `/opportunities`, `/mechanic-theme-combinations`, `/trend-discovery-feed`. Они используют retained facts и отдельно версионированные экспериментальные правила. Lifecycle требует реально накопленных дневных captures; отсутствие capture не превращается в восстановленную историю. Проверяйте limitations, sample counts, capacity/status и policyVersion в ответе.

## Экспорт и Redis

Для export нужны живой snapshot, `GoogleDrive__AccessToken` на сервере и работающий worker `export`. `GoogleDrive__FolderId` задаётся при необходимости. Токен должен иметь подходящий доступ; автоматический OAuth flow/refresh здесь не реализован. Начальный выбранный scope — `drive.file`.

```powershell
./scripts/Start-Local.ps1 -Role export
```

В другом терминале:

```powershell
$export = Invoke-RestMethod -Method Post "$base/api/v1/reports/$($status.snapshotId)/exports/google-drive?format=csv"
Invoke-RestMethod "$base/api/v1/exports/$($export.jobId)"
```

`reportId` сейчас равен `snapshotId`; поддерживаются `json` и `csv`. В ответе completed job возвращается `fileUrl`, при неуспехе — безопасный errorCode/errorMessage. Без credentials создание возвращает 503, expired snapshot — 404. CSV экранирует текстовые формулы, сохраняет invariant numbers и evidence; максимальный файл — 4 MiB. Внутри одного export job checkpoint сохраняет Drive file ID, чтобы retry после неизвестного исхода upload не создавал ещё один файл. Новый POST экспортирует новым job и может создать отдельный файл.

Чтобы включить Redis snapshot cache в API, задайте `ConnectionStrings__Redis`, например `127.0.0.1:6379`. Runtime умеет работать без него. Cache содержит immutable snapshot, TTL — максимум 30 секунд и не дольше фактического срока строки; payload — до 1 MiB. Перед cache hit PostgreSQL подтверждает видимость snapshot. Потеря Redis ведёт к ограниченному DB fallback, но PostgreSQL outage не скрывается старым cache payload.

## Retention, диагностика и ограничения

Прикладные факты живут максимум 45 суток от первого сохранения; обычный update не продлевает срок. Snapshot может исчезнуть раньше, потому что его срок ограничен самым ранним expiry входных строк. На точной границе expiry запись уже скрыта. Поэтому старый job/result URL может вернуть 404, а не сохраняться бесконечно. Удаление уже экспортированных Drive-файлов и backups этой политикой автоматически не выполняется; отдельная внешняя политика не утверждена. Граница бессрочных операционных singleton state отмечена в roadmap.

Cleanup работает порциями по 500 строк на таблицу, до 100 проходов за цикл; при возможном остатке повторяет цикл через секунду, иначе — примерно через минуту. Он выполняет удаление в своей настроенной базе, поэтому подключение cleanup должно быть тем же прикладным подключением, что API и workers. Остановка cleanup прекращает физическое удаление, но не снимает API expiry filters.

В локальном режиме доступны `/api/v1/monitoring/runtime`, `/jobs`, `/jobs/summary`, `/events`, `/alerts`, `/measurements/freshness`, `/catalog/coverage`, `/games` и `/games/{universeId}/growth-card`. Charts/candidate status также доступны через `/api/v1/monitoring/charts/status` и `/candidates/status`. Просроченный cursor может вернуть 410: удалите cursor и начните чтение заново. Heartbeat, queued job, completed collection и свежесть конкретной метрики — разные виды evidence. Пропущенный heartbeat сам по себе не доказывает смерть процесса; scheduler next_due не является подтверждённым measurement deadline.

| Ответ или значение | Практическое значение |
| --- | --- |
| `null` | Нет подходящего измерения, baseline, сравнимой выборки или определённой формулы. Посмотрите explanation/limitations; это не автоматически ноль. |
| `manual` / `unavailable` source | Нужен разрешённый ручной вход либо настройка доступа; числовая заглушка не создаётся. |
| `insufficient_history` / `low` в основном snapshot | Сейчас константные значения при отсутствии утверждённой phase/confidence политики. |
| `undetermined`, неполное growth window | Monitoring не имеет достаточных сопоставимых точек/coverage; это не доказанный спад или рост. |
| 400 | Неверные фильтры, IDs, формат или bounds. |
| 404 | Нет текущей retained записи, либо она истекла. |
| 409 | Конфликт import/review/revision; перечитайте актуальное состояние. |
| 413 | Слишком большой import body. |
| 503 | Недоступна требуемая возможность, БД, схема или credentials; смотрите ProblemDetails code. |

Основные пределы: analysis — 500 игр, 50 000 observations и 5000 classifications; превышение является ошибкой capacity, а не молчаливым усечением рейтинга. Game detail возвращает до 100 строк каждого раздела. Ростовой ranking ограничен pageSize 50, основной каталог — 100. Перед интерпретацией больших корпусов проверяйте scope, лимиты и количество rankable/unrankable rows.

Для локальной проверки есть [Test-Local.ps1](../scripts/Test-Local.ps1): `-UnitOnly` выполняет unit/fake suites без PostgreSQL integration; полный запуск требует test connection с правом создания disposable databases. [Configure-TestPostgres.ps1](../scripts/Configure-TestPostgres.ps1) настраивает такое подключение. Fixtures создают собственные `trends_test_*` базы; успешные fake-provider tests не доказывают live Roblox/YouTube/Redis/Drive работу. Актуальный итоговый прогон следует смотреть в отчёте финальной проверки текущего ТЗ.

В рамках этого аудита live Roblox/YouTube/Redis/Google Drive и внешнее production-развёртывание не подтверждались. Готовность выбранного локального сценария и полнота исходного продукта оцениваются отдельно; открытые аналитические политики и приёмка источников сохраняются в [ROADMAP](ROADMAP.md).
