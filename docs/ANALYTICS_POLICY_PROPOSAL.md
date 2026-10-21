# Предложение аналитической политики v7

Дата: 2026-10-21. **Статус: пользователь принял как v7 pilot с experimental warnings и отдельной незакрытой calibration acceptance.** Явное решение получено в текущем чате 2026-10-21 и передано исполнителю основным агентом. Утверждены определения этого варианта для реализации; это не доказательство качества на реальных трендах. Текущий `v6-external-interest` не изменяет значение уже сохранённых snapshots.

Связанные задачи: [78 — policy gate](../Tasks/TASK_78_ANALYTICS_POLICY.md), [79 — metadata/classification](../Tasks/TASK_79_METADATA_CLASSIFICATION_COMPLETENESS.md), [80 — scoring](history/BACKEND_80_PRODUCT_SCORING_ACCEPTANCE.md), [81 — rankings](history/BACKEND_81_SNAPSHOT_RANKINGS_ACCEPTANCE.md), [83 — history](../Tasks/TASK_83_SOURCE_SCHEDULING_RESEARCH_HISTORY.md). Требования: [design §7](../.agents/references/PROJECT_DESIGN_DOC.md).

## Что уже принято и сохраняется

- Веса Popularity/Growth/Opportunity из design; External Interest = 0.5 × нормализованная YouTube activity + 0.5 × нормализованный search interest. Отсутствие компонента оставляет составной score `null`, веса не перераспределяются.
- Min-max 0..1 внутри сравнимой шкалы. Пустая, одноэлементная или константная cohort даёт `null / insufficient_comparison`; произвольные нули и 0.5 не добавляются.
- Existing Roblox current-age 15 минут, 7d visits baseline ±15 минут, actual elapsed velocity и 14d acceleration; текущие YouTube и Google Trends window/context/missing правила. Их точные implementation definitions сохраняются, новые ниже их не переопределяют. При сверке source исправлена описательная оговорка о baseline tolerance; сам временной алгоритм не изменён.
- `zero`, `missing`, `partial`, конфликт и недоступный источник различимы. Visits не означают уникальных игроков; channel ID не доказывает независимость владельца.
- Snapshot immutable; исходные DTO/bytes старых snapshots не пересчитываются. Максимум хранения прикладных строк 45 суток от первого сохранения; метаданные создания игры имеют отдельный смысл.

## Реестр незакрытых решений

| Область | Сейчас в source | Предлагаемое решение, требующее принятия |
| --- | --- | --- |
| Competition | Builder передаёт `null` | Относительная насыщенность принятой комбинации в зафиксированном каталоге, поровну по peer games и проверенным owner groups |
| Freshness | `null` | Возраст самой Roblox-игры по официальному CreatedAt, линейное окно 45 суток; это не новизна обнаружения и не дата обновления |
| Confidence | Score `null`, label low | Минимум измеримой полноты, истории, подтверждения происхождения и качества; индекс достаточности, не вероятность успеха |
| Фазы | Всегда insufficient_history | Детерминированные signed velocity thresholds ±10%, volume guard, независимое подтверждение, Hot по обоим scores ≥0.8 |
| Аномалии | Conflicts/reset counters уже исключаются | Скачок ≥10× либо падение ≥90% — review flag; не объявлять мошенничеством и не удалять исходные данные |
| Агрегаты | Есть counts/research triage | Median score, ≥3 eligible games, ≥2 verified owner groups, coverage ≥80%; отдельный scope и membership |
| Social format | Нет принятой таксономии | Закрытый стартовый словарь social axes с ручным accepted review; unknown остаётся unknown |
| Calibration | Нет labelled corpus | Сначала synthetic boundary oracle + затем 60 независимых вручную размеченных примеров; качество не объявлять до оценки |

## Общий контекст расчёта

Каждый расчёт фиксирует snapshot ID, algorithm/policy version, `PeriodEndUtc = T`, `CapturedAtUtc`, полный упорядоченный набор Universe IDs, accepted labels и их evidence, owner group identity и source contexts. Snapshot scope — наблюдаемый выбранный retained каталог, а не вся Roblox-платформа. Пагинация и сортировка UI не меняют cohort.

Мин-макс выполняется по одинаковым sourceId/metricKey/unitScale/region/language, common temporal policy и comparison anchor. Search дополнительно разделяется по явным ImportId/context hash/window end; окна разных импортов не смешиваются. Не сравнивать Wordstat counts с Google Trends index и будущим alpha API scale. Недостаток данных для конкретного компонента не устраняется изменением cohort под одну строку.

