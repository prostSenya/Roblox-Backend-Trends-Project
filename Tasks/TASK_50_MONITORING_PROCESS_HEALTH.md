> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 50 — Состояние процессов и работоспособность мониторинга

Дата: 2026-10-19. **Статус реализации: не начато; ТЗ подготовлено.** Подготовка документа не означает реализации контрактов, telemetry или интерфейса. Родительское направление — [TASK 33](TASK_33_WINFORMS_MIGRATION.md), серверные контракты — [TASK 34](TASK_34_WINFORMS_CONTRACTS.md).

## Проблема и наблюдаемый результат

Пользователь видит каталог и очередь, но не может понять, работает ли scheduler, какой источник обслуживает collection worker, почему нет новых измерений и когда ожидается следующая попытка. Доступный API, включённая настройка и последний успешный сбор отвечают на разные вопросы. Один зелёный индикатор скрывает остановленный процесс или устаревшие данные.

Нужна серверная сводка ожидаемых и наблюдаемых компонентов конкретного профиля данных. Отдельный WinForms-клиент показывает API, collection по источникам, scheduler и cleanup; analysis/export — когда они предусмотрены capabilities этого профиля. В каждой строке понятны состояние, основание, время проверки, heartbeat, последняя успешная работа и следующее плановое действие. Неизвестное состояние остаётся неизвестным. Проверка не запускает и не останавливает процессы.

## Текущее основание и backend gap

- [Program.cs](../RobloxTrendsWebApi/Program.cs) содержит `/health/live` и `/health/ready`. Это проверки API и его зависимостей, а не доказательство работы всех workers.
- [ChartsMonitoringStatus](../src/Roblox.Trends.Application/Monitoring/IChartsMonitoringScheduler.cs), [ChartsMonitoringEndpoints](../RobloxTrendsWebApi/Endpoints/ChartsMonitoringEndpoints.cs) и [CandidateMonitoringEndpoints](../RobloxTrendsWebApi/Endpoints/CandidateMonitoringEndpoints.cs) уже дают отдельные schedule/data counts. Флаг `SchedulerEnabled` отражает конфигурацию, а не наличие процесса или свежий heartbeat.
- [TrendWorker](../src/Roblox.Trends.Worker/TrendWorker.cs) продлевает lease конкретного задания. Это не heartbeat простаивающего worker и не heartbeat scheduler/cleanup. При отсутствии задания отсутствие lease нормально.
- [launcher](../tools/launcher/main.go) и [состав ролей](../tools/launcher/monitoring.go) контролируют собственных детей через Job Object и проверяют readiness перед workers. Общего consumer-independent API для их ownership и liveness нет. Историческое описание набора процессов в [TASK 38](TASK_38_WINFORMS_RUNTIME_RELEASE.md) не заменяет актуальное чтение исходников.
- [TASK 47](TASK_47_AUTOMATIC_MONITORING_RUNTIME.md), [TASK 49](TASK_49_AUTOMATIC_MONITORING_ACCEPTANCE.md) и [отчёт](../reports/2026-10-19-automatic-monitoring.md) фиксируют конкретную приёмку. Её численные результаты являются датированным evidence, а не текущим runtime status.

Не хватает идентичности host/profile/instance, источника expected roles, отдельной регистрации наблюдаемых экземпляров и server-side оценки freshness. Механизм поступления этих фактов должен согласовываться с lifecycle/security TASK 34/38. Клиент не читает ОС, connection.json или PostgreSQL напрямую и не собирает состояние из консольных логов.

## Предлагаемый серверный контракт

Ниже проект нового контракта, **маршруты и DTO ещё не реализованы**. Уточнение имён и совместимости выполняется в TASK 34 до кода.

Предлагается read-only `GET /api/v1/monitoring/runtime` с фильтрами `role`, `sourceId` и bounded пагинацией экземпляров: `limit` по умолчанию 50, максимум 200, opaque `cursor`. Идентичность профиля берётся из авторизованного server context. Передача произвольного database name, пути или адреса ОС не допускается.

Сводный DTO должен содержать `observedAtUtc`, `profileId`, `hostInstanceId`, `capabilitiesVersion`, `coverage` (`complete|partial|unknown`), `partialReasonCodes`, `items`, `nextCursor`. Идентификаторы профиля/host — безопасные opaque значения, не connection string и не hostname с учётными данными. Порядок стабилен по role/source/instance; границы списка и полнота сводки явно разделены.

Элемент содержит:

