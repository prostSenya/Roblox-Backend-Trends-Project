> Сверка 2026-10-20: этот документ задаёт исходный целевой продукт. Фактическое соответствие 126 требований, незавершённые phases/confidence/Opportunity Score/rankings и внешние критерии приёмки перечислены в [матрице](../../reports/2026-10-20-design-conformance.md) и [актуальном roadmap](../../Tasks/ROADMAP_TASKS.md). Инструкция по реализованной логике — [docs/APPLICATION_GUIDE.md](../../docs/APPLICATION_GUIDE.md). Прежние TASK 1–64 закрыты как прежнее ТЗ с сохранением истории; это не доказательство продуктовой готовности. Историческая заметка о клиентском переходе ниже не является приёмкой присутствующих client-исходников.
# Roblox Backend Trends Project

> Актуализация клиентского направления 2026-10-19: по поручению пользователя подготовлен [полный переход на WinForms, TASK 33–39](../../Tasks/TASK_33_WINFORMS_MIGRATION.md), заменяющий позднейший браузерный выбор TASK 21. Этот дизайн-документ описывает целевой продукт; сейчас действует browser discovery UI, новый WinForms-клиент ещё не реализован, часть серверной аналитики остаётся открытой. Подробные экраны/lifecycle/поставка/приёмка — в TASK 33; состояние — в BACKLOG. WinForms-исходники размещаются отдельно от backend-репозитория, API и история сохраняются.

*Единый проектный документ · backend \+ Windows Forms-клиент для Roblox Story и Roblox Trends*

# **Оглавление**

* 1\. Кратко о проекте  
* 2\. Какие технологии используются  
* 3\. Архитектура  
* 4\. Какую проблему решает проект  
* 5\. Пайплайн работы  
* 6\. Источники данных  
* 7\. Аналитическая модель и формулы  
* 8\. REST API  
* 9\. DTO и контракты  
* 10\. Схема данных PostgreSQL  
* 11\. Windows Forms-клиент  
* 12\. Ограничения, риски и принятые решения  
* 13\. Roadmap  
* 14\. Оценка трудозатрат  
* 15\. Критерии качества и приёмки  
* 16\. Справочные материалы и документы

# **1\. Кратко о проекте**

Roblox Backend Trends Project — это backend \+ Windows-клиент для двух исследователей, который собирает объективные сигналы роста Roblox-игр, механик, сеттингов, мемов, хэштегов и контента инфлюенсеров. Система должна считать тренды, находить аномалии и перспективные ниши, но делать это объяснимо: с источниками, периодом, версией алгоритма и степенью уверенности.

Ключевая идея: не выдумывать метрики, не смешивать несопоставимые шкалы, отделять сырые данные от расчётных снимков и честно показывать insufficient\_history, unavailable или manual, если данных или доступа нет.

# **2\. Какие технологии используются**

* Язык и платформа: C\#/.NET 10\.  
* Backend: ASP.NET Core REST API, фоновые C\#-службы, отдельные worker-процессы.  
* Клиент: Windows Forms, MVP, тонкий HttpClient-клиент.  
* Данные: PostgreSQL как основное хранилище прикладных фактов, EF Core/Npgsql, Redis как кэш.  
* Инфраструктура: AdminVPS, отдельные процессы/контейнеры для изоляции адаптеров.  
* Внешние источники: Roblox Creator Hub (create.roblox.com/docs), Rolimon’s (rolimons.com), RoStats (rostats.com), RoMonitor Stats (romonitorstats.com); YouTube Data API, TikTok Creative Center, Google Trends, Яндекс Wordstat; Google Drive API для экспорта.  
* Архитектурные практики: DI, Clean/Onion-подход, адаптеры под каждый источник, идемпотентность, retry/backoff, circuit breaker, checkpoint, telemetry.  
* Тестирование: domain, contracts, integration, process-failure, Redis cache, exports, TTL.

# **3\. Архитектура**

Архитектура — слоистая/чистая, с зависимостями внутрь:

