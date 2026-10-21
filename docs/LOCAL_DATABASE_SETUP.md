# Локальная PostgreSQL и запуск backend

**Текущий checkout, 2026-10-21:** пользовательская `roblox_trends_dev:1234` проверена read-only на PostgreSQL 18.4 и имеет 19 миграций. Пользователь решил оставить её без изменений. Следующие команды initial setup не выполняются над этой БД; [rollout plan 19→23](USER_DATABASE_SCHEMA23_ROLLOUT.md) сохранён для будущего разрешения. `Start-Local.ps1 -ValidateOnly` только проверяет конфигурацию; запуск новой версии требует schema 23.

Инструкция для уже установленной PostgreSQL в Windows. Проект использует PostgreSQL 17; порт в примерах — `5432`. Подставьте порт своей установки. Команды PowerShell выполняются из корня `RobloxTrendsWebApi`, команды SQL и команды с `\` — внутри `psql`. Реальные пароли в репозиторий не записываются.

## 1. Создать отдельные роль и базу разработки

Убедитесь, что служба PostgreSQL запущена. Откройте PowerShell и укажите путь к `psql.exe` своей установки:

```powershell
$trendsPsql = 'C:\Program Files\PostgreSQL\17\bin\psql.exe'
& $trendsPsql -h 127.0.0.1 -p 5432 -U postgres -d postgres -W -v ON_ERROR_STOP=1
```

`-W` запрашивает пароль администратора интерактивно. Если административная роль называется иначе, замените `postgres` после `-U`. Внутри `psql` проверьте сервер и создайте роль с отдельной базой:

```sql
SELECT current_database(), current_user, inet_server_addr(), inet_server_port();
CREATE ROLE trends_dev LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE;
\password trends_dev
CREATE DATABASE roblox_trends_dev OWNER trends_dev TEMPLATE template0 ENCODING 'UTF8';
\q
```

После `\password` введите и подтвердите новый локальный пароль. Эта команда позволяет не включать его в текст SQL. Роль `trends_dev` владеет только своей базой для разработки и не получает административные возможности кластера. См. документацию PostgreSQL: [CREATE ROLE](https://www.postgresql.org/docs/17/sql-createrole.html), [CREATE DATABASE](https://www.postgresql.org/docs/17/sql-createdatabase.html), [psql](https://www.postgresql.org/docs/17/app-psql.html).

Создавайте эти объекты один раз. Если имя уже существует, сначала выясните, кому принадлежит роль или база; для новой разработки можно выбрать другие уникальные имена и использовать их во всех следующих шагах. Существующую базу не пересоздавайте.

## 2. Применить схему управляемо

Подключитесь к новой базе от имени её владельца:

```powershell
& $trendsPsql -h 127.0.0.1 -p 5432 -U trends_dev -d roblox_trends_dev -W -v ON_ERROR_STOP=1
```

Внутри `psql` сначала проверьте назначение подключения:

```sql
\conninfo
SELECT current_database(), current_user, inet_server_addr(), inet_server_port();
\dt
```

Ожидаются `roblox_trends_dev`, `trends_dev` и локальный адрес с выбранным портом. В новой базе прикладных таблиц ещё нет. Если используете существующую базу с данными, до применения SQL сделайте резервную копию и проверьте возможность её восстановления. Просмотрите изменения в [deploy.sql](../src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql) для своей версии схемы; остановите API и worker-процессы на время обновления.

После сверки цели выполните в `psql`:

```sql
\i 'D:/Projects/WEB/Roblox Backend Trends Project/RobloxTrendsWebApi/src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql'
SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";
\q
```

В `\i` нужен путь к вашему checkout; одинарные кавычки сохраняют пробелы, прямые слеши подходят Windows. `ON_ERROR_STOP=1` останавливает обработку файла при SQL-ошибке. Скрипт проверяет историю миграций и применяет ещё не отмеченные изменения. Он содержит несколько транзакций: если возникла ошибка, предыдущие миграции могли уже завершиться. Разберите её перед продолжением; не удаляйте таблицы или историю миграций для обхода ошибки. API и Worker сами схему не применяют. Параметры `psql` и команду `\i` описывает [официальная документация](https://www.postgresql.org/docs/17/app-psql.html).

## 3. Задать общее подключение для API и Worker

В проектах API и Worker задан одинаковый `UserSecretsId`: `RobloxTrends-LocalDevelopment`. Поэтому локальный секрет достаточно сохранить один раз. .NET загружает это хранилище в окружении `Development`; переменные окружения и аргументы запуска могут переопределить его значения. См. [настройки .NET Host](https://learn.microsoft.com/en-us/dotnet/core/extensions/generic-host#host-builder-settings) и [User Secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-10.0).

В Rider нажмите правой кнопкой на проект API в Solution Explorer → **Tools → .NET User Secrets** и добавьте значение в открывшийся файл. Этот пункт управления секретами описан в [документации Rider](https://www.jetbrains.com/help/rider/Manage_NET_user_secrets.html).

```json
{
  "ConnectionStrings:Trends": "Host=127.0.0.1;Port=5432;Database=roblox_trends_dev;Username=trends_dev;Password=<LOCAL_PASSWORD>"
}
```

Замените `<LOCAL_PASSWORD>` своим паролем из шага 1. Если в хранилище уже есть другие настройки, сохраните их и добавьте только этот ключ. Хранилище находится в профиле пользователя вне Git; не вставляйте пароль в `appsettings.json` или `launchSettings.json`. User Secrets предназначен для разработки и не шифрует файл. Если пароль содержит `;` или кавычки, используйте экранирование значения Npgsql connection string и JSON.

Альтернативный способ через CLI, показанный с заполнителем:

```powershell
dotnet user-secrets --project .\RobloxTrendsWebApi set 'ConnectionStrings:Trends' 'Host=127.0.0.1;Port=5432;Database=roblox_trends_dev;Username=trends_dev;Password=<LOCAL_PASSWORD>'
```

При замене заполнителя пароль попадёт в команду терминала; редактор User Secrets позволяет избежать его сохранения в истории команд.

## 4. Запустить API, проверить readiness, затем Worker

В Rider выберите `RobloxTrendsWebApi: http`. В терминале ему соответствует:

```powershell
dotnet run --project .\RobloxTrendsWebApi --launch-profile http
```

В другом терминале проверьте:

```powershell
curl.exe -i http://localhost:5167/health/live
curl.exe -i http://localhost:5167/health/ready
```

Успешный результат — HTTP `200`, соответственно `{"status":"healthy"}` и `{"status":"ready"}`. Liveness проверяет сам процесс; readiness проверяет доступ к PostgreSQL и отсутствие ожидающих миграций. При HTTP `503` смотрите поле `code`:

| Код | Что проверить |
| --- | --- |
| `persistence_not_configured` | Секрет `ConnectionStrings:Trends`, окружение `Development`, отсутствие пустого переопределения в env или аргументах. |
| `persistence_unavailable` | Запущенную службу PostgreSQL, адрес, порт, имя базы, роль и пароль. |
| `migrations_pending` | Целевую базу и применение актуального `deploy.sql`. |

После успешной readiness запустите Worker в отдельном терминале:

```powershell
dotnet run --project .\src\Roblox.Trends.Worker --launch-profile collection
```

Профиль `collection` задаёт `DOTNET_ENVIRONMENT=Development`, `Worker__Role=collection`, `Worker__SourceId=roblox`. Он обрабатывает задания Roblox из очереди PostgreSQL; выполнение задания может вызвать реальные внешние запросы. API запускается отдельным процессом и сам не запускает сборщиков.

В Rider для нового `src/Roblox.Trends.Worker/Properties/launchSettings.json` выберите **Generate Configurations** в контекстном меню файла, затем запускайте профиль `Roblox.Trends.Worker: collection`. При уже существующих конфигурациях Rider может не импортировать новый профиль автоматически. Старую конфигурацию `.NET Project` с именем `Roblox.Trends.Worker` можно удалить из **Edit Configurations** или явно настроить в ней `DOTNET_ENVIRONMENT=Development` и нужную роль. См. [профили запуска Rider](https://www.jetbrains.com/help/rider/Running_LaunchSettings.html).

Другие роли запускаются отдельными процессами. Например, аргумент ниже переопределяет роль из профиля:

```powershell
dotnet run --project .\src\Roblox.Trends.Worker --launch-profile collection -- --Worker:Role analysis
```

По тому же принципу выбираются `scheduler`, `cleanup`, `export`. `scheduler` создаёт задания, `cleanup` удаляет данные по retention, `export` требует настроенного Drive. Включайте только необходимые роли; настройка PostgreSQL сама по себе не настраивает провайдеров и квоты.

`scripts/Start-Local.ps1` разрешает connection из `ConnectionStrings__Trends`, затем существующего API User Secrets, затем legacy `dev-state.json`. Проверяет loopback/роль/точный manifest схемы до запуска; явно задаёт LocalDesktop=true/AuthEnabled=false, Development и loopback bind, затем восстанавливает своё окружение. `-ValidateOnly` не запускает процессы и не меняет БД. `Apply-LocalMigrations.ps1 -WhatIf` требует явные ExpectedDatabase/ExpectedPort/ExpectedUsername; реальное применение дополнительно требует reviewed SQL SHA256, проверенную backup/restore копию и отдельное разрешение.

## Позже: перенос на сервер

Для принятой Ubuntu 24.04 поставки используйте [Linux runbook](../deploy/linux-x64/README.md): Production, отдельные root-owned JSON через contentRoot, HTTPS и remote auth. Реальные секреты не передаются в CLI/EnvironmentFile, Git или чат. Локальные User Secrets, пароль разработчика и launch profiles не копируются на сервер. Actual VPS/DNS/TLS пока отсутствуют; deployment этим руководством не разрешается.

API и выбранные worker-роли запускаются изолированными службами с управляемым перезапуском и логами. Схему применяют отдельным шагом поставки после сверки целевой базы и резервного копирования; runtime-процессы миграции не выполняют. На production следует разделить учётную запись применения миграций и runtime-доступ к данным. Настройка HTTPS, сетевого доступа, сервисов и внешних источников относится к отдельному этапу серверного развёртывания.
