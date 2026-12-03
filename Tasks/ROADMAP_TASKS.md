# Production Diagnostics и приоритеты после аудита

[115](TASK_115_PRODUCTION_DIAGNOSTICS.md) — локальный этап и fallback готовы, эксплуатационный gate открыт. [122](TASK_122_ADAPTIVE_MONITORING.md) — независимый дизайн и baseline replay, runtime rollout открыт. После рассмотрения 115 последовательность: 116 Discovery → 123 накопление каталога → 117 qualification → 118 storage → 122 adaptive → 120 classification и исследования. 119 и 121 имеют отдельные gates. [Уточнённый план 107–123](../docs/audit/updated-remediation-roadmap.md) хранит связи и условия переходов. Задачи 107–113 и прежние checkpoint сохранены.

---

# Аудит backend (107/A)

[TASK 114](TASK_114_BACKEND_AUDIT.md) — выполнено в доступном объёме. Исходники и сохранённые срезы сверены, локальные suites пройдены, [отчёт](../docs/audit/backend-audit-summary.md) готов. Следующий предложенный gate — 115, сверка текущей telemetry и release после рассмотрения владельцем. Предложения 116–121 и зависимости в [плане](../docs/audit/backend-audit-remediation-plan.md). Задачи 107–113 остаются в текущей нумерации.

---
2026-11-30 — [TASK 113](TASK_113_INTERMEDIATE_ANALYTICS_ACCEPTANCE.md) завершён и передан на пользовательскую приёмку. Снимок VPS содержит 3309 игр и 6 121 630 наблюдений. Проверены два CSV и диагностический отчёт. TASK 107 ожидает решения пользователя.

# Промежуточный gate перед107 — 2026-11-30

[113](TASK_113_INTERMEDIATE_ANALYTICS_ACCEPTANCE.md): повторная приёмка105106 → readonly preflight/cost estimate → реальные diagnostics/CSV → остановка для пользовательской приёмки.107 закрыт для автоматического перехода независимо от зелёных тестов. Deployment/retention/quotas/operational policies не меняются. Отсутствующий SSH доступ не подменяется productionPASS; независимая подготовка выполняется.

---
# Roadmap аналитики 105–112 — 2026-11-30

Статус: в работе. Это актуальное ТЗ; прежний roadmap ниже — история с сохранёнными доказательствами.

| Задача | Результат | Статус | Базовая зависимость |
|---|---|---|---|
| [105](TASK_105_ANALYTICS_DIAGNOSTICS_BASELINE.md) | Диагностика и качество исторических данных | Локальный срез выполнен; runtime открыт | 104 |
| [106](TASK_106_TEMPORAL_ANALYTICS_V2.md) | Средние CCU по времени и соседние окна | Локальный срез выполнен; calibration отдельно | 105 |
| [107](TASK_107_RESEARCH_QUALIFICATION_FRESHNESS.md) | Research qualification и свежесть | Не начато | 106 |
| [108](TASK_108_CATALOG_MARKET_BASELINE.md) | Сопоставимые когорты и относительный рост | Не начато | 106 |
| [109](TASK_109_RESEARCH_READ_MODEL_EXPORT.md) | Research read model и экспорт | Не начато | 108 |
| [110](TASK_110_MECHANIC_THEME_RESEARCH_TRENDS.md) | Тренды механик и тематик | Не начато | 108 |
| [111](TASK_111_HISTORICAL_AGGREGATES_RETENTION_REVIEW.md) | Проектирование агрегатов и review хранения | Не начато | 105 |
| [112](TASK_112_ANALYTICS_CALIBRATION_DELIVERY.md) | Интеграция, калибровка и локальная поставка | Не начато | 109 |

Последовательность:105 (source audit + bounded diagnostics/export + actual PG fixtures/планы) →106 (RED/temporal V2/GREEN + legacy regression + PG equivalence) →107 и108 →109 и110 →112. 109 требует106/108;110 требует106/108 и согласованный read model при необходимости. 111 design разрешён после105 параллельно107/108; implementation только после отдельного schema/policy решения и equivalence106. Inventory110 можно параллельно, не меняя evidence flow.

