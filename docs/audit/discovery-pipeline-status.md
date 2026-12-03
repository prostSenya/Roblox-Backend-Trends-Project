# Discovery на трёх снимках VPS

## Наблюдаемый результат

Сравнены множества UniverseId и значения LastDiscoveredUtc и CensusSources для каждого ID во всех трёх экспортированных CSV. В каждом срезе 3309 игр, из них 3267 с действующим Discovery origin и 1962 без Genre. Максимальный LastDiscoveredUtc одинаков — 27 ноября 2026 года, 05:45:58.788146 UTC. Между соседними срезами ни один ID не добавлен и не удалён, значения LastDiscoveredUtc и CensusSources не изменились. Это подтверждает отсутствие видимого продвижения Discovery среди экспортированных игр. Короткоживущие записи могли появиться и истечь между срезами. Отсутствие прогресса экспорта также не измеряет количество HTTP-вызовов или повторное обнаружение старых игр. [30 ноября](../../artifacts/verification/task113/delivery/games-analytics.csv), [1 декабря](../../artifacts/verification/task113-refresh-20261201/delivery/games-analytics.csv), [2 декабря](../../artifacts/verification/task113-refresh-20261202/delivery/games-analytics.csv).

На каждом срезе 3219 игр имели хотя бы одно сопоставимое CCU, у 90 таких точек не было. Между соседними срезами ни один ID не перешёл из нулевого в ненулевое число сопоставимых CCU или Visits или обратно. Режимы не изменились ни у одного ID, 2544 Active и 765 Charts. Это наблюдение по экспортируемому окну. Первое сохранённое измерение за всю жизнь игры и переходы между моментами выгрузки этим сравнением не устанавливаются.

| Семейство | Подтверждённое состояние | Какие данные различат причины |
|---|---|---|
| Top Trending и Up-and-Coming | Legacy producer создавал очередные объединённые jobs. По обеим датам отсутствуют раздельные результаты по конкретным chart routes. | Для каждой chart route взять последнее успешное fetchedAt, число принятых IDs и раздельные состояния provider и commit. |
| Genre Discovery | Отдельная очередь выросла с 3 до 5. Количество отсутствующих Genre в экспорте постоянно. | Проверить run coverage и новые provenance по genre/sort; отдельно сверить metadata и effective charts settings. |
| Search | 21 queued во всех срезах, старейший available_at от 23 октября. По календарю попадает на период исторического bootstrap. Принадлежность строк к планам в сохранённой агрегированной выборке отсутствует. | Снять plan_key, retained work status и expiry для этих 21 записей. Сверить действующие параметры Search у scheduler и collection. |
| Recommendations | Четыре исторических failed во всех срезах. Ранее были сохранены результаты, после этого статистика текущего окна отсутствует. | Проверить producer/consumer opt-in, seeded roots, lease, provider grants и latest committed origins. |
| Developer Portfolio | Одна историческая failed во всех срезах. Текущие планы и качество creator seeds неизвестны. | Проверить число verified seeds, staged roots и причины отказов provider, ограничения по scope и разрешениям. |
| Universe Scan | В переданных очередях отсутствуют retained queued/running/failed данного типа, реестр пуст по исходным наблюдениям. Последний postflight показывает активные процессы scheduler и collection. | Сверить scan flags обоих процессов, DB CatalogMaintenance/CandidateMonitoring, latest outcome, completed history и checkpoint. Пустая очередь допускает выключенный контур, безрезультатные завершения и отсутствие seed. |

Отсутствие строк в агрегате очереди не устанавливает, запускался ли источник. Последний postflight подтверждает активность процессов и release statistics104, но не effective job profiles. [Очереди](queue-throughput-analysis.md), [postflight](../../artifacts/verification/task113-refresh-20261202/postflight.json), [исторический Expanded Discovery](../VPS_EXPANDED_DISCOVERY.md), [полная карта Discovery](backend-audit-discovery.md).

## Q-07 воспроизведён в PostgreSQL

Новая PostgreSQL-фикстура проверяет фактическую транзакцию Periodic Search. Она создаёт Search plan с ускоренным окончанием через 5 секунд, выполняет staging, claim и fenced completion страницы с единственным origin для новой игры. Перед окончанием плана игра видна в ListCandidatesAsync и включена в universe_candidate_eligibility. После истечения по реальным часам PostgreSQL origin и игра скрыты в read model, а monitoring eligibility снята. При этом долгоживущая строка discovery_candidates всё ещё физически присутствует и активна. Данные не переписывались, retention triggers оставались включены.

Существующие тесты независимо проверяют сохранение bootstrap origin после deadline и точное ограничение origin сроком реального recurring Search плана. Новый тест фиксирует последствие текущего поведения, поэтому зелёный статус означает воспроизведение, а критерий для будущего исправления должен требовать обратного результата по видимости и eligibility. Для Recommendations и Developer механизм выбора origin expiry общий, локальный end-to-end прогон здесь относится к Search. Production-вклад по этим тестам не измерен. [Фикстура](../../tests/Roblox.Trends.Persistence.Tests/DiscoveryBootstrapRetentionTests.cs), [реализация](../../src/Roblox.Trends.Infrastructure.Persistence/PostgresDiscoveryWorkQueue.cs).

Локальный прогон на PostgreSQL fixture с отдельной временной базой и без обращений к Roblox.

```powershell
dotnet test tests/Roblox.Trends.Persistence.Tests/Roblox.Trends.Persistence.Tests.csproj --no-restore --filter FullyQualifiedName~DiscoveryBootstrapRetentionTests --verbosity quiet
```

3 passed, 0 failed, 0 skipped, 17 секунд. Код приложения и production не менялись.
