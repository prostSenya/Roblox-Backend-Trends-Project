# Ограничение CPU backend на VPS

Дата: 2026-10-30. Профиль: Ubuntu 24.04, systemd/cgroup v2, ровно 2 vCPU, owned PostgreSQL container `roblox-trends-postgres`.

## Что ограничивается

Guardrail задаёт два независимых жёстких потолка:

- общий `roblox-trends.slice` для API и всех worker instances — `CPUQuota=60%`, то есть 0,60 одного CPU суммарно, а не на каждый процесс;
- PostgreSQL container — `--cpus 0.20`, то есть 0,20 CPU.

На принятом профиле 2 vCPU backend может получить не более 0,80 CPU, или 40% общей вычислительной мощности хоста. Около 10 процентных пунктов до границы 50% оставлены Docker daemon, SSH и ОС. Это ограничение CPU, а не RAM, I/O wait, сети или Linux load average.

Цена защиты — возможный рост latency и очереди jobs. После применения проверять catalog/API latency, число queued/running jobs, lease expiry, PostgreSQL readiness и journal ошибок. Guardrail не доказывает причину исходного пика.

## Подготовка и применение

С Windows из корня репозитория сначала выполнить локальную проверку без подключения:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Deploy-VpsResourceGuardrail.ps1 -CheckOnly
```

Для применения оператор запускает:

```text
Deploy-ResourceGuardrail.cmd
```

Launcher проверяет offline fixtures и SHA256, передаёт только updater по SCP, затем на VPS проверяет exact hash. Updater требует root, ровно 2 online CPU, cgroup v2 CPU controller, owned installation state и совпадающий ownership label PostgreSQL. Он ставит slice/drop-ins атомарно, применяет live Docker ceiling, перезапускает только ранее активные API/worker и проверяет effective cgroup. При ошибке выполняется rollback к сохранённым `NanoCpus`, файлам и active set.

Нормальный итог:

```text
PASS: application <= 0.60 CPU, PostgreSQL <= 0.20 CPU; backend ceiling is 0.80 CPU (40% of 2 vCPU).
PASS: VPS guardrail applied and external API liveness is healthy.
```

## Повторная проверка и rollback

На VPS updater сохраняется под `/root/roblox-resource-guardrail-<hash>.py`. Проверка идемпотентна:

```bash
sudo python3 /root/roblox-resource-guardrail-<hash>.py verify
```

Состояние rollback хранится root-only в `/var/lib/roblox-trends-setup/resource-guardrail.json`. Откат выполняется только осознанно:

```bash
sudo python3 /root/roblox-resource-guardrail-<hash>.py rollback
```

После rollback прежний PostgreSQL `NanoCpus` восстанавливается, созданные updater файлы удаляются, daemon перечитывается, ранее активные сервисы перезапускаются вне slice. Если файлы существовали до updater и точно совпадали, он их не удаляет.

## Fresh install

Новые полные Linux packages включают `roblox-trends.slice`, `Slice=roblox-trends.slice` в API/worker units и `docker create --cpus 0.20`. Installer fail-closed проверяет `NanoCpus=200000000`; drift не принимается как здоровая owned installation. Это не обновляет ранее установленный VPS — для него нужен live-updater выше.
