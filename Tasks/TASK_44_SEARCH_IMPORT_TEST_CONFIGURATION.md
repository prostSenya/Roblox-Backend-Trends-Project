> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# Task 44 — IConfiguration в composition-тесте

Статус: выполнено, 2026-10-19.

## Проблема и ожидаемый результат

`SearchImportRegistrationsResolveParserAndStoreWithoutOpeningDatabase` падает при `ValidateOnBuild`: `RobloxSharedBudgetHandler` требует `IConfiguration`, отсутствующий в тестовом контейнере. Зарегистрировать передаваемую конфигурацию как singleton `IConfiguration` и сохранить строгую проверку DI.

## Критерии приёмки и проверки

- [x] В тесте объявлен `IConfiguration configuration`, зарегистрирован через `AddSingleton(configuration)` и передан в `AddTrendSources`. `ValidateOnBuild` и `ValidateScopes` оставлены включёнными; production-код не менялся.
- [x] До правки основной агент воспроизвёл точную ошибку фильтрованным запуском теста: 1 тест, 1 ошибка разрешения `IConfiguration`.
- [x] Исходная команда `dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj -c Release --nologo` завершилась с кодом 0: 717 пройдено, 0 ошибок, 0 пропущено; длительность тестов 10 с. Существующее предупреждение xUnit2031 в RobloxGenreDiscoveryTests.cs:62 остаётся вне объёма правки.
- [x] Diff проверен: только объявление конфигурации, её регистрация и передача в AddTrendSources. Итог зафиксирован в TASK.md / BACKLOG.md.

## Связи и границы

Связана с [Task 41](TASK_41_SHARED_ROBLOX_BUDGET_AND_QUALIFICATION.md): конструктор общего budget handler добавил зависимость от конфигурации, уже предоставляемую стандартным host, но отсутствующую в ручном тестовом контейнере. Успех этого теста не закрывает функциональную/БД/live-приёмку Task 41.

Новые тесты не добавлялись: существующий composition-тест непосредственно проверяет ошибочный сценарий. Отдельные PostgreSQL-проекты, live-сервисы, deployment и очистка БД не запускались. Оставшихся действий по замене нет.
