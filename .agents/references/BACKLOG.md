> 2026-10-18: добавлен локальный продуктовый экран на сохранённых discovery-run (TASK 25). Пять JS unit пройдены, Go launcher пересобран, Windows UI/DB smoke ещё требуется. Новые временные ряды и Task 18–21 пока не реализованы.


**Windows self-contained release (Task 24; 2026-10-18).** Подготовлена публикация из одного репозитория без source duplication, SDK/build во время запуска; Go-тесты прошли и лаунчер кросс-собран. Windows .NET publish, реальный PostgreSQL/UI smoke и подписанный установщик пока не подтверждены. Подробнее [TASK 24](../../Tasks/TASK_24_WINDOWS_RELEASE.md).

# Рабочий бэклог Roblox Backend Trends Project

## Актуальное состояние

Срез: **2026-10-18**. Реализованы и проверены локальный backend MVP, [TASK 09 — временные окна](../../Tasks/TASK_09_TEMPORAL_ANALYTICS.md), [TASK 10 — связи/классификация](../../Tasks/TASK_10_CONTENT_CLASSIFICATION.md), [TASK 11 — внешние индикаторы](../../Tasks/TASK_11_EXTERNAL_INDICATORS.md), [TASK 12 — ускорение Visits](../../Tasks/TASK_12_VISITS_ACCELERATION.md) [TASK 13 — Google Trends import](../../Tasks/TASK_13_GOOGLE_TRENDS_IMPORT.md) [TASK 14 — поисковая аналитика](../../Tasks/TASK_14_SEARCH_ANALYTICS.md) и [TASK 15 — внешний интерес](../../Tasks/TASK_15_EXTERNAL_INTEREST.md). Актуальный полный прогон: **836 passed, 0 failed, 0 skipped**, сборка без предупреждений и ошибок; проверенные миграции, включая TASK 13, применены к собственной dev DB. Полный продукт по всем критериям [дизайн-документа](PROJECT_DESIGN_DOC.md) ещё не завершён. Репозиторий содержит только backend; реализация клиентского приложения сюда не входит.

Текущее ТЗ и доказательства — [Tasks/TASK.md](../../Tasks/TASK.md), зависимости — [roadmap](../../Tasks/ROADMAP_TASKS.md), запуск — [README](../../README.md). Правила: [TASK_RULES](TASK_RULES.md), [INFRASTRUCTURE](INFRASTRUCTURE.md), [CODE_STYLE](CODE_STYLE.md). Основания решений — [ARCHITECTURE_LOG](ARCHITECTURE_LOG.md). Агент обновляет состояние по фактическому результату; наличие будущего пункта не является разрешением на внешние изменения.

Дополнение к локальному запуску: добавлен независимый Windows x64 `RobloxTrendsLauncher.exe` для одного клика (исходники `tools/launcher`, инструкция `ONE_CLICK_README.md`): сборка API/worker, безопасное управление их процессами, локальные миграции и открытие диагностического UI. Go unit-тесты и Windows cross-compile выполнены; на Windows с реальным PostgreSQL/SDK **ещё не проверено**. Это не закрывает финальный live-run TASK 17 и не реализует Task 18/21.

## Реализовано локально

