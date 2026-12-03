# Ожидание квоты без исчерпания попыток — TASK93

Статус: локальная реализация и проверки в работе; на VPS не применено.

Причина: local shared gate отказывает до RetryAt, не отправляя HTTP. Раньше такой отказ попадал в FailOrRetry, а каждый claim расходовал попытку; после3 ожиданий job становился failed. Скриншот и read-only API подтвердили этот путь у collection и catalog_statistics (146 failed batches на12:25UTC23октября). Это не доказательство блокировки аккаунта/IP Roblox: код общий для локального budget/spacing и сохранённого provider cooldown.

Новый путь допускает только shared_rate_limited. Живой владелец lease атомарно переносит job в queued до разрешённого UTC времени, возвращает ровно increment своего claim, очищает lease и сохраняет prior genuine failures. Если RetryAt отсутствует/прошёл, минимальная положительная задержка1sec. Пропуск/отсутствие DB координатора shared_budget_unavailable остаётся ошибкой; фактические HTTP/provider failures продолжают bounded retry. Ожидание>1day не сокращается. Job expiry остаётся прежним, доступность ограничена TTL, после expiry HTTP невозможен.

Charts/Genre теперь передают raw local denial с RetryAt до Worker вместо записи completed/unavailable run. Periodic и one-shot discovery используют тот же durable defer. Обычные collection/statistics/metadata получают причину через JobExecutionException, raw Charts поддержан. Бюджет24/min, spacing2500ms и общий provider cooldown неизменны. Новые unlimited внешние запросы не создаются: каждый фактический HTTP по-прежнему требует разрешения.

Прежние failed jobs остаются историей и автоматически не сбрасываются. Новые интервалы пакетного сбора продолжают проверять каталог; после update новые ожидания появляются как queued/deferred/retry_wait в зависимости от сохранённых прошлых attempts. Старые красные строки сами не исчезнут. Контракты1.1.0, SQL23, runtime10.0.13, токены, конфиги, deadlines91/state92 и история сохраняются.

Приёмка: adapter regression RED2/2 до исправления, после — scoped30 PASS; Worker actual-path RED до исправления, после scoped41 PASS. Queue actual-PG regression RED4/4 до реализации и первые4 GREEN, расширенная проверка завершается. Main/Linux/tiny update дополняются после фактических результатов.

Связи: [93](../Tasks/TASK_93_QUOTA_DEFERRAL.md), [92](VPS_CATALOG_STATISTICS.md). Внешние изменения не выполнялись; операторский rollout и новые deferred jobs на VPS принимаются отдельно.
