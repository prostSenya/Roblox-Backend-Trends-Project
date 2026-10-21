"""Controlled Windows-PG/Linux-worker process acceptance; never uses user configuration."""
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import time
import traceback
import uuid

WORKSPACE = Path(__file__).resolve().parents[2]
WORKER = WORKSPACE / 'artifacts/linux-x64-runtime13/worker/Roblox.Trends.Worker'
context = json.loads(sys.stdin.readline())
run_id = context['runId']
assert len(run_id) == 32 and all(c in '0123456789abcdef' for c in run_id)
assert context['role'] == context['database'] == 'linux87_' + run_id[:12]
assert 49152 <= context['port'] <= 65535 and context['port'] not in [1234, 5167, 55879, 55989]


def linux_path(windows):
    drive, rest = windows.replace('\\', '/').split(':', 1)
    return Path('/mnt') / drive.lower() / rest.lstrip('/')


root = linux_path(context['root'])
assert root.resolve() == WORKSPACE / 'artifacts/verification/task87/worker-native' / run_id
assert (root / '.linux87-owner').read_text().strip() == run_id
psql = linux_path(context['pgBin']) / 'psql.exe'
base = [str(psql), '-X', '-w', '-qAt', '-v', 'ON_ERROR_STOP=1', '-h', '127.0.0.1',
        '-p', str(context['port']), '-U', context['role'], '-d', context['database']]
fixture = Path(tempfile.mkdtemp(prefix='roblox-linux87-worker-')).resolve()
marker = fixture / '.owner'
marker.write_text(run_id)
os.chmod(marker, 0o600)
processes = []
handles = []
blocker = None
blocker_backend = None
result = {'runId': run_id, 'scope': 'owned synthetic PG18/schema23 + exact native Linux worker13; no VPS deployment',
          'providerJobs': 0, 'userDatabaseTouched': False, 'systemdServicesStarted': 0, 'generations': [], 'cases': []}


def stage(message):
    print(dt.datetime.now(dt.timezone.utc).isoformat() + ' ' + message, flush=True)


def sql(statement, timeout=8):
    completed = subprocess.run(base, input=statement, capture_output=True, text=True, timeout=timeout)
    if completed.returncode:
        raise RuntimeError('Owned SQL failed: ' + completed.stderr.replace(context['password'], '[REDACTED]'))
    return completed.stdout.strip()


def query(statement):
    return json.loads(sql(statement))


def check(value, reason):
    if not value:
        raise AssertionError(reason)


def until(probe, predicate, seconds, label):
    deadline = time.monotonic() + seconds
    last_stage = time.monotonic()
    while True:
        value = probe()
        if predicate(value):
            return value
        check(time.monotonic() < deadline, 'Timed out: ' + label)
        if time.monotonic() - last_stage > 25:
            stage('Waiting on actual owned process/lease: ' + label)
            last_stage = time.monotonic()
        time.sleep(0.3 if seconds <= 30 else 2)


def identity(process):
    check(process.poll() is None, 'Owned Linux process already exited.')
    entry = Path('/proc') / str(process.pid)
    check((entry / 'exe').resolve() == WORKER.resolve(), 'PID executable identity mismatch.')
    return (entry / 'stat').read_text().split(') ', 1)[1].split()[19]


def start_worker(label):
    incarnation = str(uuid.uuid4())
    stdout = (root / (label + '.stdout.log')).open('w')
    stderr = (root / (label + '.stderr.log')).open('w')
    handles.extend([stdout, stderr])
    environment = {'PATH': '/usr/bin:/bin', 'HOME': str(fixture), 'DOTNET_ENVIRONMENT': 'Production',
                   'DOTNET_CLI_TELEMETRY_OPTOUT': '1', 'Worker__InstanceId': incarnation}
    process = subprocess.Popen([str(WORKER), '--contentRoot', str(fixture)], cwd=fixture,
                               env=environment, stdin=subprocess.DEVNULL, stdout=stdout, stderr=stderr, start_new_session=True)
    started = until(lambda: Path('/proc') / str(process.pid) / 'exe', lambda p: p.exists(), 5, 'native worker exec')
    start_time = identity(process)
    entry = {'label': label, 'pid': process.pid, 'startTimeTicks': start_time, 'instanceId': incarnation,
             'apphostSha256': hashlib.sha256(WORKER.read_bytes()).hexdigest()}
    processes.append((process, entry))
    result['generations'].append(entry)
    stage('Started native Linux ' + label + ' PID ' + str(process.pid))
    return process, entry


