> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# Task 49 — приёмка автоматического мониторинга

Статус: выполнена приёмка запуска и первых реальных измерений, 2026-10-19. Многодневная live-валидация роста остаётся открытой.

Ожидается рабочий локальный процесс scheduler, новые collection jobs и реальные свежие наблюдения, доступные через API истории. Включение сбора всего живого каталога не означает мгновенной оценки роста: действуют ограничители очереди, шестичасовые измерения и требования достаточности данных.

- [x] Исходный API ready; Charts tracked/pending=0, latestSuccessful=null; qualification unknown=513, genreCandidates=466. Запущены только release API/collection под старым лаунчером.
- [x] Go tests/сборка из [47](TASK_47_AUTOMATIC_MONITORING_RUNTIME.md) и 190/190 PostgreSQL из [48](TASK_48_AUTOMATIC_MONITORING_PIPELINE.md) пройдены. Публикация нового self-contained пакета запущена в artifacts/verification/task49-release; работающий release пока не менялся.
- [x] Первая команда перезапуска отклонена automatic approval review (blocked by policy без подробностей). После явного согласия пользователя остановлен только проверенный owner прежнего release и его API/collection; создан rollback бинарников, обновлён release. Новый owner28456: API11408, collection25424, scheduler18216, cleanup7164. Выбрана прежняя native БД5432, каталог сохранён; схема была актуальной.
- [x] Подтверждены все4 роли и ready API. Первый tick создал152 Charts+8 candidate measurement jobs. Автоматический discovery увеличил каталог513→542. Снимок20:24:59 UTC+05:00:15 completed measurements,45 реальных CCU/Visits/favorites наблюдений,145 pending,0 failed. API истории вернул сохранённые реальные CCU и Visits; candidate schedulerEnabled=true.
- [x] Повторный пятиминутный tick выполнен: 163 tracked, добавлены 11 новых Charts и 8 candidate jobs; всего 179 collection jobs на 179 разных Universe IDs. Снимок 20:28:38 UTC+05:00: 58 completed, 121 pending, 0 failed, 174 наблюдения по 58 играм. Мониторинг оставлен работающим в фоне.
- [x] Фактические результаты, разрешение на перезапуск, ограничения, TRX/JSON/логи и rollback сохранены в [отчёте](../reports/2026-10-19-automatic-monitoring.md), TASK.md и BACKLOG.md. Дальнейшее накопление истории выполняет запущенное приложение.

Связи: [roadmap](ARCHIVE_ROADMAP_BEFORE_AUDIT_2026_10_20.md#automatic-monitoring-acceptance), прежние [18](TASK_18_LOCAL_MONITORING.md)/[41](TASK_41_SHARED_ROBLOX_BUDGET_AND_QUALIFICATION.md). Полную шестичасовую/многодневную live-историю нельзя объявлять проверенной по одному запуску; таймеры будущего доказаны отдельно автоматизированным тестом. Не выполнять удалённый deployment, массовые новые источники или искусственный backfill.
