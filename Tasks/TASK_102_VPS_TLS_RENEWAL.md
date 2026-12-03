# TASK 102 — Восстановление HTTPS и автоматического продления IP-сертификата

Дата: 2026-11-17. Статус: выполнено на действующем VPS.

## Проблема и результат

WinForms не завершает HTTPS handshake с VPS 168.113.171.225:8443. Пользователь поручил агенту самостоятельно восстановить подключение. Требуется действительный доверенный сертификат, работающее автоматическое продление и подтверждённый API ответ. Существующие сайты Caddy, credentials, БД, workers и API-контракты сохраняются.

## Проверенные факты и чек-лист

- [x] Подтверждён отказ TLS: пользовательский curl возвращает certificate expired; Certbot lineage и копия API истекли 2026-11-09 07:58 UTC.
- [x] Воспроизведён сбой продления: операторский certbot renew сообщает Could not bind TCP port 80. Операторский ss показывает Caddy на *:80. В серверном журнале автоматического renew найдены восемь последних совпадающих ошибок.
- [x] Проверено состояние служб по выводу оператора: API и SSH active; нагрузка 0.15/0.35/0.44, available RAM 2.3 GiB. Перегрузка по этому снимку не подтверждается.
- [x] Изучен deployment: штатный deploy-hook передаёт пару в /etc/roblox-trends/tls/current и перезапускает активный API. Webroot для IP поддержан Certbot >=5.4 согласно официальной документации Let's Encrypt.
- [x] Получен временный SSH-доступ после операторской установки ключа. Прочитаны Caddyfile, ExecStart, версии Caddy 2.6.2 / Certbot 5.10.0, authenticator и штатный deploy-hook. После исходного отказа доступа повторные соединения временами зависали до banner; bounded transport retries сохраняли стандартную SSH host-key проверку.
- [x] Созданы закрытые backups в /root/roblox-trends-tls-backups/20261117T175820Z. Добавлен отдельный HTTP IP-блок Caddy с webroot /var/lib/roblox-trends-acme, кандидат провалидирован, выполнен graceful reload. Локальный proof HTTP 200; прежние HTTP 308/Location двух доменов совпали. Certbot reconfigure выполнил успешный staging test и сохранил webroot; прежний deploy-hook сохранён.
- [x] Production renew успешен. Новый certificate до 2026-11-24 09:02:37 UTC; fingerprints lineage/deployed/presented совпали. Trusted health/live и ready, authenticated capabilities/me HTTP 200. Windows .NET с прежним DPAPI token также получил оба handshake HTTP 200; token не менялся. Оба прежних домена доступны по trusted HTTPS. Dry-run --run-deploy-hooks PASS, после него проверки повторены; timer active/enabled.
- [x] Proof-файл и временный серверный SSH-ключ удалены. Повторный вход именно этим ключом получил Permission denied (publickey,password). Локальные private/public файлы временного ключа также удалены. Существующие остальные строки authorized_keys сохранены (их было 0). Подготовлена [инструкция и результаты](../docs/VPS_TLS_RENEWAL.md).

## Зависимости, проверки и продолжение

Связь с [TASK 87](TASK_87_SERVER_PROFILE_READINESS.md): выполняется оставшаяся эксплуатационная приёмка TLS/renewal. Историческая поставка [TASK 90](TASK_90_SIMPLE_VPS_INSTALLER.md) не доказывает текущее продление.

Прямые HTTPS-пробы агента ранее завершались тайм-аутом; операторский curl точнее установил certificate expired. Во время ремонта сохранялись отдельные внешние сетевые тайм-ауты; их причина не установлена. Повторные Windows проверки с проверкой доверия получили HTTP 200. Следующее реальное плановое production renewal не наблюдалось; текущая конфигурация проверена production renewal и staging dry-run с hook. Новых C# изменений и тестов нет: задача касается server TLS/config. Секреты в этот документ не включаются.

Результат: HTTPS и авторизация восстановлены. Подробности, текущая эксплуатационная схема и ограничения проверки — в инструкции выше. [Evidence после deploy-hook](../artifacts/verification/task102/post-renewal-verification.log), [cleanup и журнал причин](../artifacts/verification/task102/cleanup-access.log). Общая серверная приёмка TASK 87 имеет независимые открытые пункты и этим ремонтом целиком не закрывается.
