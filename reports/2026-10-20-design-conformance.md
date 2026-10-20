# Соответствие исходному backend-дизайну — 2026-10-20

**Итоговая сверка TASK 68.** Аудит, очистка и финальные проверки завершены: build 0 ошибок/предупреждений, backend 1058/1058, client contracts 14/14 и process crash/reclaim smoke. [Команды/доказательства](2026-10-20-final-verification.md). Матрица показывает факты реализации и открытые требования; local tests не заменяют production/live/expert приёмку. Основной источник — [PROJECT_DESIGN_DOC.md](../.agents/references/PROJECT_DESIGN_DOC.md), фактические разделы 1–14; старое оглавление содержит иную нумерацию.

Статусы: **реализовано** — есть конкретный локальный путь выполнения; **частично** — есть рабочая часть и явный остаток; **не реализовано** — требуемый результат отсутствует; **нужна внешняя приёмка** — код/тестовый seam не доказывают работу реального сервиса/процесса или экспертное качество; **вне backend** — реализация относится к внешнему клиенту. В графе «проверки» перечислено релевантное покрытие, а не новый результат прогона. Слово «есть» не означает «прошло финальную проверку».

Исходный продукт и поздние расширения разделены. Retained discovery frontier, six-hour monitoring, research triage/lifecycle/feed, локальная UI/launcher диагностика, process supervisor, heartbeat/events/alerts не превращаются в дополнительные обязательные продуктовые требования этого аудита. Если такой код хранит прикладные данные или публикует факты, исходные инварианты truthful data/retention всё равно применяются.

## Разделы 1–5: цель, технологии, архитектура и поток

