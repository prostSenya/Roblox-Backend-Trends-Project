> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 52 — Наблюдение за очередью и выполнением заданий

Дата: 2026-10-19. **Статус реализации: не начато; ТЗ подготовлено.** Здесь спецификация будущего backend read API и экрана отдельного WinForms-клиента. Существующая очередь продолжает иметь собственные lifecycle/lease semantics.

## Проблема и наблюдаемый результат

После запуска мониторинга видны отдельные pending/failed counts, но непонятно, какие задания ждут, какие выполняются, какие повторяются после ошибки и когда данные могут появиться. Счётчик завершённых заданий без периода смешивает старую и текущую работу; уменьшение очереди может означать expiry, а не успешный сбор.

Пользователь должен видеть bounded список заданий выбранного профиля и периода, фазы ожидания/выполнения, число попыток, безопасную причину задержки, темп завершения и границы достоверности прогноза. Переход к результату или игре объясняет, что было выполнено. Просмотр не изменяет очередь, lease или расписание.

## Текущее основание и backend gap

- [JobRow](../src/Roblox.Trends.Infrastructure.Persistence/Entities/JobRow.cs) хранит `queued/running/completed/failed`, priority, attempt count, available/start/finish timestamps и lease. [PostgresJobQueue](../src/Roblox.Trends.Infrastructure.Persistence/PostgresJobQueue.cs) возвращает retryable попытку в `queued` с новым `available_at_utc`; отдельных сохранённых статусов `retry`/`deferred` в этой модели нет.
- [PostgresJobReader](../src/Roblox.Trends.Infrastructure.Persistence/PostgresJobReader.cs) читает конкретное задание. [TrendEndpoints](../RobloxTrendsWebApi/Endpoints/TrendEndpoints.cs) и [RobloxDiscoveryEndpoints](../RobloxTrendsWebApi/Endpoints/RobloxDiscoveryEndpoints.cs) дают type-specific status/detail routes. Общего paged списка jobs и наблюдаемой статистики throughput/ETA пока нет.
- [ChartsMonitoringStatus](../src/Roblox.Trends.Application/Monitoring/IChartsMonitoringScheduler.cs) агрегирует pending/failed measurements. Это часть monitoring scope, а не очередь всех типов/источников и не история попыток.
- [TrendWorker](../src/Roblox.Trends.Worker/TrendWorker.cs) обрабатывает retry/lease recovery; [shared budget handler](../src/Roblox.Trends.Infrastructure.Sources/RobloxSharedBudgetHandler.cs) может откладывать запросы. Наличие provider cooldown само по себе не устанавливает причину ожидания каждого job.
- [Приёмка автоматического мониторинга](TASK_49_AUTOMATIC_MONITORING_ACCEPTANCE.md) подтверждает датированные задания/наблюдения. Её counters не являются текущим queue snapshot; текущий документ не выполняет новый live запрос.

Нужны server-side read projection и однозначные агрегаты. Статистика завершений заданий не должна называться статистикой попыток: существующая строка job не хранит полную историю переходов/каждого retry. Event history, если потребуется, согласуется с TASK 53 и retention; её нельзя восстановить из текущего статуса задним числом.

## Предлагаемый контракт, пока не реализованный

Предлагаются `GET /api/v1/monitoring/jobs` и `GET /api/v1/monitoring/jobs/summary`. Это **новые проектируемые маршруты**, не описание существующей возможности. Окончательные имена, bounds и совместимость принимает [TASK 34](TASK_34_WINFORMS_CONTRACTS.md).

Оба принимают один query scope: авторизованный профиль; `sourceId`, `jobType`, `phase`, при необходимости `universeId` только для типов с подтверждённой связью; `fromUtc`, `toUtc`. Граница времени — `[fromUtc,toUtc)`, UTC, `from < to <= serverNow`; первоначальное максимальное окно 45 суток в пределах реально сохранившихся данных. Для списка базовый cohort определяется по `persistedAtUtc` (созданию задания), не по времени любого его обновления. Running job старше выбранного cohort не входит в него; UI предлагает явно расширить окно, а не скрыто добавляет его в totals.

Общий ответ содержит `observedAtUtc`, нормализованный `query`, `coverage`, `retainedFromUtc` при наличии доказуемой нижней границы, `partialReasonCodes`. Если нижняя граница неизвестна, она null; retention 45 суток не доказывает полноту каждого дня. `toUtc` фиксирует окно, **не исторический snapshot статусов**: строка показывает текущий retained status на время чтения. Response объявляет `consistency=current_retained_state`; соседние страницы могут отражать последующие переходы. Если понадобится строго согласованный snapshot, это отдельное серверное основание с token/expiry, которое должно быть принято до обещания такой гарантии.

