> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

## Task 58 — bounded Recommendations Graph, кодовый срез (20.10.2026)

**Статус: реализация внесена, приёмка открыта.** Добавлен ограниченный manual Recommendations Graph в `discovery_once`: до 2 seeds (вручную или из retained каталога), глубина 0–2, до 6 страниц на план, ровно 1 страница на узел, максимум 2 дочерних узла на страницу. Существующий plan-scoped queue, циклы/дедупликация, provenance и shared budget используются повторно; явный флаг `EnableRecommendationGraph` выключен по умолчанию. Новые миграции, регулярный worker и Scheduler не добавлены.

- [x] Код конфигурации, ограниченного планирования графа, запрета второй страницы и логирования overlap/novelty внесён в исходники (статическая подготовка, не runtime-доказательство).
- [ ] Проверить Release-сборку .NET 10, unit/integration и PostgreSQL run, завершение pending/path replay, реальные лимиты HTTP и идентичность результатов. Пользователь попросил пока не проводить тесты.
- [ ] Подтвердить разрешённый объём использования Roblox API и периодической аналитики до любого автоматического включения.

[Инструкция](../TASK58_RECOMMENDATIONS_GRAPH_README.md) · [связанный Developer Discovery](../TASK58_DEVELOPER_QUEUE_README.md).

## Developer Discovery — одноразовый source через existing Queue (2026-10-20)

**Статус: реализация в исходниках, не принята runtime.** Дополнены типы заданий/планы, scoped claims, HTTP client с common shared budget, offline identity verification и атомарное завершение страницы в каталоге. До 2 retained typed creators, не более 2 GET на каждого (первая страница до 10 игр и metadata), `roblox_developer` origins только при проверенном UniverseId и exact owner. Старые Search/Recommendations, Scheduler и launcher не меняются; новый ручной флаг `Worker:DiscoveryOnce:EnableDeveloperSource` выключен по умолчанию.

- [x] Добавлен ограниченный opt-in код постановки и выполнения `discovery_developer` работ только внутри `discovery_once`; сохранён пользовательский каталог без новой схемы.
- [x] Путь `roblox_developer` сохраняет identity evidence и происхождение только через verifier/projector, с bounded body/timeout/shared rate budget.
- [ ] Live creator responses, policy/terms acceptance, сборка, unit/runtime/PG проверки остаются открытыми — пользователь попросил не запускать тесты.

[Инструкция и ограничения](../TASK58_DEVELOPER_QUEUE_README.md).

## Продолжение Task 58 — Developer Discovery provenance / contract gate (20.10.2026)

**Статус: подготовлен код; приёмка открыта.** Официальная документация указывает публичные `GET /v2/users/{userId}/games` и `GET /v2/groups/{groupId}/gamesV2`; реальные JSON/owner/identity пока не проверены. Добавлено сохранение необязательных `CreatorId` и **только явно подтверждённого** `CreatorKind` в Search/Recommendations evidence, bounded read-only выборка уникальных typed creators из retained PostgreSQL, offline inspector и отдельный PowerShell 5.1 one-page creator probe. **Production creator HTTP, автопополнение каталога, Scheduler и массовый обход не добавлены.**

- [x] Изменения исходников сохранены: creator provenance + read-only seeded source + offline inspector + ограниченный probe, без новых API/миграций.
- [ ] Подтверждение live user/group contract, metadata UniverseId/ownership, условий использования и разрешённого объёма ещё требуется; `data[].id` не является принятым UniverseId.
- [ ] .NET build, unit/PG/live tests, Windows smoke по просьбе пользователя не запускались; приёмка не выполнена.

Инструкция: [Developer Discovery — provenance / read-only contract gate](../TASK58_DEVELOPER_DISCOVERY_README.md).

## Продолжение Task 58 — пакет из поисковых фраз (20.10.2026)

**Статус: исходники подготовлены, сборка/исполнение не проверены (по просьбе пользователя).** Добавлена локальная выборка не более трёх уникальных фраз: явные `SearchQuery`/`SearchQueries` и/или `GeneratedSearchQueries` из ранее сохранённых Name/Genre. Одноразовый worker формирует один план с несколькими корневыми Search jobs; общий предел — 2 страницы на фразу, максимум 6 Search GET + 1 Recommendations GET, без новых scheduled запусков. В журнале считаются разные UniverseId внутри плана, дубли и пересечение с текущим retained-каталогом. Подробнее: [инструкция](../TASK58_QUERY_BATCH_README.md).

- [x] Ограниченные формирование запросов, dedup фраз, staging корневых jobs, сохранение shared-plan и per-query диагностика внесены в код.
- [ ] .NET build, worker/PostgreSQL/live запуск и проверка юридически допустимого scope **не выполнялись**. Без них реализация не принята.
- [ ] Расширение за счёт других игр создателей пока не подключено: нет подтверждённого live creator-games контракта/согласованной обработки creator identity.
- [ ] Превращение режима в массовый автоматический сбор не разрешено и не реализовано.

