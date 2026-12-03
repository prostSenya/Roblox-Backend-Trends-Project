#!/usr/bin/env python3
"""Summarize an existing C# research export and its read-only capture evidence.

This script computes sampling intervals/counts only. CCU means, coverage gates and
growth are read from the C# CSV; temporal106 calculations are never reimplemented.
"""
import argparse
import csv
from collections import Counter
from datetime import datetime, timedelta, timezone
from decimal import Decimal
import gzip
import hashlib
import json
from pathlib import Path
import tempfile


def utc(value):
    if value is None:
        return None
    parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
    if parsed.tzinfo is None or parsed.utcoffset() != timedelta(0):
        raise ValueError("UTC timestamp required")
    return parsed.astimezone(timezone.utc)


def seconds(delta):
    return Decimal(delta.days * 86400 + delta.seconds) + Decimal(delta.microseconds) / 1000000


def distribution(values):
    ordered = sorted(value for value in values if value is not None)
    if not ordered:
        return {"count": 0, "median": None, "p95NearestRank": None, "max": None}
    count = len(ordered)
    return {"count": count, "median": (ordered[(count - 1) // 2] + ordered[count // 2]) / 2,
            "p95NearestRank": ordered[(95 * count + 99) // 100 - 1], "max": ordered[-1]}


def metric_summary(observations, metric, asof, last_metadata):
    rows = [row for row in observations if row["MetricKey"] == metric]
    times = sorted({utc(row["ObservedAtUtc"]) for row in rows
                    if asof - timedelta(days=14) <= utc(row["ObservedAtUtc"]) <= asof})
    intervals = [seconds(new - old) for old, new in zip(times, times[1:])]
    latest = utc(last_metadata) if last_metadata else (times[-1] if times else None)
    if latest and latest > asof:
        raise ValueError("Future latest observation in source")
    counts = {str(days): sum(asof - timedelta(days=days) <= utc(row["ObservedAtUtc"]) <= asof
                             for row in rows) for days in (1, 3, 7, 14)}
    return {"rawRowsByDays": counts, "uniqueTimestamps14d": len(times),
            "firstObservedWithin14dUtc": times[0].isoformat() if times else None,
            "latestRetainedObservedUtc": latest.isoformat() if latest else None,
            "ageSecondsAtAsOf": seconds(asof - latest) if latest else None,
            "intervalSeconds14d": distribution(intervals)}


def evidence_file(directory, name):
    path = directory / name
    if not path.exists():
        return {"available": False, "file": name, "reason": "not_captured"}
    document = json.loads(path.read_text(encoding="utf-8-sig"), parse_float=Decimal)
    return {"available": True, "file": name, "checkedAtUtc": document.get("checkedAtUtc", document.get("observedAtUtc")),
            "data": document}


def successful_check(evidence, name):
    if not evidence.get("available"):
        return None
    check = evidence["data"].get("checks", {}).get(name)
    return check.get("result") if check and check.get("exitCode") == 0 else None


def json_default(value):
    if isinstance(value, Decimal):
        return str(value)  # Exact decimal diagnostic values; never binary float.
    raise TypeError(type(value).__name__)


def atomic_text(path, content):
    with tempfile.NamedTemporaryFile("w", encoding="utf-8", newline="\n", dir=path.parent,
                                     prefix="." + path.name, suffix=".tmp", delete=False) as output:
        temporary = Path(output.name)
        output.write(content)
    try:
        temporary.replace(path)
    finally:
        temporary.unlink(missing_ok=True)


def build(snapshot, export_dir, evidence_dir):
    catalog = export_dir / "games-analytics.csv"
    raw = export_dir / "cleaning-christmas-history.csv"
    metadata_path = export_dir / "metadata.json"
    metadata = json.loads(metadata_path.read_text(encoding="utf-8-sig"), parse_float=Decimal)
    rows = {}
    with catalog.open(encoding="utf-8-sig", newline="") as source:
        reader = csv.DictReader(source)
        required = {"UniverseId", "AsOfUtc", "Status24h", "Status3d", "Status7d", "Status14d",
                    "Coverage14d", "Reason14d", "QualificationReason", "CurrentStatus"}
        if not required.issubset(reader.fieldnames or []):
            raise ValueError("C# CSV missing required temporal106 columns; regenerate it, do not fabricate coverage")
        for row in reader:
            identifier = int(row["UniverseId"])
            if identifier in rows:
                raise ValueError("Duplicate UniverseId in full catalog CSV")
            rows[identifier] = row
    opener = gzip.open if snapshot.suffix.lower() == ".gz" else open
    per_game = []
    modes, qualification, qualification_reasons, census = Counter(), Counter(), Counter(), Counter()
    metadata_missing = Counter()
    observation_total = 0
    accepted_label_rows = 0
    observed_ids = set()
    with opener(snapshot, "rt", encoding="utf-8-sig") as source:
        manifest = json.loads(next(source), parse_float=Decimal)
        asof = utc(manifest["AsOfUtc"])
        for line in source:
            game = json.loads(line, parse_float=Decimal)
            identifier = int(game["UniverseId"])
            if identifier in observed_ids or identifier not in rows:
                raise ValueError("Snapshot and exported census disagree")
            observed_ids.add(identifier)
            if utc(rows[identifier]["AsOfUtc"]) != asof:
                raise ValueError("CSV rows do not share snapshot as-of")
            observations = game["Observations"]
            observation_total += len(observations)
            modes[game.get("Mode") or "missing_snapshot_mode"] += 1
            qualification[game.get("Qualification") or "unknown"] += 1
            qualification_reasons[game.get("QualificationReason") or "unknown"] += 1
            census.update(set(game.get("CensusSources") or []))
            for field in ("Name", "Description", "Genre", "CreatorId", "CreatorType", "DeveloperName",
                          "CreatedAtUtc", "UpdatedAtUtc", "MetadataObservedAtUtc"):
                if game.get(field) in (None, ""):
                    metadata_missing[field] += 1
            accepted_label_rows += len(game.get("AcceptedLabels") or [])
            snapshot_time = utc(game.get("QualificationSnapshotUtc"))
            per_game.append({"universeId": identifier, "name": game.get("Name"),
                             "storedMode": game.get("Mode"), "qualification": game.get("Qualification"),
                             "qualificationReason": game.get("QualificationReason"),
                             "qualificationSnapshotUtc": game.get("QualificationSnapshotUtc"),
                             "qualificationAgeSecondsAtAsOf": seconds(asof - snapshot_time) if snapshot_time else None,
                             "ccu": metric_summary(observations, "ccu", asof, game.get("LastCcuObservedAtUtc")),
                             "visits": metric_summary(observations, "visits", asof, game.get("LastVisitsObservedAtUtc"))})
    if observed_ids != set(rows) or len(per_game) != manifest["Games"] or observation_total != manifest["Observations"]:
        raise ValueError("Incomplete snapshot/export: manifest counts must agree exactly")
    windows = {}
    for days, suffix in ((1, "24h"), (3, "3d"), (7, "7d"), (14, "14d")):
        statuses = Counter(row["Status" + suffix] or "unknown" for row in rows.values())
        reasons = Counter(row.get("Reason" + suffix) or "none" for row in rows.values())
        windows[str(days)] = {"eligibleGames": statuses.get("complete", 0), "statusCounts": statuses,
                             "reasonCounts": reasons, "source": "C# TemporalCcuCalculator CSV quality gate; not recomputed in Python"}
    cadence = {}
    for metric in ("ccu", "visits"):
        cadence[metric] = {"scope": "distributions across games of per-game deduplicated14d interval statistics; not pooled intervals",
                          "gameMedianIntervalSeconds": distribution(item[metric]["intervalSeconds14d"]["median"] for item in per_game),
                          "gameP95IntervalSeconds": distribution(item[metric]["intervalSeconds14d"]["p95NearestRank"] for item in per_game),
                          "gameMaximumIntervalSeconds": distribution(item[metric]["intervalSeconds14d"]["max"] for item in per_game),
                          "ageSecondsAtAsOf": distribution(item[metric]["ageSecondsAtAsOf"] for item in per_game),
                          "gamesWithRowsByDays": {str(days): sum(item[metric]["rawRowsByDays"][str(days)] > 0 for item in per_game)
                                                  for days in (1, 3, 7, 14)},
                          "rawRowsByDays": {str(days): sum(item[metric]["rawRowsByDays"][str(days)] for item in per_game)
                                            for days in (1, 3, 7, 14)}}
    themes, provenance = Counter(), Counter()
    theme_ids = set()
    thematic_rows = 0
    with raw.open(encoding="utf-8-sig", newline="") as source:
        reader = csv.DictReader(source)
        if not {"UniverseId", "GameName", "ObservedAtUtc", "MatchedThemes", "SelectionProvenance"}.issubset(reader.fieldnames or []):
            raise ValueError("Thematic raw CSV does not contain required evidence columns")
        for row in reader:
            identifier = int(row["UniverseId"])
            at = utc(row["ObservedAtUtc"])
            if identifier not in rows or not asof - timedelta(days=14) <= at <= asof:
                raise ValueError("Thematic raw row outside census or14d bounds")
            thematic_rows += 1
            theme_ids.add(identifier)
            themes.update(filter(None, row["MatchedThemes"].split(";")))
            provenance.update({value.split(":", 1)[0] for value in row["SelectionProvenance"].split(";") if value})
    if thematic_rows != metadata["ThematicRows"]:
        raise ValueError("Thematic raw count differs from C# manifest")
    evidence = {name: evidence_file(evidence_dir, name) for name in
                ("preflight-database.json", "preflight-host.json", "live-queues.json", "live-recent-failures.json",
                 "postflight-database.json", "postflight-host.json", "postflight.json")}
    database = successful_check(evidence["preflight-database.json"], "systemEstimates")
    queues = successful_check(evidence["live-queues.json"], "queueStates")
    failures = successful_check(evidence["live-recent-failures.json"], "recentFailures")
    classifications = successful_check(evidence["live-queues.json"], "classifications")
    summary = {"version": "analytics-acceptance-report-v1", "commonAsOfUtc": manifest["AsOfUtc"],
               "visibilityUtc": manifest["VisibilityUtc"], "fullTrackedGames": len(rows),
               "gamesWithDiscoveryOrigins": census.get("discovery_origin", 0), "censusSourceCounts": census,
               "observationsIncludingCarry": observation_total, "modeScope": "stored snapshot modes; stale modes are not proof of current scheduling state",
               "storedModeCounts": modes, "qualificationCounts": qualification, "qualificationReasonCounts": qualification_reasons,
               "currentCcuStatusCounts": Counter(row["CurrentStatus"] for row in rows.values()),
               "eligibleCcuCoverageByDays": windows, "samplingCadence": cadence,
               "missingMetadataCounts": {field: metadata_missing[field] for field in ("Name", "Description", "Genre", "CreatorId", "CreatorType", "DeveloperName", "CreatedAtUtc", "UpdatedAtUtc", "MetadataObservedAtUtc")},
               "acceptedCurrentLabelRelationsInSnapshot": accepted_label_rows,
               "themes": {"selectedGamesByCSharpManifest": metadata["ThematicGames"], "gamesWithRawRows": len(theme_ids),
                          "rawRows": thematic_rows, "rawRowsByTheme": themes, "rawRowsBySelectionProvenance": provenance,
                          "scope": "heuristic selection is not accepted classification or proof of a trend"},
               "databaseSystemEstimates": database, "queueCheck": queues, "recentFailureCheck": failures,
               "classificationCheck": classifications, "cleanupSuccess": None, "longitudinalGrowthRate": None,
               "unknowns": ["application cleanup success not inferred from autovacuum", "table growth rate requires multiple comparable captures",
                            "queue completed/deferred history not fully measured by queued/running/failed check", "failure root cause not established from error_code alone"],
               "evidence": evidence, "perGame": per_game}
    lines = ["# Промежуточная приёмка аналитики TASK105–106", "",
             f"Общий source AsOfUtc: `{manifest['AsOfUtc']}`. VisibilityUtc: `{manifest['VisibilityUtc']}`.",
             "Времена эксплуатационных проверок приведены отдельно; они не являются частью того же source snapshot.", "",
             f"Полный retained tracked corpus: **{len(rows)} игр**; с discovery origins: **{census.get('discovery_origin', 0)}**. "
             f"Comparable observations вместе с carry: **{observation_total}**. CCU-порог не применялся.", "",
             "## Покрытие по C# temporal quality gates", "", "| Окно | Достаточное покрытие | Всего игр |", "|---|---:|---:|"]
    lines += [f"| {days}d | {windows[str(days)]['eligibleGames']} | {len(rows)} |" for days in (1, 3, 7, 14)]
    lines += ["", "Mean/coverage/growth в Python не пересчитывались. Пригодность взята из Status соответствующего окна CSV.", "",
              "## Состояние снимков", "", f"Stored modes: `{dict(modes)}`. Эти значения могут быть stale.",
              f"Qualification: `{dict(qualification)}`. Gate reasons: `{dict(qualification_reasons)}`.", "",
              "## Частота и возраст наблюдений", "",
              "Внутри каждой игры timestamps дедуплицированы; медиана усредняет два средних интервала, p95 — nearest-rank. "
              "Следующая таблица агрегирует **статистики игр**, не общий пул интервалов.", "",
              "| Метрика | Медиана медиан интервалов, s | p95 медиан, s | Максимальный внутренний интервал, s | Медиана возраста, s |",
              "|---|---:|---:|---:|---:|"]
    def show(value):
        return "неизвестно" if value is None else str(value)
    for metric in ("ccu", "visits"):
        info = cadence[metric]
        lines.append(f"| {metric} | {show(info['gameMedianIntervalSeconds']['median'])} | {show(info['gameMedianIntervalSeconds']['p95NearestRank'])} | "
                     f"{show(info['gameMaximumIntervalSeconds']['max'])} | {show(info['ageSecondsAtAsOf']['median'])} |")
    lines += ["", "## Количество наблюдений", "", "| Окно | CCU | Visits | Игр с CCU | Игр с Visits |", "|---|---:|---:|---:|---:|"]
    for days in ("1", "3", "7", "14"):
        ccu, visits = cadence["ccu"], cadence["visits"]
        lines.append(f"| {days}d | {ccu['rawRowsByDays'][days]} | {visits['rawRowsByDays'][days]} | "
                     f"{ccu['gamesWithRowsByDays'][days]} | {visits['gamesWithRowsByDays'][days]} |")
    if database is not None:
        lines += ["", "## Размеры основных таблиц PostgreSQL", "",
                  "| Таблица | Данные, байт | Индексы, байт | Оценка строк |", "|---|---:|---:|---:|"]
        for table in database.get("tables", []):
            lines.append(f"| {table['relname']} | {table['table_bytes']} | {table['index_bytes']} | {table['n_live_tup']} |")
    lines += ["", f"Missing metadata: `{summary['missingMetadataCounts']}`.",
              f"Accepted/current label relations в source snapshot: **{accepted_label_rows}**. "
              f"Тематически выбрано **{metadata['ThematicGames']}** игр; raw rows **{thematic_rows}**. "
              "Keyword heuristic не является accepted classification.", "", "## Эксплуатационные проверки", ""]
    for name, result in (("Database estimates", database), ("Queues", queues), ("Recent failures", failures), ("Classifications", classifications)):
        if result is None:
            lines.append(f"- {name}: неизвестно — отсутствует успешная проверка.")
        elif name == "Database estimates":
            lines.append(f"- {name}: PostgreSQL {result.get('serverVersion', 'неизвестно')}; database bytes={result.get('databaseBytes', 'неизвестно')}. "
                         "n_live_tup — системная оценка, не точный retained count. Подробности в diagnostic-summary.json.")
        else:
            lines.append(f"- {name}: checkedAtUtc={result.get('checkedAtUtc', 'неизвестно')}; `" + json.dumps(result, ensure_ascii=False, default=json_default) + "`.")
    lines += ["", "## Подтверждённое и открытое", "",
              "Подтверждены фактические rows/counts/UTC/cadence/quality reasons в завершённой копии и состояния jobs в отдельные времена проверок. "
              "Причины stale/missing/version mismatch отделены от отсутствующей истории. Error code сам по себе не устанавливает причину сбоя Roblox response.",
              "Успешный application cleanup, скорость роста таблиц, полная история deferred/completed jobs и калибровка draft thresholds остаются неизвестными. "
              "Нулевые classifications означают подтверждённый ноль только при успешном classifications check; отсутствующая проверка не заменяется нулём.", "",
              "До TASK107 не переходить: это промежуточная исследовательская приёмка. Production deploy/API quotas/retention/exclusions этим отчётом не изменяются.", ""]
    atomic_text(export_dir / "diagnostic-summary.json", json.dumps(summary, ensure_ascii=False, indent=2, default=json_default) + "\n")
    atomic_text(export_dir / "analytics-diagnostics.md", "\n".join(lines))
    return summary


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--snapshot", required=True, type=Path)
    parser.add_argument("--export-dir", required=True, type=Path)
    parser.add_argument("--evidence-dir", required=True, type=Path)
    args = parser.parse_args()
    result = build(args.snapshot, args.export_dir, args.evidence_dir)
    print(json.dumps({"games": result["fullTrackedGames"], "observations": result["observationsIncludingCarry"],
                      "coverageEligible": {key: value["eligibleGames"] for key, value in result["eligibleCcuCoverageByDays"].items()}}))


if __name__ == "__main__":
    main()
