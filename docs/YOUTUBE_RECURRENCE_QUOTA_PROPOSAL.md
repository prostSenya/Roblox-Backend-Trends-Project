# YouTube recurrence: bounded quota implementation proposal

Дата: 2026-10-21. **Не утверждено и не реализовано.** Принятый first contour TASK 83 содержит Roblox discovery и DB-only lifecycle; этот документ готовит следующий отдельный account quota gate. Ни API key, ни provider, ни новый пакет здесь не меняются.

## Существующее поведение и расчёт нагрузки

`ExternalCollectionJobHandler` вызывает Discover, затем Collect. Для explicit IDs оба вызывают `videos.list`; один запрос принимает до 50 IDs. Поэтому 500 unique videos каждые 10 минут дают `ceil(500/50) × 2 × 144 = 2880` обычных `videos.list` calls для окон одних суток. Adapter имеет до 3 HTTP attempts; общий job может иметь собственные retries. 2880 — базовый объём, не худший случай и не обещание доступной account quota. Все attempts должны списываться до реального HTTP, без возврата расхода при timeout/4xx/5xx.

Официальная [quota table](https://developers.google.com/youtube/data/determine_quota_cost), [search.list](https://developers.google.com/youtube/data/reference/rest/v3/search/list), [videos.list](https://developers.google.com/youtube/data/reference/rest/v3/videos/list), проверены 2026-10-21. С 2026-10-15 таблица отделяет default 100 `search.list` calls/day от 10000 units/day остальных методов; videos.list стоит 1 unit. Effective quota конкретного проекта не проверена. Обнуление — midnight Pacific Time, а не rolling 24 часа.

## Non-secret конфигурация — пример, всё выключено

```json
{
  "Sources": {
    "YouTube": {
      "Quota": {
        "Enabled": false,
        "ProjectScope": "replace-with-shared-project-scope",
        "EffectiveLimitsConfirmed": false,
        "EffectiveSearchCallsPerDay": 100,
        "EffectiveOtherUnitsPerDay": 10000,
        "LocalSearchCallsPerDay": 80,
        "LocalOtherUnitsPerDay": 9000,
        "MinimumIntervalMilliseconds": 1000
      }
    }
  },
  "Worker": {
    "YouTubeRecurrence": {
      "Enabled": false,
      "MaximumVideos": 500,
      "IntervalMinutes": 10,
      "GraceMinutes": 20,
      "EnableAutomaticSearch": false
    }
  }
}
```

`ProjectScope` — стабильный явно заданный opaque ASCII ID длиной 1..80 для **Google Cloud project**, одинаковый у всех процессов этой установки, использующих этот проект. Не хешировать API key, не помещать credential в scope/logs/payloads. Разные API keys одного проекта обязаны пользоваться тем же scope. Другие программы/машины с этим Google project вне общей БД не координируются: подтверждение effective limits и резерв принадлежат оператору.

Активация recurrence требует `Quota.Enabled`, `EffectiveLimitsConfirmed`, непустого проверенного scope и server-side существующей API key. `Local*` должны быть положительными и ≤ явно подтверждённых `Effective*`; предложенные 80/9000 не выдаются за автоматически принятые значения. Quota gate включается **на все YouTube запросы этой установки**, включая ручные jobs; иначе recurrence может сосуществовать с неучтённым расходом. Включение quota gate само по себе не запускает ни одного запроса. Automatic Search остаётся false; изменение требует отдельного согласования corpus/query budget.

## Provider-day quota: одна новая bounded PG сущность

Предлагаемая таблица `youtube_quota_days`:

| Поле | Смысл |
| --- | --- |
| `scope_key`, `day_start_utc` | Composite primary key: один Google project и один provider day |
| `day_end_utc` | Следующая local midnight Pacific Time, сохранённая в UTC |
| `search_calls`, `other_units` | Только монотонные charged counters текущего дня |
| `search_limit`, `other_limit` | Локальные лимиты, при повторном reserve можно только уменьшить в текущем дне |
| `next_allowed_at_utc`, `cooldown_until_utc` | Общая spacing/Retry-After граница проекта |
| `persisted_at_utc`, `expires_at_utc` | Первая запись + обычный TTL ≤45 суток; updates не продлевают retention |

Это технические counters без видео/queries/observations/user payload. Исключение TTL из решения 77 не расширяется: строки дневные, обычный TTL сохраняется. В момент истечения строка относится к давно завершённому дню, поэтому её удаление не обнуляет текущий дневной counter. Add migration, model/snapshot, cleanup registration/index для scope/day. Root отдельно генерирует deploy.sql после build.

Port `IYouTubeQuotaGate` содержит только Reserve(method), Defer(scope, deadline), MarkProviderQuotaExceeded(method). Handler разрешает `GET https://www.googleapis.com/youtube/v3/videos` и `/youtube/v3/search`; неизвестный host/method/path при enabled gate отклоняется до сети. Search списывает 1 search call; videos — 1 other unit. Новые методы не получают выдуманную стоимость.

Reserve transaction:

1. `pg_advisory_xact_lock` по quota scope, затем DB `clock_timestamp()` — единые часы для всех процессов. Не использовать клиентское время как authoritative provider day.
2. Вычислить текущие Pacific local date boundaries через PostgreSQL `America/Los_Angeles`, сохранить обе UTC границы. Нельзя вычислять end как start+24h. Pure boundary helper/tests дополнительно проверяют Windows/IANA timezone resolution.
3. Insert current-day row ON CONFLICT, lock row, применить `min(saved limit, configured limit)`; изменение конфигурации не возвращает потраченный расход.
4. Прочитать максимум 3 последних дневных rows этого scope для общей spacing/cooldown (Retry-After ограничен ≤24h). Это покрывает переход через 23/25-часовой день и response от запроса предыдущего дня. Все Reserve/Defer/Mark выполняются под одним scope lock. Индекс и LIMIT обязательны.
5. Если max(now, next_allowed, cooldown, quota day end при исчерпанной нужной bucket) > now, вернуть точный RetryAt без charge и без HTTP. Иначе атомарно увеличить ровно нужный counter и записать next_allowed. Commit **до** отправки запроса; crash после commit может консервативно потратить permit, но не разрешает лишний запрос.
6. DB failure/invalid scope/timezone → fail closed, без fallback in-memory counters и без outbound request.

HTTP handler создаётся для existing named YouTube client и разрешает gate scope через свежий DI scope на каждый request. На локальный отказ возвращает synthetic HTTP 429 с Retry-After до точной границы: существующий adapter отдаёт `rate_limited` с `RetryNotBeforeUtc`, existing worker переносит retry. Точный внутренний reason (`daily_search_limit`, `daily_other_limit`, `provider_cooldown`, `quota_store_unavailable`) остаётся structured log, без секрета/полной URL query. Изменение public Contracts не требуется. Не выполнять короткие adapter retries, если RetryAt находится позже его маленького retry budget.

Граница существующего worker: retry delay >24h сейчас завершает attempt диагностикой `source_retry_after_exceeds_job_budget`, не сокращая provider deadline. В начале 25-часового Pacific дня reset может находиться дальше 24h. Для proposed recurring job с hard lifetime ≤30min это всё равно missed window, без backfill; manual job может завершиться этой диагностикой и потребовать нового явного запуска после reset. Этот вариант сохраняет текущую утверждённую queue policy. Поддержка автоматического ожидания до 25h для manual jobs потребовала бы отдельного bounded изменения queue/worker policy и тестов; она здесь не объявляется существующей и не обходится уменьшением Retry-After до 24h.

429 provider и quota-relevant Retry-After обновляют общую durable cooldown. Ответ 403 с `quotaExceeded`/`dailyLimitExceeded` закрывает соответствующую bucket до её actual provider-day end; storage path атомарен с scope lock. Для разбора 403 максимум существующих 2 MiB и восстановленный buffered body, чтобы adapter увидел тот же ответ; malformed body не становится quota evidence. Отсутствующий/невалидный Retry-After использует нынешний conservative bound, без записи нулевых статистик. Access-denied не превращается в новую автоматическую credential activation.

## Frozen corpus и отсутствие старого backlog

Принцип selection: только retained YouTube video с current accepted `game_link` на retained игру, matching parent incarnations, `EvidenceCurrent`, UTC evidence/as-of gates. Один video ID дедуплицируется независимо от количества links. Official channel ID сам не доказывает независимость v7; этот corpus не проставляет origin reviews автоматически.

Чтение RepeatableRead, максимум `MaximumVideos+1` unique IDs. >500 eligible IDs → явно `youtube_corpus_capacity_exceeded`, без молчаливой отрезанной выборки. Пустой corpus — frozen empty occurrence с объяснением. Никакого поиска по совпадению названий и подстановки похожего канала.

Отдельная таблица `source_schedule_occurrences` может сохранить **только реально необходимый** current occurrence: source/policy/config hash/UTC window start/end, frozen bounded corpus JSON/hash, status/reason, persisted/expiry. Composite unique identity, одна транзакция вставляет occurrence и ≤5 jobs по ≤100 IDs. Если existing discovery plans обобщать, сначала доказать отсутствие source-specific invariants; не помещать YouTube в Roblox-only work schema с ложным SourceId.

Очереди нужен server-internal optional `JobRequest.ExpiresAtUtc` (не Contracts DTO): PostgresJobQueue задаёт job expiry `min(now+45d, occurrenceEnd+grace)`, проверяет UTC/future и сохраняет тот же deadline при idempotent enqueue. Нынешний общий job TTL 45d недостаточен: quota-deferred старые collection jobs могут образовать catch-up поток после restart. SQL claim уже исключает expired rows; hard finite expiry сохраняет no-backfill и fairness без 45-дневной очереди старых измерений. Existing API/manual jobs с null deadline сохраняют нынешнее поведение. Idempotent validation включает expiry, retention update не сдвигает его.

Scheduler создаёт только текущее 10-минутное окно, deterministic job IDs из frozen occurrence/batch. Restart не меняет corpus или session внутри окна. Просроченные окна не создаются задним числом, observations всегда имеют фактический provider observation time. Окно +20min grace задаёт максимум 30min жизни; при quota delay за пределы hard deadline job остаётся пропущенным, не «успешным с нулём». Expired occurrence читается как gap до cleanup.

## Проверки, которые нужны до принятия реализации

- Pure tests: provider day обычный/23h/25h, PT midnight inclusivity, exact 80/9000 boundary, independent buckets, unknown endpoint, invalid config, effective/local quota relation.
- Disposable PostgreSQL: N concurrent processes не превышают лимит; counters не откатываются при смене конфигурации; restart/next day/cooldown across midnight; expired rows не участвуют, TTL не продлевается; lock ordering и timeout fail closed.
- Fixture HTTP: каждый adapter retry и каждый Discover/Collect batch списан; 500 videos base=20 calls/window; denied permit даёт 0 network calls; provider 429/403 и длинный RetryAt координируются между clients; response body/credential redaction сохранены.
- Corpus/queue: >500 rejects, links expiry/incarnation/current/as-of, frozen concurrent one-winner occurrence, crash before/after commit, stable ≤5 jobs, strict job deadline/expiry-before-cleanup, no old-window enqueue/backfill, other source progress.
- Реальное подтверждение account quotas, отдельный разрешённый bounded live run и длительная история остаются явными acceptance gates. Ни синтетические 2880 calls, ни fixture tests не подтверждают внешнюю quota или calibration.

Минимальный будущий вопрос: подтвердить effective project quotas и общий scope/внешних потребителей, затем принять 500/10min, 80/9000 local caps и hard no-backfill deadline. Без ответа можно подготовить отключённый код, но нельзя объявлять quota выбранной или запускать recurrence.
