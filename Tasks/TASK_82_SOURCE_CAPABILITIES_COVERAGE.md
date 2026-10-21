# TASK 82 — Разрешённый доступ и покрытие источников

Дата: 2026-10-21. **Статус: в работе; source research выполнен, новые access/implementation gates открыты.** Родитель — [TASK](TASK.md), порядок — [ROADMAP_TASKS](ROADMAP_TASKS.md).

Последнее указание пользователя 2026-10-21: Drive/YouTube сейчас не реализовывать. Их новые интеграционные ветки исключены из текущего исполнения; существующие adapters/manual/unavailable ответы сохраняются. Остальные новые источники ниже являются предложениями до явного продуктового выбора, а не утверждённым объёмом программирования.

## Проблема

Текущие TikTok/GoogleTrends/Wordstat generic adapters возвращают manual; Google Trends имеет отдельный ручной CSV workflow. Rolimon’s/RoStats/RoMonitor названы в design, но не имеют принятых automatic integrations. Поле capability не доказывает допустимый доступ или полноту истории.

## Ожидаемый наблюдаемый результат

Актуальная source capability matrix с разрешёнными путями получения, units/history/quota/provenance и явным решением implement/manual/unavailable для каждого нужного источника.

Тип остатка: **Research/доступы/продуктовый выбор, затем только разрешённая реализация.**

## Границы

Не делать автоматический TikTok, web scraping или платную подписку обязательными из-за макета. Существующие manual/unavailable допустимы по design. Source integration выполняется только после подтверждения допустимого способа и нужного объёма.

## Критерии и объяснённый чек-лист

- [x] **Исследовать актуальные способы доступа.** [Матрица2026-10-21](../docs/SOURCE_CAPABILITIES_2026_10_21.md) содержит current code paths, direct primary links, даты, access/history/units/quotas и ограничения по всем указанным источникам. RoMonitor readable API/terms и identity RoStats.com не удалось подтвердить; unknown не объявлен permission или доказанным отсутствием API.

- [ ] **Выбрать capability и приоритет.** В матрице предложен scope existing Roblox/YouTube + GoogleTrends CSV; Wordstat direct OAuth после access, TikTok manual/unavailable, Rolimon’s unavailable pending permission, RoMonitor/RoStats unknown. Explicit selection/grants для новых integrations не получены. Google Trends CSV уже реализован, importer повторно не создаётся.

- [ ] **Реализовать только принятый контракт.** Отдельный source project/adapter и ingestion boundary, semantic identity, quality/provenance/UTC/units, bounded reads и cancellation; новые credentials остаются серверными. **Состояние:** не выполнялось; необходимо выполнить описанное действие и сохранить доказательство перед закрытием пункта.

- [ ] **Проверить source isolation и missing history.** Fixtures/sandbox API и disposable storage проверяют duplicates/conflicts, unsupported data, 429/Retry-After и manual states; наличие graph/page не считается permission. **Состояние:** не выполнялось; необходимо выполнить описанное действие и сохранить доказательство перед закрытием пункта.

- [x] **Передать исследованные prerequisites расписанию и аналитике.** Матрица передана владельцам80/83/86; подчёркнуты current-only observations, manual import scope, independent units, permission gates и изменившаяся YouTube quota documentation. Effective account quotas/live access ещё не validated и остаются prerequisites, а не successful empty states.

## Исходные основания

- [src/Roblox.Trends.Infrastructure.Sources/SourceRegistration.cs](../src/Roblox.Trends.Infrastructure.Sources/SourceRegistration.cs) — текущая capability matrix.
- [src/Roblox.Trends.Adapters.TikTok/TikTokSourceAdapter.cs](../src/Roblox.Trends.Adapters.TikTok/TikTokSourceAdapter.cs) — manual adapter.
- [src/Roblox.Trends.Adapters.Wordstat/WordstatSourceAdapter.cs](../src/Roblox.Trends.Adapters.Wordstat/WordstatSourceAdapter.cs) — manual adapter.
- [src/Roblox.Trends.Adapters.GoogleTrends/GoogleTrendsSourceAdapter.cs](../src/Roblox.Trends.Adapters.GoogleTrends/GoogleTrendsSourceAdapter.cs) — generic manual adapter.
- [RobloxTrendsWebApi/Endpoints/SearchImportEndpoints.cs](../RobloxTrendsWebApi/Endpoints/SearchImportEndpoints.cs) — уже реализованный отдельный GoogleTrends CSV workflow.
- [.agents/references/PROJECT_DESIGN_DOC.md](../.agents/references/PROJECT_DESIGN_DOC.md) — §6 источники и допустимый доступ.

## Зависимости и gates

Связанных обязательных предварительных задач нет; независимый этап можно начать после чтения сводного плана.

## Будущие проверки

Source evidence/permission review; bounded offline adapter/ingestion/error/TTL tests; live permitted smoke отдельно 86. Автоматический доступ не обещан до research gate.

## Фактический прогресс и точка продолжения

2026-10-21 source inventory и first-party research сохранены в [матрице](../docs/SOURCE_CAPABILITIES_2026_10_21.md). Код/config не изменялись, credentials не читались, providers/accounts/платные сервисы не включались. Существующий manual/unavailable режим допустим; новые adapters реализуются только после выбора permitted contract/access и проверяются отдельно. Точка продолжения — выбранный source/access, затем offline fixture implementation;80 может продолжать approved pilot без новых sources, честно сохраняя missing inputs.

