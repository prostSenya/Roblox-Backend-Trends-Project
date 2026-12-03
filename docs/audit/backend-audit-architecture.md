# Архитектура backend

Проверяемый объект — рабочее дерево с HEAD `3ff6d34` и существующими локальными изменениями TASK 91–113. Целевой runtime — .NET 10. PostgreSQL хранит авторитетное состояние, Redis обслуживает воспроизводимый кэш. API и Worker — разные точки композиции.

| Проекты | Роль и зависимости |
|---|---|
| Domain, Contracts | Независимые типы домена и публичные DTO. |
| Application | Сценарии, порты, job handlers, аналитические политики. Ссылается на Domain и Contracts. |
| Adapters.Roblox, YouTube, TikTok, GoogleTrends, Wordstat | Каждый реализует интерфейсы Application. Наличие реализации не устанавливает готовность живого источника. |
| Infrastructure.Sources | Композиция адаптеров и HTTP clients. |
| Infrastructure.Persistence | Реализации портов, EF, Npgsql, SQL очередей и аналитических выборок. |
| Infrastructure.Analysis, Cache, GoogleDrive | Реализация аналитики, cache-aside и внешнего экспорта. Все три зависят от Persistence и Application. |
| Worker | Композиция persistence, analysis, sources, Drive. Планировщики и исполнители включаются по режиму процесса. |
| API | Маршруты, auth, DTO и readiness. Ссылается на Application, Analysis, Sources, Cache, Drive. Persistence доступен транзитивно. |
| Пять тестовых проектов | Общие, Persistence, Contracts, Cache и Export. Persistence также собирает AnalyticsResearchExport транзитивно. |
| Инструменты вне solution | AnalyticsDiagnostics, AnalyticsResearchExport и MigrationFixture используют Persistence. |

Граф `ProjectReference` ацикличен. [Solution](../../RobloxTrendsWebApi.sln)

## Рабочие цепочки

- Discovery получает UniverseId, сохраняет происхождение и пополняет каталог. Далее статистика обогащает наблюдениями, метаданные нужны для Genre и правил классификации, а отдельный Candidate Monitoring материализует qualification.
- API выбирает пользовательские и исследовательские представления через зарегистрированные порты. При отсутствующей БД остаются `UnconfiguredBackend` и readiness fallback. Успешный запуск хоста сам по себе даёт только ограниченную гарантию готовности.
- Worker регистрирует scoped handlers и singleton настройки, затем условно подключает TrendWorker, Discovery workers, research scheduler, catalog statistics, scan, alerts, lifecycle и supervisor. Shared budget HTTP handler открывает scope для доступа к бюджету. Статическое чтение основных регистраций прямого захвата scoped DbContext singleton-сервисом не выявило. [Worker composition](../../src/Roblox.Trends.Worker/Program.cs), [API composition](../../RobloxTrendsWebApi/Program.cs), [HTTP composition](../../src/Roblox.Trends.Infrastructure.Sources/SourceRegistration.cs)
- CancellationToken передаётся в основных циклах и SQL. Найденный риск занятия единственного исполнителя долгим обслуживанием описан в разделе БД. Настроенные 90 секунд остановки systemd подтверждают конфигурацию пакета. Восстановление после SIGKILL и превышения этого времени требует отдельного испытания с повторной выдачей lease. [Worker unit](../../deploy/linux-x64/roblox-trends-worker@.service)

## Риски связности и фактическая интеграция

**AR-01. P2. Архитектурный риск, подтверждённая структура.** Наличие обработчика, запуска таймера, фильтра claim и источника задаётся в разных местах. Это позволяет корректно запустить процесс с несовместимым набором ролей и оставить работу без потребителя. Ожидается наблюдаемая карта эффективных ролей и типов задач. Проверять её следует на Linux assembly/config соответствующего release и с фактическим claim. Альтернатива — добавить read-only снимок маршрутизации и сверять его при доставке. Сложность средняя, риск изменения запусков средний. Критерий — каждая включённая очередь отображает scheduler, исполнитель, последний успех и причины пропусков. [Worker](../../src/Roblox.Trends.Worker/Program.cs), [очереди и Discovery](backend-audit-discovery.md)

**AR-02. P3. Архитектурный риск, подтверждённая структура.** API опирается на транзитивную ссылку Persistence, которая приходит от сразу нескольких инфраструктурных проектов. Изменение инфраструктурного графа может повлиять на компоновку хоста. Ожидаются явные зависимости точек композиции. Прямая ссылка API → Persistence занимает малый объём работы. Альтернатива — сохранить текущий граф и закрепить architecture check. Риск низкий, критерий — solution build и неизменная карта DI/публичных маршрутов.

Три семейства аналитики имеют потребителей и собственную семантику: live qualification и rankings, snapshot TrendScore, исследовательский temporal V2. Удаление прежних веток потребовало бы миграции результатов и контрактов. Без поиска внешних потребителей код, видимый только через API или запуск по флагу, нельзя считать мёртвым. V2 подтверждён в tooling, его operational интеграция ещё открыта. [Аналитика](backend-audit-analytics.md)
