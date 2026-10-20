# Windows-поставка backend

Статус 2026-10-20: после native parity gate Task 73 из backend удалены web assets и дубликат клиента. Серверные build/run команды и чистая self-contained win-x64 поставка проверены; результаты runtime-приёмки и оставшиеся внешние gates фиксируются в [отчёте](reports/2026-10-20-api-only-cutover.md).

`Build.cmd` собирает `RobloxTrendsWebApi.sln`. `Run.cmd` запускает loopback API. Native UI собирается и запускается в соседнем `Roblox-Trends-WinForms`; этот backend не собирает Desktop и не открывает браузер.

Разработчик с .NET 10 SDK запускает `Build-Release.cmd`. Новый output по умолчанию — `artifacts/RobloxTrends-backend-win-x64`; существующая папка не перезаписывается, другой новый путь можно передать первым аргументом. Скрипт публикует self-contained win-x64 API/worker, копирует schema и backend README, затем запускает `scripts/Test-BackendPackage.ps1`.

```text
RobloxTrends-backend-win-x64/
  README.md
  app/api/RobloxTrendsWebApi.exe
  app/worker/Roblox.Trends.Worker.exe
  db/deploy.sql
```

В пакете нет browser launcher, Desktop, backend source и инструментов сборки. Publish boundary отвергает HTML/JS/CSS, `wwwroot`, WinForms assemblies и прежний `RobloxTrendsLauncher.exe`/`RobloxTrends.exe`. Сам опубликованный API/worker не требует SDK, Go или Node. PowerShell используется только разработчиком для проверки пакета.

Порядок подготовки PostgreSQL, серверная конфигурация и запуск ролей описаны в [RELEASE_README](RELEASE_README.md). Само построение пакета не применяет SQL и не запускает providers. Данные PostgreSQL находятся вне каталога релиза.

Прежний Go source остаётся серверной оркестрацией API и workers, но его browser-open удалён. Он не включается в новую поставку как непроверенный старый binary. Пересборка Go требует установленного Go 1.23+; в текущей среде compiler не обнаружен, Go build/tests не подтверждены.

Исторический browser release сохранён в Git. Возврат к нему требует отдельной checkout совместимой проверенной версии, а не восстановления старого launcher поверх новой папки. Откат UI не является автоматическим откатом схемы или данных.
