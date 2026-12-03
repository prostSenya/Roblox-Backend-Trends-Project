"""Extract a bounded immutable read-only VPS snapshot; calculations run locally via TASK106.
No server artifact installation, DDL, provider requests, or settings changes.
"""
import argparse,datetime as dt,gzip,json,math,os,re,subprocess,sys,time
from pathlib import Path

REMOTE=r'''
import datetime as dt,gzip,json,os,subprocess,sys,time
req=REQUEST
asof=dt.datetime.now(dt.timezone.utc)
stamp=asof.isoformat().replace('+00:00','Z')
carry=(asof-dt.timedelta(days=14,minutes=req['carry'])).isoformat()
fresh=(asof-dt.timedelta(hours=8)).isoformat()
literal="TIMESTAMPTZ '"+asof.isoformat()+"'"
params={'@asof':literal,'@visible':literal,'@fresh':"TIMESTAMPTZ '"+fresh+"'",'@cursor':'0','@carry_start':"TIMESTAMPTZ '"+carry+"'"}
def sqlparams(sql,game=None):
 for key,value in params.items():sql=sql.replace(key,value)
 if game is not None:sql=sql.replace('@id',str(game))
 return sql
p=subprocess.Popen(['docker','exec','-i','--user','postgres','roblox-trends-postgres','psql','-X','-q','-v','ON_ERROR_STOP=1','-v','VERBOSITY=sqlstate','-U','postgres','-d','trends','-At'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
def query(sql):
 p.stdin.write((sql+"\nSELECT '__ANALYTICS_END__';\n").encode());p.stdin.flush()
 rows=[]
 while True:
  raw=p.stdout.readline()
  if not raw:raise RuntimeError('readonly_statement_failed:'+p.stderr.read(200).decode(errors='replace').strip()+':'+sql[:8])
  line=raw.decode().rstrip('\r\n')
  if line=='__ANALYTICS_END__':return rows
  rows.append(line)
def progress(**values):
 print(json.dumps(values),file=sys.stderr,flush=True)
started=time.monotonic(); games=0;observations=0;longest=0
out=gzip.GzipFile(fileobj=sys.stdout.buffer,mode='wb',compresslevel=1,mtime=0)
def emit(row):out.write((row+'\n').encode());out.flush()
try:
 query("BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY; SET LOCAL statement_timeout='8s';SET LOCAL lock_timeout='1s';SET LOCAL jit=off;SET LOCAL enable_bitmapscan=off;SET LOCAL max_parallel_workers_per_gather=0;SET LOCAL timezone='UTC';")
 emit(json.dumps({'_kind':'start','AsOfUtc':stamp,'VisibilityUtc':stamp,'HistoryStartUtc':(asof-dt.timedelta(days=14)).isoformat().replace('+00:00','Z'),'CarryStartUtc':carry.replace('+00:00','Z'),'Scope':'distinct_retained_origins_games_chart_tracking_scan_candidates_no_ccu_or_eligibility_filter_single_readonly_RR_snapshot','ProfileMaxCarryMinutes':req['carry']}))
 catalog=sqlparams(req['catalog']).replace('LIMIT 100','LIMIT '+str(req['pilot']) if req['pilot'] else '')
 # Enumerate each retained chart ID with index seeks, not 1.38m historical chart snapshots.
 branch="UNION ALL SELECT universe_id,'chart_tracking',persisted_at_utc FROM roblox_chart_tracking_snapshots\n                WHERE universe_id > 0 AND expires_at_utc > "+literal+" AND persisted_at_utc <= "+literal
 if branch not in catalog:raise RuntimeError('catalog_chart_predicate_changed_review_required')
 catalog=catalog.replace(branch,"UNION ALL SELECT universe_id,'chart_tracking',persisted_at_utc FROM chart_ids")
 recursive="""WITH RECURSIVE chart_ids AS (
 (SELECT universe_id,persisted_at_utc FROM roblox_chart_tracking_snapshots
 WHERE expires_at_utc > ASOF AND persisted_at_utc <= ASOF
 ORDER BY universe_id,persisted_at_utc DESC,id DESC LIMIT 1)
 UNION ALL SELECT n.universe_id,n.persisted_at_utc FROM chart_ids p CROSS JOIN LATERAL (
 SELECT universe_id,persisted_at_utc FROM roblox_chart_tracking_snapshots
 WHERE universe_id > p.universe_id AND expires_at_utc > ASOF AND persisted_at_utc <= ASOF
 ORDER BY universe_id,persisted_at_utc DESC,id DESC LIMIT 1)n
 ), """.replace('ASOF',literal)
 catalog=recursive+catalog.removeprefix('        WITH ').removeprefix('WITH ')
 names=','.join('"c'+str(i)+'"' for i in range(23))
 query('DECLARE analytics_catalog NO SCROLL CURSOR FOR WITH data('+names+') AS ('+catalog+') SELECT row_to_json(data)::text FROM data;')
 while True:
  page=query('FETCH FORWARD 10 FROM analytics_catalog;')
  if not page:break
  for raw in page:
   if time.monotonic()-started>1500:raise RuntimeError('snapshot_deadline_exceeded')
   row=json.loads(raw);c=lambda i:row['c'+str(i)]
   ident=c(0);snap=c(16)
   reason='missing_retained_snapshot' if snap is None else 'stale_snapshot' if dt.datetime.fromisoformat(snap)<asof-dt.timedelta(hours=8) else 'version_mismatch' if c(15)!=req['qualification'] else 'no_fresh_observation' if not c(17) else 'stored_undetermined' if c(13)=='undetermined' else 'current'
   game={'UniverseId':ident,'RootPlaceId':c(1),'Name':c(2),'Description':c(3),'Genre':c(4),'CreatorId':c(5),'CreatorType':c(6),'DeveloperName':c(7),'CreatedAtUtc':c(8),'MetadataObservedAtUtc':c(9),'FirstSeenUtc':c(10),'LastDiscoveredUtc':c(11),'Mode':c(12),'Qualification':c(13) if reason in ('current','stored_undetermined') else 'undetermined','QualificationReason':reason,'StoredMonitoringReason':c(14),'QualificationPolicyVersion':c(15),'QualificationSnapshotUtc':snap,'AcceptedLabels':c(18),'CensusSources':c(19),'LastCcuObservedAtUtc':c(20),'LastVisitsObservedAtUtc':c(21),'UpdatedAtUtc':c(22)}
   for key,value in game.items():
    if (key.endswith('Utc') and isinstance(value,str)):game[key]=dt.datetime.fromisoformat(value).astimezone(dt.timezone.utc).isoformat().replace('+00:00','Z')
   obs=sqlparams(req['observation'],ident)
   # Separate exact-metric index seeks avoid OR weakening the composite index condition.
   both="((metric_key='ccu' AND unit_scale='concurrent_players') OR (metric_key='visits' AND unit_scale='count'))"
   parts=[obs.replace(both,"(metric_key='ccu' AND unit_scale='concurrent_players')"),obs.replace(both,"(metric_key='visits' AND unit_scale='count')")]
   columns='"Id","UniverseId","ObservedAtUtc","MetricKey","Value","UnitScale","DataQuality","PersistedAtUtc","AdapterVersion"'
   inner='WITH data('+columns+') AS (('+parts[0]+') UNION ALL ('+parts[1]+')) SELECT coalesce(json_agg(json_build_object(\'Id\',"Id",\'UniverseId\',"UniverseId",\'ObservedAtUtc\',to_char("ObservedAtUtc" AT TIME ZONE \'UTC\',\'YYYY-MM-DD"T"HH24:MI:SS.US"Z"\'),\'MetricKey\',"MetricKey",\'Value\',"Value",\'UnitScale\',"UnitScale",\'DataQuality\',"DataQuality",\'PersistedAtUtc\',to_char("PersistedAtUtc" AT TIME ZONE \'UTC\',\'YYYY-MM-DD"T"HH24:MI:SS.US"Z"\'),\'AdapterVersion\',"AdapterVersion")),\'[]\'::json) FROM data;'
   if games<10:progress(readUniverseId=ident)
   tick=time.monotonic();values=query(inner);elapsed=time.monotonic()-tick;longest=max(longest,elapsed)
   if games<10:progress(readCompleted=ident,elapsedSeconds=round(elapsed,3))
   if len(values)!=1:raise RuntimeError('invalid_history_response')
   history=values[0]
   # Numeric input is nonnegative integer by SQL predicates; count only, original numeric JSON is preserved.
   count=len(json.loads(history))
   if count>50000:raise RuntimeError('per_game_capacity_exceeded')
   games+=1;observations+=count
   if games>100000 or observations>12000000:raise RuntimeError('snapshot_capacity_exceeded')
   emit(json.dumps(game,ensure_ascii=False)[:-1]+',"Observations":'+history+'}')
   if games%50==0:progress(games=games,observations=observations,lastUniverseId=ident,elapsedSeconds=round(time.monotonic()-started,1),longestHistorySeconds=round(longest,3),load1m=os.getloadavg()[0])
   # Pace extraction; the PostgreSQL container retains its existing 0.2 CPU ceiling.
   time.sleep(.04 if elapsed<1 else .25)
   if games%50==0 and os.getloadavg()[0]>1.5:time.sleep(3)
 query('ROLLBACK;')
 emit(json.dumps({'_kind':'end','Games':games,'Observations':observations,'ElapsedSeconds':round(time.monotonic()-started,3),'LongestHistorySeconds':round(longest,3)}))
 progress(complete=True,games=games,observations=observations,elapsedSeconds=round(time.monotonic()-started,1))
except Exception as error:
 progress(complete=False,errorCategory=str(error)[:60],games=games,observations=observations)
 raise SystemExit(1)
finally:
 out.close()
 try:p.stdin.close();p.wait(timeout=5)
 except Exception:p.kill()
'''

