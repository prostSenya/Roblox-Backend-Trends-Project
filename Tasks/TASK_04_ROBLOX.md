# TASK 04 — Roblox adapter и worker

## Проблема и ожидаемый результат

Исходно backend не собирал фактические данные Roblox. Локальный этап должен получать метаданные и текущие публичные Visits/CCU/favorites по Universe ID, сохранять наблюдения с provenance и выполнять задания в отдельном процессе с восстановлением после сбоя.

## Статус и границы приёмки

Статус на 2026-10-18: **локальный этап выполнен**. Это не полная приёмка всех источников, истории и production-эксплуатации из дизайн-документа. Реализованный поток и запуск описаны в [README](../README.md).

## Выполнено и проверено

- [x] Проверить официальный публичный метод Roblox. Creator Hub подтверждает `GET games.roblox.com/v1/games`; adapter использует явные Universe IDs. Keyword discovery без настроенного разрешённого API возвращает `manual`.
- [x] Реализовать отдельный [Roblox adapter](../src/Roblox.Trends.Adapters.Roblox/RobloxSourceAdapter.cs). Сохраняются фактические identity/metadata и доступные Visits, CCU, favorites; отсутствующие и некорректные поля не превращаются в нулевые наблюдения. Restricted payload и `id=0` отбрасываются. Visits не объявляются уникальными пользователями.
- [x] Ограничить HTTP-операции и обработать ошибки. Unit-тесты подтвердили timeout, caller cancellation, 429, ограниченные повторы и учёт `Retry-After`. Наблюдения имеют instant UTC-окно, явные единицы, качество, adapter version и provenance; исторические значения не синтезируются.
- [x] Подключить сохранение и persisted jobs. [PostgreSQL store](../src/Roblox.Trends.Infrastructure.Persistence/PostgresObservationStore.cs) сохраняет метаданные и наблюдения; semantic identity отличает точный повтор от конфликта. Фиксация результата ограждена действующим lease/token и объединена с завершением job.
- [x] Запускать отдельный collection-процесс на источник. [Worker](../src/Roblox.Trends.Worker/TrendWorker.cs) использует scope на job, lease/heartbeat и восстановление. [Проверка процессов](../scripts/Test-ProcessRecovery.ps1) фактическим завершением и повторным запуском analysis-worker подтвердила вторую попытку и ровно один snapshot; падение процесса источника не остановило независимый анализ.
- [x] Проверить реальный Roblox pipeline. Разовое наблюдение Blox Fruits, Universe ID `994732206`, успешно прошло collection → PostgreSQL → API. Полученные значения относятся к моменту smoke-теста; документ не представляет их текущими метриками игры.

## Что не выполнено для полного дизайна

- [ ] Подключить дополнительные Roblox-ресурсы и автоматический поиск по ключевым словам/жанрам. Для Rolimon’s, RoStats и RoMonitor Stats допустимые каналы, доступы и квоты ещё не настроены; наличие сайта не считается разрешением на сбор.
- [ ] Подтвердить историю и пригодность живых наблюдений для полных рейтингов. Текущий метод даёт instant/cumulative measurements; точные временные когорты и seven-day baseline обычно отсутствуют. Ограничения и следующий шаг находятся в [TASK 05](TASK_05_ANALYTICS_CACHE.md).
- [ ] Принять production-расписание, квоты, circuit breakers и эксплуатационные лимиты на репрезентативной нагрузке. Проверены локальные ограничения и восстановление, внешнее deployment не выполнялось.

## Проверки и сохранённый прогресс

[SourceAdapterTests](../tests/Roblox.Trends.Tests/SourceAdapterTests.cs) проверили реальные формы payload через fake HTTP, отсутствие фиктивных метрик и ветки ошибок. PostgreSQL и HTTP pipeline проверили ingestion, повторы, lease fencing и чтение результатов. Реальный Roblox smoke и сценарий process recovery прошли отдельно от unit-тестов.

Итоговый solution-прогон: **290 passed, 0 failed, 0 skipped** — 184 general, 49 persistence, 25 cache, 32 export. Сборка завершилась без предупреждений и ошибок; аудит NuGet всех 19 проектов не выявил известных уязвимостей. Повторный smoke новых API-маршрутов ведётся отдельно в [TASK 08](TASK_08_ACCEPTANCE.md) и здесь заранее не отмечен выполненным.

Код локального этапа сохранён, точка продолжения — дополнительные разрешённые Roblox-интеграции, история и эксплуатационная приёмка. Незавершённые пункты выше не скрываются статусом локального завершения.

## Связи и условие перехода

Зависимость: [TASK 03 — PostgreSQL/jobs](TASK_03_PERSISTENCE_JOBS.md), обеспечивающая надёжное хранение, идемпотентность и lease fencing. Локальный поток сбора проверен и используется в [TASK 05 — аналитика](TASK_05_ANALYTICS_CACHE.md) и [TASK 06 — источники](TASK_06_SOURCES.md). Общий порядок и результаты приёмки — [roadmap](ROADMAP_TASKS.md) и [TASK.md](TASK.md).
