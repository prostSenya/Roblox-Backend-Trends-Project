> **Task 27 (19.10.2026):** добавлена additive migration `20261019140000_DiscoveryRetainedCatalog` и её секция в `deploy.sql`. Перед запуском новых API/worker нужно применить обновлённый SQL к своей PostgreSQL (после резервной копии). Новые Charts runs индексируются в retained каталоге атомарно, scheduler постепенно индексирует ещё пригодные исторические runs; измерение CCU найденных игр отложено до 18/B. Проверки PostgreSQL: `scripts/Test-DiscoveryCatalog.ps1` на одноразовой БД. C#/PG/Windows-приёмка нового кода пока не подтверждена, см. [отчёт](reports/2026-10-19-task27-catalog-implementation.md).

> **Task 23/A — жанровое обнаружение (код подготовлен, проверка на Windows впереди):** каталог 17 жанров, самостоятельные 14 жанровых выдач + 2 общих, все memberships, новый read API. Обычный `POST /api/v1/roblox/discovery/jobs` продолжает собирать два топа. Новый `POST /api/v1/roblox/discovery/jobs/genres` ставит задание на 16 выборок; `GET /api/v1/roblox/discovery/catalog` — статический каталог; `GET /api/v1/roblox/discovery/runs/{runId}/games?page=1&pageSize=25&sourceSortId=...&genreL1=...` — уникальные игры и membership с раздельными фильтрами по происхождению и метаданным. После обновления **обоих** API + collection worker выполните:
>
> ```powershell
> dotnet build .\RobloxTrendsWebApi.sln --nologo
> .\scripts\Test-Local.ps1 -Configuration Release
> .\scripts\Test-RobloxGenreDiscovery.ps1 -BaseUrl http://127.0.0.1:5167
> ```
>
> Проверка PostgreSQL использует `ROBLOX_TRENDS_TEST_CONNECTION` либо локальный `dev-state.json`; во втором случае Test-Local запускает настроенный локальный сервер. Новых миграций нет: 16 × 100 игр помещаются в прежние bounds. TASK 18/23B и 19/23C в этот этап не входят; существующий UI автоматически не расширялся. Полные ограничения и результаты — [TASK 23](Tasks/TASK_23_ROBLOX_GENRE_DISCOVERY.md).

> **Локальный интерфейс каталога:** после `Build-Release.cmd` и запуска `RobloxTrends.exe` откройте `http://127.0.0.1:5167/app/index.html`. Это первый UI-срез на persisted discovery runs: таблица, фильтры, карточка, история и сравнение снимков. Графики 1/3/7d и автоматический мониторинг пока не реализованы (TASK 18–21). Старый `/discovery-lab/index.html` оставлен для диагностики. См. [UI implementation notes](Tasks/TASK_25_DISCOVERY_CATALOG_UI.md).

# Roblox Backend Trends Project

