# Roblox Trends — Tasks 57–59, incremental patch

Исходный архив: `scr(3).zip`, 2026-10-19. Патч **не** содержит баз, приватной конфигурации, `bin/obj/artifacts`, YouTube/TikTok правок или WinForms.

## Достигнутые результаты

- Task 57: GET/PUT `/api/v1/monitoring/scheduler/control`, сохраняемое состояние 4 scheduler-switches в PostgreSQL, optimistic revision, токен для mutating API. Worker читает switches в каждом scheduler tick. На уже поставленные/работающие задания пауза не распространяется.
- Task 59: GET `/api/v1/roblox/discovery/candidates/search` для server-side source/CCU/qualification/genre/name/mode filters, `ccu_growth`/`visits_rate` и других sort, лимит/страница/total. Пресет: `?source=all&minCcu=50&qualification=rising&sortBy=ccu_growth&page=1&pageSize=25`. Если нет истории, qualification=`undetermined`, ccuGrowthPercent=null.
- Task 58 (обновлено 2026-10-20; Windows PowerShell 5.1 и PowerShell 7): `scripts/Test-RobloxLiveDiscovery.ps1` — ручной probe по одному GET Search/Recommendations (необязательная вторая страница `-FollowOnePage`), сырые ответы только при `-SaveRawResponses`; автоматический live worker **НЕ** добавлен. Не выполнять без проверки применимости условий использования Roblox.

## Безопасное применение

1. Остановить API/worker/scheduler; сохранить резервную копию проекта и **PostgreSQL**.
2. Извлечь ZIP в корень проекта с заменой. Не удалять другие файлы.
3. Проверить `dotnet build RobloxTrendsWebApi.sln -c Release --nologo`.
4. Запустить `dotnet test ./tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj -c Release --nologo`.
5. Выполнить **отдельные PostgreSQL-тесты на disposable DB**: `dotnet test ./tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj -c Release --nologo`. Не использовать рабочую БД в `ROBLOX_TRENDS_TEST_CONNECTION`.
6. При успехе — применить новую миграцию из `deploy.sql` через существующий штатный release/deploy pipeline. **API/worker должны быть обновлены вместе**: новый scheduler требует существования таблицы `scheduler_control`.
7. Только после backup + миграции запустить release и проверить read-only GET нового API. Write-token **отключён**, пока не настроен отдельно.

## Управление из UI / WinForms

Для локального/серверного API задайте вне Git секрет `SchedulerControl__WriteToken` длиной >=24 символа. Передавайте его только по loopback или защищённому HTTPS как header `X-Roblox-Trends-Control-Token`; не помещайте в URL, JSON и логи. GET работает без токена; PUT без настроенного токена возвращает 503, при неверном токене 403. PUT принимает полную запись:

```json
{"chartsDiscoveryEnabled":true,"chartsMeasurementsEnabled":true,"candidateMonitoringEnabled":true,"catalogMaintenanceEnabled":true,"expectedRevision":0}
```

`expectedRevision` берётся из предыдущего GET. При конфликте 409 — перечитать состояние. `candidateMonitoringEnabled` лишь дополнительный switch, `Worker:EnableCatalogMonitoring` остаётся отдельным жёстким флагом безопасности.

Запуск с секретом на Windows рекомендуется через защищённые переменные окружения лаунчера (не записывайте пароль в репозиторий). Выбор scheduler switch не запускает/не останавливает worker процесс; выключает **только будущую постановку** новых задач.

## API каталога

Пример:

```powershell
$base = "http://127.0.0.1:5167"
Invoke-RestMethod "$base/api/v1/roblox/discovery/candidates/search?source=all&minCcu=50&qualification=rising&sortBy=ccu_growth&page=1&pageSize=25" | ConvertTo-Json -Depth 8
```

Сравните с обычным GET `/api/v1/roblox/discovery/candidates?limit=5`, он сохранён неизменным. `total` корректен даже при пустой запрошенной странице. `ccu_growth` сравнивает последние свежие CCU и ближайший snapshot вокруг минус 24 ч (±3 ч), **не** подменяет независимое policy `rising`. `rising` из актуального `candidate_monitor_snapshots` является подтверждённым нижним пределом, если candidate monitor ещё не посчитал игру, она остаётся `undetermined`.

## Что не подтверждено

В среде подготовки нет .NET SDK / PostgreSQL: **C# сборка, PG миграция, integration tests и реальные Roblox HTTP не выполнялись**. Реальная работа 10–50 тысяч элементов и query plan также требуют теста. Не объявлять общий релиз принятым до Windows-прогона.