def stop_worker(process, entry, requested_signal, expected_exit):
    check(identity(process) == entry['startTimeTicks'], 'PID starttime identity mismatch before signal.')
    entry['signal'] = signal.Signals(requested_signal).name
    entry['signalUtc'] = dt.datetime.now(dt.timezone.utc).isoformat()
    os.kill(process.pid, requested_signal)
    exit_code = process.wait(timeout=20)
    entry['exitCode'] = exit_code
    entry['terminalVerified'] = process.poll() is not None and not (Path('/proc') / str(process.pid)).exists()
    check(entry['terminalVerified'] and exit_code == expected_exit, 'Actual signal/terminal outcome differed from the oracle.')
    stage('Verified ' + entry['signal'] + ' terminal exit ' + str(exit_code))


def heartbeat(entry):
    return query("SELECT COALESCE((SELECT row_to_json(h) FROM monitoring_worker_heartbeats h WHERE instance_id='" + entry['instanceId'] + "'), 'null'::json)")


def job(job_id):
    return query("SELECT row_to_json(j) FROM jobs j WHERE job_id='" + job_id + "'")


def enqueue(job_id):
    payload = json.dumps({'periodPreset': '7d', 'sourceIds': ['roblox'], 'regions': [], 'languages': [],
                          'filters': {'universeIds': [870000001, 870000002], 'mechanic': None, 'theme': None}, 'priority': 'normal'})
    sql("INSERT INTO jobs(job_id,job_type,status,payload_json,priority,attempt_count,max_attempts,available_at_utc,persisted_at_utc,expires_at_utc) VALUES ('"
        + job_id + "','analysis','queued','" + payload + "',0,0,3,clock_timestamp(),clock_timestamp(),clock_timestamp()+interval '1 day');")


def assert_snapshot(job_id, attempts):
    observed = job(job_id)
    check(observed['status'] == 'completed' and observed['attempt_count'] == attempts and observed['result_id'] == job_id,
          'Durable job outcome/attempt/result identity mismatch.')
    evidence = query("SELECT json_build_object('snapshots',count(*),'rows',(SELECT count(*) FROM snapshot_rows WHERE snapshot_id='" + job_id
                     + "'),'version',min(algorithm_version),'json',min(games_json::text)::json,'inputs',min(inputs_json::text)::json) FROM analysis_snapshots WHERE snapshot_id='" + job_id + "'")
    check(evidence['snapshots'] == 1 and evidence['rows'] == 2 and evidence['version'] == 'v7-product-pilot', 'Snapshot duplicated, incomplete or wrong policy.')
    games = evidence['json']['Games']
    check(sorted(g['UniverseId'] for g in games) == [870000001, 870000002], 'Snapshot included non-fixture game identities.')
    check(all(g['Name'].startswith('[LINUX87 FIXTURE]') for g in games), 'Snapshot included unlabelled product data.')
    check(evidence['inputs']['input']['request']['sourceIds'] == ['roblox'], 'Captured input changed the provider scope.')
    return {'job': observed, 'snapshotCount': 1, 'snapshotRowCount': 2, 'snapshotSha256': hashlib.sha256(json.dumps(evidence['json'], sort_keys=True).encode()).hexdigest()}


