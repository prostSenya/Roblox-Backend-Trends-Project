# 93 — Ожидание разрешения Roblox без расхода попыток

Статус: в работе, 2026-10-23. Пользователь поручил исправить shared_rate_limited после диагноза по скриншоту и live API.

## Проблема и результат

В12:25UTC live API показал857 failed jobs всего, в том числе146 catalog_statistics; выборка последних пяти batch failures подтвердила shared_rate_limited и attempt3/3. Локальный shared gate не разрешает HTTP; Worker ошибочно направляет это в FailOrRetry и исчерпывает MaxAttempts. Все2524 retained игры уже имели наблюдения, что не доказывает пяти минут freshness.

Требуется отдельный durable defer: сохранить RetryAt, освободить lease, вернуть только increment текущего claim, сохранить предыдущие настоящие failures и immutable expiry. Повторный defer чужого/истёкшего lease не меняет строку. Обычные HTTP/provider errors остаются bounded retries; бюджет24/min/2500ms и Retry-After не повышаются. Положительная задержка предотвращает горячий цикл; ожидание свыше разрешённого retry budget не укорачивается.

## Приёмка

- [ ] Queue regression RED, безопасный DeferAsync и actual-PG повторные ожидания/ownership/expiry — в работе.
- [ ] Worker routes collection/statistics/metadata/discovery в defer, ошибки provider остаются failures — в работе.
- [ ] Charts/Genre shared-denial не теряет RetryAt в completed unavailable DTO — отдельный adapter regression в работе.
- [ ] Scoped regression, Linux publish/runtime и small update поверх TASK92 — ожидают код.
- [ ] Применение VPS и live-подтверждение новых deferred jobs — отдельно, не выполнены.

## Границы и связи

[92](TASK_92_BATCH_CATALOG_STATISTICS.md) установлен: actual API подтвердил catalog_statistics jobs/новые heartbeats. [91](TASK_91_DAILY_DISCOVERY_BOOTSTRAP.md) deadline сохраняется. Contracts1.1.0/schema23/runtime10.0.13 и metadata/statistics cadence не меняются. Ранее failed jobs автоматически не возрождаются: история сохраняется, новые циклы измерений продолжают покрывать каталог. Обновление не очищает DB и не меняет credentials.

## Проверки и продолжение

Production read-only symptom capture выполнен. Тесты очереди/Worker/adapter готовятся до исправления; пакет и внешний rollout пока не приняты. Текущая точка — согласованный additive IJobQueue.DeferAsync, local reason shared_rate_limited; shared_budget_unavailable не маскируется нормальным ожиданием.
