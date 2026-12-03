## ADR-0037 — Изолированная диагностика и temporal V2 без изменения operational policy

- Дата: 2026-11-30. Статус: локальная реализация и проверка в TASK105/106; statistical calibration и публичное подключение отдельно.
- Основание: прямое поручение пользователя реализовать105→106 по плану после аудита. Legacy SampledMean зависит от плотности samples; point-to-point поля, v7 pilot и UniverseCandidatePolicy уже имеют собственные semantics и consumers.
- Решение: bounded operator-only read-only diagnostics на existing Npgsql/TrendsDbContext; отдельные pure Application temporal calculators с explicit cadence profile, piecewise constant carry, coverage/parts/freshness/reasons, adjacent equal windows. Visits сохраняет отдельную counter семантику с reset/gap проверками и exact boundaries без интерполяции. Диагностический JSON не является новым публичным REST contract. Каталожный freshness воспроизводится отдельно от strict comparable history.
- Альтернативы: замена арифметического SampledMean под прежним именем ломает смысл published fields; reuse private UniverseCandidatePolicy.TrySummarize с partial coverage изменил бы promotion/exclusion. Полная новая аналитическая платформа и materialization до измерений не нужны.
- Последствия: новые вычисления доступны исследовательскому локальному контуру; legacy API, snapshots, jobs, exclusion, quota и TTL45d не меняются. Политика carry/coverage должна передаваться явно; пример15min/85% не является утверждённым universal threshold. PG export имеет row/time/ID bounds; при превышении ошибка вместо молчаливой частичной выборки.
- Проверки: текущие реальные результаты в [отчёте](../../docs/ANALYTICS_IMPLEMENTATION_CHECKS.md), [105](../../Tasks/TASK_105_ANALYTICS_DIAGNOSTICS_BASELINE.md), [106](../../Tasks/TASK_106_TEMPORAL_ANALYTICS_V2.md). Runtime/live baseline, calibration и новый контракт не считаются принятыми локальным suite.
## ADR-0036 — Webroot для IP renewal при coexistence с Caddy