- 19 проектов .NET 10: Domain, Contracts, Application, API, PostgreSQL/analysis/cache/source/Drive infrastructure, отдельные адаптеры, Worker и четыре тестовых проекта. Шаблон weatherforecast удалён.
- HTTP API /api/v1, ProblemDetails, пагинация, capabilities, collection/analysis/export jobs, immutable snapshots, live/ready и Development OpenAPI. При отсутствии нужного доступа — явная диагностика без фиктивных успешных заданий.
- PostgreSQL 17.11: 11 таблиц, управляемые миграции, semantic identity и conflicts, SKIP LOCKED leases/recovery/fencing, атомарное завершение вместе с результатом. Проверка lease после получения блокировки закрывает stale-owner race.
- Retention 45 × 24 часа от первого сохранения строки, без продления. Фильтры скрывают expiry <= now до cleanup; дочерние строки и snapshots ограничены сроком входных данных. Cleanup работает ограниченными порциями.
- Реальный Roblox adapter по Universe ID: metadata, Visits, CCU, favorites, UTC/provenance, bounded retries. Реальный поток через отдельный worker и API проверен.
- YouTube adapter: videos.list/search.list, необязательные метрики без подмены нулём, persisted jobs, fenced ingestion и чтение внешних наблюдений. Ключ задаётся снаружи. TikTok, Google Trends и Wordstat объявлены manual.
- Классификация и связи: явные title phrase rules и manual proposals, suggested/accepted/rejected, evidence/version и атомарный review без renewal. Accepted метки работают в каталоге/фильтрах; video → game отображается в relatedVideos, классификационный provenance включён в immutable snapshots. Таксономия и вероятностная точность не выдумываются.
- Аналитика v6-external-interest сохраняет и расширяет временную политику v2: свежесть до 15 минут, ближайший baseline к current минус 7 суток с допуском ±15 минут, реальные endpoints/provenance/duration и отдельная velocity normalization. Reader учитывает вспомогательную Visits history до anchor−14d−30m и её expiry, не меняя публичный период и YouTube lookback. Ускорение — разность дневных скоростей двух номинальных недель по трём реальным точкам; signed raw отдельно нормализуется, ошибки старой недели не обнуляют пригодную последнюю. Сброс Visits/конфликты дают null с причиной. JSON/CSV раскрывают временные пояснения, старые v1 читаются без пересчёта. Пропуски не перераспределяют веса; пока нет правил confidence/фаз — insufficient_history/low.
- Redis snapshot cache-aside: предварительная PostgreSQL expiry-проверка, TTL до 30 секунд, ограничение payload и fallback. Реальный Redis не запускался.
- Google Drive JSON/CSV export: persisted job, file-ID checkpoint до upload, повтор с тем же ID, безопасные status/error. Настоящий upload не выполнялся.
- Раздельные процессы collection для каждого источника, analysis, scheduler, cleanup и export. Scheduler обходит tracked games страницами; отказ одного процесса не отключает API.
- Скрипты запуска/проверок и инструкция. .NET SDK 10.0.402 и локальный PostgreSQL установлены; credentials вне Git. Начальная уязвимость OpenAPI устранена версией 2.7.5.

- Четыре согласованных YouTube-индикатора по accepted tracked corpus: views activity в сутки, публикации за 7 суток, различные channelId и разница недельного числа каналов. Nullable metadata с provenance/as-of, строгая полнота по компоненту, weekly pairs с реальной длительностью и совместимой версией, отдельная нормализация/evidence/JSON/CSV; legacy без backfill. Подробности — TASK 11 и ADR-0007.

- Ручной Google Trends import-only: strict daily UTC CSV 30..45d, 1..8 query→game mappings, raw/hash/common context, manual_reported и zero/<1/missing/partial. Immutable batch в отдельной retained search_imports, atomic replay/conflicts, game incarnation/min expiry и cleanup; собственный list/detail/import API и PowerShell helper. TASK 13 не менял scoring; подключение к аналитике выполнено в TASK 14. Автоматический Google доступ не заявляется.

- Поисковая аналитика v5: одна явно выбранная выгрузка, Search interest как среднее за 7 завершённых UTC-суток и Search delta как разность двух недельных средних. Общий конец окна и свежесть до 48 часов, строгие null при 0/<1/missing, scope/incarnation и отдельная нормализация внутри batch/context/window. Показатели включены в Popularity/Growth с прежними весами и шкалой 0..1; JSON/CSV сохраняют формулы, provenance и исходные значения. Opportunity, confidence и пороги фаз остаются открытыми.

- Сводный внешний интерес v6: равные веса нормализованных YouTube activity и Search interest, строгие null и отсутствие дополнительного min–max. Сохранены формула/ограничения и причины пропусков; Opportunity получает компонент, но остаётся null из-за остальных недоопределённых входов. Когорты и окна источников могут отличаться, независимость не утверждается. CSV расширен до 63 колонок, прежние 61 сохранены; старые снимки не пересчитываются.

## Фактические проверки

- TASK 15: **627 general + 132 PostgreSQL + 25 cache + 52 export = 836 passed, 0 failed, 0 skipped**, сборка 19 проектов без предупреждений и ошибок. Domain/composition, сохранение InputsJson/PG pipeline/expiry/immutability, JSON/CSV/legacy проверены. Доказательства — TestResults/external-interest-final-*.trx, external-interest-build-restored.log и external-interest-summary.json. Первый no-restore build обнаружил отсутствие кэшированного OpenAPI-пакета; восстановление и повтор успешны, версии не менялись. Миграций и новых зависимостей нет, реальные провайдеры не использовались.

