# Включение дополнительных режимов на существующем VPS

Актуальный результат оператора 2026-10-23: helper выполнен, приватные backups созданы в `/root/roblox-trends-discovery-backups/20261023-064955-216478`, все три службы active. Read-only HTTPS API в06:50UTC подтвердил новые running collection/scheduler instances со startedAt06:49:57UTC и свежими heartbeat без lastErrorCode; старые instances stopped — ожидаемая история перезапуска. Recommendations coverage уже содержит29 retained universe IDs (из них4 с наблюдениями); Developer coverage пока0, успешный live Developer результат не заявляется. Candidate status schedulerEnabled=true/eligible508 подтверждает server opt-in, но Scheduler control всё ещё revision2/candidateMonitoringEnabled=false. Остался один операторский шаг: включить Candidate Monitoring в UI и применить; заголовок schedulerEnabled сам по себе не доказывает разрешённое планирование.

2026-10-23: пользователь поручил включить Genre Discovery, Candidate Monitoring, Recommendations и Developer Discovery. На VPS уже включены Charts Discovery/Measurements; Genre создаётся этим расписанием ежедневно и доступен вручную.

Подготовлен [Enable-VpsDiscovery.py](../scripts/Enable-VpsDiscovery.py). Он требует root на VPS, проверяет все три JSON и включённый общий бюджет до записи, создаёт приватные резервные копии в `/root/roblox-trends-discovery-backups`, атомарно заменяет конфигурации с сохранением владельца/группы/прав, откатывает уже заменённые файлы при ошибке записи. Повторный запуск идемпотентен. Credentials не выводятся. Резервные копии содержат прежние server secrets и остаются только на VPS.

| Файл в /etc/roblox-trends | Изменение |
| --- | --- |
| api/appsettings.json | Worker.EnableCatalogMonitoring=true для статуса API |
| worker/scheduler/appsettings.json | Worker.EnableCatalogMonitoring=true; Worker.ResearchSchedule.Recommendations.Enabled=true; Worker.ResearchSchedule.Developer.Enabled=true |
| worker/collection-roblox/appsettings.json | Worker.ResearchSchedule.Recommendations.Enabled=true; Worker.ResearchSchedule.Developer.Enabled=true |

Search/Lifecycle, общий budget24 requests/min и прочие настройки сохраняются. Новые бинарники/миграции/пакет99MB не требуются.

## Выполнение оператором

В Windows PowerShell:

```powershell
scp "E:\Git\Roblox-Backend-Trends-Project\scripts\Enable-VpsDiscovery.py" root@168.113.171.225:/root/enable-vps-discovery.py
ssh -t root@168.113.171.225 "python3 /root/enable-vps-discovery.py && systemctl restart roblox-trends-api.service roblox-trends-worker@collection-roblox.service && systemctl restart roblox-trends-worker@scheduler.service && systemctl is-active roblox-trends-api.service roblox-trends-worker@collection-roblox.service roblox-trends-worker@scheduler.service"
```

Пароль вводится в SSH prompt, не в чат. После трёх `active` в клиенте: Задания → Мониторинг/Scheduler → дополнительно включить Candidate Monitoring → Применить Scheduler. Charts Discovery/Measurements сохраняются включёнными, Catalog Maintenance без изменений. При конфликте revision обновить control state и повторить только нужное изменение.

## Проверка и ограничения

Локальный smoke helper выполнен на временных файлах: правильные три конфигурации, точные резервные копии, сохранение connection string/бюджета/Search/Lifecycle, идемпотентность и отказ при отсутствующем файле без частичных изменений — PASS. Независимый read-only review блокеров не нашёл. .NET код не менялся, сборка не требовалась. Применение на VPS/перезапуск подтверждены оператором и read-only API, Candidate control ещё ожидается (checkpoint выше).

Recommendations использует ограниченный обход каждые6часов, Developer — суточные планы с подтверждёнными User/Group creators из Search/Recommendations. Если creator evidence ещё нет, `no_retained_seeds` / `already_staged_empty` допустимы до следующего суточного окна; наличие opt-in не доказывает получение новых игр. Candidate Monitoring ограничивает число новых замеров за проход, Charts-owned игры не дублируются. После применения проверяются control revision, включённый Candidate статус, свежие worker heartbeat и discovery source coverage/events; успешные live результаты не объявляются заранее.
