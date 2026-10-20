# Task 58 — ограниченный live-contract probe v2 (2026-10-20)

## Изменения

Исходный `sc_sources_only(1).zip` распакован: 458 файлов. В нём Task 58 был только ручным PowerShell probe + offline C# candidate parser. Изменён **только** ручной `scripts/Test-RobloxLiveDiscovery.ps1` и документы, без production C#, миграций, БД или новых worker.

Probe выполняет один анонимный GET Search и один Recommendations, без cookies, redirect и retry. Опциональный `-FollowOnePage` добавляет не более одной второй страницы для каждого источника; после 429 или Retry-After отправка оставшихся запросов прекращается. Максимум на тело 1 MiB при потоковом чтении, timeout 20 сек, JSON depth 32. По умолчанию сохраняет только summary: status, bounded root/game field keys, Game vertical, до 20 Universe IDs, Place-only anomalies, наличие cursors, sampled overlap и сообщения об ошибке. Session ID, значения cursors и полные URL не записываются. `-SaveRawResponses` — только с явно заданным ключом, строго для приватной локальной проверки.

## Документация и ограничения

- [Games API](https://create.roblox.com/docs/cloud/reference/domains/games): GET recommendations указан в официальном справочнике как Experimental, Cookie None.
- [Cloud API reference](https://create.roblox.com/docs/cloud): legacy API имеют меньшие гарантии стабильности, чем Open Cloud.
- [Creator Third Party App Terms](https://en.help.roblox.com/hc/en-us/articles/15887203369620-Creator-Third-Party-App-Terms), раздел Performance Data, и [App Policy](https://en.help.roblox.com/hc/en-us/articles/37924211313044-Creator-Third-Party-App-Policy): необходимо оценить применимость ограничений к аналитике популярности чужих игр. Отсутствие cookie requirement само по себе не разрешает unattended collection.

## Проверки и оставшийся gate

- ZIP оригинальных исходников читается, изменения ограничены пробой/документацией.
- Статическая проверка скрипта проведена; **Windows PowerShell 5.1 runtime не выполнялся** (не доступен в среде подготовки); выполнена статическая проверка совместимости.
- Реальные Roblox JSON/HTTP/пагинация **не проверены**: прямой browser-access к данным endpoint не сработал.
- .NET 10 и PostgreSQL тесты **не выполнялись**: C#/миграций в патче нет, локально SDK/PG нет.
- Автоматический Search/Recommendations worker **не включён**, перенос квот с Task 41 не реализован.

## Следующее действие на Windows

1. Проверить применимость условий Roblox для разового анонимного probe, остановить collection HTTP-worker, чтобы избежать неконтролируемых пересечений квот.
2. Запустить в корне проекта `powershell.exe -NoProfile -File .\scripts\Test-RobloxLiveDiscovery.ps1 -Query 'obby' -UniverseId 994732206`.
3. Изучить `TestResults/task58-live-gate/summary.json`: ожидаемые массивы `searchResults` и `games`, UniverseId, 429/rate headers, наличие cursors.
4. Если разрешено и работает — повторить с `-FollowOnePage`, сравнить явные идентификаторы и поведение курсоров; при `-SaveRawResponses` проверить приватность JSON перед передачей в тестовые fixtures.
5. Сверить выборочные universe IDs с `games` metadata и накопительным Charts каталогом. Только после получения достаточного evidence и согласования policy/quotas — отдельная реализация opt-in live worker с Task 41 shared-budget.

**Критерий полноты Task 58:** подтверждённые реальные JSON, identity и pagination (либо документированное отсутствие продолжения), применимость условий использования и допустимые лимиты. `candidate_shape_only` означает обнаруженную предполагаемую форму JSON, а не принятие контракта.

## Исправление совместимости Windows PowerShell 5.1

После сообщения пользователя о недоступной команде `pwsh` скрипт изменён для штатного `powershell.exe` из Windows: `#requires -Version 5.1`, TLS 1.2 для .NET Framework, `ReadAsStreamAsync()` без перегрузки .NET 5+, преобразование PSCustomObject JSON в словари с проверкой глубины; PowerShell 7 продолжает поддерживаться. Сетевые ограничения и максимальное число GET не менялись. Проверка запуска на пользовательской Windows пока ожидается.

## Реальный Windows probe + bounded-parser patch (2026-10-20)

Пользователь запустил PowerShell 5.1 с `-ExecutionPolicy Bypass` только для процесса и прислал `summary.json` и `summary(3).json`. Первая страница Search HTTP 200, 40 records / 40 explicit UniverseIds, `nextPageToken` present. Вторая Search HTTP 200, ещё 40 records / 40 explicit UniverseIds, токен не повторяется; sample 20 ids с каждой страницы без пересечений (полная дедупликация 80 ещё не проведена). Recommendation страницы обе HTTP 200, 6/6 UniverseIds, sample overlap=6 при новом `nextPaginationKey` и одинаковых byte counts 3238/3238; возможен игнорируемый cursor или дублирующая выдача, точная причина неизвестна. Серверные rate headers нельзя трактовать как разрешение на unattended mass collection.

В этом патче C# candidate page adapter стал более устойчивым к наблюдаемым формам ответа: `rootPlaceId` Search, id-level dedup, order-independent SHA256 предыдущей страницы, fail-stop при повторе IDs вместо бесконечного продолжения cursor. Планировщик Recommendations допускает только 1 страницу в новых планах; сохранён совместимый parsing multi-page fixtures для диагностики/старых staged путей. Объём: offline adapter + tests + документы; никакой новый сетевой код, DI auto-registration, scheduler или изменение БД не внесены. Полные raw ответы у пользователя не присланы, тесты имитируют подтверждённую структурную форму и ID (не идентичные сырые provider fixtures). .NET SDK локально отсутствует, компиляцию/тесты нужно выполнить на Windows.

**Оставшиеся ограничения:** legal policy approval для unattended competitor analytics, подтверждение source stability, comparison-to-catalog, exact metadata identity. Не помечать Task 58 окончательно завершённым.
