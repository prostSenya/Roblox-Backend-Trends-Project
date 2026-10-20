# Task 59 — Серверная фильтрация каталога под WinForms

**Статус:** реализация подготовлена, тестовый и live acceptance открыты.

## Цель
Страница каталога из 10–50 тысяч кандидатов должна фильтроваться в SQL (до LIMIT/OFFSET), без получения всей таблицы клиентом.

## Приёмка
- [x] Новый независимый контракт `IDiscoveryCatalogBrowser`, SQL реализация и GET `/api/v1/roblox/discovery/candidates/search`; старый каталог не изменяется.
- [x] Поддержаны `source`, `minCcu`, `qualification`, `sortBy`, `page`, `pageSize`, `search`, `genre`, `mode`; bounded/whitelisted.
- [x] Пресет пользователя: `source=all&minCcu=50&qualification=rising&sortBy=ccu_growth`. Убывающая сортировка, стабильный tie-break UniverseId.
- [x] Не измеренные игры получают `undetermined`; квалификация rising требует свежего monitoring snapshot, нужной версии политики и реальной свежей метрики. Отсутствующая база CCU даёт null, не нулевой рост.
- [x] Написан регрессионный тест пустой истории.
- [ ] Не запускались .NET/PG тесты и не проверен query plan на 10–50k игр.
- [x] Сводный `total` сохраняется при пустой/out-of-range странице через COUNT в SQL; нужна PostgreSQL-проверка сценария.

**Особенности:** сортировка `ccu_growth` — процент latest-vs-baseline около минус 24 часа (±3 ч), а не итоговая независимая квалификация. `visits_rate` — сравнение накопительных Visits между сопоставимыми точками. Подтверждённый статус rising — отдельная policy. Сортировка и отбор выполняются PostgreSQL. Свежесть CCU ≤8 часов.

**Зависимости:** Task 19, 18/B, 41, 57. Search источники появятся в выдаче только после успешного Task 58.
