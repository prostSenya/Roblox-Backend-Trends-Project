# TASK 85 — Безопасный удалённый API и совместимость клиента

Дата: 2026-10-21. **Статус: выполнено — backend реализация и isolated HTTPS/security gate приняты.** Клиентская F82 и реальный deployment87 имеют собственные критерии и не выдаются за выполненные этой задачей. Родитель — [TASK](../../Tasks/TASK.md), порядок — [ROADMAP_TASKS](../../Tasks/ROADMAP_TASKS.md).

## Проблема

Monitoring diagnostics/games/growth-card регистрируются только в LocalDesktop; обычный профиль даёт 404. Authentication/authorization и version/capability handshake отсутствуют; HTTP readiness не доказывает совместимость DTO или права двух исследователей.

## Ожидаемый наблюдаемый результат

Согласованные auth/profile/access и compatibility contracts с безопасным remote diagnostics, сохранившим локальный сценарий и запрет утечки credentials.

Тип остатка: **Отложенный удалённый профиль: auth/scope decision → код и integration gate.**

## Границы

Не снимать if(LocalDesktop) для публичного раскрытия diagnostics. Не выбирать JWT/OIDC provider без требований. Подготовка task не разрешает публикацию API или изменение внешних аккаунтов/сервера.

## Критерии и объяснённый чек-лист

- [x] **Выбрать модель доступа.** Пользователь явно принял [конкретное предложение](../REMOTE_ACCESS_PROPOSAL.md): отдельные случайные tokens двух исследователей, обоим product read/write, scheduler control требует admin permission, общий configured-database scope, HTTPS, DPAPI CurrentUser и hashes на сервере, default expiry90 дней. Реальные credentials/DNS/SSH не созданы, deployment этим решением не выполнен.

- [x] **Определить handshake/capabilities.** GET `/api/v1/capabilities`, `/api/v1/me`; `X-Roblox-Trends-Contracts-Version`, optional legacy header; malformed400, unsupported major/версия ниже minimum409. MinimumConsumerVersion — Contracts package1.1.0, серверная ContractsVersion читается из server assembly. Exact1.1.0 выпущен root; scope/capability IDs согласованы с F82 и описаны в [wire guide](../REMOTE_API_ACCESS.md). HTTP version/identity/permission cases PASS.

- [x] **Реализовать auth и conditional routing.** Стандартный ASP.NET handler/fallback policy, bounded validated hashes/UTC expiry/permissions, HTTP rejection без redirect/forwarded trust, explicit local или remote profile (остальные комбинации fail startup). Diagnostics map только в этих профилях; remote scheduler PUT требует admin плюс прежний control-token/revision. Remote ReviewedBy берётся из authenticated Subject; body не подменяет actor, local semantics сохранены. Общая Release сборка0/0 и HTTP/legacy checks PASS.

- [x] **Проверить границы доступа.** Финальный полный main suite883/883 PASS, 0 skip, включает все76 security/foundation/boundary cases: anonymous API/ready/OpenAPI, две identities/product write, admin/control/revision, revoked/unknown/exact expiry, log/payload redaction, version errors, fail-closed configuration, HTTP/spoofed forwarded и настоящий Kestrel HTTPS. Fixture-only CustomRootTrust принимает две identities; отдельный untrusted client отвергается. Старые fixtures явно выбирают local profile. Первая TLS fixture ошибка Windows ephemeral key и исправивший её1/1 retry сохранены в evidence, production validation не ослаблялась.

- [x] **Передать gate frontend.** Исполнителю F82 переданы exact DTO1.1.0, GET/header/status semantics, scope/capability/permissions и подтверждённый backend HTTPS gate. Typed consumer и native wiring выполняются в отдельном frontend проекте; внешняя настройка/deployment87 не объявлены готовыми по fixture.

## Исходные основания

- [RobloxTrendsWebApi/Program.cs](../../RobloxTrendsWebApi/Program.cs) — LocalDesktop routing gate и отсутствие auth middleware.
- [RobloxTrendsWebApi/Endpoints/MonitoringDiagnosticsEndpoints.cs](../../RobloxTrendsWebApi/Endpoints/MonitoringDiagnosticsEndpoints.cs) — операционные read endpoints.
- [RobloxTrendsWebApi/Endpoints/SchedulerControlEndpoints.cs](../../RobloxTrendsWebApi/Endpoints/SchedulerControlEndpoints.cs) — существующий write token/revision safeguard.
- [src/Roblox.Trends.Contracts/README.md](../../src/Roblox.Trends.Contracts/README.md) — versioned wire package boundary.
- [.agents/references/INFRASTRUCTURE.md](../../.agents/references/INFRASTRUCTURE.md) — открытые auth/TLS/deployment decisions.

## Зависимости и gates

[76](../../Tasks/TASK_76_LOCAL_BACKEND_VERIFICATION.md)

Потребители в отдельном frontend-репозитории:

- [F82](../../../Roblox-Trends-WinForms/docs/history/FRONTEND_82_REMOTE_PROFILE_ACCEPTANCE.md) — интеграция/приёмка после соответствующего server gate; клиентский код не входит в эту backend-задачу.

## Будущие проверки

Local/remote auth/profile/authorization/compatibility tests и isolated HTTPS integration PASS. Полный набор883/883,0skip: `artifacts/verification/integrated83-85/main-current.trx`. Адресный HTTPS retry1/1: `artifacts/verification/task85/actual-https-retry.trx`; первая failed попытка сохранена. [Руководство](../REMOTE_API_ACCESS.md) содержит воспроизводимую границу реализации, provisioning и доказательств. Public deployment не выполнялся.

## Фактический прогресс и точка продолжения

API profile/auth/authorization/capability implementation и isolated security/HTTPS acceptance завершены. После full883 exact route audit добавил4 feature IDs существующих operations, проверенных отдельными build0/0 и2/2 capability cases (`artifacts/verification/task85/capabilities-append.trx`); DTO/package не менялись. Общий real PostgreSQL schema23 gate у root:299/299 PASS,0skip. Пользовательские БД/секреты, providers, DNS и внешний сервер не изменялись. Продолжение в F82: typed consumer, DPAPI/settings/session/native UI acceptance; в87 — provisioning реальных credentials и HTTPS/deployment profile после отдельного разрешения.

