# Частный HTTPS API — профиль и wire compatibility

Реализация [TASK85](history/BACKEND_85_REMOTE_API_ACCEPTANCE.md) следует [принятой модели](REMOTE_ACCESS_PROPOSAL.md). Это инструкция подготовленного кода; реальные credentials, сертификаты, DNS и публичный deployment относятся к TASK87 и этим файлом не создаются.

## Выбор профиля

Ровно один профиль должен быть выбран явно до запуска API:

- `RobloxTrends:LocalDesktop=true`, `RemoteAccess:AuthEnabled=false`: прежний loopback `http://127.0.0.1:5167`, локальные diagnostics и существующий scheduler write token/revision.
- `RobloxTrends:LocalDesktop=false`, `RemoteAccess:AuthEnabled=true`: валидированные именованные researcher credentials и обязательный HTTPS. Оба значения false или оба true вызывают безопасную startup error. Environment Development не отменяет эту проверку.

Удалённый профиль использует стандартный [ASP.NET authentication handler](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/?view=aspnetcore-10.0) и [fallback authorization policy](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/policies?view=aspnetcore-10.0). Все маршруты защищены по умолчанию, включая `/api/v1`, readiness и development OpenAPI. Только `/health/live` доступен анонимно и возвращает минимальный `{"status":"healthy"}`. Diagnostics регистрируются для LocalDesktop либо валидного authenticated remote profile; снятие старого guard само по себе не используется.

