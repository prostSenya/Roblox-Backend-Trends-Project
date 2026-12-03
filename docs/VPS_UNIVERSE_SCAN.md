# Установка обновления Universe scan на VPS

Дата: 2026-10-25. Локальный пакет готов и прошёл приёмку [TASK97](../Tasks/TASK_97_UNIVERSE_SCAN_DELIVERY.md). На VPS обновление из этой подготовки не запускалось.

## Запуск

Запустите двойным щелчком [Deploy-UniverseScan.cmd](../Deploy-UniverseScan.cmd) из этого checkout. Оставьте рядом папки `scripts` и `artifacts`: launcher использует [PowerShell script](../scripts/Deploy-VpsUniverseScan.ps1) и архив `artifacts/vps-universe-scan.tar.gz`.

Установщик подключается к существующему VPS `168.113.171.225` под `root`. Введите пароль сервера при запросах SCP и SSH; обычно он запрашивается дважды. При первом SSH-подключении может потребоваться проверка и принятие ключа уже известного сервера. Дождитесь сообщения `Universe scan update applied` либо `Already applied`. Окно `.cmd` остаётся открытым для результата.

Пакет предназначен для установленного обновления **Catalog Statistics92 V2**, updateId `cfd79bce0ad0fa74`, schema23. Для другого состояния сервера проверка остановит установку. Старые `Deploy-Bootstrap.cmd` и `Deploy-CatalogStatistics.cmd` не устанавливают Universe scan.

## Что делает установщик

Перед изменениями проверяются SHA архива, manifest, точные исходные binaries, inventory и история миграций. Затем останавливаются API и все загруженные workers, сохраняются исходные конфигурации и private PostgreSQL dump, проверяется каталог dump. Применяется additive migration `20261024020000_UniverseCandidateLifecycle`, выдаются runtime-права на новые таблицу/view и переключаются binaries.

Universe scan включается согласованно у scheduler и collection-roblox. Сохраняются credentials, общий Roblox request budget, первоначальный Search deadline, пользовательские данные и состояния scheduler controls. Если `CatalogMaintenance` или `CandidateMonitoring` приостановлены, установка сама их не включает: контур ждёт их разрешения. Восстанавливается исходный набор активных сервисов; ранее остановленные workers не запускаются.

Новая поставка сохраняет .NET runtime **10.0.13** и Contracts **1.1.0**, включает quota defer93 и исправления review95. Поведение поиска, сроки7/14/30 дней, TTL45 дней и ограничения охвата описаны в [Universe scan](UNIVERSE_SCAN.md).

## Резервная копия и сбои

Private backups остаются на сервере в `/var/lib/roblox-trends-setup/universe94-backup-2d12b21e3136636a/`; журнал установки — `/var/lib/roblox-trends-setup/universe94.json`. Каталог доступен только root; в нём находятся конфигурации и `database-before-universe-scan*.dump`. SHA и размер принятого dump фиксируются в журнале до миграции. При повторной попытке на schema23 создаётся свежая копия, предыдущая сохраняется.

При ошибке после начала переключения установщик возвращает предыдущие binaries, конфигурации и исходные состояния сервисов. Уже применённая additive schema24 остаётся; автоматический разрушительный restore БД или откат схемы не выполняется. Если восстановление не подтверждено, окно сообщит об этом. Сохраните полный вывод и используйте тот же пакет для продолжения; не запускайте старый installer как средство отката.

## Идентичность и проверка

Архив: `artifacts/vps-universe-scan.tar.gz`; updateId `2d12b21e3136636a`; SHA256 `89352754fd0c862d7b80f4812ab70ace86fc7fa3693a9ebca59cbeb6c6ca4401`. Launcher проверяет закреплённые значения до отправки и на сервере.

Подтверждены product tests919, targeted105 и quota7; installer fixtures21 и builder/extraction fixtures22 PASS. [Native Linux smoke](../artifacts/task95-linux-runtime-final/acceptance-manifest.json):21 checks PASS, failures=[], cleanup=true; проверены schema23→24, реальные runtime CRUD/view/grants, pg_dump и restore в новую owned БД, TLS/auth, API и4 workers. Controls при тесте paused, jobs=0, provider HTTP не наблюдался. [Ready manifest](../artifacts/VPS-UNIVERSE-SCAN-READY.json) фиксирует идентичность и доказательства. Реальный systemd/VPS запуск, фактическая скорость поиска новых игр и длительное live-наблюдение этими локальными проверками не подтверждаются.
