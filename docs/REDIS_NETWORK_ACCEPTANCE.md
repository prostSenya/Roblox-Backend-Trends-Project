# Redis: реальная локальная сетевая приёмка

2026-10-21. **PASS: один opt-in actual TCP + PostgreSQL scenario, 0 skipped**, 39 секунд. Обычный cache suite — **25 PASS**, сетевой case при отсутствии opt-in flag явно skipped. Production-код, пакеты приложения, пользовательская БД и общие службы не менялись. Родитель — [TASK86](../Tasks/TASK_86_LIVE_INTEGRATIONS_ACCEPTANCE.md).

## Что действительно выполнено

Проверка использует настоящий `AddTrendsSnapshotCache`/`RedisSnapshotCache`/`RedisSnapshotStore`, StackExchange.Redis 3.4.5, `PostgresSnapshotStore`, `PostgresSnapshotVisibilityReader` и общий singleton `SnapshotFallbackLimiter`. Возвращаемые результаты не заменяются FakeCache/FakeStore/FakeVisibility. Test SQL interceptor считает реальные payload/visibility SELECT и управляет их допуском для проверки конкурентности; каждый параллельный запрос имеет собственный DbContext/scope.

| Проверка | Результат |
| --- | --- |
| Cold miss → hit | Первый read: один тяжёлый PostgreSQL SELECT. Второй read вернул тот же persisted DTO/decimal/Explanation без дополнительного payload SELECT; expires-only SELECT выполнен для обоих чтений. |
| TTL по настоящему протоколу | Wire PTTL=29 949 ms, ≤30 000 ms. После 31,2 s реального ожидания ключ отсутствует; следующий read снова загружает PostgreSQL. |
| Retention авторитетного родителя | Parent TTL≈3 s ограничивает wire TTL. На точной границе expiry реальный PostgreSQL query filter исключает запись, хотя специально продлённый fixture Redis key ещё существует; application возвращает null и удаляет только этот ключ. |
| Повреждение и размер | Malformed JSON, неверный SnapshotId, expired envelope и payload>1MiB в exact fixture key дают miss; восстанавливаются точные PostgreSQL данные и bounded валидный envelope. |
| Ошибка авторитетной БД | Отдельный owned socket имитирует недоступный PostgreSQL только для одного клиента. Настоящая Npgsql ошибка проходит через EF `InvalidOperationException.InnerException`, кэш её не скрывает. Реальный cluster не останавливался. |
| Redis outage | Проверенный собственный Linux PID получил SIGTERM. Read вернул точные PG данные, наблюдённое время 4 ms; это одно измерение fixture, не SLA. |
| Ограничение fallback | 24 scoped reads при отключённом Redis завершились с правильными PG результатами; одновременно допущено максимум 8 тяжёлых SQL-чтений. Лёгкие authority probes намеренно не входят в этот limiter. |
| Recovery | Тот же production multiplexer переподключился к новому run ID собственного Redis; повторный miss→hit прошёл. |
| ACL и cleanup | Чужой key SET, FLUSHALL, CONFIG SET реально отвергнуты NOPERM. Удалены только два записанных UUID-ключа. Redis PID завершён, Linux listener отсутствует, Windows endpoint не отвечает протоколом Redis; disposable PG database удалена fixture. |

Exact cutoff использует контролируемый application clock и реальный SQL retention filter. Native Redis expiry проверен отдельным настоящим 31,2 s ожиданием, без перемотки server clock. Synthetic snapshots не объявляются реальной аналитической историей; jobs/providers/exports не создавались.

## Ресурсы, происхождение и изоляция

Existing WSL Ubuntu-24.04/Ubuntu 24.04.3 LTS, unprivileged UID1000. Старые глобальные apt lists указывали уже отсутствующий Ubuntu revision `.4`; свежие signed indexes загружены **только** в ignored `artifacts/verification/task86/redis/apt`, с отдельным APT_CONFIG без global config hooks. Глобальные apt sources/config/state не менялись, `apt install`, maintainer scripts, systemd и Docker не запускались.

