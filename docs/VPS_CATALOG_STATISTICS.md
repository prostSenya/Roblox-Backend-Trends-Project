# Пакетная статистика каталога — TASK 92

Статус: локальная реализация и проверенная поставка V2 готовы; на VPS ещё не применено.

Профиль Worker:CatalogStatistics:Enabled включается отдельно для scheduler и collection-roblox. Scheduler рассматривает текущий UTC интервал5min каждые30sec; retained Origins задают каталог, свежие валидные глобальные CCU — последний замер. Charts-owned используют ChartsMeasurements control, остальные — CandidateMonitoring и server EnableCatalogMonitoring. Если оба выключены, новые statistics jobs не создаются. Уже запущенные jobs живут по прежним lease/retry правилам.

В одном job до50 distinct Universe ID, один CollectAsync и один games API request. Никаких Discover/icons при частом замере. Оmitted IDs остаются unknown; нули не подставляются. Все сохранения fenced общим job lease и атомарны вместе с completion. Partial pages разрешены без выдуманных фактов. Pending jobs исключают повторные batches; завершённая попытка исключает повтор того же ID до следующего UTC интервала. Missing/oldest идут первыми. Не более5000 IDs/100 batches за pass. Reserve проверяется не чаще24h; active/unknown — каждый UTC5min интервал.

Общий provider budget24/min и spacing2500ms сохранены, cooldown/Retry-After не обходятся. Для2500 игр stats-only один цикл требует примерно50 запросов; время зависит от Roblox и другой нагрузки. Это целевой cadence, не SLA. Кнопка «Обновить каталог» только читает сохранённые данные; клиент менять не нужно.

Metadata остаются отдельной медленной веткой: прежние singleton6h jobs в новом режиме не делают Collect, при свежей metadata(<24h) не вызывают provider, при missing/stale делают Discover и обновляют description/creator/icon. Таким образом metadata не теряются и не запрашиваются на каждом stats tick. История и TTL45d неизменны; более частые факты увеличивают объём хранения.

TASK91 fixed start/end/queries и его root-private state не изменяются. Update требует завершённый baseline91, проверяет исходные/новые хеши, сохраняет приватные конфигурации/старый release и rollback. Credentials/Contracts1.1.0/schema23/runtime10.0.13/сертификаты сохраняются. Точная поставка и проверки добавляются после готовности артефакта.

Связи: [92](../Tasks/TASK_92_BATCH_CATALOG_STATISTICS.md), [91](VPS_DAILY_BOOTSTRAP.md).


## Установка финального V2

Запустить `E:\Git\Roblox-Backend-Trends-Project\Deploy-CatalogStatistics.cmd` в Windows; пароль VPS потребуется для SCP и SSH. Финальный архив `artifacts/vps-statistics92-v2.tar.gz`, 1 190 461 байт/22 файла, updateId `cfd79bce0ad0fa74`, SHA256 `84194480f07988d732ef5e989c1450eae9077cf3e97ad2c357903de6550bc653`. Предварительный V1 не предназначен для установки. [Ready manifest](../artifacts/VPS-STATISTICS92-READY.json).

Проверены main894 PASS, Worker15 PASS, core11 PASS (включая настоящий PostgreSQL, lease fence, partial/no-zero, следующий UTC5min bucket и reserve пустые ответы). Linux update fixture15 PASS: old/new хеши, правильный predecessor91, immutable original release, права и symlink guards, rollback после restart/health error, interrupted resume, неизменный bootstrap deadline. Final payload hashes и PowerShell syntax PASS. Final native Linux runtime14 checks PASS/cleanup=true, включая opt-in scheduler/collection startup с paused controls, без реальных provider запросов. [Runtime manifest](../artifacts/task92-linux-runtime-final/acceptance-manifest.json), [общая проверка](../artifacts/task92-verification.json).

Не использовать прежние Deploy-Server.cmd и Deploy-Bootstrap.cmd для обслуживания TASK92: исходный installer может вернуть current к старому release, а update91 откажет при чужом current release. Сохранить архивы, backups и root-private state. Внешний rollout/время реального цикла не подменяются локальными тестами; после установки проверяются coverage/fresh CCU, очередь catalog_statistics, отсутствие provider cooldown/failed jobs. Клиент читает новые факты кнопкой «Обновить каталог» без повторной авторизации.
