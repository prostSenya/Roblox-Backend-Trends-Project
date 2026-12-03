"""Bounded SSH/psql read-only preflight. No server files or application settings are written."""
import argparse, datetime as dt, json, subprocess
from pathlib import Path

REMOTE = r'''
import json,subprocess,time
from datetime import datetime,timezone
queries = REQUEST
out={'observedAtUtc':datetime.now(timezone.utc).isoformat(),'readOnly':True,'checks':{}}
for name,sql in queries.items():
    started=time.monotonic()
    transaction="BEGIN READ ONLY; SET LOCAL statement_timeout='8s'; SET LOCAL lock_timeout='1s'; SET LOCAL jit=off; SET LOCAL max_parallel_workers_per_gather=0; "+sql+" ROLLBACK;"
    command=['docker','exec','-i','--user','postgres','roblox-trends-postgres','psql','-X','-q','-v','ON_ERROR_STOP=1','-U','postgres','-d','trends','-At']
    p=subprocess.run(command,input=transaction.encode(),capture_output=True,timeout=15)
    row={'exitCode':p.returncode,'elapsedSeconds':round(time.monotonic()-started,3)}
    if p.returncode==0:
        row['result']=json.loads(p.stdout)
    else:
        # All SQL is a fixed whitelist; do not return database/provider exception text.
        row['error']='statement_timeout' if b'statement timeout' in p.stderr else 'query_failed'
    out['checks'][name]=row
print(json.dumps(out))
'''
QUERIES={
'systemEstimates':"""SELECT json_build_object('database',current_database(),'serverVersion',current_setting('server_version'),
'databaseBytes',pg_database_size(current_database()),'tables',COALESCE((SELECT json_agg(t) FROM
(SELECT relname,n_live_tup,n_dead_tup,pg_table_size(relid) AS table_bytes,pg_indexes_size(relid) AS index_bytes,last_autovacuum,last_autoanalyze
FROM pg_stat_user_tables WHERE relname IN ('games','game_observations','discovery_origins','discovery_candidates','candidate_monitor_snapshots','jobs','classifications','universe_scan_candidates','roblox_chart_tracking_snapshots')) t),'[]'::json));""",
'indexes':"SELECT COALESCE(json_agg(t),'[]'::json) FROM (SELECT tablename,indexdef FROM pg_indexes WHERE schemaname='public' AND tablename IN ('game_observations','discovery_origins','candidate_monitor_snapshots','jobs')) t;",
'activeDatabaseWork':"SELECT COALESCE(json_agg(t),'[]'::json) FROM (SELECT state,wait_event_type,wait_event,count(*) AS sessions FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid() GROUP BY state,wait_event_type,wait_event) t;",
'schema':"SELECT json_build_object('migrationCount',(SELECT count(*) FROM \"__EFMigrationsHistory\"),'columns',(SELECT json_agg(t) FROM (SELECT table_name,column_name,data_type FROM information_schema.columns WHERE table_schema='public' AND table_name IN ('games','discovery_origins','candidate_monitor_snapshots','classifications','universe_scan_candidates','roblox_chart_tracking_snapshots')) t));"
}
def invoke(key,queries,output):
    script=REMOTE.replace('REQUEST',repr(queries))
    command=['ssh','-i',str(key),'-o','BatchMode=yes','-o','IdentitiesOnly=yes','-o','StrictHostKeyChecking=yes','-o','ConnectTimeout=10','-o','ServerAliveInterval=15','root@168.113.171.225','python3 -B -']
    p=subprocess.run(command,input=script.encode(),capture_output=True,timeout=60)
    if p.returncode:
        raise RuntimeError('SSH read-only operation failed; no diagnostic result accepted.')
    value=json.loads(p.stdout)
    output.parent.mkdir(parents=True,exist_ok=True)
    output.write_text(json.dumps(value,indent=2)+'\n',encoding='utf-8')
    return value
if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--key',type=Path,required=True)
    parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args()
    data=invoke(args.key,QUERIES,args.output)
    print(json.dumps({'observedAtUtc':data['observedAtUtc'],'checks':{k:{'exitCode':v['exitCode'],'elapsedSeconds':v['elapsedSeconds']} for k,v in data['checks'].items()},'database':data['checks']['systemEstimates'].get('result')}))
