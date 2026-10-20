> Закрыта как задача прежнего ТЗ (2026-10-20) по поручению пользователя. Закрытие не означает выполнения открытых критериев. Ниже сохранены исторические результаты и незавершённые пункты; актуальная переоценка ведётся в [TASK.md](TASK.md).

# TASK 38 — Фоновый host, запуск, обновление и Windows-поставка

Дата: 2026-10-19. **Статус: не начато; ТЗ подготовлено.** Родитель — [TASK 33](TASK_33_WINFORMS_MIGRATION.md).

## Проблема и ожидаемый результат

Существующий launcher открывает браузер, запускает API/Roblox collection и завершает дочерние процессы при закрытии. Полный WinForms-инструмент требует независимого background host, всех нужных ролей, понятной подготовки и безопасного обновления с сохранением БД.

## Критерии приёмки и чек-лист

- [ ] Выбрать и зафиксировать реализацию отдельного local supervisor на основе текущего launcher или отдельного host; определить ownership/IPC/lock/manifest и реальный release layout. Не выполнено: не запускать второй Generic Host внутри формы и не переносить domain logic в launcher; серверные jobs/scheduler остаются единственным источником расписания.
- [ ] Реализовать start/status/stop/attach и один host на data profile с проверкой PID/start time/path/identity. Не выполнено: чужой занятый порт не повод kill; повторный EXE не создаёт дубли workers, второй UI не создаёт второй scheduler.
- [ ] Поднимать необходимые API, collection workers, scheduler, analysis, export и cleanup по capabilities; контролировать readiness/health и bounded restart. Не выполнено: текущего набора API+Roblox недостаточно. Ошибка YouTube/Drive/Redis не останавливает доступный Roblox; crash loop останавливает бесконечный перезапуск и показывает причину.
- [ ] Отделить lifetime UI от host: закрытие/падение WinForms оставляет сбор, host имеет tray status/open/pause/exit. Не выполнено: Job Object должен принадлежать независимому host, а не окну/консоли; проверить logout/shutdown/crash и объяснить, что выключенный компьютер не собирает данные. Ручной старт после перезагрузки сохраняется по 18.
- [ ] Реализовать graceful stop/pause со стадией и ограниченным ожиданием, checkpoint/lease recovery. Не выполнено: политика текущих/новых jobs определяется backend по 18/34; принудительное завершение не трогает чужую PostgreSQL-службу, роли и profiles не смешиваются. Безопасное завершение собственной БД — только после её клиентов и по ownership.
- [ ] Реализовать first-run: обнаружение существующих dev-state/connection settings, проверка пути/БД/schema/портов, мастер однократной подготовки без пустой замены существующего хранилища. Не выполнено: portable PostgreSQL/служба не включается скрыто в self-contained .NET; способ получения/установки и права документировать без автоматической загрузки/разрушительных действий по умолчанию.
- [ ] Сохранить UI config/серверные secrets/DB отдельно; атомарные versioned settings, безопасное восстановление повреждённого UI-файла, ограниченные логи и диагностический пакет. Не выполнено: повреждение prefs не сбрасывает connection.json/dev-state/БД; полный бизнес-payload в логи не пишется.
- [ ] Реализовать воспроизводимый self-contained win-x64 пакет с WinForms EXE, host/API/workers, version manifest, licenses/README и одним build entry. Не выполнено: сборка с отдельных client/backend source roots без дублирования исходников; запуск без SDK/PowerShell/Go/Node, выбранные Windows builds проверяются явно. Не включать trimming/AOT/single-file без проверки всех используемых компонентов.
- [ ] Реализовать upgrade/backup/schema compatibility/rollback: остановка записи, проверяемый backup, контролируемая migration, замена binaries, health и чтение прежнего run. Не выполнено: не применять schema SQL скрыто при каждом старте; несовместимый rollback не выполняется автоматически. Backup retention остаётся отдельной согласуемой политикой.
- [ ] Подготовить инструкции первого старта, ежедневной работы, stop/restart, обновления, восстановления и профиля удалённого API. Не выполнено: один ярлык открывает новый клиент; существующий browser release сохраняется до 39. Подпись/MSI/auto-update не обязательны личному первому пакету и не объявляются выполненными.

## Связи и условия перехода

Основы — [18/A](TASK_18_LOCAL_MONITORING.md)/[24](TASK_24_WINDOWS_RELEASE.md), security/runtime API — [34](TASK_34_WINFORMS_CONTRACTS.md), интерфейс — [35](TASK_35_WINFORMS_SHELL.md). Дизайн host не ждёт готовности всех экранов. Реальная проверка базового фонового 24h/6h требует 18/A, резерв/расширенный corpus lifecycle — 18/B; завершение 18/B не блокирует старт базового host. Чтение истории — 19/36. [22](TASK_22_LINUX_MONITORING_PORTABILITY.md) остаётся отдельной серверной переносимостью. Общий manifest и start policy обслуживают [36](TASK_36_WINFORMS_CATALOG_MONITORING.md)/[37](TASK_37_WINFORMS_ANALYSIS_WORKSPACE.md), финальный релиз принимает [39](TASK_39_WINFORMS_ACCEPTANCE_CUTOVER.md); общий порядок — [roadmap](ARCHIVE_ROADMAP_BEFORE_AUDIT_2026_10_20.md#current-execution-order).

## Проверки и точка продолжения

Сейчас проверены только требования/ссылки/статусы; EXE/launcher/build scripts/config/БД не менялись. При исполнении сначала проверить модель владения и stop/restart на временном профиле, затем first-run/update с disposable DB; не проводить destructive recovery на рабочей истории. Проверки close/crash/double-start/порт/отсутствующий runtime/схема/worker/backup failures обязательны, а не заменяются компиляцией Go/WinForms.
