> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# Task 61 — Минимальная основа отдельного WinForms-проекта

Дата: 2026-10-20. **Статус: выполнено в пределах минимальной основы.** Пользователь поручил создать отдельный проект и настроить минимальную базу для дальнейшей разработки.

## Результат и границы

Отдельный исходный проект `E:/Git/Roblox-Trends-WinForms`, .NET 10 / WinForms, минимальный MVP, DI/configuration/logging/HttpClient, воспроизводимая сборка и инструкция запуска. Код клиента не добавляется в backend solution. Новые API, бизнес-экраны, управление backend-процессами и полная миграция в этот срез не входят.

## Критерии и чек-лист

- [x] Создать отдельные solution/project, SDK/configuration и зависимости. `E:/Git/Roblox-Trends-WinForms`, отдельный локальный Git с веткой `codex/winforms-foundation` без коммитов/remote, solution `.slnx`, .NET 10 / SDK 10.0.402; Microsoft.Extensions.Hosting/Http 10.0.13, lock file, nullable/warnings-as-errors и настройки профиля. Backend-исходников и ссылок на его solution нет.
- [x] Добавить native форму, View/Presenter и composition root. `MainForm` + `IMainView`/`MainPresenter`, STA message loop, DI scope и shutdown host; выбранный профиль виден с текстом «Соединение не установлено». HTTP-клиент зарегистрирован без сетевых запросов. Это host сервисов UI, не process host TASK 38.
- [x] Проверить locked restore, Release build и создание/закрытие реального окна. Restore успешен; `Build.cmd` завершился с кодом 0, 0 warnings/errors. Win32 smoke нашёл окно «Roblox Trends» в отдельном процессе, запущенном со working directory `E:/Git`, отправил WM_CLOSE, дождался выхода с кодом 0.
- [x] Зафиксировать инструкции и согласовать статусы 33–35, roadmap и backlog. В клиенте добавлены README, AGENTS, Run.cmd и Build.cmd; backend-документы отражают только фактически принятый стартовый срез.

## Связи

Это стартовый срез [34](TASK_34_WINFORMS_CONTRACTS.md)/[35](TASK_35_WINFORMS_SHELL.md) под [33](TASK_33_WINFORMS_MIGRATION.md), не их полная приёмка. Contracts будет передаваться версионированным пакетом из существующего backend-проекта; пока DTO/вызовов нет, пакет не подключается. Полная приёмка остаётся в [39](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md).

## Проверки и продолжение

SDK 10.0.402 и WindowsDesktop runtime 10.0.13 установлены. `dotnet restore --locked-mode`, Release build и Build.cmd успешны. Native startup/close smoke успешен (exit 0); hidden launch потребовал EnumWindows вместо Process.MainWindowHandle, который не находит скрытое окно. Независимая read-only проверка кода — без существенных замечаний. Юнит-тесты расположения контролов не добавлялись; DPI/keyboard/visual/API/БД/auth и полный продукт не проверялись и не входят в этот срез. Backend production-код и процессы не менялись. Следующий шаг — Contracts-пакет и первый API-сценарий по 34/36, визуальная система по 35.

Клиентские инструкции: [README](../README.md). Сборка и запуск из папки клиента: `Build.cmd`, `Run.cmd`.
