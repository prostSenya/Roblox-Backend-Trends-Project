> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 13 — Ручной импорт Google Trends

Статус: **локальный этап выполнен**, 2026-10-18. Пользователь выбрал «Ручной импорт Google Trends (рекомендуется)»: сначала загрузка и проверяемые данные, затем отдельное подключение к рейтингу.

## Проблема и результат

Автоматический доступ Google Trends не настроен, manual adapter не сохраняет выгрузки. Нужен bounded backend import одной общей CSV-выгрузки с явной ручной привязкой запросов к играм, происхождением, контекстом общей шкалы и атомарной идемпотентностью. Это manual_reported данные: хэш и синтаксическая проверка не доказывают подлинность Google export или качество сопоставления.

Первая версия поддерживает английский daily CSV (Day, ISO dates), UTC-диапазон 30..45 суток, web search/all categories, от 1 до 8 явно указанных колонок и существующих игр, максимум 360 точек и CSV 64 KiB. Все колонки должны быть явно сопоставлены, один запрос на игру; другие форматы отклоняются с причиной. Значения 0, <1, missing и последний partial bucket различаются. Источники/шкалы разных выгрузок и Wordstat не объединяются.

## Критерии приёмки

- [x] Контракты и CSV parser проверяют структуру, даты, значения, common context/attestation, URL и ручные query→game mappings; сохраняют hashes и исходные токены без интерполяции.
- [x] Immutable retained search_imports batch хранит raw CSV и typed context/series. Атомарные conflicts/replay, блокировки родителей с новой проверкой времени, incarnation игр и min expiry без renewal.
- [x] POST /api/v1/search-imports/google-trends и GET list/detail дают bounded DTO, validation/404/409/503 и честную unavailable без БД. Импорт не создаёт автоматически video classifications и generic observed observations.
- [x] Новая таблица участвует в 45d retention/cleanup, legacy migration и локальной управляемой миграции; старые данные не изменяются.
- [x] Unit/parser, HTTP и PostgreSQL проверяют invalid input/zero/missing/partial/context, concurrency/replay/atomicity/as-of/expiry/cleanup и миграцию. Полная сборка и проверки фактически записаны.
- [x] README/examples/backlog/roadmap/ADR согласованы с результатами; поисковые scores остаются null до согласованных формул/выбора batch и ручной оценки качества.

## Границы и зависимости

Основа — [TASK 06](TASK_06_SOURCES.md), [TASK 12](TASK_12_VISITS_ACCELERATION.md) и [дизайн](../.agents/references/PROJECT_DESIGN_DOC.md). Формулы search interest/delta, отзыв/выбор актуальной выгрузки, разные шкалы и дополнительные CSV-локали не входят в этот import-only этап. API Google остаётся manual без утверждения о предоставленном доступе; реальных provider calls/deployment не будет. До этого этапа подтверждены 563 теста TASK 12; итог TASK 13 приведён ниже. Выключение компьютера отменено.

Семантика проверена по [Google Trends FAQ](https://support.google.com/trends/answer/4365533?hl=en) и [официальной странице API alpha](https://developers.google.com/search/apis/trends). Общая шкала относится к одной заявленной выгрузке, ноль может обозначать малый объём, UTC для daily chart выбирается при периоде не меньше 30 дней. Новая batch-таблица сохраняет эти данные отдельно от автоматических observed фактов.


## Фактические результаты и исправления

**524 general + 114 PostgreSQL + 25 cache + 44 export = 707 passed, 0 failed, 0 skipped**. Сборка всех 19 проектов — **0 warnings, 0 errors**. Доказательства: четыре TestResults/search-import-complete-*.trx, соответствующие логи, search-import-build-verified.log, search-import-model-check-verified.log, search-import-dev-migration.log и search-import-summary.json. Новых package dependencies нет; прежний package audit не выдаётся за повторный.

Parser/HTTP проверяют strict UTF-8, CSV/body limits, даты/сетку/контекст и mappings, canonical hashes, zero/<1/missing/partial, malformed/null input и статусы. Настоящий PostgreSQL подтвердил атомарность, incarnation/parent bounds, fresh clock после lock wait, 8 конкурентных replay, conflicts, immutable EF/SQL, boundary/as-of/list/cleanup и downgrade/reapply с сохранением прежней игры. Два HTTP/PostgreSQL workflow проверили чтение/replay/conflict/expiry и отсутствие изменений прежнего snapshot/search scores. Дополнительный DI test проверяет явную регистрацию модуля без подключения к БД.

Первый PostgreSQL target-прогон: 113 passed/1 failed — тест искусственного старения пытался UPDATE неизменяемой строки. Теперь expiry проверяется FixedClock на точной границе, trigger не обходится. Первый полный прогон обнаружил, что новая зависимость parser в базовом AddTrendsPersistence ломала независимую cache-композицию; manual service перенесён в явный AddTrendsSearchImports, parser доступен через SourceRegistration API/Worker. Полный повтор успешен. Исправлено одно analyzer warning в Assert.Single; итоговая сборка чистая. Первый EF model check выбрал системный старый SDK; повтор с явным PATH/DOTNET_ROOT подтвердил отсутствие pending model changes.

Проверенный additive deploy.sql применён только к собственной dev DB; migration history содержит 20261017212958_GoogleTrendsManualImports ровно один раз. Применение при старте не добавлялось. Все временные fixtures включают новую таблицу, cleanup проверен для 11 прикладных таблиц. Скрипт Import-GoogleTrends.ps1 проверен синтаксически; реальный запуск с пользовательским CSV не заявляется. Независимый review не нашёл иных существенных ошибок. Ссылки документации и git diff --check проверены.

Следующий продуктовый шаг — определения search interest/delta, recency и выбор/отзыв конкретного сопоставимого batch перед аналитикой. Ни перепривязка старых данных, ни межвыгрузочная калибровка, ни экспертная оценка качества не считаются выполненными. Сводка — [TASK.md](TASK.md), порядок — [roadmap](ROADMAP_TASKS.md), основания — [ADR-0009](../.agents/references/ARCHITECTURE_LOG.md#adr-0009).

Последующее состояние: [TASK 14](TASK_14_SEARCH_ANALYTICS.md) реализовал согласованные search interest/delta, свежесть и явный выбор одной выгрузки по ID. Отзыв, межвыгрузочная калибровка и экспертная приёмка остаются открытыми.
