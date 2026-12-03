# План ограниченной read-only приёмки на VPS

Дата: 2026-11-30. Это локальный план, не результат подключения. В ходе подготовки production не читался и не изменялся. TASK107 не выполняется.

## Проверенные механизмы доступа

- Исторический API origin: `https://168.113.171.225:8443`. TLS проверяется обычным trust store; сертификат не обходится. GET передаёт `X-Roblox-Trends-Contracts-Version: 1.1.0` и researcher bearer в памяти, без вывода заголовка.
- WinForms хранит researcher credential посредством DPAPI `CurrentUser`, каталог `%LOCALAPPDATA%/RobloxTrends/profiles`, файл `<entropy SHA256 hex>.dpapi`. Источники: соседний frontend `Desktop/Security/DpapiProfileCredentialStore.cs`, `Desktop/Configuration/BackendConnectionProfile.cs`, `Desktop/Bootstrap/ServiceRegistration.cs`. Entropy зависит от purpose (`ResearchAccess`) и точного normalized profile name + HTTPS authority. Для чтения нужен тот же Windows account/profile. Наличие ciphertext не доказывает валидность токена; в этой работе содержимое не читалось. Не перебирать расшифрованные токены и не писать plaintext во временный JSON/лог.
- На сервере historical researcher credential хранится в `/root/roblox-trends-access/researcher-1.json`. Existing GET-only helper `artifacts/verification/task104-delivery/live-check.py` читает его локально и выводит whitelisted поля. Helper использует loopback connection с проверкой public-IP certificate/Host. По умолчанию он берёт 44d jobs window: для дешёвой первичной проверки передать `--since` за последний час и конкретный `--universe-id`.
- Старый SSH helper `artifacts/verification/task104-delivery/remote-session.py` не является текущим доступом: он ссылается на временный `%TEMP%/codex-roblox-statistics-20261126/id_ed25519`. TASK104 receipts подтверждают отсутствие private/public copy и отклонение login с exit255. Не пытаться восстанавливать или автоматически добавлять ключ. Рабочий операторский SSH либо новый отдельно разрешённый доступ требуется установить отдельно.
- Deploy scripts содержат mutating actions и для диагностики не запускаются. `remote-session.py before/after` также выполняет upload remote helper; это внешняя запись, а не чистый GET. Его read-only логику можно использовать через уже разрешённую операторскую сессию, без `extract/preflight/apply`.

## Первый малый HTTP срез

Последовательно, один запрос одновременно, timeout 15–35s, не более 1 MiB ответа, без бесконечных retry:

1. `/health/ready`, `/api/v1/capabilities`, `/api/v1/me`: только status, profile scope, contracts version, identity-present.
2. `/api/v1/monitoring/runtime`: свежие heartbeat/role/source, expected-worker declarations, unknown отдельно. Это retained heartbeat evidence, не полный systemd/config dump.
3. `/api/v1/monitoring/jobs/summary?jobType=catalog_statistics&sourceId=roblox&fromUtc=<last-hour-UTC>`: queued/running/deferred/retry/failed/completed и oldest ready job age. Это created-in-window cohort; finished-in-window throughput в reader считается отдельно. Не называть queued/deferred только shared-quota: причины требуют error/event evidence.
4. `/api/v1/monitoring/events?kind=observation_saved&sourceId=roblox&limit=3`: несколько последних безопасных событий.
5. Для пяти выбранных Universe IDs — `/api/v1/roblox/growth/games/{id}/history?metric=ccu&limit=3` и аналогично Visits. Сверить observed UTC, unknown и реальный zero. Название игры сверять отдельным bounded catalog detail/search только при необходимости, без full catalogue export.

Не начинать с `/api/v1/monitoring/catalog/coverage`: `PostgresMonitoringDiagnosticsReader.ReadCoverageAsync` выполняет per-game `MAX` по retained observation history для global discovery cohort. Это read-only, но на VPS с прошлым I/O bottleneck не гарантированно дёшево. Freshness page тоже использует per-selected-game MAX; ограничить sample limit и не обходить весь корпус без плана.

HTTP без нового diagnostic tool не даёт median/p95 за 14d, полные snapshot reasons и точную global quality. Sample/readiness PASS не означает принятия TASK105 целиком.

## SQL при отдельно установленном read-only доступе

Предпочтителен короткий локальный SQL через existing owned PostgreSQL container, без извлечения connection string/password. Existing `DockerDatabase.sql` в `scripts/Apply-VpsStatisticsSchedulingUpdate.py` показывает паттерн `docker exec -i --user postgres … psql -X -q -v ON_ERROR_STOP=1 …`, транзакцию `BEGIN READ ONLY`, `statement_timeout=10s`, `lock_timeout=1s`, `ROLLBACK`. Сам installer не запускать и не импортировать его mutating main. Историческая topology loopback55432/DB `trends` должна быть подтверждена разрешённым preflight, а не принята по документации.

