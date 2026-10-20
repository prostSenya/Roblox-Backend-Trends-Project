# Аудит источников, ingestion, jobs и retention

Дата: 2026-10-20. Область TASK 65: backend Worker, Persistence, Sources и adapters. Основание: исходные требования `.agents/references/PROJECT_DESIGN_DOC.md`, особенно разделы 3–6, 10, 12 и 14; локальная политика `.agents/references/INFRASTRUCTURE.md`. Прочитаны AGENTS, TASK_RULES, CODE_STYLE, TASK/TASK 65 и dotnet-core-expert с project profile. Решение использует .NET 10, Npgsql/EF Core, PostgreSQL queue и отдельные процессы одного Worker executable.

Проверка статическая: исходники и имеющиеся тесты исследованы, build/test/runtime в этом подаудите **не запускались**. Результаты общего прогона ведёт основной агент. Ссылки `путь:строка` ниже относятся к состоянию на момент аудита до исправлений текущего ТЗ.

## Вывод

Базовая цепочка построена разумно: адаптер возвращает факты, handler координирует операцию, PostgreSQL сохраняет результат и завершает job атомарно. Lease token и проверка времени после row lock защищают от старого владельца; semantic/payload hashes различают повтор и конфликт. Отдельные процессы по SourceId, ограниченные HTTP-операции и scoped DbContext соответствуют дизайну. Обязательные архитектурные границы сами по себе оверинжинирингом не являются.

Подтверждены два нарушения: новые heartbeat/supervisor rows имеют скользящий срок хранения одной и той же строки, а длинный YouTube Retry-After теряется между попытками persisted job. Также исходный набор метаданных и источников реализован частично; автоматического YouTube расписания и полноценного source-level circuit breaker не найдено. Дополнительный one-shot discovery имеет недоведённый operational recovery. Эти выводы не означают, что допустимые `manual` источники нужно срочно заменять скрейпингом.

## Что реализовано корректно

| Свойство | Доказательство | Практическое значение |
| --- | --- | --- |
| Изоляция очереди по source и job type | `src/Roblox.Trends.Worker/TrendWorker.cs:99`, `src/Roblox.Trends.Infrastructure.Persistence/PostgresJobQueue.cs:37` | Collection process забирает только свой SourceId; analysis/export исполняются отдельными ролями. Один executable не требует по executable на адаптер. |
| Scoped DbContext на цикл, отдельный scope на lease renewal | `src/Roblox.Trends.Worker/TrendWorker.cs:29`, `:169` | Renewal и основная операция не используют один DbContext параллельно. |
| Ограниченная работа и отмена | `src/Roblox.Trends.Worker/TrendWorker.cs:124`, `src/Roblox.Trends.Adapters.Roblox/RobloxSourceAdapter.cs:14`, `:89`; `src/Roblox.Trends.Adapters.YouTube/YouTubeSourceAdapter.cs:15` | Source operations имеют предел IDs/body/time/attempts; потеря lease отменяет операцию. Полноту cancellation надо подтвердить runtime-тестом. |
| Claim/recovery без гонки владельцев | `src/Roblox.Trends.Infrastructure.Persistence/PostgresJobQueue.cs:55`, `:68`, `:187`; `src/Roblox.Trends.Infrastructure.Persistence/JobFence.cs:7` | SKIP LOCKED, токен, лимит attempts, lease recovery и проверка clock_timestamp после lock wait. |
| Результат и completed в одной транзакции | `src/Roblox.Trends.Infrastructure.Persistence/PostgresObservationStore.cs:149`; `PostgresExternalCollectionStore.cs:15`; `PostgresRobloxDiscoveryRunStore.cs:25` | Сбой до commit не публикует половину результата; replay не создаёт завершённый job с неполными фактами. |
| Полная идентичность наблюдения | `src/Roblox.Trends.Infrastructure.Persistence/PostgresObservationStore.cs:89` | Ключ учитывает source/entity/kind/metric/unit/window/observed/region/language. Payload hash включает значение/quality/provenance/version; конфликт не затирает исходный факт. |
| Базовый immutable retention | `src/Roblox.Trends.Infrastructure.Persistence/TrendsDbContext.cs:166`, `:175` | Для EF rows есть DB check максимум 1080 часов, фильтр `ExpiresAtUtc > now`, запрет продления при UPDATE. Старые metadata заменяются новой записью без удаления свежих фактов. |
| Bounded cleanup с повторным проходом | `src/Roblox.Trends.Infrastructure.Persistence/PostgresRetentionCleanup.cs:7`, `:42`; `src/Roblox.Trends.Worker/TrendWorker.cs:30` | Закрытый список таблиц/идентификаторов, expiry index, SKIP LOCKED, batch size; повторная очистка идемпотентна. |
| Не выдумываются измерения | `src/Roblox.Trends.Adapters.Roblox/RobloxSourceAdapter.cs:71`, `:201`; `src/Roblox.Trends.Adapters.YouTube/YouTubeSourceAdapter.cs:119`, `:407` | Roblox сохраняет возвращённые Visits/CCU/favorites; YouTube — views/likes/comments. Отсутствующий счётчик не становится нулём; Visits остаются cumulative count. |
| Явный ограниченный доступ | `src/Roblox.Trends.Infrastructure.Sources/SourceRegistration.cs:67`; adapters TikTok/GoogleTrends/Wordstat | Источники без разрешённого automatic access возвращают manual, а не фальшивые факты. Google Trends отдельно поддержан ручным импортом. |
| Bounded scheduler и дедупликация slots | `src/Roblox.Trends.Infrastructure.Persistence/PostgresChartsMonitoring.cs:28`, `:111`; `PostgresCandidateMonitoring.cs:23`, `:133` | Advisory locks и устойчивые job IDs не создают повтор измерения в одном слоте; candidate handoff ограничивает нагрузку. |