Официальные Ubuntu noble/noble-updates/noble-security выбрали **5:7.0.15-1ubuntu0.24.04.5**, amd64. `redis-server`, `redis-tools`, `libatomic1`, `libjemalloc2`, `liblzf1` скачаны и извлечены только в owned artifacts. Все пять SHA256 совпали с signed APT metadata. Серверный multicall binary находится в redis-tools, поэтому этот пакет необходим; Redis packages не установлены в distro. `ldd`/`--version` PASS: Redis 7.0.15, jemalloc 5.3.0, 64 bit. SHA256 binary: `8716CD03CF5A0FCD99D0E95F9B04F7983FB134345D6E5802A7F4259AF3658B6D`.

Redis 7.0 core имеет BSD-3-Clause; copyright notices для его компонентов и дополнительных runtime-библиотек сохранены. Они не все имеют одну лицензию: например GCC/libatomic использует GPLv3 с GCC Runtime Library Exception; соответствующее первичное notice скопировано из существующего gcc-14-base, на который ссылается package doc symlink. Никакие эти binaries/libraries не включены в сборку приложения. Это версия локальной fixture, не выбор версии/лицензии production Redis 7.4/8. [Точный upstream7.0.15 COPYING](https://github.com/redis/redis/blob/7.0.15/COPYING), [официальный Ubuntu package](https://packages.ubuntu.com/noble/redis-server). Web package page может отставать от fresh signed APT revision; `.5` подтверждён retained indexes/hash manifest.

Successful run: `artifacts/verification/task86/redis/run-9b9f4ab78e674b1283bbd028202d264a`, loopback port 55183. Memory-only server: `save ""`, appendonly off, 32 MiB maxmemory/noeviction, отдельные config/ACL/PID/logs, no daemon/service; каждый запуск ограничен owned timeout 150 s. Перед SIGTERM проверяются exact executable, working directory, PID и Linux starttime, поэтому чужой процесс при PID reuse не завершается. WSL/общие службы не останавливались.

PostgreSQL target до создания fixture проверен по exact host 127.0.0.1/port 51467/user `trends_task76`/admin database`postgres` и настоящему data_directory из owned manifest76. Только новая random `trends_test_GUID` database получила schema23 и synthetic snapshot rows, затем удалена. Connection не берётся из User Secrets/legacy dev-state для этого opt-in gate. Пользовательские 1234/`roblox_trends_dev` не читались и не менялись этим run; их rollout остаётся user-deferred.

## Практический prerequisite ACL

Начального GET/SET/DEL оказалось недостаточно для pinned клиента. Реальная `RedisSnapshotCache.SetAsync` с TTL 30 s отправляет **SETEX**, с 1250 ms — **PSETEX**; `DeleteAsync` отправляет **UNLINK**. Это подтверждено direct production-seam NOPERM и затем actual server commandstats/успешными операциями. Best-effort cache write корректно переходил на PostgreSQL при недостаточном ACL; это была ошибка первоначальной fixture configuration, не потеря данных.

Fixture ACL начинается с `-@all`, default user off, разрешает только два exact snapshot UUID keys. Разрешены нужные GET/SET/SETEX/PSETEX/DEL/UNLINK/PTTL/EXISTS плюс ограниченные handshake/diagnostic AUTH/HELLO/PING/ECHO/INFO/CLIENT SETNAME+ID/CONFIG GET. CONFIG SET, FLUSH*, чужие ключи и ACL mutation не разрешены. Optional configuration channel/tie-breaker отключены только в connection options standalone fixture, чтобы не обращаться к общим keys/channels. Production multiplexer сохраняет `AllowAdmin=false`; fixture INFO diagnostics читаются bounded direct RESP отдельно. [Клиентская конфигурация/permissions](https://stackexchange.github.io/StackExchange.Redis/Configuration.html), [Redis ACL](https://redis.io/docs/latest/operate/oss_and_stack/management/security/acl/).

Windows WSL localhost relay может принять TCP socket даже после завершения Linux Redis. Поэтому socket connect сам по себе не доказывает доступность сервиса: финальная проверка одновременно подтверждает отсутствие Linux listener и отсутствие Redis reply со стороны Windows. Firewall/netsh/`.wslconfig`/bind0.0.0.0 не менялись. [Microsoft WSL networking](https://learn.microsoft.com/en-us/windows/wsl/networking).

## Команды, evidence и предыдущие ошибки

Source: [actual scenario](../tests/Roblox.Trends.Cache.Tests/RedisPostgresNetworkTests.cs), [owned process helper](../tests/Roblox.Trends.Cache.Tests/RedisNetworkProcess.cs), [SQL probe](../tests/Roblox.Trends.Cache.Tests/RedisNetworkSqlProbe.cs), [explicit opt-in attribute](../tests/Roblox.Trends.Cache.Tests/RedisNetworkFactAttribute.cs). Cache.Tests links existing PostgresFixture source; новых package dependencies/lock changes нет.

Последняя Release build: `artifacts/verification/task86/redis/cache-build9.log`, **0 warnings/errors**. Сетевой run выполнялся вне Windows sandbox, как ранее actual TLS/testhost fixtures, через user SDK 10.0.301/runtime 10.0.10; не выдаётся за Linux 87 runtime 10.0.13 deployment acceptance.

```powershell
$env:ROBLOX_TRENDS_REDIS_NETWORK_ACCEPTANCE = '1'
$env:ROBLOX_TRENDS_TEST_CONNECTION = 'Host=127.0.0.1;Port=51467;Database=postgres;Username=trends_task76;Timeout=5;CommandTimeout=30'
& "$env:USERPROFILE/.dotnet/dotnet.exe" test tests/Roblox.Trends.Cache.Tests/Roblox.Trends.Cache.Tests.csproj -c Release --no-build --no-restore --filter 'FullyQualifiedName~RedisPostgresNetworkTests' --logger 'trx;LogFileName=redis-network7.trx' --results-directory artifacts/verification/task86/redis
```

Это connection только к существующей owned trust/no-password fixture. Никакие настоящие Redis credentials в команде/TRX отсутствуют: synthetic password генерируется в памяти теста, ACL file содержит только hash. Для default normal suite убрать opt-in flag; оно не создаёт процессы/БД и даёт25 PASS + 1 явный skip. Последний normal run выполнен непосредственно через compiled DLL `dotnet vstest`, без повторного MSBuild/shared obj changes: `cache-final.trx/.log`,25 PASS + 1 skip.

- Successful actual evidence: `redis-network7.trx/.log`, **1 PASS, 0 FAIL, 0 skip**,≈39s; один test case содержит перечисленные assertions, их число не выдаётся за отдельные tests.
- Failed actual attempts 1–6 сохранены. 1: Windows relay cleanup assertion маскировал первичную ошибку; 2: INFO diagnostic через non-admin production multiplexer; 3–4: недостаточный SETEX ACL; 5: UNLINK ACL; 6: ожидался прямой NpgsqlException вместо фактического EF wrapper с Npgsql inner. Assertions были уточнены по наблюдению, fallback/retention/cohort/limiter условия не ослаблялись. В build 4 также сохранена исправленная test-only nullable compile ошибка.
- Package/source/version/hash evidence: `package-manifest.json`, `package-sha256.txt`, `*-apt-metadata.txt`, `apt/candidates.txt`, signed InRelease/indexes, `package-preparation.log`, `libatomic-gcc-runtime-copyright.txt`.
- Process evidence: successful run directory содержит два process manifests и stdout/stderr обоих owned Redis generations. Предыдущие run logs сохранены, их PID штатно завершались; пользовательские службы не затрагивались.
- Финальный `owned-process-cleanup.json`: все8 записанных generations проверены по PID/starttime/exe/cwd, owned Redis alive=false, Linux listeners на fixture ports=0. `PostgresFixture.DisposeAsync` успешно выполнил DROP своей random database в actual PASS; дополнительная read-only catalog проверка совпала с root-owned shutdown cluster51467 и не повторялась после connection refused. Root отдельно проверил identity и остановил owned clusters51467/55879, evidence `artifacts/verification/owned-postgres-stop.json`; пользовательский1234 не затронут.

## Что остаётся открытым

Доказан owned loopback Redis TCP protocol и PostgreSQL-backed cache application behavior. Не доказаны production Redis service/version/TLS/cloud account/replication/persistent storage, VPS firewall/limits/backup/rotation и 24/7 operation. Redis emit-нул обычное overcommit warning; системный sysctl не менялся, persistence/replication здесь выключены. Это не эксплуатационная рекомендация оставлять sysctl так на production. Drive/YouTube live account/quota/credential gates86 остаются открыты; эта проверка их не закрывает.
