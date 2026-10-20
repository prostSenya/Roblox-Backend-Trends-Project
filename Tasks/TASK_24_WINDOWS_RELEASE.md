> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 24 — Windows release без копирования исходного репозитория

**План перехода 2026-10-19:** текущий browser/Go release ниже остаётся фактической реализацией с открытыми проверками. Новый основной UI — [WinForms 33](TASK_33_WINFORMS_MIGRATION.md); [38](TASK_38_WINFORMS_RUNTIME_RELEASE.md) меняет entry point и lifetime host/набор workers, [39](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md) принимает пакет и переключение. Сейчас launcher/bundle не менялись. ADR-0013 сохраняется историей текущего release; его приёмка не доказывает готовность native-клиента.

**Статус:** реализация подготовлена, приёмка опубликованного .NET дистрибутива на Windows **ожидается**.

## Проблема и результат

Прежний однокнопочный запуск требовал `.sln`, исходники и .NET SDK на машине пользователя, собирал проект при каждом старте и использовал development pipeline. Пользователь потребовал вариант ближе к production, без второй копии проекта.

Новая схема: единственный source repository → `Build-Release.cmd` → `artifacts/RobloxTrends-win-x64/` (только self-contained бинарники API/worker, локальный UI, скрипт миграций, EXE-лаунчер). Постоянные секреты и PostgreSQL вне release-дистрибутива. Запуск `RobloxTrends.exe` без PowerShell/SDK исходников.

## Критерии

- [x] **Разделение source/release.** Публикация API/worker через `dotnet publish` из текущего репозитория. Не копируются `.cs`, `.csproj`, `.sln`, тесты; `artifacts/` исключён из Git. Проверено чтением скрипта. Реальный publish на Windows ещё необходим.
- [x] **Launcher без разработки на клиенте.** Снят `dotnet build` и проверка `.sln`/SDK; запускаются `app/api/*.exe` и `app/worker/*.exe` из release layout с Windows Job Object. Отсутствующий runtime bundle отбраковывается до работы с БД. Go unit tests прошли (4 теста), Windows x64 cross-compile успешен.
- [x] **Локальная безопасность.** Production-приложение с явно переданным флагом `RobloxTrends:LocalDesktop` использует loopback-only `127.0.0.1:5167`, обслуживает UI без HTTPS redirect для localhost. Внешний production-host сохраняет HSTS/HTTPS и не раздаёт тестовый UI. Код изменён; реальная проверка на Windows не выполнена.
- [x] **PostgreSQL / отдельные данные.** Настройка подключения остаётся в `%LOCALAPPDATA%`, DB-служба не упакована в release. Idempotent `deploy.sql` копируется в bundle и выполняется до запуска процессов по прежнему контролируемому сценарию. Пароль не включён в дистрибутив.
- [ ] **Обязательная локальная приёмка:** double-click `Build-Release.cmd`; сборка без ошибок; выполнить `RobloxTrends.exe`, создать run через UI, проверить запись SQL, остановить, перезапустить и убедиться, что run сохранился; затем проверить логи ошибок и закрытие процессов.
- [ ] **Дистрибуция вне локального теста:** code signing, MSI/MSIX, auto-updates, installer/bootstrap PostgreSQL, резервное копирование перед migrations и дистанционная авторизация не реализованы. Это не считается условием тестового релиза Task 17, но обязательно для публичного продукта.

## Связи

[TASK 17](TASK_17_ROBLOX_CHARTS_DISCOVERY.md) — релиз нужен для живой повторной проверки; [18](TASK_18_LOCAL_MONITORING.md) — будущая автоматизация сбора; [WinForms 33](TASK_33_WINFORMS_MIGRATION.md) — полноценный UI отдельно, новый runtime/release — [38](TASK_38_WINFORMS_RUNTIME_RELEASE.md), переключение — [39](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md). TASK 21 заменён. [README](../ONE_CLICK_README.md) — схема текущей публикации, [RELEASE README](../RELEASE_README.md) — настройка для конечного пользователя. Существующий release-блок независим от реализации мониторинга, но не означает его выполнение.

## Проверено

- `go test ./...` из `tools/launcher` — pass.
- `GOOS=windows GOARCH=amd64 CGO_ENABLED=0 go build` — успешная сборка EXE.
- Чтение/структурная проверка release layout и согласование copy-путей — выполнены.
- .NET 10 SDK, PostgreSQL и Windows отсутствуют в окружении редактирования: самостоятельный `dotnet publish` и live UI/DB не выполнены, ожидается прогон у пользователя.

## Дополнение: подтверждённый smoke основного release (18.10.2026)

По скриншотам пользователя EXE запустил API, worker и browser discovery-lab, PostgreSQL стала ready. Два live-run завершились `completed`, COUNT в PostgreSQL сменился 1 → 2, данные первого run читались после перезапуска. Эти наблюдения подтверждают основной рабочий путь Windows release; отдельного подтверждения полного CI build/negative tests, корректного завершения worker-процессов и новой версии экрана Task 25 ещё нет.
