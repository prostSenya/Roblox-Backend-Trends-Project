# Аудит backend: концепция, логика и упрощение

Дата: 2026-10-20. Исходный commit: `4a37c15`. [ТЗ](../Tasks/TASK.md).

## Что делает программа и что уже правильно

Это система наблюдения и исследования краткосрочных трендов: отдельные collection workers получают публичные факты, application handlers проверяют их, PostgreSQL сохраняет метаданные/измерения и persisted jobs, analysis worker строит immutable snapshot, API выдаёт каталог/историю/результаты, Redis ускоряет чтение, export worker отправляет готовый отчёт в Drive. Cleanup удаляет истёкшие факты; чтение обязано скрывать их раньше физического удаления.

Границы Domain/Application/Contracts/Adapters/Infrastructure/Api/Worker заданы исходным дизайном и оправданы. DI, ограниченные запросы, source capability manual/unavailable, независимые процессы, semantic/payload hashes, fenced leases и атомарное завершение jobs, сохранённый вход snapshot, раздельные шкалы и null при недостатке данных защищают прямые продуктовые гарантии. Удалять их ради малого числа классов нельзя.

Независимые обзоры: [аналитика](2026-10-20-audit-analytics.md), [источники/jobs/retention](2026-10-20-audit-pipeline.md), [API/кэш/экспорт](2026-10-20-audit-api.md). Пути и строки в этих обзорах фиксируют состояние до исправлений; актуальные результаты — ниже и в [итоговом отчёте](2026-10-20-final-verification.md).

## Что не соответствует ожидаемой работе

| Область | Факт аудита | Действие текущего ТЗ |
| --- | --- | --- |
| Catalog CcuNow | До исправления отсутствовал полный отбор source/quality/instant/freshness и конфликтов последнего timestamp | Исправлено единым SQL query; все 39 regression cases прошли |
| Heartbeat/supervisor TTL | До исправления pulse/stop продлевал expiry; graceful stop нарушал DB check | Исправлены immutable expiry, безопасный continuous supervisor и concurrent-stop race; 15 monitoring cases прошли |
| Provider cooldown | До исправления длинный Retry-After терялся между adapter и persisted job retry | Deadline передаётся до worker; 10 end-to-end cases прошли. Shared-route cap/coordination failure остаются в roadmap quota gate |
| Исходный аналитический продукт | Phase=insufficient_history, confidence=low и OpportunityScore=null постоянно; основные каталоги не показывают scores | Явный roadmap; нельзя придумывать недоопределённые thresholds/competition/freshness |
| Полнота источников и metadata | Несколько источников manual, metadata частично, сторонние ресурсы без подтверждённой интеграции | Отделить допустимый manual от незакрытой исходной приёмки; roadmap |
| Эксплуатация | Real Redis, authenticated hosted deployment, live Drive/YouTube и экспертная классификация не доказаны локальными fake-тестами | Честные ограничения и критерии внешней приёмки |

## Оверинжиниринг и безопасная очистка

Доказанно лишнее в корне — семь delivery-инструкций/manifest уже применённых ZIP-патчей: `_HOW_TO_APPLY.txt`, `_HOW_TO_APPLY_UI.txt`, `_HOW_TO_APPLY_GENRE_UI.txt`, `TASK23A_APPLY.txt`, `TASK23A_PATCH_SHA256.txt`, `TASK27_APPLY.txt`, `PATCH_MANIFEST.txt`. Два независимых consumer search подтвердили отсутствие runtime/build потребителей; файлы удалены после тестового этапа, финальный build/test прошёл.

Повторные mappings source failure в collection handlers и provider response forwarding усложняют перенос retry deadline; их можно упростить в пределах реальной I/O-границы. Не нужен новый retry framework, generic scoring engine или интерфейс на каждую формулу. Десяток параллельных коллекций builder и повторяющиеся SQL predicates — кандидаты локального упрощения, но механическое объединение разных 15m snapshot и 6h monitoring policies меняет смысл и потому отклонено.

`snapshot_rows` сейчас дублирует JSON и не имеет production ranking reader, но прямо предусмотрена исходным дизайном: это незавершённая read model, не доказанно ненужная таблица. Launcher executable и browser UI имеют Build-Release consumers; их удаление требует отдельного cutover. Дополнительные discovery/monitoring read paths не становятся неиспользуемыми из-за отсутствия в исходном дизайне. Бессрочные operational singleton `scheduler_control`/`monitoring_event_clock` требуют явной классификации в roadmap, а не скрытого исключения из retention или бездумного удаления.

## Исходные проверки

- Восстановлены зафиксированные NuGet-зависимости (`dotnet restore --locked-mode`). Release build: 0 ошибок, 0 предупреждений. Логи в `artifacts/verification/audit/baseline`.
- Полный существующий набор: assertions **993/993**, без пропусков (722 general, 25 cache, 52 export, 194 persistence). Общая команда завершилась **кодом 1**, поскольку fixture teardown получил PostgreSQL DROP DATABASE timeouts. Это не успешный полный прогон.
- Тестовый сервер — отдельный PostgreSQL **18.4**, 127.0.0.1:15439, данные только в `artifacts/verification/audit/postgres-ready`. Историческая проверка на PG17.11 не переносится автоматически на эту машину. Прикладные базы и внешние providers не использовались.
- PostgreSQL log показывает синхронизацию forced checkpoint 116 секунд при массовом параллельном удалении fixtures; поэтому финальный прогон требует ограниченной test concurrency и проверки отсутствия cleanup errors, а не одного счётчика passed. Fsync/durability настройки сервера не отключались.

Статус отчёта: аудит, regression/fix/cleanup и финальная проверка завершены. **1058/1058 backend-тестов**, exit 0, без пропусков/cleanup failures; **14/14 client contract scenarios** и реальный process crash/reclaim/isolation smoke прошли. Команды, TRX, неуспешные исходные проверки и причины — в итоговом отчёте. Основные списки всё ещё не являются рейтингами, фазовые/confidence/opportunity и перечисленные live/retention-scope gates остаются в roadmap; зелёные тесты не объявляют продукт полностью реализованным.
