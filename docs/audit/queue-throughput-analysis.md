# Пропускная способность очередей и ограничения измерений

Сохранённые read-only агрегаты сняты 30 ноября в 07:10:17.738462 UTC, 1 декабря в 10:10:00.238520 UTC и 2 декабря в 16:03:33.735859 UTC. Между срезами 26,995 и 29,893 часа. Агрегаты охватывают retained queued/running/failed, без completed history. [30 ноября](../../artifacts/verification/task113/live-queues.json), [1 декабря](../../artifacts/verification/task113-refresh-20261201/live-queues.json), [2 декабря](../../artifacts/verification/task113-refresh-20261202/live-queues.json).

| Тип и состояние | 30.11 | 01.12 | 02.12 | Изменение за интервалы | Старейший available_at на 02.12 UTC |
|---|---:|---:|---:|---|---|
| collection queued | 12 424 | 14 899 | 18 473 | +2475 / +3574 | 28.11 17:33:17 |
| collection failed | 12 515 | 12 556 | 12 562 | +41 / +6 | 23.10 11:43:44 |
| catalog_statistics queued | 17 | 12 | 31 | −5 / +19 | 02.12 16:01:01 |
| catalog_statistics running | 0 | 1 | 0 | +1 / −1 | — |
| catalog_statistics failed | 9547 | 9872 | 10 243 | +325 / +371 | 23.10 11:43:43 |
| roblox_discovery queued | 3 | 4 | 5 | +1 / +1 | 28.11 17:54:31 |
| roblox_genre_discovery queued | 3 | 4 | 5 | +1 / +1 | 28.11 17:57:18 |
| discovery_search queued | 21 | 21 | 21 | 0 / 0 | 23.10 11:23:49 |
| discovery_recommendations failed | 4 | 4 | 4 | 0 / 0 | 26.10 12:12:13 |
| discovery_developer failed | 1 | 1 | 1 | 0 / 0 | 27.10 00:05:09 |

Ноль для running обозначает отсутствие группы в момент снимка. Не перечисленные job types отсутствовали в сохранённых фазах. Classification отдельно подсчитана как таблица, 0 записей. Указанная дата available_at меняется после defer/retry и отличается от первоначальной даты создания задания.

- **Collection.** Очередь прибавляла примерно 91,7 и 119,6 записи в час. Первая доступная дата немного сдвинулась вперёд. Из сдвига нельзя восстановить числа успешно выполненных заданий, исключённых по TTL, отсроченных и окончательно упавших. Это наблюдаемое нетто-накопление, а не скорость поступления.
- **Stats.** Retained failed прибавляли 12,0 и 12,4 записи в час. В отдельных rolling 24h срезах по persisted_at обнаружены 307, 288 и 288 retained failed с invalid_source_response. Это около 12,0–12,8 ошибочных jobs на час внутри этих окон при равномерном делении, без сведений о распределении внутри окна. Суммировать rolling counts с нетто-изменением нельзя. Различие scope включает границы окон, время перехода и retention.
- **Charts/Genre.** Каждая очередь выросла на одну запись за интервал при неизменной старейшей available_at. Это совместимо с дневным планированием при задержке, как и с другими сочетаниями созданий, завершений и переносов. В snapshots нет знаменателя успешности.
- **Search.** Возраст старейшей записи на 2 декабря около 40 суток. Стабильные counts и age совместимы с истёкшим или неактивным планом. Без планов и source flags нельзя причислить её к runnable backlog.
- **Universe Scan, классификация и прочие типы.** Исторические rates из этого агрегата не вычисляются. Classification нужен счётчик вызовов workflow и approvals. Scan нужен lifecycle по batches, outcomes и checkpoint прогрессу.

[Срезы ошибок 30 ноября](../../artifacts/verification/task113/live-recent-failures.json), [1 декабря](../../artifacts/verification/task113-refresh-20261201/live-recent-failures.json), [2 декабря](../../artifacts/verification/task113-refresh-20261202/live-recent-failures.json).

## Что известно о фактической обработке

26 ноября в короткой приёмочной точке подтверждены 81 новое statistics job, 51 completed, 30 deferred и 0 failed. С этого окна нельзя вывести текущий production throughput. Между 30 ноября и 2 декабря число наблюдений в экспорте выросло с 6 121 630 до 9 813 336 при том же наборе игр. Это подтверждает пополнение истории, однако observations per job непостоянны из-за размера и качества batch, частичного ответа и области выгрузки. [Поставка 104](../VPS_STATISTICS_SCHEDULING.md), [приёмка 113](../reports/analytics-acceptance-tests.md), [метаданные 2 декабря](../../artifacts/verification/task113-refresh-20261202/delivery/diagnostic-summary.json).

Исторический профиль 24 RPM и batch до 50 IDs даёт верхнюю оценку 120 calls за пять минут при отсутствии иных потребителей, задержек и retries. Полный пятиминутный проход по 3309 играм требует 67 requests и около 13,4 RPM при заполнении батчей. Stats, scan, chart и metadata используют общий бюджет. Они различаются приоритетом и могут расходовать несколько вызовов на job. Поэтому оценка мощности сама по себе не подтверждает starvation. [Пределы и scheduler](backend-audit-discovery.md), [варианты размеров каталога](backend-audit-performance.md).

## Какие измерения нужны

Для каждого job_type/source_id в одном UTC окне нужны arrivals, claimed, completed, terminal failed, retry, deferred, expired и recovered, размеры текущих pending/runnable и возраст oldest runnable. Дополнить их distributed HTTP attempts/grants/denials по классам, outcome/latency provider, количеством IDs requested/returned/stored и операциями skipped по freshness. Это даст actual completion rate, backlog drain rate и долю бюджета каждого контура. Подсчёт persisted_at и finished_at по ещё retained строкам даёт ограниченную сверку, а started_at и attempt_count не восстанавливают все повторные attempts или quota refunds. Нужна корреляция с журналами переходов или монотонными counters. Запросы к VPS в этой задаче не выполнялись.