- TASK 14: **605 general + 132 PostgreSQL + 25 cache + 48 export = 810 passed, 0 failed, 0 skipped**, сборка 19 проектов без предупреждений и ошибок. Проверены calculator/API/reader, capacity/retention/incarnation, полный scoring pipeline и совместимость JSON/CSV (61 колонка, первые 49 сохранены). Доказательства — TestResults/search-score-final-*.trx, search-score-build.log и search-score-summary.json. Миграций и новых зависимостей нет; реальные выгрузки и провайдеры не использовались.

- TASK 13: **524 general + 114 PostgreSQL + 25 cache + 44 export = 707 passed, 0 failed, 0 skipped**, solution build 0 warnings/errors. Проверены parser/HTTP/PG, atomicity/locks/fresh clock/retention/cleanup, legacy migration и DI без dangling parser dependency. Доказательства — TestResults/search-import-complete-*.trx, search-import-build-verified.log, search-import-model-check-verified.log, search-import-dev-migration.log и search-import-summary.json. Аддитивная схема применена локально, реальных выгрузок/провайдеров не было.

- TASK 12: **393 general + 101 PostgreSQL + 25 cache + 44 export = 563 passed, 0 failed, 0 skipped**, solution build 0 warnings/errors. Signed acceleration и min–max, независимые 7d/14d baselines, conflicts/resets/version/as-of, границы support/capacity/expiry, PostgreSQL snapshot pipeline и legacy JSON/CSV проверены. Доказательства — TestResults/acceleration-final-*.trx, acceleration-build.log и acceleration-summary.json. Миграций/dependencies нет, реальные внешние calls и экспертная приёмка не выполнялись.

- TASK 11: **341 general + 96 PostgreSQL + 25 cache + 40 export = 502 passed, 0 failed, 0 skipped**, solution build 0 warnings/errors. Четыре external-final TRX, external-build.log, external-dev-migration.log и external-summary.json подтверждают итог; nullable migration применена только к собственной dev DB. Сквозной regression проверяет независимость publication/views, нормализацию, неизменность старого снимка, параметры/evidence/expiry. Реальных provider calls и экспертной приёмки не было.

- TASK 10: 280 general/contract/HTTP + 80 PostgreSQL + 25 cache + 38 export = **423 passed, 0 failed, 0 skipped**. Включены 44 matcher, 27 API boundary/status, 16 PostgreSQL write/review, 9 read-side и 2 HTTP/PostgreSQL workflow. Сборка всех проектов 0 warnings/errors; проверенный additive deploy.sql применён локально. Доказательства — TestResults/classification-complete_*.trx, classification-build.log и classification-dev-migration.log. Первый полный прогон выявил старое ожидание одной миграции; тест обновлён на всю цепочку, повтор успешен.

- TASK 09: 209 general/contract/HTTP + 53 PostgreSQL + 25 cache + 37 export = **324 passed, 0 failed, 0 skipped**. Целевые группы: 42 snapshot, 8 reader, 27 export unit/fake. TRX и логи — TestResults/temporal-*. Новая итоговая сборка включает Worker, 0 warnings/errors; пакеты не менялись. Ни реальных внешних запросов, ни синтетической истории в прикладной dev DB в этом этапе не было. Подробности — ADR-0005 и TASK 09.

- Предыдущий MVP: финальная сборка solution — **0 warnings, 0 errors**. NuGet audit 19 проектов, включая transitive: известных уязвимостей не обнаружено.
- Предыдущий MVP: **290 passed, 0 failed, 0 skipped** — 184 general/contract/HTTP, 49 PostgreSQL, 25 cache, 32 export. Счётчики подтверждены четырьмя final TRX в локальном TestResults.
- После остановки PostgreSQL режим UnitOnly подтвердил 231 passed, 0 failed, 0 skipped. Лог находится в TestResults/unit-only-without-postgres.log. Синтаксис всех PowerShell-скриптов и локальные ссылки документации проверены.
- Реальный PostgreSQL: миграции, конкуренция, идемпотентность, retries/recovery, истечение во время row lock, все 11 таблиц retention и cutoff, аналитика и HTTP pipeline. Fixtures создают/удаляют только свои временные БД.
- Реальный Roblox collection → PostgreSQL → API; значения относятся к моменту сбора, а не к текущему времени.
- Реальный crash/restart analysis worker: attempt 2, единственный snapshot; независимый анализ и API ready после остановки source-процесса. Проверка искусственно ускоряет истечение lease собственного задания; см. scripts/Test-ProcessRecovery.ps1 и TestResults/process-smoke.json.
- Дополнительный live API smoke отклонён автоматической проверкой команд («blocked by policy»), его успех не заявляется. Реальные YouTube/Drive/Redis не проверены; fake-тесты не заменяют внешнюю приёмку.

