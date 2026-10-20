**2026-10-20 Task 64 — локальный проверочный срез:** lifecycle mapping/snapshot и обнаруженные runtime/test-fixture ошибки исправлены; Release-сборка решения 0 ошибок/предупреждений, полный существующий набор 993/993 без пропусков, включая PostgreSQL 194/194. Это снимает блокер сборки/fixture, сохраняя открытой продуктовую/live-приёмку прежних функций; deployment и прикладные базы не менялись. [Задача](TASK_64_LIFECYCLE_MODEL_SNAPSHOT.md), [отчёт/TRX](../reports/2026-10-20-task64-model-snapshot-and-tests.md). Исторические source-only срезы ниже относятся к моменту их записи.

**2026-10-20 Task 56 phase 2:** stale worker-instance heartbeats, manual evaluator и nullable incident scope добавлены в source-only; новая миграция, build/PG/тесты и автоматический мониторинг не выполнены. [Readme](../TASK56_WORKER_HEARTBEAT_INCIDENTS_README.md).

**2026-10-20 Task 50 heartbeat:** код producer и runtime evidence в локальном backend подготовлен, новый migration 20261020234500, обязательна общая интеграционная приёмка. Expected role ownership, snapshot security и Task 56 health-alert расширение ещё открыты. [Task 50](TASK_50_MONITORING_PROCESS_HEALTH.md) · [readme](../TASK50_WORKER_HEARTBEAT_README.md).

<a id="monitoring-observability"></a>
## Текущее направление — Tasks 50–56, 2026-10-20

По решению пользователя перенесены перед интеграционной приёмкой (этапы 1–2 временно пропущены); параллельный WinForms и Linux/server migration не входят в этот backend-патч. **Первая порция Tasks 50–52 — код подготовлен, не принят**: queue browse/summary, retained catalog coverage, honest runtime unknown. Требуется heartbeat producer, scope-safe snapshot и общая приёмка. Код Task 53 (persisted business-event feed) подготовлен, но без PostgreSQL/runtime проверки; Task 54 — bounded local read-only games table (partial; mutable metadata/PG acceptance open); Task 55 — local read-only Game Growth Card (первые bounded pages, фактические разрывы/рост/квалификация) подготовлен без нового UI; Task 56 — подготовлена первая manual-only job incident backend-фаза с bounded evaluator, persistent open/resolve/read API и новой миграцией; process heartbeat/measurement due/quota, автоматическая оценка и приёмка всё ещё открыты. Состояние описано в readme (историческая ссылка: ../TASKS50_52_DIAGNOSTICS_README.md; файл отсутствует в текущем checkout). Автоматическая сеть Discovery и Scheduler не менялись; **Task 56 добавляет новую PostgreSQL-миграцию**, но она не применялась. .NET/PG не запускались по просьбе пользователя.


## Task 20 2026-10-20 — фаза 7: Trend Discovery Feed

**Статус: финальная кодовая фаза подготовлена; Task 20 всё ещё не прошёл runtime/PG-приёмку.** Создан on-demand `/api/v1/roblox/trend-discovery-feed` поверх current Opportunity, observed Lifecycle и mechanic×theme pairs. Подборка различает двухдневно подтверждённый `research_now` одиночной метки, однократно наблюдённую `research_candidate` пару, `watch` и `context` для реально сохранённой смены стадии. Никакого числового score, отдельных запросов к Roblox, алертов, новых миграций или Scheduler. Источники с превышением capacity не дают частичный рейтинг; truncation/нехватка history отмечены. **.NET build, тесты и PostgreSQL не запускались по просьбе пользователя** — чекбоксы приёмки ниже не отмечены. [Детали](../TASK20_TREND_DISCOVERY_FEED_PHASE7_README.md).

## Task 20 — фаза 6: Mechanic × Theme combinations (2026-10-20)

**Статус: код подготовлен; runtime/приёмка открыты.** Read-only `/api/v1/roblox/mechanic-theme-combinations` строит пересечения *одной игры* с accepted+current механикой и темой, сравнивает рост пары по одним и тем же Task 19 окнам с двумя **исключающими пару** baseline, показывает знаменатели, недостающие данные и причины `research_candidate/watch/no_signal/insufficient_evidence`. Уникальные UniverseId учитываются по каждой паре один раз. Нет Opportunity Score, новых миграций, Roblox HTTP и изменений Scheduler. .NET/test/PG не запускались по просьбе пользователя; [подробности](../TASK20_MECHANIC_THEME_COMBINATIONS_PHASE6_README.md).

# Task 20 — фаза 5: Opportunity Detection (2026-10-20)

> **2026-10-20, Task 56 phase 3:** opt-in automatic incident evaluator в scheduler host подготовлен (default off, 5 минут). Runtime-приёмка открыта; см. [README](../TASK56_AUTOMATIC_ALERT_EVALUATOR_README.md).

