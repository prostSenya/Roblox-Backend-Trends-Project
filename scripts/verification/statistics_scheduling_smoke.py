#!/usr/bin/env python3
"""Exercise the exact baseline Linux hosts plus the statistics scheduling overlay.

All enabled scheduling is confined to the base harness's labelled, internal Docker
network and disposable PostgreSQL. No collection process runs while controls are
enabled, so generated jobs cannot call public providers.
"""
import importlib.util
import inspect
from pathlib import Path
import sys


spec = importlib.util.spec_from_file_location(
    'statistics_scheduling_owned_native', Path(__file__).with_name('universe_scan_smoke.py'))
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)
smoke.__doc__ = __doc__


def replace_once(source, old, new):
    if source.count(old) != 1:
        raise RuntimeError('Native harness changed; review the statistics scheduling hook.')
    return source.replace(old, new)


source = inspect.getsource(smoke.main)
source = replace_once(source,
    "                native_name = prefix + '-' + role\n",
    '''                if role == 'scheduler':
                    sql("""INSERT INTO discovery_origins
                        (origin_key,universe_id,source_id,evidence_json,fetched_at_utc,persisted_at_utc,expires_at_utc)
                        SELECT md5('statistics104:'||i)||md5('origin:'||i),104000000+i,'roblox_search',
                            '{"Name":"[OWNED STATISTICS104 FIXTURE]"}'::jsonb,
                            statement_timestamp(),statement_timestamp(),statement_timestamp()+interval '1 day'
                        FROM generate_series(1,53)i;
                        UPDATE scheduler_control SET charts_discovery_enabled=FALSE,
                            charts_measurements_enabled=FALSE,candidate_monitoring_enabled=TRUE,
                            catalog_maintenance_enabled=FALSE,revision=revision+1,
                            updated_at_utc=statement_timestamp() WHERE id=1;""")
                native_name = prefix + '-' + role
''')
source = replace_once(source,
    "                time.sleep(2)\n                assert d('inspect', '--format', '{{.State.Running}}', native_name).strip() == 'true'\n",
    '''                if role == 'scheduler':
                    for _ in range(45):
                        staged, _ = sql("SELECT count(*) FROM jobs WHERE job_type='catalog_statistics';")
                        if staged == '2':
                            break
                        time.sleep(1)
                    else:
                        raise RuntimeError('Native scheduler did not create the expected two statistics batches.')
                    shape, _ = sql("""SELECT count(*),sum(jsonb_array_length(payload_json->'universeIds')),
                            max(jsonb_array_length(payload_json->'universeIds')),
                            bool_and(status='queued' AND source_id='roblox' AND priority=2)
                        FROM jobs WHERE job_type='catalog_statistics';""")
                    assert shape == '2|53|50|t', shape
                    identities, _ = sql("""SELECT count(DISTINCT value::bigint),min(value::bigint),max(value::bigint)
                        FROM jobs CROSS JOIN LATERAL jsonb_array_elements_text(payload_json->'universeIds')
                        WHERE job_type='catalog_statistics';""")
                    assert identities == '53|104000001|104000053', identities
                    manifest['checks']['native_statistics_actual_sql_and_atomic_batches'] = True
                    manifest['checks']['native_statistics_exact_53_unique_candidates'] = True
                time.sleep(2)
                assert d('inspect', '--format', '{{.State.Running}}', native_name).strip() == 'true'
''')
source = replace_once(source,
    "                (output / (role + '.log')).write_text(redact(d('logs', '--tail', '100', native_name)), encoding='utf-8')\n",
    '''                worker_log = redact(d('logs', '--tail', '100', native_name))
                if role == 'scheduler':
                    assert 'Catalog statistics scheduling failed' not in worker_log, worker_log
                    manifest['checks']['native_statistics_no_scheduling_sql_errors'] = True
                (output / (role + '.log')).write_text(worker_log, encoding='utf-8')
''')
source = replace_once(source,
    "                manifest['checks']['native_universe_statistics_' + role + '_paused'] = True\n",
    '''                if role == 'scheduler':
                    sql("""UPDATE scheduler_control SET charts_discovery_enabled=FALSE,
                            charts_measurements_enabled=FALSE,candidate_monitoring_enabled=FALSE,
                            catalog_maintenance_enabled=FALSE,revision=revision+1,
                            updated_at_utc=statement_timestamp() WHERE id=1;
                        DELETE FROM jobs;
                        DELETE FROM candidate_monitor_snapshots;
                        DELETE FROM discovery_origins WHERE universe_id BETWEEN 104000001 AND 104000053;""")
                    manifest['checks']['native_statistics_controls_paused_before_collection'] = True
                else:
                    manifest['checks']['native_universe_statistics_' + role + '_paused'] = True
''')
source = replace_once(source,
    "manifest['checks']['zero_jobs_and_no_provider_network'] = True",
    "manifest['checks']['owned_jobs_cleaned_and_no_provider_network'] = True")

catalog_probe = '''
for sort in ('ccu_growth', 'last_seen'):
    code, catalog = request('/api/v1/roblox/discovery/candidates/search?source=all&qualification=all&sortBy=' + sort + '&page=1&pageSize=1', tokens[0])
    assert code == 200 and type(catalog['total']) is int and isinstance(catalog['items'], list), (code, catalog)
checks['native_catalog_reads_with_overlay'] = True
'''
if smoke.TLS_PROBE.count('print(json.dumps(checks))') != 1:
    raise RuntimeError('Native TLS probe changed; review the statistics scheduling probe.')
smoke.TLS_PROBE = smoke.TLS_PROBE.replace(
    'print(json.dumps(checks))', catalog_probe + '\nprint(json.dumps(checks))')
exec(compile(source, str(Path(smoke.__file__).resolve()), 'exec'), smoke.__dict__)


if __name__ == '__main__':
    sys.exit(smoke.main())