## Подтверждённые дефекты

### P1. Прикладные heartbeat/supervisor rows могут существовать больше 45 суток

Исходный дизайн требует максимум 45 суток для **всех прикладных строк**; INFRASTRUCTURE:93–95 уточняет срок от первого сохранения и запрещает renewal при обновлении.

- `src/Roblox.Trends.Infrastructure.Persistence/PostgresWorkerHeartbeatStore.cs:24` обновляет существующий `instance_id`, включая `expires_at_utc=EXCLUDED.expires_at_utc` в строке 29. Каждая pulse переносит expiry на `now + 1080h`. `StopAsync` в строке 44 ещё раз переносит expiry.
- `src/Roblox.Trends.Infrastructure.Persistence/PostgresSupervisorChildStore.cs:22` обновляет существующий `child_instance_id`, в строке 27 переносит expiry на `now + 45d`; `StopOwnerAsync:47` повторяет renewal.
- `Migrations/20261020234500_WorkerHeartbeats.cs:24` и `Migrations/20261021010000_SupervisorAndObservationDeadlines.cs:25` ограничивают expiry от **последнего heartbeat**, а не от первоначального сохранения. EF guard не действует: это raw SQL и отдельные таблицы.

Наблюдаемый сценарий: worker работает 46 дней с той же process incarnation; первый row по-прежнему живой, доступен диагностике и не удаляется cleanup. Остановка на 44-й день сохраняет тот же row примерно до 89-го дня. Это статически следует из UPDATE, но ещё не воспроизведено тестом.

Минимальное направление исправления: сохранить immutable начало и верхний срок, с bounded заменой/ротацией retained row при необходимости непрерывного мониторинга. Нельзя исправлять только SQL check, ломая живой reporter после 45 суток. Согласовать identity процесса и identity retained heartbeat segment; graceful stop и incident recovery должны продолжать ссылаться на правильную incarnation.

### P2. Длинный Retry-After теряется между job attempts

`src/Roblox.Trends.Adapters.YouTube/YouTubeSourceAdapter.cs:345` читает Retry-After. Если delay больше двух секунд, `:373–375` возвращает только `rate_limited`/`source_temporarily_unavailable`. `SourceBatch<T>` и `JobExecutionException` не переносят deadline. `src/Roblox.Trends.Application/Jobs/ExternalCollectionJobHandler.cs:75` помечает ошибку retryable, а `src/Roblox.Trends.Worker/TrendWorker.cs:152` всегда назначает `2^attempt * 5s`, максимум 300 секунд.