| Данные | Семантика |
| --- | --- |
| `role`, `sourceId`, `expected`, `expectationReason` | Роль, источник либо null для общей роли, необходимость по capabilities/host policy. Настройка сама по себе не создаёт observed instance. |
| `instanceId`, `ownerHostId`, `startedAtUtc`, `lastHeartbeatUtc` | Наблюдаемый экземпляр и подтверждённый владелец. При недоступном канале наблюдения значения null; PID без start time/instance identity не доказывает владение. |
| `processState`, `stateReason`, `evidenceKind` | `running|stale|missing|stopped|disabled|unknown`. `missing` допустим только при полном наблюдении ожидаемого owner scope; отсутствие heartbeat при неполном покрытии даёт `unknown` или `stale`. |
| `heartbeatAgeSeconds`, `heartbeatThresholdSeconds`, `policyVersion` | Серверная оценка возраста и порога. Числа и tolerated delay закрепляются версией политики перед реализацией; таймер UI не назначает собственный порог. |
| `readiness`, `lastSuccessfulWorkUtc`, `lastSuccessfulObservationUtc`, `lastErrorCode` | Readiness, успешное завершение работы и время фактических данных раздельно. Null означает отсутствие подтверждения; недавний heartbeat не превращает их в успех. |
| `freshnessState`, `nextDueAtUtc`, `nextDueKind`, `lagSeconds` | Свежесть данных и ближайший слот/попытка. Next due — план, не обещание начала или завершения; null сопровождается reason. Различать рабочий idle и просроченное действие. |

Отдельные безопасные `dependencyStates` и `budgetStates` показывают API/БД/schema/cache/provider availability, effective shared-budget flag, источник quota policy, aggregate consumed/limit, ближайшее разрешение и cooldown до UTC-времени. Показывать только измеряемые значения и их время; собственный ограничитель не объявлять официальной квотой Roblox. Не раскрывать connection strings, токены, lease tokens, command line, абсолютные пути и сырые exception messages. Признак включённой настройки не доказывает, что все наблюдаемые экземпляры применяют одинаковую политику; несогласованность и неизвестность показываются явно.

`GET` не создаёт jobs и не делает live HTTP к провайдерам ради проверки. Он читает уже собранные факты. Потеря required storage возвращает согласованный ProblemDetails/503; независимая частичная сводка допускается с `coverage=partial`, если её основание действительно доступно. Пустой список не заменяет отказ. Любая новая прикладная telemetry подчиняется retention не более 45 суток и не продлевает срок старых фактов.

## Визуальные требования к отдельному WinForms-клиенту

Работы UI исполняются в отдельном клиентском проекте по [33](TASK_33_WINFORMS_MIGRATION.md)–[39](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md); данный репозиторий реализует backend и контракты.

Верхняя панель показывает текущий профиль, «проверено в …», качество связи и свежесть последнего ответа. Таблица компонентов отдельно показывает expected/observed instances, роль/источник, heartbeat, readiness, последний успех, свежесть измерений и next due. Состояния различаются текстом и значком, не только цветом. Дубликаты scheduler/несогласованные owners видны отдельными строками с объяснением; UI не завершает их автоматически.

Все абсолютные timestamps приходят в UTC с timezone marker; UI показывает их в явно подписанном часовом поясе клиента и сохраняет UTC в подробностях. Возраст рассчитывается относительно серверного `observedAtUtc`; при устаревшем ответе отображается возраст самого snapshot. При outage остаётся помеченная последняя известная сводка, а не ложное «всё работает». Нужны отдельные loading/empty/disabled/partial/error/stale состояния, отмена запроса и защита от ответа предыдущего профиля.

Разрешены обновление и переходы к очереди, coverage, событиям и истории. Кнопки запуска, kill, pause scheduler, изменения budget и отправки уведомлений в scope не входят. Если UI приостанавливает автообновление экрана, он явно сообщает, что backend продолжает работу.

## Критерии приёмки

- [ ] Утвердить matrix expected roles и ownership для local/remote профилей вместе с TASK 34/38. Не выполнено: общего instance-контракта нет; следующий шаг — описать producer фактов и границы его полноты.
- [ ] Реализовать отдельные heartbeat, readiness и freshness с versioned reason codes. Не выполнено: lease heartbeat и конфигурационные flags не решают эту задачу; проверить idle, зависший scheduler, остановленный collector и рабочий API с устаревшими данными.
- [ ] Реализовать bounded read API без побочных live запросов и раскрытия секретов. Не выполнено: endpoint/DTO отсутствуют; подтвердить auth/profile isolation, partial/503, pagination и retention.
- [ ] Показывать реальное expected/observed расхождение и owner conflicts без управления процессами. Не выполнено: нет полной инвентаризации; проверить два scheduler, смену PID/instance и недоступный host, не выдавая unknown за missing.
- [ ] Реализовать отдельный клиентский экран с подписанными UTC/client timezone, next due и безопасной budget-сводкой. Не выполнено: WinForms-экран отсутствует; приёмка по TASK 36/38/39 после готовности backend-контракта.
- [ ] Подтвердить UI→API→heartbeat/data pipeline, outage и восстановление без потери выбранного профиля. Не выполнено: текущая работа документальная; offline fixtures обозначаются тестовыми, live evidence фиксируется отдельно.