Одна read-only транзакция для каждого небольшого набора, общая deadline ≤30s, `application_name` диагностический, plain EXPLAIN без ANALYZE на production. Если запрос отменён — записать timeout/unknown, не увеличивать budget и не запускать сразу более широкий scan.

### Дешёвые системные оценки

Снять `pg_stat_user_tables` только для нужных relation names: `n_live_tup/n_dead_tup`, `last_autovacuum/last_autoanalyze`; `pg_table_size` и `pg_indexes_size`; `pg_indexes` для observation/latest-snapshot индексов. Это оценки table cardinality и счётчики PostgreSQL, не exact retained row count и не доказательство application cleanup.

Оценить глубину истории сначала indexed min/max отдельно для 5 Universe IDs + метрика, с теми же source-comparable predicates и expiry. Глобальные `MIN/MAX`/COUNT raw history не требуются. Growth-rate storage — разница двух timestamped системных snapshots, а не вывод из одного n_live_tup; vacuum/stats reset могут делать разницу непригодной. Никакого `ANALYZE`, `VACUUM`, cleanup trigger, migration или индекса ради измерения.

### Прикладные таблицы и точные scopes

| Таблица/компонент | Что можно безопасно посчитать после plain-plan gate |
| --- | --- |
| `discovery_candidates`, `discovery_origins` | Retained catalog size и distinct Universe IDs по `source_id`; origins overlap отдельно. Candidates/origins имеют собственный expiry; joins не должны терять один тип фактов из-за expiry другого. |
| `universe_candidate_eligibility` view | Существующий eligibility/campaign scope; не менять и не восстанавливать собственными новыми правилами. Для quality denominator указать, это весь retained каталог или eligible monitoring cohort. |
| `candidate_monitor_snapshots` | Latest retained per Universe (`universe_id,persisted_at_utc DESC,id DESC` индекс `ix_candidate_monitor_latest`), mode active/reserve/probe/charts, age, policy version, stored status/reason, next_due. Full historical COUNT snapshots не нужен. Missing/stale/version mismatch/freshness failures считать отдельно. |
| `game_observations` | Для bounded IDs и ≤14d: CCU/Visits separately, real zero, duplicate/conflict, интервалы и gaps. Индекс по `(universe_id,metric_key,observed_at_utc,id)` уже есть; проверить фактический DDL/plan. Source/unit/global/quality/instant-window/nonnegative integer/persisted-asof/expiry predicates совпадают с Growth reader. |
| `games` | Retained metadata/creator ID/type coverage, metadata age; имена/описания в отчёт только если нужны для сверки пяти игр. Создание Roblox игры не равно persisted retention start. |
| `classifications` | `target_kind='game'`, labels mechanic/theme, `status='accepted' AND evidence_current`, retained rows и retained-game target scope. Это current evidence, не historic membership as-of. Из JSON evidence/review notes не выводить произвольный payload. |
| `jobs` | Type/source/status/error_code за bounded 1h/24h; oldest due только queued+available≤now, running lease state отдельно. Completed/deferred/failed denominator раскрыть; SQL `status` и API `phase` различаются. |
| `monitoring_worker_heartbeats`, `monitoring_supervisor_children` | Retained role/source heartbeat ages и owner evidence; credentials/config не читать. |
| `monitoring_observation_deadlines` | Реальные due/measurement link states, не путать scheduler next_due с delivery deadline. |

Для global fresh/current/stale fractions сначала взять bounded catalog ID list (например pages200 с общим cap5000), затем chunk200 с indexed per-ID latest observation/snapshot seeks. Зафиксировать один `asOfUtc`, denominator, retained-only limitation и timestamp каждого batch; длительная серия транзакций не immutable snapshot. Не вычислять полную median/p95 raw history всех игр ради первой приёмки. Если нужна точная единая global snapshot/выгрузка — отдельный short repeatable-read batch с total row/cost cap или более поздний TASK109 read model.

### Exact catalog qualification predicate

Сохранить семантику `PostgresDiscoveryCatalogBrowser`: latest nonexpired snapshot; persisted age≤8h; matching `GameQualificationPolicy.Version`; freshness EXISTS Roblox/game, metric CCU/Visits, observed quality, live expiry, observed timestamp от fresh cutoff до as-of. Последний predicate слабее строгой comparable history (без unit/scope/instant-window/integer/persisted-asof). Поэтому считать две независимые колонки catalog-visible reason и strict-history quality. Старый snapshot не объявлять fresh из-за нового CCU.

## Минимальное evidence и завершение

Сохранить UTC время, разрешённый transport, SQL/HTTP query scope, counts/pages/bytes, duration, timeout/exit code, поле unknown для недоступного. Секретные заголовки, connection strings, private configuration, bearer и raw psql error details подавлять. Экспорт сырых observations ограничен пятью IDs/14d и current retention; отсутствующую неделю не интерполировать.

Этот план проверен только чтением исходников/runbooks. Наличие действующего DPAPI token, сегодняшняя reachability/TLS/auth, роли VPS и результаты запросов не проверялись. Отдельное разрешение на production read-only не означает разрешение на deployment, quota/retention/config/schema/eligibility changes.