Сценарий: первый запрос получает 429 с Retry-After=120 секунд. Адаптер корректно не ждёт две минуты внутри одного operation, но worker ставит следующую попытку через десять секунд. Следующая попытка снова вызывает provider до указанного разрешённого времени, расходует attempts и может завершить job раньше окончания cooldown. У YouTube нет другого shared throttling handler, сохраняющего этот deadline (`SourceRegistration.cs:55`).

`tests/Roblox.Trends.Tests/YouTubeAdapterTests.cs:353` проверяет отсутствие раннего HTTP только **внутри одного вызова адаптера**. Межпопыточное поведение этим тестом не доказано. Аналогичная потеря есть в Roblox adapter `RobloxSourceAdapter.cs:138–142`, когда shared budget отключён. При включённом RobloxSharedBudgetHandler deadline 429 дополнительно удерживается PostgreSQL budget и предотвращает HTTP, но не исправляет YouTube.

Минимальное направление: перенести рекомендованный retry moment через source result → application error → queue delay либо использовать общий source cooldown. Сохранять bounded operation timeout и не создавать новый framework для retry.

## Пробелы исходного продукта и подтверждений

Это отделено от дефектов текущих завершённых операций. Дополнительные поздние функции не становятся обязательным условием исходного MVP только из-за наличия кода.

1. **Неполные YouTube metadata.** Раздел 6.2 исходного дизайна включает описание, теги и длительность. `YouTubeSourceAdapter.cs:155`, `:215`, `:422` сохраняет title/URL/publication/channel/counters; `Entities/ExternalEntityRow.cs` не имеет этих трёх полей. `contentDetails` запрашивается, но используется для ограничения доступа; duration не сохраняется. Это конкретный исходный недостающий функционал для roadmap, а не повод расширять текущий scoring произвольно.
2. **Не закрыто исследование четырёх Roblox ресурсов.** В production C# нет интеграций/capabilities RoStats, Rolimon's, RoMonitor Stats; зарегистрирован прямой Roblox и Charts. Раздел 6.1 требует проверить API/экспорты/квоты/историю и допустимость доступа. Отсутствие разрешённого API допускает unavailable/manual; это надо зафиксировать отдельным capability/evidence, а не утверждать полноту источников. Внешние условия в этом аудите не проверялись.
3. **Расписание YouTube отсутствует.** Scheduler в `TrendWorker.cs:50–94` создаёт только Roblox Charts/candidate jobs. `ExternalCollectionJobs.cs:11` создаёт YouTube job по API-команде, что даёт ручной сбор текущих counters. Без отдельного регулярного запуска нет автоматической семидневной истории YouTube. Нужна документированная cadence/quota policy и bounded расписание; параметры нельзя выбрать из предположений об официальной квоте.
4. **Circuit breaker не реализован как source-level защита.** В просмотренных source adapters есть bounded HTTP retries, job retry budget, Charts in-process throttle и optional Roblox shared PostgreSQL budget. У YouTube не найдено состояние «источник временно разомкнут после серии сбоев», а per-job attempts не останавливает следующие новые jobs к упавшему provider. Архитектурное требование retry/backoff/circuit breaker/checkpoint реализовано частично. Не нужно добавлять Polly или общую платформу только ради термина: сначала определить реальные failure windows и source budgets.
5. **Общие job checkpoints существуют, обычные handlers их не используют.** Queue сохраняет/восстанавливает checkpoint (`PostgresJobQueue.cs:130`, `JobLease.cs`), но `CollectionJobHandler` и `ExternalCollectionJobHandler` всегда начинают bounded batch заново и передают null в source request. Для короткого атомарного сбора это приемлемая стратегия, поэтому отсутствие частичного checkpoint здесь не объявляется самостоятельным дефектом. Нельзя заявлять реализованное продолжение произвольной долгой source операции.
6. **Строгая source-process acceptance не доказана имеющимся smoke.** `scripts/Test-ProcessRecovery.ps1:67–91` убивает analysis process, проверяет reclaim и затем останавливает Roblox collection, подтверждая продолжающуюся работу API/analysis. Это полезно, но не доказывает конкретное требование «TikTok/YouTube упал, другой collection source продолжает собирать»: второго collection source в скрипте нет. Скрипт также использует общую локальную `roblox_trends`, поэтому для нового аудита безопаснее отдельная disposable DB.
7. **Тест “AllTables” покрывает исходные 12 EF-таблиц, а не все сегодняшние строки.** `tests/Roblox.Trends.Persistence.Tests/PersistenceTests.cs:19`, `:287` сверяет список cleanup с наличием expires column, но искусственно старит только `s_tables` из 12 таблиц. Для новых monitoring/frontier/candidate rows их верхняя граница от первого сохранения и невидимость при expiry этим тестом не доказываются. Поиск production heartbeat/supervisor store references в тестах не выявил специальных persistence checks на их renewal.

