> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# Task 57 — Scheduler API Controls

**Статус:** программная реализация подготовлена, приёмка открыта.

## Цель
WinForms или другой клиент может читать и изменять общее для API и Worker состояние планирования, не управляя процессами и не стирая очередь.

## Приёмка
- [x] Управление через PostgreSQL (таблица `scheduler_control`) переживает restart; optimistic revision и атомарный UPDATE реализованы в `PostgresSchedulerControl`.
- [x] Независимые переключатели: Charts Discovery, Charts measurements, Candidate monitoring, catalog maintenance. Worker считывает их на каждом scheduler tick; прежний API планирования сохранён через перегрузку.
- [x] Read GET + защищённый токеном PUT `/api/v1/monitoring/scheduler/control`, fail-closed при отсутствии токена. Токен не хранится в БД.
- [x] Аддитивная EF-миграция + deploy.sql.
- [x] Написан PostgreSQL regression test на восстановление и conflict.
- [ ] .NET 10 Release build и PostgreSQL-тесты на Windows не запущены в данной среде (SDK/PG недоступны).
- [ ] Проверить реальное ручное переключение и возврат settings на локальном окружении с уже работающим Scheduler.

**Семантика:** пауза запрещает только постановку **новых** заданий. Очередь, running jobs и History не отменяются. Candidate monitoring дополнительно ограничивается флагом `Worker:EnableCatalogMonitoring`. `SchedulerControl:WriteToken` (минимум 24 символа) нужно задавать извне через секреты / `SchedulerControl__WriteToken`; не коммитить. Обязательно применять миграцию до запуска обновлённого Worker.

**Зависимости:** Task 48 — существующий автоматический мониторинг, Task 58 — независимое будущие включение live discovery.