**Статус: код подготовлен, приёмка не проведена.** Добавлены read-only `/api/v1/roblox/opportunities`, ordinal research priority, evidence/cautions, строгая связь с `Early Signals` и **фактически сохранёнными** Lifecycle-снимками. Никакого числового Opportunity Score без внешних и competition-данных. Новых миграций, Scheduler, Roblox HTTP или автоматических оповещений нет. Компиляция/тесты/PG по просьбе пользователя отложены. [Описание](../TASK20_OPPORTUNITY_DETECTION_PHASE5_README.md).

## Task 20 — фаза 4: наблюдаемый Lifecycle (код подготовлен; acceptance pending)

Новый manual-only `lifecycle_once` записывает версии/свидетельства accepted меток в PostgreSQL 1 раз в UTC сутки на набор параметров. Read-only lifecycle API показывает истории и наблюдавшиеся изменения с учётом пропусков (до 45d). Подготовлены EF migration и deploy.sql, но не применены. Сборка, PG и тесты отложены по просьбе пользователя. [Task 20](TASK_20_MECHANIC_MONITORING.md), [readme](../TASK20_TREND_LIFECYCLE_PHASE4_README.md).

## Task 20 — фаза 3: ранние сигналы (исходники готовы, acceptance pending)

Поверх фаз 1–2 добавлен read-only endpoint `/api/v1/roblox/early-signals` с 3-дневной реконструкцией статуса, объяснимыми блокерами и черновой политикой candidate/watch. Никаких фоновых алертов, LLM/неподтверждённой классификации или переноса UI/серверного кода. Миграция первой фазы и интеграционные проверки всё ещё требуются. [Task 20](TASK_20_MECHANIC_MONITORING.md), [описание фазы 3](../TASK20_EARLY_SIGNALS_PHASE3_README.md).

## Task 20 — групповая аналитика (код подготовлен, acceptance pending, 2026-10-20)

Phase 1 metadata+evidence требует миграции, phase 2 группового API добавлена без миграции. Принятие и live-эксплуатация отложены: нет .NET build/PG/API/test проверки. [Task 20](TASK_20_MECHANIC_MONITORING.md), [фаза 2](../TASK20_GROUP_TRENDS_PHASE2_README.md). WinForms/server — параллельные треки.

### Основной backend-трек на 2026-10-20 — Task 20

Реализация UI WinForms (33–39) и серверный перенос (22/развёртывание) выполняются параллельно и не блокируют backend. Task 58: Discovery Search/Developer/Recommendations Graph подготовлены как ограниченные ручные opt-in, periodic activation запрещена до policy/PG/.NET приёмки. Для Task 20, фаза 1, подготовлены description metadata, ручные classification suggestions и проверка свежести evidence; компиляция, SQL migration и тесты отложены по просьбе пользователя. Далее: accepted-only group growth/coverage. [Task 20](TASK_20_MECHANIC_MONITORING.md) · [readme](../TASK20_DESCRIPTION_PHASE1_README.md).

### Task 58 — bounded Recommendations Graph (2026-10-20)

Из предыдущего одностраничного opt-in Recommendations seed подготовлено отдельное явное manual graph-planning (не Scheduler). Установлены пределы 2 roots, depth 2, six work pages, два child edges на узел, запрет второй страницы. Планы и данные проходят через существующую PostgreSQL queue и shared HTTP budget; предел HTTP и pending после исчерпания отличаются, оба отражаются в логах. Приёмка открыта: compilation/.NET/PG/Windows/terms не проверены по просьбе пользователя. [Task 58](TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md) и [инструкция](../TASK58_RECOMMENDATIONS_GRAPH_README.md).

**2026-10-20 Task 58 Developer Discovery:** код manual one-shot publisher/executor подготовлен; проверка C#/.NET, PostgreSQL и live user/group API отложена по просьбе пользователя; policy approval перед любым запуском остаётся открытым. См. [Task 58](TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md) и [инструкцию](../TASK58_DEVELOPER_QUEUE_README.md). Не считать выполненной приёмку Task 58.

## Task 58 — Developer Discovery (2026-10-20)

Подготовлены typed creator provenance, read-only selection и offline contract probe. Следующий переход: реальный bounded user/group response → проверка `data[].id` через Games Metadata / соответствие владельцу → policy gate → только затем очередной opt-in creator adapter с 1 страницей на seed и общим budget. .NET/PG/tests/live не проведены по просьбе пользователя, этап не принят. [Задача](TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md), [инструкция](../TASK58_DEVELOPER_DISCOVERY_README.md). Периодическая активация не разрешена.

<a id="automatic-monitoring-acceptance"></a>
## Текущий этап Task 58 — ручной пакет запросов (20.10.2026)

One-shot Search теперь может объединять до 3 manual/retained-metadata запросов с лимитом <=2 страниц каждый и одним Recommendation seed (до 7 GET суммарно). Изменены только manual worker и документация; Scheduler не активирован. Подробности — [Task 58](TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md), [README](../TASK58_QUERY_BATCH_README.md). .NET/PG/live приемка и policy gate открыты; расширение на другие игры разработчиков не начато.

## Текущее поручение: автоматический мониторинг (2026-10-19)