Gate105→106: подтверждены текущие code paths и predicates, есть воспроизводимый локальный baseline/test evidence; отсутствие production истории обозначено явно и не блокирует pure расчёт. Для полного live baseline105 оператор должен отдельно разрешить и выполнить read-only сбор. Gate106→новые research consumers: complete/partial semantics и adjacent-window tests проходят; explicit profile/качество сохранены; legacy fields/qualification/exclusion не меняются. Calibration и новый публичный contract не считаются согласованными из-за прохождения unit tests.

Проверки этапов подробно перечислены в каждой задаче. 107–110 требуют actual PG/API/export проверки по scope;111 raw-vs-aggregate/expiry/rebuild после approval;112 scoped regression103/93/94/99 и measured realistic load/calibration/package. Числовые SLA, долгий retention, production deployment и внешний frontend принимаются отдельно.

Текущая точка: локальный gate105→106 пройден. Main956/956, diagnostics6/6 actual PG и legacy PG16/16 PASS0skip; CLI build0/0, error-path smoke и новые ссылки проверены. [Фактический отчёт](../docs/ANALYTICS_IMPLEMENTATION_CHECKS.md). Runtime часть105 и calibration/новые consumers106 остаются отдельными gates.107–112 не начаты; их план не является приёмкой или разрешением на production/новый contract/долгую retention.

---
2026-11-26 — TASK103 → TASK104 завершены: review/GREEN/locked publish → Linux fixtures15+25/native exact-stage smoke PASS → private backup/exact baseline → production binary-only apply PASS → completed jobs/fresh CCU/Visits → 5min36s без scheduler SQL timeouts → SSH cleanup/rejection PASS. Final completed51/deferred30/failed0; весь refresh и длительная эксплуатация не заявляются. [TASK104](TASK_104_STATISTICS_SCHEDULING_DELIVERY.md), [runbook](../docs/VPS_STATISTICS_SCHEDULING.md). Предыдущие checkpoints ниже — история.

2026-11-26 — TASK103/104 возобновлены: source/payload review → local package fixtures/native Linux smoke → проверка фактического baseline VPS и backup → binary-only rollout с rollback → новые jobs/CCU/Visits → cleanup доступа. Production до подтверждения gates не изменяется.

2026-11-19 — Текущее восстановление statistics: [103](TASK_103_STATISTICS_SCHEDULING_FIX.md) RED семантики/transaction policy → минимальный SQL fix → GREEN + связанные PG tests + build; параллельно [104](TASK_104_STATISTICS_SCHEDULING_DELIVERY.md) strict updater/builder tests. После GREEN: locked Linux payload → pinned archive → VPS backup/active-state snapshot → install/health → новые catalog_statistics → observation_saved/fresh CCU/Visits → наблюдение scheduler → SSH cleanup/итог. Production gate до GREEN закрыт; миграций и изменения ресурсных лимитов нет.

2026-11-17 — [102: восстановление TLS](TASK_102_VPS_TLS_RENEWAL.md) выполнено на VPS: SSH preflight → закрытые backups → validate/reload отдельного IP challenge Caddy → staging reconfigure/webroot → production renew/deploy → trusted и authenticated API → dry-run/deploy-hook → повторный verify → удаление временного SSH key/negative auth. Gates PASS; плановая будущая renewal-наблюдаемость и общая TASK87 acceptance остаются отдельными пунктами.

2026-10-25 — [99](TASK_99_CATALOG_READ_OPTIMIZATION.md) → [100](TASK_100_CATALOG_READ_DELIVERY.md) выполнены локально: baseline/semantics24PG → finalSQL/JITpolicy →14 large-history comparisons/cleanup → locked publish → immutable overlay/pin →23 native checks → ready manifest/runbook. Проверки всех локальных gates PASS. Внешний следующий этап — операторский Deploy-CatalogRead.cmd, actual catalogue health и live-наблюдение.

2026-10-25 — План95–97 локально выполнен: [95](TASK_95_UNIVERSE_SCAN_REVIEW_FIXES.md) RED regressions → исправление → main919/targeted105/quota7 GREEN. [96](TASK_96_UNIVERSE_SCAN_INSTALLER.md) installer21/builder22 fixtures PASS. [97](TASK_97_UNIVERSE_SCAN_DELIVERY.md) locked publish → immutable delta → archive/launcher pin → native/backup/migration verification → ready manifest завершены;21 native checks PASS, cleanup=true. Следующий внешний этап — операторское применение на VPS по [runbook](../docs/VPS_UNIVERSE_SCAN.md), затем live-наблюдение; локальная приёмка не подменяет их.
2026-10-24 — Текущий этап [94](TASK_94_UNIVERSE_SCAN.md), локально выполнен. Scanner → registry/policy → worker/DI/cleanup/readside → regression завершены: build0/0, main917/targeted103/quota7 PASS, SQL24 дважды и PG cleanup=true. [Настройки и ограничения](../docs/UNIVERSE_SCAN.md). Внешняя последовательность: управляемая migration24, затем новые binaries/config scheduler+collection; реальные volume/cadence/trial observations и VPS rollout не выполнялись и не подменяются локальными результатами.