Список: `limit` по умолчанию 50, максимум 200; opaque `cursor`, привязанный к профилю и фильтрам; keyset-порядок `persistedAtUtc desc, jobId desc`; `nextCursor=null` только при подтверждённом конце выборки. Запросы и фильтры исполняются в PostgreSQL до материализации. Не читать все payloads/всю очередь в UI. Некорректный cursor, bounds и неподдержанный filter дают документированный 400; unavailable storage — ProblemDetails/503, а не пустой успех.

Элемент DTO: `jobId`, `jobType`, `sourceId`, безопасные `targetKind/targetId` при известном mapping, `status`, `phase`, `phaseReason`, `priority`, `attemptCount`, `maxAttempts`, `persistedAtUtc`, `availableAtUtc`, `startedAtUtc`, `finishedAtUtc`, `leaseState`, `leaseExpiresAtUtc`, `workerInstanceId` при достоверной связи, `resultRef`, безопасный `errorCode`, `expiresAtUtc`. Никаких lease tokens, payload/checkpoint JSON, connection strings, command line, stack trace или произвольного ErrorMessage. Результат с expiry не выдаётся как доступный бессрочно; неизвестный/истёкший job согласуется с существующими 404 semantics.

### Фазы и агрегаты

Сохранённый `status` остаётся исходным фактом; `phase` — read projection с versioned правилами. Перед кодом закрепить взаимоисключающий mapping и приоритет причин, чтобы суммы фаз не удваивали jobs.

| Фаза | Требуемое основание |
| --- | --- |
| `queued` | Job ожидает claim и уже доступен; active lease отсутствует. Сам факт ожидания не доказывает отсутствие worker. |
| `running` | Сохранён running и lease не истёк. Истёкший lease отражается отдельным `leaseState=recovery_due`, не как здоровое выполнение. |
| `retry_wait` | Повтор после попытки: queued, подтверждённый attempt/error context и доступность в будущем. Число попыток не обнуляется при перезапуске. |
| `deferred` | Отложенная доступность или подтверждённая отдельная причина. Если причина неизвестна — `phaseReason=unknown`; общий cooldown не приписывается job без связи. Retry и deferred не считаются одновременно. |
| `completed`, `failed` | Терминальное состояние job с соответствующим временем/кодом; completed не доказывает наличие достаточной истории для analytics. |
| `unknown` | Фактов недостаточно для более точной фазы; отсутствие данных не превращается в queued или completed. |

Summary возвращает totals по тем же cohort/filters, counts по raw status и непересекающимся phase, `oldestReadyAtUtc`, `oldestReadyAgeSeconds`, `nextAvailableAtUtc`, `summaryPolicyVersion`. Они описывают jobs, не число найденных игр и не объём HTTP. Missing worker, stale heartbeat и quota state приходят из TASK 50; не выводятся из одной очереди.

Throughput имеет отдельное явное основание: число терминальных **jobs** с `finishedAtUtc` в том же фиксированном окне `[fromUtc,toUtc)` и соответствующих source/type filters, делённое на длительность окна. Этот набор может отличаться от созданных-в-окне jobs: DTO объявляет `metricBasis=terminal_jobs_by_finished_at`; UI не складывает его с cohort counts. Rate успешных и failed jobs показываются отдельно; attempt throughput без дополнительной telemetry — unsupported/null. Ограничения retained history и рестарт/недоступность источника входят в coverage, а не скрываются в нулевом rate.

ETA допускается только как условная оценка для сопоставимых source/type jobs при достаточной свежей истории, известной очереди и действующих исполнителях. DTO включает nullable `estimatedDrainSeconds`, `estimateAsOfUtc`, `sampleWindow`, `sampleCount`, `assumptions`, `confidence/reasonCode`; policy определяет критерии достаточности до реализации. При новых arrivals, приоритетах, retry/backoff, cooldown, неизвестной concurrency, outage или недостатке истории — null/unknown либо явно объяснённая ограниченная оценка. Нельзя обещать время завершения конкретного job, SLA или обратный отсчёт по `queueCount * fixedSeconds`.

## Визуальные требования к отдельному WinForms-клиенту

Экран исполняется вне backend-репозитория по [33](TASK_33_WINFORMS_MIGRATION.md)–[39](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md). Верхняя строка содержит профиль, фиксированное окно и подпись основания counters. Карточки показывают queued/running/retry/deferred/completed/failed, скорость успешных завершений и причины отсутствия ETA. Список имеет server-side фильтры source/type/phase, bounded страницы и стабильный выбор по jobId.

