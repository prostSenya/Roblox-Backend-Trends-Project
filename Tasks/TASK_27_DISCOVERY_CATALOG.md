> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 27 — Накопительный каталог обнаруженных игр

Статус на 2026-10-19: **реализация подготовлена в исходниках; локальная C#/PostgreSQL/Windows приёмка открыта**. Новый каталог не объявляется существующим по факту наличия immutable discovery runs.

## Проблема и ожидаемый результат

Раздельные runs сохраняют выдачи, но не заменяют накопительный каталог кандидатов между запусками. Требуется каноническое объединение по Universe ID с независимым evidence находок из Charts, Search и рекомендаций и честной историей в пределах retention 45 суток.

Каталог сохраняет малые игры; мгновенный CCU не превращается в среднесуточный, отсутствие данных не считается нулём или выбраковкой. Найденная, доступная у провайдера, измеренная и пригодная для основной аналитики игра — разные состояния. Сейчас периодическое измерение discovery-корпуса не реализовано и не добавляется скрыто этой задачей.

## Критерии приёмки и оставшаяся работа

- [x] Описать модель identity/incarnation и контракт идемпотентного ingestion, отношения каталога и существующих Games/Observations/runs. Выполнено в [описании реализации](../reports/2026-10-19-task27-catalog-implementation.md): identity через UniverseId, независимые origins, отдельная кандидатная incarnation без cascade и без переписывания старого ingestion.
- [x] Описать source-neutral handoff retained Universe IDs/origins/evidence в наблюдение 18/B, не выполняя регулярный collection внутри каталога. Реализован `IDiscoveryCatalog` с source-neutral Ingest/List/Count/Origins; периодическое измерение не встроено и кандидат не считается измеренным. Future status/availability/reserve относится к 18/B и 32.
- [ ] Сохранять находки с Universe ID и всеми origins: источник, run/work item, запрос/версия генератора, seed/path/depth для рекомендаций, позиция при наличии, requested/applied context, fetchedAt UTC и evidence. Код хранит все названные nullable origin/context/path/seed/query/evidence поля; Charts уже подключён. Поле fetch при отсутствии исходного значения использует помеченный completion-time proxy; источник контекста и жанр игры не смешиваются. Реальная PostgreSQL-проверка ожидается.
- [x] Определить first/last seen как первое/последнее подтверждённое обнаружение в доступном retained evidence и отдельно время первого сохранения строки. Чтение first/last от retained evidence, отдельно время вставки доказательства и активной кандидатной incarnation. Lifetime totals/ever-seen не заявлены.
- [ ] Спроектировать и реализовать retention всех новых прикладных строк ≤45 суток без renewal старых persistedAt/expiry; раскрыть ротацию metadata/tracking/evidence и ограничения копирования старых фактов в новые строки. Добавлены CHECK expiry, cleanup, отсутствие каскадных FK, чистое удаление истёкших incarnations; чтение фильтрует expiry независимо от cleanup. PG clock/boundary тесты написаны, запуск ожидается.
- [ ] Объединять параллельные повторные находки атомарно, сохраняя все memberships/provenance и отдельные времена. UPSERT через уникальные ключи и транзакционные импорты не обновляет старое evidence и не стирает другие источники. Параллельный PostgreSQL-тест добавлен, пока не исполнен.
- [ ] Описать bounded import новых и пригодных retained Charts runs без изменения их JSON; определить replay/expired inputs/перезапуск и покрытие импорта. Новые Charts runs индексируются атомарно при закрытии job; существующий scheduler ограниченно replay-импортирует старые retained runs без переписывания JSON. Зависимый live rollout ожидает приёмки 23/A.
- [ ] Дать API-потребителям пригодные агрегаты distinct retained candidates и evidence новых находок за явно заданный UTC-интервал. Контракт CountAsync/ ListCandidatesAsync/GetOriginsAsync реализован внутри backend, публикация HTTP/read API — TASK 32. Отдельный аналитический quality count unknown до 18/19.

## Зависимости и условия перехода

Модель можно проектировать параллельно [TASK 26](TASK_26_DISCOVERY_SOURCE_RESEARCH.md); перед source-specific ingestion нужны подтверждённые identity/context. Порты/транзакции согласуются с [TASK 29](TASK_29_DISCOVERY_WORK_QUEUE.md) до реализации потребителей [TASK 30](TASK_30_DISCOVERY_SEARCH.md) и [TASK 31](TASK_31_DISCOVERY_RECOMMENDATIONS.md); [TASK 28](TASK_28_DISCOVERY_QUERY_GENERATION.md) может использовать retained metadata, если они выбраны входом при проектировании генератора.

Актуальная основа проверена чтением: нынешний ingestion умеет ротировать истёкшую games metadata, не удаляя observations с собственным expiry; FK games→observations cascade сейчас нет. Задача не объявляет такой дефект существующим, а требует не создать его новой схемой. В текущих GameRow/Discovery DTO нет сохранённых descriptions: их доступность как возможного входа генератора должна быть установлена отдельно, не предполагаться готовой. Новые retained сущности включаются в cleanup и expiry-фильтры.

Для интеграционного rollout Charts требуется в [TASK 23/A](TASK_23_ROBLOX_GENRE_DISCOVERY.md) устранить уже записанный конфликт 256/257 и выполнить релевантные локальные проверки legacy/v2/persistence. Не создавать задачу-дубль этого остатка. Широкая финальная регрессия [TASK 17](TASK_17_ROBLOX_CHARTS_DISCOVERY.md) остаётся открытой, не блокирует проектирование.

Базовые Charts-замеры — [18/A](TASK_18_LOCAL_MONITORING.md); source-neutral подключение каталога, расписание резерва и возврат — 18/B, показатели/правила пригодности — [19](TASK_19_ROBLOX_GROWTH.md). 19 использует 18/A, затем 18/B применяет его политику; завершение 18/B не требуется для готовности этого каталога. Первый этап хранит кандидатов и handoff, не реализует будущий отбор/мониторинг. Read API и оба счётчика с явным unknown до оснований — [32](TASK_32_DISCOVERY_API_ACCEPTANCE.md).

## Проверки и точка продолжения

Будущие meaningful проверки: PostgreSQL concurrency/idempotent origins; повторный импорт и восстановление; partial/unknown без удаления; точные UTC/expiry boundaries до cleanup; старение родителей без потери живых дочерних фактов; повторное обнаружение после expiry без вечного first-seen; совместимость legacy/v2 immutable runs. Если модель требует схемного изменения — новая добавочная migration, проверка upgrade на disposable PostgreSQL, прежние миграции не переписываются.

На текущем шаге написаны новый backend-код, добавочная миграция, deploy.sql, PostgreSQL-тесты и [отчёт](../reports/2026-10-19-task27-catalog-implementation.md). UI тесты запущены: 10/10; .NET SDK/PG в доступной среде отсутствуют, поэтому статус пока **не принят**. Следующая точка — провести `scripts/Test-DiscoveryCatalog.ps1`, проверку миграций/рестарт и остаток 23/A, затем 29. Сводка — [TASK.md](TASK.md), порядок — [roadmap](ROADMAP_TASKS.md), решения — [интервью](../.agents/references/BACKLOG.md#discovery-expansion-interview-2026-10-19).
