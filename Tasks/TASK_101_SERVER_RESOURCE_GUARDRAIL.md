# 101 — Жёсткий предел CPU для VPS backend

Статус: локально выполнено и проверено, 2026-10-30. На VPS guardrail ещё не применялся.

## Проблема и наблюдаемый результат

На production VPS наблюдается аномальная нагрузка. Точная причина без серверной телеметрии не подтверждена, но оператору нужна немедленная верхняя граница, не позволяющая backend занимать 50% вычислительной мощности сервера.

Для принятого профиля VPS 2 vCPU deployment должен ограничить совокупные API/worker-процессы через общий systemd slice до 0,6 CPU и PostgreSQL-контейнер через Docker до 0,2 CPU. Таким образом, backend получает не более 0,8 CPU, то есть 40% вычислительной мощности хоста, оставляя запас до 50% для Docker/OS и кратких служебных операций.

Граница задачи: deployment/systemd/Docker и эксплуатационная документация. REST API, Contracts, доменная логика, схема PostgreSQL, TTL, provider budget и расписания не меняются. Фактическую причину production-пика и фактическое соблюдение лимита на VPS можно подтвердить только после операторского применения и наблюдения.

## Критерии приёмки и чек-лист

- [x] Создан воспроизводимый RED-контур: 2026-10-30 локальная проверка показала отсутствие slice, подключения API/worker и ограничения PostgreSQL (`4 FAIL`, exit 1).
- [x] В package добавлен systemd slice с fail-closed CPU accounting/quota; API и все worker instances входят в него. Fresh units используют slice напрямую, live-updater динамически перечисляет все active template instances и после restart требует их active state и effective Slice.
- [x] Fresh install создаёт PostgreSQL с отдельным live CPU ceiling, а ownership/resume проверяет сохранность ограничения. Exact 2 online CPU проверяются до первой мутации.
- [x] Package builder/verifier и installer fixtures фиксируют обязательные файлы и значения лимитов, включая отсутствие slice, drift `NanoCpus`, неверный CPU count, foreign container, partial failure/rollback и failed worker.
- [x] Документация описывает семантику systemd относительно одного CPU, бюджет для 2 vCPU, наблюдение и rollback: [runbook](../docs/VPS_RESOURCE_GUARDRAIL.md), package/deploy README и ADR-0035.
- [x] Релевантные проверки успешно выполнены; фактические команды и результаты записаны ниже.
- [x] `BACKLOG.md`, `ARCHITECTURE_LOG.md` и сводный `TASK.md` согласованы с фактическим результатом.

## Связи и зависимости

Связана с [87](TASK_87_SERVER_PROFILE_READINESS.md), где принят профиль VPS 2 vCPU/4 GB и systemd/direct Kestrel; с [90](TASK_90_SIMPLE_VPS_INSTALLER.md), который владеет fresh installer; с [98](TASK_98_CATALOG_TIMEOUT_DIAGNOSIS.md) и [99](TASK_99_CATALOG_READ_OPTIMIZATION.md), где зафиксирован отдельный риск тяжёлого catalog read. Эти задачи не являются разрешением считать конкретную причину текущего пика доказанной.

Отдельный roadmap не создаётся: изменение линейное и не ветвится. Внешнее применение на VPS требует операторского запуска и в локальную реализацию не входит.

## Проверки и точка продолжения

- RED: исходный конфигурационный контракт — `4 FAIL`, exit 1.
- GREEN: финальный конфигурационный контракт — 5 обязательных границ PASS, exit 0.
- `python scripts/Test-VpsResourceGuardrail.py` — 8/8 PASS, включая optional worker inventory и resume с новым active instance.
- `python scripts/test_linux_server_package.py` — 11/11 PASS.
- Targeted installer fixtures (`resource slice`, `NanoCpus`, wrong CPU/no mutation) — 3/3 PASS. Полный Linux-only `Test-VpsInstaller.py` нативно не запускался: локальный WSL содержит только служебный Docker Desktop без bash, Docker daemon выключен; незатронутые symlink/OpenSSL tests требуют Linux.
- `python -m py_compile` для installer/updater/tests/verifier — PASS.
- `Deploy-VpsResourceGuardrail.ps1 -CheckOnly` — PASS, SHA256 `bfea8fb72e965180a56d78328b83269f4dc422f6e093f4dc8134ae2134bf4280`, подключения к VPS не было.
- `git diff --check` — PASS; вывод содержит только существующие предупреждения Git о будущей нормализации LF/CRLF.

Следующая точка — операторский запуск [Deploy-ResourceGuardrail.cmd](../Deploy-ResourceGuardrail.cmd), сохранение remote PASS и наблюдение CPU, catalog/API latency, job backlog и lease expiry. Production CPU/load и фактическая причина пика ещё не измерялись.