1. [Task 47](TASK_47_AUTOMATIC_MONITORING_RUNTIME.md) — выполнено: Go tests/build/publish, инструкции и текущий release обновлены, все роли работают.
2. [Task 48](TASK_48_AUTOMATIC_MONITORING_PIPELINE.md) — выполнено: RED→GREEN, полный PostgreSQL 190/190; worker pipeline доказан с restart/two-slot/history.
3. [Task 49](TASK_49_AUTOMATIC_MONITORING_ACCEPTANCE.md) — выполнена стартовая live-приёмка: API ready, все роли, реальные CCU/Visits/favorites history, повторный пятиминутный tick без дублирования текущих jobs. Дальнейшая история/калибровка накапливается работающим приложением.

Пользовательская БД сохраняется; Search/Recommendations не включаются. Полная многодневная live-валидация роста остаётся отдельной от доказательства первого успешного измерения. Прежний roadmap сохранён ниже.

> **Обновление 2026-10-19:** подготовлен [Task 41 — квоты и qualified count](TASK_41_SHARED_ROBLOX_BUDGET_AND_QUALIFICATION.md), приёмка на Windows/PG ещё открыта; фоновый Search/Recommendations не активирован.

> **2026-10-19 Task 19 / 18B:** добавлена экспериментальная квалификация по двум независимым метрикам и отключённый по умолчанию source-neutral lifecycle с резервом, probe и 45d retention; тесты/миграция/API подготовлены. **Не принят** до .NET/PG/Windows, политики порогов и общих source budgets. [Отчёт](../reports/2026-10-19-task19-qualification-task18b-experimental.md).

> **2026-10-19 Tasks 29 + 28:** исходники общей durable очереди, PG-бюджетов и генератора search terms написаны; тесты подготовлены, **.NET/PG и live-приёмка открыты**. До 26 live/terms и единого Charts-лимитера 30/31 массово не включать. [Отчёт](../reports/2026-10-19-task28-29-source-implementation.md).

> **2026-10-19 Task 27:** реализован в исходниках retained catalog/atomic Charts import/replay, добавлены миграция/deploy.sql и PG-тесты; **приёмка открыта** без .NET/PostgreSQL. 23/A и live/terms 26 тоже открыты. Затем 29. См. [Task 27](TASK_27_DISCOVERY_CATALOG.md).

> **Update 2026-10-19:** boundary fix Task 23/A внесён и покрыт новыми (ещё не исполненными в .NET/PG) тестами; 10 UI-тестов пройдены. Task 26: официальный каталог endpoint-кандидатов и отчёт подготовлены, live HTTP и разрешённый scope не подтверждены. Tasks 30/31 не запускать в массовый фон до их live + terms gate. См. [отчёт](../reports/2026-10-19-task26-source-research.md).

# Порядок реализации backend и перехода на WinForms

<a id="current-execution-order"></a>
## Единый актуальный порядок дальнейшей реализации

**Операционный срез 2026-10-19:** Task 18/A получил первый кодовый этап: Charts UTC daily/6h planning, PostgreSQL tracking и локальный start/stop/status. Все полные acceptance-gates ещё открыты до .NET/PG/Windows и верификации долгого режима; 18/B и 19 не начаты. [Отчёт](../reports/2026-10-19-task18a-charts-monitoring.md).


2026-10-19. Документные уточнения выполнены в [TASK 40](TASK_40_PLAN_CONSISTENCY.md); software-этапы ниже не начаты этим поручением. Проверены содержание/статусы, 736 локальных ссылок в 52 документах, именованные anchors, номера и `git diff --check`; ошибок нет, программные проверки не запускались. Этот раздел задаёт общий порядок, последующие разделы детализируют направления и сохраняют историю, а не назначают конкурирующие приоритеты.

| Направление | Порядок и разрешённая параллельность | Проверяемое основание перехода |
| --- | --- | --- |
| Backend discovery | Начать с 26; параллельно проектировать 27/28/29 и read-контракт 32. Затем реализовать 27/29, генератор 28 по выбранным входам, 30 и 31 по их собственным зависимостям, итоговый 32 | Допустимый доступ и identity/continuation из 26, атомарные catalog/frontier из 27/29; 30 требует 28, 31 не ждёт 28/30 при пригодных Charts seeds. Совместный rollout Charts требует исправления 256/257 и релевантной приёмки 23/A |
| Базовые замеры и рост | Пригодные 17/23/A → 18/A + 23/B → 19; после оснований — 23/C и 20 | 18/A запускает базовый Charts-сбор/retention/recovery без ожидания отбора/резерва. 23/B использует 18/A. Для приёмки 19 нужны пригодные ряды 18/A; жанровые результаты также требуют 23/B |
| Расширенный корпус и резерв | 18/B после 18/A, handoff/каталога 27, согласованной квотной координации 29 и политики 19; подключать фактически готовые источники 30/31 без ожидания второго | Нет цикла: 19 зависит от 18/A, а не 18/B. 18/B подключает retained кандидатов и исполняет решения active/reserve/return; новые параметры согласуются до их кода. API/UI 32/36 получают состояние и счётчики по готовности оснований |
| WinForms | Параллельно начать 34; проектировать 35/38. После размещения клиента/контрактов — shell 35 и native discovery parity 36; 37 и остальные части 36 подключают готовые capabilities; runtime 38 и приёмка 39 по своим gates | Клиентский дизайн не ждёт source research, но работа экранов подтверждается API. Фоновый базовый сбор 38 использует 18/A, расширенный lifecycle — 18/B. Desktop parity принимается раньше полного продукта, все обязательные функции нужны для завершения 33 |

