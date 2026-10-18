# TASK 25 — Первый экран каталога Discovery (локальный UI)

**Статус:** код реализован в рабочей ветке, автоматические проверки JS и Go пройдены; финальная приёмка Windows/.NET 10/PostgreSQL и визуальная проверка пользователем **ожидаются**.

## Цель и границы

После подтверждения Task 17 пользователь попросил начать полноценный интерфейс, не копируя исходный проект. Это **промежуточный продуктовый экран только для доступного discovery API**, а не полный Task 21 с мониторингом истории CCU и механиками.

- UI размещён в `RobloxTrendsWebApi/wwwroot/app/` как независимые статические файлы (`index.html`, `styles.css`, `main.mjs`, `data.mjs`); обращаться к БД или Roblox непосредственно запрещено.
- Для `.mjs` задан явный `text/javascript` MIME type в `Program.cs`, без включения `ServeUnknownFileTypes`.
- Старый диагностический UI `/discovery-lab/index.html` сохранён без изменений.
- Windows launcher открывает `/app/index.html` и запускает уже опубликованные API и worker. Release-сборка проверяет присутствие главного экрана.
- Обновления изготавливаются **патчем к единственному репозиторию**, а не копированием source-проекта. PostgreSQL и секреты не затрагиваются.

## Критерии и факт

- [x] **Каталог по реальным read-эндпоинтам** `GET /api/v1/roblox/discovery/runs` и `/runs/{runId}`; клиент дедуплицирует Universe ID и сохраняет обе позиции. Программно проверен union и пересечения в `tests/ui/data.test.mjs`.
- [x] **Поиск, выбор подборки, жанра, сортировка CCU/ранга/имени, 25 на страницу.** Проверено пятью data-тестами; визуальный интерактивный smoke на Windows ещё требуется.
- [x] **Карточка** с источником, временем, root place, наблюдавшимся CCU; ссылка Roblox строится только если rootPlaceId известен. Нет фиктивных player count/истории.
- [x] **История запусков и сравнение двух срезов**; теги «только в текущей выдаче», «в обоих», «только в предыдущей» не приравниваются к подтверждённому выходу из Charts. Проверено unit.
- [x] **Запуск discovery из интерфейса** через POST/job polling; после `completed` свежий run читается из API и показывается в каталоге. Код проверен синтаксически; новый сценарий должен пройти live UI smoke на Windows.
- [x] **Windows launcher/source-release связь**: Go `uiURL` указывает на новый каталог, `Build-Release.cmd` проверяет существование файлов публикации. Проверены Go unit, Windows cross compile.
- [ ] **Реальная приёмка**: на Windows собрать через `Build-Release.cmd`, открыть EXE, убедиться в каталогах/поиске/фильтрах/карточке, запустить discovery, сравнить два run, перезапустить, открыть прошлую историю без повторного POST. Проверить DevTools на ошибки; при проблемах прислать логи без паролей.
- [ ] **Следующие продуктовые экраны**: автоматические 6-часовые замеры, интервалы 1/3/7 суток, графики, accepted механики и их аналитика. Это Task 18–21, не реализовано настоящим экраном.

## Проверки / ограничения

- `node --test tests/ui/data.test.mjs` — 5 passed, 0 failed.
- `node --check RobloxTrendsWebApi/wwwroot/app/main.mjs` и `data.mjs` — синтаксис корректен.
- `go test ./...` из `tools/launcher` — pass; `GOOS=windows GOARCH=amd64 CGO_ENABLED=0 go build` — Windows x64 EXE собран.
- Среда редактирования не содержит .NET 10 SDK и PostgreSQL, поэтому `dotnet publish`, реальный API+worker, Windows smoke пока не выполнялись. Этого недостаточно для полного закрытия задачи.

## Зависимости

[Task 17](TASK_17_ROBLOX_CHARTS_DISCOVERY.md) — базовые persisted runs; [Task 18](TASK_18_LOCAL_MONITORING.md) и [Task 19](TASK_19_ROBLOX_GROWTH.md) необходимы для графиков/роста; [Task 21](TASK_21_MONITORING_WEB_CLIENT.md) — будущий полный frontend с принятой архитектурой размещения. [Task 24](TASK_24_WINDOWS_RELEASE.md) — упаковка .NET API/worker в Windows release.
