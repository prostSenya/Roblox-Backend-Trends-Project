# Локальная приёмка native Linux worker — TASK 87/88

2026-10-21. **PASS в описанном scope.** Проверен существующий self-contained Linux x64 analysis worker с runtime 10.0.13: реальная PostgreSQL, сигналы остановки и восстановление после естественного истечения lease. VPS/systemd deployment и эксплуатационная приёмка остаются открытыми.

## Воспроизведение и границы

Из корня backend:

```powershell
pwsh -NoProfile -File scripts/Test-LinuxWorkerAcceptance.ps1 -Distribution Ubuntu-24.04
```

[PowerShell entrypoint](../scripts/Test-LinuxWorkerAcceptance.ps1) и [Linux coordinator](../scripts/verification/linux_worker_acceptance.py) используют уже установленные PostgreSQL 18 tools, Python в WSL и [проверенный Linux release](LINUX_RELEASE_VERIFICATION.md). Пакеты, службы, firewall и глобальные настройки WSL не устанавливаются и не меняются. `-ConnectProbeOnly` выполняет отдельную диагностику подключения, без worker/jobs/reclaim.

Каждый запуск создаёт новый random run ID, PG data directory, роль, БД и свободный высокий порт. Сначала проверяются release hashes, ownership marker, SQL data directory/database/user/schema 23. Windows PostgreSQL 18.4 слушает только loopback и существующий WSL virtual adapter; hba разрешает SCRAM только одному guest `/32`, прочие адреса отклоняются. Пользовательская БД 1234 и прежние fixtures не используются.

Данные синтетические: две игры, observations за 15 дней, два analysis jobs. Все scheduler/provider/collection/capture opt-ins отключены; API keys/Drive token пустые. Запускается только роль `analysis`, продуктовый код/Contracts/configuration defaults не меняются. Случайный fixture password передаётся через stdin и временный private config; он не входит в report/argv. Временный config удалён; PG data и санитизированные logs сохранены как evidence.

## Фактическое доказательство

[Acceptance manifest](../artifacts/verification/task87/worker-native/acceptance-manifest.json), [result](../artifacts/verification/task87/worker-native/1071bbdb40a943f09e5253ff0e2751d4/result.json), [cleanup](../artifacts/verification/task87/worker-native/1071bbdb40a943f09e5253ff0e2751d4/cleanup.json), [stdout](../artifacts/verification/task87/worker-native/1071bbdb40a943f09e5253ff0e2751d4/linux-run.stdout.log). Exact apphost SHA256 `82ffdb1e49ff08b704eb9e60f9711e74b5af67cb48241814343df5f9948b434a` совпадает с текущим Linux runtime13 release. [Финальный аудит](../artifacts/verification/task87/worker-native/final-cleanup-audit.json) проверяет все пять собственных кластеров; script hashes и static checks сохранены в manifest. После исправления вычисления WSL path выполнен только path/AST check, длинный lifecycle без новых runtime изменений не повторялся.

| Сценарий | Наблюдаемый результат |
| --- | --- |
| Native processing и SIGINT | Linux PID 554, start ticks 8853: настоящий heartbeat, job `da56a168-b922-43c5-ae53-7ed2eb0950c4` completed с attempt 1, один snapshot и две rows. SIGINT → exit 0 и persisted stopped heartbeat. Это соответствует KillSignal принятого unit template. |
| Аварийная остановка во время работы | PID 642, start ticks 11072: job `8a827d8d-7859-4bf6-8eab-70f874c15ae7` claimed attempt 1; Npgsql действительно ждёт fixture-owned exclusive lock таблицы games. SIGKILL → exit -9. Running lease/token/expiry не переписаны, incomplete snapshot отсутствует. |
| Restart, естественный expiry, SIGTERM | Новый PID 669, start ticks 11264: до expiry сохраняются прежние token/attempt 1. Lease истёк в **16:02:33.985710 UTC**, completed attempt 2 в **16:02:34.753035 UTC** — на 767.325 ms позже. Ровно один snapshot с тем же job/result ID и две rows. SIGTERM → exit 0 и persisted stopped heartbeat. |

Часы, lease timestamps и очередь не подгонялись. Итог: два jobs, два snapshots, четыре rows, ноль unrelated/provider jobs. Для всех трёх процессов проверены PID/start time/executable и terminal exit; остановка выполнялась только по собственной identity. [Root timing audit](../artifacts/verification/task87/worker-native/root-timing-audit.json) независимо сопоставляет исходные UTC offsets. [Root cleanup audit](../artifacts/verification/task87/worker-native/root-cleanup-audit.json) подтверждает отсутствие listeners всех собственных fixture ports; PG 64560 остановлен, private config удалён, user DB не менялась.

## Диагностические попытки и конфигурация fixture

Первая попытка [fda8d5a8](../artifacts/verification/task87/worker-native/fda8d5a8e49344a7abe405f12e2c28b4/) остановлена после известного Windows pg_ctl detached-wait поведения: launcher заменён на bounded wait только starter process. Вторая [e6737890](../artifacts/verification/task87/worker-native/e6737890ea9240488be17a8f1c800d97/result.json) не дошла до heartbeat из-за Npgsql connect timeout. Эти попытки не объявляются PASS.

[Первый protocol probe](../artifacts/verification/task87/worker-native/11296f3726c7406f98547443b8e3a147/result.json) и [контрольная пара](../artifacts/verification/task87/worker-native/ce3e1db474ff4ad09c5baa38e871a244/result.json) отделили DNS/socket от реальной PostgreSQL-аутентификации. На одном target:

- GSS `Prefer`, Timeout 4s: timeout примерно через 10.1s.
- GSS `Prefer`, Timeout 15s: настоящий SCRAM/SQL identity success примерно через 10.08s.
- GSS `Disable`, Timeout 4s: тот же SCRAM/SQL identity success за 41.6ms.

Поэтому только SCRAM-only fixture явно использует `GSS Encryption Mode=Disable` и `SSL Mode=Disable` в собственной виртуальной сети. Это наблюдаемое влияние GSS negotiation; firewall не был доказан причиной и не менялся. Product TLS/auth defaults не изменены. Успешное открытие TCP само по себе не считалось успешным Npgsql/PG protocol.

## Открытые условия

Проверена Linux worker process boundary с **Windows PG server через WSL**, а не Linux PostgreSQL service на VPS. Не проверены deployed systemd sandbox/restart policy, server firewall/TLS/users, Linux PG backup/restore, capacity, другие worker roles под аварийной нагрузкой, provider quotas и реальная накопленная история. Synthetic snapshots не закрывают representative corpus/calibration. Эти условия остаются в [87](../Tasks/TASK_87_SERVER_PROFILE_READINESS.md), [88](../Tasks/TASK_88_BACKEND_PRODUCT_ACCEPTANCE.md), [78](../Tasks/TASK_78_ANALYTICS_POLICY.md) и [79](../Tasks/TASK_79_METADATA_CLASSIFICATION_COMPLETENESS.md).
