> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 06 — Дополнительные источники

## Проблема и ожидаемый результат

Исходно внешние сигналы не собирались. Локальный этап должен предоставить отдельные адаптеры YouTube, TikTok, Google Trends и Wordstat, честные capabilities, изолированные collection-процессы, сохранение внешних наблюдений и чтение через REST API.

## Статус и границы приёмки

Статус на 2026-10-18: **локальный этап выполнен**. Реализован YouTube pipeline и явные manual-адаптеры остальных источников. Авторизованный live-доступ и использование внешних сигналов в рейтингах пока не приняты. Запуск и API описаны в [README](../README.md).

## Выполнено и проверено

- [x] Проверить официальные каналы и ограничения. Реализация YouTube сверена с Data API `videos.list`/`search.list`; отсутствие credentials и ошибки доступа отражаются явно. Для Google Trends/TikTok/Wordstat не предполагается, что публичная веб-страница разрешает автоматический сбор.
- [x] Создать отдельные adapter-проекты. [YouTube](../src/Roblox.Trends.Adapters.YouTube), [TikTok](../src/Roblox.Trends.Adapters.TikTok), [Google Trends](../src/Roblox.Trends.Adapters.GoogleTrends), [Wordstat](../src/Roblox.Trends.Adapters.Wordstat) реализуют общий application-порт. Три последних возвращают `manual` с причиной `permitted_automatic_access_not_configured`, без сетевых обходов и фиктивных измерений.
- [x] Реализовать YouTube discovery/collection по Video IDs и ограниченному поиску. Ключ поступает из `Sources__YouTube__ApiKey`; его заголовок скрыт из HTTP-логирования. Метаданные, действительные метрики, provenance, UTC и собственные unit/scale сохраняются без подстановки нулей. Fake HTTP проверил payload, квоты/ошибки, ограничения и отмену; реальный YouTube не вызывался.
- [x] Подключить persisted external collection jobs. Источник запускается отдельным collection-процессом с `-SourceId youtube`. Job/result сохраняются с lease fence, semantic identity и retention; повтор не создаёт дубликаты. При отсутствии ключа в API запрос отклоняется с `503` до enqueue; отсутствие ключа только у worker заканчивается диагностикой сохранённого job.
- [x] Сохранять внешние сущности и читать source-filtered observations. PostgreSQL-тесты подтвердили metadata/observations, пагинацию, фильтр external ID, live retention и изоляцию разных source IDs. Маршруты: `POST /api/v1/sources/youtube/collections`, `GET /api/v1/sources/collection/jobs/{jobId}`, `GET /api/v1/sources/{sourceId}/observations`.
- [x] Проверить изоляцию локальных процессов. [Process recovery](../scripts/Test-ProcessRecovery.ps1) подтвердил независимость analysis-процесса от падения процесса источника; тесты адаптеров проверили ошибки отдельных источников. Это не утверждение о проверке всех провайдеров с реальными credentials.

## Что не выполнено для полного дизайна

- [ ] Выполнить авторизованные live-запросы YouTube и подтвердить реальные доступы/квоты пользовательского проекта. Ключ не предоставлен; fake HTTP и PostgreSQL-тесты не заменяют эту проверку.
- [ ] Подключить разрешённые автоматические каналы TikTok, Google Trends и Wordstat. Их доступы, одобрения и quota policy не настроены; `manual` является корректным текущим состоянием, а не завершённой автоматической интеграцией.
- [x] Последующая [TASK 10](TASK_10_CONTENT_CLASSIFICATION.md) реализовала предложения video → game, ручное решение, relatedVideos и accepted классификации с evidence во входах снимка.
- [ ] Определить независимых авторов и внешние аналитические компоненты. Наличие подтверждённой связи не превращает raw views в YouTube activity; такие формулы ещё не заданы.
- [ ] Проверить классификацию механик/тем на репрезентативной размеченной выборке. Базовый workflow TASK 10 реализован, экспертная приёмка качества ещё не выполнена. Временные когорты/baseline реализованы [TASK 09](TASK_09_TEMPORAL_ANALYTICS.md); калибровка, thresholds и confidence остаются открытыми в [TASK 05](TASK_05_ANALYTICS_CACHE.md).

## Проверки и сохранённый прогресс

[YouTube adapter tests](../tests/Roblox.Trends.Tests/YouTubeAdapterTests.cs) и [source tests](../tests/Roblox.Trends.Tests/SourceAdapterTests.cs) прошли через fake HTTP без расхода пользовательской квоты. [ExternalCollectionTests](../tests/Roblox.Trends.Persistence.Tests/ExternalCollectionTests.cs) прошли на реальном PostgreSQL в собственной временной БД; проверены ingestion, jobs, source-filtered чтение, retention и ошибки. Реальных запросов YouTube/Drive эти тесты не выполняют.

Итоговый solution-прогон: **290 passed, 0 failed, 0 skipped** — 184 general, 49 persistence, 25 cache, 32 export. Сборка — без предупреждений и ошибок; NuGet audit всех 19 проектов чист. Повторный smoke добавленных source-маршрутов ещё выполняется в рамках [TASK 08](TASK_08_ACCEPTANCE.md); он не отмечен здесь как пройденный заранее.

Код и проверенные контракты сохранены. Точка продолжения — авторизованная live-приёмка, новые разрешённые интеграции и подтверждённая классификация/связь внешних фактов с играми.

## Связи и условие перехода

Основа выполнения и изоляции — [TASK 04](TASK_04_ROBLOX.md), хранение и leases — [TASK 03](TASK_03_PERSISTENCE_JOBS.md). Разработка внешних источников допускается параллельно [TASK 05](TASK_05_ANALYTICS_CACHE.md), но включение сигналов в рейтинг требует реального сопоставления с играми. Итоговая локальная приёмка — [TASK 08](TASK_08_ACCEPTANCE.md); общий порядок — [roadmap](ROADMAP_TASKS.md), сводка — [TASK.md](TASK.md).


Уточнение после этого исторического этапа: [TASK 11](TASK_11_EXTERNAL_INDICATORS.md) реализовала четыре согласованных YouTube-индикатора, metadata/as-of и evidence в snapshots/JSON/CSV. Прежние счётчики и ограничения выше отражают состояние именно этого этапа; актуальная локальная проверка — 502 теста. Search-компоненты, прочие формулы, пороги/confidence, реальные внешние доступы и экспертная оценка остаются открытыми.


Последующее уточнение: [TASK 13](TASK_13_GOOGLE_TRENDS_IMPORT.md) добавила отдельный ручной CSV-импорт Google Trends с контекстом и manual_reported batch. Это не автоматический source adapter и пока не использование search в рейтингах; прежние ограничения внешнего доступа сохраняются.
