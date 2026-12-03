# 95 — Исправления повторной проверки Universe scan

Статус: локально выполнено и проверено, 2026-10-25.

## Проблема и результат

Пользователь поручил исправить два воспроизведённых дефекта TASK94 и подготовить поставку. После failed первого auto-seed пакета scanner пересчитывает MAX и может пропустить диапазон; promotion проверяется раньше deadline30 и принимает поздние факты. [Review](../artifacts/verification/task94-review/REVIEW.md) сохраняет исходные доказательства, main917 и последовательный PG422 PASS, не покрывавшие эти случаи.

Результат: начальный диапазон восстанавливается из retained попыток до первого completed checkpoint. Поздняя оценка использует только факты до предельного срока кампании; достижения внутри допустимого окна не теряются из-за паузы evaluator. Данные после deadline не дают promotion.

## Приёмка

- [x] Regression для первого auto-seed failure — RED воспроизвёл потерю первого диапазона после обновления MAX независимым discovery. Scheduler восстанавливает начало из первой retained forward-попытки; GREEN подтверждает повтор исходного диапазона на следующие UTC сутки.
- [x] Regression late promotion и задержанной оценки ранее достигнутого порога — RED подтвердил ошибки pure policy и PG history window. Окно ограничено концом кампании; поздние факты не дают promotion, достижения до deadline восстанавливаются после паузы evaluator. Оба уровня GREEN.
- [x] Адресные тесты очереди/monitoring/readside и сборка — build: 0 warnings/errors; targeted105 и отдельная quota7 PASS, основной suite919 PASS. SQL24 применён дважды, owned PostgreSQL остановлен; пользовательская БД и providers не использовались.

## Доказательства

Исходные RED: [два policy tests](../artifacts/verification/task95/policy-red.trx), [два PG regressions](../artifacts/verification/task94/0b4e39a4c42e43ed9e6d98f6e71b7a71/tests.trx). После исправлений: [acceptance](../artifacts/verification/task94/7ac98cb33dc9439eabada477650259ed/acceptance.json), [targeted105](../artifacts/verification/task94/7ac98cb33dc9439eabada477650259ed/tests.trx), [quota7](../artifacts/verification/task94/7ac98cb33dc9439eabada477650259ed/quota-tests.trx), [main919](../artifacts/verification/task95/main-green.trx). Длительное live-наблюдение и VPS rollout не выполнялись.

## Связи и продолжение

[94](TASK_94_UNIVERSE_SCAN.md) — исходная реализация; [96](TASK_96_UNIVERSE_SCAN_INSTALLER.md) и [97](TASK_97_UNIVERSE_SCAN_DELIVERY.md) используют исправленные binaries. См. [roadmap](ROADMAP_TASKS.md). Локальные исправления приняты; поставка и native Linux приёмка ведутся в97. User DB/Roblox/VPS не затрагивались.