def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--key',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--pilot',type=int,default=0);p.add_argument('--carry-minutes',type=int,default=15);a=p.parse_args()
 if a.output.exists():raise RuntimeError('Refusing to replace an existing source snapshot')
 source=Path('src/Roblox.Trends.Infrastructure.Persistence/PostgresAnalyticsResearchReader.cs').read_text(encoding='utf-8-sig')
 sql=lambda name:re.search('private const string '+name+r' = """\n(.*?)\n        """;',source,re.S).group(1)
 req={'catalog':sql('CatalogSql'),'observation':sql('ObservationSql'),'qualification':'roblox-qualification-v1-experimental','carry':a.carry_minutes,'pilot':a.pilot}
 script=REMOTE.replace('REQUEST',repr(req))
 a.output.parent.mkdir(parents=True,exist_ok=True);partial=a.output.with_suffix(a.output.suffix+'.partial');log=a.output.with_suffix('.progress.jsonl')
 cmd=['ssh','-i',str(a.key),'-o','BatchMode=yes','-o','IdentitiesOnly=yes','-o','StrictHostKeyChecking=yes','-o','ConnectTimeout=10','-o','ServerAliveInterval=15','root@168.113.171.225','python3 -B -']
 with partial.open('wb') as target,log.open('wb') as logs:
  child=subprocess.Popen(cmd,stdin=subprocess.PIPE,stdout=target,stderr=subprocess.PIPE)
  child.stdin.write(script.encode());child.stdin.close()
  for line in iter(child.stderr.readline,b''):
   logs.write(line);logs.flush();print(line.decode(errors='replace').rstrip(),flush=True)
  code=child.wait()
 if code:raise RuntimeError('Snapshot failed; partial source is not a complete export. Inspect progress categories.')
 # Prepend the required typed manifest locally, after checking source EOF/counts.
 with gzip.open(partial,'rt',encoding='utf-8') as data:
  start=json.loads(next(data));end=None
  for line in data:
   if line.startswith('{"_kind": "end"'):end=json.loads(line)
  if not end:raise RuntimeError('Incomplete source snapshot')
 manifest={'Version':'analytics-research-export-v1','Scope':start['Scope'],'AsOfUtc':start['AsOfUtc'],'VisibilityUtc':start['VisibilityUtc'],'HistoryStartUtc':start['HistoryStartUtc'],'CarryStartUtc':start['CarryStartUtc'],'Games':end['Games'],'Pages':math.ceil(end['Games']/10),'Observations':end['Observations'],'CatalogPlan':[],'ObservationPlan':[]}
 with gzip.open(partial,'rt',encoding='utf-8') as data,gzip.open(a.output,'wt',encoding='utf-8',compresslevel=1) as target:
  target.write(json.dumps(manifest)+'\n');next(data)
  for line in data:
   if not line.startswith('{"_kind": "end"'):target.write(line)
 partial.unlink()
 a.output.with_suffix('.manifest.json').write_text(json.dumps({'summary':manifest,'sourcePerformance':end,'sourceBytes':a.output.stat().st_size},indent=2)+'\n')
 print(json.dumps({'complete':True,'output':str(a.output),'games':end['Games'],'observations':end['Observations'],'compressedBytes':a.output.stat().st_size}),flush=True)
if __name__=='__main__':main()
