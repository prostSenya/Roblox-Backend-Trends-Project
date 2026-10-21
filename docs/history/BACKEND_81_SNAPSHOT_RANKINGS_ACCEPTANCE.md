# TASK 81 — Продуктовые рейтинги каталога игр, механик и тем

Дата: 2026-10-21. **Статус: выполнено в принятом explicit-snapshot scope.** Domain/application/HTTP/PG, Contracts 1.1.0, actual wire/native и exact package PASS. Родитель — [TASK](../../Tasks/TASK.md), порядок — [ROADMAP_TASKS](../../Tasks/ROADMAP_TASKS.md).

## Проблема

PostgresTrendCatalog возвращает null VisitsDelta 7d/Popularity/Growth/Opportunity и conservative phase/confidence; mechanics/themes возвращают GameCount с null scores. Наличие endpoint и read-only исследовательских aggregates не означает готового product ranking.

## Ожидаемый наблюдаемый результат

Согласованные рейтинги из явно определённого snapshot/версии/момента с серверными filters, стабильным порядком, пагинацией, объяснением пропусков и expiry.

Тип остатка: **Недостающая server read-model логика; aggregation/as-of policy обязательна.**

## Границы

Read projections существующих games/mechanics/themes + контрактная адаптация. Не брать произвольный последний score вне snapshot context, не пересчитывать ranking на клиенте и не суммировать пересекающиеся группы как unique market size.

## Критерии и объяснённый чек-лист

- [x] **Выбрать источник рейтинга.** Один явно выбранный retained snapshot и принятая v7 aggregation policy; context содержит ID/период/версию/cohort/membership/experimental/calibration. Current metadata не подмешивается. [Контракт](../PRODUCT_RANKINGS_API.md).

- [x] **Реализовать server projections.** Snapshot reader загружает один заранее bounded объект≤500games/5000labels, затем сервер выполняет group aggregation/filter/order/page. Нет all-catalog scan, N+1 или расчёта по UI page. Current catalog и name/ID fallback сохранены; обоснование bounded materialization описано в контракте.

- [x] **Сохранить данные и compatibility.** Additive routes и DTO в опубликованном Contracts1.1.0;33Contracts PASS. Legacy snapshots не пересчитываются, для новых ranking routes явный unsupported-policy503; прежние open/download/CSV сохраняются. Exact client reference/normal locked restore обновлены; UI acceptance отдельно ниже.

- [x] **Проверить expiry и stable pages.** Девять domain/application/HTTP сценариев и два real-PG сценария PASS в integrated282PG. Проверены gates, ties/null, captured labels, exact expiry и read-only работа. Stored500 snapshot:2212952bytes, read+decode+page100≈37.691ms в текущем окружении; это измерение, не универсальная гарантия latency.

- [x] **Принять API gate для frontend.** [Wire examples](../../artifacts/verification/product-native-6aedf5c8dc0e47a6bce304afcc89eca6/current-wire-native-attempt2/) содержат snapshot, game page, mechanic groups/context и null reasons. [Actual native run](../../artifacts/verification/current-wire-native-attempt2.log) проверил reports list→тот же Snapshot ID→game/group rankings. Contracts 1.1.0/hash/locks и [точный EXE](../../../Roblox-Trends-WinForms/artifacts/verification/final-build-manifest.json) подтверждены; offline/ready graceful close PASS.

## Исходные основания

- [src/Roblox.Trends.Infrastructure.Persistence/PostgresTrendCatalog.cs](../../src/Roblox.Trends.Infrastructure.Persistence/PostgresTrendCatalog.cs) — ProjectGames/GetMechanics/GetThemes дают текущие null placeholders.
- [RobloxTrendsWebApi/Endpoints/TrendEndpoints.cs](../../RobloxTrendsWebApi/Endpoints/TrendEndpoints.cs) — действующие game/mechanic/theme endpoint contracts.
- [src/Roblox.Trends.Contracts/GameListItemDto.cs](../../src/Roblox.Trends.Contracts/GameListItemDto.cs) — nullable score fields.
- [src/Roblox.Trends.Contracts/MechanicRowDto.cs](../../src/Roblox.Trends.Contracts/MechanicRowDto.cs) — текущий group row contract.

## Зависимости и gates

[78](../../Tasks/TASK_78_ANALYTICS_POLICY.md), [79](../../Tasks/TASK_79_METADATA_CLASSIFICATION_COMPLETENESS.md), [80](BACKEND_80_PRODUCT_SCORING_ACCEPTANCE.md)

Потребители в отдельном frontend-репозитории:

- [F81](../../../Roblox-Trends-WinForms/docs/history/FRONTEND_81_ANALYTICS_REPORTS_ACCEPTANCE.md) — интеграция/приёмка после соответствующего server gate; клиентский код не входит в эту backend-задачу.

## Будущие проверки

Disposable PostgreSQL projection/order/filter/expiry/concurrency и query bounds выполнены; exact Contracts 1.1.0 и frontend fixtures проверены. Остался actual wire/native handoff текущего сервера и точного пакета.

## Фактический прогресс и точка продолжения

Исполнение 2026-10-21: [контракт](../PRODUCT_RANKINGS_API.md) описывает snapshot routes, Domain gates и bounded projection ≤500 games/5000 labels. Девять [ProductRankingsTests](../../tests/Roblox.Trends.Tests/ProductRankingsTests.cs) и два real-PG сценария PASS; они включены в current main 883/PG 299. Exact Contracts 1.1.0 опубликован и подключён в WinForms; typed/native scenarios и общий runner PASS. Actual API/native wire examples сохраняются следующим шагом. Current catalog/count routes не менялись; UI page не меняет cohort/score, старые snapshots не пересчитываются.

При подготовке плана изучены действующие исходники и требования; это основание декомпозиции, не выполнение чек-листа. Код, сборка/тесты, пользовательские БД/секреты, providers и сервер этим документным поручением не менялись и не запускались. Следующий исполнитель начинает с первого незакрытого пункта после проверки зависимостей, сохраняет результаты в этом файле, TASK/roadmap и backlog. Номер 81 не заменяет завершённую 75 или прежние исторические задачи.