Строка раскрывает попытки, доступность, lease/recovery, безопасную ошибку и переход к существующему результату/игре. Loading, пустой cohort, ошибка, stale snapshot, expiry выбранного job и partial coverage визуально различимы текстом. Абсолютное время приходит в UTC; клиент показывает подписанный пользовательский timezone и UTC в подробностях. Длительности не меняют смысл при смене timezone.

Автообновление отменяет старый запрос при смене фильтров/профиля и не применяет запоздалый ответ. Кнопка «Приостановить обновление экрана» замораживает только UI и явно сообщает, что workers продолжают работу. Retry/cancel/pause queue/reprioritize/new job controls не входят в TASK 52; будущие мутации потребуют отдельного контракта/authorization и не добавляются ради экрана.

## Критерии приёмки

- [ ] Зафиксировать таблицу raw status→phase, timestamp basis и непересекающиеся totals на примерах queued, retry, future availability и expired lease. Не выполнено: новая проекция отсутствует; следующий шаг — согласовать её с текущими переходами PostgresJobQueue.
- [ ] Реализовать bounded list/summary с одинаковым scope и явным различием cohort/throughput. Не выполнено: общих endpoints нет; проверить keyset paging, фильтры, cursor mismatch, 400/503, expiry и отсутствие секретов.
- [ ] Сохранить смысл totals при restart, конкурентном claim/retry и переходе между страницами. Не выполнено: исторического status snapshot нет; проверить заявленную `current_retained_state` семантику без обещания неизменного снимка.
- [ ] Реализовать conditional ETA и честные unknown/partial states. Не выполнено: принятой модели оценки нет; проверить нулевой/малый sample, cooldown, missing worker, приоритеты и arrivals без ложного SLA.
- [ ] Реализовать отдельный клиентский экран и переходы к результату/игре. Не выполнено: новый WinForms-экран отсутствует; проверить accessible state labels, timezone, stale/expiry, отмену и защиту от старого ответа по TASK 36/39.
- [ ] Подтвердить, что GET/refresh/pause UI не меняют jobs, lease, budget и работающие workers. Не выполнено: требуется read-only HTTP/PG проверка и клиентский сценарий; текущая работа ограничена ТЗ.

## Будущие проверки и фактическое состояние

Будущие unit/contract tests покрывают phase precedence, границы UTC и rate/ETA reasons. PostgreSQL integration tests проверяют фильтры/пагинацию под конкурентным claim/retry, retention, терминальные timestamps и изоляцию профилей; asserts не дублируют внутренний SQL. Проверить ограниченность запросов на fixture corpus 10 000/50 000 jobs и отсутствие полной загрузки в UI. Отдельный runtime/client smoke — restart, отложенная попытка, остановленный тестовый worker, UI pause при продолжающемся сборе. Fixtures не объявляются реальной производительностью Roblox или гарантией throughput.

При подготовке изучены перечисленные исходники и Tasks 34/36/38; выполняется только документальная проверка содержания и ссылок. Код, настройки, БД, процессы и интерфейс не менялись; сборки, тесты и live probes не запускались. Общую проверку связанных ТЗ выполняет основной агент.

## Зависимости и точка продолжения

[TASK 34](TASK_34_WINFORMS_CONTRACTS.md) владеет общими jobs API/security, [TASK 36](TASK_36_WINFORMS_CATALOG_MONITORING.md) — клиентской интеграцией, [TASK 38](TASK_38_WINFORMS_RUNTIME_RELEASE.md) — process lifecycle, [TASK 39](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md) — полной приёмкой. [TASK 50](TASK_50_MONITORING_PROCESS_HEALTH.md) поставляет liveness/budget facts; [TASK 51](TASK_51_MONITORING_CATALOG_COVERAGE.md) отделяет каталог/coverage от jobs; [TASK 53](TASK_53_MONITORING_EVENT_FEED.md) может дать будущую историю попыток, но базовая очередь не ждёт полного event feed. [TASK 54](TASK_54_MONITORED_GAMES_TABLE.md)/[55](TASK_55_GAME_GROWTH_VISUALIZATION.md) используют result/game переходы, [TASK 56](TASK_56_MONITORING_ALERTS.md) задаёт отдельные alerts; доставка уведомлений здесь отсутствует.

Начать с точного mapping текущих JobRow/переходов в read DTO и согласования окон/count semantics с TASK 34. Затем реализовать серверный срез и проверить его до подключения клиента. Включение queue controls и дополнительной исторической telemetry не является подразумеваемым расширением этого ТЗ.