2026-10-23 — [93](TASK_93_QUOTA_DEFERRAL.md): исправление local shared_rate_limited, которое сейчас расходует MaxAttempts. Durable defer/Worker/adapter regression и новый small update в работе. VPS93 не применён; Task92 подтверждён live, его сбор затронут quota failures.

2026-10-23 — [92](TASK_92_BATCH_CATALOG_STATISTICS.md): локальная реализация и финальный пакет V2 готовы. Main894/worker15/core11, update safety15, native Linux14 checks PASS/cleanup=true. Новый Deploy-CatalogStatistics.cmd устанавливает1,19МБ, deadline91/credentials/history/budget сохраняются. VPS применение и фактическое время цикла открыты.

2026-10-23 — [92](TASK_92_BATCH_CATALOG_STATISTICS.md): пользователь поручил пакетное обновление статистики каталога с ориентиром пять минут. Application/Persistence, Worker и малый update ведутся параллельно; локальная реализация в работе, новая VPS поставка ещё не применена. TASK91 установлен по сообщению пользователя; его сутки live-наблюдения открыты.

2026-10-23 — [91](TASK_91_DAILY_DISCOVERY_BOOTSTRAP.md): локальная реализация и малое обновление готовы; фактические проверки/ограничения в runbook задачи. VPS rollout и сутки наблюдения открыты. Five-minute batch statistics исследован, не реализован.

2026-10-23 — [91](TASK_91_DAILY_DISCOVERY_BOOTSTRAP.md): policy → worker/capacity → регрессия/Linux publish → малый проверенный update → операторское применение/live. Первые два этапа локально реализованы, проверки и поставка в работе; внешний rollout не принят.

# Roadmap backend задач 76–90

Expanded modes87: операторский helper/restart подтверждены; read-only API Recommendations29, новый collection/scheduler running, Candidate server opt-in=true. Следующий gate — Candidate control=false→true через UI; Developer live results пока0. [Текущий checkpoint](../docs/VPS_EXPANDED_DISCOVERY.md).

2026-10-23, [87](TASK_87_SERVER_PROFILE_READINESS.md): по явному запросу пользователя подготовлено включение Candidate/Recommendations/Developer; Genre уже в Charts расписании. Переход: локальный helper smoke/review PASS → оператор применяет [команды](../docs/VPS_EXPANDED_DISCOVERY.md) → Candidate control → live source/candidate проверка. Применение и live результат пока не заявлены.

2026-10-23: [87 live](../docs/VPS_LIVE_ACCEPTANCE_2026_10_23.md) продвинут — клиент Compatible/HTTP200/каталог132, UFW8443 any IP по указанию оператора, Charts Discovery/Measurements revision2 включены; API подтвердил автоматический Discovery и очередь132 замеров без failed jobs. Первые успешные collection measurements и эксплуатационные renewal/backup/restore gates остаются открытыми.

Новый checkpoint 2026-10-22: пользователь завершил VPS installer90, все 6 этапов PASS (production IP TLS, simulated renewal/hook, PostgreSQL, auth/capabilities/identity, API/workers). Текущий gate87 — Windows trusted HTTPS и клиентская приёмка; фактическое плановое renewal/backup/restore ещё открыты. Указание ниже об отсутствии actual deployment историческое.

Текущая ветка 2026-10-22: [90](TASK_90_SIMPLE_VPS_INSTALLER.md) выполнена — новый ready archive/установщик и атомарный descriptor проверены (13 safety/resume, 11 archive, 6 handoff, 12 actual runtime checks PASS/cleanup=true) → оператор запускает Deploy-Server.cmd → [87](TASK_87_SERVER_PROFILE_READINESS.md) принимает реальный production certificate/renewal/systemd/API/БД/workers и подключение remote клиента. [Текущий отчёт](../docs/VPS_INSTALLER_VERIFICATION.md). Уже подтверждены Ubuntu/SSH/update/Docker/UFW/Certbot 5.8.0/staging IP dry-run/snap timer. Домен/DNS не используются, local user DB/Drive/YouTube не меняются. Actual VPS app deployment пока не выполнялся.

