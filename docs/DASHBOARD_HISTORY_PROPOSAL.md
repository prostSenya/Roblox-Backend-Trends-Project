# Предложение данных Overview — TASK 84 / F80

Дата: 2026-10-21. **Статус: пользователь принял daily KPI history в текущем чате.** Реализованные research feed, report list и snapshot rankings сохраняют самостоятельные контракты. Начата реализация описанных history/KPI полей; package/runtime/consumer gate ещё проверяется.

## Предлагаемый первый history-контур

Сохраняются четыре действующих KPI Overview: retained Universe IDs, впервые замеченные в retained evidence за последние 7 дней, fresh qualified rising и active monitoring pool. Источник каждого — существующий PostgreSQL reader. Их определения, unknown/stale denominator, actual as-of и policy version сохраняются.

Ежедневно после 00:05 UTC opt-in worker записывает один immutable capture текущего дня. Все новые переключатели выключены по умолчанию. Capture выполняет только существующие DB reads, не создаёт provider/jobs. После простоя записывается текущий день; пропущенные дни остаются `not_captured`. Четыре чтения могут иметь разные actual as-of: capture сообщает время начала/завершения и исходные clocks, не обещает общую транзакционную фотографию каталога.

Хранение — отдельная прикладная таблица с unique `(policyVersion, UTC day)`, first-persist expiry не позднее 45 дней, обычным cleanup и немедленным скрытием expired строк. Конкурентные процессы записывают один capture. Повторный tick не обновляет его и не продлевает TTL. Ошибка storage/read не становится нулём или завершённым capture; повтор разрешён только для текущего дня.

Read-only history принимает `historyDays=7|14|30`, максимум 30 UTC дней/четыре ряда. Возвращает каждый календарный день с capture либо явным пробелом, исходными count units, scope/policy/as-of и cautions. UI показывает отдельные ряды с названиями и единицами. Выбор 7/14/30 меняет только показ history; не объявляется фильтром всех KPI и feed. Region/language остаются unavailable, пока соответствующие readers не поддерживают такой scope.

Для каждого KPI сервер возвращает изменение между двумя соседними **записанными календарными днями** только при совпадении policy/scope. Абсолютная разница — current minus previous; процент — `100 × (current - previous) / previous` при previous > 0. При нулевой базе процент null с `zero_baseline`; при пробеле, смене policy или отсутствии значения — null с точной причиной. Сравнение через пропущенный день не обозначается ежедневным изменением. Current KPI остаётся живым reader-результатом; history comparison подписывается датами captures и не приклеивается к более свежему live value.

## Product scores и граница нормализации

Уже реализованные v7 scores, components, missing reasons и медианы групп показываются для **явно выбранного immutable SnapshotId**, с периодом, cohort и experimental/not_validated warning. Эти значения доступны через snapshot/rankings и не требуют новой формулы Overview.

Общий исторический график Growth/External Interest/Opportunity 0..1 из PNG в этот первый контур **не входит**. Нормализация v7 зависит от metric cohort и контекста конкретного snapshot: склеивание разных retained snapshots изменяет reference scale. До отдельной политики fixed historical cohort/reference такой график остаётся открытым продуктовым gap, а не изображается из Visits/CCU или median разных snapshots. Предлагаемый UI заменяет демонстрационный график реальной историей четырёх записанных KPI.

## Критерии локальной приёмки

- Граничные UTC дни, first capture, zero baseline, missing day, policy change, null и known zero.
- Реальный PostgreSQL: concurrent one winner, immutable replay, точный expiry, cleanup, отсутствие backfill и bounded 30-day read.
- HTTP: validation до storage, no-store, unconfigured/error/empty различаются, GET без side effects/provider calls.
- Exact Contracts package и WinForms: отсутствие клиентских вычислений, dates/units/gaps, old-response cancellation, narrow/wide native layout.

Предлагаемое решение: принять daily KPI history с отдельными units и сохранить fixed-reference product-score history отдельной будущей задачей. Если требуется именно общий исторический score 0..1 сейчас, сначала согласуется его отдельная политика, cohort/reference и источник накопления данных; настоящее предложение его не подменяет.