| ID / требование | Статус | Конкретная реализация и проверки | Остаток |
| --- | --- | --- | --- |
| 1.1 Сбор сигналов Roblox, механик, сеттингов, мемов, хэштегов, инфлюенсеров для двух исследователей | частично | [Sources DI], [Roblox adapter], [YouTube adapter], [Classification store]; [Source tests], [YouTube tests], [Classification tests] | Roblox/YouTube и manual Google Trends есть; автоматический TikTok/Wordstat и полная предметная таксономия отсутствуют. |
| 1.2 Тренды, аномалии, перспективные ниши | частично | [Snapshot builder], [Growth], [Label aggregates], [Pairs], [Opportunity triage]; [Analytics tests], [Growth tests] | Исходные phases/confidence/opportunity/anomaly model не завершены; draft Roblox-only эвристики это не заменяют. |
| 1.3 Источник, период, algorithmVersion, confidence и объяснимость | частично | [Analysis handler], [Snapshot store], [Snapshot builder]; [Replay test], [Analysis PG tests], [Composition tests] | Вход/версия/evidence сохраняются; числовой confidence и его качественная оценка остаются заглушкой low. |
| 1.4 Не выдумывать данные, не смешивать шкалы, отделять raw и snapshot, явно показывать unavailable/manual/insufficient_history | реализовано | [Domain scoring], [Normalizer], [Snapshot builder], [Sources DI]; [Analytics tests], [Source tests], [Snapshot tests] | Репрезентативность выборки не доказывается наличием объяснения; новые regression-тесты каталога включены в текущий ТЗ. |
| 2.1 C#/.NET 10, ASP.NET Core REST, фоновые C# workers | реализовано | [Build settings], [API startup], [Worker startup]; solution build и [API PG tests] | Пакеты/SDK проверяются фактическим build; исторические результаты не заменяют текущий. |
| 2.2 PostgreSQL/EF Core/Npgsql как факты, Redis как кэш | реализовано | [PostgreSQL model], [Persistence DI], [Cache DI]; [Persistence tests], [Cache tests] | Реальный Redis и целевая конфигурация требуют отдельной приёмки. |
| 2.3 Windows Forms/MVP/HttpClient | вне backend | Серверная граница [REST API], [Contracts]; [Contract tests], [API PG tests] | Клиентские исходники и визуальная приёмка вне этого репозитория/ТЗ. |
| 2.4 AdminVPS и процессы/контейнеры источников | нужна внешняя приёмка | [Worker startup], [Worker loop], [Process recovery script] | Наличие ролей и локальных скриптов не подтверждает deployment на AdminVPS или устойчивую топологию. |
| 2.5 Названные Roblox/YouTube/TikTok/Google Trends/Wordstat/Drive источники | частично | [Sources DI], [Roblox adapter], [YouTube adapter], [Search import], [Drive client] | Сторонние Roblox-ресурсы, TikTok/Wordstat автоматизация и права/квоты требуют проверки; manual fallback выполнен. |
| 2.6 DI, Clean/Onion, отдельные адаптеры | реализовано | [API startup], [Worker startup], [Persistence DI], [Sources DI], [Adapter port] | Архитектурный выбор соответствует исходному документу; дополнительный универсальный framework не требуется. |
| 2.7 Идемпотентность, retry/backoff, checkpoint | реализовано | [Job queue], [Observation store], [Roblox adapter], [YouTube adapter], [Drive handler]; [Persistence tests], [Drive tests] | Real quota/timeout/restart приёмка остаётся отдельной. |
| 2.8 Circuit breaker и telemetry | частично | [Worker loop], [Sources DI], [Monitoring events migration]; [Source tests], [Monitoring retention tests] | Есть таймауты, bounded retries, throttle/budget, ILogger и поздняя диагностика; полноценный per-source circuit breaker/эксплуатационный telemetry backend не подтверждены. |
| 2.9 Domain/contracts/integration/process/cache/export/TTL testing | частично | [Analytics tests], [Contract tests], [Persistence tests], [Cache tests], [Drive tests], [Process recovery script] | Fake cache/HTTP не проверяет реальный Redis/Drive; process script не равен новому запуску. |
| 3.1 Pure Domain: value objects, инварианты, расчёты и фазы | частично | [Domain scoring], [Normalizer], [Temporal policy]; [Domain tests], [Analytics tests] | Фазы исходной cross-source модели ещё не реализованы. |
| 3.2 Application/Contracts: use cases, ITrendSourceAdapter, DTO | реализовано | [Adapter port], [Contracts], [Analysis input]; [Contract tests], [API tests] | Совместимость дополнительных optional полей проверять с внешним клиентом. |
| 3.3 Persistence: EF/Npgsql/queries/migrations/indexes | реализовано | [PostgreSQL model], [Persistence DI], [Migrations]; [Persistence tests] | Необратимая production migration в этот ТЗ не входит. |
| 3.4 Cache/GoogleDrive infrastructure через application ports | реализовано | [Cache DI], [Snapshot store], [Export jobs], [Drive handler]; [Cache tests], [Export PG tests] | Реальные сервисы требуют отдельной проверки. |
| 3.5 Отдельный .csproj для пяти адаптеров | реализовано | [Sources DI], [Source projects]; [Source tests], [YouTube tests] | Project boundary не доказывает process isolation. |
| 3.6 Worker: isolated jobs, schedule, limits, recovery, normalization, TTL | реализовано | [Worker startup], [Worker loop], [Job queue], [Cleanup]; [Persistence tests], [Automatic monitoring tests] | Локальный crash/reclaim и остановка idle source подтверждены process smoke; целевые VPS/квоты/live provider остаются отдельной приёмкой. |
| 3.7 Adapter возвращает source/entity/metric/value/unit/window/timestamps/scope/quality/provenance/version и не пишет domain tables | реализовано | [Adapter port], [Observation contract], [Roblox adapter], [YouTube adapter], [Observation store]; [Source tests], [External collection tests] | Универсальный storage-контракт не заменяет валидность конкретной метрики в read model. |
| 4.1 Единая картина разрозненных внешних сигналов | частично | [Snapshot builder], [YouTube indicators], [Search builder]; [Composition tests], [Search PG tests] | TikTok/Wordstat unavailable/manual; coverage и независимость ограничены. |
| 4.2 Не подменять непубличные DAU/MAU/retention/revenue оценками | реализовано | [Roblox adapter] пишет visits/ccu/favorites; [Source tests] | Visits не являются unique users. |
| 4.3 Нормализация разнородных шкал | реализовано | [Normalizer], [Snapshot builder]; [Analytics tests], [Snapshot tests] | Min–max сравним только внутри выбранного cohort. |
| 4.4 Молодые игры, механики/сеттинги/комбинации вместо простого топа | частично | [Growth], [Label aggregates], [Pairs], [Opportunity triage]; [Growth tests] | Полная competition/social-format/external independent-signal модель отсутствует. |
| 4.5 Объяснение каждого рейтинга через снимок/версию/источник/период/confidence | частично | [Analysis handler], [Snapshot store], [Replay test] | Базовые mechanic/theme routes пока каталог, confidence низкий постоянно; draft live read models имеют собственный scope, не immutable snapshot. |
| 4.6 Отказ одного источника не останавливает остальные | нужна внешняя приёмка | [Worker startup], [Worker loop]; [API PG tests] SourceFailureHasDiagnosticStatusWhileIndependentAnalysisCompletes; [Process recovery script] | In-process/fake-сценарий не подтверждает реальное падение source-процесса в deployment. |
| 4.7 Ограниченный TikTok сообщает manual/unavailable | реализовано | [Sources DI], [Source projects]; [Source tests] | Наличие public веб-страницы не даёт разрешения на scraping. |
| 4.8 45 дней, PostgreSQL истина, Redis не история, Drive экспорт | частично | [PostgreSQL model], [Cleanup], [Snapshot store], [Cache tests], [Persistence tests], [Monitoring retention tests] | Нужна явная ADR-классификация двух singleton control rows; Drive/backups/logs policy отдельно. |
| 5.1 Scheduler создаёт задания по источникам на AdminVPS | частично | [Worker loop], [Job queue]; [Automatic monitoring tests] | Локальное расписание есть; AdminVPS не принимался, не каждый источник имеет автоматическую cadence. |
| 5.2 Отдельные worker processes вызывают Discover/Collect | нужна внешняя приёмка | [Worker startup], [Collection handler], [Adapter port]; [API PG tests], [Process recovery script] | Фактическая process topology вне текущего тестового seam. |
| 5.3 Валидация/нормализация observation | реализовано | [Collection handler], [Observation store], [External store]; [Persistence tests], [External collection tests] | Не объявляет произвольный source fact пригодным для любой аналитики. |
| 5.4 PostgreSQL raw/canonical facts + provenance/quality | реализовано | [PostgreSQL model], [Observation store], [External store]; [Persistence tests] | Нормализованные score indicators хранятся в snapshot evidence, raw факты не переписываются. |
| 5.5 Движок: метрики, scores, phases, anomalies, snapshots | частично | [Snapshot builder], [Analysis handler]; [Snapshot tests], [Replay test] | Scores частично complete; фазы/confidence/competition/anomalies не закончены. |
| 5.6 Redis cache и invalidation после cleanup | частично | [Cache store], [Cache DI]; [Cache tests] | Cache hit проверяет авторитетный expiry/наличие PostgreSQL, поэтому удалённое скрывается даже при оставшемся ключе; purge всех ключей при cleanup не реализован, TTL ограничен. Real Redis не принимался. |
| 5.7 REST для клиента | реализовано | [REST API], [API startup]; [API PG tests], [API tests] | Доступ к БД/провайдерам остаётся на сервере. |
| 5.8 WinForms tables/cards/filters/wizard/charts | вне backend | [REST API], [Contracts] | Реализация UI не входит в backend-ТЗ. |
| 5.9 Job → CSV/JSON/report → Drive | частично | [Export jobs], [Drive handler], [Export file]; [Drive tests], [Export PG tests] | reportId=snapshotId по ADR-0004; реальные credentials/upload/token lifecycle не принимались. PDF/новый report builder исходный контракт не требует явно. |
| 5.10 Cleanup >45d и immediate API visibility | частично | [Cleanup], [PostgreSQL model], [Cache store]; [Persistence tests], [Monitoring retention tests], [API PG tests] | Base/retained tables покрываются; singleton scope нуждается в решении, финальный прогон ещё не приложен. |

