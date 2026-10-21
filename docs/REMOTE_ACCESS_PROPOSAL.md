# Предложение удалённого доступа для двух исследователей

Дата: 2026-10-21. **Статус: пользователь явно принял отдельные tokens для двух исследователей в текущем чате.** Реализация и HTTPS integration ещё выполняются; факт принятия модели не является runtime acceptance. Основание — [TASK85](history/BACKEND_85_REMOTE_API_ACCEPTANCE.md), клиентская [F82](../../Roblox-Trends-WinForms/docs/history/FRONTEND_82_REMOTE_PROFILE_ACCEPTANCE.md), последующий rollout [TASK87](../Tasks/TASK_87_SERVER_PROFILE_READINESS.md). Этот документ не публикует сервер и не создаёт credentials.

## Конкретный рекомендуемый вариант

Частный HTTPS API с двумя именованными исследовательскими доступами. Каждый исследователь получает отдельный случайный bearer token из 32 криптографически случайных байтов; это opaque secret, не самодельный JWT и не пароль. Проверка и authorization выполняются штатным ASP.NET authentication handler/policies. Оба исследователя имеют чтение и продуктовые write actions (analysis, review, import, export). Operational scheduler control требует отдельного admin permission и сохраняет существующую expectedRevision/control-token защиту.

На сервере конфигурация содержит только идентификатор исследователя, SHA-256 hash случайного token, дату истечения и набор permissions. Сравнение hash — fixed time; количество ключей ограничено. Tokens не попадают в source/appsettings/package/logs/URL. Provisioning и отзыв выполняются через защищённую серверную конфигурацию, без новой пользовательской БД и самописного password-login endpoint. Срок нового token по предлагаемому default90 дней, с явной датой истечения и ручной ротацией; неизвестные/отозванные/истёкшие credentials не разрешают запрос.

WinForms принимает token через отдельное masked поле удалённого профиля и хранит его только шифрованным Windows DPAPI CurrentUser, отдельно для нормализованного HTTPS origin/profile. Смена origin не переносит token; redirects выключены. Logout удаляет локальный secret и отменяет старые запросы; ревокация на сервере остаётся отдельной операцией конфигурации. Автоматического refresh/login/password reset этот вариант не обещает. Backend provider secrets остаются только на сервере.

Удалённый режим opt-in и fail-closed: без валидной конфигурации не стартует как публично открытый API. Все `/api/v1` и readiness защищены; anonymous liveness отдаёт только минимальное состояние процесса. LocalDesktop сохраняет loopback bind и существующее локальное поведение. Operational diagnostics раскрываются удалённо только после auth/permission, а не снятием старого routing guard. TLS/certificate validation остаются обязательными; произвольные forwarded headers и недоверенные сертификаты не принимаются автоматически.

## Совместимость

Read-only capabilities handshake возвращает API/Contracts versions, минимальную поддерживаемую версию потребителя, именованные возможности и разрешённый scope текущего профиля; никаких connection strings/provider tokens/внутренних путей. WinForms проверяет ответ до activation удалённых функций. Неизвестные новые capabilities игнорируются; отсутствующие необходимые функции остаются явно unavailable. Несовместимая major version не маскируется успешным `/health/ready`.

HTTP401 означает необходимость входа/замены credentials,403 — отсутствие permission, incompatible contract имеет отдельный код. Автоматически повторять неоднозначный POST после auth failure/rotation нельзя; сохраняются исходные job/import/export identities и recovery. Exact package rollout и legacy local behavior проверяются отдельно.

## Проверяемый результат и ограничения

Перед реальным deployment: isolated HTTPS integration с двумя профилями, anonymous/expired/revoked/forbidden/cross-origin cases, no redirect/secret logging, legacy loopback, supported/unsupported versions и cancellation при смене профиля. Test certificate доверяется только fixture-клиентом; shipping client не получает bypass TLS validation.

Этот вариант подходит частному инструменту двух доверенных исследователей и не заменяет корпоративный SSO/MFA. Если требуется SSO, выбрать существующий OIDC provider и desktop authorization-code+PKCE; не добавлять выдуманного issuer/tenant. Реальные имена аккаунтов, DNS/TLS/SSH и provisioning secrets потребуются перед deployment, после review подготовленного результата.