Поддержка источника и его наблюдения фиксируются на T/CapturedAt; будущие corrections и classification reviews не меняют исторический snapshot. В explanation входят использованные IDs, counts/denominators, параметры и все missing/quality/coverage reasons. Snapshot доступен не дольше самого короткого требуемого retained input lifetime по принятому persistence-контракту.

## Competition Score

1. Target обязан иметь хотя бы один accepted label на каждой оси `mechanic`, `theme`, `social_format`. Label evidence и target identity должны принадлежать этому snapshot. Proposed/rejected/expired/unknown labels не включаются. Пустая ось означает `null / competition_classification_missing`.
2. Peer — другая eligible игра в том же snapshot, у которой есть хотя бы одно общее accepted значение **на каждой из трёх осей**, current eligible CCU > 0 и verified canonical owner group. Одна игра считается один раз при любом числе совпадений. Игры того же canonical owner group, что target, не считаются независимыми конкурентами. Непроверенные owner identities не склеиваются по display name.
3. Для каждой target игры вычисляются `G = число peer games`, `D = число distinct peer owner groups`. Нормализовать G и D отдельно по всем eligible targets общего snapshot scope с одинаковой taxonomy/policy. `Competition = 0.5 × norm(G) + 0.5 × norm(D)`.
4. Для competition calculation input bounded capture должен быть полон в заявленном scope. Truncation/capacity/expired required membership дают `null`, а не ложную нулевую конкуренцию. В explanation сохраняются число неразмеченных и unknown-owner candidates и предупреждение `competition_is_observed_catalog_relative_not_market_total`.
5. Known G=0/D=0 — действительные нули исходного count. Но cohort с одинаковыми counts всё равно даёт normalized `null`; отсутствие контраста не доказывает отсутствие конкуренции рынка. Никакой fixed market size из макета не добавляется.

Пример: G=[0,2,4], D=[0,1,2] → Competition=[0,0.5,1]. G=[2,2] → norm(G)=null, значит Competition=null даже при различающемся D. Установленные 0.5/0.5 — новые предлагаемые веса, они требуют согласования.

## Freshness Score

`ageDays = (T - OfficialGameCreatedAtUtc).TotalDays`, `Freshness = max(0, 1 - ageDays / 45)`.

CreatedAt обязателен, UTC и не позже T; будущая/неизвестная дата даёт `null / creation_time_invalid_or_missing`. `UpdatedAt`, первое обнаружение и повторное сохранение после TTL не омолаживают игру. Возраст может быть больше 45 дней: прикладная запись создана недавно, хотя сама игра старая. Это предлагаемая operationalization новизны игры; новизна сочетания labels требует отдельной будущей методики и этим полем не притворяется.

Границы: age=0 →1; 22.5d →0.5; 45d →0; 46d →0; future →null. Полезность именно 45d как возраста новизны ещё должна проверяться corpus; совпадение с retention не является статистическим обоснованием.

## Confidence Score и label

Confidence — объяснимый индекс достаточности **этого измерения**, не точность прогноза, не вероятность успешной разработки.

- `C = N / 10`, где N — число доступных normalized базовых компонентов Popularity/Growth: CCU, visits velocity, YouTube activity, search interest, influencer breadth, visits delta, acceleration, new content count, creator breadth growth, search delta. `null` не считается доступным; известный normalized zero считается.
- `H = min(R/3, Y/2, S/2)`. R — число валидных Roblox anchors current/-7d/-14d (0..3); Y — число полных сравнимых YouTube activity windows current/previous (0..2); S — число полных Google Trends windows current/previous выбранного import (0..2). Каждая доля ограничена 0..1. Отсутствие исторического окна отражает известный пробел coverage, а не нулевую метрику.
- `I = min(V / 2, 1)`, где V — число подтверждённых provenance origin groups, дающих сопоставимые positive/negative направления, с независимостью, явно подтверждённой accepted evidence. Разные URL, channel IDs или названия платформ сами по себе V не увеличивают. Roblox counters дают один origin group; скоординированные/promotional/reposted external signals относятся к тому же происхождению. При неизвестной независимости внешний origin не увеличивает V.
- `Q = 1`, если использованные входы проходят freshness/scope/time/conflict/reset checks и нет pending anomaly review; иначе Q=0. Исключённый единичный плохой input отражается missing reason; критический конфликт необходимого ряда даёт Q=0.
- При наличии хотя бы одного eligible наблюдения `ConfidenceScore = min(C,H,I,Q)`. Если наблюдений нет вообще, score=null и label unavailable либо manual по capability; неизвестный спрос не становится measured zero.
- High: score≥0.8 **и** H=1/I=1/Q=1. Medium: score≥0.5 и Q=1, если не High. Low: остальные вычислимые случаи. Manual/unavailable возвращаются явно, если автоматическое evidence отсутствует.