- Дата: 2026-11-17. Статус: принято, применено и проверено на действующем VPS в [TASK102](../../Tasks/TASK_102_VPS_TLS_RENEWAL.md).
- Основание: сертификат API истёк 9 ноября; журнал автоматического Certbot renewal подтвердил повторяющийся bind failure TCP80, занятого Caddy. Таймер оставался active, но standalone challenge не мог выполниться.
- Решение: отдельный host-scoped HTTP IP-блок Caddy отдаёт только /.well-known/acme-challenge/* из /var/lib/roblox-trends-acme; Certbot reconfigure сохраняет webroot authenticator для roblox-trends-ip. Существующие два домена Caddy и прямой HTTPS8443 API сохраняются. Штатный закрытый certificate deploy-hook валидирует/атомарно устанавливает пару и перезапускает активный API.
- Альтернатива: pre/post hooks с остановкой Caddy дали бы повторяющиеся перерывы других сайтов; отдельный webroot не требует остановки. Перевод TLS API на Caddy потребовал бы изменений proxy/trust/endpoint модели и не нужен для ремонта.
- Совместимость: API/Contracts/auth credentials/БД/worker конфигурация не меняются; installer для свежего профиля без Caddy этим решением не переписан. Частные backups сохранены на VPS, временный SSH key удалён.
- Проверка: Caddy validate/reload и сохранение HTTP redirects; ACME staging reconfigure; production renew; совпадение трёх fingerprints; trusted health/authenticated endpoints на VPS и Windows; два прежних домена по HTTPS; dry-run --run-deploy-hooks, повторный API verify, timer active/enabled. Следующее реальное плановое production renewal ещё не наблюдалось. [Результаты и ограничения](../../docs/VPS_TLS_RENEWAL.md).

## ADR-0035 — Суммарный CPU guardrail для backend на 2 vCPU VPS

- Дата: 2026-10-30. Статус: принято и локально реализовано; production применение и наблюдение не выполнялись.
- Контекст: пользователь сообщил об аномальной нагрузке и потребовал жёстко не упираться в 50% server capacity. Точная причина без VPS telemetry не подтверждена. Текущий deployment запускает API и несколько worker instances отдельными systemd services, PostgreSQL — owned Docker container; лимитов CPU не было.
- Решение: для принятого профиля ровно 2 vCPU общий `roblox-trends.slice` ограничивает сумму API/workers значением `CPUQuota=60%` (0,60 одного CPU), PostgreSQL получает Docker `--cpus 0.20`. Backend ceiling равен 0,80 CPU, то есть 40% host capacity; оставшиеся 10 процентных пунктов до 50% являются запасом для OS/Docker/SSH. Fresh installer включает и fail-closed проверяет ограничения. Existing VPS меняет отдельный resumable live-updater: ownership/cpu/cgroup gates, atomic unit/drop-ins, рестарт только active services, effective verification и автоматический rollback.
- Альтернативы: одинаковый `CPUQuota` каждому worker отклонён — сумма процессов превышает общий предел; только application throttling не охватывает PostgreSQL и не является OS-enforced ceiling; `CPUQuota=50%` ошибочно означал бы 25% двухъядерного хоста; немедленная остановка discovery/statistics могла бы снизить нагрузку, но не даёт постоянной верхней границы и меняет product throughput.
- Последствия: API/Contracts/schema/TTL/provider budget/schedules не меняются. CPU throttling может увеличить latency, backlog и lease expiry; обязательны live-наблюдение и при необходимости отдельная корректировка расписаний после измерений. Лимит не охватывает RAM, I/O wait, сеть, load average и системные процессы; поэтому он не доказывает, что общий host metric всегда ниже 50%, но backend оставляет 10% host headroom до этой границы.
- Проверки: RED configuration contract `4 FAIL`; после реализации guardrail suite `8/8` (включая optional worker inventory/resume), archive/package `11/11`, targeted installer `3/3` PASS; Python compile, PowerShell `-CheckOnly` и `git diff --check` PASS. Полный Linux-only installer suite локально заблокирован отсутствием Linux runtime (WSL имеет только Docker Desktop без bash, Docker daemon выключен); незатронутые symlink/OpenSSL cases не запускались. VPS не изменялся.
- Связи: [TASK 101](../../Tasks/TASK_101_SERVER_RESOURCE_GUARDRAIL.md), [runbook](../../docs/VPS_RESOURCE_GUARDRAIL.md), [INFRASTRUCTURE](INFRASTRUCTURE.md), ADR-0028/0030/0032/0034.

## ADR-0034 — Ограниченное чтение истории в каталоге

- Дата: 2026-10-25. Статус: локально реализовано и проверено; готовая binary-only поставка, production rollout отдельно.
- Основание: [98](../../Tasks/TASK_98_CATALOG_TIMEOUT_DIAGNOSIS.md) воспроизвёл timeout30s по общему каталогу при2545 играх/~2,39млн observations; production план показал расчёт всей истории до страницы и широкий freshness subplan.
- Решение: глобальная стадия считает только поля фильтров/сортировки, display-проекция выполняется после LIMIT в том же SQL statement. Freshness — bounded LATERAL по Universe с прежними broad evidence правилами. Ближайший суточный baseline определяется двумя bounded index seeks с сохранёнными [−27h,−21h] границами и tie-break timestamp/UUID.
- JIT: большая fixture выявила задержку компиляции сложного одноразового плана. Browse создаёт собственную read-only транзакцию и применяет SET LOCAL jit=off; после чтения commit возвращает настройки. Внешняя caller transaction остаётся без изменений. Глобальные PostgreSQL настройки не меняются.
- Альтернативы: увеличение client timeout оставляет широкое чтение; сокращение истории меняет продуктовую ценность; новые covering indexes добавляют схему/нагрузку записи. Для этого исправления достаточно SQL/runtime query policy, без миграции/очистки данных.
- Проверка:24 focused PG tests PASS/0skip,14 полных сравнений старого/нового SQL на3000 играх/2400000 observations идентичны. Growth2279→805ms, latest2319→586ms, universe2240→32ms; local tmpfs и cache ограничивают переносимость времени. Bounded scans/page work подтверждены планами; owned cleanup=true. Native Linux23 checks, installer21/builder16 PASS.
- Совместимость: API/Contracts1.1.0, runtime10.0.13/schema24/TTL остаются прежними. Exact97 overlay меняет2 Persistence DLL; конфигурация сохраняется. Установщик проверяет actual catalog GET после переключения и возвращает прежние binaries/service set при провале. [99](../../Tasks/TASK_99_CATALOG_READ_OPTIMIZATION.md), [100](../../Tasks/TASK_100_CATALOG_READ_DELIVERY.md), [инструкция](../../docs/VPS_CATALOG_READ.md).

## ADR-0033 — Управляемая поставка Universe scan и граница кампании

- Дата: 2026-10-25. Статус: локальная поставка проверена и подготовлена; VPS не изменён.
- Основание: повторная проверка TASK94 воспроизвела пропуск начального диапазона после failed auto-seed и promotion по фактам после 30 суток. Пользователь поручил исправить их и подготовить установку.
- Решение: до первого completed checkpoint seed восстанавливается из первой retained forward attempt. Оценка кампании ограничивает время и историю её deadline; достижение до deadline сохраняет силу при задержанной оценке. Нового бессрочного состояния нет.
- Поставка: exact delta поверх statistics92 V2, runtime10.0.13/Contracts1.1.0; оператор запускает Windows launcher с закреплённым SHA. Установщик останавливает writers, сохраняет private custom-format pg_dump, применяет только additive migration23→24 и необходимые runtime grants, затем возвращает исходный набор активных сервисов. Existing credentials, budget, controls и Search deadline сохраняются.
- Отказ/повтор: journal хранит исходные конфиги, release, service states и проверенный backup. При ошибке восстанавливаются binaries/config/services; additive schema24 остаётся. Автоматическое восстановление старого dump поверх текущих данных не выполняется. Перед повторной миграцией schema23 создаётся новый backup; незавершённые dump не принимаются.
- Проверка: regressions RED→GREEN, main919, targeted105+quota7, installer21, builder/launcher22 PASS. Actual owned Linux runtime21 checks PASS: migration, grants, pg_dump/restore в новую owned БД, trusted HTTPS/API auth и четыре worker роли; cleanup=true, provider requests0. Production systemd/SSH/live provider coverage не проверялись локальным smoke.
- Связи: [95](../../Tasks/TASK_95_UNIVERSE_SCAN_REVIEW_FIXES.md), [96](../../Tasks/TASK_96_UNIVERSE_SCAN_INSTALLER.md), [97](../../Tasks/TASK_97_UNIVERSE_SCAN_DELIVERY.md), [инструкция установки](../../docs/VPS_UNIVERSE_SCAN.md).

## ADR-0032 — Последовательный Universe scan и конечная кампания кандидата

- Дата: 2026-10-24. Статус: принятая пользователем политика; локальная реализация проверена, внешний rollout не выполнен. Build0/0, main917 + targeted103 + isolated quota7 PASS/0skip; SQL24 дважды, ownedPG cleanup=true.
- Основание: пользователь поручил искать новые Universe ID после известного seed, включать игры с CCU=0 и ограничивать наблюдение бесперспективных игр вместо многомесячного хранения пустых проектов.
- Решение: новый opt-in scanner использует retained durable jobs/checkpoints, единый metadata/statistics games request до50 ID, общий бюджет и lease fence. Прогресс не двигается при provider failure. Пустой хвост временно перепроверяется; недавние пропуски имеют ограниченный recheck. При утрате retained checkpoint выполняется reseed, бессрочного скрытого registry нет.
- Кампания: 7 суток подтверждённых нулей, до14 для слабой активности, подтверждённый рост продлевает до30; time-weighted meanCCU24h>25 при достаточном покрытии переводит в основной мониторинг. На30 кампания прекращается и при недостаточной истории с отдельной причиной; отсутствие данных не называется неактивностью. Новая регистрация не обновляет lifetime.
- Совместимость: scan-only eligibility общая для metadata/candidate и fast statistics scheduler; независимые discovery/Charts сохраняют прежние правила. Contracts не меняются, новый source доступен в прежних фильтрах. SQL migration добавляет retained campaign table/view; управляемый rollout обязателен до запуска новых binaries. История не удаляется досрочно и остаётся≤45d.
- Альтернативы: поиск только по выдачам имеет слепые зоны; полный исторический перебор дороже целевого хвоста; бессрочные ID потребовали бы отдельного retention решения; удаление после одного нулевого ответа теряет будущие хиты. Наблюдение без конечного срока при неизвестных данных снова создаёт неограниченный корпус.
- Ограничения: ID не является датой публичного открытия, максимальный retained ID не доказывает глобальную границу, длинные дыры/недоступность и общий budget ограничивают охват. Настройки, доказательства и внешние gates: [TASK94](../../Tasks/TASK_94_UNIVERSE_SCAN.md), [инструкция](../../docs/UNIVERSE_SCAN.md).

## ADR-0031 — Отдельное ожидание shared permit в durable jobs

- Дата: 2026-10-23. Статус: реализация/локальная проверка, VPS ещё не обновлён.
- Контекст: live collection и catalog_statistics исчерпывают3claims без HTTP из-за local shared_rate_limited. Пользователь поручил исправить queue behavior без увеличения provider quota.
- Решение: additive IJobQueue.DeferAsync с whitelist local reason, UTC deadline и положительным floor. Fenced transition после row lock возвращает только текущий claim, оставляет prior genuine attempts и immutable expiry, очищает lease. Повтор/чужой/expired owner не меняет строку. Разрешение на HTTP всё равно выдаёт прежний PG gate.
- Worker отличает local wait от provider failure; raw Charts/Genre denial сохраняет RetryAt до orchestration, другие source failures не превращаются в defer. Actual HTTP errors и coordination failures остаются ограниченными retries. One-day retry budget не обходится, TTL не продлевается.
- Альтернативы: повышение MaxAttempts лишь откладывает ошибку; повышение RPM обходит принятый budget; in-memory sleep переживает рестарты хуже durable availability. Старые failed jobs не возрождаются и не очищаются.
- Совместимость: схема/Contracts/runtime/config/deadlines91 неизменны. Малый update поверх92; пользователь применяет через SSH launcher. Доказательства и фактические проверки в runbook.
- Связи: [93](../../Tasks/TASK_93_QUOTA_DEFERRAL.md), [runbook](../../docs/VPS_QUOTA_DEFERRAL.md).

## ADR-0030 — Частая пакетная статистика отдельно от метаданных

- Дата: 2026-10-23. Статус: локально реализовано, проверенная локальная поставка V2 готова; на VPS не применено.
- Основание: пользователь поручил доделать обновление текущих показателей нескольких тысяч игр с ориентиром пять минут. Одиночный handler делал Collect+Discover+icons для каждой игры.
- Решение: internal catalog_statistics jobs до50 Universe ID, stats-only Collect, один lease/атомарный commit. Бounded scheduler(5000IDs/pass) работает каждые30sec по фиксированным UTC5min интервалам, не пересекает retained pending IDs и не повторяет выполненную попытку до нового интервала. Missing/oldest первыми, reserve24h; Charts/Candidate controls независимы. Лимит24/min/2500ms и persisted Retry-After неизменны.
- Метаданные сохраняются прежними6h jobs; в fast mode они пропускают Collect и обновляют metadata только missing/старше24h. Классификация/Charts membership не отключаются. Это сохраняет описание/creator/icon без повторных HTTP каждые5min.
- Альтернативы: рост concurrency одиночных jobs не снижает число запросов и насыщает budget; отключение singleton jobs целиком теряет metadata. Новый broker/schema не нужны.
- Совместимость: defaults off, Contracts1.1.0/schema23/runtime10.0.13, наблюдения immutable45d. Малоактивные не удаляются. Частые факты увеличивают объём хранения. Пять минут — целевой интервал, provider ошибки и общий budget могут его растянуть.
- Проверки: main894 PASS, targeted worker15 PASS, targeted PG/handler11 PASS (включая reserve empty response24h), update safety15 PASS, final native Linux14 checks PASS/cleanup=true. V2 малый update1,19МБ/22 файла; фактический VPS цикл открыт.
- Связи: [92](../../Tasks/TASK_92_BATCH_CATALOG_STATISTICS.md), [runbook](../../docs/VPS_CATALOG_STATISTICS.md).

## ADR-0029 — Конечный суточный bootstrap с отдельным сроком evidence

- Дата: 2026-10-23. Статус: локальная реализация и проверки; на VPS ещё не применено.
- Контекст: пользователь выбрал все жанры, несколько тысяч игр и редкие проверки слабых игр. Прежний first contour и лимит 8 jobs/tick не рассчитаны на быстрое первичное заполнение такого каталога.
- Решение: явный BootstrapSearch opt-in с неизменяемым UTC окном до 24 часов, не более 48 фраз и 2 страниц каждой, deterministic plan и StagePlanOnce. Профиль поставки целится в 2500 живых уникальных игр и повышает только scheduler capacity до 64 jobs/256 рассмотренных кандидатов за tick. Shared provider budget остаётся прежним. Exact-plan claim проверяет deadline и текущий размер каталога.
- Разделение сроков: окончание исполнения bootstrap не должно удалять найденные игры. Его origins используют обычный immutable first-persist/fetched TTL до 45 дней; execution frontier остаётся ограничен deadline. Повторная ingestion не продлевает существующие факты.
- Альтернативы: постоянное повышение обычного Search создаёт бессрочный workload; перезапускаемый 24h countdown продлевает обход; удаление по одному низкому CCU теряет будущий рост. Существующая reserve policy и история сохраняются.
- Последствия: точное число уникальных игр и cadence не гарантированы, поскольку есть дубли выдачи, provider errors и общий бюджет. Контракты, SQL schema, runtime и обычные defaults совместимы. Новая конфигурация поставляется отдельно и активируется оператором; исходный пакет сохраняется для rollback.
- Проверки: policy/staging 32 PASS; общий main suite 894 PASS; адресные worker/capacity 30 PASS (перекрывающиеся наборы не суммируются). Независимый evidence TTL проверен; main894 PASS, полный PG341/343 и адресный повтор двух suites4 PASS, Linux update safety9 PASS, final native runtime12 checks PASS/cleanup=true. VPS rollout открыт.
- Связи: [TASK 91](../../Tasks/TASK_91_DAILY_DISCOVERY_BOOTSTRAP.md), [операторский профиль](../../docs/VPS_DAILY_BOOTSTRAP.md).

## ADR-0028 — Локальная Linux поставка и обслуживаемый self-contained runtime

Дополнение 2026-10-22: пользователь явно выбрал VPS без домена/DNS, endpoint будет `https://168.113.171.225:8443`. Сохранены systemd/direct Kestrel и раздельные accounts; альтернатива регистрации домена не требуется для IP SAN certificate. Let's Encrypt shortlived/IP поддерживается,160h срок требует автоматического renewal и root deploy-hook с закрытой передачей пары API и controlled restart; TCP80 используется только ACME standalone, не HTTP API. Документный [профиль](../../deploy/linux-x64/README.md) обновлён, placeholder AllowedHosts допускает выбранный IP. Наличие установленного Docker не переводит приложение в контейнеры. Ubuntu/SSH/update/reboot/Docker подтверждены пользователем; UFW enable/TLS/provisioning/renewal пока не проверены. Нижеследующий исходный срез2026-10-21 исторический, остальные compatibility/secret/retention ограничения сохраняются.

- Дата: 2026-10-21. Статус: Ubuntu 24.04 LTS x64/direct Kestrel HTTPS8443/systemd приняты пользователем для локальной подготовки; фактического VPS/DNS/TLS нет.
- Решение: один VPS с существующими API/worker roles в отдельных systemd processes, два непривилегированных Unix accounts, root-owned JSON через отдельный contentRoot, TLS private key только API, PostgreSQL/Redis loopback. Новая платформа/proxy/SSO не вводятся. Все source/capture opt-ins выключены.
- Альтернативы: proxy/container orchestration сейчас не оправданы; framework-dependent поставка потребовала бы отдельного provisioning runtime. Для self-contained outputs runtime выбирается явно в publish, без глобальной смены SDK/TFM.
- Runtime servicing: официальный .NET release metadata от 2026-10-13 задаёт10.0.13/security=true. Windows publish profile закрепляет этот patch; Linux CLI использует тот же RuntimeFrameworkVersion. Exact runtimeconfig, audit-enabled locked restore и smoke final binaries проверяются отдельно. Contracts1.1.0 не перепубликуется из-за runtime patch.
- Последствия: для единственного RuntimeIdentifiers Directory.Build.props выбирает отдельный RID lock; multi-RID список не становится filename. Ordinary/win locks сохраняются. Published package не содержит real provider/user credentials.
- Проверка: Linux WSL unit fixture verification и8 ordinary HTTPS cases PASS; Windows exact offline/ready/pending-read close runtime13 PASS. Linux servicing13 имеет собственный checkpoint в отчёте, старый0.9 не называется current serviced release.
- Внешние gates: deployment/systemd runtime/restore/recovery/log-backup-Drive lifecycle требуют actual host и решений. Пользовательская БД не изменяется по явному ответу пользователя; её backup/DDL/rehearsal не разрешены. Drive пока не настроен, cleanup не разрешён.
- Связи: [Linux report](../../docs/LINUX_RELEASE_VERIFICATION.md), [runbook](../../deploy/linux-x64/README.md), [TASK87](../../Tasks/TASK_87_SERVER_PROFILE_READINESS.md), [runtime metadata](https://raw.githubusercontent.com/dotnet/core/main/release-notes/10.0/releases.json).
## ADR-0024 — Частный HTTPS доступ двух исследователей

- Дата:2026-10-21. Статус: модель принята пользователем, backend gate проверен; client/deployment отдельно.
- Контекст: общий backend должен обслуживать двух исследователей через отдельные credentials и не раскрывать diagnostics анонимно.
- Решение: opaque bearer tokens из32 random bytes, только SHA256 hashes/UTC expiry/permissions на сервере; default provisioning90days. Оба имеют research.read/write, scheduler.control требует отдельного admin permission и прежних token/revision fences. Remote profile fail-closed, HTTPS без redirect, anonymous только minimal liveness. LocalDesktop остаётся loopback и несовместим с включённым remote auth.
- Основание: явное принятие пользователем REMOTE_ACCESS_PROPOSAL в текущем чате.
- Альтернатива: общий token затрудняет отзыв/attribution; самодельный JWT/login/OAuth provider не нужен частному инструменту. SSO имеет отдельный будущий scope.
- Последствия: remote review actor берётся из authenticated Subject. Contracts-version header и capabilities/me определяют compatibility/identity; permissions проверяет backend, client gating не заменяет authorization. WinForms DPAPI CurrentUser, origin/profile isolation, no redirects и cancellation при switch.
- Совместимость: additive Contracts1.1.0 и named capabilities; strict nonlocal startup теперь требует AuthEnabled/valid config. Test certificate trust только в fixture client, shipping TLS bypass отсутствует.
- Проверка: main883PASS включает security/legacy cases; actual Kestrel HTTPS с trusted/untrusted clients PASS после fixture-only Windows PKCS12 fix. Четыре capability IDs дополнены адресными2PASS. Реальные credentials/deployment не создавались.
- Связи: [TASK85](../../docs/history/BACKEND_85_REMOTE_API_ACCEPTANCE.md), [модель](../../docs/REMOTE_ACCESS_PROPOSAL.md), [реализация](../../docs/REMOTE_API_ACCESS.md).

## ADR-0025 — Ограниченный opt-in first contour source scheduling

- Дата:2026-10-21. Статус: принято пользователем; локальная реализация/fixture checks приняты.
- Решение: Search/Recommendations каждые6h, Developer ежедневно, четыре DB-only lifecycle captures ежедневно. Все переключатели default off; frozen finite corpus, deterministic UTC occurrence, atomic StagePlanOnce, существующие jobs/leases/shared budget, без backfill. При общей operational pause новые occurrences не создаются.
- Основание: явное принятие SOURCE_SCHEDULING_PROPOSAL; обычный объём≤52RobloxGET/day до повторов не объявляется provider quota.
- Альтернативы: незамороженные roots на каждом tick меняли бы scope; catch-up после простоя создавал бы неподтверждённую историю/очередь. Новый broker/platform не нужен.
- Последствия: manual plans не исполняются periodic executor, family exceptions не останавливают другие. Empty occurrence фиксируется; retries/expiry не продлевают45day data lifetime. YouTube recurrence/account quotas и accumulated live history остаются открытыми.
- Проверка:21policy,9settings,5staging и4scheduling cases PASS; текущий полный PG299PASS. Ошибка новых heartbeat error codes исправлена существующей allowlist; failed attempt сохранён, timeout не увеличен.
- Связи: [TASK83](../../Tasks/TASK_83_SOURCE_SCHEDULING_RESEARCH_HISTORY.md), [принятый scope](../../docs/SOURCE_SCHEDULING_PROPOSAL.md), [конфигурация](../../docs/PERIODIC_RESEARCH_FIRST_CONTOUR.md).

## ADR-0026 — Immutable daily KPI history с исходными units

- Дата:2026-10-21. Статус: scope принят пользователем; backend gate принят, native consumer проверяется.
- Решение: ежедневно после00:05UTC opt-in DB-only capture четырёх существующих KPI, отдельные source clocks/scope/policy/denominators, first-persist TTL≤45days, без backfill. Read7/14/30calendar days, gaps явно not_captured. Server comparison только соседних captured days при совместимом context; zero baseline даёт null percent/reason.
- Основание: явное принятие DASHBOARD_HISTORY_PROPOSAL. Общий historical product-score0..1 отложен до fixed-reference policy, daily counts его не подменяют.
- Альтернативы: склейка independently normalized snapshots вводит меняющийся reference; client-side reconstruction/normalization нарушает границу API и evidence.
- Последствия: новая прикладная dashboard_captures таблица, unique policy/day и advisory transaction lock; latest capture/day выбирается DISTINCT ON до LIMIT≤31. Captures и live KPI имеют отдельные часы/подписи; нет обещания общей MVCC фотографии всех readers.
- Совместимость: additive read-only endpoint и data-only1.1.0 DTO; no GET side effects, shared remote read auth. SQL23 не применялся к пользовательской БД.
- Проверка:7unit/HTTP и4PG scenarios PASS, full main883/PG299PASS, model/migration consistency и fresh owned SQL23 idempotent replay PASS. Первый EF projection failure сохранён и исправлен server DISTINCT ON.
- Связи: [TASK84](../../docs/history/BACKEND_84_DASHBOARD_REPORTS_ACCEPTANCE.md), [API](../../docs/DASHBOARD_HISTORY_API.md), [будущий89](../../Tasks/TASK_89_FIXED_REFERENCE_PRODUCT_HISTORY.md).

## ADR-0027 — Внешний краткоживущий Drive token для bounded pilot

- Дата:2026-10-21. Статус: пользователь принял lifecycle первого этапа; live run не разрешён одним этим решением.
- Решение: owner-managed short-lived drive.file token устанавливается только на backend; rotation/restart API/export worker оператором. При401 требуется новый credential, автоматический OAuth/refresh не заявляется. Unattended VPS Drive остаётся disabled до отдельного lifecycle решения.
- Основание: явный выбор пользователя pilot с внешним краткоживущим token из LIVE_INTEGRATIONS_ACCESS_PROPOSAL.
- Альтернатива: OAuth/refresh до live acceptance не выбран сейчас. Принятие app researcher tokens85 не является Drive OAuth grant.
- Последствия: credentials, destination, effective quotas и разрешение конкретных uploads/cleanup ещё нужны. Подготовлены два synthetic JSON/CSV файла; внешних операций0. Retention внешних Drive copies/logs/backups отдельно87.
- Проверка: payloads сформированы действующим ExportFileBuilder, parsed/hash/formula escape проверены; это не live authentication/export proof. Retry-After prereq исправляется адресно86.
- Связи: [TASK86](../../Tasks/TASK_86_LIVE_INTEGRATIONS_ACCEPTANCE.md), [конкретный pilot](../../docs/LIVE_INTEGRATIONS_ACCESS_PROPOSAL.md).
## ADR-0021 — Узкое исключение технических singleton из прикладного TTL

- Дата: 2026-10-21. Статус: принято.
- Контекст: scheduler_control и monitoring_event_clock не имеют expiry; молчаливое исключение противоречило общему правилу retention.
- Решение: только эти два singleton относятся к durable техническому control-plane state. scheduler_control содержит ключ, четыре enable flags, optimistic revision и техническое время изменения; monitoring_event_clock — ключ и счётчик commit-ordered allocation. Продуктовые факты, payload, события, история и пользовательские данные в них запрещены. Все прикладные строки, включая monitoring_events/heartbeat/supervisor, сохраняют first-persist TTL≤1080 часов.
- Основание: пользователь явно выбрал узкое исключение для двух записей в текущем чате 2026-10-21.
- Альтернатива: TTL и смена поколения revisions/cursors; отклонена пользователем ради непрерывности управления и event ordering.
- Последствия: cleanup не сбрасывает revision/last_id; старые optimistic commands не оживают, commit-order cursors сохраняют watermark. Новые поля требуют повторной проверки scope.
- Совместимость и переход: additive comments-only migration ControlPlaneRetentionScope; без удаления/переписывания фактов и без автоматического применения к пользовательской БД. Rollback снимает комментарии, не сбрасывает counter.
- Проверка: два dedicated retention/control PG cases и полный serial PG suite PASS; текущий schema23 regression299/299 PASS. Первый parallel failure сохранён; пользовательский rollout отдельно.
- Связи: [TASK77](../../docs/history/BACKEND_77_OPERATIONAL_RETENTION_ACCEPTANCE.md), [решение](../../docs/OPERATIONAL_RETENTION_PROPOSAL.md). Закрывает прежний открытый scope-вопрос; остальные retention-правила не заменяет.

## ADR-0022 — Экспериментальная аналитическая политика v7

- Дата: 2026-10-21. Статус: принято для pilot-реализации; calibration acceptance открыта.
- Контекст: исходный design задаёт веса, но не определяет Competition/Freshness/Confidence и точные phase/aggregation thresholds.
- Решение: реализовать [согласованный вариант v7](../../docs/ANALYTICS_POLICY_PROPOSAL.md) с experimental warnings, полным versioned snapshot context, null/missing semantics и accepted identity/provenance evidence. Сохраняются веса design и существующие temporal/source policies; поисковый origin без проверенной связи не получает independence credit. Алгоритмы остаются в Domain/Application, клиент только отображает результат.
- Основание: пользователь явно принял v7 pilot с отдельной проверкой на реальных примерах в текущем чате 2026-10-21.
- Альтернативы: произвольное заполнение null или перераспределение весов отклонены; ожидание полной calibration до реализации не выбрано.
- Последствия: числовой confidence означает достаточность данных, не вероятность успеха; нормализация cohort и входы фиксируются до UI pagination. Нет доказательства качества на реальных трендах до representative corpus review.
- Совместимость и переход: новая algorithm version только для новых snapshots, optional additive wire explanation и новая exact Contracts версия перед клиентским rollout. Старые snapshots/JSON/CSV bytes не пересчитываются; retention не расширяется.
- Проверка: accepted22 boundary oracle, targeted232 и последующие main883/PG299 PASS; exact Contracts1.1.0 опубликован. Synthetic evidence не заменяет real corpus calibration.
- Связи: [TASK78](../../Tasks/TASK_78_ANALYTICS_POLICY.md), [TASK80](../../docs/history/BACKEND_80_PRODUCT_SCORING_ACCEPTANCE.md), [TASK81](../../docs/history/BACKEND_81_SNAPSHOT_RANKINGS_ACCEPTANCE.md).

## ADR-0023 — Bounded read-only список retained отчётов

- Дата: 2026-10-21. Статус: принято как независимый срез TASK84.
- Контекст: download/open по известному snapshot ID уже работают, общего списка retained reports нет.
- Решение: GET /api/v1/reports, scalar metadata projection с keyset по CreatedAtUtc/SnapshotId DESC, pageSize1..100, ingest boundary и opaque continuation менее пяти минут. Retention проверяется на каждом чтении, GET не создаёт jobs/provider запросы. SnapshotId является reportId.
- Основание: поручение выполнить TASK84 и разрешённый независимый report-list срез без ожидания всех scores.
- Альтернативы: загрузка всех snapshot JSON и клиентская сортировка отклонены из-за размера/пагинации; материализованный список и долговременная DB-транзакция не нужны для bounded live browse.
- Последствия: нет total count и строгой transactional snapshot guarantee между страницами; expiry и поздний commit могут изменить retained membership. Составной индекс поддерживает порядок. Отдельный remote/auth gate сохраняется.
- Совместимость и переход: additive DTO/route/index, exact Contracts package rollout и клиентская интеграция F81; старые routes/снимки/экспорт сохраняются.
- Проверка: ReportListTests8/8 и ReportReaderTests3/3 real-PG PASS; текущий main883/PG299 PASS. Exact1.1.0 опубликован, клиентский list/native gate выполняется.
- Связи: [TASK84](../../docs/history/BACKEND_84_DASHBOARD_REPORTS_ACCEPTANCE.md), [контракт](../../docs/REPORT_LIST_API.md).

## ADR-0020 — Pure wire Contracts и отдельный native frontend (2026-10-20)

- Решение: backend публикует immutable версионированный NuGet Roblox.Trends.Contracts, frontend импортирует готовый пакет с SHA-256 manifest и exact version [1.0.0]. Серверные policies/calculators/interfaces остаются в Application; старый клиентский ServerContracts snapshot удалён. Имена/namespace перенесённых wire records сохраняются ради совместимости, в том числе исторические Roblox.Trends.Application.*: это namespace DTO внутри Contracts assembly, а не ссылка frontend на Application.
- Альтернативы: source-copy snapshot и ProjectReference на серверные слои отклонены из-за дублирования бизнес-правил/несогласованных DTO. Package import не копирует backend source и запрещает подмену уже импортированной версии иным hash.
- Native UI владеет представлениями, async presenters, HTTP cancellation/stale-response ownership и локальным атомарным Save As. Backend владеет формулами, storage/providers/workers, retention и serializers. Существующий JSON/CSV export serializer раскрыт тонким read-only GET /reports/{id}/download; клиент не создаёт CSV/JSON заново. Новые formulas, providers и auth не добавлены ради миграции.
- Совместимость: DTO поля/маршруты сохраняются, download route additive; schema/data миграция для переноса UI не требуется. Удаление wwwroot/static middleware/duplicate Desktop после native gate меняет только product UI serving. Loopback safeguards, health, Development OpenAPI и REST остаются серверными.
- Поставка: normal и win-x64 self-contained lock graphs разделены на packages.lock.json и packages.win-x64.lock.json. Release выполняет locked restore и publish --no-restore в новую папку; normal hashes до/после runtime restore совпадают. Generated lockfiles исключены из publish, прежние staticwebassets manifests очищаются build-командой.
- Проверки: Contracts/public HTTP RED→GREEN, consumer 5/5, frontend build/runner, backend 1152/1152 и API-only 6/6 приняты. Exact API/worker self-contained package smoke прошёл все 12 native разделов, 43 PNG/DPI 120/resize/close; source/publish границы подтверждены. Tasks 71–74 и frontend 62/63 завершены в согласованном объёме. Production installer/внешние providers не объявлены принятыми по fixture smoke.

## 2026-10-20 — Operator expectations are not owner attestation; scheduler checkpoint is not observation SLA

Task 50 runtime report may expose `Monitoring:ExpectedWorkers` short-lived operator hints. They are not proof the current launcher owns a live child process; no `missing` status or incidents may follow exclusively from them. Task 51/56 freshness reader exposes saved candidate scheduler `next_due_at_utc` as a scheduling checkpoint distinct from the latest retained Roblox metric timestamps. It must not be treated as an obligatory measurement deadline; only an independently verified due policy can justify future stale-measurement alerts. No SQL migration is needed; opt-in alert evaluator remains unchanged. Source-only, uncompiled.

## 2026-10-20 — Task 56: evidence-scoped heartbeat incident episodes

- **Decision:** use existing serialized one-shot evaluator and incident ledger, but permit a mutually exclusive `worker_instance_id`/`worker_role` scope instead of manufacturing a JobId. The WorkerHeartbeatReporter maintains incarnation identity, separate from leases. Keep timeout equal to Task 50's 90 seconds.
- **Recovery discipline:** a new PID/instance cannot prove the old incarnation resumed; only fresh pulse of that instance or its graceful-stop marker resolves the stale incident. Missing retained heartbeat evidence is `unverified`. Distinct `same_worker_heartbeat_resumed` vs `same_worker_gracefully_stopped` reason codes.
- **Conservative boundary:** do not infer expected-role `missing`, stalled collection, provider outage or observation freshness. Manual opt-in evaluator only; local-only read API; no Scheduler changes.
- **Compatibility:** additive schema migration after Task 50/Task 56 phase 1; job-alert records retained, `jobId` becomes nullable in API, pagination/filter signature expanded for worker role/ID. No changes to queues or source APIs.
- **Risk/gate:** migration/rollback/retention on PostgreSQL, concurrency and delayed pulses untested; backup before migration. Source-only static checks, no .NET build or runtime by user's decision. [Readme](../../TASK56_WORKER_HEARTBEAT_INCIDENTS_README.md).

## 2026-10-20 — Task 55: единая карточка по существующему Growth contract

- **Решение:** local-only read API композиции Task 19 growth+qualification и bounded history по двум метрикам. Не вводить формулы UI/новый growth score и не смешивать mode с qualification.
- **Границы:** текущая metadata без исторического версионирования, сохраняемые UTC points по as-of/retention, понятные chart breaks (9h interval / duplicate timestamp conflict / Visits counter reset). Первая страница не доказывает полную непрерывность истории; older pages на существующем tuple cursor.
- **Совместимость:** no schema change, no change to automatic monitoring, existing reports remain. Для old growth/history фиксируем не только `observed_at_utc <= asOf`, но и `persisted_at_utc <= asOf`, чтобы backdated writes не попадали в старый pinned page.
- **Риски:** два metrics + metadata читаются последовательными SQL calls, это не REPEATABLE READ snapshot и retention expiry всё ещё возможен между страницами. Endpoint только localDesktop; на внешнем host для новых диагностик нужны auth/IPC.
- **Приёмка:** исходники подготовлены; .NET build, PG/HTTP, WinForms visual и latency не проверялись по просьбе пользователя. [Task](../../Tasks/TASK_55_GAME_GROWTH_VISUALIZATION.md), [README](../../TASK55_GAME_GROWTH_CARD_README.md).


## 2026-10-20 — Task 54: bounded retained-evidence games browse

Решение: отдельный loopback-only read-only маршрут вместо несовместимой смены `/discovery/candidates`. UniverseId дедуплицируется на SQL; scope — retained discovery origins; Growth вычисляется существующей политикой по batch observations **только для выбранной страницы**. Keyset cursor содержит as-of ingest boundary, sort key, UniverseId, filter signature, 5-minute TTL; на время жизни курсора исключаются facts, чей retention истечёт раньше. Текущая `games` metadata mutable и **не** обеспечивает строгого pinned snapshot при поиске/переходах между страницами: это явно указано в ответе и оставлено для versioned metadata/server snapshot на integration gate. Никаких дополнительных Roblox HTTP, workers или миграций. Альтернатива: немедленно материализовать 50k строк в отдельную snapshot table; отклонена для обратимого MVP из-за значительной write amplification и миграции до профилирования.
### ADR-0018 — Trend Discovery Feed as read-only composition

- Дата: 2026-10-20. Статус: подготовлено, техническая приёмка открыта.
- Контекст: фазы Task 20 отдавали отдельные ранние сигналы, реальные Lifecycle captures, research opportunities и пары mechanic×theme. Требуется единая исследовательская лента без нового несогласованного score/истории.
- Решение: чистая ordinal feed-policy и scoped read-only composition поверх имеющихся readers, без хранения дубликатов, фона и внешних запросов. `research_now` присваивается только подтверждённой одиночной метке, pair candidate остаётся отдельной категорией с single-window evidence, observed transitions показываются без интерпретации как новый рост.
- Основание: не подменять отсутствие retention/дней/независимости авторов вымышленными данными. Защитить от неполных рейтингов при capacity и явно показывать усечение источников.
- Альтернативы: единый произвольный opportunity score, постоянный snapshot-табличный feed, автоматическая генерация driver UniverseIds — отклонены без достаточных источников и калибровки.
- Последствия: один endpoint удобен будущему UI; запрос объединяет несколько scoped readers, требует контроля производительности, последовательность чтений не является сквозным атомарным снимком. Примеры игр есть только для пар, у одиночных меток пока нет evidence individual game IDs.
- Совместимость: новая read-only API-ручка, DI; без миграций и изменений Scheduler, старые endpoints продолжают работать.
- Проверка: код/структурная проверка и целостность архивов; .NET/PG/runtime отложены по просьбе пользователя.
- Связи: [Task 20](../../Tasks/TASK_20_MECHANIC_MONITORING.md), [фаза 7](../../TASK20_TREND_DISCOVERY_FEED_PHASE7_README.md).

## ADR-0016 — Daily observed captures for label trend lifecycle (2026-10-20)

**Decision (code only; acceptance pending):** do not treat Task 20 Early Signals reconstructed 3-day windows as historic observed classification. Retain an immutable once-per-UTC-day capture per (labelType, metric, days), within the existing 45-day retention policy, in a separate table. Use a manual opt-in worker `lifecycle_once` to record it; the API only reads persisted captures. Explicitly represent capture gaps and changes in label membership; a disappearing label is not an observed decline. No historic backfill, predictive score, automated scheduler or Roblox API call. Evidence and policy versions travel with each capture. Distinct stage changes are observations, not proven stage transitions on an unobserved day. All thresholds draft until sustained calibration. [Implementation note](../../TASK20_TREND_LIFECYCLE_PHASE4_README.md).

- **2026-10-20, Early Trend Signals (Task 20 phase 3, proposed draft):** deterministic read-only `EarlyTrendSignalEvaluator` using existing Task 19 windows (not a new growth formula); three daily as-of reconstructions for a selected period and metric from 18-day retained observations under `REPEATABLE READ`. Current accepted/current-evidence membership applies to all 3 days (not true historic cohort), created-at filtering, no persistent alert. Distinct developer display names are only a weak proxy; status and blockers/cautions are explicit. 20k/100k/300 capacity gate prevents partial reports. No migrations in phase 3; requires phase 1 migration. .NET build/tests/PG not run. [Design](../../TASK20_EARLY_SIGNALS_PHASE3_README.md).
### 2026-10-20 — Task 58 opt-in Recommendations Graph

Decision: expand only the manual `discovery_once` plan and reuse typed Recommendation payloads, graph trail/cycle checks, bounded plan-scoped PostgreSQL frontier and shared HTTP budget. Graph version branches at most twice per node, runs at most six first-page node requests and two seeds; not enabled by Scheduler. Second-page Recommendations API yielded identical universe IDs in the user-provided probe, so graph version rejects recommendation pagination entirely. New novelty metrics are relative to retained IDs at read-time, not a market-wide discovery rate. Runtime/PG/build/terms and completeness of late path replay remain unverified. [Task](../../Tasks/TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md), [Guide](../../TASK58_RECOMMENDATIONS_GRAPH_README.md).

<a id="adr-0017"></a>
### ADR-0017 — Bounded developer source in the retained discovery frontier

- Дата: 2026-10-20. Статус: подготовлено; ожидание live/terms/runtime подтверждения.
- Контекст: после ADR-0016 verified-only projector уже существовал, но не передавал результаты в очередь; `DiscoveryWorkQueue` принимала только Search и Recommendations.
- Решение: добавить source `roblox_developer` в прежнюю plan-scoped очередь без миграций, получать до двух typed creators из retained evidence, выполнять один creator page (до 10 games) и один identity metadata GET через общий HTTP budget. Origins только при exact UniverseId/owner match, generic job ClaimAsync(null) и штатный collection/scheduler не исполняют новую работу. Отдельный ручной `EnableDeveloperSource` по умолчанию false.
- Основание: сохранение дедупликации, транзакционного коммита и provenance без параллельного writer; защита от смешения Place/Universe и User/Group.
- Альтернативы: прямой SQL writer мимо очереди, автоматический BFS, сохранение непроверенных data[].id — отклонены.
- Последствия: один запуск не исследует страницу 2 и не охватывает неизвестный CreatorKind; source может вернуть нулевое число проверенных кандидатов. Одноразовые plans после ошибки требуют отдельной операционной проверки; массовый режим не допускается без policy review.
- Проверка: состав/целостность исходников; .NET build, tests, PostgreSQL и live HTTP не запускались по просьбе пользователя. [Инструкция](../../TASK58_DEVELOPER_QUEUE_README.md).

# Правила ведения журнала архитектурных решений

<a id="adr-0016"></a>
### ADR-0016 — Explicit creator identity before developer-game discovery

- Дата: 2026-10-20. Статус: предложено до live/terms-подтверждения.
- Контекст: Search отдаёт `creatorId` без типа; Recommendations может отдавать `creatorType`. User и Group ID — разные пространства, а creator-games endpoints отвечают по разным маршрутам.
- Решение: сохранять только явно полученный `CreatorId` и `CreatorKind` (`User`/`Group`) в evidence каждой игры. Retained seed provider отдаёт только типизированных авторов; `data[].id` из creator-games response не превращать в UniverseId без metadata validation. Пока только offline inspection и ручной no-write probe; без production HTTP/очереди.
- Основание: официальный API `games.roblox.com`, риск смешивания типов и неподтверждённость живой JSON-схемы / условий использования.
- Альтернативы: угадывать тип по creatorName или ID, трактовать каждый `data[].id` как UniverseId и включить unattended BFS — отклонены.
- Последствия: сначала доступно меньше авторов, но не смешиваются owner identities. Необходимы отдельные live contract и policy gate, а также bounded metadata check.
- Совместимость и переход: старые evidence без CreatorKind остаются валидными, новый nullable JSON не требует миграции и не меняет API, Scheduler или Charts. После приёмки — opt-in plan-scoped creator work.
- Проверка: изменения source-only, документация и ограниченный ручной скрипт подготовлены; .NET build/tests/PG/live пропущены по просьбе пользователя.
- Связи: [Task 58](../../Tasks/TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md), [инструкция](../../TASK58_DEVELOPER_DISCOVERY_README.md).


<a id="adr-0015"></a>
### ADR-0015 — Роли автоматического мониторинга в локальном release

- Дата: 2026-10-19. Статус: принято для локального исследовательского runtime.
- Контекст: пользователь поручил комплексную проверку автоматического discovery/сбора/истории/роста. Работающий release запускал только API и collection; scheduler отсутствовал, 513 кандидатов не имели измерений.
- Решение: Go launcher после readiness API запускает collection, scheduler и cleanup под единым Windows Job Object. В packaged local launch включаются candidate monitoring и общий PostgreSQL HTTP budget; явный opt-out сохраняется, несовместимая комбинация отклоняется. Отдельные backend-host defaults не меняются. Daily scheduler ставит по одному legacy и genre discovery на UTC-день; текущие six-hour IDs и отсутствие backfill сохраняются.
- Основание: поручение пользователя на автоматический мониторинг и отдельное подтверждение перезапуска текущего локального приложения. Для всего каталога используется существующий candidate-контур; genre-only игры не переносятся в legacy tracking.
- Альтернативы: ручной отдельный scheduler не устраняет дефект следующего one-click запуска; API сам не становится исполнителем фонового планирования. Перенос всех кандидатов в legacy tracking смешал бы разные политики наблюдения.
- Последствия: все HTTP-процессы получают одинаковый shared budget; начальный охват ограничен очередью (8 candidate jobs/tick), экспериментальная qualification policy сохраняется и не выдаёт рост без истории. Наличие процесса scheduler не равно мгновенной оценке всех игр. Многодневная live-калибровка порогов остаётся открытой.
- Совместимость: schema/API и старые stable IDs не меняются. Подключение выбирается env → connection.json → portable state; явный файл имеет приоритет, чтобы тестовая portable БД не затмевала пользовательский каталог. Секреты/БД не копируются в пакет. Search/Recommendations не включаются.
- Проверка: Go tests/build пройдены, полный PostgreSQL 190/190, включая реальные worker loops с offline sources, два слота и restart/dedup. Локальный перезапуск подтверждён, все четыре роли работают, задания созданы; фактические показатели live-приёмки ведутся в Task 49.
- Связи: [Task 47](../../Tasks/TASK_47_AUTOMATIC_MONITORING_RUNTIME.md), [Task 48](../../Tasks/TASK_48_AUTOMATIC_MONITORING_PIPELINE.md), [Task 49](../../Tasks/TASK_49_AUTOMATIC_MONITORING_ACCEPTANCE.md). ADR-0013 сохраняет binary-release принцип; ADR-0014 и будущий WinForms host этим локальным исправлением не реализуются.

## Назначение

Этот файл задаёт правила фиксации архитектурных решений Roblox Backend Trends Project. Журнал объясняет, почему выбран подход, какие варианты рассмотрены и чем ограничено решение.

Это документация решений, а не эксплуатационные логи `ILogger`, история коммитов или список выполненных задач. Не переносите сюда Unity-записи и решения других проектов.

Не создавайте записи задним числом по предположениям. Основанием служат явное решение пользователя, действующая проектная документация или обоснованный выбор реализации в пределах порученной задачи.

## Когда фиксировать решение

Добавляйте запись, если изменение влияет на следующие области:

- Границы Domain, Application/Contracts, Infrastructure, API, адаптеров или worker-процессов; направление зависимостей и состав DI.
- REST API и опубликованные DTO, `ITrendSourceAdapter` и универсальные наблюдения; совместимость версий.
- Схему PostgreSQL, миграции, уникальность данных, идемпотентность, очередь jobs и восстановление после сбоев.
- Redis, очистку прикладных строк, видимость просроченных данных в API и серверный экспорт в Google Drive.
- Формулы, нормализацию, confidence, provenance, воспроизводимость снимков или доступность источников.
- Существенные эксплуатационные компромиссы, новые зависимости и внешние сервисы.

Не создавайте отдельную запись для форматирования, обычного переименования или локального рефакторинга без изменения перечисленных границ.

## Содержимое записи и статус

Каждому решению присваивайте постоянный идентификатор `ADR-NNNN`; используйте возрастающие номера без повторного использования. Указывайте дату в формате `YYYY-MM-DD`.

Используйте следующий шаблон записи; незаполненный шаблон не является принятым решением:

```markdown
### ADR-NNNN — Краткое название

- Дата: YYYY-MM-DD.
- Статус: предложено | принято | отклонено | заменено | отменено.
- Контекст: проблема, ограничения и связанные документы.
- Решение: выбранный подход и границы применения.
- Основание: явное решение пользователя, документ или обоснование локального выбора.
- Альтернативы: существенные варианты и причины отказа.
- Последствия: выгоды, ограничения, риски и стоимость сопровождения.
- Совместимость и переход: затронутые контракты, данные, миграции, порядок развёртывания и восстановления.
- Проверка: необходимые проверки, фактически полученные результаты или ещё открытые вопросы.
- Связи: задачи, изменения кода, связанные ADR; какое решение заменяет или чем заменено.
```

Помечайте как «предложено» варианты с незакрытыми существенными вопросами. Не выдавайте обсуждение за согласованное изменение требований. «Принято» означает решение с указанным основанием, но само по себе не доказывает наличие реализации.

## Совместимость контрактов и технические последствия

Для изменяемой области описывайте наблюдаемый эффект: маршруты `/api/v1`, типы и nullable-поля DTO, статусы jobs, семантику идентификаторов, метрик и ошибок. Указывайте последствия для совместимости API и адаптеров, если они затронуты.

Для изменений хранения фиксируйте уникальность и повторную обработку, переход схемы, ограничения FK, поведение старых данных, влияние на Redis и очистку. Для worker-процессов — изоляцию отказов, отмену, лимиты и восстановление jobs.

Проверяйте решение по действующему дизайн-документу: PostgreSQL остаётся источником истины, Redis — восстанавливаемым кэшем, адаптеры возвращают наблюдения, API публикует согласованные DTO. Все прикладные строки живут не более 45 суток; API исключает просроченные данные до cleanup.

Не закрепляйте в записи произвольные пороги, retention-start или правила работы с недоступными данными как утверждённые требования. Сначала явно обозначьте пробел. Отсутствующие метрики и доступ сохраняют семантику `insufficient_history`, `unavailable` и `manual` из контрактов.

Не записывайте секреты, токены и чувствительные эксплуатационные данные. Указывайте безопасные ссылки на доказательства и соразмерные изменению проверки; не утверждайте, что тесты или миграции выполнены, без результата.

## Актуализация и отмена решения

Уточнения формулировки можно вносить в существующую запись. Существенную смену подхода оформляйте новым ADR, сохраняя прежнее решение и объяснение его замены.

При замене добавляйте двусторонние ссылки и статус «заменено» у прежнего ADR. При отмене или отклонении сохраняйте причину и последствия для уже выполненной работы. Не стирайте историю, чтобы скрыть противоречие.

Если решение меняет согласованные требования, учитывайте авторизацию в запросе пользователя и границы автономии из [AGENTS.md](../../AGENTS.md), затем согласованно обновляйте актуальную документацию. Уже данное разрешение не требует повторного подтверждения. Запись ADR сама по себе не разрешает внешние правки, разрушительные операции или расширение задачи.

## Связь с общими документами

- [PROJECT_DESIGN_DOC.md](PROJECT_DESIGN_DOC.md) — требования, ограничения, API, данные и критерии приёмки; журнал не подменяет спецификацию.
- [INFRASTRUCTURE.md](INFRASTRUCTURE.md) — актуальное устройство и правила инфраструктуры; обновляйте при принятой смене архитектуры.
- [BACKLOG.md](BACKLOG.md) — выполненное, текущее состояние и следующие задачи; переносите туда действия по реализации решения.
- [CODE_STYLE.md](CODE_STYLE.md) — стиль C# и Web API; не дублируйте его в ADR.

При расхождении фиксируйте его явно и приводите документы к согласованному состоянию; не объявляйте устаревший ADR более приоритетным, чем актуальное утверждённое требование.

## Принятые решения локального backend MVP

<a id="adr-0001"></a>

### ADR-0001 — Границы проектов и первый исполняемый backend

- Дата: 2026-10-18.
- Статус: принято.
- Контекст: исходный репозиторий содержал шаблонный ASP.NET Core-проект, а дизайн-документ требовал Domain, Application/Contracts, infrastructure, отдельные адаптеры и изолированное выполнение источников. Потребители API не должны определять внутреннюю реализацию backend.
- Решение: выделены независимые `Roblox.Trends.Contracts`, чистый `Domain`, использующий их `Application`, проекты `Infrastructure.Persistence/Analysis/Sources/Cache/GoogleDrive` и отдельные `Adapters.*`. Существующий web-каталог сохранён как `RobloxTrendsWebApi` с namespace `Roblox.Trends.Api`. Один executable `Roblox.Trends.Worker` запускается отдельными процессами для ролей collection, analysis, scheduler, cleanup, export; collection-процесс выбирает один источник.
- Основание: пользователь поручил реализацию программы в backend-границах репозитория; Clean/Onion-направление зависимостей и отдельные адаптеры уже заданы дизайн-документом. Отдельные Contracts и общий worker executable — минимальные локальные решения, позволяющие разделять DTO, реализацию и изоляцию без дублирования host-кода.
- Альтернативы: сохранение всей логики в шаблонном web-проекте нарушило бы принятые границы; отдельный executable на каждый источник дублировал бы orchestration. WinForms не добавлен: он находится вне области этого репозитория.
- Последствия: API и workers имеют явные composition roots и работают через application-порты. Процессная изоляция обеспечивается отдельными запусками, а не самим фактом существования нескольких `.csproj`. Authentication, production TLS и внешний deployment этим решением не определены.
- Совместимость и переход: `/weatherforecast` удалён, опубликован `/api/v1`, liveness/readiness и Development OpenAPI. Базовые DTO сохраняют decimal, nullable-метрики и UTC DateTime; дополнительные формы DTO выбраны явно для локального MVP. До настройки PostgreSQL transport возвращает диагностическую недоступность, не создавая фиктивные jobs и пустые успешные результаты.
- Проверка: Foundation собран и проверен JSON/UTC/decimal, HTTP-валидацией, отсутствием фиктивного `202`, health и видимостью OpenAPI по окружению. Последующая проверка backend включает реальные PostgreSQL и fake HTTP источников; точка итоговой приёмки ведётся в TASK/BACKLOG.
- Связи: [TASK 02](../../Tasks/TASK_02_FOUNDATION.md), [solution](../../RobloxTrendsWebApi.sln), [Application](../../src/Roblox.Trends.Application), [Contracts](../../src/Roblox.Trends.Contracts), [Worker](../../src/Roblox.Trends.Worker), [INFRASTRUCTURE.md](INFRASTRUCTURE.md). Основа для [ADR-0002](#adr-0002).

<a id="adr-0002"></a>

### ADR-0002 — PostgreSQL, first-persist retention и ограждённые jobs

- Дата: 2026-10-18.
- Статус: принято.
- Контекст: требуются максимум 45 суток для каждой прикладной строки, немедленная невидимость просроченных данных, устойчивые jobs и отсутствие дублей после повторного сбора. Дата создания игры и время нового анализа не должны продлевать жизнь старых фактов.
- Решение: PostgreSQL 17 — источник истины, схема и индексы реализованы через EF Core/Npgsql и управляемые миграции. Все прикладные строки получают `PersistedAtUtc` при первом сохранении и неизменяемый `ExpiresAtUtc <= PersistedAtUtc + 1080 часов`; read-фильтр требует `ExpiresAtUtc > now`, cleanup удаляет на `<= now`. Метаданные обновляются без продления; после удаления возможно новое обнаружение. Snapshot ограничен ближайшим expiry входных данных, snapshot rows — родителем, export rows — job и отчётом. FK/cascade используются для `snapshot_rows → analysis_snapshots` и `export_jobs → jobs`; независимые факты не удаляются только из-за истечения метаданных игры.
- Решение по идентичности и jobs: уникальный semantic hash наблюдения включает source/entity/kind, metric/unit, точные window/observed UTC и region/language. Payload hash различает точный повтор и конфликт value/quality/provenance/adapter version; конфликт не перезаписывает факт. Claim использует `FOR UPDATE SKIP LOCKED`, owner/token/lease, ограниченное число попыток и восстановление истёкшего running job. Локальные lease/heartbeat — две минуты/30 секунд. Fence проверяет актуальное владение и срок после получения row lock; завершение и запись результата объединяются транзакцией. Scheduler использует устойчивый job ID на Roblox Universe ID и пятиминутный слот.
- Основание: предел retention, PostgreSQL как источник истины и идемпотентность заданы дизайн-документом. First-persist UTC, неизменяемые сроки, состав semantic identity и PostgreSQL lease-протокол выбраны как локальные инженерные решения для выполнения этих требований без нового брокера.
- Альтернативы: retention от даты создания Roblox-игры скрывал бы недавно обнаруженные старые игры; продление при каждом update нарушало бы предел жизни строки. In-memory jobs теряли бы состояние после restart; глобальная блокировка очереди мешала бы независимым workers. Уникальность только по source/entity/timestamp смешивала бы разные метрики и окна.
- Последствия: факт, metadata, snapshot и job имеют отдельный срок жизни; новый расчёт не сохраняет старые входные данные на дополнительные 45 суток. Cleanup выполняется порциями в безопасном порядке зависимостей. Политика Drive-файлов, backup, логов и долгосрочного архива остаётся открытой. Гонка с истечением lease требует проверки времени после ожидания блокировки, а не использования только начала SQL statement.
- Совместимость и переход: API и статусные/detail/snapshot-чтения применяют visibility до materialization/пагинации. Миграции и [deploy.sql](../../src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql) применяются управляемо, не на старте каждого процесса. Попытки со старым token не меняют результат нового владельца; при потере lease транзакция результата откатывается.
- Проверка: реальные PostgreSQL-тесты проверили миграции, semantic duplicate/conflict, claim/recovery/token fencing, конкурентное выполнение, expiry/cleanup прикладных таблиц и HTTP-поток. Export integration отдельно подтвердила rollback queue insert, durable checkpoint, completion, reclaimed lease и обе стороны status join. Четыре дополнительных PostgreSQL regression-сценария подтвердили свежую проверку срока после ожидания row lock и rollback ingestion/snapshot при истёкшем lease; повторный прогон persistence-проверок успешен.
- Связи: [TASK 03](../../Tasks/TASK_03_PERSISTENCE_JOBS.md), [Persistence](../../src/Roblox.Trends.Infrastructure.Persistence), [PostgreSQL tests](../../tests/Roblox.Trends.Persistence.Tests), [export tests](../../tests/Roblox.Trends.Export.Tests), [ADR-0001](#adr-0001), [ADR-0004](#adr-0004).

<a id="adr-0003"></a>

### ADR-0003 — Начальная min-max аналитика с явными пропусками и immutable snapshots

- Дата: 2026-10-18.
- Статус: принято; временная часть для новых снимков заменена [ADR-0005](#adr-0005). Запись ниже сохраняет исторические основания v1.
- Контекст: в дизайн-документе есть веса индикаторов, но нет полной нормализации, правил пропусков, численных порогов фаз и формулы confidence. Живые источники предоставляют текущие замеры, а не гарантированную синхронную историю.
- Решение: алгоритм `v1-minmax` применяет min-max 0..1 внутри сопоставимой когорты: одинаковые source, metric, unit/scale, точные границы окна, регион и язык. Единственный/постоянный cohort даёт `null` с причиной `insufficient_comparison`. Пропущенные компоненты не превращаются в ноль и не перераспределяют веса; итоговый score остаётся `null`. Visits delta требует точки ровно за семь суток без интерполяции; момент измерения не заменяется моментом job или анализа. Пока пороги и confidence-formula не заданы, snapshot возвращает `insufficient_history` и `low` вместе с ограничениями.
- Решение по воспроизводимости: snapshot хранит неизменяемые входные наблюдения и выбранный набор игр, request/период, algorithm version, параметры и Explanation. Период чтения ограничен входным expiry по [ADR-0002](#adr-0002). Сырые метрики разных шкал напрямую не складываются. Внешние сигналы пока не связаны с играми, поэтому отсутствующие YouTube/search/influencer/competition/freshness-компоненты явно отсутствуют.
- Основание: пользователь согласовал начальную min-max-нормализацию, сохранение пропусков и отсутствие выдуманных порогов; воспроизводимость и несмешивание шкал заданы дизайн-документом. Консервативная временная семантика выбрана явно, без утверждения несуществующих product thresholds.
- Альтернативы: нули и перераспределение весов скрыли бы нехватку данных; произвольные фазы, интерполяция и допуски по времени добавили бы несогласованную статистическую политику. Percentile/robust-normalization и временные buckets могут рассматриваться позже на репрезентативной выборке с отдельной версией алгоритма.
- Последствия: при асинхронном сборе у разных игр обычно разные instant windows, а точного seven-day baseline часто нет; нормализованные значения и delta поэтому часто `null`. Даже при доступном CCU итоговый рейтинг может быть недоступен. Это рабочий объяснимый snapshot pipeline, но не законченная модель трендов. Связь media → game и ручная приёмка классификации остаются отдельной работой.
- Совместимость и переход: nullable score-поля сохранены, `AnalysisSnapshotDto` дополнен Explanation совместимым optional-полем. Следующая статистическая политика требует новой algorithm version и сохранения её параметров; старые снимки не пересчитываются незаметно при чтении.
- Проверка: domain-тесты проверили нормализацию/веса/пропуски/decimal-границы и воспроизводимость; snapshot builder — точные окна, пропуски baseline, scope-конфликты и отсутствие фиктивных метрик. PostgreSQL reader/HTTP pipeline проверили согласованный набор входных данных, expiry и готовый snapshot. Репрезентативная ручная классификация не проверена из-за отсутствия размеченной выборки.
- Связи: [TASK 05](../../Tasks/TASK_05_ANALYTICS_CACHE.md), [Domain analytics](../../src/Roblox.Trends.Domain/Analytics), [Infrastructure.Analysis](../../src/Roblox.Trends.Infrastructure.Analysis), [ADR-0002](#adr-0002), [PROJECT_DESIGN_DOC.md](PROJECT_DESIGN_DOC.md).

<a id="adr-0004"></a>

### ADR-0004 — Snapshot cache и идемпотентный экспорт отчёта в Google Drive

- Дата: 2026-10-18.
- Статус: принято.
- Контекст: Redis должен ускорять чтение без обхода retention, а повтор export job после сетевого timeout не должен создавать несколько Drive-файлов. В исходном контракте присутствовал reportId, но отдельная модель отчётов не была определена.
- Решение по кэшу: Redis cache-aside используется только для immutable snapshots целиком с Explanation. Ключ `roblox:trends:v1:snapshots:{snapshotId}`; перед hit PostgreSQL global-filter projection проверяет реальный row expiry. TTL и expiry envelope равны меньшему из 30 секунд и оставшегося срока строки; payload ограничен 1 MiB. Повреждение/отказ кэша даёт miss, тяжёлый database fallback ограничен общим singleton limiter до восьми чтений. PostgreSQL-недоступность не маскируется сохранённым cache hit. Успешное сохранение инвалидирует ключ best effort.
- Решение по экспорту: в MVP `reportId = snapshotId`; поддерживаются JSON с полным DTO/Explanation и CSV с табличными полями и идентичностью/периодом snapshot. Числа invariant, RFC 4180-текст экранируется и защищён от spreadsheet formulas. Queue job и export row сохраняются атомарно до `202`. Перед multipart upload `files.generateIds` выдаёт file ID, который сохраняется в checkpoint через lease fence. Повтор использует тот же ID; `409` разрешается чтением metadata. Результат export row и queue Complete фиксируются одной транзакцией с live report/lease-проверкой. Authority статуса — `jobs.Status`, даже если export row после ошибки осталась queued.
- Основание: пользователь поручил серверный Drive export и Redis по дизайну; связь reportId со snapshot и конкретная cache/checkpoint-схема — локальные решения, закрывающие пробел без нового report builder или отдельной очереди. Официальные Google Drive [generateIds](https://developers.google.com/workspace/drive/api/reference/rest/v3/files/generateIds) и [upload guide](https://developers.google.com/workspace/drive/api/guides/manage-uploads) подтверждают повтор с предварительно выданным ID без дубликатов.
- Альтернативы: cache hit без БД либо expiry только от CreatedAt продлевал бы доступ к истёкшим входам. Слепой повтор POST upload без checkpoint мог бы создать дубликаты. Drive как архив прикладных фактов нарушал бы роль PostgreSQL и неявно менял retention. Отдельная сущность report пока не нужна для экспорта готового snapshot.
- Последствия: кэш уменьшает объём тяжёлых чтений, но сохраняет обязательный лёгкий запрос видимости в PostgreSQL. Экспорт имеет предел 4 MiB на multipart-файл и timeout 60 секунд. Credentials задаются серверной конфигурацией, без них возвращается диагностическая недоступность; выбрана минимальная API capability `drive.file`, а получение/refresh OAuth-токенов не реализовано. Политика удаления внешнего файла после истечения локальных строк не определяется этим решением.
- Совместимость и переход: маршрут экспорта сохраняет reportId и принимает `format=json|csv`; для текущей версии reportId равен snapshotId. GET status возвращает URL только при completed либо безопасный errorCode. Секреты отсутствуют в job payload, provenance и возвращаемых ошибках. Redis подключается после persistence через decorator registration без DI-cycle, отсутствие Redis допускает корректное чтение PostgreSQL.
- Проверка: cache-тесты через fake backend проверили TTL/actual expiry, expiration во время I/O, corrupt/oversized payload, Explanation/decimal, outages, cancellation и общий fallback limiter; DI composition проверена отдельно. Реальный Redis не запускался. Export unit/fake HTTP и реальные PostgreSQL integration проверили формат, checkpoint-before-upload, reuse/409, ошибки/отмену, атомарное enqueue/completion, lost lease, report expiry и status join. Реальный Drive upload и доступы пользовательского аккаунта не проверялись.
- Связи: [TASK 05](../../Tasks/TASK_05_ANALYTICS_CACHE.md), [TASK 07](../../Tasks/TASK_07_EXPORT.md), [Cache](../../src/Roblox.Trends.Infrastructure.Cache), [GoogleDrive](../../src/Roblox.Trends.Infrastructure.GoogleDrive), [cache tests](../../tests/Roblox.Trends.Cache.Tests), [export tests](../../tests/Roblox.Trends.Export.Tests), [ADR-0002](#adr-0002), [ADR-0003](#adr-0003).

<a id="adr-0005"></a>
### ADR-0005 — Ограниченное выравнивание наблюдений и недельный рост v2

- Дата: 2026-10-18.
- Статус: принято; заменяет временную часть ADR-0003 для новых снимков. Политика пропусков и веса остаются прежними.
- Контекст: в v1 асинхронные instant timestamps разных игр образовывали одиночные когорты; reader запроса 7d исключал baseline для current немного раньше capture. Velocity совпадала с нормализованной delta только при одинаковой длительности, а снижение накопительного Visits давало отрицательный прирост.
- Решение: `v2-windowed-minmax`, общий anchor = PeriodEndUtc. Current — последний допустимый instant point до anchor включительно, внутри исходного периода и не старше 15 минут. Baseline — ближайшая точка к current минус 7 суток в пределах ±15 минут; ничья разрешается более ранним временем. При одинаковом времени конфликт значений исключает расчёт; одинаковые факты выбираются детерминированно по collected time, provenance, external ID и adapter version. Source/metric/unit/region/language не смешиваются, сравниваются только точки одной политики в одном снимке.
- Решение по расчётам: VisitsDelta7d обозначает номинальную неделю с допуском, без интерполяции или подмены фактических timestamps. Velocity = delta / фактическая длительность в сутках и нормализуется отдельно. Любое снижение Visits или конфликт на принятой промежуточной точке между baseline/current даёт null с диагностикой, включая сброс и последующее восстановление выше baseline. Наблюдения вне выбранной области или недопустимого качества не становятся подтверждёнными фактами.
- Основание: пользователь поручил исправить временные окна и недельный рост после обсуждения следующего этапа и явно подтвердил предложенный допуск 15 минут в ответе на асинхронное уточнение. Начальное значение соответствует трём интервалам текущего пятиминутного расписания. Последующая калибровка на репрезентативных данных остаётся открытой.
- Альтернативы: точное совпадение timestamps сохраняло постоянные пропуски; неограниченный nearest выбирал бы устаревшие точки; интерполяция и приведение delta к идеальной неделе добавляли бы вычисленные наблюдения. Изменение raw timestamps нарушало бы provenance. Смешивание старых и новых политик в одном algorithmVersion нарушало бы воспроизводимость.
- История и retention: начало выборки support history = min(PeriodStartUtc, PeriodEndUtc − 7d − 15m − 15m). Только roblox/visits/count может выйти за исходный период; промежуточная история сохраняется для проверки монотонности. Для 7d добавляется максимум 30 минут, для 14d/30d границы не расширяются. Все фильтры expiry/persisted/observed/collected и capacity сохраняются; support history участвует в ближайшем expiry снимка. Сборщик не получает дополнительные внешние запросы из-за аналитики.
- Совместимость и переход: необязательные TemporalPolicy/TemporalEvidence добавлены в DTO, хранимые JSON snapshots и InputsJson сохраняют параметры и полные фактические endpoint ObservationDto, duration/offset/velocity/approximate flag. Старые v1 снимки читаются без пересчёта, EF migration не требуется. Первые 17 CSV-колонок сохранены, дополнительно экспортируются временные поля, политика и temporalEvidenceJson; старые снимки оставляют новые поля пустыми. Итоговые scores при пропусках остаются null, thresholds/confidence не определяются этой задачей.
- Проверка: 42 snapshot-теста, 8 PostgreSQL reader-тестов и 27 export unit/fake подтвердили границы, ближайшую точку/ничью, асинхронную нормализацию, отсутствие baseline до исходного периода, retention support history, reset/recovery/conflicts, разную фактическую velocity, JSON/CSV и старые snapshots. Полный прогон: 324 passed, 0 failed, 0 skipped; solution build — 0 warnings, 0 errors. PostgreSQL реальный, внешние HTTP/Drive/Redis в этом этапе не вызывались.
- Связи: [TASK 09](../../Tasks/TASK_09_TEMPORAL_ANALYTICS.md), [ADR-0003](#adr-0003), [Temporal policy](../../src/Roblox.Trends.Domain/Analytics/AnalysisTemporalPolicy.cs), [Snapshot builder](../../src/Roblox.Trends.Infrastructure.Analysis/AnalysisSnapshotBuilder.cs), [Reader](../../src/Roblox.Trends.Infrastructure.Analysis/PostgresAnalysisInputReader.cs), [Export](../../src/Roblox.Trends.Infrastructure.GoogleDrive/ExportFileBuilder.cs).

<a id="adr-0006"></a>
### ADR-0006 — Предложения связей и меток с ручным решением

- Дата: 2026-10-18.
- Статус: принято.
- Контекст: внешние наблюдения и названия уже сохраняются, но relatedVideos был пустым, а все classifications сразу влияли на каталог. В ТЗ нет утверждённой таксономии или вероятностной модели качества; автоматическое совпадение не доказывает связь игры и ролика.
- Решение: расширить существующую classifications статусом suggested/accepted/rejected, JSON evidence и текущими review metadata. Legacy default accepted сохраняет прежнюю видимость, новые записи начинаются с suggested. `game_link` использует target_kind=external_entity, target_id=канонический GUID сущности, label_value=Universe ID. Mechanic/theme разрешены для игры и внешнего контента; автоматический перенос меток видео на игру не выполняется.
- Правила: `title-phrases-v1` сопоставляет полные Unicode/NFKC-фразы по границам токенов. Для игры нужно два токена либо восемь букв/цифр; короткие названия остаются ручными. Одинаковые нормализованные названия разных игр сохраняются как неоднозначные предложения. Mechanic/theme rules передаются явно; встроенного набора категорий нет. `manual-v1` сохраняет предложение исследователя и reason. Пустые/непригодные metadata пропускаются с диагностикой, не ломая остальные цели. Confidence low/medium относится к совпадению правила, после принятия manual означает исследовательское решение, не вероятность и не confidence рейтинга.
- Основание: пользователь поручил продолжить следующий этап — связи контента и классификацию. Консервативная очередь предложений и явные правила позволяют реализовать этап без неподтверждённой таксономии и автоматического присвоения фактов. Репрезентативную экспертную оценку нельзя заменить синтетическими тестами.
- Review и конкуренция: блокировки берутся games по ID → external_entities по ID → classification. Время БД читается после ожидания; проверяются живые родители, собственный expiry и fingerprint названий/первого сохранения. Stale evidence запрещает accept, но допускает reject/отзыв. ExpectedStatus защищает от противоречащего устаревшего решения; повтор того же решения не перезаписывает audit. Исправление accepted/rejected требует актуального expectedStatus. Повтор генерации не оживляет rejected и не продлевает timestamps. Хранится текущее решение; прежнее может сохраниться в уже созданном immutable snapshot.
- Retention: новый expiry=min(firstPersist+45d,expiry всех родителей). Десять прикладных таблиц сохраняются; cleanup и глобальные фильтры продолжают охватывать классификации. Создание и review не продлевают срок. Принятое решение относится к идентичности сущности и остаётся до исправления/expiry; последующая смена названия не является автоматическим отзывом, но новое подтверждение со старым evidence отклоняется. Истечение родителей скрывает записи, прежнее evidence не применяется к новому воплощению metadata.
- Read side и снимки: только accepted попадает в каталог/фильтры/rank counts. Primary выбирается по наличию review time, затем latest review, label value и ID. RelatedVideos выбирает уникальные живые video с HTTPS до limit 100 и включает ID/evidence. AnalysisInput и Explanation.Classifications сохраняют accepted labels/links с provenance, rule version, решением и сроками; максимум 5000 evidence rows с явной ошибкой превышения. Review после capture исключается, родительский expiry учитывается. Классификация видео сама по себе не определяет формулу YouTube activity; веса/алгоритм временной аналитики v2 не менялись.
- API: GET /api/v1/content; GET/POST /api/v1/classifications/suggestions; POST /api/v1/classifications/proposals; POST /api/v1/classifications/{id}/review. Запрос ограничен 100 играми, 100 внешними сущностями, 20 правилами по 10 фраз; максимум 500 предложений. Статусы 400/404/409/503 отражают валидацию, отсутствие, конфликт и недоступность. Reviewer — локальная подпись, не аутентифицированная учётная запись; production authentication остаётся отдельной работой.
- Совместимость: migration ContentClassificationReview только добавляет пять колонок, индекс и CHECK; существующие поля/строки не удаляет. Применена управляемым idempotent deploy.sql к собственной dev DB после тестов. API/worker не применяют миграции при старте. DTO дополнены optional evidence/классификациями; старые JSON snapshots читаются, их результаты не пересчитываются при изменении решений. JSON-экспорт сохраняет Explanation, CSV дополняется classificationsJson по конкретной игре без изменения предыдущих колонок; legacy оставляет поле пустым. Миграция rollback/legacy insert/upgrade проверена только на одноразовой тестовой БД.
- Проверка: 44 Domain matching, 27 HTTP boundary/status, 16 PostgreSQL write/review, 9 read-side/as-of и 2 HTTP+PostgreSQL workflow — успешно. Полный прогон: 280 general + 80 PostgreSQL + 25 cache + 38 export = 423 passed, 0 failed, 0 skipped. Сборка всех проектов — 0 warnings/errors. Проверены конкуренция, lock expiry, idempotency, stale evidence, revoke, empty metadata, accepted-only visibility, provenance, immutable old snapshot и migration compatibility. Первоначальный полный прогон обнаружил старое Assert.Single(migrations); тест обновлён на полную применённую цепочку и отсутствие pending migrations, повторный прогон успешен.
- Ограничения: реальных YouTube/Drive/Redis в этом этапе не вызывали; синтетический corpus проверяет правила, но не доказывает точность на реальном контенте. Формулы внешних индикаторов, confidence/фазы и полноценная экспертная выборка остаются открытыми.
- Связи: [TASK 10](../../Tasks/TASK_10_CONTENT_CLASSIFICATION.md), [Matcher](../../src/Roblox.Trends.Domain/Classification/ContentTitleMatcher.cs), [Store](../../src/Roblox.Trends.Infrastructure.Persistence/PostgresContentClassification.cs), [API](../../RobloxTrendsWebApi/Endpoints/ClassificationEndpoints.cs), [ADR-0002](#adr-0002), [ADR-0003](#adr-0003), [ADR-0005](#adr-0005).

<a id="adr-0007"></a>
### ADR-0007 — Воспроизводимые YouTube-индикаторы отслеживаемого корпуса

- Дата: 2026-10-18.
- Статус: принято; дополняет ADR-0005 и ADR-0006 для новых снимков.
- Контекст: accepted video → game links уже сохраняются, но внешние компоненты рейтинга оставались null. ТЗ называет activity, число публикаций и авторов без точных raw-определений. Ограниченный поиск не доказывает полноту YouTube, отсутствующий счётчик не является нулём, а channel title не задаёт идентичность автора.
- Основание: пользователь поручил продолжить внешние индикаторы и отдельно подтвердил четыре консервативных определения: сумма среднесуточных приростов views, число публикаций за 7 суток, разные channel IDs у публикаций того же окна и разность с предыдущим недельным окном. Согласованная ранее политика 15 минут применяется к текущим views и свежести метаданных; baseline выбирается в пределах ±15 минут. Дальнейшая калибровка качества и охвата остаётся открытой.
- Решение: новые снимки имеют `algorithmVersion=v3-youtube-indicators`. Anchor = PeriodEndUtc, независимо от period preset. Corpus = уникальные живые YouTube video с accepted game_link и review не позже capture. Только sourceIds с youtube и пустые region/language filters допускают расчёт глобальных счётчиков. Activity = `Σ((viewsCurrent−viewsBaseline)/actualElapsedDays)`; current не старше 15 минут, baseline ближайший к current−7d с допуском ±15 минут, ничья — раньше. New content = количество опубликованных в `(anchor−7d,anchor]`. Influencer breadth = количество разных channel IDs у публикаций того же окна. Creator breadth growth = current breadth минус breadth публикаций `(anchor−14d,anchor−7d]`; отрицательные сырые значения допустимы.
- Полнота и пропуски: activity требует пригодную пару для каждого видео корпуса; публикационные метрики требуют даты всех видео и свежие метаданные, канальные — известные IDs всех нужных публикаций соответствующего окна. Нет связей, источник не выбран, региональная область, неизвестные или будущие данные дают null. Ноль означает проверенное отсутствие публикаций/каналов в окне непустого известного корпуса либо нулевые приросты всех пригодных пар. Новому ролику не приписывается baseline=0; интерполяция не выполняется. Пары и промежуточная история должны иметь одну одинаковую непустую adapter version; версии 3.1 и 3.2 не смешиваются. Снижение views, конфликт и overflow дают диагностику. Каждый raw-индикатор отдельно min–max нормализуется; веса существующих score-формул и запрет перераспределения весов сохранены.
- Семантика поставщика: [официальный video resource](https://developers.google.com/youtube/data/reference/rest/v3/videos) определяет publishedAt как публикацию, отличную в некоторых случаях от upload, а channelId может изменяться при переназначении видео. Используется текущее назначение канала для обоих окон; число каналов не называется доказанным числом независимых людей. Документация viewCount указывает изменение определения 24 августа 2026 года для всех форматов видео. Поскольку точное время перехода не установлено, локальная безопасная граница — 2026-08-25 00:00 UTC для обоих endpoints. Это консервативный выбор реализации, а не приписанный поставщику timestamp. Views не равны уникальным зрителям, а сумма по нескольким играм с общим роликом не является уникальным охватом.
- Хранение: `youtube-data-v3.2` возвращает ChannelId, UTC publication, фактический MetadataObservedAtUtc и MetadataProvenance. Discovery остаётся без дополнительных HTTP-запросов; provenance различает videos#snippet и search#snippet. `SourceEntity.CreatedAtUtc` для видео сохраняется как PublishedAtUtc, не как retention-start. Миграция `20261017203421_ExternalContentMetadata` добавляет четыре nullable-колонки к external_entities; старые строки остаются null, выдуманного backfill нет. Старый или неверсионированный ответ не перезаписывает свежие метаданные; replay одного содержимого стабилен, одинаковый observed timestamp с другим payload даёт external_metadata_identity_conflict и rollback job transaction. Сравнения учитывают микросекундную точность PostgreSQL. Изменения не продлевают PersistedAtUtc/ExpiresAtUtc; истёкшая сущность может быть обнаружена заново.
- Чтение и воспроизводимость: repeatable-read/captured UTC сохраняются. Reader выбирает внешние observations только при нужном source/global scope, связывает EntityId с реальным Video ID и ограничивает все observations общей ёмкостью 50000, classifications — 5000. История views до anchor−7d−30m не подменяет исходный период ответа. Метаданные после capture не становятся историческими атрибутами; expiry использованных external rows, metadata и accepted links ограничивает snapshot. InputsJson и Explanation сохраняют corpus, coverage, исходные метаданные, link IDs, views endpoints/duration и причины пропусков. Запросы анализа не вызывают providers.
- Альтернативы: суммы lifetime views зависят от возраста контента; нулевое заполнение отсутствующих baseline создаёт ложный рост; частичное суммирование скрывает пробелы корпуса. Channel title смешивает разные каналы и переименования. Экстраполяция на весь YouTube не подтверждена полнотой ограниченного поиска. Сумма views/Visits/search без нормализации нарушает дизайн. Старые snapshots нельзя пересчитывать при новых правилах или review, иначе теряется воспроизводимость.
- Совместимость и переход: новые DTO-поля nullable/optional; `/api/v1/content` раскрывает publication/channel/as-of/provenance. API/worker запускаются после управляемого применения проверенного deploy.sql; автоматической миграции при старте нет. JSON хранит evidence целиком, CSV дополняет прежние колонки сырыми индикаторами, coverage и youtubeIndicatorsJson. Исторические v1/v2 snapshots читаются без пересчёта и оставляют новые поля пустыми. Redis продолжает кэшировать immutable snapshot и проверять реальную видимость через PostgreSQL.
- Последствия: три источника manual и отсутствие YouTube credentials сохраняют честную недоступность. Нужна накопленная совместимая недельная история; старые и новые adapter versions не соединяются. YouTube scheduler не добавлен: повторный сбор задаётся отдельно с учётом квоты. Search-компоненты, acceleration/competition/freshness, thresholds и confidence остаются открытыми; готовность полного рейтинга этим решением не утверждается. Проверка на репрезентативном реальном корпусе не заменяется синтетическими тестами.
- Проверка: EF migration generation/build выполнены успешно; проверка pending model changes подтвердила соответствие модели snapshot. Up добавляет только четыре nullable-поля, idempotent SQL содержит все четыре операции и новую запись истории. Проверки вычислений, scope/as-of/retention/capacity, metadata ordering/replay/conflicts, legacy migration, snapshots и JSON/CSV прошли: 341 general + 96 PostgreSQL + 25 cache + 40 export = 502 passed, 0 failed, 0 skipped. Сборка всех 19 проектов — 0 warnings/errors. Доказательства — TestResults/external-final-*.trx, external-build.log и external-summary.json; добавочная migration применена к своей dev DB, запись истории подтверждена. Реальные YouTube/Google Drive/Redis в рамках этого этапа не вызывались.
- Связи: [TASK 11](../../Tasks/TASK_11_EXTERNAL_INDICATORS.md), [Calculator](../../src/Roblox.Trends.Infrastructure.Analysis/YouTubeIndicatorBuilder.cs), [Reader](../../src/Roblox.Trends.Infrastructure.Analysis/PostgresAnalysisInputReader.cs), [Adapter](../../src/Roblox.Trends.Adapters.YouTube/YouTubeSourceAdapter.cs), [Metadata store](../../src/Roblox.Trends.Infrastructure.Persistence/PostgresExternalCollectionStore.cs), [Migration](../../src/Roblox.Trends.Infrastructure.Persistence/Migrations/20261017203421_ExternalContentMetadata.cs), [ADR-0003](#adr-0003), [ADR-0005](#adr-0005), [ADR-0006](#adr-0006).

<a id="adr-0008"></a>
### ADR-0008 — Изменение недельной скорости Visits

- Дата: 2026-10-18.
- Статус: принято. Основание — явный ответ пользователя: «Разность недельных скоростей (рекомендуется)».
- Контекст: Growth Score включает acceleration с весом 0.25, но его определение отсутствовало. Уже есть недельный Visits baseline, min–max и политика null без перераспределения весов. Нужен воспроизводимый signed raw indicator без выдуманной истории.
- Решение: v4-visits-acceleration вычисляет текущую дневную скорость Visits минус дневную скорость предыдущей недели, обе по фактическим длительностям. Один общий 7d baseline служит концом предыдущего и началом текущего интервала. Raw показатель может быть отрицательным; единица count_per_day_difference, не проценты и не производная в сутки². Он отдельно нормализуется в одной source/metric/unit/scope когорте и передаётся в прежний слот Growth Score. Остальные веса, missing-policy, фазы и confidence не меняются.
- Временная политика: current не старше 15 минут; оба baseline выбираются независимо относительно current−7d и current−14d, nearest с допуском ±15 минут, tie earlier. Точки не интерполируются. Фактический прошлый интервал может отличаться от недели до ±30 минут, смещения и длительности раскрываются в evidence. Цепочка target14=выбранный7d−7d отвергнута: она накапливала бы смещение третьей точки и требовала другой support boundary.
- Проверка фактов: только observed nonnegative integer instant Visits из одинаковой source/entity/region/language, UTC и as-of capture; поздний сбор допустим до capture, observation — до comparison anchor. Проверяется весь сохранённый интервал третья→текущая, включая intermediate points, conflicts, resets и одну непустую adapter version. При ошибке старой недели acceleration null с причиной, пригодные недельные delta/velocity сохраняются. После конфликта ближайшего baseline более дальняя точка не подбирается.
- Хранение: только Visits support расширяется до anchor−14d−30m; public PeriodStart не переписывается. Для 30d исходная граница остаётся раньше support. VisitsWindow=7d сохраняется, YouTube lookback не расширяется. Новые точки учитываются в прежнем общем лимите 50000 game/external observations и минимальном expiry входов. Capacity failure явный; лимит не повышается и история не усекается. Это ограничивает допустимый объём tracked corpus при частом сборе.
- Альтернативы: относительный рост скорости в процентах не выбран пользователем и требовал бы отдельной политики нулевого denominator; фиктивные baseline/нулевая история и перераспределение весов отвергнуты. Полная модель рейтинга и экспертная калибровка остаются отдельной работой.
- Совместимость и переход: optional VisitsAccelerationEvidenceDto в TemporalEvidence и четыре optional-параметра TemporalPolicy; v1/v2/v3 снимки читаются без пересчёта. JSON сохраняет evidence; CSV дополняет прежние 38 колонок семью полями доказательств и четырьмя параметрами политики. InputsJson сохраняет формулу/единицу/selection/scope и входы. Схема БД, миграции и зависимости не меняются; реальные внешние calls не требуются.
- Проверка: unit, PostgreSQL pipeline/retention/capacity, legacy JSON/CSV и сборка прошли: **393 general + 101 PostgreSQL + 25 cache + 44 export = 563 passed, 0 failed, 0 skipped**, build всех 19 проектов 0 warnings/errors. Доказательства — TestResults/acceleration-final-*.trx, acceleration-build.log и acceleration-summary.json. Первый целевой general-прогон выявил старое сравнение вложенного списка по ссылке; проверка исправлена на значения, полный повтор успешен. Независимый read-only review не нашёл блокирующих расхождений формулы, истории, compatibility и прежних показателей.
- Связи: [TASK 12](../../Tasks/TASK_12_VISITS_ACCELERATION.md), [Calculator](../../src/Roblox.Trends.Infrastructure.Analysis/VisitsAccelerationBuilder.cs), [Temporal policy](../../src/Roblox.Trends.Domain/Analytics/AnalysisTemporalPolicy.cs), [Snapshot builder](../../src/Roblox.Trends.Infrastructure.Analysis/AnalysisSnapshotBuilder.cs), [ADR-0005](#adr-0005), [ADR-0007](#adr-0007).

<a id="adr-0009"></a>
### ADR-0009 — Ручная общая выгрузка Google Trends как immutable batch

- Дата: 2026-10-18.
- Статус: принято. Основание — явный выбор пользователя «Ручной импорт Google Trends (рекомендуется)»: сначала сохранение данных с контекстом/привязками, затем отдельное подключение к рейтингу.
- Контекст: Google Trends adapter объявлен manual, разрешённый API-доступ не настроен. В generic ObservationDto нет typed comparison context; его semantic identity не различает разные относительные шкалы выгрузок. Google Trends и Wordstat нельзя объединять как одну raw шкалу. По [FAQ Google](https://support.google.com/trends/answer/4365533?hl=en) web index зависит от времени и географии, ноль может означать малый объём, daily charts при диапазоне от 30 дней используют UTC. [Официальный API](https://developers.google.com/search/apis/trends) остаётся отдельным доступом alpha и имеет другую шкалу; наличие публичной страницы не предоставляет его проекту.
- Решение: отдельный bounded import-only порт/CSV parser и retained таблица search_imports. Batch атомарно сохраняет одну заявленную общую выгрузку, raw UTF-8 CsvText, точные tokens/indexes, typed context и mappings с incarnation игр, автора заявления и provenance. DataQuality=manual_reported, MetricDefinition=google_trends_web_relative_interest_v1; ни observed фактов, ни video classifications импорт не создаёт. API читает собственные immutable batches, не generic source observations. Parser зарегистрирован в общем SourceRegistration для API и Worker; explicit AddTrendsSearchImports подключает manual store в API отдельно от базового persistence, реализация зависит от application parser-порта.
- Границы формата: English daily CSV, Day/ISO dates, optional BOM/blank lines/All categories preamble, UTC range 30..45d, web/all categories, 1..8 колонок и разных Universe IDs, максимум 360 точек/64 KiB CSV, JSON body 512 KiB. Сетка полная по датам; отсутствующая ячейка сохраняется как missing, но отсутствующая строка не интерполируется. Literal 0 помечается low_volume_or_zero, <1 — below_one/null, положительные целые 1..100 — index. LastBucketIsPartial обязателен, проверяется относительно времени экспорта. Другие локали/гранулярности/категории отклоняются.
- Общая шкала: ContextHash включает источник, определение метрики, заданный контекст, упорядоченный query set, hash CSV и время выгрузки. PayloadHash дополнительно включает подпись, URL, bindings и partial attestation, но не ImportId; порядок manifest array не меняет identity. RawCsvSha256 считается по точному UTF-8 CsvText, включая переданный BOM. Хэш и ComparisonConfirmed не доказывают происхождение CSV, полноту поиска или правильность ручного mapping; утверждение об общей настройке остаётся ответственностью оператора. Автоматической калибровки между batches нет.
- Атомарность и retention: game rows блокируются в стабильном порядке, затем advisory transaction lock ImportId защищает отсутствие строки и конкурентный replay. После ожидания используется свежий clock_timestamp и повторная валидация; сохраняются GamePersistedAtUtc и min(45d, expiry всех родителей). Точный live replay возвращает прежний batch без renewal, иной payload — 409, истёкший ID до cleanup — 409. Коррекция требует нового ID; оригинальные привязки при replay/read — исторический аудит, не утверждение о текущей live игре. Будущая аналитика обязана сверять parent incarnation и expiry. SQL trigger и EF guard запрещают UPDATE, DELETE/TRUNCATE/cleanup остаются допустимыми. После удаления expired строки tombstone за пределами retention не хранится.
- Альтернативы: добавлять context/query metadata в generic external entities/observations и расширять video game_link можно позднее при подтверждённой необходимости. Для import-only это затрагивало бы больше связей и рискованно смешивало ручные данные с автоматическими. Одна небольшая immutable JSON batch выбрана для явного контекста и атомарного сохранения; SQL-агрегации по её точкам пока не нужны. Новая таблица не подменяет durable jobs и не записывает данные в job payload как storage.
- Совместимость и переход: additive migration GoogleTrendsManualImports добавляет одиннадцатую прикладную таблицу, индексы/CHECK и trigger/function; старые таблицы и snapshots не меняются. Cleanup обрабатывает новую таблицу первым. Новых package dependencies и изменения версии scoring нет: v4/search_interest/search_delta остаются прежними и null. Полная search-аналитика потребует согласовать формулы, recency, выбор/отзыв batch и сопоставимость между играми. Auth/production доступ, реальный Google export и внешнее deployment в этот этап не входят.
- Проверка: parser/HTTP/PostgreSQL сценарии, migration/cleanup и общий DI regression прошли: **524 general + 114 PostgreSQL + 25 cache + 44 export = 707 passed, 0 failed, 0 skipped**, build 19 проектов 0 warnings/errors. Доказательства — TestResults/search-import-complete-*.trx, search-import-build-verified.log и search-import-summary.json. EF model check согласован; additive SQL применён к собственной dev DB, migration history подтверждена. Первый PG fixture пытался UPDATE immutable строки; исправлен на clock boundary. Проверка cache DI выявила зависимость parser в базовом persistence; регистрация manual service вынесена в явный AddTrendsSearchImports, полный повтор успешен. PowerShell helper проверяется синтаксически, реальная пользовательская выгрузка не запрашивается и не импортируется.
- Связи: [TASK 13](../../Tasks/TASK_13_GOOGLE_TRENDS_IMPORT.md), [Parser](../../src/Roblox.Trends.Adapters.GoogleTrends/GoogleTrendsCsvParser.cs), [Store](../../src/Roblox.Trends.Infrastructure.Persistence/PostgresGoogleTrendsImports.cs), [API](../../RobloxTrendsWebApi/Endpoints/SearchImportEndpoints.cs), [Helper](../../scripts/Import-GoogleTrends.ps1), [Migration](../../src/Roblox.Trends.Infrastructure.Persistence/Migrations/20261017212958_GoogleTrendsManualImports.cs), [ADR-0002](#adr-0002), [ADR-0008](#adr-0008). Использование batch в рейтинге позже добавлено ADR-0010.

<a id="adr-0010"></a>
### ADR-0010 — Поисковые компоненты одной явно выбранной выгрузки

- Дата: 2026-10-18.
- Статус: принято. Пользователь утвердил среднее последней завершённой недели, разность со средним предыдущей, ограничение48h и выбор одного ImportId. Основания — два явных асинхронных ответа «Да» с описанными ограничениями.
- Контекст: импорт сохраняет общую относительную шкалу и ручную привязку, но до TASK 14 search slots всегда null. Нужно воспроизводимо использовать ровно выбранную выгрузку, сохранив manual_reported и существующие веса/нормализацию.
- Решение: optional GoogleTrendsImportId в AnalysisJobRequestDto, при выборе обязательный source google_trends; Guid.Empty запрещён. Без ID старые jobs остаются валидными, search null. Никакого latest selection, объединения контекстов/Wordstat, автоматического отзыва или замены batch. Missing/expired выбранный batch даёт terminal analysis_search_import_missing_or_expired; ошибка целостности чтения — analysis_search_import_invalid.
- Формула: search_interest=mean семи завершённых UTC daily indices; search_delta=currentMean−previousMean. Окна [E−7d,E) и [E−14d,E−7d) не зависят от periodPreset. Общий E=RangeEnd либо RangeEnd−1d при последнем partial. E не позже comparison anchor, возраст≤48h включительно. E не отодвигается к последнему пригодному значению. Каждому среднему нужны все семь positive index tokens1..100; 0/<1/missing/partial/несогласованный raw token дают null соответствующему окну. Плохая предыдущая неделя не уничтожает текущее среднее. Signed delta и подтверждённый ноль delta допустимы.
- Scope и mapping: global batch Region='' требует пустого regions; региональный — ровно один совпадающий регион. Languages не поддерживается. Сравниваются фактическая live Game.PersistedAtUtc и сохранённая incarnation mapping; несопоставленная/изменённая игра исключает только свои search-компоненты. Наличие filtered gameRows не используется как доказательство существования всех родителей batch. Полные исходные контекст/подпись/хэши/series остаются в Input/Evidence; ручное заявление не становится независимо проверенным observed фактом.
- Чтение и retention: одна выбранная строка читается внутри существующего RR, as-of capture и до expiry. SQL не передаёт raw CSV, JSON ограничивается1MiB до передачи; bounded DTO/identity/count проверяются. Все manual points выбранного batch резервируются в общем limit50000 до game/YT чтения; превышение даёт явную ошибку. Expiry снимка включает batch и live родителей, прежние наблюдения/классификации. Новых row locks, таблиц, миграций или зависимостей нет; сохранение по прежнему fence проверяет срок входов.
- Нормализация и scoring: v5-google-trends-search отдельно нормализует mean и delta по source/metric/unit/region/language/importId/contextHash/windowEnd. Непостоянный cohort может дать0..1; один/constant cohort остаётся null. Search компоненты подставляются в прежние веса0.10 Popularity и0.10 Growth. Масштаб scores0..1, остальные веса и политика null без перераспределения не меняются. Полные численные Popularity/Growth доступны при всех пригодных normalized inputs; Opportunity, confidence и пороги фаз не получают новых правил.
- Альтернативы: автоматический freshest batch отвергнут пользователем в пользу explicit ID. Использование нулей Google как точного отсутствия поисков, неполных недель, интерполяции, value-based fallback и смешивание разных экспортов не соответствуют утверждённой осторожной политике. Относительное изменение в процентах не выбиралось.
- Совместимость: optional input/request/GameScoreExplanation.SearchIndicators/AnalysisExplanation.SearchPolicy. Сохранённые v1–v4 читаются без пересчёта, старые jobs без выбора не подключаются к новой выгрузке автоматически. InputsJson хранит ID, public policy и исходную batch/родителей; JSON сохраняет всё evidence. CSV оставляет первые49 колонок и добавляет11 search полей + searchPolicyJson (всего61); новые поля исторических снимков пусты.
- Проверка: целевые general 605 и PostgreSQL 132 прошли; полный итог — **605 general + 132 PostgreSQL + 25 cache + 48 export = 810 passed, 0 failed, 0 skipped**, сборка 19 проектов без предупреждений и ошибок. Доказательства — TestResults/search-score-final-*.trx, search-score-build.log и search-score-summary.json. Независимый review не нашёл существенных проблем. Полный pipeline использует синтетические данные с физически допустимой YouTube baseline после публикации в пределах допуска 15 минут; это проверка формул/сохранения, не репрезентативное исследование качества.
- Связи: [TASK 14](../../Tasks/TASK_14_SEARCH_ANALYTICS.md), [Builder](../../src/Roblox.Trends.Infrastructure.Analysis/GoogleTrendsSearchBuilder.cs), [Reader](../../src/Roblox.Trends.Infrastructure.Analysis/PostgresAnalysisInputReader.cs), [Composition](../../src/Roblox.Trends.Infrastructure.Analysis/AnalysisSnapshotBuilder.cs), [Evidence](../../src/Roblox.Trends.Contracts/GoogleTrendsSearchEvidenceDto.cs), [ADR-0009](#adr-0009), [ADR-0008](#adr-0008).

<a id="adr-0011"></a>
### ADR-0011 — Сводный внешний интерес из двух нормализованных индикаторов

- Дата: 2026-10-18.
- Статус: принято. Пользователь явно подтвердил равные веса и строгие пропуски в ответе на вопрос о формуле.
- Контекст: дизайн 7.2 задаёт вес External Interest в Opportunity, но не его состав. TASK 11 и TASK 14 уже дают объяснимые нормализованные YouTube activity и Search interest.
- Решение: чистый domain CalculateExternalInterest использует 0.50 каждого компонента. При любом null результат null с именами недостающих входов, значения за пределами 0..1 отклоняются. Дополнительная нормализация суммы запрещена: противоположные компоненты дают одинаковые 0.5 и остаются пригодным результатом. Веса Opportunity не меняются; competition/freshness/confidence по-прежнему null, фазы insufficient_history/low.
- Ограничения: это сохранённая YouTube-выборка и выбранная manual Google Trends batch. Сравнимость определяется действующими правилами каждого индикатора; когорты пригодных игр и фактические окна могут отличаться. Это не доказательство независимости источников, не оценка всего рынка и не численная confidence. TikTok/Wordstat не включаются.
- Совместимость: новая версия v6-external-interest, existing normalizedComponents.external_interest_score и missingComponents.external_interest. Optional ExternalInterestPolicy сохраняет веса, формулу и scope в JSON и InputsJson. Первые 61 CSV-колонка неизменны, добавлены externalInterestScore и externalInterestPolicyJson; без сохранённой политики оба поля пусты. Исторические снимки не пересчитываются. Новых таблиц, миграций, зависимостей и параметров запроса нет.
- Альтернативы: исходные views и search indices не складываются; перенормализация результата меняла бы утверждённую формулу. Автоматическое перераспределение веса при одном источнике противоречит решению пользователя. Подмена отсутствующих компонентов Opportunity значениями не согласована.
- Проверка: независимый review не нашёл существенных ошибок. **627 general + 132 PostgreSQL + 25 cache + 52 export = 836 passed, 0 failed, 0 skipped**, сборка 19 проектов без предупреждений и ошибок. Доказательства — TestResults/external-interest-final-*.trx, external-interest-build-restored.log и external-interest-summary.json. Проверены domain/composition/handler/PG/legacy/CSV, включая 0.5 для противоположных компонентов. Первый no-restore build потребовал восстановления отсутствующего OpenAPI-пакета; повтор успешен без изменения версий. Реальные источники и экспертная оценка этим этапом не выполняются.
- Связи: [TASK 15](../../Tasks/TASK_15_EXTERNAL_INTEREST.md), [Calculator](../../src/Roblox.Trends.Domain/Analytics/TrendScoreCalculator.cs), [Builder](../../src/Roblox.Trends.Infrastructure.Analysis/AnalysisSnapshotBuilder.cs), [Policy](../../src/Roblox.Trends.Contracts/ExternalInterestPolicyDto.cs), [ADR-0010](#adr-0010).

<a id="adr-0012"></a>
### ADR-0012 — Консервативный Charts discovery и размер immutable envelope

- Дата: 2026-10-18.
- Статус: принято как локальное решение реализации; финальный тестовый прогон после изменений ещё требуется.
- Контекст: Task 17 выявил реальные страницы `get-sort-content` без игровой пагинации, но с ограниченным (около 100 игр) составом; хранилище до изменений принимало 2 MiB JSON, тогда как каждый ответ провайдера допускал 4 MiB. HTTP limiter учитывал длинный `Retry-After`, но второй chart рисковал ошибочно получить `provider_timeout` ещё до сетевого запроса.
- Решение: не изобретать не подтверждённый параметр пагинации. При будущих неожиданных игровых токенах сохранять `partial/continuation_not_supported`, а `CanConfirmAbsence=false` всегда. Сохранение immutable run по lease/fence остаётся без создания `GameRow`. `FailFastOnLongRateLimit` применяется только к bounded запросам discovery: при заранее известной задержке throttle свыше 5 секунд бросается типизированное исключение и adapter возвращает `rate_limited` до 30-секундного timeout. Другие запросы продолжают ожидать серверное окно.
- Схема: добавочная migration `20261018120000_RobloxChartsDiscoveryPayloadBound` повышает `ck_roblox_discovery_runs_bounds` с 2 MiB до 20 MiB, синхронно с моделью EF, проверкой чтения и idempotent deploy.sql. Старые данные, таблицы и retention не трогаются. 20 MiB покрывают суммарные два ограниченных ответа по 4 MiB с запасом повторного JSON-экранирования.
- Основание: явный запрос пользователя завершить Task 17 и подготовить реальную UI/SQL проверку; публично подтверждён текущий endpoint без игрового продолжения (официальное объявление и запрос функции в DevForum).
- Альтернативы: искусственно запрашивать `pageToken` было бы ложной гарантией полноты; оставить 2 MiB означало бы, что адаптер принимает данные, которые persistence отвергает; выполнять полный `Retry-After` внутри 30-секундного deadline приводило бы к неверной диагностике. Молча усекать игры вместо расширения envelope значило бы терять обнаруженные Universe ID.
- Последствия: `available` доказывает лишь корректное получение опубликованного bounded slice, не отсутствие игр; перепроверка изменений API потребуется при появлении cursor. БД и HTTP потенциально хранят/передают большие JSON, но только до конечного документированного предела. Инварианты jobs/lease/expiry не меняются. В разработке доступна пробная одно-origin веб-страница, не заменяющая Task 21.
- Совместимость и переход: опубликованные DTO и routes не меняются. Existing PostgreSQL необходимо обновить новой миграцией перед запуском нового бинарника, API/worker миграции автоматически не применяют. Rollback на 2 MiB невозможен без удаления или сокращения больших записей: миграция Down в этом случае корректно завершается CHECK-ошибкой, а не теряет данные.
- Проверка: до исправлений в архиве 903 успешных теста и реальный Charts smoke 155 уникальных ID; после исправлений добавлены rate-limit и large-envelope regression tests, статическая синхронизация C#/migration/deploy и JS syntax проверены. Новый .NET SDK build, PostgreSQL test, smoke и UI/SQL просмотр ожидают прогона на машине с необходимыми компонентами.
- Связи: [TASK 17](../../Tasks/TASK_17_ROBLOX_CHARTS_DISCOVERY.md), [TASK 18](../../Tasks/TASK_18_LOCAL_MONITORING.md), [README](../../README.md), [Migration](../../src/Roblox.Trends.Infrastructure.Persistence/Migrations/20261018120000_RobloxChartsDiscoveryPayloadBound.cs).

<a id="adr-0013"></a>
### ADR-0013 — Single-source Windows binary release вместо копии репозитория

- Дата: 2026-10-18.
- Статус: принято как вариант локального выпуска для приёмки; Windows e2e ещё не проведён.
- Актуализация 2026-10-19: решение заменено **в части целевого browser entry point и привязки жизни сборщиков к launcher** новым [ADR-0014](#adr-0014). Принцип binary release из единственного backend source и история текущей Go-реализации сохраняются; WinForms/новый host ещё не реализованы. Для нового пакета клиент имеет отдельный исходный проект по TASK 34, без копирования backend.
- Контекст: прежний `RobloxTrendsLauncher.exe` требует `.sln`, исходники и .NET SDK, делает build при каждом запуске и вынуждает копировать всю разработку пользователю. Пользователь потребовал более производственный способ без второго исходного проекта.
- Решение: один C# репозиторий; `Build-Release.cmd` публикует self-contained / single-file API и worker в `.gitignore`-папку `artifacts/` без исходников. Компактный Go launcher запускает опубликованные бинарники и применяет включённый `deploy.sql` (с прежним scope/поведением миграции), управляет процессами через Job Object. Локальный режим API доступен только по `127.0.0.1` и явно включает диагностическую статику в Release без открытия её публичному хостингу. PostgreSQL остаётся внешней локальной службой; connection/credentials — только в профиле пользователя.
- Альтернативы: один монолит API+worker внутри EXE сильнее связывает жизненные циклы и мешает переносить worker на сервер; shipping `.sln`+`dotnet run` не является release; включение встроенной БД/полного GUI installer значительно увеличивает scope. Публикация зашифрованных секретов в bundle запрещена.
- Совместимость: REST DTO, PostgreSQL storage и прежний штатный Development start не меняются. Публичная Production-конфигурация оставляет HTTPS/HSTS; флаг `RobloxTrends:LocalDesktop` должен задаваться только локальным launcher. `artifacts/` не версионируется. Пересборка bundle не сбрасывает локальную БД.
- Ограничения: нет code signing/автообновлений/MSI; миграция при каждом старте требует осторожности и резервной копии БД с ценными данными; Windows SDK build и SQL/UI smoke не проверены в этой среде.
- Проверка: 4 Go unit tests passed; Windows x64 cross compilation прошла. C# SDK/PG tests остаются обязательной финальной приёмкой.
- Связи: [TASK 24](../../Tasks/TASK_24_WINDOWS_RELEASE.md), [ONE_CLICK_README](../../ONE_CLICK_README.md), [API Program](../../RobloxTrendsWebApi/Program.cs), [launcher](../../tools/launcher/main.go).

<a id="adr-0014"></a>
### ADR-0014 — Основной WinForms-клиент и независимый локальный backend host

- Дата: 2026-10-19.
- Статус: принято направление native WinForms поверх REST API по явному запросу пользователя; подготовлено ТЗ, программная реализация не начата. UX/IPC/поставка подлежат конкретизации и проверкам в 34–39, не объявляются существующими возможностями.
- Контекст: после действующего browser discovery UI пользователь выбрал WinForms и поручил составить полный план по HTML-концепту. Существующий Go launcher открывает web, запускает ограниченные роли и завершает дочерние процессы при выходе; он не обеспечивает продолжение сбора после закрытия UI.
- Решение: отдельный клиентский исходный проект вне backend-репозитория; WinForms/MVP/HttpClient использует `/api/v1`, не подключается к БД/Redis/провайдерам и не рассчитывает серверные scores. Существующие PostgreSQL/история/contracts/workers сохраняются. Независимый local host управляет одним экземпляром процессов на data profile; UI attach/close не становится lifetime сборщиков. Размещение клиента, Contracts distribution, защита loopback/IPC и manifest фиксируются в 34/38 до кода.
- Основание: пользователь 2026-10-19: «нужно составить таску для полного перехода на WinForms, как это должно выглядеть, как будет работать и все остальное, что нужно для корректной работы приложения»; исходный дизайн §11 предусматривает WinForms. Это разрешение на документацию, не выполнение реализации/публикации.
- Альтернативы: продолжить полноценный browser-клиент 21 — заменено новым выбором пользователя; WebView2 с прежним HTML не даёт требуемых native экранов; объединить UI/API/worker в один процесс связывает закрытие/падение интерфейса со сбором и мешает Linux-переносу backend.
- Последствия: требуется новая оболочка, полноценные экраны, lifecycle/release и серверные gaps; смена UI сама не реализует мониторинг/Opportunity. Desktop parity/cutover можно принять по готовым contracts/security/discovery/lifecycle подпунктам до полного продукта, но завершение TASK 33 требует всех обязательных экранов/оснований. Новые 26–32 и прежние 18–20/23 не отменяются; накопление не ждёт полного UI.
- Совместимость и переход: TASK 21 помечен заменённым, прежний UI 25 и release 24 сохранены до 39. ADR-0013 сохраняется для существующего Go/browser bundle, а его будущая обязанность открывать web заменяется native entry point; принцип единственного backend source и binary release остаётся. API/DTO/schema меняются только совместимыми проверяемыми шагами; IDs/UTC/provenance/expiry/45d не сбрасываются, данные не копируются в отдельную клиентскую БД. Upgrade/migrations/backup/rollback проектируются в 38, удалённые auth/TLS и Linux deployment принимаются отдельно.
- Проверка: при подготовке прочитаны актуальные Tasks/API/contracts/launcher и документация; проверены ссылки, номера/состояния и `git diff --check`. WinForms/host не созданы, build/test/БД/live/внешнее развёртывание не выполнялись. Windows пользовательские evidence и все gates остаются открытыми.
- Связи: [TASK 33](../../Tasks/TASK_33_WINFORMS_MIGRATION.md), [roadmap](../../Tasks/ARCHIVE_ROADMAP_BEFORE_AUDIT_2026_10_20.md#winforms-migration), [TASK 21](../../Tasks/TASK_21_MONITORING_WEB_CLIENT.md), [TASK 24](../../Tasks/TASK_24_WINDOWS_RELEASE.md), [TASK 25](../../Tasks/TASK_25_DISCOVERY_CATALOG_UI.md), [TASK 22](../../Tasks/TASK_22_LINUX_MONITORING_PORTABILITY.md). ADR-0013 описывает фактическую текущую реализацию, это ADR задаёт её последующий переход.


### Task 58 implementation note — Developer Identity Gate (2026-10-20)

- Context: Roblox creator-games `data[].id` has not yet been validated on a live response as a UniverseId; creator numeric namespaces also differ.
- Decision: only publish `roblox_developer` origin candidates from independent metadata responses where game `id`, `creator.id` and `creator.type` exactly match the typed creator seed. Unknown owner, ambiguous IDs and missing metadata are discarded. Separation from network and DB writes is deliberate.
- Compatibility: no migrations, routes, task schedules, API changes or automatic collection. The verification pair is bounded, fail-closed and has stable origin keys. The existing queue remains unchanged.
- Acceptance: not yet verified by .NET, tests, Windows PowerShell, live Roblox or PostgreSQL; no automated worker registration.
- Documentation: [Task 58](../../Tasks/TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md), [Readme](../../TASK58_CREATOR_IDENTITY_GATE_README.md).


<a id="adr-0015"></a>
### ADR-0015 — Task 53: транзакционная бизнес-лента без timestamp/sequence gaps

- Дата: 2026-10-20.
- Статус: подготовлено в исходниках, не проверено PostgreSQL и конкурентным runtime.
- Контекст: логи jobs, текущий статус очереди и сохранённые измерения не дают истории всех переходов; одна сортировка по `OccurredAtUtc` или PostgreSQL `bigserial` может пропускать поздние коммиты.
- Решение: отдельные `monitoring_events` и `monitoring_event_clock` (одна строка) в PostgreSQL. INSERT/UPDATE triggers на `jobs`, INSERT на `game_observations`/`discovery_origins` пишут события внутри родительской транзакции. Перед присвоением event ID берётся строковый `FOR UPDATE` lock, удерживаемый до коммита; событие и инкремент clock rollback-совместимы. Poll/older cursors работают по commit-ordered ID и фиксированному верхнему пределу, привязаны к фильтрам, expire/retention разрывы требуют 410/resync.
- Альтернативы: выгружать логи небезопасно и непрозрачно, post-commit callback неатомарен, некоммитно-упорядоченный sequence ломает cursor semantics. Outbox/broker без потребности отложен.
- Последствия: высокая частота измерений может приводить к contention единственной строки clock и увеличению времени транзакций. Это сознательная MVP-компромиссная схема для локального профиля, требующая нагрузочного профилирования. Для remote и multi-profile обязательны Task 34/38 auth/изоляция и проверка пропускной способности, не подключать без этих проверок. Охват ленты начинается только после применения новой миграции, без ретроспективной реконструкции.
- Совместимость: additive migration `20261020230000_MonitoringEvents`, idempotent gated `deploy.sql`; cleanup включает новый `monitoring_events`, API доступен только в LocalDesktop. Срок хранения 45d, секретов/error payload нет.
- Проверка: статические source/ZIP проверки; C#/PG/HTTP не запускались по просьбе пользователя. [Task 53](../../Tasks/TASK_53_MONITORING_EVENT_FEED.md), [readme](../../TASK53_MONITORING_EVENT_FEED_README.md).


### 2026-10-20 — Task 56: доказуемый минимум operational incidents

Принято: отделить read-only local `alerts` от opt-in transactionally persisted `alerts_once`. Не выводить аварии `worker down`, `stale observations` и `provider quota outage` из отсутствия heartbeat/due schedule или одиночного 429. Первые правила — однозначно сохранённые `failed` jobs и истёкшие `running` leases; ни один не доказывает отказ процесса. Открытые инциденты имеют уникальный ключ на `(rule,jobId)`, собственный ID эпизода и 45d TTL от первого подтверждения; повтор не продлевает TTL, исчезновение источника не означает восстановление. Закрытие подтверждается исключительно состоянием того же job. Риск: первый ручной проход ретроспективно обнаруживает уже сохранённую ошибку; `OpenedAtUtc` означает только время первого обнаружения evaluator, не время исходного сбоя. Нет автоматических проверок; дальнейший Task 50 heartbeat / schedule evidence должен быть отдельной версионированной политикой.

### ADR — task 50: independent durable heartbeat v1 (2026-10-20, code-only)

> Retention-часть со скользящими 45d заменена [ADR-0019](#adr-0019). Историческое решение о process incarnation и различии cycle/work сохраняется.

Decision: separate process-incarnation heartbeat from job-lease renewal. A singleton state carrier tracks cycle success vs completed useful work; background reporter persists every 20s in a rolling 45d row. Reader uses 90s versioned freshness threshold and does **not** assert process death from missed pulses. No authoritative host ownership manifest => expected roles remain unknown; absence is never `missing`. Graceful stopped is evidence but process crash stays `stale`. Alternative rejected: infer liveness from jobs, Charts scheduling flags or API readiness; they fail in normal idle mode. Trade-offs: one database upsert per active role every 20 seconds, no true remote host inventory, no observation provenance, possible clock discrepancies. Migration and lifecycle impact require later PG/runtime acceptance; old alert rules unchanged.


### 2026-10-20 — Task 56: separate opt-in periodic incident evaluator inside scheduler host

- **Decision:** Register a dedicated `MonitoringAlertsPeriodicWorker` when the existing worker role is `scheduler` and the explicit configuration `Worker:Alerts:Enabled=true`. Default off; five-minute initial cadence, configurable 60–3600 seconds. Do not embed alert work in Scheduler job creation or enable new HTTP discovery. Keep the `alerts_once` role for manual/one-off diagnostics.
- **Rationale:** The existing launcher already starts a scheduler role, so opting in does not require an additional process. An independent hosted service continues evaluating when scheduler job creation is paused and cannot block the scheduler job loop. Existing PostgreSQL transaction advisory lock serializes cross-instance evaluations.
- **Trade-offs:** A DB failure is logged but not persisted as successful evaluation. API can show only the last committed timestamp; no trustworthy liveness of the periodic evaluator without new capability/role inventory. Multi-scheduler replicas may redundantly evaluate, but no duplicate open alerts. Old API status `last_known_manual_evaluation` generalized to `last_known_evaluation` to avoid false origin assertions. No new migrations, retries, Roblox traffic or external alerts. Functional acceptance is outstanding (.NET / PG / scheduler / lifecycle).
- **Related:** [Task 56](../../Tasks/TASK_56_MONITORING_ALERTS.md), [readme](../../TASK56_AUTOMATIC_ALERT_EVALUATOR_README.md).

### 2026-10-20 — Owned process attestation and collection-job SLA

Use opt-in .NET supervisor role (no Go launcher source in this tree) for authoritative *per-child* OS process ownership only while the owner heartbeat is fresh. Never infer missing from configuration alone; persist due obligation only in the same transaction as an actual Charts/Candidate job enqueue. Alert only for proven owned child exit or completed job lacking both required persisted metrics at explicit deadline. Trade-off: external Go launcher remains unintegrated, and unscheduled future slots are not covered. New migration + opt-in features. Not compiled or runtime-tested.

<a id="adr-0019"></a>
### ADR-0019 — Исправление фактов каталога, retention и persisted retry при аудите

- Дата: 2026-10-20. Статус: принято и локально проверено в рамках запрошенного аудита/упрощения; внешняя приёмка не подменяется.
- Контекст: непокрытые Catalog CcuNow source/quality/freshness/conflicts; rolling heartbeat/supervisor TTL вопреки ADR-0002; потеря Retry-After между adapter и job attempts; stale-snapshot fallback после concurrent owner stop.
- Решение: единый SQL eligibility query по существующей AnalysisTemporalPolicy без смены версии формул; фиксированный expiry строки на INSERT, UPDATE/stop его сохраняют, expired evidence скрывается, cleanup разрешает новый retained сегмент. Supervisor проверяет identity/stopped на актуальной locked tuple одним upsert; expired matching row сохраняет значения, не завершает children, heartbeat монотонный. Retention-часть прежней записи «independent durable heartbeat v1» со скользящими 45d заменена этим решением; сама process incarnation не меняется по истечению сегмента.
- Retry: optional UTC deadline в SourceBatch/Application error; worker берёт максимум backoff и оставшегося provider cooldown. Выше существующего однодневного queue budget — безопасный source_retry_after_exceeds_job_budget, без сокращения ожидания. Shared Roblox route cap и failure сохранения deferral не объявляются универсально исправленными, они внесены в roadmap quota gate.
- Альтернативы: произвольный last-row CCU, sliding TTL, убийство supervisor по истечению retained строки, CTE fallback по старому statement snapshot и короткий backoff при длинном provider deadline отклонены. Новый retry framework, generic scoring engine, изменение статистических порогов и удаление принятых слоёв не нужны.
- Совместимость: REST DTO/маршруты, SourceBatch positional constructor/deconstruct и прежний JobExecutionException constructor сохраняются. Миграции не менялись; прикладные БД не трогались. Исправление expiry не реконструирует неизвестный первый INSERT ранее продлённых строк в сторонней БД; deployment data remediation требует отдельной проверки.
- Проверки: red regression 33/57, затем 64/64 зелёных случаев; дополнительная observed-lock race воспроизведена до single-upsert fix. Итоговый полный suite **1058/1058**, client contract scenarios **14/14**, реальный process crash/reclaim/isolation smoke прошли; build 0 ошибок/предупреждений, cleanup failures нет. См. [отчёт](../../reports/2026-10-20-final-verification.md). Нет обещания live-приёмки Redis/Drive/provider или экспертной классификации.
- Связи: [Tasks 65–70](../../Tasks/TASK.md), [аудит](../../reports/2026-10-20-backend-audit.md), [roadmap](../../docs/ROADMAP.md), ADR-0002/0005.
