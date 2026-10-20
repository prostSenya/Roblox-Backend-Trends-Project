> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# Task 43 — импорт JsonException для worker

Статус: выполнено, 2026-10-19.

## Проблема и результат

Публикация worker останавливается с CS0103: `JsonException` в `TrendWorker.cs` не разрешается без импорта `System.Text.Json`. Добавить импорт и подтвердить публикацию worker с параметрами Windows release-скрипта. Изменения логики не требуются.

## Критерии приёмки

- [x] В `TrendWorker.cs` добавлен `using System.Text.Json;`; обработка исключений сохранена.
- [x] Публикация Release / win-x64 / self-contained / single-file завершилась с кодом 0; ошибок и предупреждений в выводе нет. Артефакты созданы в `artifacts/verification/task43-worker`.
- [x] Итог проверки отражён в TASK.md и BACKLOG.md. Независимая проверка подтвердила достаточность импорта и соответствие параметров публикации шагу 2 Build-Release.cmd.

## Связи и проверки

Продолжение [Task 42](TASK_42_BUILD_VARIABLE_NAMES.md): ошибки двух библиотек устранены и API собран, теперь исправляется ошибка отдельного worker-проекта. Связана с [Task 41](TASK_41_SHARED_ROBLOX_BUDGET_AND_QUALIFICATION.md), чья функциональная приёмка остаётся открытой.

Проверка — `dotnet publish src/Roblox.Trends.Worker/Roblox.Trends.Worker.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -o artifacts/verification/task43-worker`.

Команда проверки выполнена успешно. Новые тесты для одного импорта не добавлялись; приложение не запускалось, БД и внешние сервисы не затрагивались. Оставшихся действий по этому исправлению нет; полный четырёхшаговый release-скрипт не запускался.
