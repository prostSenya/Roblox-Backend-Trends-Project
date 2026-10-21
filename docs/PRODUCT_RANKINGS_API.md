# Рейтинги выбранного immutable snapshot

Дата: 2026-10-21. Срез [TASK81](history/BACKEND_81_SNAPSHOT_RANKINGS_ACCEPTANCE.md) принят на backend: девять domain/application/HTTP и два real-PG сценария PASS, текущий main883/PG299 PASS. Contracts1.1.0 опубликован/импортирован; typed/native consumer и actual API wire rollout выполняются. Реальная калибровка v7 открыта.

## Явный контекст

`GET /api/v1/snapshots/{snapshotId}/rankings/games` возвращает `ProductGameRankingPageDto`; `/rankings/labels` — `ProductLabelRankingPageDto`. Обе страницы содержат `ProductRankingContextDto`: тот же SnapshotId, algorithm version, CreatedAtUtc, PeriodStartUtc/PeriodEndUtc, полный CohortGames, captured membership scope, Experimental, CalibrationStatus и ограничения. Нельзя выдавать этот результат за текущую весь-платформенную статистику.

Новый ranking поддерживает v7-product-pilot с соответствующей ProductPolicy. Для старого snapshot новые product rankings возвращают503/code `product_ranking_policy_unavailable`; существующие open/download/JSON/CSV старого snapshot продолжают работать. Не подставляется случайный последний score из другого snapshot. Missing/expired ID возвращает404; storage unavailable остаётся503; malformed query —400. Ответы no-store, GET не создаёт jobs и не обращается к providers.

## Страницы игр

Query: page1..1000000, pageSize1..100 (по умолчанию1/25), sortBy `opportunity|growth|popularity|name`; bounded search≤200, mechanic/theme≤80 и phase. Текстовые фильтры и фазы проверяются на сервере. Фильтр mechanic/theme использует **captured accepted/current reviewed membership** этого snapshot, а не сегодняшние labels и не произвольное имя primary label.

Числовой порядок descending, null после известных значений; ties разрешаются UniverseId ascending. Имя сортируется ordinal, затем UniverseId. Нормализация и scores не зависят от фильтра/страницы. Возвращаются прежние GameListItemDto значения из выбранного snapshot, PagedResult metadata и отдельные MissingReasons для игр страницы. Нулевой известный score остаётся0, отсутствующий —null.

## Страницы групп

Query: labelType `mechanic|theme|social_format`, sortBy `opportunity|growth|popularity|label`, те же page bounds. Один UniverseId считается один раз внутри каждой группы; пересечения разных групп допустимы и явно не являются unique market totals. Suggested/rejected/непригодные captured labels не входят в membership.

ProductLabelRankingDto содержит Games, VerifiedOwnerGroups, отдельно Popularity/Growth/Opportunity с Value/EligibleGames/VerifiedOwnerGroups/Coverage/MissingReason, Phase, KnownPhaseGames, распределение фаз и причины. Каждая median score рассчитывается по полному membership с принятыми gates: минимум три известных score, две проверенные owner groups и coverage≥0.8. Known zero включается; unknown остаётся в знаменателе coverage. Для чётного количества median — среднее двух центральных values.

Phase использует известный phase denominator, минимум три known-phase games/две verified owner groups и долю одной фазы≥0.6. Порог80% применяется к scores; на phase он не переносится. Hot дополнительно требует принятых median Growth/Popularity≥0.8 и independent confirmation. Иначе возвращается insufficient_history с причинами. Group confidence не изобретается из названий разработчиков: исходная доказанная информация остаётся в score coverage и snapshot explanation.

## Ограничение работы и expiry

Reader загружает ровно один авторитетный retained snapshot через существующий IAnalysisJobs/ISnapshotStore, включая действующий PostgreSQL/Redis visibility fence. Этот snapshot уже ограничен builder контрактом500games/5000captured classifications. Превышение/повтор UniverseId/неверная identity даёт явную unavailable диагностику. Никакого чтения всей games/classifications таблицы или N+1 запросов нет.

Сортировка/группировка выполняются на сервере над этим ограниченным immutable объектом до выдачи страницы. Это осознанный первый projection поверх существующего snapshot, а не новая копия аналитики в БД: расчёт aggregate требует полного captured membership, а не текущей страницы. Отдельные materialized ranking tables/cache вводятся только при подтверждённой измерениями необходимости. [ProductRankingsPersistenceTests](../tests/Roblox.Trends.Persistence.Tests/ProductRankingsPersistenceTests.cs) измеряет реальное read+decode+ranking500games и проверяет отсутствие jobs/tracking; результат будет записан после текущего процесса.

Snapshot expiry ограничен его retained inputs. Истёкший snapshot скрывается до чтения projection, в том числе после cache hit visibility check. Последующая смена live metadata/review не переписывает исторический snapshot. При истечении между запросами следующая страница получает404, не продолжает данные другого snapshot.

## Проверки и передача клиенту

[ProductRankingsTests](../tests/Roblox.Trends.Tests/ProductRankingsTests.cs) проверяет coverage=.8, известный0, unknown owners, phase=.6, Hot boundary, immutable pages/ties/null, captured membership/dedup, unsupported policy, malformed input до storage, HTTP context/no-store/read-only и bounded500 projection. Девять сценариев PASS в `artifacts/verification/task80/product-targeted-attempt3.trx`. Два real-PG сценария добавлены отдельно; новые результаты пока не приписаны.

Новые DTO additive и принадлежат backend. Публикация новой exact Contracts версии/manifest и [F81](../../Roblox-Trends-WinForms/docs/history/FRONTEND_81_ANALYTICS_REPORTS_ACCEPTANCE.md) должны предшествовать клиентскому использованию. Клиент показывает выбранный SnapshotId/период/версию и заметное experimental/not_validated предупреждение рядом с рейтингами; не пересчитывает median/normalization, не выдаёт High confidence за calibrated forecast и открывает именно выбранный snapshot explanation.
