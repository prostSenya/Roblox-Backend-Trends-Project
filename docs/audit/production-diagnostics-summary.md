# TASK 115 — Production Diagnostics

## Состояние

Два новых среза VPS не получены. Последний временный доступ TASK 113 отозван, новая рабочая read-only сессия или ключ в рабочем окружении не предоставлены. Исторические срезы за 30 ноября — 2 декабря пригодны для сравнения каталога, оценок PostgreSQL и отдельных состояний очереди на момент выгрузки. Свободное место, inode, WAL, effective cgroup, активный release, флаги, скорость cleanup и текущая причина остановки qualification остаются открытыми. [Метрики](production-diagnostics-metrics.json)

- Q-07 воспроизведён локально. Истечение Search-плана убирает игру с единственным origin из видимого каталога и eligibility. Все 3 теста PostgreSQL прошли. [Discovery](discovery-pipeline-status.md)
- Статусы retained queued нельзя суммировать как активный backlog. Scope исторического среза исключает completed и не позволяет вычислить скорость переходов. [Очередь](queue-throughput-analysis.md)
- Последняя запись для discovery cohort сделана 28 ноября в 18:32:31 UTC, одновременно для Active и Charts. Для установления причины проверить ревизии controls и стадии scheduler вокруг этого timestamp. [Qualification](qualification-root-cause.md)
- Исторический рост в значительной части приходится на `game_observations`. Остальные отношения, WAL и фактическую скорость очистки надо измерить одновременно. [Хранение](storage-growth-analysis.md)
- 30 и 120 минут при carry 15 минут дают идеальные потолки 50% и 12,5%, ниже порога 85%. Runtime-policy требует отдельной проверки. [TASK 122](../../Tasks/TASK_122_ADAPTIVE_MONITORING.md)
- [Уточнённая последовательность задач](updated-remediation-roadmap.md)

Локально проверены 22 SQL probes на мигрированной PostgreSQL, формат двух замоканных срезов и исключение сырого текста ошибки из JSON. Полный сбор на Linux VPS остаётся эксплуатационным этапом.

## Как снять два новых среза

Запустить на согласованном Linux VPS с существующей авторизованной учётной записью оператора. Профиль сборщика соответствует текущим unit names, release symlink и PostgreSQL container проекта. Для доступа к Docker, системным журналам и `/proc` workers нужны уже действующие права оператора. Чтения PostgreSQL идут в отдельных `READ ONLY` transactions, с statement timeout 2 с, lock timeout 500 мс и последовательным выполнением. Скрипт отправляется через stdin, JSON сохраняется на машине оператора. SSH должен проверять существующую запись known_hosts.

```sh
ssh -o BatchMode=yes -o StrictHostKeyChecking=yes -o ServerAliveInterval=20 \
  <operator>@<vps> 'python3 -B - --interval-seconds 600 --journal-minutes 15' \
  < scripts/Collect-ProductionDiagnostics.py > production-diagnostics-live.json
```

В PowerShell, где перенаправление stdin оператором `<` недоступно:

```powershell
Get-Content -Raw -Encoding UTF8 scripts/Collect-ProductionDiagnostics.py |
  ssh -o BatchMode=yes -o StrictHostKeyChecking=yes -o ServerAliveInterval=20 "<operator>@<vps>" "python3 -B - --interval-seconds 600 --journal-minutes 15" |
  Set-Content -Encoding utf8 production-diagnostics-live.json
```

Сопоставить предел свободного места и inode, PID и timestamp старта, значения cgroup, release hashes и миграции. Сверить хеши DLL с архивом или manifest соответствующего исторического release, затем сопоставить release с commit и локальными дельтами. Значения allowlist конфигурации восстановлены из файлов, окружения и аргументов процесса; значения по умолчанию помечены текущим checkout. Файл мог измениться после запуска, поэтому совпадение PID и конфигурации само по себе не подтверждает текущий state объектов DI.

Сравнивать counters только при одинаковых OID, отсутствии reset/restart и монотонности значений. Дельту делить на фактическое время между срезами. Отдельно проверять полноту bounded выборок событий, origins и журналов. Два окна журналов могут пересекаться. `due_by_row_and_plan_ttl` ещё требует проверки consumer role и active plan keys. Отсутствие результата или отказ с timeout фиксируется как пропуск. Один снимок locks и кластерный WAL не устанавливают нагрузку отдельной транзакции. Для per-route HTTP budget нужен существующий счётчик выдачи permit по назначению или журналы, которые можно связать с job type; общего расхода недостаточно.

Сборщик не возвращает строки конфигурационных секретов, payload, тексты SQL из базы и необработанные сообщения журналов. Поля явно ограничены; сырые `df` показывают имена mounts. Отсутствующие на VPS команды и запреты доступа будут показаны как ошибки отдельных метрик. Публиковать только проверенный агрегированный результат. [Скрипт](../../scripts/Collect-ProductionDiagnostics.py)