* Roblox.Trends.Domain — сущности, value objects, чистые статистические алгоритмы, правила и фазы.  
* Roblox.Trends.Application / Contracts — use cases, интерфейс ITrendSourceAdapter, DTO, контракты наблюдений.  
* Roblox.Trends.Infrastructure.Persistence — EF Core/Npgsql, запросы, миграции, индексы PostgreSQL.  
* Roblox.Trends.Infrastructure.Cache / GoogleDrive — Redis cache-aside, инвалидация, экспорт в Drive.  
* Roblox.Trends.Adapters.\* — отдельный .csproj на источник: Roblox, YouTube, TikTok, Google Trends, Wordstat.  
* Roblox.Trends.Worker — изолированные задания, расписание, лимиты, повторы, нормализация, очистка по TTL.  
* Roblox.Trends.Api / WinForms — REST API и клиент.  
* Tests — тесты домена, контрактов, интеграции, отказов процессов, кэша, экспорта и TTL.

Ключевой контракт: ITrendSourceAdapter с SourceId, DiscoverAsync, CollectAsync. Адаптер не пишет напрямую в доменные таблицы, а возвращает универсальные наблюдения с sourceId, externalEntityId, entityKind, metricKey, value, unit/scale, окнами времени, регионом, языком, dataQuality, provenance и adapterVersion.

# **4\. Какую проблему решает проект**

Проект решает несколько проблем:

1\. Разрозненность сигналов о трендах Roblox. Нужно собирать данные из Roblox, YouTube, TikTok, поисковых систем и инфлюенсеров в одном месте.

2\. Недостоверность публичных метрик. Для чужих Roblox-игр часто нет DAU/MAU, retention, revenue. Нельзя подставлять оценки вместо фактов.

3\. Смешивание шкал. Просмотры, поисковый интерес и CCU нельзя просто складывать. Нужна нормализация и раздельный учёт.

4\. Поиск перспективных ниш. Не просто «топ-100», а обнаружение молодых игр, механик, сеттингов и комбинаций.

5\. Объяснимость рейтингов. Любой рейтинг должен иметь входной снимок, источник, период, версию алгоритма и confidence.

6\. Отказоустойчивость. Падение TikTok-адаптера не должно останавливать Roblox/YouTube.

7\. Юридические ограничения. Если легального доступа к TikTok нет — система показывает unavailable/manual, а не обходит ограничения.

8\. Retention 45 дней. Все прикладные строки удаляются через 45 суток, Redis не является историей, Google Drive — только экспорт.

# **5\. Пайплайн работы**

Общий поток:

1\. Планировщик на AdminVPS создаёт задания по источникам.

2\. Адаптеры в отдельных worker-процессах выполняют DiscoverAsync и CollectAsync.

3\. Нормализатор/валидатор приводит данные к универсальному контракту наблюдений.

4\. PostgreSQL сохраняет сырые и канонические измерения с provenance и quality.

5\. Статистический движок считает метрики, оценки, фазы, аномалии и снимки.

6\. Redis кэширует производные представления; при очистке PostgreSQL ключи инвалидируются.

7\. ASP.NET Core REST API отдаёт данные WinForms-клиенту.

8\. WinForms показывает таблицы, карточки, фильтры, мастер анализа и графики.

9\. Экспорт по команде клиента создаёт job, формирует CSV/JSON/отчёт и отправляет в Google Drive.

10\. Cleanup-worker удаляет строки старше 45 суток, а API немедленно фильтрует просроченные данные.

# **6\. Источники данных**

## **6.1. Roblox**