Ниже сохранён предыдущий общий roadmap2026-10-21; промежуточные ручные checkpoints вынесены в [историю](../docs/history/VPS_MANUAL_SETUP_CHECKPOINTS_2026_10_22.md).

Дата: 2026-10-21. **Исполнение в работе.** Parent — [TASK](TASK.md). Политики v7 pilot, двух technical singletons, отдельных researcher tokens, first-contour расписания и daily KPI history приняты пользователем. Deployment и live provider access имеют самостоятельные gates.

## Последовательность и gates

| Этап | Задачи | Ожидаемый результат | Зависимости и условие перехода | Статус |
| --- | --- | --- | --- | --- |
| A | [76](TASK_76_LOCAL_BACKEND_VERIFICATION.md) | Актуальная локальная build/unit/disposable-PG/readiness база | Не создавать пользовательскую БД автоматически; отдельно access/config vs code failure | Изолированная база принята; пользователь явно отложил rollout своей БД |
| B1 | [77](../docs/history/BACKEND_77_OPERATIONAL_RETENTION_ACCEPTANCE.md) | Принятая scope/retention политика двух operational singletons и ограниченная реализация | Decision параллельно 76; DDL/PG acceptance после 76. Exact-cutoff/reinit/revision/event ordering/cursors проверены | Выполнено, narrow scope принят и проверен |
| B2 | [78](TASK_78_ANALYTICS_POLICY.md) | Approved analytics definitions/calibration/reference cases | Может идти независимо 76. Gate — явные решения, не draft coefficients | v7 pilot принят; реальная calibration открыта |
| B3 | [82](TASK_82_SOURCE_CAPABILITIES_COVERAGE.md) | Source permission/capability/history/quota matrix | Может идти параллельно; manual/unavailable остаются допустимым результатом. Implement только approved access | Research выполнен; access gates открыты |
| C1 | [79](TASK_79_METADATA_CLASSIFICATION_COMPLETENESS.md) | Metadata/identity/categories и representative classification evidence | Metadata inventory независимо; новые types/independence ждут 78, storage tests — 76; package/legacy gate | Code/schema/tests/Contracts 1.1.0 PASS; real corpus открыт |
| C2 | [83](TASK_83_SOURCE_SCHEDULING_RESEARCH_HISTORY.md) | Durable source/capture cadence, quotas и наблюдаемая history |76/77 + согласованные cadence 78/access 82; concurrent/restart/TTL и live gates раздельны | First contour реализован/проверен; accumulated history не принята, YouTube recurrence отложен пользователем |
| D1 | [80](../docs/history/BACKEND_80_PRODUCT_SCORING_ACCEPTANCE.md) | Versioned scores/phases/confidence с explanations | Approved 78 + нужные 79/82 входы; missing остается null. Replay/boundaries/snapshot+CSV compatibility | Выполнено: pilot/Contracts/actual native и exact EXE PASS |
| D2 | [81](../docs/history/BACKEND_81_SNAPSHOT_RANKINGS_ACCEPTANCE.md) | Server product catalog/mechanic/theme rankings |80 и aggregation политика 78; metadata 79. Stable scope/order/pages/expiry before frontendF81 | Выполнено: snapshot rankings, actual wire/native и exact EXE PASS |
| E1 | [84](../docs/history/BACKEND_84_DASHBOARD_REPORTS_ACCEPTANCE.md) | Принятые read API slices для dashboard/cards/reports | Reports list независимо; daily KPI history отдельно от будущего общего score | Выполнено: reports/history HTTP/PG/Contracts, actual wire/native и exact EXE PASS |
| E2 | [86](TASK_86_LIVE_INTEGRATIONS_ACCEPTANCE.md) | Real Redis/Drive/provider acceptance и token lifecycle |76 + access 82; внешние writes/cleanup только в разрешённом scope, mocks не live | Redis TCP/PG PASS; новая работа и live-проверки Drive/YouTube отложены пользователем |
| R1 | [85](../docs/history/BACKEND_85_REMOTE_API_ACCEPTANCE.md) | Auth/profile/handshake и safe remote diagnostics | Model доступа сначала; local behavior сохраняется; isolated auth/compatibility tests доF82 | Выполнено и архивировано; actual VPS остаётся 87 |
| R2 | [87](TASK_87_SERVER_PROFILE_READINESS.md) | Minimal server profile/runbook/TLS/secrets/lifecycle policy |77/85; внешнее deployment permission/access отдельно | Локальная runtime 10.0.13 поставка/audit/8 HTTPS cases PASS; VPS доступа нет |
| R3 | [90](TASK_90_SIMPLE_VPS_INSTALLER.md) | Проверенный self-contained Linux архив и launcher descriptor | Accepted 87 topology / 85 auth; actual rollout отдельно после передачи оператору | Выполнено: publish/archive/safety/resume/runtime/cleanup PASS |
| F | [88](TASK_88_BACKEND_PRODUCT_ACCEPTANCE.md) | Актуальная conformance и scoped backend acceptance | Обязательные local gates + выбранные 84/86, явные исключения | Матрица/package/native handoff PASS; corpus/live/physical gates открыты |
| Будущее | [89](TASK_89_FIXED_REFERENCE_PRODUCT_HISTORY.md) | Общий historical product score с fixed reference | Отдельная политика до реализации, не часть принятой daily KPI history84 | Отложено по выбранному scope |

