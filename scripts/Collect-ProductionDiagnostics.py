"""Run on the authorized VPS through stdin. Emits sanitized JSON only."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import time

DB = ["docker", "exec", "-i", "--user", "postgres", "roblox-trends-postgres",
      "psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-U", "postgres", "-d", "trends"]
EXPIRY = ("game_observations", "monitoring_events", "jobs", "candidate_monitor_snapshots",
          "roblox_chart_tracking_snapshots", "discovery_origins", "discovery_work_plans")
SETTINGS = {
    "Worker:Role": "collection",
    "Worker:SourceId": "roblox",
    "Worker:CatalogStatistics:Enabled": False,
    "Worker:EnableCatalogMonitoring": False,
    "Worker:CandidateMonitoring:MaximumJobsPerTick": 8,
    "Worker:CandidateMonitoring:MaximumCandidatesPerTick": 32,
    "Worker:ResearchSchedule:Search:Enabled": False,
    "Worker:ResearchSchedule:Recommendations:Enabled": False,
    "Worker:ResearchSchedule:Developer:Enabled": False,
    "Worker:ResearchSchedule:BootstrapSearch:Enabled": False,
    "Worker:ResearchSchedule:Lifecycle:Enabled": False,
    "Roblox:UniverseScan:Enabled": False,
    "Roblox:SharedBudget:Enabled": False,
    "Roblox:SharedBudget:RequestsPerMinute": 24,
    "Roblox:SharedBudget:MinimumIntervalMs": 2500,
}
QUERIES = {
    "database": """SELECT json_build_object('bytes',pg_database_size(current_database()),
        'walDirectoryBytes',(SELECT sum(size) FROM pg_ls_waldir()),
        'version',current_setting('server_version'),'started',pg_postmaster_start_time(),
        'latestMigration',(SELECT max("MigrationId") FROM "__EFMigrationsHistory"));""",
    "relations": """SELECT coalesce(json_agg(r),'[]') FROM (
        SELECT schemaname,relname,relid,pg_table_size(relid) AS table_bytes,
        pg_indexes_size(relid) AS index_bytes,pg_total_relation_size(relid) AS total_bytes,
        n_live_tup,n_dead_tup,n_tup_ins,n_tup_upd,n_tup_del,n_tup_hot_upd,last_autovacuum,last_autoanalyze
        FROM pg_stat_user_tables ORDER BY relid) r;""",
    "indexes": """SELECT coalesce(json_agg(r),'[]') FROM (
        SELECT schemaname,relname,indexrelname,indexrelid,pg_relation_size(indexrelid) AS bytes,
        idx_scan FROM pg_stat_user_indexes ORDER BY indexrelid) r;""",
    "wal": """SELECT row_to_json(w) FROM
        (SELECT wal_records,wal_fpi,wal_bytes,stats_reset FROM pg_stat_wal) w;""",
    "statsReset": """SELECT json_build_object('statsReset',stats_reset,'deadlocks',deadlocks,
        'tempBytes',temp_bytes,'transactions',xact_commit+xact_rollback)
        FROM pg_stat_database WHERE datname=current_database();""",
    "controls": """SELECT row_to_json(c) FROM (SELECT charts_discovery_enabled,charts_measurements_enabled,
        candidate_monitoring_enabled,catalog_maintenance_enabled,revision,updated_at_utc
        FROM scheduler_control WHERE id=1) c;""",
    "clock": "SELECT json_build_object('lastId',last_id) FROM monitoring_event_clock WHERE singleton_id=1;",
    "activity": """SELECT coalesce(json_agg(r),'[]') FROM (
        SELECT state,wait_event_type,wait_event,count(*) AS connections,
        count(*) FILTER(WHERE cardinality(pg_blocking_pids(pid))>0) AS blocked,
        max(EXTRACT(epoch FROM statement_timestamp()-xact_start)) AS oldest_transaction_seconds
        FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid()
        GROUP BY state,wait_event_type,wait_event) r;""",
    "advisoryLocks": """SELECT coalesce(json_agg(r),'[]') FROM (
        SELECT granted,(classid=0 AND objid=1800222026 AND objsubid=1) AS candidate_monitor,count(*) FROM pg_locks WHERE locktype='advisory'
        AND database=(SELECT oid FROM pg_database WHERE datname=current_database()) GROUP BY granted,candidate_monitor) r;""",
    "queuedNonFrontier": """SELECT coalesce(json_agg(r),'[]') FROM (
        SELECT job_type,source_id,CASE
        WHEN expires_at_utc<=statement_timestamp() THEN 'expired'
        WHEN attempt_count>=max_attempts THEN 'exhausted'
        WHEN available_at_utc>statement_timestamp() THEN 'deferred_or_future'
        ELSE 'due_by_row' END AS state,count(*) AS jobs,min(available_at_utc) AS oldest_available
        FROM jobs WHERE status='queued' AND job_type NOT IN
        ('discovery_search','discovery_recommendations','discovery_developer')
        GROUP BY job_type,source_id,state) r;""",
    "queuedFrontier": """SELECT coalesce(json_agg(r),'[]') FROM (
        SELECT j.job_type,j.source_id,CASE
        WHEN j.expires_at_utc<=statement_timestamp() THEN 'expired'
        WHEN j.attempt_count>=j.max_attempts THEN 'exhausted'
        WHEN i.work_id IS NULL OR p.plan_key IS NULL OR i.status<>'pending'
            OR i.expires_at_utc<=statement_timestamp()
            OR p.expires_at_utc<=statement_timestamp() THEN 'dormant'
        WHEN j.available_at_utc>statement_timestamp() THEN 'deferred_or_future'
        ELSE 'due_by_row_and_plan_ttl' END AS state,count(*) AS jobs
        FROM jobs j LEFT JOIN discovery_work_items i ON i.work_id=j.job_id
        LEFT JOIN discovery_work_plans p ON p.plan_key=i.plan_key
        WHERE j.status='queued' AND j.job_type IN
        ('discovery_search','discovery_recommendations','discovery_developer')
        GROUP BY j.job_type,j.source_id,state) r;""",
    "recentOrigins": """SELECT json_build_object('sampleLimit',5000,'origins',coalesce(json_agg(r),'[]'))
        FROM (SELECT source_id,count(*) AS origins,count(DISTINCT universe_id) AS unique_ids
        FROM (SELECT source_id,universe_id FROM discovery_origins
        WHERE fetched_at_utc>statement_timestamp()-interval '30 minutes'
        ORDER BY fetched_at_utc DESC,universe_id DESC LIMIT 5000) o GROUP BY source_id) r;""",
    "recentExpiryCandidates": """SELECT json_build_object('sampleLimit',5000,
        'candidates',count(DISTINCT e.universe_id),
        'withoutOtherLiveOriginNow',count(DISTINCT e.universe_id) FILTER(WHERE NOT EXISTS
        (SELECT 1 FROM discovery_origins o WHERE o.universe_id=e.universe_id
        AND o.expires_at_utc>statement_timestamp())))
        FROM (SELECT universe_id FROM discovery_origins WHERE expires_at_utc
        BETWEEN statement_timestamp()-interval '30 minutes' AND statement_timestamp()
        ORDER BY expires_at_utc DESC LIMIT 5000) e;""",

    "recentEvents": """SELECT json_build_object('sampleLimit',10000,'events',coalesce(json_agg(t),'[]')) FROM (
        SELECT kind,source_id,count(*),min(event_id) AS first_id,max(event_id) AS last_id
        FROM (SELECT kind,source_id,event_id FROM monitoring_events ORDER BY event_id DESC LIMIT 10000) e
        GROUP BY kind,source_id) t;""",
    "candidateSample": """SELECT json_build_object('universeLimit',64,'rows',
        coalesce(json_agg(s),'[]')) FROM (
        SELECT g.universe_id,s.mode,s.reason,s.qualification_status,s.persisted_at_utc,s.next_due_at_utc
        FROM (SELECT universe_id FROM games ORDER BY universe_id LIMIT 64) g
        LEFT JOIN LATERAL (SELECT mode,reason,qualification_status,persisted_at_utc,next_due_at_utc
        FROM candidate_monitor_snapshots WHERE universe_id=g.universe_id AND expires_at_utc>statement_timestamp()
        ORDER BY persisted_at_utc DESC,id DESC LIMIT 2) s ON true) s;""",
}


def run(args, timeout=12, data=None):
    try:
        proc = subprocess.run(args, input=data, capture_output=True, timeout=timeout)
    except (OSError, subprocess.TimeoutExpired) as exc:
        return None, type(exc).__name__
    if proc.returncode:
        reason = "statement_timeout" if b"statement timeout" in proc.stderr else "command_failed"
        return None, reason
    return proc.stdout.decode("utf-8", errors="replace").strip(), None


def sql(statement):
    transaction = ("BEGIN READ ONLY; SET LOCAL statement_timeout='2s'; "
                   "SET LOCAL lock_timeout='500ms'; SET LOCAL jit=off; "
                   "SET LOCAL max_parallel_workers_per_gather=0; "
                   + statement + " ROLLBACK;")
    raw, error = run(DB, timeout=6, data=transaction.encode())
    if error or not raw:
        return {"error": error or "empty_result"}
    try:
        return {"result": json.loads(raw)}
    except ValueError:
        return {"error": "invalid_json"}


def allowed(key, value):
    if key.endswith(":Role"):
        return value if value in ("collection", "analysis", "export", "scheduler", "cleanup",
                                  "discovery_once", "lifecycle_once", "alerts_once", "supervisor") else None
    if key.endswith(":SourceId"):
        return value if value in ("roblox", "youtube", "tiktok", "google_trends", "wordstat") else None
    if key.endswith(":Enabled") or key.endswith(":EnableCatalogMonitoring"):
        if isinstance(value, bool):
            return value
        return {"true": True, "false": False}.get(str(value).lower())
    return int(value) if re.fullmatch(r"[0-9]{1,6}", str(value)) else None


def flatten(document, prefix=""):
    for key, value in document.items():
        name = f"{prefix}:{key}" if prefix else key
        if isinstance(value, dict):
            yield from flatten(value, name)
        else:
            yield name.lower(), value


def worker_config(pid, cwd):
    try:
        env = dict(item.split("=", 1) for item in Path(f"/proc/{pid}/environ")
                   .read_bytes().decode(errors="replace").split("\0") if "=" in item)
        args = Path(f"/proc/{pid}/cmdline").read_bytes().decode(errors="replace").split("\0")
        environment = env.get("DOTNET_ENVIRONMENT", "Production")
        if not re.fullmatch(r"[A-Za-z0-9_-]{1,32}", environment):
            return {"error": "unrecognized_environment"}
        root = cwd
        for index, arg in enumerate(args[:-1]):
            if arg.lower() == "--contentroot":
                root = Path(args[index + 1])
            elif arg.lower().startswith("--contentroot="):
                root = Path(arg.split("=", 1)[1])
        values = {k.lower(): (v, "current_checkout_default") for k, v in SETTINGS.items()}
        for name in ("appsettings.json", f"appsettings.{environment}.json"):
            path = root / name
            if path.exists():
                for key, value in flatten(json.loads(path.read_text(encoding="utf-8-sig"))):
                    values[key] = (value, name)
        for key, value in env.items():
            values[key.lower().replace("__", ":")] = (value, "process_environment")
        for index, arg in enumerate(args[1:-1], 1):
            if arg.startswith("--"):
                key, sep, value = arg[2:].partition("=")
                values[key.lower()] = (value if sep else args[index + 1], "process_arguments")
        return {key: {"value": allowed(key, values[key.lower()][0]), "source": values[key.lower()][1]}
                for key in SETTINGS}
    except (OSError, ValueError, AttributeError):
        return {"error": "config_unavailable"}


def cgroup(path):
    if not path or not path.startswith("/") or ".." in Path(path).parts:
        return {}
    root = Path("/sys/fs/cgroup") / path.lstrip("/")
    result = {}
    for name in ("cpu.stat", "cpu.max", "memory.current", "memory.max", "memory.events", "io.stat"):
        try:
            result[name] = (root / name).read_text().strip()
        except OSError:
            pass
    return result


def workers():
    raw, error = run(["systemctl", "list-units", "roblox-trends*.service", "--all",
                      "--plain", "--no-legend", "--no-pager"])
    if error:
        return {"error": error}
    results = {}
    for unit in (line.split()[0] for line in raw.splitlines() if line.strip()):
        if not re.fullmatch(r"roblox-trends(?:-api|-worker@[A-Za-z0-9_.-]+)\.service", unit):
            continue
        props = ("MainPID", "ActiveState", "SubState", "NRestarts", "Result",
                 "ControlGroup", "WorkingDirectory", "ExecMainStartTimestamp")
        output, error = run(["systemctl", "show", unit, *[f"--property={p}" for p in props]])
        if error:
            results[unit] = {"error": error}
            continue
        values = dict(line.split("=", 1) for line in output.splitlines() if "=" in line)
        values["cgroup"] = cgroup(values.get("ControlGroup"))
        pid = values.get("MainPID", "0")
        if pid.isdigit() and int(pid) > 0 and "-worker@" in unit:
            values["settings"] = worker_config(pid, Path(values.get("WorkingDirectory") or "/"))
        if pid.isdigit() and int(pid) > 0:
            try:
                exe = Path(f"/proc/{pid}/exe").readlink()
                values["processExecutable"] = str(exe)
                values["processExecutableSha256"] = sha256(Path(f"/proc/{pid}/exe"))
            except OSError:
                values["processExecutable"] = None
        results[unit] = values
    return results


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def release():
    current = Path("/opt/roblox-trends/current")
    out = {"target": str(current.resolve())}
    for path in ("api/RobloxTrendsWebApi.dll", "api/Roblox.Trends.Infrastructure.Persistence.dll",
                 "worker/Roblox.Trends.Worker.dll", "worker/Roblox.Trends.Application.dll",
                 "worker/Roblox.Trends.Infrastructure.Persistence.dll"):
        try:
            out[path] = sha256(current / path)
        except OSError:
            out[path] = None
    return out


def journal_metrics(minutes):
    # Limit matched records and export only fixed categories and numeric fields.
    filters = {
        "candidate": r"Candidate monitoring: due (\d+), scheduled (\d+), deferred (\d+), Charts-owned (\d+), lock (True|False)",
        "cleanup": r"Retention cleanup removed (\d+) rows; backlog may remain (True|False)",
        "paused": r"Scheduler plan creation paused",
        "charts": r"Charts scheduler:",
        "scheduler_error": r"Worker role scheduler encountered an execution error",
        "timeout": r"(?i)exception while reading from stream|timeout during reading attempt|statement timeout",
    }
    out = {}
    for unit in ("roblox-trends-worker@scheduler.service", "roblox-trends-worker@cleanup.service"):
        result = {}
        for name, pattern in filters.items():
            raw, error = run(["journalctl", "--no-pager", "-o", "cat", "-u", unit,
                              "--since", f"{minutes} minutes ago", "--grep", pattern, "-n", "200"])
            if error:
                result[name] = {"error": error}
                continue
            matches = list(re.finditer(pattern, raw))
            result[name] = {"matches": len(matches), "limit": 200,
                            "lastValues": list(matches[-1].groups()) if matches else []}
            if name == "cleanup":
                result[name]["loggedRowsRemoved"] = sum(int(match[1]) for match in matches)
        out[unit] = result
    return out


def postgres_container():
    raw, error = run(["docker", "inspect", "--format",
                      "{{.State.Pid}} {{.State.OOMKilled}} {{.RestartCount}} {{.HostConfig.NanoCpus}} {{.HostConfig.Memory}}",
                      "roblox-trends-postgres"])
    if error or not re.fullmatch(r"[0-9]+ (true|false) [0-9]+ [0-9]+ [0-9]+", raw):
        return {"error": error or "unexpected_inspect_output"}
    pid, oom, restarts, cpus, memory = raw.split()
    out = {"pid": int(pid), "oomKilled": oom == "true", "restartCount": int(restarts),
           "nanoCpus": int(cpus), "memoryLimitBytes": int(memory)}
    try:
        lines = Path(f"/proc/{pid}/cgroup").read_text().splitlines()
        path = next((line[3:] for line in lines if line.startswith("0::")), None)
        out["cgroup"] = cgroup(path)
    except OSError:
        out["cgroup"] = {}
    return out


def snapshot(minutes):
    out = {"startedAtUtc": datetime.now(timezone.utc).isoformat()}
    commands = {"disk": ["df", "-Pk"], "inodes": ["df", "-Pi"], "memory": ["free", "-k"],
                "vmstat": ["vmstat", "1", "3"], "iostat": ["iostat", "-xz", "1", "3"]}
    out["host"] = {name: {"output": result, "error": error}
                   for name, args in commands.items() for result, error in [run(args)]}
    out["host"]["slice"] = cgroup("/roblox-trends.slice")
    out["workers"] = workers()
    out["postgresContainer"] = postgres_container()
    out["release"] = release()
    out["database"] = {name: sql(query) for name, query in QUERIES.items()}
    out["oldestExpired"] = {name: sql(
        "SELECT json_build_object('oldestExpiredAtUtc',(SELECT expires_at_utc FROM " + name +
        " WHERE expires_at_utc<=statement_timestamp() ORDER BY expires_at_utc LIMIT 1));")
        for name in EXPIRY}
    out["journal"] = journal_metrics(minutes)
    out["finishedAtUtc"] = datetime.now(timezone.utc).isoformat()
    return out


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--interval-seconds", type=int, default=600)
    parser.add_argument("--journal-minutes", type=int, default=15)
    args = parser.parse_args()
    if not 300 <= args.interval_seconds <= 3600 or not 5 <= args.journal_minutes <= 60:
        parser.error("interval must be 300..3600 seconds and journal window 5..60 minutes")
    if not Path("/proc").is_dir() or not all(shutil.which(x) for x in ("docker", "systemctl")):
        parser.error("the VPS Linux runtime and deployment tools are required")
    before = snapshot(args.journal_minutes)
    time.sleep(args.interval_seconds)
    after = snapshot(args.journal_minutes)
    print(json.dumps({"schemaVersion": 1, "readOnly": True, "intervalSeconds": args.interval_seconds,
                      "snapshots": [before, after]}, indent=2, allow_nan=False))


if __name__ == "__main__":
    main()
