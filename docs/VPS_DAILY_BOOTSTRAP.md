# Суточный стартовый обход — TASK 91

Пользователь выбрал широкий поиск по всем жанрам, несколько тысяч игр и редкие проверки слабых игр вместо удаления истории.

## Поведение

- Стартовая цель: **до 2500 уникальных живых игр в общем каталоге**, включая уже найденные. Это ограничение нового стартового поиска; обычные источники могут продолжать пополнять каталог.
- 48 широких англоязычных поисковых фраз, до 2 страниц на фразу. Это конечный пул, не полный индекс Roblox. Пересечение выдачи, доступность провайдера и повторы не позволяют гарантировать число найденных игр.
- Окно начинается при первом применении обновления и заканчивается через 24 часа. Повторный запуск обновления использует прежние timestamps. После deadline новые страницы bootstrap не берутся, текущая страница ограничена существующим 60-секундным timeout.
- Обычные Charts/Genre Discovery, Recommendations и Developer Discovery продолжают работать по своей конфигурации. Базовый периодический Search не включается этим профилем.
- Candidate Monitoring создаёт до 64 jobs за tick (5 минут), рассматривая до 256 кандидатов. Это ёмкость постановки, а не гарантия времени выполнения. Charts-owned игры не получают дублирующий candidate job.
- Общий Roblox budget остаётся **24 запроса/мин**, spacing **2500 мс**, Retry-After/backoff сохраняются. Сбор нескольких тысяч игр конкурирует за этот бюджет с discovery и повторами.

## Что появится в приложении

Первый сохранённый замер даёт текущие CCU и Visits. Visits — посещения, не уникальные игроки. Visits/день и рост требуют нескольких сопоставимых замеров и достаточной истории. Первые сутки не гарантируют заполненный фильтр «Растущие»; для просмотра новых игр выбрать «Все», минимальный CCU 0.

Активные и probe-кандидаты проверяются по существующей политике примерно раз в 6 часов, reserve — раз в сутки. Reserve требует достаточной истории за 1/3/7 дней и отсутствия признаков роста; один низкий CCU или отсутствие данных не приводят к удалению. Bootstrap evidence хранится независимо от срока исполнения кампании, в существующих пределах first-persist/fetched TTL до 45 дней. Исторические факты не продлеваются повторным обходом.

## Поставка и границы проверки

Обновление готовится относительно исходного проверенного серверного архива. Оно должно проверять хеши исходных и новых файлов, сохранить приватные конфигурации, прежний release и timestamps кампании. Runtime 10.0.13, Contracts 1.1.0, schema 23 и клиент сохраняются. Миграции БД и повторная выдача сертификата не требуются.

На 2026-10-23 сервер работает на прежнем пакете. Read-only API в 07:17 UTC подтвердил scheduler revision 3: Charts Discovery/Measurements/Candidate включены, Catalog Maintenance выключен; каталог 508, CCU/Visits измерены у 190, ещё 318 без измерений. Candidate active 40, due 467. Новая кампания этим read-only запросом не запускалась.

Локальная поставка готова; инструкции и фактические проверки ниже. Live результат суток принимается отдельно от локальных тестов.

Связи: [TASK 91](../Tasks/TASK_91_DAILY_DISCOVERY_BOOTSTRAP.md), [исходный installer](../Tasks/TASK_90_SIMPLE_VPS_INSTALLER.md), [предыдущее включение источников](VPS_EXPANDED_DISCOVERY.md).


## Готовая поставка

В Windows запустить `E:\Git\Roblox-Backend-Trends-Project\Deploy-Bootstrap.cmd`. Потребуется пароль root для SCP и SSH. Архив `artifacts/vps-bootstrap91.tar.gz`: 1 294 858 байт, 25 файлов приложения, SHA256 `0200e9b3692b5a611a2d2d1c9d756284b6186cd91a4eb61f70d1b53413a51241`. Launcher проверяет локальный/удалённый хеш. Полный архив заново передавать не нужно.

Update проверяет исходный release, сохраняет приватные backups и timestamp в `/var/lib/roblox-trends-setup/bootstrap91.json`, создаёт отдельный release, переключает current и перезапускает API/collection-roblox/scheduler. При ошибке старта/readiness возвращает прежние файлы и службы. Rerun принимает только известные старые/новые конфигурации и сохраняет исходный deadline. Успех: `Bootstrap update applied` и UTC окончания. Проверка: три последовательных active services + trusted HTTPS live/ready. Реальное provider выполнение принимается отдельно.

После update **не запускать прежний Deploy-Server.cmd повторно**: он возвращает current к исходному release. Архивы, state и backups сохранять. Не выполнять одновременно с installer/certificate maintenance.

Contracts DLL из baseline сохранена побайтно после проверки всех Contracts sources/project и build inputs: они не менялись, новая Git revision влияет на assembly metadata. Runtime/native files и SQL неизменны. Contracts overlay в архиве нет.

Проверки: main 894 PASS. Первый полный PostgreSQL/worker suite: 341 PASS, 2 FAIL из 343. Новый fixture пытался менять immutable facts; исправлен на ожидание реального короткого deadline. Второй сбой — существующий двухсекундный lock test под параллельной нагрузкой. Адресный повтор обоих retention и обоих lock cases: 4 PASS; оставшиеся 341 повторно не запускались. Linux safety update 9 PASS (rollback, interruption/resume, metadata, symlink и tamper rejection). Payload hashes и PowerShell parse PASS. Финальный native Linux runtime: 12 checks PASS, cleanup=true, включая actual PG23, trusted HTTPS/auth/identity и native worker lifecycle. [Отчёт](../artifacts/task91-verification.json), [runtime](../artifacts/task91-linux-runtime-final/acceptance-manifest.json).

## Вопрос про пять минут

Обновление показателей — сбор CCU, общего Visits и Favorites. Visits не уникальные игроки. Текущий collection handler собирает по одной игре и дополнительно обновляет metadata/icons. Адаптер уже умеет groups по 50 IDs; statistics-only проход для 2500 игр требует примерно 50 games-запросов. При configured 24/мин это теоретически помещается в пять минут, но provider задержки/Retry-After и конкуренция остаются. Отдельный batch statistics scheduler/handler данным update ещё не добавлен; интервалы по-прежнему 6h/24h. Кнопка «Обновить каталог» перечитывает БД, не запускает массовый сбор.
