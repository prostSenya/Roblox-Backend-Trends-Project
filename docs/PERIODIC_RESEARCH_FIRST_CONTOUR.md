# Durable first contour TASK 83

Дата: 2026-10-21. **Принятый first contour реализован и проверен локально; YouTube и реальная live-history acceptance остаются открытыми.** Реальные provider calls и пользовательские БД/секреты не использовались. [Принятое решение](SOURCE_SCHEDULING_PROPOSAL.md); [отдельный ещё не принятый YouTube quota проект](YOUTUBE_RECURRENCE_QUOTA_PROPOSAL.md).

## Что добавлено

- `PeriodicDiscoveryPolicy` задаёт фиксированные Search/Recommendations окна 6h, Developer 24h, limits 3 queries ×2 pages /2 roots ×depth1 ×6 total nodes /2 typed creators и daily lifecycle days=3. UTC window/config/policy identity и Search session ID детерминированы. Изменение unrelated family flag не создаёт новый Search plan.
- `PeriodicDiscoveryPlanner` читает только retained offline inputs. Сначала проверяет уже сохранённый occurrence; повторные ticks не resample seeds. Первый commit атомарно замораживает весь bounded batch, включая empty batch. Пустой corpus объясняется `no_retained_seeds`/`already_staged_empty`, не выдаётся за выполненный provider поиск.
- `StagePlanOnceAsync` использует нынешние discovery plans/items/paths/jobs в одной PostgreSQL transaction и advisory lock. Новый framework/schema не нужен. Crash до commit не оставляет частичного списка roots. Конкурирующий scheduler не добавляет другие roots в уже созданный occurrence.
- `ResearchSchedulePeriodicWorker` — отдельный DB-only loop роли scheduler с прежним 5-minute tick. Создаёт лишь текущие source окна и после 00:05 UTC вызывает четыре lifecycle комбинации mechanic/theme ×visits/ccu, days=3. `ITrendLifecycleStore` сохраняет один capture на actual day; неполные/failed captures можно повторить только в текущем дне. Все четыре scheduler flags=false останавливают создание новых plans/captures. Частные Charts flags не меняют своего смысла.
- `DiscoveryPeriodicWorker` — отдельный opt-in loop рядом с collection/roblox. Round-robin, одна bounded page каждой семьи за проход, отдельный scope/error boundary. Claim строго по текущему recurring plan и предыдущему **уже существующему** plan только в его 1h grace; family-wide manual plans не активируются. Старые окна не создаются и не воспроизводятся.
- Оба clients остаются под existing shared HTTP budget/cooldown. Search/Recommendations GET имеют 20s deadline; Developer содержит до двух GET по 20s. Новый исполнитель ограничивает всю операцию 60s при default lease 2m, commit остаётся fenced. Provider RetryAt из budget exception переносится в job retry без сокращения; слишком длинная граница (>1day) не обходится повтором.

Все новые признаки выключены по умолчанию. Код не добавляет startup network calls. Executor не вызывает Charts/YouTube/TikTok/Wordstat/GoogleTrends. Новая public Contracts версия не требуется.

## Non-secret настройки

Пример **выключенного** конфига; не содержит credentials:

```json
{
  "Roblox": {
    "SharedBudget": {
      "Enabled": false,
      "RequestsPerMinute": 24,
      "MinimumIntervalMs": 2500
    }
  },
  "Worker": {
    "ResearchSchedule": {
      "Search": { "Enabled": false },
      "Recommendations": { "Enabled": false },
      "Developer": { "Enabled": false },
      "Lifecycle": { "Enabled": false }
    }
  }
}
```

Любой network family opt-in требует `Roblox:SharedBudget:Enabled=true`; иначе startup отклоняет конфигурацию. Общий предел относится ко всем Roblox outbound attempts этой установки, включая existing Charts/metadata. Это локальная coordination policy, не обещание provider allowance.

