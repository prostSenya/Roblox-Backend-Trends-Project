# Матрица metadata и классификации — TASK 79

Дата: 2026-10-21. Статус: backend implementation выполнена; проверка PostgreSQL, package rollout и экспертная приёмка учитываются отдельно ниже. Родитель — [TASK 79](../Tasks/TASK_79_METADATA_CLASSIFICATION_COMPLETENESS.md).

## Источники и правила

Проверены официальные [Roblox Universes API](https://create.roblox.com/docs/cloud/reference/features/universes) и [YouTube video resource](https://developers.google.com/youtube/data/reference/rest/v3/videos). Используются уже принятые публичные game/video GET и разрешённый thumbnails GET; live credentials и запросы к providers этим документом не включаются.

API key/HTTP headers, cookies и private metadata не становятся public evidence. Отсутствующее поле остаётся `null`, наблюдаемый пустой список tags отличается от неизвестного. Icon — только URL провайдера с собственной identity; ответ thumbnails может иметь иной порядок, поэтому выбор по Universe ID обязателен. Картинки не скачиваются backend ради классификации. Собственный games link строится только из подтверждённого Root Place ID.

## Completeness matrix

| Поле / решение | Provider evidence | Состояние до TASK79 | Реализованный путь и потребитель |
| --- | --- | --- | --- |
| Roblox name/description/created/rootPlaceId | Public `games.roblox.com/v1/games` | Уже читаются; description/creation и retention сохраняются | Сохранить прежние semantics, Game detail и snapshot evidence |
| Roblox updated | `updated` той же game entity | SourceEntity читает, GameMetadata/GameRow не сохраняют | Nullable timestamp + metadata observed/provenance → detail; не заменяет creation/first-persist |
| Roblox games link | Confirmed Root Place ID | SourceEntity URL есть; GameRow его не сохраняет | Сохранить nullable canonical URL, не подставлять Universe ID вместо Place ID |
| Roblox icon URL | Public `thumbnails.roblox.com/v1/games/icons`, matched target identity, completed state | Не запрашивается/не сохраняется | Bounded source GET, nullable completed URL; не делать missing icon причиной потери game counters |
| Roblox creator identity | `creator.id` + `creator.type` | Сохраняется только display name | Nullable canonical provider identity + provenance; не доказывает owner independence |
| YouTube description | `snippet.description` | Adapter/resource storage пропускают | Nullable bounded source text → storage → content DTO; не переписывать snapshots |
| YouTube tags | `snippet.tags` | Пропущены | Nullable bounded array; missing отличается от `[]`; authoritative observation time |
| YouTube duration | `contentDetails.duration`, ISO8601 | GET уже запрашивает part, поле пропущено | Nullable parsed nonnegative seconds, invalid/unavailable остаётся unknown; search snippet не притворяется полным video resource |
| YouTube channel ID/title/publication | `snippet.channelId/channelTitle/publishedAt` | ID/publication уже сохраняются, title участвует в SourceEntity | Сохранить прежние ветки; Channel ID не означает independent origin |
| Social format | Accepted v7 pilot review | Validator/storage пока mechanic/theme/game_link | Game labels: `solo`, `cooperative`, `competitive`, `social_roleplay`, `mixed`; не угадывать unknown/mixed автоматически |
| Owner group | Accepted manual evidence | Новый согласованный тип | Game target, opaque canonical group ID; имя разработчика/Creator ID не заменяет review |
| Origin group | Accepted manual evidence | Новый согласованный тип | Game/external_entity target; opaque group ID связывает происхождение; URL/platform/channel не доказывают independence |
| Anomaly review | Accepted manual evidence | Новый согласованный тип | Game target, `confirmed_change`; existing status/evidence/reviewer gate и новые snapshot semantics у TASK80 |

## Сохранение и идентичность наблюдений

Миграция `20261021140000_MetadataClassificationCompleteness` добавляет только nullable metadata columns и проверки согласованности. Исторические строки получают unknown; `PersistedAtUtc` и `ExpiresAtUtc` не продлеваются. Игровые metadata упорядочены по своему `MetadataObservedAtUtc`; поздний старый ответ не откатывает актуальные поля, конфликтующий payload с тем же временем отвергается. Official `created`/`updated` приводятся к UTC; provenance относится к фактическому `games` GET, а observation time — ко времени получения ответа, не к дате изменения игры. Icon имеет собственные observation time/provenance и не обновляет возраст основных metadata. Каноническая ссылка `https://www.roblox.com/games/{RootPlaceId}` — явно производная от подтверждённого Place ID; это не независимо измеренное поле провайдера.

Collection сначала получает основные counters, затем обязательные game metadata и optional icon. Неуспешный основной запрос не расходует дополнительный icon GET. Необязательный icon GET использует тот же shared budget/cooldown, ограничение batch и timeout; его 429 оставляет уже полученные основные факты пригодными для атомарного сохранения, а последующие запросы продолжают соблюдать cooldown. Ошибка обязательных metadata и внешняя cancellation по-прежнему запрещают неполный Save.

YouTube basic metadata и полные `videos` details имеют разные часы наблюдения. Более новый `search` snippet не удаляет и не освежает старые description/tags/duration из `videos`; наблюдаемые `0`, `[]` и пустой description сохраняют отличие от unknown. Same-clock content conflict отвергается атомарно. Accepted owner/origin/social evidence привязано к fingerprint текущих metadata и incarnation родителя; содержательное изменение делает его stale. Anomaly review требует точной сохранённой пары Roblox `visits`/`count` с целыми неотрицательными counters и scope `visits_velocity_change`/start/end; review прошлого окна не подтверждает новый sample.

## Совместимость и приёмка

Новые public поля добавлены nullable в конец существующих records; новые отсутствующие поля не сериализуются благодаря `JsonIgnoreCondition.WhenWritingNull`. Exact legacy JSON round-trip проверяет отсутствие новых `null` keys, а наблюдаемые пустые/нулевые значения не скрываются. Старые mechanic/theme/game_link, stale evidence/expectedStatus и first-persist retention сохраняются. Rules не создают owner/origin/anomaly decisions автоматически. Новые review types проходят тот же parent/evidence retention gate.

Общая Release сборка текущего среза 79/80/81/83: PASS, 0 warnings/errors. Main unit/HTTP suite: 825/825 PASS, включая 19 adapter/classification cases TASK79. Contracts suite: 33/33 PASS, включая два metadata compatibility cases. Полный PostgreSQL suite: 282/282 PASS, 0 skip, 3m36s; отдельно проверены шесть metadata/evidence cases и optional icon429/shared cooldown. Доказательства и команды — в [verification report](METADATA_CLASSIFICATION_VERIFICATION.md); fingerprints assemblies сохранены в `artifacts/verification/task79/binary-fingerprints-attempt2.json`.

Публикация exact Contracts package и rollout принадлежат основному исполнителю. Accepted-only snapshot input и analytics version принадлежат TASK80. Synthetic adapter/PG/HTTP fixtures должны доказать identity, bounds, late metadata/conflict, review и TTL; они не доказывают качество на реальных играх. Экспертная corpus приёмка остаётся открытой до representative evidence, без придуманной выборки.
