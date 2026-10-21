# TASK 89 — Сопоставимая историческая продуктовая серия

Дата: 2026-10-21. **Статус: отложено; вне принятого текущего scope.** Пользователь принял daily KPI history для TASK84 и оставил общий исторический score0..1 следующей задачей. Родитель — [TASK](TASK.md); основание — [принятый scope84](../docs/DASHBOARD_HISTORY_PROPOSAL.md).

## Проблема и ожидаемый результат

Нормализация v7 зависит от выбранного metric cohort/import context/окна snapshot. Соединение значений разных snapshots не задаёт сопоставимую шкалу времени. Нужна отдельно принятая политика fixed historical cohort/reference и воспроизводимое накопление inputs, после чего bounded server series и её consumer могут быть реализованы без клиентских формул.

## Будущие критерии

- [ ] **Согласовать смысл ряда.** Относительная позиция или абсолютное изменение, единицы, источники и аудитория; сейчас новая формула не принята.
- [ ] **Принять reference/cohort policy.** Frozen membership, normalization reference, missing/partial/zero, import context и смена версии; changing min/max не маскируется динамикой тренда.
- [ ] **Выбрать accumulation/TTL.** Реальные доступные наблюдения, server capture/reconstruction distinction, без backfill современных labels и без расширения45dretention.
- [ ] **Реализовать bounded API и хранение.** Только после policy gate; UTC/time/window/source/coverage/reasons и новый exact Contracts version.
- [ ] **Проверить и подключить consumer.** Boundary oracle, real-PG/HTTP, отсутствие misleading interpolation, client cancellation/layout; реальные historical quality/calibration имеют отдельную приёмку.

Ничего из checklist не выполнено. Daily KPI history84 и snapshot rankings81 остаются самостоятельными принятыми срезами. Это сохранённый продуктовый остаток, не новая обязательная ветка текущего исполнения.