## Раздел 6: источники и доступные данные

| ID / требование | Статус | Конкретная реализация и проверки | Остаток |
| --- | --- | --- | --- |
| 6.1.1 Universe ID главный, root/start Place ID дополнительный | реализовано | [Roblox adapter], [Game entity], [Domain tests], [Source tests] | Universe и Place не взаимозаменяемы. |
| 6.1.2 Название/описание/разработчик/creation date | реализовано | [Roblox adapter], [Game entity], [Observation store]; [Source tests], [Classification tests] | Репрезентативность и свежесть реальных metadata требуют приёмки. |
| 6.1.3 Ссылки/иконка/update date | частично | [Roblox adapter] возвращает URL и UpdatedAtUtc в SourceEntity; [Game entity] их не хранит | RootPlaceId позволяет восстановить ссылку; retained icon/update metadata в GameRow нет. Нужен явный API/storage contract и meaningful integration test. |
| 6.1.4 Visits/CCU/favorites и votes при public availability | частично | [Roblox adapter], [Observation store]; [Source tests], [Catalog regression tests] | Visits/CCU/favorites есть; votes не собираются. Проверить public availability/квоты перед расширением; непубличное не выдумывать. |
| 6.1.5 Roblox Creator Hub/официальные API | нужна внешняя приёмка | [Roblox adapter] использует games.roblox.com; [Source tests] offline HTTP | Условия методов, текущая схема/квоты и sustained operation требуют live/terms gate. |
| 6.1.6 Rolimon’s Game Catalog | не реализовано | В [Sources DI] нет отдельного интеграционного пути | Сначала разрешённый API/export, provenance/quotas/history; отсутствие scraping честнее вымышленной интеграции. |
| 6.1.7 RoStats | не реализовано | [Sources DI], [Source projects] | Доступ/метрики/история не подтверждены. |
| 6.1.8 RoMonitor Stats | не реализовано | [Sources DI], [Source projects] | Доступ/определения/история не подтверждены. |
| 6.1.9 По каждому ресурсу проверить API/export/условия/квоты/history и сохранять sourceId/id/time/unit/provenance | частично | [Observation contract], [Observation store], [Roblox adapter]; [Persistence tests] | Provenance model есть; внешняя проверка прав/квот всех ресурсов отсутствует. |
| 6.1.10 Discovery по четырём ресурсам, жанрам, keyword и manual Universe ID | частично | [Roblox adapter], [Discovery sources], [Collection handler]; [Source tests], [Discovery tests] | Official explicit IDs и Charts/genre пути есть; keyword/Recommendations/developer — поздние opt-in bounded расширения, сторонние три ресурса отсутствуют. |
| 6.1.11 Visits ≠ unique users; не выдумывать DAU/retention/revenue | реализовано | [Roblox adapter], [Observation contract]; [Source tests] | Ограничение должно оставаться в пользовательской инструкции. |
| 6.2.1 YouTube Video ID/URL/title/publication/channel | реализовано | [YouTube adapter], [External entity], [External store]; [YouTube tests], [External metadata tests] | Реальный API key/quota/live mapping не принимались. |
| 6.2.2 YouTube description/tags/duration | не реализовано | [YouTube adapter] VideoData и [External entity] не сохраняют эти поля | Добавлять только при определённом use case/контракте; исходное metadata-требование остаётся в roadmap. |
| 6.2.3 Views/likes/comments/new content count | реализовано | [YouTube adapter], [YouTube indicators]; [YouTube tests], [Indicator tests], [External collection tests] | New count относится к известному tracked corpus, не ко всему YouTube. |
| 6.2.4 Число независимых авторов | частично | [YouTube indicators] считает channel IDs; [Indicator tests] | ID канала не доказывает независимого человека/автора; confidence не может считать это доказательством независимости. |
| 6.2.5 Связи videos→games/mechanics/themes с уверенностью | частично | [Classification store], [Title matcher], [Catalog]; [Classification tests], [Classified reads tests] | Game links/labels и manual review есть; taxonomy/precision/recall требуют репрезентативной оценки, автоматический перенос не реализован. |
| 6.3.1 TikTok Creative Center/разрешённый доступ | нужна внешняя приёмка | [TikTok adapter], [Sources DI]; [Source tests] | Разрешённая автоматизация не настроена; safe manual capability уже есть. |
| 6.3.2 TikTok hashtags/topics/memes/videos | не реализовано | [TikTok adapter] возвращает manual без fake observations; [Source tests] | Полноценный сбор/ручной импорт и mapping этого корпуса отсутствуют. |
| 6.3.3 Без доступа → unavailable/manual | реализовано | [Sources DI], [Source tests] | Это корректная деградация, но не доказательство полного охвата источника. |
| 6.4.1 Google Trends как отдельная шкала | реализовано | [Search import], [Search builder], [Snapshot builder]; [Search tests], [Search PG tests], [Composition tests] | Manual, один explicit import 1–8 mappings; не абсолютный search volume. |
| 6.4.2 Яндекс Wordstat как отдельная шкала | частично | [Sources DI], [Wordstat adapter]; [Source tests] | Честная manual capability; данных/import/scoring нет. |
| 6.4.3 Influencer reach/mention frequency/independent authors/repetition | частично | [YouTube indicators], [Domain scoring]; [Indicator tests] | Tracked views/publications/channel breadth доступны; авторская независимость и полная cross-platform frequency/repetition отсутствуют. |
| 6.4.4 Ранний тренд — независимое воспроизведение нескольких источников | не реализовано | [Snapshot builder] прямо сообщает external_interest_does_not_establish_independent_sources; [Composition tests] | Сумма normalized YouTube+manual Search не доказывает независимость, draft Roblox-only early signals не закрывают это условие. |

