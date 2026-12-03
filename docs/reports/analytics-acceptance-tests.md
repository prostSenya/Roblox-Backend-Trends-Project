# Промежуточная приёмка TASK 105–106: математика и совместимость

Дата: 2026-11-30. Scope: локальный вычислительный срез и неизменность прежней семантики перед отдельным решением о TASK107. TASK107 в рамках этой проверки не начинался. Production, Roblox API и пользовательская БД не использовались.

## Фактически выполненные проверки

Повторно выполнена команда на актуальной уже собранной main test assembly:

```powershell
dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj --filter "FullyQualifiedName~TemporalCcuCalculatorTests|FullyQualifiedName~TemporalVisitsCalculatorTests|FullyQualifiedName~GameGrowth|FullyQualifiedName~GameQualification|FullyQualifiedName~UniverseCandidatePolicy" --no-build --no-restore --verbosity minimal
```

Результат: **69/69 PASS,0 FAIL,0 SKIP**,236ms тестовых случаев. Это37 temporal cases и32 прежних Growth/Qualification/UniverseCandidatePolicy cases. Сборка в этой команде намеренно не повторялась: исходники калькуляторов и тестов после предыдущего успешного build не менялись, параллельный exporter готовился отдельно.

```powershell
dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj --filter FullyQualifiedName~ContractSerializationTests --no-build --no-restore --verbosity minimal
```

Результат: **2/2 PASS,0 FAIL,0 SKIP**,80ms. Проверены precision decimal, zero против null, JSON round-trip, UTC и provenance опубликованных DTO. Это конкретные serialization fixtures, не полная приёмка отдельного desktop-клиента.

`git diff` для `GameGrowthCalculator`, `GameGrowthPolicy`, `GameQualificationEvaluator`, `UniverseCandidatePolicy` и каталога `src/Roblox.Trends.Contracts` пуст. Поиск ссылок на новые калькуляторы в `src` и API не нашёл operational потребителей: новые функции используются диагностическим CLI и тестами; новая математика не подключена к qualification/promotion/exclusion.

Ранее в этом же выполнении полный main suite после Visits adjacent был **956/956 PASS,0 SKIP**,13s; это отдельный предыдущий прогон, не результат текущего targeted запуска. PostgreSQL parity/retention проверяются отдельно владельцем diagnostics; их результаты не подменяются pure tests этого отчёта.

## Проверенная семантика

| Область | Проверка и результат |
|---|---|
| CCU weighting | 18h×2000+6h×10000 даёт4000; дополнительные вечерние наблюдения не меняют среднее. Legacy SampledMean сохраняет собственную отличающуюся семантику. |
| Границы | Полуоткрытые CCU окна, clipping carry-in, единый UTC as-of; точка на правом краю не добавляет длительность и не дублируется в соседних средних. |
| Пропуски | MaximumCarry ограничивает каждый сегмент, longest gap включает голову/внутренние пробелы/хвост. Предварительное среднее по covered time отделено от MeanForTrend. |
| Quality | Проверяются total coverage и каждая равная по времени часть; stale последний contributing sample не проходит благодаря высокой общей coverage. Coarse6h история не принимается за5min при заданном профиле. |
| Недостоверные точки | Identical duplicates дедуплицируются; conflict/negative останавливают прошлое значение и блокируют confirmed mean затронутого окна. Будущие точки не влияют; UTC timestamps валидируются. |
| Zero/missing | Реальный ноль остаётся нулём; пустая история — null/no_coverage. Zero baseline сохраняет абсолютную delta, percentage null с причиной. |
| Adjacent CCU |24h/3d/7d равные соседние окна с общим as-of, разная cadence; новая короткая история не получает выдуманный7d growth. |
| Visits | Накопительный счётчик не усредняется. Нужны точные реальные endpoints; reset, conflict, negative и long interval исключают rate. Разные интервалы нормализуются по фактической длительности. |
| Adjacent Visits |2h/24h/3d/7d при irregular cadence: delta rates и percent; reset в любом окне или missing boundary блокируют сравнение, причины обоих исходных окон сохраняются. |
| Численные границы | Checked decimal overflow даёт явный numeric/rate/percent reason; недоступный процент не уничтожает пригодную абсолютную delta. |
| Legacy lifecycle | Прежние single/short history, stale/baseline tolerance, reset/conflict, reserve/probe/charts и terminal campaign cases остаются GREEN. |

## Review и ограничения

Владелец temporal implementation повторно изучил обе функции и тесты; математические изменения при этой приёмке не вносились. Отдельный агент audit выполнил peer review CCU/Visits: half-open bounds, carry, barriers, gap/part coverage, stale tail, future, zero/overflow. Actionable defects не выявлены. Peer review — чтение исходников; приведённые69+2 cases запускал владелец temporal, а не peer reviewer.

Вывод ограничен технической корректностью локального draft policy. Профили выбираются явно,15min/85% не стали operational defaults. Сопоставимость source/metric/unit/scope, целочисленный CCU и retention обеспечиваются reader перед pure calculator. PeakObserved исключает carry-in и не обещает истинный пик между измерениями. Exact-edge Visits может оставлять реальные irregular окна insufficient; это явная консервативная семантика, не разрешение интерполировать посещения. Переполнение промежуточной weighted sum даёт null даже для математически представимого среднего экстремальных decimal inputs; практический integerCCU и явная диагностика сохраняются.