## Продолжение Task 58 — opt-in one-shot HTTP integration (20.10.2026)

**Статус: код подготовлен, приёмка не выполнена (по запросу пользователя тесты пропускаем).** Добавлен явный `Worker:Role=discovery_once` с обязательными `Roblox:Discovery:EnableOneShot=true` и `Roblox:SharedBudget:Enabled=true`. Только один ручной Search query (<=2 страниц) и/или один seed Recommendations (1 страница, глубина 0), без периодического worker или scheduler. Используются существующие durable discovery plans/leases/fenced atomic page commit/каталог; для one-shot добавлены строго plan-specific claims, чтобы не захватывать чужие pending work items. Источник получает HTTPS через общий PostgreSQL HTTP budget, без cookies/redirect/retry, timeout 20 c, тело <=1 MiB. До commit выполняется ограниченный overlap с **retained** UniverseId; это не пожизненная новизна и не достоверная статистика Roblox-wide coverage.

**НЕ подтверждены:** .NET компиляция, unit/integration/runtime tests, policy review, реальный end-to-end HTTP/PostgreSQL, длительная стабильность API и metadata verification. По просьбе пользователя тесты не запускались. Для инструкций и opt-in запуска см. [TASK58_ONESHOT_README.md](../TASK58_ONESHOT_README.md). На штатный лаунчер и Charts-сбор изменения не влияют: роль не активирована.

# Task 58 — Roblox Search / Recommendations live contract gate

**Статус (2026-10-20): live HTTP/JSON первой и второй страницы проверен пользователем; bounded offline C# parser усилен; policy, metadata/catalog и компиляционная приёмка открыты.**

## Цель
Проверить допустимость API и реальные JSON-ответы Search/Recommendations до включения HTTP worker. Никаких фоновых Search/Recommendations запросов Task 58 не добавляет.

## Приёмка
- [x] Найдены источники документации: `apis.roblox.com/search-api/omni-search` и `games.roblox.com/v1/games/recommendations/game/{universeId}`. Они **не гарантируют** стабильный JSON или разрешение массового сбора.
- [x] `scripts/Test-RobloxLiveDiscovery.ps1` переработан: вручную максимум 2 GET по умолчанию, необязательный `-FollowOnePage` — максимум 4 GET (по 2 на источник). Без cookies/redirect/retries, deadline 20 сек, тело <=1 MiB на запрос, при 429/Retry-After остаток проб не выполняется.
- [x] Выдаёт `summary.json` с HTTP-кодами, лимитами, JSON-ключами, Game-группами, явными Universe IDs, отсутствующими Universe IDs, наличием курсора и sample-overlap страниц. Не записывает sessionId, курсоры и сырые JSON без специального `-SaveRawResponses`.
- [x] Сетевой Search/Recommendations worker НЕ зарегистрирован. Существующие Charts/PostgreSQL/YouTube/TikTok не менялись.
- [x] Windows PowerShell 5.1 probe реально запущен пользователем 20.10.2026, четыре GET вернули HTTP 200. Search: 40 + 40 игровых записей, на двух страницах нет пересечений среди 20 сохранённых ID каждой; токен Search изменился. Recommendations: 6 + 6 записей, те же 6 UniverseId на обеих страницах, хотя токен продолжения изменился. Эти наблюдения подтверждают рабочую Search-пагинацию **на выбранном запросе** и проблему отсутствия новизны Recommendations page 2. Полные 80 Search ID, metadata и каталог не проверены.
- [x] C# offline adapter использует `rootPlaceId` для Search (совместимый fallback `placeId`), не подменяет UniverseId; дедуплицирует IDs внутри страницы и прекращает путь при идентичной странице с новым курсором (fingerprint из отсортированных UniverseId в контексте continuation). Новые recommendation-планы ограничены 1 страницей на узел; существующий backend worker не включён.
- [ ] Проверить metadata для выбранных UniverseId, overlap с PostgreSQL-каталогом, все 80 Search IDs и приемлемость живого автоматического collection. Отдельно проверить response schema/поля на разных запросах и seed — единичный probe не гарантирует стабильный контракт.
- [ ] Допустимый режим постоянной рыночной аналитики и технические лимиты не подтверждены. Roblox Creator Third Party App Terms/Policy ограничивают отдельные применения performance data; до отдельного policy review массовый сбор не включать.
- [x] Скрипт выполнился на Windows PowerShell 5.1 у пользователя (4 HTTP 200, сохранён summary). C# unit-тесты добавлены, но **.NET SDK отсутствует в среде подготовки, они не запущены**.

