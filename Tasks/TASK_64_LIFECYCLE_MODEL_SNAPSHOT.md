> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# Task 64 — согласование lifecycle EF-модели и snapshot

**Статус: выполнено (2026-10-20).**

## Проблема и ожидаемый результат

В [Task 63](TASK_63_TEST_BUILD_COMPATIBILITY.md) сборка исправлена, но 14 PostgreSQL-тестов остановлены в fixture с PendingModelChangesWarning. TrendLifecycleCaptureRow есть в TrendsDbContext и SQL-миграции, но отсутствует в snapshot. Bounds constraint и SQL-имена lifecycle-индексов не отражены в EF mapping. Требуется согласовать метаданные с уже существующим DDL без повторного создания таблицы и подтвердить запуск тестов.

## Критерии и чек-лист

- [x] Сопоставить модель, snapshot и SQL: отсутствие lifecycle entity подтверждено, поля description/evidence уже присутствуют; исходный PostgreSQL-сбой сохранён в Task 63.
- [x] Добавить регрессионную проверку snapshot и проверить красный результат до исправления: ModelSnapshotTests падает с Expected False / Actual True; model-before.trx в artifacts/verification/task64. `dotnet-ef migrations has-pending-model-changes` также завершился кодом 1.
- [x] Согласовать lifecycle mapping и сгенерировать актуальный snapshot, не добавляя дублирующий DDL: добавлены bounds, SQL-имена обоих индексов и PK; snapshot сгенерирован EF. Временные scaffold migrations удалены после сравнения с существующим DDL. EF-проверка теперь код 0, no changes.
- [x] Проверить отсутствие pending changes, Release-сборку и PostgreSQL-тесты на временных БД: EF код 0 / no changes; окончательная сборка 0 ошибок/предупреждений; полный прогон 993/993, без ошибок/пропусков (Persistence 194, general 722, Cache 25, Export 52).
- [x] Выполнить независимый review, проверить diff/ссылки и обновить документы по фактическим результатам: reviews model/snapshot, batch seeds и runtime/test-fixture правок без замечаний; git diff --check и локальные ссылки прошли; TASK.md, roadmap, Task 63 и BACKLOG.md согласованы. [Отчёт](../reports/2026-10-20-task64-model-snapshot-and-tests.md).

## Границы, связи и порядок

Продолжение [Task 63](TASK_63_TEST_BUILD_COMPATIBILITY.md), реализация lifecycle из [Task 20](TASK_20_MECHANIC_MONITORING.md), тестовое окружение [Task 60](TASK_60_POSTGRES_TEST_STARTUP.md). Порядок: red regression → mapping/snapshot → проверки → итог. Нового roadmap для одной последовательной задачи не требуется. Прежние задачи и их история сохраняются.

Исторические SQL-миграции, прикладные БД, live Roblox и deployment не меняются. Проверки применяют миграции только в disposable БД штатного fixture. PendingModelChangesWarning не подавляется. Новое внешнее schema-развёртывание не входит в поручение.

После снятия общего блокера полный прогон выявил ранее скрытые ошибки того же непроверенного среза: nullable description вызывал 42P08 в metadata upsert; cache DI-тест не регистрировал новую IConfiguration-зависимость; growth fixtures читали данные на asOfUtc до их persistence. Выполнены минимальные правки с сохранением assertions и production-контрактов. Изолированный capacity seed 50 001 строки подтвердил timeout 30s после появления event trigger; четыре seed места (шесть случаев) переведены на autocommit batches по 1000 с сохранением полного набора и проверкой inserted count. Triggers и timeout не менялись. Это не приёмка новых продуктовых функций и не доказательство производительности крупных production-транзакций.

## Проверки и точка продолжения

Для воспроизводимой генерации snapshot локально в artifacts/verification/task64/tools установлен dotnet-ef 10.0.10, соответствующий EF Core проекта; глобальные инструменты не менялись. Команды, red/green результаты и ограничения перечислены в [отчёте](../reports/2026-10-20-task64-model-snapshot-and-tests.md). Окончательная Release-сборка прошла: 0 ошибок/предупреждений. Полный `dotnet test RobloxTrendsWebApi.sln -c Release --no-build --no-restore --nologo --logger trx --results-directory artifacts/verification/task64/verified` завершился кодом 0: 993/993, без пропусков; PostgreSQL-набор 194/194, примерно 1 мин 53 с. Текущая задача завершена, оставшихся исправлений по обнаруженным сбоям нет; product/live/deploy acceptance прежних задач остаётся отдельной.
