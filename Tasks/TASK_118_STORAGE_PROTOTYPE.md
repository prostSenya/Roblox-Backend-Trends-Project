# TASK 118 / 111 — Offline storage prototype

Дата: 2026-12-04. Статус: **исследовательский прототип, локальная Python-проверка и выбранные .NET тесты выполнены; PostgreSQL gate открыт**. Пользователь поручил изучить присланный backend и начать оптимизацию хранения. Приоритет — сохранение истории и уменьшение нагрузки, не deployment.

## Выполнено

- [x] Сверены три архива исходников: все 20 проектов solution присутствуют. AGENTS.md прочитан; `.agents/references/` в переданных архивах отсутствует. TASK 115, 106, 111 и отчёты аудита использованы как контекст.
- [x] Создан `scripts/Prototype-CompactHistory.py`: lossless-проекция полей тематической CSV TASK 113 в SQLite samples, исходное нормализованное представление, отдельные часовые и шестичасовые агрегаты. Никаких запросов к VPS/Roblox.
- [x] 519 788 исходных строк CCU/Visits, 259 894 compact rows, 519 788 восстановленных строк. 4077/4077 совпадений шестичасового CCU с прямым расчётом. Размеры и ограничения в `docs/storage/STORAGE_PROTOTYPE_REPORT.md`.
- [x] Python-тесты 9/9 PASS, включая 200 seeded random cases, missing/conflicting samples, Favorites fixture, exact-boundary Visits, UTC precision.
- [x] Добавлен исследовательский C# `HistoricalCcuRollupCalculator` на существующем TASK 106: часовые sufficient statistics, объединение 6/12/24 часов, проверка UTC/as-of/profile, coverage и gaps. Существующий Calculate не подключён к rollups и сохраняет формулы. Добавлены xUnit cases.
- [x] Пользователь подтвердил сборку .NET 10 и 44/44 отфильтрованных xUnit тестов HistoricalCcuRollup/TemporalCcu/TemporalVisits, 0 skipped. Полный suite не запускался в этом подтверждении.
- [ ] Полная production-compatible модель compact samples: сохранение исходных hashes, expiry, collected/window times, provenance, source version, identity/conflict semantics, historical API. SQLite CSV не содержит всех этих полей.
- [ ] Actual PG 18 benchmark с эквивалентными indexes, triggers, idempotency, events и read paths; retention lineage, partial rebuild, late arrivals, reset, crash и rollback.
- [ ] Решение по monitoring_events после инвентаризации потребителей API, проверка backup/restore и миграция на отдельном диске с owner approval.

Никаких schema migrations, SQL DROP/DELETE/TRUNCATE, изменения retention, production deployment, очистки очередей, изменения частоты сбора или operational qualification. TASK 115 остаётся открытой; TASK 111 не закрывается исследовательским прототипом. Связанные: TASK 106, 118, 122, 123.

## TASK 118/B — PostgreSQL lab

- [x] Добавлена изолированная схема samples + fallback + full projection, сохраняющая индивидуальные observation IDs, hashes, expiry и provenance для узкого official profile.
- [x] Добавлены 2 теста на disposable PostgreSQL: round-trip и physical size benchmark; SQL guard и local-only fixture.
- [ ] Запуск новых тестов на ПК пользователя, измерение 100k samples, затем PG18 benchmark на проверенной локальной копии.
- [ ] Live writer/readers, global identity, cleanup по slots, event contract, aggregates persistence, миграция и deployment не выполнены.

[Описание и запуск](../docs/storage/POSTGRES_COMPACT_HISTORY_LAB.md).
