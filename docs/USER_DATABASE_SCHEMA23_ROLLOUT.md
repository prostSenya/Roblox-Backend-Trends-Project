# Пользовательская БД: согласование обновления схемы 19 → 23

2026-10-21. **Пользователь решил: «Пока оставить пользовательскую БД без изменений».** Backup, rehearsal из пользовательских данных, DDL, остановка её процессов и переключение приложения не выполняются. Подготовка scripts и read-only проверки завершены; описанный ниже план сохранён для будущего явного разрешения. Предложенный срок backup до 7 суток не принят. Общий gate — [TASK76](../Tasks/TASK_76_LOCAL_BACKEND_VERIFICATION.md).

## Проверенная цель

User Secrets из API project `UserSecretsId` прочитаны только в память. Пароль/connection string не сохранялись в отчёт или аргументы команд. Проверка проводилась с `default_transaction_read_only=on` и ограничением запроса 10 секунд; данные игр и содержимое snapshots не читались.

| Параметр | Наблюдение |
| --- | --- |
| Время проверки UTC | 2026-10-21T13:22:34.2597Z |
| Сервер | loopback, PostgreSQL 18.4, порт 1234 |
| БД / роль | `roblox_trends_dev` / `trends_dev` |
| История EF | 19 миграций, последняя `20261021010000_SupervisorAndObservationDeadlines` |
| Размер БД | 12 990 143 байта, примерно 12,39 MiB |
| `games` | 33 строки; всего 114 688 B, таблица 65 536 B, индексы 49 152 B |
| `analysis_snapshots` | 0 строк; всего 24 576 B, таблица 8192 B, индексы 16 384 B |

Локальное evidence: ignored `artifacts/schema-rollout/user-target-readonly-20261021.json`. Повторные проверки новых скриптов подтвердили точную цель и manifest 19/23: `start-local-validate-only.json` и `apply-local-whatif.log` в той же ignored папке. Размер и количество строк — наблюдение, а не обещание состояния после последующих пользовательских записей. Перед backup потребуется свежий baseline.

## Четыре изменения

Единственный применяемый файл — [deploy.sql](../src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql). SHA256 на момент предложения:

```text
B758636647659BA157077EF8908A85FCB60E15A6E58248B8EE41821FB8ED680A
```

| Порядок | Миграция | Реальное изменение |
| --- | --- | --- |
| 20 | `20261021120000_ReportListIndex` | Неуникальный индекс `ix_analysis_snapshots_created_at_utc_snapshot_id` по `(created_at_utc,snapshot_id)` для списка отчётов. |
| 21 | `20261021130000_ControlPlaneRetentionScope` | Только комментарии к `scheduler_control` и `monitoring_event_clock`: два технических singleton вне TTL. Значения, revision и allocation counter не сбрасываются. |
| 22 | `20261021140000_MetadataClassificationCompleteness` | 10 nullable полей `games` и 6 nullable полей `external_entities`, два CHECK для согласованности официальных metadata. Старые metadata не выдумываются, сроки хранения не продлеваются. |
| 23 | `20261021150000_DashboardKpiCaptures` | Новая пустая `dashboard_captures`, PK `(policy_version,day_utc)`, индексы day/expiry; ограничения UTC-дня, JSON ≤ 32 KiB и retention≤1080 часов. Старые дни не восстанавливаются задним числом. |

SQL содержит EF idempotent guards и отдельные транзакции миграций. Не добавлять `psql --single-transaction` вокруг файла с собственными `START TRANSACTION`/`COMMIT`. При ошибке уже зафиксированная предыдущая миграция может остаться применённой: остановиться, перечитать историю и устранить причину; не выполнять автоматический `Down`.