**План WinForms от 2026-10-19:** подготовлено [полное ТЗ перехода](Tasks/TASK_33_WINFORMS_MIGRATION.md) и [этапы 34–39](Tasks/ROADMAP_TASKS.md#winforms-migration). Новый клиент ещё не реализован; инструкции browser/launcher в этом README описывают текущий рабочий путь и будут заменены после native-приёмки. Backend/API/БД сохраняются, WinForms-исходники — отдельный проект; документное поручение код не меняет.

Локальный backend MVP для сбора публичных сигналов Roblox и YouTube: ASP.NET Core REST API, PostgreSQL, отдельные worker-процессы, объяснимые снимки анализа, Redis-кэш и серверный экспорт в Google Drive. WinForms-клиент в этом репозитории не реализуется.

**Windows Release без PowerShell для пользователя:** [ONE_CLICK_README.md](ONE_CLICK_README.md) — `Build-Release.cmd` один раз публикует self-contained API/worker из **этого же репозитория** в `artifacts/RobloxTrends-win-x64/`. Далее пользователь запускает `RobloxTrends.exe` двойным кликом: никакого `dotnet build`, `.sln` и .NET SDK на машине запуска не требуется. Нужна однократно настроенная локальная PostgreSQL 17. Это кандидат для локального тестирования, реальная проверка на Windows ещё требуется.

Это версия для локальной разработки и проверки потока данных. Реализованы четыре индикатора отслеживаемого YouTube-контента; полный рейтинг трендов ещё требует поисковых сигналов, истории и правил фаз/confidence. Отсутствующие показатели возвращаются как `null`, `insufficient_history`, `unavailable` или `manual`.

## Требования и конфигурация

- Windows и PowerShell для скриптов `scripts/`.
- .NET 10 SDK; допустимая версия задаётся в [global.json](global.json).
- PostgreSQL 17 и отдельная прикладная БД. Интеграционные проверки выполнены на PostgreSQL 17.11.
- Redis в целевой конфигурации служит кэшем. Локально его подключение необязательно: чтение остаётся корректным через PostgreSQL; недоступность настроенного Redis включает ограниченный fallback.
- Для YouTube нужен собственный API key, для Google Drive — серверный access token с подходящим доступом. Без них возможности показывают недоступность или диагностическую ошибку.

Конфигурация использует стандартные переменные окружения .NET:

| Переменная | Назначение |
| --- | --- |
| `ConnectionStrings__Trends` | Подключение PostgreSQL для API и всех worker-процессов. |
| `ConnectionStrings__Redis` | Необязательное подключение Redis для кэширования готовых снимков в API. |
| `Sources__YouTube__ApiKey` | Ключ YouTube Data API; требуется для реального сбора видео. |
| `GoogleDrive__AccessToken` | Серверный токен с доступом к Drive API; рекомендуемый минимальный scope — `https://www.googleapis.com/auth/drive.file`. |
| `GoogleDrive__FolderId` | Необязательная папка назначения, доступная настроенному токену. |
| `ROBLOX_TRENDS_TEST_CONNECTION` | Подключение PostgreSQL с правами создания и удаления собственных временных тестовых БД. |

Настраивайте переменные для каждого запускаемого процесса. Значения секретов хранятся вне репозитория. Локальные скрипты умеют брать PostgreSQL-подключение из `%LOCALAPPDATA%/RobloxTrends/dev-state.json`; содержимое этого файла не публикуется. Скрипт запуска не создаёт сервер PostgreSQL и не применяет миграции.

PostgreSQL и Redis также можно запускать в контейнерах Docker Compose. Это дополнительный локальный вариант инфраструктуры; API и workers используют те же переменные подключения.

## Подготовка схемы и запуск

Соберите решение через .NET 10 SDK (локальные скрипты выбирают пользовательский `.dotnet` автоматически):

```powershell
dotnet build .\RobloxTrendsWebApi.sln --nologo
```

Если системная команда `dotnet` указывает на старый SDK, используйте `& "$env:USERPROFILE\.dotnet\dotnet.exe" build .\RobloxTrendsWebApi.sln --nologo`.

После включения этой машины подготовленный локальный PostgreSQL запускается командой `.\scripts\Start-Postgres.ps1`. Helper читает dev-state вне репозитория, не создаёт и не удаляет БД; для остановки есть `-Stop`. Для собственной PostgreSQL helper не требуется.

Перед первым запуском проверьте и примените к выбранной прикладной БД [управляемый SQL миграций](src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql) средствами PostgreSQL. API и worker-процессы не выполняют миграции при старте. Схема и миграции версионируются в проекте Persistence.

Запускайте нужные команды в отдельных терминалах из корня репозитория:

```powershell
.\scripts\Start-Local.ps1 -Role api
.\scripts\Start-Local.ps1 -Role collection -SourceId roblox
.\scripts\Start-Local.ps1 -Role analysis
.\scripts\Start-Local.ps1 -Role cleanup
```

Дополнительные процессы:

```powershell
.\scripts\Start-Local.ps1 -Role collection -SourceId youtube
.\scripts\Start-Local.ps1 -Role scheduler
.\scripts\Start-Local.ps1 -Role export
```

Каждый источник сбора запускается отдельным процессом. `scheduler` ставит задания повторного сбора уже отслеживаемых Roblox-игр; он не ищет новые игры автоматически и не планирует сбор YouTube. Текущий локальный интервал scheduler — пять минут. `cleanup` удаляет просроченные строки ограниченными порциями. Флаг `-NoBuild` позволяет использовать уже собранные приложения.

API доступен на [http://127.0.0.1:5167](http://127.0.0.1:5167). Скрипт задаёт окружение Development, где доступен [OpenAPI JSON](http://127.0.0.1:5167/openapi/v1.json). `/health/live` проверяет работу процесса, `/health/ready` — готовность PostgreSQL. В Production OpenAPI скрыт.

План нового режима мониторинга — [ТЗ TASK 16](Tasks/TASK_16_ROBLOX_CHARTS_MONITORING.md) и TASK 17–22: автоматический состав Top Trending/Up-and-Coming раз в сутки, показатели каждые 6 часов, отдельные Roblox-only результаты и будущая браузерная страница. **Автоматический режим 24h/6h пока не реализован**: Task 17 обнаруживает состав только по явно созданному job, но не включает автоматический сбор; описанный выше существующий scheduler остаётся пятиминутным и работает по известным играм. Не запускать его в ожидании нового расписания и автоматического discovery.

## Task 17: проверка discovery и тестовая страница

Текущая версия умеет **по запросу** обнаружить Top Trending и Up-and-Coming, сохранить immutable run в PostgreSQL и прочитать его через API. Автоматического опроса и истории Visits/CCU для всех обнаруженных игр **ещё нет**: это Task 18. Не путайте Charts `playerCount` при обнаружении с регулярно собираемым временным рядом.

После сборки и запуска PostgreSQL **примените актуальный** [`deploy.sql`](src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql). В частности, migration `20261018120000_RobloxChartsDiscoveryPayloadBound` повышает предельный размер discovery JSON с 2 до 20 MiB **без удаления старых записей**. API и worker сами миграции не выполняют. Убедитесь, что они запущены на одной и той же прикладной БД.

В PowerShell 7 сначала один раз проверьте backend (тесты PostgreSQL используют только собственные временные БД):

```powershell
.\scripts\Start-Postgres.ps1
.\scripts\Apply-LocalMigrations.ps1     # Confirm the local DB to update
.\scripts\Check-Task17.ps1
# При отдельной проверке реального Roblox API, с временной БД:
.\scripts\Check-Task17.ps1 -LiveSmoke
```

Затем в двух терминалах **из корня репозитория** запустите:

```powershell
.\scripts\Start-Local.ps1 -Role api
.\scripts\Start-Local.ps1 -Role collection -SourceId roblox
```

Откройте **http://127.0.0.1:5167/discovery-lab/index.html**. Эта Development-only страница обслуживается API на том же origin. Нажмите «Запустить discovery»: UI отправит `POST /api/v1/roblox/discovery/jobs`, дождётся статуса persisted worker job, затем прочитает `GET /api/v1/roblox/discovery/runs/{runId}` и покажет обе подборки, Union и причину partial/unavailable. Сохранённые результаты доступны после обновления страницы, поскольку они находятся в PostgreSQL, а не в браузере.

Для независимой проверки того же run **в PostgreSQL** возьмите Run ID с экрана и выполните:

```powershell
.\scripts\Verify-DiscoveryRun.ps1 -RunId '00000000-0000-0000-0000-000000000000'
```

Замените демонстрационный GUID фактическим. Скрипт сравнит SQL-запись `jobs` + `roblox_discovery_runs` с данными GET и проверит численность `universeIds`. Скрипт читает локальный `dev-state.json` снаружи репозитория и не модифицирует БД. Если использована другая БД или её connection string, SQL-проверку нужно адаптировать к этому подключению.

`get-sort-content` в исследованном публичном ответе не содержит токена перехода к следующей странице игр. Поэтому текущий `available` означает «текущий возвращённый провайдером ограниченный срез получен успешно», **не** полноту каталога. Неизвестный курсор явно вызывает `partial`; `CanConfirmAbsence` всегда `false`. Отдельный полнофункциональный UI с графиками и мониторингом — Task 21, после задач 18–20.

## Работа через API

Готовые запросы находятся в [RobloxTrendsWebApi.http](RobloxTrendsWebApi/RobloxTrendsWebApi.http). Используйте реальные `jobId` и `snapshotId` из ответов вместо демонстрационных идентификаторов файла.

1. `GET /api/v1/sources` показывает доступные возможности источников.
2. `POST /api/v1/games/{universeId}/collections` сохраняет задание Roblox; `GET /api/v1/collection/jobs/{jobId}` возвращает статус. Сбор выполняет отдельный worker с `-SourceId roblox`.
3. `GET /api/v1/games` и `GET /api/v1/games/{universeId}` возвращают сохранённые метаданные и фактические наблюдения.
4. `POST /api/v1/analysis/jobs` создаёт расчёт для `7d`, `14d` или `30d`. После обработки analysis-worker статус `/api/v1/analysis/jobs/{jobId}` содержит `snapshotId`; результат читается через `/api/v1/snapshots/{snapshotId}`.
5. `POST /api/v1/reports/{reportId}/exports/google-drive?format=json` либо `format=csv` ставит серверный экспорт. В этом MVP `reportId` равен `snapshotId`. Статус `/api/v1/exports/{jobId}` возвращает итоговую ссылку либо безопасный код ошибки. Без Drive credentials создание экспорта возвращает `503`.

YouTube поддерживает явные Video IDs и ограниченный поиск. Пример задания:

```http
POST /api/v1/sources/youtube/collections
Content-Type: application/json

{
  "externalEntityIds": [],
  "query": "Roblox",
  "limit": 5
}
```

Его статус доступен через `GET /api/v1/sources/collection/jobs/{jobId}`. Если ключ YouTube не настроен в API, запрос отклоняется с 503 до постановки задания; если ключ отсутствует только у worker, сохранённое задание завершится с диагностическим кодом. `GET /api/v1/sources/youtube/observations?page=1&pageSize=25` возвращает сохранённые внешние наблюдения вместе с title/URL. Можно добавить фильтр `externalEntityId`; максимальный размер страницы — 100. Этот read-маршрут также поддерживает `tiktok`, `google_trends` и `wordstat`, но автоматический сбор этих источников пока имеет состояние `manual`.

## Связи контента и классификация

`GET /api/v1/content?sourceId=youtube&page=1&pageSize=25` возвращает сохранённый контент с внутренним `id`. Для предложений используется этот GUID; внешний Video ID остаётся отдельным полем. Генерация выполняется только по явно выбранным сохранённым играм и контенту, без дополнительных внешних запросов:

```http
POST /api/v1/classifications/suggestions
Content-Type: application/json

{
  "universeIds": [123],
  "externalEntityIds": ["11111111-1111-1111-1111-111111111111"],
  "labelRules": [
    { "labelType": "mechanic", "labelValue": "tycoon", "phrases": ["tycoon", "тайкун"] }
  ]
}
```

Замените демонстрационные IDs реальными значениями каталога и `/content`. Допускается до 100 игр, 100 внешних сущностей, 20 правил по 10 фраз; максимум 500 предложений за запрос. `labelRules: []` оставляет только сопоставление видео с играми. Правила mechanic/theme передаются явно: встроенной утверждённой таксономии нет. Полные фразы сравниваются после NFKC/Unicode-нормализации регистра и границ слов. Короткие одиночные названия игр пропускаются: нужно два слова или не менее восьми букв/цифр. Совпадающие названия разных игр помечаются `ambiguous_game_title`, а не принимаются автоматически. Пустые заголовки не участвуют в автоматическом сопоставлении; ручное предложение остаётся доступным.

Список предложений: `GET /api/v1/classifications/suggestions?status=suggested`. Доступны status (`suggested|accepted|rejected`), targetKind (`game|external_entity`) и targetId, а также обычная пагинация. TargetId — канонический положительный Universe ID либо GUID в нижнем регистре с дефисами. Исследователь может создать предложение через `POST /api/v1/classifications/proposals`: поля `targetKind`, `targetId`, `labelType`, `labelValue`, `reason`. Метки mechanic/theme разрешены для игры и внешней сущности; `game_link` — для видео, где labelValue является Universe ID.

Решение сохраняется через `POST /api/v1/classifications/{id}/review`:

```json
{ "decision": "accept", "expectedStatus": "suggested", "reviewer": "Researcher", "note": "Checked the evidence" }
```

Для отклонения используется `reject`. Уже принятое решение можно исправить, передав актуальный expectedStatus. Повтор одинакового решения не меняет подпись и время; несовместимое старое состояние даёт `409`. Подтверждение проверяет исходные названия и время первого сохранения родителей; изменение evidence даёт `classification_evidence_changed`, после чего можно отклонить старое предложение и сгенерировать новое. Подтверждение, исправление и генерация не продлевают retention. Новые строки ограничены сроком всех использованных игры/контента. Старые классификации после миграции сохраняют `accepted`.

В `GET /api/v1/games/{universeId}` подтверждённые связи появляются в `relatedVideos` с ID и evidence. Основная механика/тема выбирается среди accepted: сначала самое позднее проверенное решение, затем labelValue и ID; фильтры учитывают все accepted метки. Снимок сохраняет использованные классификации, связи, evidence и review metadata в `Explanation.Classifications` и InputsJson, включая ограничения expiry внешних родителей. Решения после времени capture не попадают в снимок. Старые снимки остаются неизменными после исправления классификаций.

JSON-экспорт сохраняет Explanation целиком. CSV дополнен колонкой `classificationsJson`: метки и ссылки конкретной игры, включая evidence и текущие review metadata. Предыдущие колонки сохраняются, для старых снимков новое поле пустое.

Confidence предложения `low|medium` описывает правило совпадения; после ручного принятия используется `manual`. Это не вероятность и не confidence итогового рейтинга. Поле reviewer — подпись локального исследователя, а не аутентифицированная учётная запись. Автоматическая передача меток видео на игру и репрезентативная проверка качества остаются открытыми; YouTube-индикаторы описаны ниже.

## Данные и ограничения аналитики

PostgreSQL — единственный источник истины. Все прикладные строки имеют `PersistedAtUtc` и `ExpiresAtUtc`: максимум 45 суток с первого сохранения, без продления при обновлении. На границе `ExpiresAtUtc <= now` данные скрываются ещё до физического cleanup. Срок снимка дополнительно ограничен сроком его входных данных; Redis не обходит эту проверку.

Roblox собирает текущие Visits, CCU и favorites, если источник действительно вернул эти поля. Visits не означают уникальных пользователей. Разовый реальный smoke-тест Roblox подтвердил поток collection → PostgreSQL → API; сохранённые в нём значения относятся к моменту проверки, а не к текущему состоянию игры.

Новые снимки используют `v6-external-interest`, сохраняя временную политику v2. Текущий замер выбирается до конца периода включительно и не старше 15 минут. В одном снимке такие асинхронные замеры сравниваются при одинаковых source, metric, unit, region и language и общей временной политике. Для единственного или постоянного значения нормализация недоступна. Пропущенные компоненты оставляют итоговый score равным `null`; веса не перераспределяются. Сохранённые `v1-minmax`, `v2-windowed-minmax`, `v3-youtube-indicators`, `v4-visits-acceleration` и `v5-google-trends-search` читаются без пересчёта.

Для Visits выбирается ближайший фактический baseline к «текущий замер минус 7 суток» в пределах ±15 минут; при равном расстоянии — более ранний. Интерполяции нет. `VisitsDelta7d` в v2 — прирост за номинальную неделю с указанным допуском. В `Explanation.TemporalPolicy` и `Games[].TemporalEvidence` сохраняются параметры, исходные наблюдения с provenance, реальная длительность, смещение baseline, признак приблизительного окна и скорость Visits в сутки. Скорость рассчитывается по фактической длительности и нормализуется отдельно от delta. JSON и CSV сохраняют эти пояснения; CSV дополняет исходные 17 колонок временными полями и `temporalEvidenceJson`.

Для запросов `7d` и `14d` reader допускает вспомогательную историю только Roblox Visits до anchor минус 14 суток 30 минут: третий baseline для ускорения не теряется при асинхронных замерах. Исходный период ответа сохраняется; для `30d` граница не расширяется. Вспомогательные данные участвуют в retention снимка. Снижение накопительного Visits на любой принятой промежуточной точке, включая сброс с последующим восстановлением, даёт `null` и причину `visits_counter_decreased`; конфликт значений тоже исключает расчёт. При отсутствии свежих точек или подходящего baseline результат остаётся недоступным.

Это не готовый промышленный рейтинг. External interest, competition, freshness, численные пороги фаз и формула confidence ещё не определены; снимки возвращают `phase=insufficient_history`, `confidence=low` и объяснения ограничений. Начальные допуски 15 минут подтверждены пользователем для текущего пятиминутного расписания; изменения статистической политики требуют новой версии и проверки на данных.

### Поисковые показатели в v5

Для анализа одной импортированной выгрузки добавьте `googleTrendsImportId` и источник `google_trends` в запрос `POST /api/v1/analysis/jobs`:

```json
{
  "periodPreset": "7d",
  "sourceIds": ["roblox", "youtube", "google_trends"],
  "regions": [],
  "languages": [],
  "filters": { "universeIds": [], "mechanic": null, "theme": null },
  "priority": "normal",
  "googleTrendsImportId": "11111111-2222-3333-4444-555555555555"
}
```

Замените ID фактическим результатом импорта. Автоматического выбора новой выгрузки нет; при отсутствии поля поисковые компоненты остаются null. Empty GUID или ID без google_trends в sourceIds дают 400. Если выбранная выгрузка исчезла/истекла до выполнения, job завершается `analysis_search_import_missing_or_expired`, без подстановки другого batch. Ошибка целостности чтения batch даёт `analysis_search_import_invalid`.

`search_interest` — среднее индексов за 7 завершённых UTC-суток; `search_delta` — это среднее минус среднее предыдущих 7 суток. Общий конец E — последний завершённый bucket выбранной выгрузки: RangeEnd либо RangeEnd−1d при последнем partial. Возраст E относительно конца анализируемого периода — не больше 48 часов включительно. Все игры используют [E−7d,E) и [E−14d,E−7d), независимо от periodPreset7d/14d/30d. Более старый удачный день вместо плохого последнего не выбирается. Нужны все семь положительных индексов 1..100 в соответствующем окне: 0/<1/missing/partial дают null; плохая предыдущая неделя не отменяет пригодное текущее среднее. Нулевая разность двух пригодных средних допустима.

Пустой regions совместим только с глобальным batch Region=''; региональный требует одного точно совпадающего региона. Languages для Google Trends не поддерживается. Чтение выполняется в repeatable-read, проверяет живую incarnation родителя; несопоставленная или заново созданная игра получает null только своим поисковым компонентам. Все точки выбранного batch входят в общий limit50000, даже если часть игр отфильтрована. Срок снимка ограничен batch/родителями и прочими входами.

Среднее и signed delta нормализуются раздельно по одному importId/contextHash/windowEnd/scope и входят в прежние веса Popularity/Growth. Для единственного или постоянного cohort нормализация остаётся недоступной. При полном наборе компонентов эти scores вычисляются в прежней шкале 0..1; Opportunity остаётся null при недостающих внешнем интересе/конкуренции/свежести/confidence. Фазы/достоверность по-прежнему insufficient_history/low, пока нет отдельных правил. Данные Google сохраняют manual_reported и объяснение ограничений ручной привязки/относительной шкалы.

`Explanation.Games[].SearchIndicators` сохраняет raw means/delta, usable counts, общий E, query/все точки series, источник и хэши/контекст/подпись. `Explanation.SearchPolicy` и InputsJson сохраняют формулы/допуски/выбор ID. JSON содержит всё evidence; TASK 14 добавил к прежним 49 CSV-колонкам 11 поисковых полей и searchPolicyJson (61 колонка); TASK 15 дополняет их двумя полями внешнего интереса. Старые snapshots v1–v4 читаются без пересчёта. Новых миграций и зависимостей в этом этапе нет. Подробности — [TASK 14](Tasks/TASK_14_SEARCH_ANALYTICS.md).

### Ручной импорт Google Trends

Импорт одной общей выгрузки доступен через `POST /api/v1/search-imports/google-trends`; список — `GET /api/v1/search-imports?page=1&pageSize=25`, подробности — `GET /api/v1/search-imports/{id}`. Новый импорт возвращает 201 и Location, точный повтор с тем же ImportId — 200 без изменения срока; изменённый запрос с прежним ID — 409. После истечения срока чтения скрывают импорт до cleanup; повтор истёкшего ID до cleanup также даёт 409.

Поддерживается английский daily CSV с `Day` и датами `yyyy-MM-dd`, возможными BOM и строкой `Category: All categories`. Требуется общий UTC-диапазон 30..45 суток, web search/all categories, 1..8 колонок запросов и существующих игр, CSV до 64 KiB и запрос JSON до 512 KiB. Диапазон — `[rangeStartUtc, rangeEndUtc)`, границы в полночь UTC. Все колонки сопоставляются явно; первая колонка дат имеет индекс 0, запросы — 1..N. Один запрос на игру, без автоматического поиска совпадений. Для других языков CSV, weekly/hourly, search properties и категорий возвращается ошибка, преобразований по догадке нет.

Значения `1..100` сохраняются как index, `0` — как `low_volume_or_zero`, `<1` — `below_one` с null index, пустая ячейка — `missing`. Исходные токены сохраняются. `lastBucketIsPartial` обязателен: partial bucket должен содержать время выгрузки, а завершённые buckets — закончиться к нему. Пропуски не интерполируются. Google объясняет зависимость шкалы от времени/географии, ограничение малых объёмов и UTC для daily charts при периоде от 30 дней в [FAQ](https://support.google.com/trends/answer/4365533?hl=en).

Импорт хранится как неизменяемый `manual_reported` batch в отдельной таблице `search_imports`: raw CSV, SHA256 UTF-8 содержимого CsvText, context hash, ручные query→game mappings и incarnation игр, источник и подпись импортера. ComparisonConfirmed — заявление оператора об общей выгрузке и настройках; хэш/валидация не доказывают подлинность данных Google или правильность связи запроса с игрой. Ноль не объявляется отсутствием поисков. Эти данные не попадают в generic observed observations или video classifications. В v5 выбранный по ID batch используется для search interest/delta; отзыв batch и калибровка между выгрузками остаются отдельной работой.

Срок всего batch ограничен 45 сутками от первого сохранения и самым ранним expiry связанных игр. Повтор сохраняет исходные привязки и аудит; исправление — новый ImportId. Историческая привязка не означает наличие игры в текущем каталоге: аналитика v5 проверяет сохранённую incarnation и живого родителя. Migration `20261017212958_GoogleTrendsManualImports` добавляет таблицу, индексы, ограничения и запрет UPDATE; DELETE/cleanup разрешены. Миграции применяются управляемо, не при старте API.

Для загрузки локального UTF-8 CSV есть [Import-GoogleTrends.ps1](scripts/Import-GoogleTrends.ps1). Создайте mapping JSON, скопировав точные заголовки из своей выгрузки:

```json
[
  { "columnIndex": 1, "header": "blox fruits: (Worldwide)", "universeId": 994732206, "queryKind": "search_term", "query": "blox fruits" }
]
```

Пример вызова ниже показывает форму команды; замените пути, даты, URL и mapping фактическими значениями одной выгрузки. RangeEnd — день после последнего CSV bucket. Значение ImportId сохраните для повторов.

```powershell
$importId = [guid]::NewGuid()
.\scripts\Import-GoogleTrends.ps1 -CsvPath '.\multiTimeline.csv' -MappingPath '.\mapping.json' `
  -ImportId $importId -RangeStartUtc '2026-09-17T00:00:00Z' -RangeEndUtc '2026-10-17T00:00:00Z' `
  -ExportedAtUtc '2026-10-17T18:00:00Z' -SourceUrl 'https://trends.google.com/trends/explore' `
  -ImportedBy 'Исследователь' -LastBucketIsPartial $false -ConfirmSingleComparison
```

Автоматический Google Trends adapter остаётся manual; импорт не получает API-доступ и не обращается к провайдеру. Реальные выгрузки в локальной приёмке не импортировались. Ограничения и проверки — [TASK 13](Tasks/TASK_13_GOOGLE_TRENDS_IMPORT.md).

### Сводный внешний интерес в v6

По утверждённому правилу `external_interest_score = 0.50 × norm(youtube_activity) + 0.50 × norm(search_interest)`. Используются существующие нормализованные компоненты одного снимка; результат повторно не нормализуется. Например, противоположные компоненты 0 и 1 дают 0.5 у обеих игр, а не пропуск из-за постоянного итогового значения. Если любого компонента нет, итог `null`, без перераспределения весов.

Значение находится в `explanation.games[].normalizedComponents.external_interest_score`, причины пропусков — в `missingComponents.external_interest`. Политика `explanation.externalInterestPolicy` и InputsJson сохраняют веса, формулу и ограничения. Это оценка сохранённой выборки: наборы пригодных игр у источников могут различаться, YouTube и Google Trends используют свои утверждённые временные окна; независимость источников и качество уверенности этим числом не доказываются.

Компонент включён в Opportunity с прежним весом 0.25. Сам Opportunity остаётся `null`, пока не определены competition, freshness и численная confidence. Popularity/Growth и фазы не получают новых правил. CSV сохраняет первые 61 колонку и добавляет `externalInterestScore`, `externalInterestPolicyJson` (всего 63). Старые снимки v1–v5 читаются без пересчёта; без сохранённой политики новые CSV-ячейки пусты. Новые миграции, настройки источников и параметры запроса не требуются. Подробности — [TASK 15](Tasks/TASK_15_EXTERNAL_INTEREST.md).

### Ускорение Visits в v4

Пользователь утвердил `acceleration = current_velocity_per_day − previous_velocity_per_day`. Обе скорости — прирост Visits, делённый на фактические сутки интервала. Это изменение скорости между соседними номинальными неделями, единица `count_per_day_difference`; отрицательное значение означает замедление роста, ноль — одинаковую скорость. Показатель отдельно нормализуется 0..1 в снимке и занимает существующий компонент Growth Score без изменения весов.

Недельный baseline выбирается к `current−7d`, предыдущий — независимо к `current−14d`, оба в пределах ±15 минут, при равенстве расстояний — более ранний. Общая средняя точка используется в обеих скоростях; из-за смещений фактический предыдущий интервал может отличаться от 7 суток до ±30 минут. Интерполяции и подстановки нулей нет. Проверяется весь сохранённый интервал: конфликты, снижение Visits или несовпадающая/пустая версия адаптера оставляют ускорение `null`. Ошибка только в старой неделе не отменяет пригодные последние `VisitsDelta7d` и `VisitsVelocityPerDay`.

Только вспомогательная Roblox Visits history расширена до `anchor−14d−30m`; публичный период `7d|14d|30d` и YouTube lookback не меняются. Дополнительные точки входят в общий предел 50000 observations и ограничивают expiry снимка. Если вместимость превышена, возвращается явная ошибка вместо усечения истории. Для 30d сохраняется исходная граница периода.

`Explanation.Games[].TemporalEvidence.Acceleration` хранит третий замер с provenance, предыдущую длительность/offset/скорость, сырое изменение скорости и ограничения. `Explanation.TemporalPolicy` и InputsJson содержат параметры. JSON сохраняет всё evidence, CSV добавляет 11 колонок после прежних 38: семь полей доказательств и четыре параметра политики. Старые снимки без этих optional-полей остаются читаемыми и не пересчитываются. Миграций БД и новых зависимостей для этого этапа нет. Основания — [TASK 12](Tasks/TASK_12_VISITS_ACCELERATION.md) и [ADR-0008](.agents/references/ARCHITECTURE_LOG.md#adr-0008).

### YouTube-индикаторы v3

Для каждой игры учитываются уникальные живые YouTube-видео с подтверждённой `game_link` на момент снимка. Область `tracked_accepted_linked_youtube_videos` означает только этот сохранённый корпус: поиск ограничен, полнота всего YouTube не доказана. Нужно выбрать `youtube` в `sourceIds` и оставить фильтры regions/languages пустыми: собранные счётчики глобальные. Недельные окна фиксированы независимо от выбранного периода `7d|14d|30d`; anchor — конец периода.

| Индикатор | Сырой расчёт |
| --- | --- |
| `youtube_activity` | Сумма `(views_current − views_baseline) / фактические_сутки` по всем связанным видео; единица — просмотры в сутки. |
| `new_content_count` | Число связанных видео с публикацией в `(anchor − 7d, anchor]`. |
| `influencer_breadth` | Число различных `channelId` у видео, опубликованных в том же недельном окне. |
| `creator_breadth_growth` | Число каналов текущего окна минус число каналов предыдущего `(anchor − 14d, anchor − 7d]`; сырая разность может быть отрицательной. |

Для активности нужен свежий current views не старше 15 минут и ближайший baseline к current минус 7 суток в пределах ±15 минут, при равном расстоянии — более ранний. Используется фактическая длительность, без интерполяции или нулевого baseline для нового ролика. Пара и промежуточная история должны иметь совместимую версию адаптера; снижение счётчика и конфликт дают диагностический пропуск. Поддержка старой истории не создаёт дополнительные внешние запросы. Согласно [документации YouTube](https://developers.google.com/youtube/data/reference/rest/v3/videos#statistics.viewCount), определение viewCount изменилось 24 августа 2026 года. Консервативная граница совместимости — 2026-08-25 00:00 UTC для обоих endpoints, поскольку точное время перехода не задано.

Для публикационных показателей нужны известные UTC-даты всего связанного корпуса и метаданные не старше 15 минут; будущие, отсутствующие и полученные после capture метаданные не используются. Каналы нужны для всех видео соответствующего окна. Разные channel IDs не доказывают независимость людей; используется текущее назначение канала для обоих окон, без выдуманной истории владельцев. Публикация — `snippet.publishedAt`, не первое сохранение в БД и не обязательно время загрузки.

Показатель доступен только при полном покрытии необходимых входов своего корпуса. Отсутствие связей, исключённый источник или неизвестные данные дают `null`, а не ноль. Ноль допустим, если непустой корпус полностью проверен и действительно не содержит новых публикаций/каналов либо все пригодные пары показывают нулевой прирост. Перед использованием в весовых формулах четыре показателя отдельно нормализуются 0..1; сырые views не складываются с Visits или поиском. Одинаковый ролик не дублируется внутри игры; суммы разных игр нельзя считать уникальным охватом платформы.

`Games[].YouTubeIndicators` в explanation и InputsJson сохраняют покрытие, метаданные, исходные views, длительности, связи и диагностические причины. JSON сохраняет весь объект; CSV добавляет сырые показатели, counts покрытия и `youtubeIndicatorsJson` после прежних колонок. Старые snapshots оставляют новые поля пустыми.

Адаптер `youtube-data-v3.2` сохраняет nullable `PublishedAtUtc`, `ChannelId`, `MetadataObservedAtUtc`, `MetadataProvenance`; `/api/v1/content` возвращает эти поля. Происхождение `videos#snippet` и `search#snippet` различается; дополнительные запросы ради метаданных не выполняются. Миграция `20261017203421_ExternalContentMetadata` добавляет четыре nullable-колонки без backfill; старые строки остаются неизвестными до повторного реального сбора. Применяйте проверенный deploy.sql управляемо перед новым API/worker. Обновления и повторы не продлевают retention; старый ответ не затирает свежие метаданные, конфликт в одном времени отклоняется.

Связь video → Roblox game и метки mechanic/theme проходят через предложения и ручную проверку. Полное совпадение фразы создаёт `suggested` с правилом, версией и исходным заголовком; только `accepted` влияет на каталог, фильтры, relatedVideos и входные данные аналитики. `rejected` сохраняется при повторной генерации. Репрезентативная ручная приёмка качества классификации ещё не выполнена. TikTok, Google Trends и Wordstat не обходят ограничения доступа и не подставляют синтетические данные.

Redis cache-aside реализован для immutable snapshots: TTL не больше 30 секунд и фактического оставшегося срока строки, payload до 1 MiB, до восьми тяжёлых fallback-чтений PostgreSQL одновременно. Реальный Redis в локальных проверках не запускался; его семантика проверена через deterministic fake backend.

Реальные Google Drive upload и YouTube API с пользовательскими credentials не проверялись. Drive-протокол проверен fake HTTP и реальными PostgreSQL-транзакциями: предварительно выданный file ID сохраняется в checkpoint перед загрузкой, повтор использует тот же ID. Токен задаётся снаружи; автоматическое получение и обновление OAuth-токена не реализовано. Удаление уже экспортированных файлов, резервных копий и сроки технических логов требуют отдельной политики.

Authentication/authorization, production TLS, управление секретами и схема внешнего развёртывания ещё не выбраны. Внешнее deployment в рамках локальной реализации не выполнялось.

## Проверки

```powershell
.\scripts\Test-Local.ps1 -UnitOnly
.\scripts\Test-Local.ps1
.\scripts\Test-Local.ps1 -Configuration Release
```

`-UnitOnly` исключает тесты с trait `Category=Integration` и не требует PostgreSQL. Проект `Export.Tests` содержит и fake/unit, и PostgreSQL-тесты; в этом режиме запускается только его unit-часть.

Если PostgreSQL уже установлен, но локального dev-state нет, один раз настройте подключение для тестов из корня репозитория:

```powershell
.\scripts\Configure-TestPostgres.ps1
dotnet test .\tests\Roblox.Trends.Persistence.Tests\Roblox.Trends.Persistence.Tests.csproj -c Release --nologo
```

Скрипт запросит пароль локально скрытым вводом, проверит подключение и CREATEDB, затем задаст `ROBLOX_TRENDS_TEST_CONNECTION` в текущем процессе и настройках текущего Windows-пользователя. По умолчанию используются `127.0.0.1:5432` и пользователь `postgres`; другой порт/роль задаются через `-Port` и `-Username`, путь к psql — через `-PsqlPath`. `-SessionOnly` отключает сохранение настройки пользователя. Пароль не печатается и не записывается в репозиторий; настройка содержит строку подключения вне репозитория. При ошибке проверки существующая настройка сохраняется. PostgreSQL должен быть запущен.

Полный запуск требует `ROBLOX_TRENDS_TEST_CONNECTION` либо локального `%LOCALAPPDATA%\RobloxTrends\dev-state.json`. Когда подключение берётся из dev-state, `Test-Local.ps1` сначала запускает настроенный локальный PostgreSQL через `Start-Postgres.ps1`. При явно заданном подключении сервер нужно запустить самостоятельно; `-UnitOnly` PostgreSQL не запускает. Конфигурация по умолчанию — Debug, для проверки Release используйте `-Configuration Release`.

Fixtures создают отдельные БД вида `trends_test_GUID`, применяют миграции и удаляют только свои временные БД. Доступ к реальным YouTube/Google Drive для тестов не нужен. При прямом `dotnet test` подготовка сервера остаётся ручной: сначала запустите `scripts/Start-Postgres.ps1` для локального dev-state или свой PostgreSQL.

Проверки охватывают JSON/UTC/decimal-контракты, валидацию HTTP, реальные PostgreSQL-запросы, semantic identity, конкурентные leases и восстановление, retention всех прикладных таблиц, воспроизводимые snapshots, ошибки/отмену источников, кэш и серверный экспорт. Фактические результаты отдельных запусков и оставшаяся приёмка записываются в [Tasks/TASK.md](Tasks/TASK.md) и [BACKLOG.md](.agents/references/BACKLOG.md).

На 2026-10-18 после сводного внешнего интереса: **627 general + 132 PostgreSQL + 25 cache + 52 export = 836 passed, 0 failed, 0 skipped**, сборка всех 19 проектов — 0 warnings/errors. Проверены формула/строгие пропуски/отсутствие повторной нормализации, handler/PostgreSQL pipeline и JSON/CSV/legacy. Доказательства — TestResults/external-interest-final-*.trx, external-interest-build-restored.log и external-interest-summary.json. Начальный no-restore build потребовал восстановления отсутствующего OpenAPI-пакета; повтор успешен без изменения версий. Новых миграций и зависимостей нет; реальных данных и внешней приёмки не было.

Исторический прогон TASK 14 после подключения поисковой аналитики: **605 general + 132 PostgreSQL + 25 cache + 48 export = 810 passed, 0 failed, 0 skipped**, сборка всех 19 проектов — 0 warnings/errors. Проверены формулы, явный выбор batch, API/reader, capacity/retention, полный scoring pipeline и legacy JSON/CSV. Доказательства — TestResults/search-score-final-*.trx, search-score-build.log и search-score-summary.json. Миграций и новых зависимостей нет; реальные пользовательские выгрузки и API провайдеров не использовались.

Исторический прогон TASK 13 после ручного Google Trends import: **524 general + 114 PostgreSQL + 25 cache + 44 export = 707 passed, 0 failed, 0 skipped**, сборка всех 19 проектов — 0 warnings/errors. Parser/API/PostgreSQL, replay/conflict/lock expiry, 11-table cleanup, migration compatibility и независимая DI-композиция проверены. Миграция применена к своей dev DB, EF model без pending changes; доказательства — TestResults/search-import-complete-*.trx, search-import-build-verified.log и search-import-summary.json. PowerShell helper проверен синтаксически, реальная пользовательская выгрузка не импортировалась.

Исторический прогон TASK 12 после ускорения Visits: **393 general + 101 PostgreSQL + 25 cache + 44 export = 563 passed, 0 failed, 0 skipped**, сборка всех 19 проектов — 0 warnings/errors. Проверены signed velocity change, history/as-of/expiry/capacity, сохранённые снимки и legacy JSON/CSV. Доказательства — TestResults/acceleration-final-*.trx, acceleration-build.log и acceleration-summary.json. Миграций и новых application dependencies для TASK 12 нет.

Исторический прогон TASK 11 после YouTube-индикаторов: **341 general + 96 PostgreSQL + 25 cache + 40 export = 502 passed, 0 failed, 0 skipped**, сборка всех 19 проектов — 0 warnings/errors. Проверены metadata, legacy migration, недельные пары, полнота корпуса, независимые publication/views-компоненты и сохранённые снимки/экспорт; добавочная migration применена к своей dev DB. Доказательства — TestResults/external-final-*.trx, external-build.log и external-summary.json. Пакеты приложения в TASK 11 не менялись.

Исторический прогон TASK 10 после связей контента и классификации: **423 passed, 0 failed, 0 skipped**; сборка всех проектов без ошибок и предупреждений. Включены 44 matcher, 27 API boundary/status, 16 PostgreSQL write/review, 9 read-side и 2 HTTP/PostgreSQL workflow. Проверена совместимость миграции со старой строкой; добавочный deploy.sql применён к собственной локальной dev DB. Пакеты приложения в TASK 09–10 не менялись; предыдущий аудит 19 проектов с транзитивными зависимостями не обнаружил известных уязвимостей. Исторические прогоны: до TASK 10 — 324 теста, начальный MVP — 290; UnitOnly без базы до v2 — 231.

[Test-ProcessRecovery.ps1](scripts/Test-ProcessRecovery.ps1) — дополнительная проверка на PowerShell 7 с подготовленным локальным PostgreSQL и собранным решением. Скрипт завершает собственный analysis worker во время записи и проверяет восстановление другим процессом, единственность snapshot и независимость API от завершения source-процесса. Для ускорения он сдвигает lease только своего задания в прошлое; итог сохраняется в TestResults/process-smoke.json. Проверка фактически пройдена.

## Состав решения

| Проект | Ответственность |
| --- | --- |
| `Roblox.Trends.Domain` | Чистые инварианты и статистические расчёты. |
| `Roblox.Trends.Contracts` | DTO без зависимостей на transport, Domain и Infrastructure. |
| `Roblox.Trends.Application` | Use cases, порты источников, очереди и хранилищ. |
| `Roblox.Trends.Infrastructure.Persistence` | EF Core/Npgsql, миграции, наблюдения, snapshots, очередь и retention. |
| `Roblox.Trends.Infrastructure.Analysis` | Выборка входных данных, сборка и сохранение объяснимых snapshots. |
| `Roblox.Trends.Adapters.*` | Отдельная сборка на каждый источник; получение и преобразование внешних данных. |
| `Roblox.Trends.Infrastructure.Sources` | Регистрация адаптеров и capabilities. |
| `Roblox.Trends.Infrastructure.Cache` | Redis cache-aside с PostgreSQL visibility-check. |
| `Roblox.Trends.Infrastructure.GoogleDrive` | JSON/CSV, Drive HTTP и persisted export jobs. |
| `RobloxTrendsWebApi` | HTTP API и composition root, namespace `Roblox.Trends.Api`. |
| `Roblox.Trends.Worker` | Один executable с ролями collection, analysis, scheduler, cleanup, export. |
| `tests/` | Unit, contract, HTTP и PostgreSQL integration-проверки. |

Требования: [PROJECT_DESIGN_DOC.md](.agents/references/PROJECT_DESIGN_DOC.md). Принятые решения и компромиссы: [ARCHITECTURE_LOG.md](.agents/references/ARCHITECTURE_LOG.md). Инженерные правила: [INFRASTRUCTURE.md](.agents/references/INFRASTRUCTURE.md).