## Раздел 7: аналитическая модель

| ID / требование | Статус | Конкретная реализация и проверки | Остаток |
| --- | --- | --- | --- |
| 7.1.1 Game: Visits growth, CCU slices, age, external interest, confidence | частично | [Snapshot builder], [Growth], [Game entity]; [Snapshot tests], [Composition tests], [Growth tests] | Возраст доступен через creation metadata; calibrated confidence отсутствует, каталог не показывает snapshot score. |
| 7.1.2 Mechanic/topic: counts/rising share | реализовано | [Label reader], [Label aggregates]; [Classified reads tests] проверяет catalog counts; [Growth tests] — исходные окна | Прямое покрытие LabelTrendAggregator/Reader не обнаружено. Текущий accepted membership; historical reconstruction не равен историческому решению классификатора. |
| 7.1.3 Mechanic/topic: independent developers/saturation/new combinations | частично | [Pairs], [Opportunity triage], [Label reader] | Display names — слабый proxy, saturation/competition model нет. |
| 7.1.4 Mechanic+setting+social format+external signal opportunities | частично | [Pairs], [Opportunity triage], [Classification store] | Есть mechanic×theme research-only paths; social-format taxonomy и исходный cross-source opportunity отсутствуют. |
| 7.2.1 Каждую сырую шкалу нормализовать 0..1 до cross-source aggregation | реализовано | [Normalizer], [Snapshot builder]; [Analytics tests], [Snapshot tests] | Single/constant cohort=null согласно ADR-0003; сравнение across cohorts невалидно без отдельной policy. |
| 7.2.2 Popularity = .40 CCU+.25 Visits velocity7d+.20 YT+.10 search+.05 breadth | реализовано | [Domain scoring], [Snapshot builder]; [Analytics tests], [Composition tests], [Search PG tests], [Replay test] | Ненулевой результат требует полного набора пригодных normalized inputs; manual scope влияет на доступность. |
| 7.2.3 Growth = .35 Visits delta7d+.25 acceleration+.15 content+.15 breadth growth+.10 search delta | реализовано | [Domain scoring], [Acceleration], [Snapshot builder]; [Analytics tests], [Acceleration tests], [Composition tests], [Replay test] | Реальный baseline и истории обязательны; отсутствие history не ноль. |
| 7.2.4 Opportunity = .35 growth+.25 external+.20(1−competition)+.10 freshness+.10 confidence | частично | [Domain scoring] формула есть; [Snapshot builder] передаёт три null; [Analytics tests], [Composition tests] | Рабочий OpportunityScore всегда null. Нужны определения/калибровка competition/freshness/confidence. |
| 7.3 Emerging, Growing, Hot, Stable, Cooling | не реализовано | [Snapshot builder] всегда phase=insufficient_history; [Snapshot tests], [Composition tests] показывают честную заглушку | Ни одна из пяти содержательных фаз не достигается; thresholds/independent signals не определены. |
| 7.3 Insufficient history при недостатке истории | частично | [Snapshot builder], [Snapshot tests] | Присутствует, но выставляется и при достаточной истории, так как phase policy нет. |
| 7.4 High: история+2 независимых sources+нет critical gaps | не реализовано | [Snapshot builder], [Composition tests] | История/quality evidence есть, правила high и независимость источников не завершены. |
| 7.4 Medium: ограничен один источник/часть истории | не реализовано | [Snapshot builder], [Composition tests] | Всегда low; нужен calibrated rule. |
| 7.4 Low: слабый сигнал/мало точек/ограничен доступ | частично | [Snapshot builder], [Snapshot tests] | Возвращается low для любого входа, поэтому не является динамической оценкой confidence. |
| 7.4 Unavailable/manual при невозможности расчёта | частично | [Sources DI], [Search builder], [Snapshot builder]; [Source tests], [Search tests] | Capability/причины manual/unavailable сохранены, но итоговый game confidence не переходит в эти состояния. |

## Разделы 8–9: REST и контрактные поля