## Будущие проверки и фактическое состояние

Будущие проверки: unit tests политики возраста/границы времени; контрактные HTTP-тесты null/partial/503/auth; PostgreSQL integration tests retention и изоляции profiles; runtime smoke на временном профиле с остановкой только собственных тестовых ролей; клиентские сценарии stale snapshot, reconnect, смены timezone/профиля и доступности без цвета. Успешный mock не подтверждает живой worker/provider.

При подготовке ТЗ изучены перечисленные исходники и Tasks 34/36/38; проверяется только содержание и ссылки документа. Backend-код, настройки, БД, процессы и UI не изменялись; сборки, тесты, live probes не выполнялись. Общую проверку ссылок и согласование семи ТЗ завершает основной агент.

## Зависимости и точка продолжения

[TASK 34](TASK_34_WINFORMS_CONTRACTS.md) принимает API/security, [TASK 38](TASK_38_WINFORMS_RUNTIME_RELEASE.md) владеет producer/ownership host, [TASK 36](TASK_36_WINFORMS_CATALOG_MONITORING.md) — клиентской интеграцией, [TASK 39](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md) — итоговой приёмкой. [TASK 51](TASK_51_MONITORING_CATALOG_COVERAGE.md) использует отдельные coverage counts, [TASK 52](TASK_52_MONITORING_JOB_QUEUE.md) раскрывает очередь, [TASK 53](TASK_53_MONITORING_EVENT_FEED.md) — события, [TASK 54](TASK_54_MONITORED_GAMES_TABLE.md)/[55](TASK_55_GAME_GROWTH_VISUALIZATION.md) — данные игр. [TASK 56](TASK_56_MONITORING_ALERTS.md) может использовать health facts, но alert rules/delivery не реализуются в TASK 50.

Начать реализацию с mapping существующих facts в предложенный DTO и согласования недостающего heartbeat producer. Не ждать полной реализации всех экранов, но не отмечать health готовым по одному API readiness или разовому process snapshot.


## Прогресс 2026-10-20: первый read-контракт, не приёмка

Добавлен loopback-only `/api/v1/monitoring/runtime`: API доказывает только обработку текущего запроса; для collection/scheduler/cleanup выводится `unknown`, `heartbeat_not_instrumented`. Достоверные owner/instance/expected-roles/heartbeat отсутствуют. **Task 50 остаётся открытым**. Нет новых migrations/worker producers. Сборка и runtime не проверялись по просьбе пользователя. Техническое описание (историческая ссылка: ../TASKS50_52_DIAGNOSTICS_README.md; файл отсутствует в текущем checkout).

## Backend phase — genuine worker heartbeat (2026-10-20; source only)

**Status: partial code prepared, acceptance open.** `WorkerHeartbeatReporter` and PostgreSQL heartbeat evidence (20-second interval, 90-second stale policy) are connected to long-running roles, including idle collectors and disabled schedulers. `/api/v1/monitoring/runtime` now distinguishes fresh/overdue/stopped retained instances and independent useful work vs a successful loop. No observed row **still does not prove `missing`**, because host/expected ownership inventory remains unknown. DB migration 20261020234500 plus deploy.sql and 45d cleanup prepared; API/worker require schema update. Heartbeat producer is not enabled for `alerts_once`, `discovery_once` or `lifecycle_once`. Task 56 alert rules are unchanged. **Build/tests/PG/runtime not executed at user's request**; no acceptance checkbox is marked. See [heartbeat readme](../TASK50_WORKER_HEARTBEAT_README.md).

## Прогресс 2026-10-20: операторские декларации ожидаемых ролей

В `runtime` API добавлен слой явно заданных деклараций `Monitoring:ExpectedWorkers`, ограниченный TTL и максимумом записей, с provenance `operator_declared_owner_not_attested`. Это **не** владелец процессов и **не** доказательство `missing`; статус остаётся `unknown` при отсутствии heartbeat. Полная launcher attestation, host/profile ownership и remote security не реализованы. Source-only без сборки/PG приёмки. [Описание](../TASK50_56_EXPECTED_FRESHNESS_README.md).
