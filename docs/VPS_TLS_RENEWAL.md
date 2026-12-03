# Продление IP-сертификата VPS при работающем Caddy

Проверено на действующем VPS 2026-11-17 в [TASK 102](../Tasks/TASK_102_VPS_TLS_RENEWAL.md). Endpoint: `https://168.113.171.225:8443/`. Публичный API по-прежнему обслуживает Kestrel с доверенным TLS и bearer authentication.

## Причина и исправление

Certbot lineage `roblox-trends-ip` и копия сертификата API истекли 2026-11-09. В журнале `snap.certbot.renew.service` найдены повторные ошибки `Could not bind TCP port 80`: standalone authenticator конфликтовал с работающим Caddy. Включённый timer не означал успешное продление.

На этом VPS Certbot 5.10.0 переведён на `webroot`, а Caddy 2.6.2 получил отдельный HTTP-блок для IP:

```caddyfile
http://168.113.171.225 {
    handle /.well-known/acme-challenge/* {
        root * /var/lib/roblox-trends-acme
        file_server
    }
    handle {
        respond "Not Found" 404
    }
}
```

Путь challenge сохраняется целиком: `handle_path` здесь не используется. Каталог `/var/lib/roblox-trends-acme/.well-known/acme-challenge` содержит только публичные файлы ACME-проверки. Блоки `updates.doubletroublefun.ru` и `api.doubletroublefun.ru` сохранены. Применён graceful `systemctl reload caddy`, без остановки Caddy.

Уже выполненная смена authenticator:

```bash
/snap/bin/certbot reconfigure --cert-name roblox-trends-ip --authenticator webroot --webroot-path /var/lib/roblox-trends-acme --non-interactive --no-random-sleep-on-renew
```

Reconfigure сначала успешно проверил ACME в staging и затем сохранил настройки. При исходном expired certificate `--run-deploy-hooks` на этом шаге не использовался: установленный обработчик справедливо отверг бы просроченный действующий сертификат.

## Продление и проверка

Обычное production-продление:

```bash
/snap/bin/certbot renew --cert-name roblox-trends-ip --no-random-sleep-on-renew --non-interactive
```

Сохранён штатный executable hook `/etc/letsencrypt/renewal-hooks/deploy/50-roblox-trends`. Он вызывает установленный `configure.py certificate`, проверяет доверие, IP SAN, срок и совпадение ключа, атомарно устанавливает пару в `/etc/roblox-trends/tls/current` и перезапускает уже активный API. Поэтому проверка deploy-hook кратковременно перезапускает API.

После production-продления проверены:

- Одинаковый SHA-256 fingerprint Certbot leaf, установленной копии и сертификата, предъявляемого портом 8443: `44bde3714d9be20e8522c00d768c704fbe4ec74ad337fd5e090032a405ed7e9b`.
- Новый сертификат действителен до `2026-11-24 09:02:37 UTC`.
- Trusted HTTPS `/health/live` и `/health/ready`: HTTP 200; authenticated `/api/v1/capabilities` и `/api/v1/me`: HTTP 200.
- Внешний Windows Python использовал стандартную проверку доверия: `/health/live` HTTP 200.
- Внешний Windows .NET использовал стандартную проверку TLS и прежний DPAPI credential клиентского профиля: оба handshake endpoints HTTP 200. Токен не менялся; plaintext в отчёт не включён.
- `updates.doubletroublefun.ru/latest.json`: trusted HTTPS 200. `api.doubletroublefun.ru/`: trusted HTTPS 404 от существующего маршрута; это не проверка функциональности всего Double Trouble API. Исходные HTTP 308/Location обоих доменов совпали до и после изменения.
- API, Caddy и timer active; timer enabled. В renewal config сохранён webroot и нужный каталог.
- `renew --dry-run --run-deploy-hooks --no-random-sleep-on-renew --non-interactive` для этой lineage завершился успешно. После него повторно проверены сертификат и API.

Для последующих диагностик:

```bash
/snap/bin/certbot certificates
systemctl status snap.certbot.renew.timer --no-pager
journalctl -u snap.certbot.renew.service -n 60 --no-pager
curl --connect-timeout 5 --max-time 10 https://168.113.171.225:8443/health/live
```

Во время работы у агентского внешнего подключения встречались тайм-ауты до SSH banner/TLS handshake. Повторные стандартные Windows проверки подтвердили успешный HTTPS и авторизацию; причина оставшейся сетевой нестабильности не установлена. Успешный dry-run подтверждает текущую конфигурацию; следующее фактическое плановое production-продление ещё не наблюдалось.

## Резервные копии и доступ

Закрытые backups Caddyfile, прежнего renewal config, manifest до/после и cleanup report находятся на VPS: `/root/roblox-trends-tls-backups/20261117T175820Z`. Прежний renewal config использует standalone, поэтому его восстановление возвращает конфликт с Caddy; не откатывать только одну сторону HTTP challenge без согласования второй.

Проверочный публичный proof-файл удалён; webroot сохранён. Временный SSH-ключ агента удалён из `authorized_keys`; повторный вход именно этим ключом отвергнут с `Permission denied (publickey,password)`. Данные приложения, tokens, DB, worker configuration, API binaries и Contracts этим ремонтом не менялись.

Локальные evidence: [проверка после deploy-hook](../artifacts/verification/task102/post-renewal-verification.log), [cleanup и исторические ошибки порта 80](../artifacts/verification/task102/cleanup-access.log). Артефакты являются локальными и могут отсутствовать в другом checkout.

Источники: [Certbot webroot/reconfigure/deploy hooks](https://eff-certbot.readthedocs.io/en/stable/using.html), [IP certificates и webroot](https://letsencrypt.org/2026/03/11/shorter-certs-certbot), [Caddy handle](https://caddyserver.com/docs/caddyfile/directives/handle).
