> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 03 — PostgreSQL и persisted jobs

Статус: **выполнено**.

## Проблема и результат

Создан Infrastructure.Persistence: EF Core/Npgsql, все 10 прикладных таблиц дизайна, InitialPersistence migration и deploy.sql, каталог, очередь, ingestion, snapshot storage и cleanup. API и workers не применяют миграции автоматически.

## Критерии приёмки и чек-лист

- [x] Утвердить retention. Пользователь выбрал 45 суток от первого сохранения, без продления; expiry > now для видимости, expiry <= now для удаления. Проверены UTC, DB CHECK 1080 hours и неизменность timestamps.
- [x] Реализовать схему. Миграция применена к новой локальной PostgreSQL 17.11. Тесты проверяют 10 таблиц, повторное применение, ограничения и expiry дочерних строк; pending-model check успешен.
- [x] Реализовать очередь и ingestion. SKIP LOCKED claim, lease/recovery/fencing, ограниченные попытки, checkpoints, SHA256 semantic identity. Конфликт не перезаписывает факт; ingestion либо snapshot сохраняются атомарно с завершением задания.
- [x] Проверить реальный PostgreSQL. Основная группа PersistenceTests — 24 успешных теста: конкурентные claims/duplicates, recovery, stale owner, retry budget, conflict rollback, cutoff и cleanup строк возраста 46 суток во всех таблицах, metadata expiry при свежих наблюдениях, страницы каталога.
- [x] Закрыть гонку row lock. Четыре регрессии задерживают renew, complete, ingestion и snapshot блокировкой до истечения lease. Проверка clock_timestamp() после получения блокировки отклоняет прежнего владельца и откатывает записи.
- [x] Исправить EF-запросы. Неподдерживаемые проекции заменены выполняемыми DISTINCT ON и MemberInit; PostgreSQL-проверки прошли. EF Relational выровнен до 10.0.10.

## Проверки и зависимости

Финальный Persistence.Tests содержит 49 успешных тестов: 24 основных, 4 чтения аналитики, 5 HTTP pipeline и 16 внешнего ingestion/чтения. Полный solution: 290 passed, 0 failed, 0 skipped; сборка без предупреждений, аудит пакетов без известных уязвимостей.

Тесты создают и удаляют только собственные trends_test_GUID. Прикладная dev DB подготовлена отдельной управляемой командой; автоматического production deployment нет. Зависимость — [Foundation](TASK_02_FOUNDATION.md); потребители — [Roblox](TASK_04_ROBLOX.md), [аналитика](TASK_05_ANALYTICS_CACHE.md), [экспорт](TASK_07_EXPORT.md). Общий порядок — [roadmap](ROADMAP_TASKS.md). Проверки процессов и кэша описаны в [приёмке](TASK_08_ACCEPTANCE.md).