Plaintext remote requests отклоняются с HTTP400/`https_required`, без redirect. Сервер не доверяет `X-Forwarded-Proto` и не включает forwarded middleware. TLS termination вне Kestrel потребует отдельной reviewed proxy configuration в TASK87; текущий код не принимает любой заголовок за доказательство HTTPS. Для API Microsoft рекомендует [не слушать HTTP либо отвергать такой запрос](https://learn.microsoft.com/en-us/aspnet/core/security/enforcing-ssl?view=aspnetcore-10.0). На публичном listener должен быть настроен HTTPS certificate.

## Конфигурация и credentials

Каждая запись `RemoteAccess:Credentials:{index}` содержит только `Subject`, `DisplayName`, `TokenSha256`, `ExpiresAtUtc` и массив `Permissions`. Приложение принимает 1–16 уникальных subjects/hashes; это предел загрузки ключей, а не создание новых аккаунтов. Для принятого сценария оператор настраивает два отдельных именованных доступа. Subject: ASCII letters/digits/underscore/hyphen, 1–64; display name: 1–128 без control characters; hash: 64 hex characters; expiry: явное UTC-время с `Z`. Не задавать `Token` или `Secret`: raw credential configuration отвергается.

Token представляет 32 криптографически случайных байта, закодированных base64url без padding (43 ASCII characters). В `Authorization: Bearer {token}` передаётся только этот opaque token. Сервер сравнивает `SHA256(UTF8(token))` через `CryptographicOperations.FixedTimeEquals` со всеми bounded configured hashes; исходный token не сохраняется. Это random-token hashing, не схема паролей/JWT. Новому token назначают expiry UTC now +90 дней по принятому default; сервер требует явный срок и не превращает отсутствующий expiry в бессрочный доступ. Начиная с точного момента expiry credential не разрешает запрос.

Credentials внедряются защищённой серверной конфигурацией; их реальные значения не входят в репозиторий, appsettings, package, URL или logs. Ротация/ревокация изменяет эту конфигурацию и требует перезапуска процесса. Сервер не выдаёт login/refresh endpoints и не продлевает срок автоматически. Разделённые клиентские origins и DPAPI CurrentUser принадлежат F82; конфигурация backend providers не передаётся исследователю.

Каждый researcher получает `research.read` и `research.write`. Набор валидируется явно; неизвестные или дублирующиеся permissions отвергаются. Необязательное `scheduler.control` разрешает operational PUT, который дополнительно сохраняет старые `X-Roblox-Trends-Control-Token` и `ExpectedRevision` fences. Наличие admin bearer token не отменяет их. Оба исследователя имеют общий scope `configured_database`; эта версия не обещает tenant/user isolation внутри одной настроенной БД.

Для удалённого classification review сервер записывает credential `Subject` как `ReviewedBy`; редактируемое поле `Reviewer` в request body не определяет authenticated actor. В LocalDesktop сохраняется прежнее явное имя reviewer. Это не меняет DTO и не снимает accepted/current/expectedStatus/evidence gates.

## Совместимость

Authenticated GET `/api/v1/capabilities` возвращает `BackendCapabilitiesDto`, GET `/api/v1/me` — `ApiResearcherDto`. Identity содержит subject/name/permissions/UTC expiry, никогда token/hash. `ApiVersion="1"`, `ContractsVersion` читается из серверной Contracts assembly, `SupportedContractsMajor=1`. **MinimumConsumerVersion относится версии Contracts package, а не WinForms assembly:** минимальная remote версия — `1.1.0`.

Клиент F82 отправляет `X-Roblox-Trends-Contracts-Version: 1.1.0`. Поддерживается bounded трёхчастная numeric release version; отсутствующий header сохраняет legacy compatibility, но F82 выполняет handshake явно. Malformed version возвращает HTTP400/`client_contract_version_invalid`; major≠1 либо версия ниже1.1.0 — HTTP409/`client_contract_incompatible`. Проверка выполняется после authentication/authorization и не заменяет capability checks. Неизвестные новые capabilities можно игнорировать; обязательные отсутствующие функции остаются unavailable.

`ProfileScope="configured_database"` для remote и `"local_desktop"` для local. Local capabilities имеет `AuthenticationRequired=false`, `Researcher=null`; local `/me` возвращает409/`local_profile_has_no_researcher`. В baseline доступны `capabilities`, `sources.catalog`. При configured persistence объявлены `games.detail`, `reports.list`, `reports.download`, `product.rankings.v7`, `classification.review`, `search.import.google-trends`, `exports.jobs`, `discovery.catalog`, `monitoring.diagnostics`, `dashboard.kpi_history`, `research.reports`, `analysis.jobs`, `collection.jobs`, `discovery.jobs`. Последние четыре обозначают existing research read reports и соответствующие job families; read/write permission определяется отдельно по операции. Это не подмена research reports продуктовой projection `product.rankings.v7`. `scheduler.control` объявляется только соответствующему admin (либо локальному профилю с backend). Capability означает реализованную/сконфигурированную возможность; HTTP readiness отдельно проверяет текущую доступность хранилища.

Missing, unknown, malformed, revoked и expired bearer credentials дают одинаковый HTTP401/`authentication_required` с `WWW-Authenticate: Bearer`. Недостаточное разрешение — HTTP403/`permission_denied`. Scheduler дополнительно сохраняет прежние control-token ошибки и revision409. Ни auth failure, ни token rotation не дают основание автоматически повторять неоднозначный POST.

## Verification gate

Новые tests проверяют реальные API routes, fail-closed startup, две identities, read/write и admin/control/revision fences, точную expiry, ревокацию, HTTP/forwarded rejection, version/status semantics, отсутствие credentials в payload/logs и legacy profile. Isolated Kestrel HTTPS fixture использует self-signed certificate, доверяемый только своим тестовым клиентом через `CustomRootTrust`; второй клиент без этого trust обязан отвергнуть TLS. Shipping client не получает certificate bypass.

Совместная Release сборка83–85 (включая migration23): PASS, 0 warnings/errors. Финальный полный main unit/HTTP suite: **883/883 PASS, 0 skip, 10s**, `artifacts/verification/integrated83-85/main-current.trx`; он включает все 76 security/foundation/boundary cases и actual Kestrel HTTPS в одном актуальном наборе. Exact Contracts1.1.0 опубликован основным исполнителем; frontend F82 consumer/wiring принимаются отдельно.

После exact client route audit добавлены четыре feature IDs существующих operations: research.reports, analysis.jobs, collection.jobs, discovery.jobs. Это data-only append, без DTO/package изменений. Отдельная main/API Release сборка0/0 и две researcher capability проверки PASS: `artifacts/verification/task85/capabilities-append-build.log`, `capabilities-append.trx`/`.log`. Бинарные/source fingerprints этого среза — `capabilities-append-fingerprints.json`. Полный883 suite был до append; его не выдают за повторённый после изменения списка feature IDs. Общий real PostgreSQL schema23 gate у root:299/299 PASS,0skip.

Сохранён первый targeted прогон: 75 PASS / 1 FAIL, 0 skip, `artifacts/verification/task85/remote-profile-targeted.trx` и `.log`. Единственный FAIL — handshake Kestrel HTTPS fixture с ephemeral private key в Windows Schannel. Минимальная fixture-only замена на in-memory PKCS12 materialization исправила этот case: `actual-https-retry.trx`/`.log`, 1/1 PASS. Обе researcher identities приняты через настоящий HTTPS; отдельный клиент без custom trust отвергнут TLS. Это подтверждает [описанную dotnet/runtime особенность](https://github.com/dotnet/runtime/issues/114640), без изменения production TLS/auth либо trust store. Scoped PFX key удаляется при disposal сертификата. Начальные fingerprints сохранены в `initial-binary-source-fingerprints.json`; неуспешный evidence не удалён.

Публичный deployment, реальные researcher credentials и реальный пользовательский сертификат не проверены и не создавались.