Пример: C=1,H=1,I=1,Q=1 →1/high. C=0.8,H=1,I=1,Q=1 →0.8/high. C=0.8,H=1,I=0.5,Q=1 →0.5/medium. Недостающее search window даёт H=0.5 максимум; критический conflict →0/low с reason. Эти пороги и min-policy предложены; они не заменяют expert calibration.

## Фазы отдельной игры

Использовать реальные signed visits velocities по двум последовательным валидным окнам с прежней temporal policy: v0 за предыдущее окно, v1 за текущее. `r = (v1-v0)/v0` вычисляется только при v0≥100 visits/day. Порог 100/day — предлагаемый low-volume guard, а не метрика DAU. Если v0 меньше, относительный рост не показывается как доказанный процент.

External positive confirmation — положительное изменение измеримой YouTube activity между двумя полными comparable windows либо положительный SearchDelta, вместе с accepted origin evidence, дающим V≥2 для Roblox+подтверждения. Одно новое видео, один viral post или повтор того же автора сами не доказывают независимое воспроизведение.

Проверки применяются в следующем порядке, с точными включёнными границами:

1. Нет fresh current / есть unresolved counter conflict/reset / pending extreme-jump review → `insufficient_history`, явные reasons; phase не вычисляется по испорченному ряду.
2. Есть обе валидные velocities, v0≥100 и r≤−0.10 → `cooling`.
3. Есть обе velocities, v0≥100, r≥0.10, independent external confirmation, Growth≥0.8 и Popularity≥0.8 → `hot`.
4. Те же temporal/volume/confirmation условия, r≥0.10, но не Hot → `growing`.
5. Есть обе velocities, v0≥100 и −0.10<r<0.10 → `stable` с отдельным confidence. Stable не обещает высокий интерес или успех.
6. Есть положительная v1 и ранний accepted внешний positive signal, но предыдущего полного окна нет либо low-volume guard не пройден → `emerging`, с low-history/low-base reason; это кандидат, не подтверждённый Growing.
7. Иначе `insufficient_history`, включая положительный r без независимого подтверждения. Explanation отличает `independent_confirmation_missing` от отсутствующих timestamps.

Резкий скачок v1≥10×v0 при v0≥100 или v1≤0.1×v0 — `extreme_change_requires_review`; до accepted review фаза insufficient_history/Q=0. Source observations сохраняются, counter reset не исправляется вычитанием/интерполяцией. Accepted review resolution и evidence входят в будущий snapshot; старые snapshots неизменны.

## Mechanic/theme/social и комбинации

Предлагаемый стартовый словарь social_format: `solo`, `cooperative`, `competitive`, `social_roleplay`, `mixed`. Это editorial tags, не автоматическое доказательство player behavior; допускаются несколько accepted labels и unknown. `mixed` применяется только по review evidence, а не как fallback неизвестного. Mechanics/themes сохраняют текущие словари; новые nouns не порождаются самопроизвольно.

Группа = accepted label либо реальная accepted tuple (mechanic,theme,social_format), без декартова домножения непроверенных сочетаний. Один Universe ID считается внутри группы один раз. В разных группах overlap допустим и явно отмечен; platform totals не суммируются из перекрывающихся групп.

Считать counts/known coverage всегда, scores — median каждого game score отдельно при ≥3 eligible games, ≥2 verified owner groups и ≥80% eligibility для этого score среди retained group members. Для чётного N median = arithmetic mean двух центральных values. Недостаток →aggregate null с конкретным denominator/reason. Missing games не дают нули и не отбрасываются из coverage denominator.

Aggregated phase — для группы с общим minimum scope ≥3 eligible games / ≥2 verified owner groups: если ≥60% eligible-known-phase games имеют одну phase, вернуть её; порядок tie невозможен при >50%. Иначе insufficient_history с `mixed_phases`; вернуть распределение и known/unknown denominators. Score coverage threshold80% относится к score, отдельно не переносится на phase. Hot всё равно требует group median Growth и Popularity ≥0.8 (их medians проходят score gates) и independent confirmation. При смене membership comparisons считаются на фиксированном intersection set, coverage changes показаны отдельно. Social/external связки требуют accepted game_link/tuple evidence.