Начало накопления не ждёт полного клиента, завершения всего 26–32 или резерва. Закрытие полного инструмента 33 требует соответствующих незавершённых backend-оснований. Linux 22 и внешнее развёртывание остаются отдельными направлениями. Числа 100 CCU/10 000 кандидатов не превращаются этим порядком в согласованную политику отбора или лимит активных игр.

<a id="winforms-migration"></a>
## Переход на WinForms — задачи 33–39

Срез: 2026-10-19. **ТЗ подготовлено; реализация клиента/runtime и переключение не начаты.** [TASK 33](TASK_33_WINFORMS_MIGRATION.md) — основная спецификация; [TASK.md](TASK.md) — текущее документное поручение. Выбор web-клиента TASK 21 заменён WinForms; действующий browser UI 25 и пакет 24 сохраняются до приёмки нового пути. Backend-реализация здесь, WinForms-код — в отдельном клиентском проекте, размещение определяет 34.

| Этап | Зависимости и параллельность | Результат / проверяемый переход | Статус |
| --- | --- | --- | --- |
| [33 Полное ТЗ](TASK_33_WINFORMS_MIGRATION.md) | Текущие документы/API и запрос пользователя | Границы, wireframe/экраны, сценарии, lifecycle, данные, release и критерии полного результата описаны | Подготовка выполнена; реализация не начата |
| [34 Архитектура/API](TASK_34_WINFORMS_CONTRACTS.md) | Начало реализации; дизайн 35/38 параллельно, backend 26–32 независимо | Отдельный client source/Contracts, совместимость/защита, точные contracts и реализация gaps; numeric analytics rules до зависимого кода | Не начато |
| [35 Native shell](TASK_35_WINFORMS_SHELL.md) | Дизайн параллельно 34; клиентский код после размещения | Окно/навигация, tokens/controls, DPI/keyboard/resize evidence; оболочка не выдаётся за готовые данные | Не начато |
| [36 Каталог/мониторинг](TASK_36_WINFORMS_CATALOG_MONITORING.md) | 34/35; части по gates 23/A, 26–32, 18/A→19/23B/C; резерв после 18/B | UI→job→DB→сохранённый run/restart; затем retained каталог, history/1/3/7-day графики и отдельные состояния наблюдения/отбора | Не начато |
| [37 Аналитика/workspace](TASK_37_WINFORMS_ANALYSIS_WORKSPACE.md) | 34/35 и соответствующие backend capabilities; параллельно 36 | Review/механики/темы, анализ/комбинации, import/content, jobs/reports/export; все кнопки поддержаны реальным API | Не начато |
| [38 Host/release](TASK_38_WINFORMS_RUNTIME_RELEASE.md) | Дизайн с 34/35; базовый lifecycle после 18/A, расширенный после 18/B; интеграция с 36/37 | Один независимый host/профиль, все нужные роли, close UI≠stop collection, self-contained пакет, update/backup/rollback | Не начато |
| [39 Приёмка/cutover](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md) | Проверки готовых срезов раньше; cutover после подпунктов contracts/security/parity/lifecycle; полный gate после закрытия всех обязательных 34–38/оснований | Windows evidence, данные/recovery/DPI/безопасность, ярлык открывает WinForms, проверенный rollback и полная продуктовая приёмка отдельно | Не начато |

Desktop parity с текущим discovery можно принять раньше полного инструмента. Закрытие 33 требует также готовых мониторинга/аналитики/всех обязательных экранов: отсутствие формулы нельзя скрыть отключённой кнопкой. Корректные manual/unavailable источники отражаются явно. Не ждать полного UI для начала накопления после готовности backend; 26–32 и 18–20 не отменены. Linux 22 остаётся серверной переносимостью, внешний deploy отдельно; WinForms остаётся на Windows.

