#!/usr/bin/env python3
"""Compare catalog SQL on an owned cached PostgreSQL fixture; never accesses a user DB.

The fixture has 2.4 million observations by default. USER triggers are disabled only
while generating this private synthetic history, then restored before ANALYZE and
query checks. All production indexes/constraints remain present. Native storage,
WAL durability and concurrent production I/O are not benchmarked by this tmpfs run.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import time
import uuid

IMAGE = 'postgres@sha256:bbf83594798e144bff365a9c191c5d779f181fb3135902064ab8ff11918020fc'
CASES = {
    **{sort: {'sort': sort} for sort in ('ccu_growth', 'latest_ccu', 'visits_rate', 'last_seen', 'first_seen', 'universe_id')},
    'rising': {'sort': 'ccu_growth', 'qualification': 'rising', 'minimum': '50'},
    'minimum_zero': {'sort': 'ccu_growth', 'minimum': '0'},
    'not_rising': {'sort': 'universe_id', 'qualification': 'not_rising'},
    'source': {'sort': 'universe_id', 'source': 'roblox_developer'},
    'search_genre': {'sort': 'last_seen', 'search': 'Fixture 1', 'genre': 'Adventure'},
    'mode': {'sort': 'first_seen', 'mode': 'active'},
    'page2': {'sort': 'ccu_growth', 'offset': '25'},
    'empty_page': {'sort': 'universe_id', 'offset': '10000'},
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--baseline-source', type=Path, default=Path('artifacts/verification/task99/catalog-before.cs'))
    parser.add_argument('--candidate-queries', type=Path, default=Path('artifacts/verification/task99/candidate-queries.json'))
    parser.add_argument('--wait-seconds', type=int, default=1200)
    parser.add_argument('--games', type=int, default=3000)
    parser.add_argument('--samples', type=int, default=400)
    parser.add_argument('--candidate-jit-off', action='store_true',
                        help='Exercise a READ ONLY transaction with SET LOCAL jit=off for candidate statements only.')
    args = parser.parse_args()
    if args.games < 2500 or args.samples < 400 or args.games * args.samples * 2 < 2400000:
        raise RuntimeError('The acceptance fixture requires >=2500 games, >=400 samples per metric and >=2.4 million observations.')
    root = Path(__file__).resolve().parents[2]
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    original = args.baseline_source.read_text(encoding='utf-8')
    baseline = re.search(r'CreateAsync\(db, """(.*?)"""', original, re.S).group(1)
    (output / 'baseline.sql').write_text(baseline, encoding='utf-8')
    name = 'trends99-perf-' + uuid.uuid4().hex[:12]
    label = 'com.roblox-trends.task99-owned'
    docker = ['docker', '--context', 'desktop-linux']
    created = False
    report = {'passed': False, 'cleanup': False, 'cases': {}, 'failures': [],
              'scope': 'Private synthetic cached PostgreSQL18.6 in tmpfs; no production/user DB/provider requests.',
              'candidateJitOffInReadOnlyTransaction': args.candidate_jit_off,
              'sourceSha256': hashlib.sha256(original.encode()).hexdigest()}

    def call(arguments, data=None, timeout=60):
        result = subprocess.run(arguments, input=data, text=True, encoding='utf-8', errors='replace',
                                capture_output=True, timeout=timeout)
        if result.returncode:
            raise RuntimeError('Owned fixture command failed: ' + result.stderr[-2500:])
        return result.stdout

    def d(*arguments, **kwargs):
        return call(docker + list(arguments), **kwargs)

    def sql(statement, timeout=60):
        return d('exec', '-i', name, 'psql', '-Xq', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', 'trends', '-At',
                 data="SET statement_timeout='55s';\n" + statement, timeout=timeout)

    def nodes(node):
        yield node
        for child in node.get('Plans', []):
            yield from nodes(child)

    def observation_summary(node):
        summary = {key: node.get(key) for key in ('Alias','Node Type','Actual Loops','Actual Rows','Index Cond','Shared Hit Blocks','Shared Read Blocks')}
        if not summary['Index Cond']:
            summary['Index Cond'] = ' '.join(child.get('Index Cond', '') for child in nodes(node))
        return summary

    def render(template, overrides):
        values = {'source': 'all', 'minimum': 'NULL', 'qualification': 'all', 'sort': 'ccu_growth',
                  'search': '', 'genre': '', 'mode': 'all', 'limit': '25', 'offset': '0', **overrides}
        quoted = {'source', 'qualification', 'sort', 'search', 'genre', 'mode'}
        replacements = {key: "'" + value.replace("'", "''") + "'" if key in quoted else value
                        for key, value in values.items()}
        replacements.update(now="'" + clock + "'::timestamptz",
                            fresh_after="('" + clock + "'::timestamptz-interval '8 hours')",
                            version="'roblox-qualification-v1-experimental'")
        for key, value in sorted(replacements.items(), key=lambda item: -len(item[0])):
            template = re.sub(r'@' + key + r'\b', lambda _: value, template)
        if re.search(r'@[A-Za-z_]', template):
            raise RuntimeError('Unrendered query parameter in candidate: ' + str(re.findall(r'@[A-Za-z_]+', template)))
        return template.strip().rstrip(';')

    try:
        d('image', 'inspect', IMAGE)
        d('run', '-d', '--name', name, '--label', label + '=' + name, '--network', 'none', '--pull=never',
          '--memory', '6g', '--cpus', '4', '--tmpfs', '/var/lib/postgresql:rw,size=5g',
          '-e', 'POSTGRES_HOST_AUTH_METHOD=trust', '-e', 'POSTGRES_DB=trends', IMAGE,
          '-c', 'shared_buffers=192MB', '-c', 'work_mem=32MB', '-c', 'maintenance_work_mem=256MB',
          '-c', 'fsync=off', '-c', 'synchronous_commit=off', '-c', 'full_page_writes=off', '-c', 'autovacuum=off')
        created = True
        for _ in range(40):
            ready = subprocess.run(docker + ['exec', name, 'pg_isready', '-U', 'postgres'], capture_output=True)
            if ready.returncode == 0:
                break
            time.sleep(1)
        else:
            raise RuntimeError('Owned fixture PostgreSQL readiness timed out.')
        sql((root / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql').read_text(encoding='utf-8-sig'))
        clock = sql('SELECT clock_timestamp();').strip()
        report['clock'] = clock
        sql(f"""ALTER TABLE game_observations DISABLE TRIGGER USER;
            ALTER TABLE discovery_origins DISABLE TRIGGER USER;
            ALTER TABLE games DISABLE TRIGGER USER;
            ALTER TABLE candidate_monitor_snapshots DISABLE TRIGGER USER;
            INSERT INTO discovery_origins(origin_key,universe_id,source_id,evidence_json,fetched_at_utc,persisted_at_utc,expires_at_utc)
            SELECT lpad(i::text,64,'0'),i,CASE WHEN i%20=0 THEN 'roblox_developer' ELSE 'roblox_search' END,
                jsonb_build_object('Name','Fixture '||i,'Genre',CASE WHEN i%2=0 THEN 'Adventure' ELSE 'Simulation' END),
                '{clock}'::timestamptz-i*interval '1 second','{clock}','{clock}'::timestamptz+interval '1 day'
            FROM generate_series(1,{args.games})i;
            INSERT INTO games(universe_id,name,developer_name,first_seen_at_utc,persisted_at_utc,expires_at_utc)
            SELECT i,'Fixture '||i,'Synthetic owner','{clock}','{clock}','{clock}'::timestamptz+interval '1 day'
            FROM generate_series(1,{args.games})i;
            INSERT INTO candidate_monitor_snapshots(id,universe_id,mode,reason,qualification_status,qualification_policy_version,
                mode_since_utc,persisted_at_utc,next_due_at_utc,expires_at_utc)
            SELECT gen_random_uuid(),i,CASE WHEN i%2=0 THEN 'active' ELSE 'reserve' END,'fixture',
                CASE WHEN i%3=0 THEN 'rising' WHEN i%3=1 THEN 'observed_not_rising' ELSE 'undetermined' END,
                'roblox-qualification-v1-experimental','{clock}','{clock}',
                '{clock}'::timestamptz+interval '1 hour','{clock}'::timestamptz+interval '1 day'
            FROM generate_series(1,{args.games})i;
            ALTER TABLE discovery_origins ENABLE TRIGGER USER;
            ALTER TABLE games ENABLE TRIGGER USER;
            ALTER TABLE candidate_monitor_snapshots ENABLE TRIGGER USER;""")
        for start in range(0, args.samples, 10):
            end = min(start + 9, args.samples - 1)
            sql(f"""INSERT INTO game_observations(id,universe_id,persisted_at_utc,expires_at_utc,semantic_key,payload_hash,
                source_id,external_entity_id,entity_kind,metric_key,value,unit_scale,window_start_utc,window_end_utc,
                observed_at_utc,collected_at_utc,data_quality,provenance,adapter_version)
                SELECT gen_random_uuid(),i,'{clock}','{clock}'::timestamptz+interval '1 day',
                    md5(i::text||':'||j||':'||m),md5(i::text),'roblox',i::text,'game',m,
                    CASE m WHEN 'ccu' THEN 10+i%150+(400-j)*(1+i%7)/10.0 ELSE 10000+i*10+(400-j)*(1+i%19)*10 END,
                    CASE m WHEN 'ccu' THEN 'concurrent_players' ELSE 'count' END,
                    '{clock}'::timestamptz-j*interval '5 minutes','{clock}'::timestamptz-j*interval '5 minutes',
                    '{clock}'::timestamptz-j*interval '5 minutes','{clock}','observed','fixture','fixture'
                FROM generate_series(1,{args.games})i CROSS JOIN generate_series({start},{end})j
                CROSS JOIN (VALUES('ccu'),('visits'))x(m);""")
            print(json.dumps({'phase': 'seed', 'observations': args.games * (end + 1) * 2}), flush=True)
        sql('ALTER TABLE game_observations ENABLE TRIGGER USER; ANALYZE;')
        count = int(sql('SELECT count(*) FROM game_observations;').strip())
        assert count == args.games * args.samples * 2
        assert sql("SELECT count(*) FROM pg_trigger WHERE tgrelid='game_observations'::regclass AND tgenabled='D';").strip() == '0'
        report['observationRows'] = count
        report['games'] = args.games
        report['size'] = sql("SELECT pg_size_pretty(pg_total_relation_size('game_observations'));").strip()
        (output / 'fixture-ready.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
        print(json.dumps({'phase': 'ready', 'rows': count, 'container': name, 'output': str(output)}), flush=True)
        deadline = time.monotonic() + args.wait_seconds
        while not args.candidate_queries.exists():
            if time.monotonic() > deadline:
                raise RuntimeError('Candidate query manifest was not provided before the bounded wait expired.')
            time.sleep(1)
        candidates = json.loads(args.candidate_queries.read_text(encoding='utf-8-sig'))
        ordered_cases = sorted(CASES, key=lambda case: (case not in ('ccu_growth','latest_ccu','visits_rate','rising'), list(CASES).index(case)))
        for case in ordered_cases:
            overrides = CASES[case]
            current = candidates.get(case, candidates.get('default'))
            if not isinstance(current, str):
                raise RuntimeError('Candidate query missing: ' + case)
            entry = {}
            actual_rows = {}
            for label_name, query in [('before', baseline), ('after', current)]:
                query = render(query, overrides)
                (output / (case + '-' + label_name + '.sql')).write_text(query, encoding='utf-8')
                transaction_start = 'BEGIN READ ONLY; SET LOCAL jit=off; ' if label_name == 'after' and args.candidate_jit_off else ''
                transaction_end = '; ROLLBACK;' if transaction_start else ''
                plan_result = json.loads(sql(transaction_start + 'EXPLAIN (ANALYZE,BUFFERS,FORMAT JSON) ' + query + transaction_end))
                (output / (case + '-' + label_name + '-plan.json')).write_text(json.dumps(plan_result, indent=2), encoding='utf-8')
                plan = plan_result[0]
                all_nodes = list(nodes(plan['Plan']))
                aliases = ','.join('c' + str(index) for index in range(13))
                fields = ','.join('item.c' + str(index) for index in range(13))
                raw = sql(transaction_start + "SELECT COALESCE(json_agg(json_build_array(" + fields + ")), '[]'::json) FROM ("
                          + query + ') item(' + aliases + ')' + transaction_end + ';')
                actual_rows[label_name] = [([None, row[12]] if row[0] is None else row) for row in json.loads(raw)]
                entry[label_name] = {'executionMs': plan['Execution Time'],
                                    'jit': plan.get('JIT'),
                                    'sharedBlocks': plan['Plan'].get('Shared Hit Blocks', 0) + plan['Plan'].get('Shared Read Blocks', 0),
                                    'rows': len(actual_rows[label_name]),
                                    'observationIndexes': [observation_summary(node)
                                        for node in all_nodes if node.get('Relation Name') == 'game_observations']}
            assert actual_rows['before'] == actual_rows['after'], 'Catalog result mismatch: ' + case
            entry['identicalResults'] = True
            report['cases'][case] = entry
            print(json.dumps({'phase': 'case', 'case': case,
                              'beforeMs': entry['before']['executionMs'], 'afterMs': entry['after']['executionMs'],
                              'beforeBlocks': entry['before']['sharedBlocks'], 'afterBlocks': entry['after']['sharedBlocks']}), flush=True)
        for case in CASES:
            for node in report['cases'][case]['after']['observationIndexes']:
                assert 'universe_id' in (node['Index Cond'] or ''), 'Unbounded observation index scan remains: ' + case
        report['boundedObservationIndexScans'] = True
        assert any(node['Actual Loops'] > 25 for node in report['cases']['universe_id']['before']['observationIndexes']), 'Baseline did not exercise corpus-wide display work.'
        assert all(node['Actual Loops'] <= 25 for node in report['cases']['universe_id']['after']['observationIndexes']), 'Display history work was not bounded to the selected page.'
        report['deferredDisplayMetricsBoundedToPage'] = True
        assert report['cases']['ccu_growth']['after']['sharedBlocks'] < report['cases']['ccu_growth']['before']['sharedBlocks'], 'Growth query did not reduce buffer work.'
        report['reducedGrowthBufferWork'] = True
        report['passed'] = True
    except Exception as error:
        report['failures'].append(str(error))
        print('FAIL: ' + str(error), flush=True)
    finally:
        if created:
            try:
                metadata = json.loads(d('container', 'inspect', name))[0]
                if metadata['Config'].get('Labels', {}).get(label) != name:
                    raise RuntimeError('Refusing cleanup of an unowned container.')
                d('rm', '-f', name)
                report['cleanup'] = True
            except Exception as error:
                report['failures'].append('Cleanup: ' + str(error))
        report['passed'] = report['passed'] and not report['failures']
        (output / 'acceptance.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
        print(json.dumps({'passed': report['passed'], 'cleanup': report['cleanup'], 'output': str(output)}), flush=True)
    return 0 if report['passed'] else 1


if __name__ == '__main__':
    raise SystemExit(main())