## Допустимая параллельная работа

- 76 выполняет verification/configuration; 78 принимает analytics decisions; 82 исследует permitted capabilities; 77 принимает scope policy. Они могут идти параллельно до зависимого DDL/code.
- 79 может независимо инвентаризировать определённую metadata; categories/independence ждут 78. 83 использует принятые источник/cadence/quota gates, не включает сетевой worker автоматически.
- 80 реализует утверждённые расчёты, 81 потребляет их в read models. 84 получает только готовые конкретные inputs; report-list и existing feed wiring не ждут всей аналитики.
- 85/87 — отдельная remote/server ветка. Приёмка локального ядра 88 может честно оставить её отложенной, сохранив target requirements в плане.
- Изменения общего Contracts/DI/schema имеют согласованный rollout. Ни одна frontend задача не получает копии backend algorithms/DTO.

## Cross-repo integration

[Frontend F80](../../Roblox-Trends-WinForms/docs/history/FRONTEND_80_DASHBOARD_ACCEPTANCE.md) ждёт конкретного 84 slice; существующий research feed может использовать уже доступный API. [F81](../../Roblox-Trends-WinForms/docs/history/FRONTEND_81_ANALYTICS_REPORTS_ACCEPTANCE.md) ждёт нужных 79/80/81/84: metadata/classification, scores/rankings или reports принимаются отдельными срезами. [F82](../../Roblox-Trends-WinForms/docs/history/FRONTEND_82_REMOTE_PROFILE_ACCEPTANCE.md) ждёт 85. [F78](../../Roblox-Trends-WinForms/docs/history/FRONTEND_78_REMAINING_ACTIONS_ACCEPTANCE.md) и [F79](../../Roblox-Trends-WinForms/Tasks/TASK_79_UI_ACCEPTANCE.md) — независимые клиентские действия/приёмка; их наличие не требует новых неподдержанных backend функций.

## Проверки переходов и сохранение прогресса

Для каждого этапа выполнять проверки из конкретного TASK и сохранять фактические команды/exit/logs/limitations. Принятый source-doc не равен implementation, build не равен runtime, fixture не равен live, readiness не равен source health/auth/Contracts compatibility. Все чек-листы исходно открыты; статусы TASK/roadmap/backlog актуализируются по факту.

Текущий integrated checkpoint: Release 0 warnings/errors, 883 unit/API, 33 Contracts и 299 real-PG PASS, 0 skip; recurrence83/history84/auth85 включены. Поздние capabilities/Drive проверки перечислены отдельно в [матрице](../docs/BACKEND_PRODUCT_ACCEPTANCE_2026_10_21.md). Schema 23 повторно применена на disposable PG, exact 1.1.0 опубликован и импортирован; actual wire/native package handoff PASS. Исторический 75 сохранён в [отчёте](../docs/BACKEND_STARTUP_DIAGNOSTICS_REPORT.md).