## Дополнительный one-shot discovery: recovery требует доведения

`src/Roblox.Trends.Worker/DiscoveryOneShotWorker.cs:90`, `:107`, `:119`, `:133` каждый запуск создаёт новый случайный planKey, а `:189` вызывает только `ClaimPlanAsync` для этого нового plan. Cancellation log `:142` обещает, что durable lease может быть recovered.

На практике после crash старый pending `discovery_search`/`discovery_recommendations`/`discovery_developer` не забирается обычным TrendWorker (`TrendWorker.cs:99`); очередной one-shot создаёт другой plan и старый не выбирает. `PostgresDiscoveryWorkQueue.ClaimAsync` существует, но production callers не найдены: обычный worker и one-shot его не используют. Scheduler replay обрабатывает поздние ancestry paths **уже сохранённой страницы**, а не незавершённый HTTP fetch.

Это operational gap позднего расширения, отдельный от recovery основной PostgreSQL jobs очереди. Минимальный будущий путь — явный resume существующего plan с теми же bounds и access opt-ins либо честный статус abandoned/partial вместо обещания автоматического продолжения. Не нужно автоматически включать неограниченный discovery worker ради исправления текста лога.

## Оверинжиниринг и безопасные кандидаты на упрощение

| Область | Оценка и действие |
| --- | --- |
| Clean/Onion, Contracts/Application, отдельные adapters и Worker роли | Прямое требование исходного дизайна. Массовое слияние проектов ухудшит реальные границы. Нет generic repository, MediatR, broker или отдельного процесса на каждый use case — это полезная умеренность. |
| Generic `IDiscoveryWorkQueue.ClaimAsync` | `Application/Discovery/DiscoveryWorkContracts.cs:45`, `Persistence/PostgresDiscoveryWorkQueue.cs:27`. В production не используется; реальные one-shot calls идут в ClaimPlanAsync. После решения resume можно удалить неиспользуемый entry point и соответствующие тесты только этого неиспользуемого контракта либо использовать его для конкретного bounded сценария. Сейчас это кандидат, не автоматическое удаление вместе со всей frontier. |
| Повтор Roblox GET на одну collection | `CollectionJobHandler.cs:25`, `:34` вызывает Discover и Collect, оба делают `/v1/games` для того же Universe ID (`RobloxSourceAdapter.cs:45`, `:70`). В обычной успешной операции это удваивает внешний budget. Уместна небольшая типизированная операция/локальный reuse результата, когда тест сохранит единую provenance и timestamp семантику; не добавлять global HTTP cache и ещё один слой ради этого. |
| Дублированная классификация source errors | Collection/ExternalCollection handlers имеют разные EnsureAvailable и retryable списки; это уже привело к утрате Retry-After на общей границе. Сначала ввести достаточный source failure contract, затем общий узкий mapper. Не создавать общий retry engine для всех интеграций. |
| Дополнительные discovery graph/replay, lifecycle, alerts, supervisor | Это поздние функции с реальными registrations/handlers/readers, а не доказанно мёртвые системы. Их объём велик относительно исходного MVP, но удаление меняет доступные функции и не является безопасной уборкой. Лучше явно отделить optional features и незавершённую приёмку в документации. |
| Global commit-ordered monitoring event clock | `Migrations/20261020230000_MonitoringEvents.cs:55` удерживает singleton row lock до parent commit для каждой job transition/game observation/discovery origin. Это объяснимое решение для cursor correctness, но оно сериализует writes разных источников и добавляет зависимость ingestion от мониторинга. Производительный ущерб **не измерен**; нужен bounded contention benchmark перед изменением. Не заменять это broker без требования. |
| Большой switch ролей в TrendWorker | Четыре роли в одном host — принятое решение. Вынесение cleanup/scheduler в приватные методы может улучшить чтение, но новая hierarchy worker factories/strategies сама по себе не нужна. Массовое форматирование и микротесты layout не приоритет. |