## Ручной запуск (встроенный Windows PowerShell 5.1; только после проверки применимости условий Roblox)
Остановить локальные Roblox HTTP workers: probe НЕ использует Task 41 shared-budget. Дополнительная установка PowerShell 7 не требуется. Из корня проекта:

```powershell
powershell.exe -NoProfile -File .\scripts\Test-RobloxLiveDiscovery.ps1 -Query 'obby' -UniverseId 994732206
```

Проверить `TestResults/task58-live-gate/summary.json`. При допустимом исходе для второй страницы:

```powershell
powershell.exe -NoProfile -File .\scripts\Test-RobloxLiveDiscovery.ps1 -Query 'obby' -UniverseId 994732206 -FollowOnePage
```

`-SaveRawResponses` пишет приватные `*.raw.json` с возможным routing context и opaque cursors. Не отправлять/коммитить raw до проверки содержания. В summary значения курсоров не сохраняются. `candidate_shape_only` означает **лишь** совпадение ожидаемого массива, не принятую C# модель. Нулевой count не доказывает охват Roblox.

**Зависимости:** [Task 26](TASK_26_DISCOVERY_SOURCE_RESEARCH.md) — условия/источники, [Task 30](TASK_30_DISCOVERY_SEARCH.md) и [Task 31](TASK_31_DISCOVERY_RECOMMENDATIONS.md) — offline adapters/frontier, [Task 41](TASK_41_SHARED_ROBLOX_BUDGET_AND_QUALIFICATION.md) — координация quotas. Далее: подтверждённые fixtures и identity, policy gate, новый bounded opt-in worker с общим budget. [Отчёт](../reports/2026-10-20-task58-live-gate.md).

## Наблюдаемая пагинация, отражённая в коде (20.10.2026)

**User-provided local results:** `summary.json` (1-я страница), `summary(3).json` (вторая страница). Search `searchResults`/`Game` => explicit `universeId`, `rootPlaceId`, `nextPageToken`; Recommendations `games` => explicit `universeId`, `placeId`, `nextPaginationKey`. Заголовки провайдера на данном тесте Search `4, 4;w=1`, Recommendations `200, 200;w=60`; эти значения **не утверждённый sustained crawl budget**.

Parser позволяет до 5 Search-страниц в явно поставленном offline-плане, до 100 результатов с одной страницы, дедуплицирует UniverseId и переносит SHA-256 предыдущего набора в continuation. Для Recommendations новые staged планы допускают **только одну страницу** (проверка параметра), хотя низкоуровневый парсер сохраняет обработку ранее зафиксированных/тестовых multi-page путей. Если следующий payload повторяет набор UniverseId при смене курсора, он получает `partial/repeated_recommendation_page` без origins и продолжений. Это не доказательство независимой доступности всей выдачи; сетевой dispatcher, scheduler opt-in, каталоговый overlap и production HTTP вызовы не включены.

### Тестирование

- Изменены `DiscoverySourcePlanning.cs`, `RobloxDiscoveryPageAdapter.cs` и `RobloxDiscoveryCandidateAdaptersTests.cs`; новые offline unit tests покрывают Search rootPlaceId, непересекающиеся pages, дубли внутри/между страницами, duplicate recommendation page с новым курсором, недопустимый fingerprint.
- Статическая проверка патча и архивов проводится в рабочей среде; **`dotnet` и `pwsh` здесь отсутствуют, поэтому сборка и тесты .NET не выполнялись**.
- На Windows для безопасного isolated unit запуска: `dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj -c Release --filter "FullyQualifiedName~RobloxDiscoveryCandidateAdaptersTests" --nologo`.


## Developer Identity Gate — 20.10.2026

**Статус: исходники подготовлены; end-to-end приёмка открыта.** Offline-verifier сравнивает numeric `data[].id` creator-games с независимым `/v1/games` metadata `data[].id` и точным `creator.id/type` typed seed; неполные/неоднозначные identity и неправильный owner не дают origins. Projector формирует `roblox_developer` origins с подтверждённым владельцем, но не подключён к worker/DB. PowerShell 5.1 probe может дополнительно запросить metadata для <=10 кандидатов одного автора.

- [x] Добавлен строго ограниченный verifier без HTTP/DB и projector verified-only; код создан, не принят runtime.
- [x] Ручной диагностический скрипт расширен флагом `-VerifyMetadata`, без cookies/retries/переходов и фоновых операций.
- [ ] Не запускались компиляция, тесты, пользовательский live creator / metadata probe и PostgreSQL smoke (по просьбе пользователя); schema/identity остаются не подтверждены.
- [ ] Policy/terms review и отдельный production opt-in для creator crawling не выполнены; автоматический сбор выключен.

[Инструкция](../TASK58_CREATOR_IDENTITY_GATE_README.md).
