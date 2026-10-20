# Task 58 — Roblox Search / Recommendations live contract gate

**Статус:** исследовательский код и контролируемая диагностика готовы; live-интеграция не принята.

## Цель
Проверить допустимость использования API и реальные ответы Search/Recommendations до включения HTTP-worker.

## Приёмка
- [x] Найдены действующие источники документации endpoints: `apis.roblox.com/search-api/omni-search` и `games.roblox.com/v1/games/recommendations/game/{universeId}`.
- [x] Добавлен `scripts/Test-RobloxLiveDiscovery.ps1`: не более двух единичных GET, без записи в базу, с явным Query и UniverseId; не вызывается scheduler и не входит в release pipeline.
- [ ] Не получены/не подтверждены реальные JSON-схемы и обе пагинации в пользовательском окружении; тестовые fixtures не заменяют live-ответ.
- [ ] Не подтверждён допустимый режим массового использования для инструмента рыночной аналитики. Creator Third Party App Terms ограничивают агрегирование платформенных performance-метрик; требуется оценить применимость к нашему сценарию до масштабирования.
- [ ] Нет зарегистрированного сетевого worker Search/Recommendations. Старые адаптеры/очередь остаются offline; запуск HTTP не заявляется.

**Зависимости:** Task 26/30/31 и Task 41. После подтверждения контракта, правил, quotas и явного opt-in — реализовать воркеры и отдельную runtime-приёмку.