| ID / требование | Статус | Конкретная реализация и проверки | Остаток |
| --- | --- | --- | --- |
| 8 GET /api/v1/games → PagedResult<GameListItemDto>, filters/pagination | реализовано | [REST API], [Catalog]; [API PG tests], [Classified reads tests], [Catalog regression tests] | Scores/delta в live catalog не являются snapshot ranking; достоверность CcuNow подтверждена 39 PostgreSQL regression cases. |
| 8 GET /api/v1/games/{universeId} → GameDetailsDto | реализовано | [REST API], [Catalog]; [Persistence tests], [Classified reads tests], [Catalog regression tests] | Bounded summaries/related content; source/scope/time validation текущего CCU исправлена и проверена. |
| 8 GET /api/v1/mechanics → рейтинг | частично | [REST API], [Catalog]; [Classified reads tests], [API PG tests] | Это alphabetic label counts, scores/phase/confidence — заглушки. |
| 8 GET /api/v1/themes → рейтинг | частично | [REST API], [Catalog]; [Classified reads tests], [API PG tests] | Аналогично mechanic; advanced draft routes не заменяют контракт. |
| 8 POST /api/v1/analysis/jobs → 202+JobAcceptedDto | реализовано | [REST API], [Analysis jobs], [Job queue]; [API PG tests], [Analysis PG tests] | Неподдержанные options не принимаются фиктивно. |
| 8 GET /api/v1/analysis/jobs/{jobId} → AnalysisJobStatusDto | реализовано | [REST API], [Analysis jobs]; [API PG tests], [Analysis PG tests] | Expired job скрыт; status не доказывает полноценную аналитику при placeholder components. |
| 8 GET /api/v1/snapshots/{snapshotId} → AnalysisSnapshotDto | реализовано | [REST API], [Snapshot store], [Cache store]; [Replay test], [API PG tests], [Cache tests] | Snapshot immutable и ограничен expiry inputs. |
| 8 POST /api/v1/reports/{reportId}/exports/google-drive → 202+ExportJobAcceptedDto | реализовано | [REST API], [Export jobs]; [Export PG tests], [Drive tests] | Без credentials — safe unavailable; reportId=snapshotId. |
| 8 GET /api/v1/exports/{jobId} → ExportJobStatusDto | реализовано | [REST API], [Export jobs]; [Export PG tests] | Ссылка только committed completion; реальный Drive отдельно. |
| 8 Только REST между клиентом и backend; без прямого клиентского PG/Redis/provider | вне backend | [REST API], [API startup], [Contract tests] | Backend предоставляет нужную границу; фактический WinForms integration нужно принять в его проекте. |
| 9.1 GameListItemDto: universeId/name/developerName/mainMechanic/theme/visitsDelta7d/ccuNow/popularityScore/growthScore/opportunityScore/phase/confidence и nullability | реализовано | [Game list DTO], [Catalog], [Snapshot builder]; [Contract tests], [Composition tests] | Shape есть; наличие nullable поля не доказывает завершения соответствующей вычислительной функции. |
| 9.2 GameDetailsDto: game/classifications/observationsSummary/relatedVideos/notes | реализовано | [Game details DTO], [Catalog]; [Persistence tests], [Classified reads tests], [Contract tests] | Чтение notes есть; исходный раздел не задаёт отдельные note write endpoints. |
| 9.3 AnalysisJobRequestDto: periodPreset/sourceIds/regions/languages/filters/priority | реализовано | [Analysis request DTO], [Analysis jobs], [Analysis reader]; [Analysis PG tests], [API tests] | Только поддержанные presets/scopes; optional GoogleTrendsImportId расширяет совместимо. |
| 9.4 ObservationDto: sourceId/externalEntityId/entityKind/metricKey/decimal value/unitScale/windowStart/windowEnd/observed/collected/region/language/dataQuality/provenance/adapterVersion | реализовано | [Observation contract], [Observation store]; [Contract tests], [Persistence tests], [External collection tests] | Quality и provenance не отбрасываются ради вычислимого score. |
| 9.5 ExportJobStatusDto: jobId/status queued-running-completed-failed/provider=google_drive/fileUrl/errorCode/errorMessage | реализовано | [Export status DTO], [Export jobs], [Job queue]; [Contract tests], [Export PG tests] | Retry возвращает queued; ошибки safe, URL доступен после completion. |

## Раздел 10: PostgreSQL и retention

| ID / таблица и назначение | Статус | Конкретная реализация и проверки | Остаток |
| --- | --- | --- | --- |
| 10 games (Universe PK/root place/name/developer/created/firstSeen) | реализовано | [Game entity], [PostgreSQL model], [Observation store]; [Persistence tests] | Icon/update metadata отсутствуют, см. 6.1.3. |
| 10 game_observations (metric/value/unit/time/source/provenance) | реализовано | [PostgreSQL model], [Observation store]; [Persistence tests], [Catalog regression tests] | Semantic identity включает окно/scope; payload mismatch не перезаписывается silently. |
| 10 external_entities (source/external id/kind/title/url) | реализовано | [External entity], [External store]; [External metadata tests] | Metadata subset ограничен, см. YouTube/TikTok/Wordstat. |
| 10 external_observations (entity/metric/value/time/region/language) | реализовано | [PostgreSQL model], [External store]; [External collection tests], [Persistence tests] | Scope/query и expiry применяются на сервере. |
| 10 classifications (target/label/confidence/source) | частично | [Classification store], [PostgreSQL model]; [Classification tests], [Classified reads tests] | Mechanic/theme/game_link реализованы; social-format vocabulary/workflow не определены. |
| 10 analysis_snapshots (version/created/period) | реализовано | [Snapshot store], [Analysis handler]; [Analysis PG tests], [Replay test] | Full input/explanation есть дополнительно к базовым полям. |
| 10 snapshot_rows (game rankings/scores/phase/confidence) | реализовано | [Snapshot store], [PostgreSQL model]; [Analysis PG tests], [Persistence tests] | Пишется, но production ranking readers из неё не обнаружены; не удалять исходную таблицу без осознанного решения. |
| 10 jobs (type/status/payload/start/finish) | реализовано | [Job queue], [PostgreSQL model]; [Persistence tests] | Lease/fence/recovery/attempt budget реализованы дополнительно. |
| 10 export_jobs (report/provider/url/status/error) | реализовано | [Export jobs], [PostgreSQL model]; [Export PG tests] | API status берётся из authoritative jobs join, не устаревшего export.Status. |
| 10 notes (target/author/text/created) | реализовано | [PostgreSQL model], [Catalog]; [Persistence tests] | Server API контракт описывает чтение; collaboration/авторизация отдельно. |
| 10 Все прикладные строки ≤45d; PostgreSQL catalogs/deployment config исключены | частично | [PostgreSQL model], [Cleanup], [Monitoring retention tests], [Persistence tests] | См. singleton ambiguity ниже. Наличие expires_at столбца само по себе не доказывает, что update не продлевает жизнь строки. |

## Разделы 11–14: границы, roadmap и приёмка