Search принимает optional строку `Worker:ResearchSchedule:Search:Queries` с разделителем `;`, например `Pet Simulator;Obby`, и integer `GeneratedQueries`. При отсутствии manual phrases default generated=3; при наличии manual phrases default generated=0. Combined normalized manual + requested generated ≤3. Generated phrases используют только retained metadata и lineage, без LLM/provider calls. Пустые фразы, controls, >128 chars и превышение combined cap отклоняются. Empty retained catalog замораживает empty occurrence до следующего окна; для явного bootstrap можно задать manual phrases. Наличие phase=unknown не заменяется отсутствием запроса.

Для network path нужны одинаковые family opt-ins у scheduler (staging) и collection/roblox (execution). Один только scheduler не делает HTTP; один только collector не создаёт планы. Другие roles/sources игнорируют эти opt-ins и не активируют Roblox recurrence. Lifecycle требует лишь scheduler flag и PostgreSQL; network budget для него не нужен. Эти четыре lifecycle captures — существующие label research observations, отдельные от dashboard KPI history 84.

Plan expiry = UTC bucket end +1h, обновление не продлевает срок. Поэтому occurrence не удаляется внутри исходного окна и не создаётся повторно после cleanup. После restart создаётся только текущее окно; сохранённый предыдущий план исполняется лишь в своей grace. Данные/время наблюдения не backfill. При изменении именно Search query configuration создаётся новая policy/config identity, поэтому исходные daily baseline limits относятся к стабильной конфигурации, а не к произвольным многократным операторским изменениям.

## Фактическая проверка и остаток

Пять `DiscoveryPlanStagingTests` уже вошли в общую serial PostgreSQL проверку **282/282 PASS**, 0 skipped, 3m36s: [TRX](../artifacts/verification/task79/postgres-integrated79-81-attempt2.trx). Проверены concurrent one-winner whole batch, frozen empty/resampled roots, rollback всех rows/jobs при сбое посередине, policy mutation и expiry-before-cleanup. Это доказательство atomic primitive, не ещё не выполненного нового periodic loop suite.

Актуальная общая Release build прошла без warnings/errors. Новый [unit run](../artifacts/verification/integrated83-85/history-policy-unit1.trx) — **28/28 PASS** (21 periodic policy +7 dashboard history). В [первом serial PG run](../artifacts/verification/integrated83-85/history-periodic-pg1.trx) все 9 settings, 5 atomic staging и 2 planner scenarios PASS; два worker scenarios обнаружили реальный дефект error handling. Новый код передавал неразрешённые heartbeat error codes; строгая allowlist выбрасывала исключение прямо из catch, прерывая BackgroundService после намеренно введённой fixture ошибки. Исправлено на существующие `worker_loop_failed`/`job_attempt_failed`, подробные reasons сохранены в structured logs; heartbeat cycle записывается до работы, чтобы не стирать только что возникшую ошибку. Wait helper теперь немедленно наблюдает ExecuteTask fault/неожиданное завершение вместо маскировки под timeout. Пределы операций/20s test wait не повышались.

Исправление подтверждено тем же реальным seam: [повторный serial PostgreSQL run](../artifacts/verification/integrated83-85/history-periodic-pg2.trx) — **8/8 PASS**, 0 skipped, 7s: все 4 periodic scheduling cases и 4 dashboard history cases. Три history failures первого прогона отдельно исправлены root как ошибка EF query translation; они не скрыты. Latest build3 0 warnings/errors. Failure injection теперь оставляет Search retryable и позволяет Recs/Developer завершиться; source budget counters равны числу fixture outbound calls, unrelated manual job имеет AttemptCount=0. Daily capture переживает pause, failure recovery и restart; именно средний пропущенный день остаётся gap. Все 21 policy +9 settings +5 staging +4 scheduling cases подтверждены PASS; общие наборы не суммируются в вымышленное число уникальных тестов. Debug instrumentation/prototype files не добавлялись.

TASK 83 целиком не закрыта: YouTube quota/corpus recurrence требует отдельного account gate; длительный разрешённый accumulated-history run не выполнялся. New source access 82 и реальная calibration 78 остаются своими открытыми задачами. Defaults в реальном окружении не переключались, live source history не накоплена.