Не найдено основания удалять работающие адаптеры manual: отдельные csproj и ITrendSourceAdapter заданы исходным дизайном. Три похожие реализации короче и понятнее, чем дополнительный наследуемый template и фабрика.

## Не считать доказанным дефектом без дополнительной политики/проверки

- `scheduler_control` не имеет expires и живёт постоянно (`Migrations/20261019233000_SchedulerControl.cs:13`); по содержимому это operational configuration singleton. `monitoring_event_clock` — custom monotonically increasing counter без предметной истории (`Migrations/20261020230000_MonitoringEvents.cs:15`). Их нужно явно классифицировать относительно исключения deployment/system configuration. Это отличается от heartbeat rows, содержащих историю конкретного процесса и прикладные evidence. Автоматически добавлять им TTL с поломкой scheduler/cursors нельзя.
- PostgreSQL clock и TimeProvider clock могут расходиться; raw SQL использует DB clock, EF filters — injected clock. Значимого production skew здесь не измеряли. Live acceptance должна использовать согласованное UTC время.
- Реальные Roblox/YouTube permissions, quotas, изменения endpoint schemas, длительный source outage, 1000-game throughput и два независимых collection processes не проверялись. Статическая регистрация не доказывает production readiness.
- Разные запросы Discover/Collect дают metadata и metrics с разных моментов. Это явные реальные snapshots текущего источника; без требования одного атомарного provider snapshot это не объявляется недостоверными данными.

## Существенные недостающие проверки для TASK 66/70

1. **Provider cooldown через persisted retry:** fake YouTube отвечает 429 с Retry-After delta/date больше operation timeout; проверить сохранённый available_at, отсутствие нового HTTP до deadline, отдельный source job в период cooldown и нормальное продолжение после него.
2. **Heartbeat/supervisor >45d:** искусственно состарить начало сегмента, продолжить pulse той же incarnation; подтвердить отсутствие renewal старой строки, невидимость до cleanup, bounded cleanup и сохранение корректной новой heartbeat evidence. Отдельно graceful stop и incident closure через границу ротации.
3. **Все retained tables:** параметризованное создание хотя бы одной строки каждого приложения/миграции, 46-day age от immutable начала, reads/list/detail/status/aggregate before cleanup, cleanup, повторный cleanup. Простого совпадения списка expires columns недостаточно.
4. **Два source processes и авария одного:** управляемый provider fixture, один collection process принудительно завершается во время I/O/commit, другой завершает собственный source job. После reclaim исходный job даёт один набор фактов, старый lease не может дописать результат.
5. **Renewal failure и shutdown:** потеря/ошибка lease renewal отменяет HTTP; cancellation до commit не сохраняет результат и не ставит completed; восстановление выполняет новый owner.
6. **One-shot resume**, если расширение остаётся заявленно resumable: crash между staging/claim/HTTP/commit, явное продолжение старого plan, отсутствие fresh plan duplicate HTTP и соблюдение maxPages/access opt-ins. Если resume пока отложен, проверить честную диагностику partial/abandoned и документировать ограничение.

Уже имеющиеся содержательные тесты сохранять: lease expiry после row-lock wait (`PersistenceTests.cs:118`), stale owner rejection (`:82`), checkpoint persistence (`:179`), metadata expiry без удаления свежих фактов (`:251`), exact cutoff (`:266`), source isolation queue filters (`:376`), DB upper bound (`:415`), restart/slot deduplication (`AutomaticMonitoringTests.cs:28`). Их наличие здесь не означает, что текущий прогон прошёл.

Связанные задачи: [TASK 65](../Tasks/TASK_65_CONCEPT_AUDIT.md), [TASK 66](../Tasks/TASK_66_LOGIC_TESTS.md), [TASK 67](../Tasks/TASK_67_CLEANUP.md), [TASK 68](../Tasks/TASK_68_DOCUMENTATION_ALIGNMENT.md), [TASK 70](../Tasks/TASK_70_FINAL_VERIFICATION.md).