| ID / требование | Статус | Конкретная реализация и проверки | Остаток |
| --- | --- | --- | --- |
| 11 MVP/views/presenters/API service/state models | вне backend | [REST API], [Contracts] | Внешний WinForms проект. |
| 11 Dashboard/Games/Mechanics/Themes/Combinations/External/Card/Jobs/Reports/Export/Settings | вне backend | Backend предоставляет [REST API] и дополнительные read paths | Наличие маршрута не является приёмкой экрана. |
| 11 Task+CancellationToken, UI не блокируется | вне backend | Backend async/CT: [REST API], [Worker loop], [Adapter port]; [Drive tests] cancellation | WinForms message loop и presenters проверяются во внешнем проекте. |
| 11 Server pagination/bounded graphs/DataGridView virtualization | частично | [REST API], [Catalog], [Growth]; [API PG tests], [Persistence tests] | Server bounds есть; клиентская virtualization вне backend. |
| 11 Provider keys/secrets только на backend | реализовано | [API startup], [Sources DI], [Drive client]; [YouTube tests], [Drive tests] | Production secret store/rotation/access policy требует эксплуатационного решения. |
| 12 Short/mid-term в 45d; длинный архив только отдельной политикой | реализовано | [Cleanup], [PostgreSQL model]; [Persistence tests], [Monitoring retention tests] | Не вводить несанкционированный архив в Redis/Drive. |
| 12 Два исследователя используют общий backend/snapshots без co-authoring | частично | [Snapshot store], [REST API], [Classification store]; [Analysis PG tests], [Classification tests] | Общие данные есть; remote authentication/authorization и реальный клиент не приняты. |
| 12 Capability-based частичная работа YouTube/TikTok | реализовано | [Sources DI], [Source projects]; [Source tests], [API PG tests] | Configured capability не доказывает текущую доступность провайдера. |
| 12 PostgreSQL единственный источник истины, Redis recomputable | реализовано | [Cache store], [Snapshot store]; [Cache tests] | Cache hit не скрывает ошибку PG visibility, не служит архивом. |
| 12 Redis обязателен в целевой конфигурации; outage меняет скорость, не данные | нужна внешняя приёмка | [Cache DI], [Cache store]; [Cache tests] проверяют fake outage/expiry/concurrency limiter | Подключение Redis опционально локально; реальный Redis outage/recovery/load ещё проверить. |
| 12 Versioned EF migrations, без опасного auto-apply | частично | [Migrations], [API startup], [Worker startup] не вызывают Migrate; [Persistence tests] | Локальный release/deployment migration tooling требует отдельной проверки backup/rollback/контроля; не считать SQL bundle безопасным deployment сам по себе. |
| 13.1 Foundation: solution/contracts/PG/jobs/API | реализовано | [Build settings], [Contracts], [PostgreSQL model], [Job queue], [REST API]; [Persistence tests], [API PG tests] | Текущий build/test подтвердить финально. |
| 13.2 Roblox source: discovery/Visits/CCU/cards/first snapshot | реализовано | [Roblox adapter], [Collection handler], [Snapshot builder], [Catalog]; [Source tests], [API PG tests] | Полный список metadata/источников и реальный sustained operation ещё не закрыт. |
| 13.3 Search/media: Google Trends/Wordstat/YouTube/capability TikTok | частично | [Sources DI], [Search import], [YouTube adapter]; [Source tests], [Search PG tests] | Wordstat/TikTok лишь manual capability; YouTube/Drive live credentials отдельный gate. |
| 13.4 Analytics: normalization/scoring/phases/confidence/explanations | частично | [Domain scoring], [Snapshot builder]; [Analytics tests], [Composition tests], [Replay test] | Phases/confidence/opportunity отсутствуют; нужны product definitions и representative calibration. |
| 13.5 WinForms MVP | вне backend | [Contracts], [REST API] — внешняя граница | Не расширяет текущий ТЗ до реализации клиента. |
| 13.6 Hardening: resilience/TTL/acceptance/docs | частично | [Persistence tests], [Monitoring retention tests], [Cache tests], [Drive tests], [Process recovery script] | Финальный прогон, реальные Redis/process/Drive/source приёмки и пользовательская документация не должны смешиваться. Оценки недель в дизайне не являются новым обещанием срока. |
| 14.1 Отказ одного источника, повторы/crash без дублей | частично | [Persistence tests] concurrent claims/duplicate ingestion/recovery, [API PG tests] failure isolation, [Process recovery script] | Реальные API/analysis/idle collection процессы на disposable DB: crash при blocked INSERT, attempt2/snapshot1, source stop не мешает API/второму анализу; внешняя сеть не использовалась. |
| 14.2 Не выдумывать непубличные метрики | реализовано | [Roblox adapter], [Domain scoring], [Source tests] | Visits/CCU/view count не утверждают DAU/retention/revenue. |
| 14.3 Рейтинг/phase/confidence воспроизводимы для snapshot+version | частично | [Analysis handler], [Snapshot store], [Replay test], [Snapshot tests] | Replay из InputsJson после live mutations прошёл; постоянные phases/confidence воспроизводимы, но не выполняют функциональные требования 7.3–7.4. |
| 14.4 WinForms только REST | вне backend | [REST API], [Contract tests] | Приёмка внешнего клиента отдельно. |
| 14.5 Drive jobId/status/link или diagnostic | нужна внешняя приёмка | [Export jobs], [Drive handler]; [Export PG tests], [Drive tests] | Fake upload и реальная PG queue не подтверждают реальный Drive upload/permissions/token refresh. |
| 14.6 46d aging в каждой application table → physical cleanup и API hidden | частично | [Cleanup], [Persistence tests], [Monitoring retention tests], [API PG tests], [Cache tests] | Основные retention и новые monitoring aging/visibility/cleanup tests прошли; pulse/stop expiry фиксирован. Два non-retained singletons требуют ADR; полной приёмки всех application tables не заявляем. |
| 14.7 Ограниченный source показывает manual/unavailable | реализовано | [Sources DI], [Source tests], [API tests] | Отсутствующие credentials не создают фиктивный accepted job. |
| 14.8 Репрезентативная ручная приёмка классификации | нужна внешняя приёмка | [Title matcher], [Classification store]; [Classification tests], [Classified reads tests] | Review workflow реализован; размеченной экспертами репрезентативной выборки с критериями качества нет. |

## Неоднозначность singleton state и ADR