Калибровка на реальной истории, predictive usefulness, same-weekday показатель, публичная интеграция research signal и desktop-приёмка не подтверждались. Новый research exporter проверяется отдельно после реализации; текущие результаты не означают его готовность.

## Peer review research exporter и повторная regression после его сборки

Проверены `tools/AnalyticsResearchExport/{ResearchExportWriter,OfflineResearchSource,Program}.cs`, `PostgresAnalyticsResearchReader.cs` и5 actual-PG fixtures `AnalyticsResearchExportTests`. Этот review выполнен другим агентом, чем автор exporter; production не читался. Математика не менялась.

Подтверждено чтением кода:

- Writer повторно использует TASK106 pure calculators; CurrentCCU отдельно требует единственное значение последнего timestamp и explicit freshness, отсутствующие значения остаются blank. MeanForTrend и preliminary observed-time mean разнесены; соседние окна имеют общий as-of.
- PG source — собственная repeatable-read read-only транзакция; retention visibility фиксируется отдельно от as-of, SQL ограничивает comparable scope/unit/quality/integer values, point windows и persisted/observed<=as-of. Corpus собирает distinct union четырёх retained источников без eligibility/CCU фильтра. Keyset pages и per-game cap fail closed;50001 наблюдение не становится молчаливой truncation.
- Conflicting values с разными row IDs сохраняются для вычислителя; identical duplicates временного ряда дедуплицирует математический слой, raw lineage сохраняет row IDs. CSV использует invariant decimal/UTC, RFC4180 quoting и formula escaping с сохранением настоящих numeric negative metrics.
- Writer публикует только готовую новую директорию после успешного source completion, flush и manifest; cancellation/capacity/truncated offline input не оставляют полный экспорт. Gzip offline source сохраняет JSONL counts, bounds и per-row identity/cohort checks.

Замечание перед приёмкой: optional `LastCcuObservedAtUtc`/`LastVisitsObservedAtUtc` в offline game не проверялись на UTC/<=as-of; future fallback timestamp при пустой observations мог дать отрицательный CurrentAgeSeconds. Также offline summary допускал VisibilityUtc<AsOfUtc, чего PG source не создаёт. Замечание отправлено владельцу exporter для обсуждения и воспроизводимого regression; самостоятельно исходники не исправлялись. Это finding по входной lineage/диагностике, не ошибка time-weighted математики. Статус устранения должен быть дополнен после фактического результата владельца.

На собранном graph нового exporter фактически выполнены:

```powershell
dotnet test tests/Roblox.Trends.Tests/Roblox.Trends.Tests.csproj --no-build --no-restore --verbosity minimal
```

**956/956 PASS,0 FAIL,0 SKIP**,28s.

```powershell
dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --no-build --no-restore --verbosity minimal --filter "FullyQualifiedName~GameGrowthReaderTests|FullyQualifiedName~CatalogBrowseOptimizationTests|FullyQualifiedName~CatalogStatisticsSchedulingOptimizationTests|FullyQualifiedName~CatalogStatisticsHandlerTests|FullyQualifiedName~JobPermitDeferralTests|FullyQualifiedName~UniverseCandidateLifecycleTests"
```

**35/35 PASS,0 FAIL,0 SKIP**,16s. Только disposable fixtures; timing-sensitive corpus performance suites не запускались.

```powershell
dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --filter FullyQualifiedName~AnalyticsResearchExportTests --no-build --no-restore --verbosity minimal
```

**5/5 PASS,0 FAIL,0 SKIP**,3s: corpus106games/2pages/concurrent snapshot, CSV weighting/thematic provenance и PG→gzipoffline byte parity/truncation, cancellation atomicity, formula escaping, cap50001 fail-closed. Эти5 существующих fixtures не покрывали замечание о malformed optional offline timestamps; их GREEN не закрывает это finding.

## Проверки промежуточной приёмки на реальных данных

- После исправления проверки UTC и полноты offline-снимка и добавления 14-дневного покрытия повторены AnalyticsResearchExportTests и AnalyticsDiagnosticsTests вместе. **17/17 PASS**, без пропусков, 11 секунд. Тесты проверяют отклонение несовместимых timestamps, целостность выгрузки и PostgreSQL-фикстуры.
- Локальная сборка compact JSONL проверена **14 Python-тестами**. Проверяются большие целые числа, дедупликация, UTC, ограничения на объём и отказ при обрыве входа.
- На VPS первые индексные пробы превысили восьмисекундный лимит запроса. Последующая проба полнотабличного курсора остановилась на первой порции по 30-секундному лимиту. Эти выгрузки отклонены. Итоговый снимок получен одной транзакцией repeatable read в режиме read-only. Запросы читали диапазоны heap до 8 МиБ с лимитом 8 секунд. Всего 1494 диапазона, максимальная длительность чтения диапазона 2,668 секунды, весь сбор 1190,219 секунды.
- Снимок на 2026-11-30 07:06:38.055808 UTC содержит 3309 игр и 6 121 630 сопоставимых строк наблюдений. Свежие наблюдения продолжают появляться, но 3309 сохранённых снимков qualification устарели по правилу 8 часов. За 24 часа на отдельном операционном срезе зафиксировано 307 ошибок catalog_statistics с кодом invalid_source_response. Причина ответа источника требует отдельной диагностики.
- После извлечения проверены пять активных служб, release statistics104-d0a1a783ccc73847, отзыв временного SSH-ключа и отказ повторного входа им. Тесты совместимости подтверждают локальные сценарии. Состояние очереди VPS отражено в диагностике отдельно.
