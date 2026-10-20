# 66 — Тесты логики

**Статус: выполнено.**

Проблема: исторический зелёный прогон не доказывает правильность всей логики. Результат — актуальный прогон и содержательные тесты обнаруженных пробелов.

- [x] Выполнены существующие backend-тесты; TRX/вывод в artifacts/verification/audit/baseline/full. Assertions 993/993 без пропусков; команда вернула 1 из-за ошибок cleanup fixtures (DROP DATABASE timeout), поэтому весь прогон пока не принят.
- [x] Покрытие сопоставлено с [аудитом](TASK_65_CONCEPT_AUDIT.md); добавлены 65 существенных проверок: Catalog 39, Monitoring retention 15 (включая observed row-lock race), WorkerRetryAfter 10, SnapshotReplay 1. Чистые формулы и существующие edge cases не дублировались.
- [x] Исходные дефекты воспроизведены: первый regression 57 cases, 33 failed/24 passed; TRX artifacts/verification/audit/regressions/before.trx. После минимальных исправлений catalog/retry 49/49 и retention/replay 15/15, команды завершились 0, cleanup errors нет. Дополнительно закрыты continuous supervisor >45d и long cooldown >queue budget без раннего retry.

Release build прошёл без ошибок/предупреждений. Итоговый полный прогон **1058/1058**, exit 0, без пропусков/fixture cleanup errors; новые concurrent-stop и детерминированный replay прошли. Дополнительно 14 client contract scenarios. [Команды, TRX и ограничения](../reports/2026-10-20-final-verification.md). Disposable PostgreSQL PG18.4; прикладные БД и внешние providers не использовались. Остаточные source policy/live gates описаны в roadmap.

Связи: аудит 65 определяет покрытие; результат открывает [очистку](TASK_67_CLEANUP.md); финальный прогон в [70](TASK_70_FINAL_VERIFICATION.md).
