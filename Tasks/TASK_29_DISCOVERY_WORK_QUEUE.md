> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 29 — Общая очередь обхода, квоты и восстановление

Статус на 2026-10-19: **исходники общей очереди и регрессионных PG-тестов подготовлены, приёмка и сетевое включение открыты**. Migration/deploy SQL, планы, страницы, seed paths, атомарное завершение, quota state и read-статус реализованы в коде; .NET/PG недоступны в данной среде. Charts limiter пока НЕ разделяет новые PostgreSQL-бюджеты, поэтому multi-source rollout заблокирован до проверки/координации.

## Проблема и ожидаемый результат

Несколько запросов, seeds и источников могут порождать повторные обходы и потерю прогресса после остановки. Нужен общий durable механизм конечной работы, который ограничивает сетевую нагрузку, сохраняет checkpoint и безопасно продолжает полезный обход. Развивать существующие jobs и транзакции без нового broker/framework по умолчанию.

## Критерии приёмки и оставшаяся работа

- [ ] До кода описать work item/run/plan identity, приоритеты и fairness между Charts/Search/recommendations, ключи dedup и допустимость повторной проверки. Не выполнено: одна и та же игра/страница из разных seeds не должна многократно исполняться только ради повторной provenance; все пути происхождения сохраняются отдельно.
- [ ] Зафиксировать согласованный контракт атомарного ingestion+checkpoint+постановки следующих элементов с lease/fencing и recovery. Не выполнено: crash между получением страницы и commit либо конкурирующие workers не теряют страницу и не умножают результаты; транзакционная граница требует проектирования с TASK 27.
- [ ] Определить route/IP/credential budgets по evidence TASK 26, взаимодействие с существующим Charts limiter и координатором локальных процессов. Не выполнено: жанры, seeds и процессы не считаются независимыми квотами; численные лимиты из старых ответов не являются гарантией. Если глобальная координация отсутствует, ограничить допустимый runtime и явно раскрыть scope защиты.
- [ ] Ввести валидируемые конечные depth/request/page/result/byte/time/concurrency/retry/frontier bounds; читать реальные headers/429/Retry-After, конечный backoff и отмену. Не выполнено: таблица значений и worst-case нагрузка обосновываются до кода, произвольные продуктовые константы не утверждены этим ТЗ.
- [ ] Сохранять checkpoint/visited и контекст плана в PostgreSQL в пределах retention 45 суток, не в единственной in-memory структуре. Не выполнено: expiry job/cursor/evidence и смена версии плана имеют явную политику; stale checkpoint не исполняется как достоверное продолжение. Нельзя обещать бессрочный visited или воспроизвести истёкший cursor.
- [ ] Для графа рекомендаций задать visited/depth/seed/path, конечные повторные проверки и циклы; достижение bounds, provider failure и unsupported continuation дают объяснимый partial. Не выполнено: path provenance ограничивается по размеру без молчаливой потери coverage, несколько seeds сохраняют происхождение без взрыва HTTP.
- [ ] После остановки/перезапуска продолжать допустимую незавершённую работу без burst всех пропущенных слотов и фиктивного backfill. Не выполнено: это recovery discovery-обхода, не новое суточное/шестичасовое расписание мониторинга; status API должно различать pending/deferred/partial/failed/expired.

## Зависимости и условия перехода

Опирается на существующие [jobs](../src/Roblox.Trends.Infrastructure.Persistence/PostgresJobQueue.cs) и [fence](../src/Roblox.Trends.Infrastructure.Persistence/JobFence.cs), а не заменяет их отдельной очередью на каждый жанр. Проектирование может идти параллельно [TASK 26](TASK_26_DISCOVERY_SOURCE_RESEARCH.md)/[TASK 27](TASK_27_DISCOVERY_CATALOG.md)/[TASK 28](TASK_28_DISCOVERY_QUERY_GENERATION.md); реализация требует подтверждённых transport capabilities и согласованного ingestion/checkpoint контракта.

[TASK 30](TASK_30_DISCOVERY_SEARCH.md) и [TASK 31](TASK_31_DISCOVERY_RECOMMENDATIONS.md) используют один механизм. Изменения общей job инфраструктуры должны сохранить старые типы jobs, leases/retries/expiry; новые payload/types вводятся совместимо. Перед совместным rollout Charts требуется gate [TASK 23/A](TASK_23_ROBLOX_GENRE_DISCOVERY.md), включая уже записанный дефект 256/257 и релевантные проверки. Runtime-приоритеты не подменяют продуктовый порядок задач.

Мониторинг [TASK 18](TASK_18_LOCAL_MONITORING.md) и Linux [TASK 22](TASK_22_LINUX_MONITORING_PORTABILITY.md) остаются отдельными; локальный Windows runtime достаточен. Операционный read-контракт — [TASK 32](TASK_32_DISCOVERY_API_ACCEPTANCE.md).

## Проверки и точка продолжения

Будущие meaningful проверки: fake clock/HTTP для shared quota, 429/Retry-After, backoff/cancellation, очередей разных seeds; repeated cursor/cycle, каждый конечный bound; disposable PostgreSQL для конкурентного claim/дедупликации, crash до/после checkpoint и ingestion, stale lease после ожидания блокировки, restart/replay/expired cursor и retention всех новых строк. Проверить отсутствие регрессии старых jobs. Не подменять процессный recovery одной проверкой serialization.

Сейчас выполнены только документные проверки содержания/ссылок/`git diff --check`; сборки/tests/jobs/БД не запускались. Точка продолжения — модель атомарного checkpoint и семантической work identity с budget policy. Сводка — [TASK.md](TASK.md), переходы — [roadmap](ROADMAP_TASKS.md).

## Код 2026-10-19 и открытая приёмка

Реализация: `src/Roblox.Trends.Infrastructure.Persistence/PostgresDiscoveryWorkQueue.cs`, контракты `src/Roblox.Trends.Application/Discovery/DiscoveryWorkContracts.cs`, additive migration `20261019160000_DiscoveryWorkFrontier`, обновлённый `deploy.sql`, общее retention cleanup, tests `DiscoveryWorkQueueTests.cs`. Документ с границами и неготовыми gates: [отчёт](../reports/2026-10-19-task28-29-source-implementation.md). Запуск: `scripts/Test-DiscoveryFrontier.ps1` против одноразовой тестовой БД. Новые job-типы не подключены к работающему worker.

**Не отмечать пункты приёмки выполненными**, пока не прошли PG concurrency/crash/429/old jobs/migration проверки, Task 26 и координация Charts+новых бюджетов. Переживание процесса обеспечивается семантическими ключами jobs и атомарным commit к БД, но реальный сценарий перезапуска пока не проверен.