После подготовки реализация не запускалась. Клиентская точка старта — 34 и независимое проектирование 35/38 в рамках [единого порядка](#current-execution-order), параллельно backend 26 и проектированию 27/28/29; старые backend gates ниже сохраняют силу. Проверены содержание/номера/локальные ссылки/`git diff --check`, новые build/test/live/БД/Windows UI не выполнялись.

<a id="discovery-expansion-stage-one"></a>
## Первый этап расширения Discovery — задачи 26–32

Срез: 2026-10-19. **Документная подготовка выполнена; 26 изучен документально, исходники 27 подготовлены, приёмки открыты.** Приоритет нового оформления — накопительный каталог, автоматический Search и рекомендации с общей durable очередью, затем API/локальная приёмка. История прежнего roadmap сохранена ниже. Подробные границы/продуктовые решения — [TASK.md](TASK.md) и [интервью](../.agents/references/BACKLOG.md#discovery-expansion-interview-2026-10-19).

| Этап | Зависимости и допустимая параллельность | Ожидаемый результат и проверяемое условие перехода | Статус |
| --- | --- | --- | --- |
| [26 Источники](TASK_26_DISCOVERY_SOURCE_RESEARCH.md) | Независимое research/design до полной приёмки 23/A; для live-сравнения нужен пригодный Charts evidence | Датированная матрица access/identity/pagination/context/quotas двух источников; ограниченные запросы только при будущем исполнении. Недоступный обязательный источник → явный decision gate/согласование альтернативы, не скрытый обход | Исследование не начато |
| [27 Каталог](TASK_27_DISCOVERY_CATALOG.md) | Дизайн параллельно 26; identity/context после 26, ingestion/checkpoint контракт совместно с 29 | Distinct Universe IDs/origins, first/last seen в retained пределах; локальные PG/idempotency/expiry/rotation/legacy проверки. Перед Charts rollout — gate 23/A | Код подготовлен; .NET/PG/Windows приёмка открыта |
| [29 Очередь](TASK_29_DISCOVERY_WORK_QUEUE.md) | Дизайн параллельно 26/27/28; код после подтверждения route capabilities и согласования атомарности с 27 | Durable work identity/frontier/checkpoint, shared budgets/Retry-After; fake/clock и PG concurrency/crash/stale lease/restart/expiry. Старые jobs совместимы | Реализация не начата |
| [28 Автозапросы](TASK_28_DISCOVERY_QUERY_GENERATION.md) | Дизайн с 26/27/29; входной контракт 27 при его использовании, возможности Search 26; локальный генератор не требует live | Обязательная автогенерация без ручного списка/обязательного LLM; до кода выбрать способ/алгоритм/входы/bootstrap/языки/bounds, локально проверить шум/дубли/циклы/replay/evidence expiry | Реализация не начата |
| [30 Search](TASK_30_DISCOVERY_SEARCH.md) | После 26/27/28/29; можно параллельно 31 | Query→queue→source→catalog и поддерживаемое продолжение; fake/PG/legacy/partial проверки, затем bounded live с фактическим Search-only/overlap результатом без гарантии нового ID в каждом run | Реализация не начата |
| [31 Рекомендации](TASK_31_DISCOVERY_RECOMMENDATIONS.md) | После 26/27/29, не ждёт 28/30 при retained Charts seeds; можно параллельно 30 | Ограниченный graph traversal, visited/path/depth/dedup/resume; fixtures self-loop/cycles/shared children, PG/recovery/expiry, затем bounded реальный smoke | Реализация не начата |
| [32 API и приёмка](TASK_32_DISCOVERY_API_ACCEPTANCE.md) | API/экранный контракт параллельно 27/29; полный backend-сценарий после 26–31 и пригодного Charts gate | Bounded retained read API/два счётчика/provenance/UTC/newness/progress, HTTP/PG checks и Windows restart/resume. Новый клиент — WinForms 33–39, текущий 25 переходный; отдельный сервер не требуется | Реализация/приёмка не начаты |

### Условия переходов и открытые решения

- До интеграции обеих новых веток должны быть подтверждены допустимые источники 26 и транзакционный каталог/frontier 27/29. Автогенератор 28 обязателен для штатного Search, не переносится в optional backlog.
- Принята обязательность автоматической генерации; способ/алгоритм/входы, bootstrap/языки/seed-слова и обоснованные budgets ещё требуют выбора и обоснования. Извлечение из названий/доступных описаний и жанров — вариант исследования. Не назначать LLM, платные зависимости или произвольные продуктовые числа. Существенное отсутствующее решение пользователя — gate перед зависимой реализацией.
- Совместный rollout с Charts требует устранения уже записанного в [TASK 23/A](TASK_23_ROBLOX_GENRE_DISCOVERY.md) конфликта 256/257 и релевантных legacy/v2/PG/partial проверок. Это прежний остаток, не новая задача-дубль. Его наличие не блокирует исследование новых источников и независимое проектирование.
- [TASK 17](TASK_17_ROBLOX_CHARTS_DISCOVERY.md) имеет основной Windows smoke, оставшаяся широкая регрессия открыта и отложена. [TASK 24](TASK_24_WINDOWS_RELEASE.md)/[TASK 25](TASK_25_DISCOVERY_CATALOG_UI.md) не полностью приняты: при локальном runtime фиксировать пригодность текущего backend bundle отдельно, а не автоматически закрывать старые задачи.
- Для 32 сначала backend API и клиентский контракт. Новый основной клиент — [WinForms 33–39](#winforms-migration), прежний 21 заменён. 25 остаётся переходным web UI, его расширение не требуется по умолчанию. Полный клиент не является предварительным условием backend-сценария, native приёмка выполняется по 36/39.
- [TASK 18](TASK_18_LOCAL_MONITORING.md)/[TASK 19](TASK_19_ROBLOX_GROWTH.md) понадобятся для регулярных измерений/резерва/аналитической пригодности, но не для сохранения кандидатов; до них аналитический счётчик unknown. [TASK 20](TASK_20_MECHANIC_MONITORING.md), [TASK 22](TASK_22_LINUX_MONITORING_PORTABILITY.md), ранние тренды и остальные источники остаются отдельными направлениями.
- Каждая зависимость подтверждается результатом и meaningful локальными проверками, не только наличием кода. Отложенная широкая финальная приёмка не отменяет локальные unit/fake/contract/PG/recovery проверки новой логики, для них не требуется серверный deployment.

Граница текущего поручения — завершённая документная подготовка, не техническая блокировка и не завершённый software-этап. Проверены согласованность, номера/структура Tasks, входящие и исходящие локальные ссылки и `git diff --check`; software/tests/live/browser/БД не запускались. Для продолжения исполнения начать с 26 и параллельного проектирования контрактов. [Будущая эмпирическая валидация](../.agents/references/BACKLOG.md#discovery-post-launch-validation) остаётся открытой и отделена от локальной корректности.

## Сохранённый roadmap предыдущих этапов

Срез: 2026-10-19. **Исходники TASK 23/A подготовлены; финальная локальная приёмка ожидает .NET/PostgreSQL и ограниченный live smoke.** Локальный backend MVP проверен; полная продуктовая приёмка частична. Общее состояние — [TASK.md](TASK.md). Неизвестные правила аналитики и отсутствующие доступы не выдаются за реализованные возможности.

| Этап | Зависимости и проверенный результат | Фактическая проверка | Статус |
| --- | --- | --- | --- |
| [02 Foundation](TASK_02_FOUNDATION.md) | SDK, Domain/Contracts/Application/API | Контракты, HTTP, сборка | Выполнено |
| [03 Persistence/jobs](TASK_03_PERSISTENCE_JOBS.md) | После 02: 10 таблиц, миграции, очередь, retention | Реальный PostgreSQL: конкуренция, recovery, cutoff и блокировки lease | Выполнено |
| [04 Roblox](TASK_04_ROBLOX.md) | После 03: реальные метрики и отдельный worker | Fake HTTP и реальный pipeline source → DB → API | Локальный этап выполнен |
| [05 Analytics/cache](TASK_05_ANALYTICS_CACHE.md) | После 04: immutable snapshots и ограниченный Redis fallback | Расчёты, PostgreSQL, 25 cache-тестов; live Redis не проверен | Локальный этап выполнен; полный рейтинг остаётся |
| [06 Sources](TASK_06_SOURCES.md) | После 04, независимо от 05: YouTube и capabilities | 47 тестов адаптера, 16 внешнего PostgreSQL pipeline; live credentials отсутствуют | Локальный этап выполнен |
| [07 Export](TASK_07_EXPORT.md) | После 05: JSON/CSV, durable Drive jobs | 32 теста, включая 10 PostgreSQL; настоящий upload не выполнялся | Локальный этап выполнен |
| [08 Acceptance](TASK_08_ACCEPTANCE.md) | После 03–07: инструкция и автоматическая приёмка | 290 тестов, build/audit, реальный crash/restart worker | Локальная приёмка выполнена; полная частична |
| [09 Временные окна](TASK_09_TEMPORAL_ANALYTICS.md) | После локального MVP: свежесть, baseline, асинхронные когорты и объяснимый рост | v2, 42 snapshot/8 reader/27 export unit; полный прогон 324, build 0 warnings/errors | Выполнено |
| [10 Связи и классификация](TASK_10_CONTENT_CLASSIFICATION.md) | После 03/06/09: предложения, review, relatedVideos и provenance меток | Полный прогон 423, build 0 warnings/errors; HTTP/PostgreSQL, migrations/review/retention, локальная схема обновлена | Локальный этап выполнен |
| [11 Внешние индикаторы](TASK_11_EXTERNAL_INDICATORS.md) | После 09/10: metadata, accepted corpus, четыре согласованных показателя | 502 tests, build 0 warnings/errors; unit/fake/PostgreSQL, строгие пропуски, версии, expiry, JSON/CSV и локальная migration | Локальный этап выполнен |
| [12 Ускорение Visits](TASK_12_VISITS_ACCELERATION.md) | После 09/11: разность двух недельных скоростей, третья точка и evidence | 563 tests, build 0 warnings/errors; signed formula, история/expiry/capacity, legacy JSON/CSV | Локальный этап выполнен |
| [13 Google Trends import](TASK_13_GOOGLE_TRENDS_IMPORT.md) | После 06/12: ручной CSV, common context, bindings и immutable batch | 707 tests, build 0 warnings/errors; parser/API/PostgreSQL, replay/expiry/cleanup, migration локально | Локальный этап выполнен |
| [14 Search analytics](TASK_14_SEARCH_ANALYTICS.md) | После13: один explicit batch, недельные средние/delta и scores | 810 tests, build 0 warnings/errors; explicit batch/scores/provenance/expiry/capacity/legacy | Локальный этап выполнен |
| [15 External interest](TASK_15_EXTERNAL_INTEREST.md) | После 14: утверждённое среднее двух нормализованных внешних индикаторов | 836 tests, build 0 warnings/errors; domain/composition/PG/JSON/CSV/legacy | Локальный этап выполнен |
| [16 ТЗ мониторинга](TASK_16_ROBLOX_CHARTS_MONITORING.md) | Интервью и требования локального мониторинга, отдельного клиента и Linux | Основные ответы зафиксированы, задачи/ссылки/риски проверены; код не менялся | Подготовка выполнена |
| [17 Charts discovery](TASK_17_ROBLOX_CHARTS_DISCOVERY.md) | После 16: доступ, пагинация двух подборок, контекст и coverage | Реальный discovery smoke (155 Universe ID), immutable run/jobs/API/worker, bounded errors/throttle, additive 20 MiB migration и тестовый UI; после правок повторный build/tests/smoke остаётся открытым | Основной Windows smoke принят; полная регрессия отложена к финальной приёмке, задача полностью не закрыта |
| [23/A Жанровое discovery](TASK_23_ROBLOX_GENRE_DISCOVERY.md) | На базе 17: общий каталог/план/механизм, 2 общих + 14 объявленных жанровых подборок, сохранение/API и текущий UI; готовность 18/19 не нужна | Исходники и новые тесты прочитаны; запись предыдущего UI-этапа: 10 JS tests/моковый Chromium. .NET/contract/fake/PG/legacy/bounds/partial и ограниченная приёмка каждой выдачи открыты | Код и UI внесены; приёмка открыта, в текущем аудите tests/build не запускались |
| [18/A Базовый мониторинг](TASK_18_LOCAL_MONITORING.md) | После пригодных 17/23/A: фоновый Charts-сбор, 24h/6h, follow-up 14d и retention; не ждёт 19/18B | Start/stop/restart/scheduler/fencing, 14d и ротация через 45d без потери допустимой истории | Не начато |
| [23/B Жанровые замеры](TASK_23_ROBLOX_GENRE_DISCOVERY.md) | После 23/A и 18/A: включение unique union в суточный/6h сбор, memberships/last-seen/follow-up; не ждёт 18/B | Общая очередь/квоты, dedup слотов, 14d/45d/expiry/recovery; bounded отсутствие не доказывает исчезновения | Не начато |
| [19 Рост и отбор](TASK_19_ROBLOX_GROWTH.md) | После 18/A: 6h ряды/1d/3d/7d, история/API и политика пригодности/роста; для retained счётчиков — 27 | До кода согласовать окна/достаточность/отбор, отдельно подтвердить CCU или темп Visits; без искусственного общего балла | Не начато |
| [18/B Расширенный lifecycle](TASK_18_LOCAL_MONITORING.md) | После 18/A, handoff 27, координации 29 и политики 19: кандидаты разных источников, резерв/возврат/редкие перепроверки | Dedup origins/слотов, unknown не отбрасывается, Charts-отсутствие не исключает Search-only игру, policy/version/restart/expiry; 100 CCU не hard cutoff | Не начато |
| [23/C Жанровые рейтинги](TASK_23_ROBLOX_GENRE_DISCOVERY.md) | После 23/B и 19: отдельные показатели внутри жанров/поджанров и API, без общего балла | 1/3/7d, исходный масштаб/пригодная выборка/null/coverage, изменения taxonomy, API/PG | Не начато |
| [20 Механики](TASK_20_MECHANIC_MONITORING.md) | После 19 и существующего 10: описание/правила/review/агрегаты | Accepted-only, expiry, overlapping groups, denominators/median/PG/API | Не начато |
| [21 Браузерный клиент](TASK_21_MONITORING_WEB_CLIENT.md) | Исторический выбор отдельного web-клиента; требования данных используются в 33–39 | Реализация web 21 не начинается, новый клиент проходит WinForms приёмку | Заменено TASK 33; не реализовано |
| [22 Подготовка Linux](TASK_22_LINUX_MONITORING_PORTABILITY.md) | После 18–20: перенос истории/настроек, config autostart/recovery | Disposable backup/restore/TTL/jobs и доступные Linux checks; внешний деплой отдельно | Не начато |
| [24 Windows release](TASK_24_WINDOWS_RELEASE.md) | Независимый способ проверить 17/18/21 на Windows: publish из одного репозитория без исходников в дистрибутиве | Go unit/cross-build есть; Windows .NET publish и UI/PG acceptance ожидаются | Готов к локальной приёмке |
| [25 Каталог discovery UI](TASK_25_DISCOVERY_CATALOG_UI.md) | После 17/24, расширен для 23/A: два режима запуска, динамические подборки/ранги/покрытие, только persisted discovery | В предыдущих записях: JS unit (10), моковый Chromium, Go unit/build; свежих JS/Chromium протоколов в TestResults нет. Реальный Windows/API/PG smoke открыт | Код расширенного экрана внесён; реальная приёмка открыта |

Независимые направления выполнялись с субагентами; переходы подтверждены проверками. Пользователь разрешил исправлять ошибки без остановок по исключению в [TASK_RULES.md](../.agents/references/TASK_RULES.md). Внешнее deployment не выполнялось.

Временные когорты/baseline реализованы в TASK 09, предложения/проверяемые связи и метки — в TASK 10. Четыре YouTube-индикатора реализованы в TASK 11, ускорение Visits — в TASK 12, ручной импорт Google Trends — в TASK 13, поисковые mean/delta и использование в scores — в TASK 14. Сводный внешний интерес реализован в TASK 15. Следующая продуктовая последовательность: competition/freshness, репрезентативная проверка качества; недостающие формулы/пороги/confidence; разрешённые доступы и реальные Redis/YouTube/Drive; безопасность и отдельно разрешённое deployment. Это открытая работа из [BACKLOG.md](../.agents/references/BACKLOG.md), а не результат завершённой локальной приёмки.

На момент предыдущего ТЗ приоритет был **приёмка внесённого 23/A → 18 + 23/B → 19 + 23/C**, затем независимые/зависимые направления 20–22 согласно таблице. Все A/B/C остаются в существующем TASK 23; новые 26–32 описывают отдельное расширение discovery и не заменяют эти задачи. Начало регулярного накопления измерений возможно после 18, не дожидаясь 21; перенос 22 не требует публикации клиента. Прежние неизвестные компоненты Opportunity сохраняются в бэклоге. Актуальная последовательность первого расширения и gate 23/A приведены выше.

Актуализация 19.10.2026: проверены git status/diff и последние commits, текущие исходники backend/UI, новые тестовые сценарии и прежние логи. Подтверждено наличие реализации 23/A в рабочем дереве поверх `1c4fc39`; успешное исполнение новой .NET/PG/live-интеграции не подтверждено. В этом поручении выполнены только чтение и документные проверки содержания/локальных ссылок/`git diff --check`; текущая доступность SDK/БД и развёртывание не проверялись, новые тесты/процессы не запускались.

До закрытия 23/A требуется отдельным изменением устранить найденный статически конфликт 256/257 sorts: adapter выдаёт partial с `SortsObserved=257`, store его отвергает. Открытый пункт и будущая целевая проверка сохранения partial зафиксированы в TASK 23; аудитор код не исправлял. Наличие готовых исходников/скрипта не является успешным переходом к приёмке B/C.

На 19.10.2026 исследование, переданное для документации, даёт 17 жанров, 14 объявленных жанровых sortId и только 2 отдельно проверенных content; приёмка новой интеграции каждой выдачи впереди. Discovery/сохранение/API этапа A не зависит от 18/19/20/21/22; жанровые измерения ждут 18, рейтинги — 19. Backend на сервере ещё не развёрнут; широкая финальная автоматическая/эксплуатационная приёмка отложена пользователем ближе к концу разработки, без закрытия TASK 17 и без отмены локальных проверок новой логики. Подготовка/планирование жанров не требуют предварительного финального прогона 17. После документного этапа внесены код и тесты 23/A; .NET build/tests и внешние live-запросы на этом шаге пока не выполнялись.

## Tasks 57–59: control, live gate and catalog filters

1. [Task 57 — Scheduler controls](TASK_57_SCHEDULER_API_CONTROLS.md): исходники и миграция подготовлены; проверить сборку/PG, затем auth/write/revision и независимые переключатели на работающем Scheduler. **Приёмка открыта.**
2. [Task 58 — Search/Recommendations](TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md): пользователь подтвердил 4 HTTP 200 на Windows PowerShell 5.1; Search page 2 даёт 40 игр с новым sample ID, Recommendations page 2 повторяет все 6. Добавлена offline C# защита от повторов, Search rootPlaceId и тесты; .NET build, catalog overlap, metadata и policy-review остаются открытыми. HTTP automation **не включена**.
3. [Task 59 — каталог](TASK_59_CATALOG_FILTERS_SORTING.md): SQL фильтры/сортировки подготовлены; требуется тесты и PG query plan, затем WinForms-пресет и исправление total вне страницы. **Приёмка открыта.**

Task 57 и 59 можно принимать параллельно; Task 58 не включать в периодический сбор до юридической и технической проверки. Сначала завершить тесты и миграцию на отдельной базе, затем применять к рабочей только с backup.


### Task 58 — creator identity gate (2026-10-20)

- [x] Prepared offline verification of provider IDs against `/v1/games` metadata and typed creator identity; no network/DB in code.
- [x] Prepared manual opt-in PowerShell 5.1 metadata probe with bounded request count.
- [ ] End-to-end verified catalog write and network creator worker: blocked on live contract/policy review and runtime verification.

See [Task 58](TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md) and [readme](../TASK58_CREATOR_IDENTITY_GATE_README.md).


**Срез 2026-10-20, joint Tasks 50/56:** В одном патче реализован отдельный opt-in .NET supervisor (прямой владелец порождённых дочерних workers, fresh owner proof, строгое `missing`) и opt-in контроль новых расписанных collection jobs (сохраняемый due contract, только completed-job отсутствие квалифицированных CCU/Visits). Добавлены два правила alert и миграция `20261021010000_SupervisorAndObservationDeadlines`, но Go launcher не модифицирован. Ни компиляции, ни тестов, ни PostgreSQL миграций/runtime не было. [Описание](../TASKS50_56_SUPERVISOR_AND_DUE_CONTRACTS_README.md).
