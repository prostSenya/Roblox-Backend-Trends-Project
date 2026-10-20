> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 05 — Аналитика и Redis

## Проблема и ожидаемый результат

Исходно отсутствовали объяснимые snapshots, детерминированные расчёты и кэш. Локальный этап должен сохранять версионированный результат по согласованной начальной статистической политике и обеспечивать Redis cache-aside без обхода retention.

## Статус и границы приёмки

Статус на 2026-10-18: **локальный этап выполнен**. Работает объяснимый snapshot pipeline; полноценная модель рейтинга и реальная эксплуатационная проверка Redis ещё не завершены. Принятые решения и ограничения — [ADR-0003/0004](../.agents/references/ARCHITECTURE_LOG.md), поведение локального приложения — [README](../README.md).

Записи ниже описывают первоначальный этап v1. Следующий этап [TASK 09](TASK_09_TEMPORAL_ANALYTICS.md) вводит `v2-windowed-minmax`: текущие точки до 15 минут, ближайший недельный baseline ±15 минут, вспомогательную Visits history, фактические endpoints/duration в JSON/CSV и отдельную velocity normalization. Старые снимки сохраняются. Оставшийся ниже пункт о точных окнах заменяется результатами TASK 09; проверка допусков на репрезентативных данных остаётся открытой.

## Выполнено и проверено

- [x] Зафиксировать начальную статистическую политику. `v1-minmax` нормализует только сопоставимые source/metric/unit/window/region/language. Единственный или постоянный cohort даёт `null`; отсутствующие компоненты не заменяются нулём и не перераспределяют веса. Численные пороги фаз и confidence не выдумываются.
- [x] Реализовать [чистую аналитику](../src/Roblox.Trends.Domain/Analytics) и [snapshot builder](../src/Roblox.Trends.Infrastructure.Analysis/AnalysisSnapshotBuilder.cs). Сырые несопоставимые шкалы не складываются; DTO содержит фактические nullable-метрики, версию алгоритма, объяснения и причины недостатка данных. Domain/builder-тесты подтвердили воспроизводимость, decimal-границы, пропуски и сравнимость окон.
- [x] Сохранять immutable snapshots и их входные данные. PostgreSQL reader выбирает согласованный входной набор; snapshot хранит request, период, algorithm parameters и provenance/Explanation. Expiry ограничен ближайшим сроком входных данных, а job и результат завершаются под lease fence.
- [x] Проверить восстановление analysis-процесса. [Process recovery](../scripts/Test-ProcessRecovery.ps1) фактическим завершением и повторным запуском worker подтвердил `attempt=2`, один сохранённый snapshot и независимость анализа от падения процесса источника.
- [x] Реализовать [Redis decorator](../src/Roblox.Trends.Infrastructure.Cache/RedisSnapshotStore.cs). Перед cache hit PostgreSQL-проекция через global retention filter проверяет фактический `ExpiresAtUtc`; `CreatedAtUtc + 45 дней` не используется как замена этой проверке. TTL/envelope expiry ограничены 30 секундами и сроком строки, payload — 1 MiB, тяжёлый fallback — восемью одновременными чтениями. Ошибка БД не маскируется кэшем.
- [x] Проверить кэш через ресурсный fake backend. **25 cache-тестов прошли**: visibility, cutoff во время I/O, TTL, corrupt/oversized payload, Explanation/decimal, ошибки, cancellation, инвалидация после сохранения, DI composition и общий fallback limiter. Эта отметка не означает проверки настоящего Redis.

## Что не выполнено для полного дизайна

- [ ] Проверить настоящий Redis: подключение, операции, фактические TTL/eviction, отказ и восстановление. Redis локально не поднимался; необходимо выполнить отдельную integration-приёмку на разрешённом экземпляре.
- [x] Последующий этап закрыл базовое выравнивание и baseline: [TASK 09](TASK_09_TEMPORAL_ANALYTICS.md), v2, подтверждённый пользователем допуск 15 минут, nearest observed без интерполяции и support history. Первоначальная точная временная семантика v1 заменена только для новых снимков.
- [ ] Откалибровать начальные допуски на репрезентативных данных. Пограничные и PostgreSQL-тесты TASK 09 проверяют реализацию правил, но не доказывают качество промышленного рейтинга.
- [ ] Определить численные thresholds фаз и формулу confidence, а также правила acceleration, competition и freshness. Пока снимки консервативно возвращают `phase=insufficient_history`, `confidence=low`; это явное ограничение, а не проверенная динамическая классификация трендов.
- [x] Последующая [TASK 10](TASK_10_CONTENT_CLASSIFICATION.md) реализовала предложения video → game и mechanic/theme, review, accepted-only каталог и классификационный provenance снимка.
- [ ] Проверить качество классификации на репрезентативной размеченной выборке и определить внешние индикаторы. Синтетические тесты правил и подтверждённая связь сами по себе не определяют YouTube activity или качество полного рейтинга.

## Проверки и сохранённый прогресс

[AnalyticsTests](../tests/Roblox.Trends.Tests/AnalyticsTests.cs), [AnalysisSnapshotTests](../tests/Roblox.Trends.Tests/AnalysisSnapshotTests.cs), [PostgreSQL reader tests](../tests/Roblox.Trends.Persistence.Tests/AnalysisReaderTests.cs) и [cache tests](../tests/Roblox.Trends.Cache.Tests/RedisSnapshotStoreTests.cs) прошли в составе локальных проверок. HTTP pipeline подтвердил создание analysis job и чтение готового snapshot; process recovery дополнительно проверил реальный restart worker.

Итоговый solution-прогон: **290 passed, 0 failed, 0 skipped** — 184 general, 49 persistence, 25 cache, 32 export. Сборка — без предупреждений и ошибок; аудит NuGet всех 19 проектов чист. Повторный smoke новых API-маршрутов остаётся частью [TASK 08](TASK_08_ACCEPTANCE.md); его результат здесь не предвосхищается.

Код, параметры начального алгоритма и объяснения сохранены. Точка продолжения — реальные Redis-проверки и отдельные продуктовые решения о временных когортах, thresholds/confidence и внешних компонентах. Непроверенные критерии отмечены выше `[ ]`.

## Связи и условие перехода

Проверенный входной поток — [TASK 04 — Roblox](TASK_04_ROBLOX.md); внешние источники развиваются параллельно в [TASK 06](TASK_06_SOURCES.md). Сохранённый snapshot является отчётом для [TASK 07 — экспорт](TASK_07_EXPORT.md), который локально реализован. Общий порядок и приёмка — [roadmap](ROADMAP_TASKS.md), [TASK.md](TASK.md), [TASK 08](TASK_08_ACCEPTANCE.md).


Уточнение после этого исторического этапа: [TASK 11](TASK_11_EXTERNAL_INDICATORS.md) реализовала четыре согласованных YouTube-индикатора, metadata/as-of и evidence в snapshots/JSON/CSV. Прежние счётчики и ограничения выше отражают состояние именно этого этапа; актуальная локальная проверка — 502 теста. Search-компоненты, прочие формулы, пороги/confidence, реальные внешние доступы и экспертная оценка остаются открытыми.