Обычный `CREATE INDEX` может кратковременно блокировать записи. Добавление CHECK может проверять существующие строки `games`/`external_entities`; число external entities здесь не измерялось. На маленькой БД время всё равно зависит от конкурирующих транзакций и locks. Для применения задаются `lock_timeout=10s`, `statement_timeout=120s`; при превышении требуется разбор ошибки, а не перезапуск PostgreSQL. [PostgreSQL 18: CREATE INDEX](https://www.postgresql.org/docs/18/sql-createindex.html).

## Исправленные точки входа и проверка без изменений

[Local-PostgresConfiguration.ps1](../scripts/Local-PostgresConfiguration.ps1) разрешает connection из `ConnectionStrings__Trends`, затем существующего project User Secrets, затем legacy `dev-state.json`. Пароль с quoted `;` разбирается стандартным connection-string parser. В вывод попадают только безопасные идентификаторы. Скрипт требует loopback, проверяет фактические database/user/port/server address и exact prefix истории миграций. Неизвестная или более новая история останавливает выполнение.

[Start-Local.ps1](../scripts/Start-Local.ps1) по умолчанию использует Release и явно задаёт `LocalDesktop=true`, `RemoteAccess:AuthEnabled=false`, API bind `http://127.0.0.1:5167`. Схема проверяется до запуска dotnet. `-ValidateOnly` не запускает API/worker, возвращает `SchemaReady=false` для текущих 19/23; обычный запуск при незавершённых миграциях прекращается. Временные environment значения восстанавливаются после выхода процесса.

[Apply-LocalMigrations.ps1](../scripts/Apply-LocalMigrations.ps1) требует явные database/port/user и поддерживает `-WhatIf`. Настоящее применение дополнительно требует reviewed SQL SHA256 и существующий custom-format архив внутри ignored `artifacts/schema-rollout`; magic/header/hash проверяются, но они **не доказывают** полноту восстановления. Проверка восстановлением ниже обязательна до согласованного применения. Секрет передаётся psql только через окружение дочернего процесса, пароль не попадает в command line. При ошибке подробности сервера не отражаются в пользовательский вывод.

Эти команды уже выполнены, они только читают БД:

```powershell
./scripts/Start-Local.ps1 -ValidateOnly
./scripts/Apply-LocalMigrations.ps1 -ExpectedDatabase roblox_trends_dev -ExpectedPort 1234 -ExpectedUsername trends_dev -ExpectedSqlSha256 B758636647659BA157077EF8908A85FCB60E15A6E58248B8EE41821FB8ED680A -WhatIf
```

Дополнительно PASS: PowerShell AST трёх scripts, synthetic quoted-password/User ID alias и отказ для nonlocal host. Полные backend suites текущей схемы ранее PASS 883 main + 299 serial PostgreSQL; отдельный owned disposable cluster не заменяет проверку пользовательской БД после rollout.

## План после согласия

1. Сверить exact target, deploy.sql SHA256 и текущую историю. Определить только принадлежащие этому приложению API/workers и закрыть клиентские записи на время окна. Сохранить текущие настройки и перечень остановленных ролей. Сам PostgreSQL не перезапускать. Не останавливать процессы по одному имени `dotnet`.
2. Создать в ignored `artifacts/schema-rollout/<UTC>/` custom-format backup посредством PostgreSQL 18 `pg_dump`. Каталог содержит пользовательские данные: не публиковать, не добавлять в Git, сохранить доступ только текущего пользователя и необходимые локальные ACL. Пароль загрузить из существующего config в память, установить только в окружение дочернего процесса. Записать безопасные identity/UTC/counts, SHA256 и размер архива, exit code. Архив не удалять автоматически после успешного запуска.
3. Проверить `pg_restore --list` и затем **фактически восстановить** архив в новую disposable БД на owned cluster 51467 с ролью `trends_task76`, через `--exit-on-error --no-owner --no-privileges`. Имя новой БД создать отдельно, с явной проверкой51467/owned role; не использовать 1234, `roblox_trends_dev`, `--clean` или `--create` с исходным именем. Сравнить schema 19 и counts восстановленной копии с baseline. Дамп сохраняет owner/ACL metadata, но при тестовом восстановлении права исходного сервера не воспроизводятся. Single-database dump не включает cluster roles/tablespaces; не называть его полной резервной копией кластера. [pg_dump 18](https://www.postgresql.org/docs/18/app-pgdump.html), [pg_restore 18](https://www.postgresql.org/docs/18/app-pgrestore.html).
4. На восстановленной disposable копии применить reviewed deploy.sql, проверить manifest 23 и данные. Повторно выполнить тот же SQL: history/counts/technical revision/counter и parent retention timestamps должны остаться неизменными; nullable новые поля без собранных metadata остаются NULL, `dashboard_captures` пуста. Проверить индекс, два комментария, CHECK и индексы новой таблицы. Это rehearsal на актуальных данных, дополнительный к уже выполненным общим PG tests.
5. Перед пользовательским применением ещё раз сверить target, неизменный SQL и отсутствие записей после backup. Применить четыре forward migrations через Apply script с exact параметрами и существующим архивом. После применения сверить полный manifest 23, исходные counts/TTL/technical counters, nullable metadata, индекс и новую пустую daily-таблицу. Не считать один SQL exit0 достаточным для готовности приложения.
6. Запустить только новый локальный API с явным LocalDesktop profile. Проверить `/health/live`, `/health/ready` и capabilities/contract 1.1.0, read-only список игр/отчётов/history, доступ к существующим записям; при 0 snapshots пустой список ожидаем. Запустить проверенную сборку WinForms против этого API и подтвердить чтение пользовательского каталога без создания jobs. Пакет и бинарные hashes взять из актуального release handoff, старый owned API/schema 21 к этой приёмке не относится.
7. После read-only smoke восстановить только отдельно согласованные прежние роли. Не включать автоматически providers, Drive, Redis, periodic discovery, exports или новые jobs. Daily capture `Worker:DashboardHistory:Enabled` остаётся opt-in false; его включение — отдельный шаг без backfill. Сохранить backup/evidence и выбранный срок хранения копии; удалить только после отдельного решения владельца данных.

Планируемая форма backup-команды, **ещё не выполнялась**; фактический путь выбирается внутри защищённой ignored папки. Credentials не являются аргументами:

```powershell
& 'C:/Program Files/PostgreSQL/18/bin/pg_dump.exe' -h 127.0.0.1 -p 1234 -U trends_dev -d roblox_trends_dev -Fc --no-password --lock-wait-timeout=10s -f $trendsBackupPath
```

PGPASSWORD/PGOPTIONS для backup должны задаваться дочернему `ProcessStartInfo.Environment` и удаляться после завершения, как у существующего psql helper; здесь команда показывает только reviewed executable/options, а не готовый скрипт управления секретом. `pg_restore --list` читает архив; только пробное восстановление подтверждает, что данные действительно восстанавливаются.

После rehearsal и разрешения применения команда имеет вид:

```powershell
./scripts/Apply-LocalMigrations.ps1 -ExpectedDatabase roblox_trends_dev -ExpectedPort 1234 -ExpectedUsername trends_dev -ExpectedSqlSha256 B758636647659BA157077EF8908A85FCB60E15A6E58248B8EE41821FB8ED680A -BackupPath $trendsBackupPath
```

## Ошибка и восстановление

Если backup/restore/rehearsal не прошёл — пользовательскую схему не менять. Если ошибка возникла при применении — держать новые writers выключенными, перечитать фактический manifest и устранить причину перед продолжением тем же idempotent SQL. Down 22/23 удаляет новые колонки/таблицу и потому не является автоматическим rollback.

Если потребуется возврат исходных данных, восстановить backup сначала в **новую** БД, сверить integrity/counts и спланировать переключение connection. Перезапись/удаление пользовательской БД, `pg_restore --clean` на 1234 и потеря записей после backup требуют отдельного конкретного согласования. Текущий план их не разрешает. Изменившийся SQL/hash, неизвестная история или другие database/user/port также требуют нового review.

## Конкретная точка согласования

Предлагаемый срок именно этой локальной rollback-копии — не более 7 суток от создания, с точным `RetainUntilUtc` в ignored manifest и удалением оператором не позднее этого времени. Это отдельное явное решение для копии пользовательских данных: online TTL 45 дней не доказывает удаление содержимого архива. ACL ограничивается текущим пользователем и необходимыми системными principals; шифрование этого локального архива пока не заявлено. Rehearsal-копия на owned cluster удаляется после подтверждённой приёмки. До решения backup не создаётся; неизвестная lifecycle policy не превращается в бессрочное хранение.

Предлагаемая формулировка пользователю: «Разрешаете на локальной PostgreSQL 1234/`roblox_trends_dev` под `trends_dev` кратко остановить только процессы этого приложения, сохранить проверенную резервную копию в ignored `artifacts/schema-rollout`, восстановить её в отдельную тестовую БД, затем применить четыре описанные миграции 19→23 и запустить новый API/WinForms для проверки чтения? PostgreSQL не перезапускается; внешние сборщики и новые фоновые задачи не включаются». До ответа выполняются только уже разрешённые локальные правки и read-only проверки.