## Эталонные boundary cases для согласования

| ID | Вход/условие | Ожидаемый результат |
| --- | --- | --- |
| P01 | Нормализуемые значения [10,20,30] | [0,0.5,1] |
| P02 | Cohort [20,20] либо [20] | Все null, insufficient_comparison |
| P03 | Все компоненты Opportunity=0.5 | 0.5; Competition вносится как 1−0.5 |
| P04 | Growth=.8, External=.6, Competition=.25, Freshness=.5, Confidence=.8 | Opportunity=.71 |
| P05 | P04, но Freshness=null | Opportunity=null, missing freshness; остальные веса не меняются |
| P06 | Official creation age 0/22.5/45/46d | Freshness 1/.5/0/0 |
| P07 | Дата создания позже T; first-discovery сегодня, игра создана год назад | null в первом случае; 0 во втором |
| P08 | R=3,Y=2,S=1,C=.8,V=2,Q=1 | H=.5, score=.5, medium |
| P09 | R=3,Y=2,S=2,C=1,V=1,Q=1 | I=.5, score=.5, medium; две платформы не дают High без evidence |
| P10 | P09 + critical conflict | Score=0/low; phase insufficient_history |
| P11 | v0=100,v1=110, external confirmed, Growth=.8,Popularity=.8 | hot; ровно r=.10 и оба scores=.8 включены |
| P12 | P11, Popularity=.799999 | growing |
| P13 | v0=100,v1=90 | cooling на ровно −10% |
| P14 | v0=100,v1=90.0001 либо109.9999 | stable, если нет более раннего invalidation |
| P15 | v0=99,v1=110, early external positive | emerging с low-volume reason; процент не служит Growing gate |
| P16 | v0=100,v1=110, origin independence unknown | insufficient_history / independent_confirmation_missing |
| P17 | v0=100,v1=1000 либо10, review ещё нет | insufficient_history / extreme_change_requires_review, исходные facts сохранены |
| P18 | 5 group members, 4 eligible scores [.1,.2,.3,.4], ≥2 owner groups | coverage=.8, median=.25 |
| P19 | 5 members, 3 eligible | coverage=.6, aggregate=null; counts сохранены |
| P20 | 3 из5 known phases growing, прочие stable/cooling | aggregate growing при прочих gates; ровно60% включены |
| P21 | Snapshot A сформирован до review, затем labels/owner corrected | A/bytes не меняются; новое решение только в новом snapshot/version |
| P22 | UI page1 vs page2 того же snapshot | Те же scores и cohorts; сортировка не перенормирует данные |

## Calibration и gate принятия

Предложение позволяет сначала проверить математические/semantic boundaries P01–P22. Это oracle предложенной политики, **не** representative validation. Для реальной приёмки собрать 60 distinct retained game/context cases: по10 rising/hot/stable/cooling/low-base/missing-conflict, минимум по2 snapshot dates и нескольким owner groups; включить mature/new игры, co-promoted/reposted и независимые источники. У каждой строки фиксируются IDs, период, raw provenance, blinded human labels и reasons. Никаких invented metrics или обхода provider access.

Два reviewers независимо размечают phase/quality; расхождения обсуждаются до изменения thresholds. Предлагаемые acceptance цели: 100% critical-invalid/missing cases не получают confirmed Growing/Hot/High; exact boundaries и repeatability 100%; precision confirmed Growing/Hot ≥80% на agreed labels. Это heuristic product threshold, не statistical guarantee. При N слишком малом сохранять counts/confidence interval и ограничение, не объявлять универсальную точность. Обучающие и отложенные случаи разделять до настройки; все последующие thresholds создают новую policy version.

**Решение 2026-10-21:** пользователь явно принял этот deterministic вариант как **v7 pilot** с сохранением experimental warnings и отдельной незакрытой calibration приёмкой. Принятие формул не означает, что corpus уже собран, 80/81 завершены или разрешён внешний доступ. Изменение thresholds после исследования создаёт новую версию; pilot не объявляется calibrated product model.

## Фактическая проверка

2026-10-21: сверены design §6–7, TrendScoreCalculator, MetricNormalizer, AnalysisSnapshotBuilder, TrendOpportunities и текущие policy tasks; проверяются ссылки и арифметика reference cases. Policy gate для pilot принят пользователем. Реальные labelled examples/review/quality ещё не собраны, поэтому Task78 остаётся частично открытой по calibration. Реализация и runtime evidence ведутся отдельно в Task80.