Два application-owned объекта не имеют expires_at/retention и не входят в Cleanup: `scheduler_control` ([миграция](../src/Roblox.Trends.Infrastructure.Persistence/Migrations/20261019233000_SchedulerControl.cs)) хранит переключатели/revision/updatedAt; `monitoring_event_clock` ([Monitoring events migration]) хранит commit-ordered counter. Это не PostgreSQL system catalogs; автоматически относить их к разрешённой deployment configuration нельзя. У первого состояния возможна трактовка как deployment/control configuration, у второго — как технического sequence-like allocator. Исходный дизайн не подтверждает такое исключение явно.

Нужна отдельная ADR с инвентаризацией данных и обоснованием: либо это configuration/technical infrastructure вне business retention с запретом хранить там идентификаторы/history/payload, либо это application data и требуется безопасная ≤45d rotation/recreation. Для event counter нельзя сбрасывать last_id во время работы и нарушать monotonic cursors ради формального cleanup. До решения нельзя утверждать «все прикладные таблицы полностью соответствуют 45d» или молча добавить исключение в дизайн. `__EFMigrationsHistory` и PostgreSQL системные каталоги имеют прямое основание для исключения.

Отдельная однозначная policy уже принята в ADR-0003: singleton/constant **аналитическая когорта** даёт null/insufficient_comparison, а не 0/1. Её не следует путать с lifecycle singleton rows: [Normalizer] и [Analytics tests] соответствуют этому решению.

## Что относится к исходным gaps, а что является расширением

В [приоритетном roadmap](../docs/ROADMAP.md) оставлены обязательные исходные результаты: полная объяснимая аналитика и фазовые/confidence правила, реальные rankings в описанных REST-контрактах, требуемые metadata/источники, ручная classification приёмка, целевая Redis/process/export/source эксплуатационная приёмка, согласованная retention scope. Нельзя закрыть эти требования количеством поздних endpoints.

Дополнительные направления — discovery query/recommendation/developer graph/frontier, candidate/Charts six-hour monitoring, early/lifecycle/triage/feed/pairs эвристики, alarms/events/heartbeat/supervisor, local browser UI/release launcher и будущий WinForms host. Их наличие не создаёт обязательства закончить все прежние задачи 1–64 в текущем ТЗ. При сохранении кода проверяются его факты/retention/совместимость; ненужность подтверждается потребителями, не названием функции.

## Итоговая проверка

Результаты приложены в итоговом отчёте, изменённые code paths прошли независимые обзоры, ссылки согласованы с roadmap/инструкцией. External gates сохранены, несмотря на зелёный локальный прогон. Успешный текущий тест доказывает именно свой сценарий; не доказывает live terms, production deployment, многодневную калибровку или экспертную classification точность.

