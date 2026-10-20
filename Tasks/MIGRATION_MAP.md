# Карта переноса клиентских задач

Дата: 2026-10-20. Основание — поручение пользователя и [backend 62](../../Roblox-Backend-Trends-Project/Tasks/TASK_62_WINFORMS_TASKS_TRANSFER.md). Единственный активный источник WinForms-требований — `Tasks` этого проекта. В backend остаются ссылки вместо перенесённых документов либо отдельные серверные задачи. Одинаковый номер в двух проектах означает две стороны исходного сценария, а не двух владельцев одной реализации.

| ID | Клиентский владелец | Что остаётся в backend |
| --- | --- | --- |
| 33 | [Спецификация перехода](TASK_33_WINFORMS_MIGRATION.md) | Указатель; серверные требования принадлежат своим задачам |
| 34 | [Contracts/API consumption/auth client](TASK_34_WINFORMS_CONTRACTS.md) | [API/DTO publication/compatibility/security/formulas](../../Roblox-Backend-Trends-Project/Tasks/TASK_34_WINFORMS_CONTRACTS.md) |
| 35 | [Native shell/UX](TASK_35_WINFORMS_SHELL.md) | Указатель |
| 36 | [Каталог/discovery/monitoring UI](TASK_36_WINFORMS_CATALOG_MONITORING.md) | Указатель; API и бизнес-правила в 17–20/23/27/32/50–59 |
| 37 | [Workspace/analysis/import/export UI](TASK_37_WINFORMS_ANALYSIS_WORKSPACE.md) | Указатель; расчёты/сериализация/экспорт в серверных задачах |
| 38 | [Windows UX/IPC/пакет](TASK_38_WINFORMS_RUNTIME_RELEASE.md) | [Supervisor/roles/security/backup/schema/recovery](../../Roblox-Backend-Trends-Project/Tasks/TASK_38_WINFORMS_RUNTIME_RELEASE.md) |
| 39 | [Клиентская/coordinated приёмка](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md) | Указатель; изменение web-serving/БД/security принимается владельцами backend 24/34/38 |
| 50 | [Статусы процессов](TASK_50_MONITORING_PROCESS_HEALTH.md) | [Telemetry/liveness/read API](../../Roblox-Backend-Trends-Project/Tasks/TASK_50_MONITORING_PROCESS_HEALTH.md) |
| 51 | [Покрытие каталога](TASK_51_MONITORING_CATALOG_COVERAGE.md) | [Scope/count/read API](../../Roblox-Backend-Trends-Project/Tasks/TASK_51_MONITORING_CATALOG_COVERAGE.md) |
| 52 | [Очередь заданий](TASK_52_MONITORING_JOB_QUEUE.md) | [Queue projection/attempts/API](../../Roblox-Backend-Trends-Project/Tasks/TASK_52_MONITORING_JOB_QUEUE.md) |
| 53 | [Лента событий](TASK_53_MONITORING_EVENT_FEED.md) | [Event generation/storage/retention/API](../../Roblox-Backend-Trends-Project/Tasks/TASK_53_MONITORING_EVENT_FEED.md) |
| 54 | [Таблица наблюдаемых игр](TASK_54_MONITORED_GAMES_TABLE.md) | [Bounded SQL/read model/pages API](../../Roblox-Backend-Trends-Project/Tasks/TASK_54_MONITORED_GAMES_TABLE.md) |
| 55 | [Карточка роста](TASK_55_GAME_GROWTH_VISUALIZATION.md) | Указатель; только необходимые contract gaps в backend 19/34, формулы здесь не создаются |
| 56 | [Предупреждения](TASK_56_MONITORING_ALERTS.md) | [Incident rules/state/read API](../../Roblox-Backend-Trends-Project/Tasks/TASK_56_MONITORING_ALERTS.md) |
| 57 | [Переключатели scheduler](TASK_57_SCHEDULER_API_CONTROLS.md) | [Persisted control/protected PUT/revision](../../Roblox-Backend-Trends-Project/Tasks/TASK_57_SCHEDULER_API_CONTROLS.md) |
| 59 | [Фильтры/сортировки](TASK_59_CATALOG_FILTERS_SORTING.md) | [SQL filter/sort/current page API](../../Roblox-Backend-Trends-Project/Tasks/TASK_59_CATALOG_FILTERS_SORTING.md) |
| 61 | [Минимальная основа и её проверки](TASK_61_WINFORMS_FOUNDATION.md) | Указатель с сохранением подтверждённого результата |

## История и внешние зависимости

- [16](../../Roblox-Backend-Trends-Project/Tasks/TASK_16_ROBLOX_CHARTS_MONITORING.md) и [21](../../Roblox-Backend-Trends-Project/Tasks/TASK_21_MONITORING_WEB_CLIENT.md) остаются историей первоначальных решений; новый браузерный клиент не разрабатывается.
- [23/A](../../Roblox-Backend-Trends-Project/Tasks/TASK_23_ROBLOX_GENRE_DISCOVERY.md) и [25](../../Roblox-Backend-Trends-Project/Tasks/TASK_25_DISCOVERY_CATALOG_UI.md) — основание native parity: taxonomy L1/L2, memberships/позиции, persisted run/restart и сравнение. Это требования к 36/39, не перенос браузерного кода.
- [24](../../Roblox-Backend-Trends-Project/Tasks/TASK_24_WINDOWS_RELEASE.md) — история и действующий browser release/rollback; удаление backend web-serving не поручается UI.
- [32](../../Roblox-Backend-Trends-Project/Tasks/TASK_32_DISCOVERY_API_ACCEPTANCE.md) — серверный retained read API; [18](../../Roblox-Backend-Trends-Project/Tasks/TASK_18_LOCAL_MONITORING.md)/[19](../../Roblox-Backend-Trends-Project/Tasks/TASK_19_ROBLOX_GROWTH.md)/[20](../../Roblox-Backend-Trends-Project/Tasks/TASK_20_MECHANIC_MONITORING.md)/[41](../../Roblox-Backend-Trends-Project/Tasks/TASK_41_SHARED_ROBLOX_BUDGET_AND_QUALIFICATION.md) — наблюдения/рост/механики/квоты. Клиент показывает их состояния, не определяет политику.
- [22](../../Roblox-Backend-Trends-Project/Tasks/TASK_22_LINUX_MONITORING_PORTABILITY.md) — серверная переносимость. Клиенту нужен remote HTTPS-профиль с согласованным auth, не перенос WinForms на Linux.
- [40](../../Roblox-Backend-Trends-Project/Tasks/TASK_40_PLAN_CONSISTENCY.md) — история согласования; [47–49](../../Roblox-Backend-Trends-Project/Tasks/TASK_49_AUTOMATIC_MONITORING_ACCEPTANCE.md) — фактическая база серверного мониторинга; [58](../../Roblox-Backend-Trends-Project/Tasks/TASK_58_SEARCH_RECOMMENDATIONS_LIVE_GATE.md)/[60](../../Roblox-Backend-Trends-Project/Tasks/TASK_60_POSTGRES_TEST_STARTUP.md) — live gate/PG проверки, не клиентские реализации.

Исторические оценки ТЗ 19 октября не заменяют актуальные статусы backend. Подтверждённые проверки 61 сохранены; остальные UI-задачи не становятся выполненными из-за переноса. Локального HTML-эталона среди перенесённых файлов нет — требование его подготовки остаётся в 35.