* Первичный идентификатор игры — Universe ID; root/start Place ID хранится дополнительно.  
* Базовые метаданные: название, описание, разработчик, ссылки, иконка, дата создания и обновления.  
* Исторические показатели: Visits, CCU/playing, избранное и голосовые сигналы, если доступны публично.  
* **Roblox Creator Hub:** [https\://create.roblox.com/docs](https://create.roblox.com/docs) — официальная документация и каталог Roblox API; выбирать разрешённые методы для конкретных данных об играх.  
* **Rolimon’s:** [https\://rolimons.com](https://rolimons.com) — сторонний сервис; разделы Games/Game Catalog использовать для поиска и сверки сведений об играх при допустимом доступе.  
* **RoStats:** [https\://rostats.com](https://rostats.com) — сторонний источник статистики Roblox; проверять доступные показатели, актуальность и условия использования.  
* **RoMonitor Stats:** [https\://romonitorstats.com](https://romonitorstats.com) — сторонний источник статистики Roblox; сверять определения метрик, историю наблюдений и ограничения доступа.  
* Требование к интеграции: для каждого ресурса проверить наличие и условия API/экспорта, квоты, возможность автоматического сбора и доступность истории. Не считать наличие графика на сайте разрешением на парсинг; фиксировать sourceId, Universe ID, время наблюдения, единицы измерения и provenance.  
* Обнаружение игр: указанные четыре ресурса (в пределах разрешённого доступа), поиск по жанрам/ключевым словам и ручное добавление Universe ID. Пользовательское расширение от 2026-10-24: opt-in последовательный обход новых Universe ID от известного seed с включением CCU=0 и конечным первичным наблюдением 7/14/30 дней; основной мониторинг после достаточного среднего CCU24h>25. Это дополнительный канал без гарантии полного охвата публикаций. Детали и фактическая готовность: [UNIVERSE_SCAN](../../docs/UNIVERSE_SCAN.md), [TASK94](../../Tasks/TASK_94_UNIVERSE_SCAN.md). TTL≤45d сохраняется.
* Критическое правило: Visits \!= уникальные пользователи; DAU/retention/revenue не выдумываются.

## **6.2. YouTube**

* Поля: Video ID, URL, название, описание, теги, дата публикации, канал, длительность.  
* Метрики: просмотры, лайки, комментарии, число новых роликов, число независимых авторов.  
* Сопоставление роликов с Roblox-играми, механиками и темами с признаком уверенности.

## **6.3. TikTok**

* Приоритетный источник — TikTok Creative Center и другие разрешённые каналы доступа.  
* Отслеживаем хэштеги, темы, мемы и ролики, связанные с Roblox и близкими нишами.  
* При отсутствии легального доступа адаптер обязан возвращать unavailable/manual.

## **6.4. Поиск и инфлюенсеры**

* Google Trends и Яндекс Wordstat используются как отдельные шкалы, а не как замена Roblox-метрик.  
* Инфлюенсеры анализируются по охвату, частоте упоминаний, числу независимых авторов и повторяемости темы.  
* Ранний сигнал тренда — не один вирусный пост, а независимое воспроизведение темы в нескольких источниках.

# **7\. Аналитическая модель и формулы**

## **7.1. Основные сущности аналитики**

* Game analytics: прирост Visits, срезы CCU, возраст игры, внешний интерес и confidence.  
* Mechanic/topic analytics: число игр, доля растущих, независимые разработчики, насыщенность и появление новых сочетаний.  
* Opportunity analysis: поиск комбинаций механика \+ сеттинг \+ социальный формат \+ внешний сигнал.

## **7.2. Формулы и веса (конфигурация v1)**

Все кросс-источниковые формулы строятся только после нормализации внутри каждой шкалы. Сырые Visits, CCU, search interest и views не складываются напрямую; сначала переводятся в нормализованные индикаторы с общим диапазоном 0..1, затем агрегируются весами.

* Popularity Score \= 0.40 × norm(CCU) \+ 0.25 × norm(Visits velocity 7d) \+ 0.20 × norm(YouTube activity) \+ 0.10 × norm(Search interest) \+ 0.05 × norm(Influencer breadth).  
* Growth Score \= 0.35 × norm(Visits delta 7d) \+ 0.25 × norm(Acceleration) \+ 0.15 × norm(New content count) \+ 0.15 × norm(Creator breadth growth) \+ 0.10 × norm(Search delta).  
* Opportunity Score \= 0.35 × Growth Score \+ 0.25 × External Interest Score \+ 0.20 × (1 − Competition Score) \+ 0.10 × Freshness Score \+ 0.10 × Confidence Score.

## **7.3. Фазы тренда**

* Emerging — появился ранний сигнал, но истории пока мало.  
* Growing — рост подтверждается минимум двумя сопоставимыми окнами и несколькими независимыми сигналами.  
* Hot — высокие показатели роста и масштаба одновременно.  
* Stable — интерес сохраняется без резкого ускорения.  
* Cooling — метрики замедляются или снижаются.  
* Insufficient history — данных недостаточно для фазы.

## **7.4. Объяснение confidence**

* High — достаточно истории, минимум два независимых источника, нет критических пробелов.  
* Medium — часть истории или один из источников ограничен.  
* Low — сигнал слабый, мало точек или доступ ограничен.  
* Unavailable/manual — автоматический расчёт невозможен.

# **8\. REST API**

| Метод | Маршрут | Назначение | Ответ |
| :---- | :---- | :---- | :---- |
| GET | /api/v1/games | Список игр с фильтрами и пагинацией | PagedResult\<GameListItemDto\> |
| GET | /api/v1/games/{universeId} | Карточка игры | GameDetailsDto |
| GET | /api/v1/mechanics | Рейтинг механик | PagedResult\<MechanicRowDto\> |
| GET | /api/v1/themes | Рейтинг тем/сеттингов | PagedResult\<ThemeRowDto\> |
| POST | /api/v1/analysis/jobs | Создать расчёт/снимок | 202 Accepted \+ JobAcceptedDto |
| GET | /api/v1/analysis/jobs/{jobId} | Статус расчёта | AnalysisJobStatusDto |
| GET | /api/v1/snapshots/{snapshotId} | Результат готового снимка | AnalysisSnapshotDto |
| POST | /api/v1/reports/{reportId}/exports/google-drive | Поставить экспорт в очередь | 202 Accepted \+ ExportJobAcceptedDto |
| GET | /api/v1/exports/{jobId} | Статус экспорта | ExportJobStatusDto |

***Принцип: клиент работает только через REST API. Никаких прямых подключений WinForms к PostgreSQL, Redis или внешним источникам нет.***

# **9\. DTO и контракты**

## **9.1. GameListItemDto**

* universeId: long  
* name: string  
* developerName: string  
* mainMechanic: string?  
* theme: string?  
* visitsDelta7d: decimal?  
* ccuNow: int?  
* popularityScore: decimal?  
* growthScore: decimal?  
* opportunityScore: decimal?  
* phase: string  
* confidence: string

## **9.2. GameDetailsDto**

* game: GameListItemDto  
* classifications: ClassificationDto\[\]  
* observationsSummary: ObservationSummaryDto\[\]  
* relatedVideos: RelatedVideoDto\[\]  
* notes: NoteDto\[\]

## **9.3. AnalysisJobRequestDto**

* periodPreset: string  
* sourceIds: string\[\]  
* regions: string\[\]  
* languages: string\[\]  
* filters: AnalysisFilterDto  
* priority: string

## **9.4. ObservationDto**

* sourceId: string  
* externalEntityId: string  
* entityKind: string  
* metricKey: string  
* value: decimal  
* unitScale: string  
* windowStartUtc: DateTime  
* windowEndUtc: DateTime  
* observedAtUtc: DateTime  
* collectedAtUtc: DateTime  
* region: string?  
* language: string?  
* dataQuality: string  
* provenance: string  
* adapterVersion: string

## **9.5. ExportJobStatusDto**

* jobId: Guid  
* status: queued | running | completed | failed  
* provider: google\_drive  
* fileUrl: string?  
* errorCode: string?  
* errorMessage: string?

# **10\. Схема данных PostgreSQL**

Ниже — базовые прикладные таблицы MVP. Все прикладные строки живут не более 45 суток.

| Таблица | Ключевые поля | Назначение |
| :---- | :---- | :---- |
| games | universe\_id (PK), root\_place\_id, name, developer\_name, created\_at, first\_seen\_at | Справочник обнаруженных Roblox-игр |
| game\_observations | id, universe\_id, metric\_key, value, unit\_scale, observed\_at\_utc, source\_id, provenance | Сырые и нормализованные наблюдения по игре |
| external\_entities | id, source\_id, external\_entity\_id, entity\_kind, title, url | Видео, хэштеги, запросы и другие внешние объекты |
| external\_observations | id, entity\_id, metric\_key, value, observed\_at\_utc, region, language | Наблюдения по внешним объектам |
| classifications | id, target\_kind, target\_id, label\_type, label\_value, confidence, source | Метки механик, тем и социальных форматов |
| analysis\_snapshots | snapshot\_id (PK), algorithm\_version, created\_at\_utc, period\_start\_utc, period\_end\_utc | Снимок расчёта рейтингов |
| snapshot\_rows | id, snapshot\_id, entity\_kind, entity\_id, popularity\_score, growth\_score, opportunity\_score, phase, confidence | Результаты рейтингов в рамках снимка |
| jobs | job\_id (PK), job\_type, status, payload\_json, started\_at\_utc, finished\_at\_utc | Очередь и статус расчётов/экспортов |
| export\_jobs | job\_id (PK), report\_id, provider, file\_url, status, error\_code | Серверные задания экспорта |
| notes | id, target\_kind, target\_id, author, text, created\_at\_utc | Пользовательские заметки исследователей |

***Системные каталоги PostgreSQL и deployment-конфигурация не относятся к прикладным данным и не подпадают под бизнес-ограничение 45 дней.***

# **11\. Windows Forms-клиент**

* Архитектура клиента: MVP, интерфейсы представлений, презентеры, сервис API, модели состояния.  
* Основные экраны: Dashboard, Игры, Механики, Темы/сеттинги, Комбинации, Внешние сигналы, Карточки, Jobs, Reports, Export, Settings.  
* Асинхронность: Task \+ CancellationToken; UI не блокирует message loop.  
* Производительность: серверная пагинация, ограниченные окна графиков, виртуализация DataGridView.  
* Безопасность: секреты провайдеров и ключи остаются только на backend.

# **12\. Ограничения, риски и принятые решения**

* 45-дневный retention и долгосрочные тренды. Принятое решение: текущий MVP фокусируется на short/mid-term trend intelligence. Если позже понадобится многомесячная история, нужна отдельная утверждённая политика архивации.  
* WinForms ограничивает совместную работу. Для текущего состава из двух исследователей это допустимо; совместность обеспечивается общим backend и общими снимками, а не реальным co-authoring.  
* Зависимость от YouTube/TikTok-доступов. Все адаптеры capability-based: система умеет работать частично и обязана явно сообщать unavailable/manual.  
* PostgreSQL — единственный источник истины для прикладных данных. Redis используется только как кэш и никогда не считается источником истины.  
* Redis в целевой конфигурации обязателен как слой производительности, но не обязателен для логической корректности результатов. При его недоступности система может деградировать по скорости, но не должна искажать ответы.  
* Миграции EF Core. Автоматическое опасное применение миграций без контроля не допускается; миграции должны быть версионированы и управляться deployment-процессом.

# **13\. Roadmap**

1\. Foundation (1–2 недели): solution structure, contracts, PostgreSQL schema, jobs, базовый API skeleton.

2\. Roblox source (1–2 недели): discovery игр, наблюдения Visits/CCU, карточки игр, первичный snapshot.

3\. Search & media sources (2–3 недели): Google Trends, Wordstat, YouTube, capability-based TikTok adapter.

4\. Analytics (1–2 недели): нормализация, scoring, фазы, confidence, объяснения.

5\. WinForms MVP (2 недели): таблицы, карточки, фильтры, мастер анализа, jobs, export.

6\. Hardening (1–2 недели): отказоустойчивость, TTL cleanup, acceptance-tests, документация.

# **14\. Критерии качества и приёмки**

1\. Отключение одного источника не останавливает остальные; сбой или повтор задания не создаёт дублей.

2\. Система не выдумывает DAU, retention, revenue и другие непубличные метрики.

3\. Рейтинг, фаза и confidence воспроизводимы на одном и том же snapshot и версии алгоритма.

4\. WinForms работает только через REST API.

5\. Серверный экспорт в Google Drive возвращает jobId, статус и итоговую ссылку либо диагностическую ошибку.

6\. При искусственном старении строк на 46 суток cleanup удаляет их из каждой прикладной таблицы; API не отдаёт просроченные строки.

7\. Для ограниченного источника система показывает unavailable/manual, а не фальшивые данные.

8\. Классификация проходит ручную проверку на репрезентативной выборке.

# **15\. Справочные материалы и документы**

* Roblox developer documentation: https\://create.roblox.com/docs  
* Roblox Cloud API Games: https\://create.roblox.com/docs/cloud/reference/domains/games  
* Roblox Charts Up and Coming: https\://www\.roblox.com/charts/up-and-coming  
* YouTube Data API: https\://developers.google.com/youtube/v3  
* TikTok developer platform: https\://developers.tiktok.com  
* TikTok Creative Center: https\://ads.tiktok.com/creative/creativeCenter/trends/hashtag  
* Google Trends: https\://trends.google.com  
* Яндекс Wordstat: https\://wordstat.yandex.ru  
* Rolimon’s: https\://rolimons.com  
* RoMonitor Stats: https\://romonitorstats.com  
* RoStats: https\://rostats.com  
* AdminVPS: https\://adminvps.ru/  
* Исходный документ Roblox Trends: https\://docs.google.com/document/d/1f9Ij1JoESmJ1xH4I489XQuXjazADaxOneYdnRX6eZII/edit  
* Исходный документ Roblox Story: https\://docs.google.com/document/d/1iste6CQCm16Ag4lunpk8O1QJWl1OpJ20/edit