error = None
try:
    with socket.create_connection((context['gateway'], context['port']), timeout=4):
        pass
    actual = query("SELECT json_build_object('database',current_database(),'role',current_user,'data',current_setting('data_directory'),'schema',(SELECT count(*) FROM \"__EFMigrationsHistory\"),'version',current_setting('server_version'))")
    check(actual['database'] == context['database'] and actual['role'] == context['role'] and actual['schema'] == 23
          and actual['data'].replace('\\', '/').lower() == context['data'].replace('\\', '/').lower(), 'Owned PG identity/schema guard rejected.')
    result['databaseIdentity'] = actual
    route = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    route.connect((context['gateway'], context['port']))
    result['actualGuestAddress'] = route.getsockname()[0]
    route.close()
    check(result['actualGuestAddress'] == context['guest'], 'WSL guest address changed after the recorded hba setup.')
    if context.get('connectProbeOnly'):
        probe = WORKSPACE / 'artifacts/verification/task87/linux-connection-probe/output/Probe'
        stage('Starting isolated native Npgsql protocol diagnostics, not Worker acceptance.')
        completed = subprocess.run([str(probe)], input=json.dumps(context), capture_output=True, text=True, timeout=35,
            env={'PATH':'/usr/bin:/bin','HOME':str(fixture),'DOTNET_ENVIRONMENT':'Production'})
        (root / 'npgsql-probe.stdout.log').write_text(completed.stdout.replace(context['password'],'[REDACTED]'))
        (root / 'npgsql-probe.stderr.log').write_text(completed.stderr.replace(context['password'],'[REDACTED]'))
        check(completed.returncode == 0, 'Isolated native connection diagnostic failed before reporting protocol results.')
        result['connectionProbe'] = json.loads(completed.stdout)
        result['scope'] = 'native Npgsql connection diagnostics only; no Worker job/signals/reclaim acceptance'
        result['cases'].append('connection_diagnostics_reported')
        result['result'] = 'DIAGNOSTIC'
        raise SystemExit(0)
    # This fixture provisions SCRAM only. The controlled Prefer/Disable probe showed
    # a local Kerberos negotiation delay; do not confuse it with a TCP/firewall failure.
    # No product authentication/TLS defaults are changed by this explicit test DSN.
    config = {'ConnectionStrings': {'Trends': 'Host=' + context['gateway'] + ';Port=' + str(context['port']) + ';Database=' + context['database']
               + ';Username=' + context['role'] + ';Password=' + context['password'] + ';Application Name=linux87_' + run_id + ';Timeout=4;Command Timeout=10;SSL Mode=Disable;GSS Encryption Mode=Disable'},
              'Worker': {'Role': 'analysis', 'SourceId': 'roblox', 'EnableCatalogMonitoring': False, 'Alerts': {'Enabled': False},
                         'DashboardHistory': {'Enabled': False}, 'ResearchSchedule': {key: {'Enabled': False} for key in ['Search', 'Recommendations', 'Developer', 'Lifecycle']}},
              'Roblox': {'SharedBudget': {'Enabled': False}, 'Discovery': {'EnableOneShot': False}},
              'GoogleDrive': {'AccessToken': ''}, 'YouTube': {'ApiKey': ''},
              'Logging': {'LogLevel': {'Default': 'Information', 'Microsoft.EntityFrameworkCore.Database.Command': 'Warning', 'System.Net.Http.HttpClient': 'Trace'}}}
    config_path = fixture / 'appsettings.json'
    config_path.write_text(json.dumps(config))
    os.chmod(config_path, 0o600)
    result['effectiveConnection'] = {'host': context['gateway'], 'port': context['port'], 'database': context['database'], 'role': context['role'],
        'timeoutSeconds': 4, 'sslMode': 'Disable', 'gssEncryptionMode': 'Disable', 'authentication': 'SCRAM-only owned hba; no Kerberos realm configured'}
    sql("""INSERT INTO games(universe_id,name,developer_name,first_seen_at_utc,persisted_at_utc,expires_at_utc)
        SELECT id,'[LINUX87 FIXTURE] Game '||id,'[LINUX87 FIXTURE] owner',clock_timestamp(),clock_timestamp(),clock_timestamp()+interval '1 day'
        FROM generate_series(870000001,870000002) id;
        INSERT INTO game_observations(id,universe_id,persisted_at_utc,expires_at_utc,semantic_key,payload_hash,source_id,external_entity_id,entity_kind,metric_key,value,unit_scale,
        window_start_utc,window_end_utc,observed_at_utc,collected_at_utc,data_quality,provenance,adapter_version)
        SELECT md5(id::text||metric||day)::uuid,id,clock_timestamp(),clock_timestamp()+interval '1 day',repeat(md5(id::text||metric||day),2),repeat(md5(id::text||metric||day),2),
        'roblox',id::text,'game',metric,CASE WHEN metric='ccu' THEN 100-day ELSE 100000-day*100 END,
        CASE WHEN metric='ccu' THEN 'concurrent_players' ELSE 'count' END,
        clock_timestamp()-make_interval(days=>day)-interval '5 minutes',clock_timestamp()-make_interval(days=>day)-interval '5 minutes',
        clock_timestamp()-make_interval(days=>day)-interval '5 minutes',clock_timestamp(),'observed','fixture://linux87/local-only','linux87-fixture-v1'
        FROM generate_series(870000001,870000002) id CROSS JOIN unnest(ARRAY['ccu','visits']) metric CROSS JOIN generate_series(0,14) day;
        UPDATE scheduler_control SET charts_discovery_enabled=false,charts_measurements_enabled=false,candidate_monitoring_enabled=false,catalog_maintenance_enabled=false WHERE id=1;""")
    first_job = str(uuid.uuid4())
    enqueue(first_job)
    first, first_entry = start_worker('positive-sigint')
    until(lambda: heartbeat(first_entry), lambda h: h is not None and h['role'] == 'analysis', 20, 'initial real heartbeat')
    until(lambda: job(first_job), lambda j: j['status'] == 'completed', 30, 'positive native analysis completion')
    result['positiveJob'] = assert_snapshot(first_job, 1)
    until(lambda: heartbeat(first_entry), lambda h: h['last_successful_work_utc'] is not None, 25, 'work heartbeat persistence')
    stop_worker(first, first_entry, signal.SIGINT, 0)
    stopped = heartbeat(first_entry)
    check(stopped['stopped_at_utc'] is not None, 'SIGINT did not persist graceful stopped heartbeat.')
    result['cases'].append('native_analysis_snapshot_and_sigint_heartbeat_stop')

    # The blocker is exclusively this fixture DB, application name and psql session.
    blocker = subprocess.Popen(base, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    blocker.stdin.write("SET application_name='linux87_blocker_" + run_id + "'; BEGIN; LOCK TABLE games IN ACCESS EXCLUSIVE MODE; SELECT pg_backend_pid();\n")
    blocker.stdin.flush()
    blocker_backend = until(lambda: query("SELECT COALESCE((SELECT a.pid FROM pg_stat_activity a JOIN pg_locks l ON l.pid=a.pid WHERE a.datname='"
        + context['database'] + "' AND a.usename='" + context['role'] + "' AND a.application_name='linux87_blocker_" + run_id
        + "' AND l.relation='games'::regclass AND l.mode='AccessExclusiveLock' AND l.granted LIMIT 1),0)"), lambda pid: pid > 0, 8, 'owned exclusive table lock')
    crash_job = str(uuid.uuid4())
    enqueue(crash_job)
    crash, crash_entry = start_worker('crash-sigkill')
    claimed = until(lambda: job(crash_job), lambda j: j['status'] == 'running' and j['attempt_count'] == 1, 15, 'claimed owned analysis before crash')
    until(lambda: heartbeat(crash_entry), lambda h: h is not None, 10, 'crashed incarnation initial heartbeat')
    check(':' + str(crash.pid) + ':' in claimed['lease_owner'], 'The claimed lease does not belong to the exact Linux PID.')
    blocked = until(lambda: query("SELECT count(*) FROM pg_stat_activity WHERE datname='" + context['database'] + "' AND usename='" + context['role']
        + "' AND application_name='linux87_" + run_id + "' AND wait_event_type='Lock' AND query ILIKE '%games%'"), lambda count: count >= 1, 8, 'native Npgsql waiting on controlled table lock')
    result['crashedLease'] = claimed
    stop_worker(crash, crash_entry, signal.SIGKILL, -9)
    after_crash = job(crash_job)
    check(after_crash['lease_token'] == claimed['lease_token'] and after_crash['lease_until_utc'] == claimed['lease_until_utc'] and after_crash['status'] == 'running', 'The interrupted lease was rewritten by the fixture.')
    check(sql("SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE pid=" + str(blocker_backend) + " AND datname='" + context['database']
              + "' AND usename='" + context['role'] + "' AND application_name='linux87_blocker_" + run_id + "'") == 't', 'Owned blocker identity rejected.')
    blocker.stdin.close()
    blocker.wait(timeout=8)
    (root / 'owned-blocker.stderr.log').write_text(blocker.stderr.read())
    blocker = None
    restart, restart_entry = start_worker('reclaim-sigterm')
    until(lambda: heartbeat(restart_entry), lambda h: h is not None, 15, 'new incarnation heartbeat')
    before_expiry = job(crash_job)
    check(before_expiry['attempt_count'] == 1 and before_expiry['lease_token'] == claimed['lease_token'] and before_expiry['result_id'] is None, 'A restarted worker reclaimed an unexpired lease.')
    check(sql("SELECT count(*) FROM analysis_snapshots WHERE snapshot_id='" + crash_job + "'") == '0', 'The crashed attempt created an incomplete snapshot.')
    until(lambda: job(crash_job), lambda j: j['status'] == 'completed', 145, 'natural two-minute lease expiry and real reclaim')
    recovered = assert_snapshot(crash_job, 2)
    check(dt.datetime.fromisoformat(recovered['job']['finished_at_utc']) >= dt.datetime.fromisoformat(claimed['lease_until_utc']), 'Recovery finished before natural lease expiry.')
    result['recoveredJob'] = recovered
    result['preExpiryJob'] = before_expiry
    check(heartbeat(crash_entry)['stopped_at_utc'] is None, 'An abrupt kill was falsely labelled graceful stop.')
    stop_worker(restart, restart_entry, signal.SIGTERM, 0)
    check(heartbeat(restart_entry)['stopped_at_utc'] is not None, 'SIGTERM did not persist graceful stop.')
    check(sql("SELECT count(*) FROM jobs WHERE job_type <> 'analysis'") == '0', 'A provider or unrelated job was created.')
    check(sql('SELECT count(*) FROM analysis_snapshots') == '2' and sql('SELECT count(*) FROM snapshot_rows') == '4', 'Restart duplicated committed outputs.')
    result['cases'].append('sigkill_real_lock_wait_natural_lease_reclaim_exactly_once_sigterm')
    result['clockManipulated'] = False
    result['result'] = 'PASS'
except SystemExit as exc:
    if exc.code != 0:
        error = str(exc)
        result['result'] = 'FAIL'
except BaseException as exc:
    error = str(exc).replace(context['password'], '[REDACTED]')
    result['result'] = 'FAIL'
    result['error'] = error
    sys.stderr.write(traceback.format_exc().replace(context['password'], '[REDACTED]'))
finally:
    for process, entry in processes:
        if process.poll() is None:
            try:
                check(identity(process) == entry['startTimeTicks'], 'Cleanup PID identity mismatch.')
                os.kill(process.pid, signal.SIGTERM)
                try:
                    process.wait(timeout=20)
                except subprocess.TimeoutExpired:
                    check(identity(process) == entry['startTimeTicks'], 'Cleanup PID identity mismatch before KILL.')
                    os.kill(process.pid, signal.SIGKILL)
                    process.wait(timeout=5)
            except BaseException as cleanup_error:
                result.setdefault('cleanupErrors', []).append(str(cleanup_error))
        entry['cleanupTerminal'] = process.poll() is not None and not (Path('/proc') / str(process.pid)).exists()
    if blocker is not None:
        try:
            if blocker_backend:
                sql("SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE pid=" + str(blocker_backend) + " AND datname='" + context['database']
                    + "' AND usename='" + context['role'] + "' AND application_name='linux87_blocker_" + run_id + "'")
            blocker.stdin.close()
            blocker.wait(timeout=8)
            (root / 'owned-blocker.stderr.log').write_text(blocker.stderr.read())
        except BaseException as cleanup_error:
            result.setdefault('cleanupErrors', []).append(str(cleanup_error))
    for handle in handles:
        handle.close()
    for entry in result['generations']:
        for suffix in ['stdout.log', 'stderr.log']:
            path = root / (entry['label'] + '.' + suffix)
            contents = path.read_text()
            if context['password'] in contents:
                path.write_text(contents.replace(context['password'], '[REDACTED]'))
                result.setdefault('cleanupErrors', []).append('A log contained the generated fixture credential and was redacted.')
            if 'Sending HTTP request' in contents:
                result.setdefault('cleanupErrors', []).append('The analysis worker unexpectedly issued an HTTP request.')
    if (fixture.parent == Path('/tmp') and fixture.name.startswith('roblox-linux87-worker-') and not fixture.is_symlink()
            and fixture.stat().st_uid == os.geteuid() and marker.read_text() == run_id):
        shutil.rmtree(fixture)
    else:
        result.setdefault('cleanupErrors', []).append('Owned secret-config cleanup identity rejected.')
    result['ownedTemporaryConfigRemoved'] = not fixture.exists()
    result['allOwnedWorkersTerminal'] = all(entry['cleanupTerminal'] for entry in result['generations'])
    if result.get('cleanupErrors') or not result['allOwnedWorkersTerminal']:
        error = error or 'Owned cleanup or provider-isolation verification failed.'
        result['result'] = 'FAIL'
    result['completedUtc'] = dt.datetime.now(dt.timezone.utc).isoformat()
    (root / 'result.json').write_text(json.dumps(result, indent=2))
    stage(result['result'] + ': owned Linux worker acceptance; evidence ' + str(root))
if error:
    raise SystemExit(1)
