# TASK 76 — Локальная конфигурация и актуальная проверка backend

Дата: 2026-10-21. **Статус: в работе; изолированный baseline принят, пользовательский schema rollout не выполнен.** Подробные результаты — [отчёт](../docs/LOCAL_BACKEND_VERIFICATION_REPORT.md). Родитель — [TASK](TASK.md), порядок — [ROADMAP_TASKS](ROADMAP_TASKS.md).

## Проблема

Исторические проверки не доказывают работоспособность нынешней локальной конфигурации. PostgreSQL установлена, но её настройка пользователем и полный startup с ней ранее не подтверждены; попытка backend audit subset завершилась testhost timeout.

## Ожидаемый наблюдаемый результат

Воспроизводимый локальный API/worker baseline с явным разделением unit, disposable PostgreSQL, пользовательской настройки и внешних integrations. Реальная причина недоступности видна, старые числа тестов не становятся новым PASS.

Тип остатка: **Конфигурация и приёмка существующего кода; не новый scoring/provider feature.**

## Границы

API и нужные worker роли, schema readiness, актуальная сборка/тесты и безопасное подключение frontend. Не создавать/пересоздавать пользовательскую БД, не менять secrets и не включать scheduler/providers ради проверки без необходимой авторизации.

## Критерии и объяснённый чек-лист

- [x] **Инвентаризировать окружение.** SDK10.0.301 соответствует global.json latestFeature; runtime/launch profiles/HEAD/dirty source/21 lock graphs и compiled assemblies записаны в `artifacts/verification/task76/inventory.json`. Secrets не выводились и не менялись; Windows SDK/sandbox limitations описаны в отчёте.

- [x] **Подтвердить цель PostgreSQL.** Read-only SQL подтвердил пользовательские `127.0.0.1:1234/roblox_trends_dev/trends_dev`, PostgreSQL18.4, 19 миграций. Только отдельный owned cluster на51467 используется для mutations/fixtures; identity и datadir проверены. Новые migrations пользовательской БД не применялись.

- [x] **Проверить существующий код изолированно.** Locked restore с audit PASS, Release build0warnings/errors; main753+Contracts31+Cache25+Export42 =851 PASS. Интегрированный77/84 build PASS; HTTP84 8/8; bounded serial PG267/267 и export PG10/10,0skipped. Первый parallel PG failure235/32 сохранён и расследован; те же compiled assertions в serial settings PASS, без ослабления продукта. Logs/TRX и команды находятся в отчёте.

- [x] **Проверить роли и frontend boundary.** Actual copied API77/84 с21 migrations на owned smoke DB: live/ready200, empty game/report reads, LocalDesktop diagnostics. Отдельно подтверждены heartbeat пяти настоящих процессов collection/analysis/export/scheduler/cleanup, paused scheduler,0jobs,0providers. Runtime manifest содержит SHA256/PID/identity. Stop роли forceful явно отмечен; graceful/restart поведение подтверждают scoped fixtures. Следующая frontend EXE/API приёмка остаётся вF79.

- [x] **Сохранить baseline.** Сохранены [отчёт](../docs/LOCAL_BACKEND_VERIFICATION_REPORT.md), inventory, failed/successful logs/TRX, isolated runtime manifests. 77–88 могут использовать scoped baseline; он не доказывает более поздние79/80 binaries.

- [ ] **Принять новую пользовательскую схему.** База пользователя сохранила19 migrations; новые20–23 и соответствующие binaries туда не развернуты. [Конкретный rollout proposal](../docs/USER_DATABASE_SCHEMA23_ROLLOUT.md) содержит четыре migration IDs, reviewed deploy.sql SHA256, backup/restore rehearsal, exact target и финальную точку согласования. Новые scripts `Start-Local -ValidateOnly` и `Apply-LocalMigrations -WhatIf` PASS только с read-only preflight:19/23, ProcessStarted=false/MigrationApplied=false. Реальные backup/DDL/restart не выполнялись. Это открытый deployment/configuration gate; не компенсирован ни disposable PASS, ни чтением secret.

## Исходные основания

- [docs/LOCAL_DATABASE_SETUP.md](../docs/LOCAL_DATABASE_SETUP.md) — существующая инструкция PostgreSQL/User Secrets/Rider/readiness.
- [docs/BACKEND_STARTUP_DIAGNOSTICS_REPORT.md](../docs/BACKEND_STARTUP_DIAGNOSTICS_REPORT.md) — сохранённый исторический результат 75 и пределы его проверки.
- [RobloxTrendsWebApi/Program.cs](../RobloxTrendsWebApi/Program.cs) — DI, LocalDesktop и conditional persistence registration.
- [src/Roblox.Trends.Worker/Program.cs](../src/Roblox.Trends.Worker/Program.cs) — проверка connection и composition worker roles.

## Зависимости и gates

Связанных обязательных предварительных задач нет; независимый этап можно начать после чтения сводного плана.

## Будущие проверки

Locked restore/Release build, unit/Contracts suites, disposable PostgreSQL18, startup/readiness и безопасный read smoke выполнены в записанном объёме. Новая пользовательская схема и последующие79/80 binaries требуют самостоятельной актуальной проверки.

## Фактический прогресс и точка продолжения

Текущий cleanup checkpoint: оба owned PostgreSQL fixture (51467 и 55879) остановлены после свежей SQL-проверки datadir/role/database/port; [stop evidence](../artifacts/verification/owned-postgres-stop.json). Owned API/native/Redis процессы завершены. Логи и synthetic data files сохранены в ignored artifacts, это не живые сервисы для клиента. Пользовательская БД 1234 не затрагивалась; её rollout явно отложен пользователем.

Изолированный baseline77/84 принят по свежим build/tests/actual runtime evidence; [отчёт](../docs/LOCAL_BACKEND_VERIFICATION_REPORT.md) содержит команды, environment failures и пределы доказательства. API5167 и owned cluster51467 временно оставлены для следующих проверок, точные PID/identity в manifests. Перед reuse подтвердить actual process/readiness; наличие state-файла не означает живой процесс. Пользовательская БД/секреты не изменены. Продолжение — новые binary проверки после79/80 и отдельный разрешённый rollout пользовательской схемы; пока остаётся открытым соответствующий gate. Номер76 не заменяет историческую75.

