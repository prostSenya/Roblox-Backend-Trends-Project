# 94 — Последовательный поиск Universe ID и ограниченное наблюдение

Статус: локальная реализация и проверки выполнены, 2026-10-24. Внешний rollout и реальный scan не выполнялись.

Дополнение2026-10-25: [review95](TASK_95_UNIVERSE_SCAN_REVIEW_FIXES.md) исправил потерю первого auto-seed диапазона после failure и принятие поздних фактов после deadline30. Актуальные результаты: main919, targeted105, quota7 PASS; исходные результаты94 ниже исторические. Установочный пакет выполнен и принят в [96](TASK_96_UNIVERSE_SCAN_INSTALLER.md)/[97](TASK_97_UNIVERSE_SCAN_DELIVERY.md), операторская инструкция — [VPS Universe scan](../docs/VPS_UNIVERSE_SCAN.md).

## Проблема и ожидаемый результат

Поиск по выдачам не обнаруживает весь молодой корпус. Пользователь поручил реализовать последовательный обход новых Universe ID с включением найденных игр даже при нулевом CCU и ограничением срока первичного наблюдения. Новый контур дополняет существующие discovery sources.

## Принятая политика

- Начало: явный Universe ID либо максимальный актуальный retained ID; это старт обхода, не доказанная глобальная граница Roblox.
- Пакеты до 50 ID; durable очередь, checkpoint, ограниченный суточный бюджет и повтор недавних пропусков. Ошибка HTTP не означает отсутствие игры. Общий provider budget и Retry-After сохраняются.
- Пробное наблюдение: 7 дней для подтверждённых нулей без роста Visits; до 14 дней для слабой активности; при подтверждённом росте до 30 дней. Достаточный средний CCU за 24 часа >25 переводит в основной мониторинг. Порог начального включения отсутствует.
- Недостаточная история не доказывает неактивность. На предельных 30 сутках кампания заканчивается отдельной причиной, в том числе при недостатке данных. Повтор регистрации не сбрасывает возраст кампании.
- Исключение останавливает новые задания только для scan-owned кандидата. Независимое discovery/Charts сохраняет свою семантику. История не удаляется досрочно.
- Прикладные факты и registry сохраняют immutable TTL ≤45 суток. Бессрочный реестр не вводится; при утрате retained checkpoint требуется повторная инициализация из доступного каталога. Внешний rollout и реальный scan Roblox не выполняются в рамках локальной реализации.

## Приёмка и состояние

- [x] Durable scan и единый запрос metadata/statistics — реализованы; unit/PG проверки подтвердили holes, empty tail, restart, malformed/partial response, неполные metadata, lease fence, finite rechecks и суточные caps.
- [x] Политика 7/14/30 и достаточность evidence — проверены границы, time-weighted promotion строго >25, gaps/conflicts, sticky growth и отдельная причина недостаточной истории. SQL hard30 действует до evaluator.
- [x] Scheduler/collection, controls, opt-in и readside — worker/API проверки подтвердили pause, config prerequisites, claim/dispatch, отображение excluded/trial и прежние источники; Contracts не изменены.
- [x] SQL migration/cleanup и совместимость существующего каталога — 24 миграции применились через deploy.sql дважды в отдельной БД; EF fixture, expiry visibility и идемпотентный cleanup проверены на отдельном PG17.
- [x] Сборка, адресная регрессия и инструкция включения — build 0 warnings/errors, main917 PASS, targeted103 PASS и isolated quota7 PASS, 0 skip. [Инструкция](../docs/UNIVERSE_SCAN.md) содержит настройки, миграцию и ограничения.

## Связи и порядок

[92](TASK_92_BATCH_CATALOG_STATISTICS.md) — пакетный мониторинг; [93](TASK_93_QUOTA_DEFERRAL.md) — существующий durable quota defer, сохраняется. Сначала независимые scanner/lifecycle/readside, затем worker/DI/cleanup, затем проверки и итоговые документы. См. [roadmap](ROADMAP_TASKS.md).

## Проверки и продолжение

Окончательная проверка: [owned manifest](../artifacts/verification/task94/dd62dfa3f9064112ac27cfcaf2b5fc53/acceptance.json), [build](../artifacts/verification/task94/dd62dfa3f9064112ac27cfcaf2b5fc53/build.log), [targeted103](../artifacts/verification/task94/dd62dfa3f9064112ac27cfcaf2b5fc53/tests.trx), [quota7](../artifacts/verification/task94/dd62dfa3f9064112ac27cfcaf2b5fc53/quota-tests.trx), [final main917](../artifacts/verification/task94/main/final-main-tests.trx). Все PASS, 0 skip. Deployment SQL дважды:24 migrations; PG stopped=true, UserDatabaseTouched=false, ProviderRequests=0. Новые Markdown links и PowerShell syntax проверены, git diff --check без ошибок. При последней проверке core/runtime код больше не менялся.

Сохранён первый неуспешный прогон: `artifacts/verification/task94/e8b68ebb22864a2fa3ab3ab10e601437/`, 92 PASS/5 FAIL. Четыре failures выявили неполную metadata fixture (пустой DeveloperName), исправлены fixture и product partial-metadata handling. Ещё один failure существующего TASK93 теста использовал wall-clock утверждение после истечения секундного defer floor под параллельной нагрузкой; isolated quota7 затем PASS без изменения этого теста/production queue. После review дополнительно исправлены hard30 SQL cutoff, длинный известный gap и отображение mode после исключения.

Имеющиеся изменения TASK91–93 и пользовательские правки сохранены. Live Roblox volume/coverage, длительная история trial и VPS rollout не проверялись: это внешние наблюдения и развёртывание, не локальные тесты. Следующий эксплуатационный шаг после принятой [поставки97](TASK_97_UNIVERSE_SCAN_DELIVERY.md) — операторский запуск [нового установщика](../docs/VPS_UNIVERSE_SCAN.md); старые schema23 update launchers не применять как поставку TASK94.