## Текущий приоритет пользователя

[ТЗ TASK 16](../../Tasks/TASK_16_ROBLOX_CHARTS_MONITORING.md) подготовлено по интервью. Подтверждены все доступные общие Top Trending/Up-and-Coming для стран/устройств при поддержке источником, суточные подборки, 6-часовые измерения, follow-up 14 суток, ранние результаты и отдельные показатели 1/3/7 суток, accepted-only механики с размером выборки/пересечениями. Ручной локальный запуск в фоне, отдельный браузерный клиент и будущий перенос истории/настроек на Linux.

Конкретный план — TASK 17–22 в [roadmap](../../Tasks/ROADMAP_TASKS.md); этапы 18–23 ещё **не начаты**. TASK 17: реализованы bounded Charts adapter, immutable discovery-run в PostgreSQL, persisted jobs/API/worker и диагностическая страница; проверен архивный live smoke (155 Universe IDs). Исправлены случаи длинного `Retry-After` и ограничения размера JSON через добавочную migration. Повторный .NET build/tests/live smoke на актуальном коде остаётся выполнить. Пагинация игр источником не предоставлена; неизвестный токен значит partial, но не выдуманную следующую страницу. В TASK 16 записаны единая локальная PostgreSQL, один браузерный UI для localhost/будущего Linux, аудит полей и наблюдённые квоты 300/200/1200/120/50 за 60 секунд по конкретным методам. Это не постоянные гарантии; при запуске читать заголовки и учитывать 429/Retry-After. Существенные риски: неполный обход не доказывает исчезновение; 45-дневная ротация metadata не должна каскадно уничтожать ещё пригодную историю; численные правила новой аналитики оформляются до кода. Накопление после этапа локального сбора не требует завершения клиента и Opportunity. Внешний деплой не входит в текущую подготовку Linux.

Дополнительно пользователь поручил отдельное жанровое обнаружение и рейтинги игр внутри жанров: [TASK 23](../../Tasks/TASK_23_ROBLOX_GENRE_DISCOVERY.md), **не начато**. Требование также записано в TASK 16. Сохранять provenance, объединять дубли по Universe ID, использовать показатели TASK 19 и не смешивать жанры с ручными механиками. Полнота жанрового каталога не доказана; расширение не блокирует базовый сбор и не зависит от подготовки Linux.

## Следующая продуктовая работа

1. Проверить начальные временные допуски v6 на репрезентативных данных и определить confidence, пороги фаз и остальные недоопределённые компоненты. Базовые асинхронные когорты и baseline/lookback реализованы в TASK 09; Opportunity ещё требует competition/freshness и остальных формул; confidence и пороги фаз не определены.
2. Провести ручную проверку качества на репрезентативной выборке, развить явные правила/таксономию и определить остальные внешние индикаторы. Предложения, manual review, accepted video → game, mechanic/theme и provenance снимка реализованы в TASK 10; четыре утверждённых YouTube-индикатора добавлены в TASK 11, перенос меток остаётся отдельным решением.
3. Настроить разрешённые YouTube/Drive credentials, проверить реальные квоты, upload и Redis. Определить обновление OAuth-токенов. Для остальных источников получить разрешённый автоматический доступ. Ручной CSV-импорт Google Trends реализован в TASK 13; явный выбор одной выгрузки и формулы поисковых индикаторов реализованы в TASK 14. Отзыв и межвыгрузочная калибровка остаются открытыми.
4. Определить API authentication/authorization, production TLS, секреты и deployment на AdminVPS. Внешнее deployment не выполнялось.
5. Определить политики Drive-файлов, backup и технических логов, эксплуатационный мониторинг, квотное расписание и production Redis.

## История и границы завершения

Предыдущее ТЗ по правилам работы завершено в [TASK 01](../../Tasks/TASK_01_ПРАВИЛА_ВЫПОЛНЕНИЯ_ТЗ.md). В текущем ТЗ устранены первоначальное отсутствие SDK, NU1903 и ошибки редактирования/реализации. После указания пользователя продолжать работа не останавливалась на исправимых ошибках; исключение записано в TASK_RULES.

Локальный этап завершён, но перечисленные продуктовые и внешние критерии остаются открытыми. Код не коммитился, не публиковался и не развёртывался. Пользователь отменил поручение выключить компьютер; отложенный процесс остановлен, активного выключения нет. Локальный PostgreSQL и процессы запускаются по README.