[Build settings]: ../Directory.Build.props
[API startup]: ../RobloxTrendsWebApi/Program.cs
[Worker startup]: ../src/Roblox.Trends.Worker/Program.cs
[Worker loop]: ../src/Roblox.Trends.Worker/TrendWorker.cs
[REST API]: ../RobloxTrendsWebApi/Endpoints/TrendEndpoints.cs
[Contracts]: ../src/Roblox.Trends.Contracts
[Game list DTO]: ../src/Roblox.Trends.Contracts/GameListItemDto.cs
[Game details DTO]: ../src/Roblox.Trends.Contracts/GameDetailsDto.cs
[Analysis request DTO]: ../src/Roblox.Trends.Contracts/AnalysisJobRequestDto.cs
[Export status DTO]: ../src/Roblox.Trends.Contracts/ExportJobStatusDto.cs
[Observation contract]: ../src/Roblox.Trends.Contracts/ObservationDto.cs
[Adapter port]: ../src/Roblox.Trends.Application/Sources/ITrendSourceAdapter.cs
[Analysis input]: ../src/Roblox.Trends.Application/Analysis/AnalysisInput.cs
[Collection handler]: ../src/Roblox.Trends.Application/Jobs/CollectionJobHandler.cs
[Domain scoring]: ../src/Roblox.Trends.Domain/Analytics/TrendScoreCalculator.cs
[Normalizer]: ../src/Roblox.Trends.Domain/Analytics/MetricNormalizer.cs
[Temporal policy]: ../src/Roblox.Trends.Domain/Analytics/AnalysisTemporalPolicy.cs
[Snapshot builder]: ../src/Roblox.Trends.Infrastructure.Analysis/AnalysisSnapshotBuilder.cs
[Analysis reader]: ../src/Roblox.Trends.Infrastructure.Analysis/PostgresAnalysisInputReader.cs
[Analysis handler]: ../src/Roblox.Trends.Infrastructure.Analysis/AnalysisJobHandler.cs
[Analysis jobs]: ../src/Roblox.Trends.Infrastructure.Analysis/PostgresAnalysisJobs.cs
[Acceleration]: ../src/Roblox.Trends.Infrastructure.Analysis/VisitsAccelerationBuilder.cs
[YouTube indicators]: ../src/Roblox.Trends.Infrastructure.Analysis/YouTubeIndicatorBuilder.cs
[Search builder]: ../src/Roblox.Trends.Infrastructure.Analysis/GoogleTrendsSearchBuilder.cs
[Roblox adapter]: ../src/Roblox.Trends.Adapters.Roblox/RobloxSourceAdapter.cs
[YouTube adapter]: ../src/Roblox.Trends.Adapters.YouTube/YouTubeSourceAdapter.cs
[TikTok adapter]: ../src/Roblox.Trends.Adapters.TikTok/TikTokSourceAdapter.cs
[Wordstat adapter]: ../src/Roblox.Trends.Adapters.Wordstat/WordstatSourceAdapter.cs
[Source projects]: ../src
[Sources DI]: ../src/Roblox.Trends.Infrastructure.Sources/SourceRegistration.cs
[Discovery sources]: ../src/Roblox.Trends.Adapters.Roblox/RobloxChartsSourceAdapter.cs
[PostgreSQL model]: ../src/Roblox.Trends.Infrastructure.Persistence/TrendsDbContext.cs
[Persistence DI]: ../src/Roblox.Trends.Infrastructure.Persistence/PersistenceRegistration.cs
[Migrations]: ../src/Roblox.Trends.Infrastructure.Persistence/Migrations
[Game entity]: ../src/Roblox.Trends.Infrastructure.Persistence/Entities/GameRow.cs
[External entity]: ../src/Roblox.Trends.Infrastructure.Persistence/Entities/ExternalEntityRow.cs
[Observation store]: ../src/Roblox.Trends.Infrastructure.Persistence/PostgresObservationStore.cs
[External store]: ../src/Roblox.Trends.Infrastructure.Persistence/PostgresExternalCollectionStore.cs
[Snapshot store]: ../src/Roblox.Trends.Infrastructure.Persistence/PostgresSnapshotStore.cs
[Catalog]: ../src/Roblox.Trends.Infrastructure.Persistence/PostgresTrendCatalog.cs
[Job queue]: ../src/Roblox.Trends.Infrastructure.Persistence/PostgresJobQueue.cs
[Cleanup]: ../src/Roblox.Trends.Infrastructure.Persistence/PostgresRetentionCleanup.cs
[Search import]: ../src/Roblox.Trends.Infrastructure.Persistence/PostgresGoogleTrendsImports.cs
[Classification store]: ../src/Roblox.Trends.Infrastructure.Persistence/PostgresContentClassification.cs
[Title matcher]: ../src/Roblox.Trends.Domain/Classification/ContentTitleMatcher.cs
[Growth]: ../src/Roblox.Trends.Application/Growth/GameGrowthCalculator.cs
[Label aggregates]: ../src/Roblox.Trends.Application/Mechanics/MechanicTrendPolicy.cs
[Label reader]: ../src/Roblox.Trends.Infrastructure.Persistence/PostgresLabelTrendReader.cs
[Pairs]: ../src/Roblox.Trends.Application/Mechanics/MechanicThemeCombinations.cs
[Opportunity triage]: ../src/Roblox.Trends.Application/Mechanics/TrendOpportunities.cs
[Cache DI]: ../src/Roblox.Trends.Infrastructure.Cache/CacheRegistration.cs
[Cache store]: ../src/Roblox.Trends.Infrastructure.Cache/RedisSnapshotStore.cs
[Export jobs]: ../src/Roblox.Trends.Infrastructure.GoogleDrive/PostgresExportJobs.cs
[Drive client]: ../src/Roblox.Trends.Infrastructure.GoogleDrive/GoogleDriveClient.cs
[Drive handler]: ../src/Roblox.Trends.Infrastructure.GoogleDrive/GoogleDriveExportHandler.cs
[Export file]: ../src/Roblox.Trends.Infrastructure.GoogleDrive/ExportFileBuilder.cs
[Monitoring events migration]: ../src/Roblox.Trends.Infrastructure.Persistence/Migrations/20261020230000_MonitoringEvents.cs
[Analytics tests]: ../tests/Roblox.Trends.Tests/AnalyticsTests.cs
[Snapshot tests]: ../tests/Roblox.Trends.Tests/AnalysisSnapshotTests.cs
[Domain tests]: ../tests/Roblox.Trends.Tests/DomainInvariantTests.cs
[Contract tests]: ../tests/Roblox.Trends.Tests/ContractSerializationTests.cs
[Source tests]: ../tests/Roblox.Trends.Tests/SourceAdapterTests.cs
[YouTube tests]: ../tests/Roblox.Trends.Tests/YouTubeAdapterTests.cs
[Indicator tests]: ../tests/Roblox.Trends.Tests/YouTubeIndicatorTests.cs
[Acceleration tests]: ../tests/Roblox.Trends.Tests/VisitsAccelerationTests.cs
[Search tests]: ../tests/Roblox.Trends.Tests/GoogleTrendsSearchTests.cs
[Composition tests]: ../tests/Roblox.Trends.Tests/GoogleTrendsScoreCompositionTests.cs
[Growth tests]: ../tests/Roblox.Trends.Tests/GameGrowthCalculatorTests.cs
[API tests]: ../tests/Roblox.Trends.Tests/ApiFoundationTests.cs
[Persistence tests]: ../tests/Roblox.Trends.Persistence.Tests/PersistenceTests.cs
[Analysis PG tests]: ../tests/Roblox.Trends.Persistence.Tests/AnalysisReaderTests.cs
[Search PG tests]: ../tests/Roblox.Trends.Persistence.Tests/GoogleTrendsAnalysisReaderTests.cs
[API PG tests]: ../tests/Roblox.Trends.Persistence.Tests/ApiPipelineTests.cs
[Replay test]: ../tests/Roblox.Trends.Persistence.Tests/SnapshotReplayTests.cs
[Catalog regression tests]: ../tests/Roblox.Trends.Persistence.Tests/CatalogObservationTests.cs
[Monitoring retention tests]: ../tests/Roblox.Trends.Persistence.Tests/MonitoringRetentionTests.cs
[Classification tests]: ../tests/Roblox.Trends.Persistence.Tests/ContentClassificationTests.cs
[Classified reads tests]: ../tests/Roblox.Trends.Persistence.Tests/ClassifiedReadsideTests.cs
[External collection tests]: ../tests/Roblox.Trends.Persistence.Tests/ExternalCollectionTests.cs
[External metadata tests]: ../tests/Roblox.Trends.Persistence.Tests/ExternalMetadataTests.cs
[Discovery tests]: ../tests/Roblox.Trends.Tests/RobloxGenreDiscoveryTests.cs
[Automatic monitoring tests]: ../tests/Roblox.Trends.Persistence.Tests/AutomaticMonitoringTests.cs
[Cache tests]: ../tests/Roblox.Trends.Cache.Tests/RedisSnapshotStoreTests.cs
[Drive tests]: ../tests/Roblox.Trends.Export.Tests/GoogleDriveExportTests.cs
[Export PG tests]: ../tests/Roblox.Trends.Export.Tests/PostgresExportTests.cs
[Process recovery script]: ../scripts/Test-ProcessRecovery.ps1
