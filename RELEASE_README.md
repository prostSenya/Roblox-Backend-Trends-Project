# Roblox Trends backend — Windows win-x64

Статус 2026-10-20: API-only source cutover выполнен после native parity; чистая self-contained win-x64 публикация и проверка package boundary прошли по Task 73. UI находится в отдельном WinForms-проекте. Сборка не является production deployment или многодневной provider-приёмкой.

Поставка содержит self-contained API и worker, managed `db/deploy.sql` и эту инструкцию. Она не открывает браузер, не запускает WinForms и не требует .NET SDK, Go или Node на серверной машине.

## Подготовка PostgreSQL

Используйте существующую настроенную PostgreSQL 17 и прикладную базу. Задайте `ConnectionStrings__Trends` вне Git для каждого серверного процесса. Проверьте выбранную базу и сделайте необходимую резервную копию перед отдельным управляемым применением `db/deploy.sql`. API/worker при запуске не применяют миграции.

Пример применения установленным psql; пароль задаётся вашим административным способом:

```cmd
psql -h 127.0.0.1 -p 5432 -U trends -d roblox_trends -v ON_ERROR_STOP=1 -f db\deploy.sql
```

Секреты и пользовательские данные не должны храниться в репозитории или поставляться другим пользователям вместе с релизом.

## Запуск API и ролей

После настройки подключения в обычном cmd задайте `set RobloxTrends__LocalDesktop=true` и запустите `app\api\RobloxTrendsWebApi.exe`. В этом режиме API слушает `http://127.0.0.1:5167` и включает локальные diagnostics endpoints. Подключите отдельный native WinForms-клиент к этому адресу.

Нужные workers запускаются отдельными процессами с тем же подключением:

```cmd
app\worker\Roblox.Trends.Worker.exe --Worker:Role collection --Worker:SourceId roblox
app\worker\Roblox.Trends.Worker.exe --Worker:Role scheduler
app\worker\Roblox.Trends.Worker.exe --Worker:Role analysis
app\worker\Roblox.Trends.Worker.exe --Worker:Role cleanup
app\worker\Roblox.Trends.Worker.exe --Worker:Role export
```

Каждая строка — отдельный долгоживущий процесс. Для YouTube collection требуется отдельная роль с `--Worker:SourceId youtube` и серверным ключом. Разрешённые роли и ограниченные one-shot команды описаны в основном руководстве backend. Запуск collection/scheduler может создавать реальные provider запросы; режимы, budget и credentials настраиваются сервером.

Для candidate monitoring нужны явные `Worker__EnableCatalogMonitoring=true` и `Roblox__SharedBudget__Enabled=true`; запуск API отдельно не включает их. Scheduler использует шестичасовые measurement slots и суточные Charts discovery slots, а очередь сохраняет принятое задание независимо от окна клиента. Наличие процесса или HTTP 200 не подтверждает достаточность истории 1/3/7 суток.

`/health/live` проверяет API-процесс, `/health/ready` — PostgreSQL/schema. `/api/v1/monitoring/runtime`, `/jobs`, `/events`, `/alerts`, Charts/candidate status показывают собственные серверные факты и ограничения.

Закрытие WinForms не завершает эти отдельно запущенные процессы. Останавливайте выбранные серверные процессы штатно; PostgreSQL и его данные остаются вне папки релиза. Это поставка исполняемых ролей, без автоматически установленной Windows Service, общего remote auth или механизма обновления.

## Обновление и восстановление

Собирайте новую версию в новую папку. Сохраните предыдущие проверенные server artifacts и нужный backup перед изменением схемы; не направляйте новую сборку в новую пустую базу вместо существующей. Совместимость схемы проверяется readiness. Автоматический database downgrade не выполняется.

Старый browser launcher исключён из этой поставки. Его source history сохранена в Git; восстановление прежней версии делается целиком в отдельной checkout с совместимой схемой. Production deployment, auth/TLS и многодневная provider-приёмка остаются отдельными этапами.
