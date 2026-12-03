"""Read-only compact projection after cost assessment, one RR snapshot, bounded cursor FETCH.
Uses existing TASK105 source predicates; never installs or changes server applications.
"""
import argparse,gzip,json,re,subprocess
from pathlib import Path
import importlib.util
_spec=importlib.util.spec_from_file_location('bounded_source',Path(__file__).with_name('Collect-AnalyticsVpsSnapshot.py'))
_module=importlib.util.module_from_spec(_spec);_spec.loader.exec_module(_module)
REMOTE=_module.REMOTE


def remote_source(req):
    begin=REMOTE.index(" while True:\n  page=query('FETCH FORWARD 10 FROM analytics_catalog;')")
    row_begin=REMOTE.index('   row=json.loads(raw);c=lambda')
    row_end=REMOTE.index("   obs=sqlparams(req['observation'],ident)")
    normalize=REMOTE[row_begin:row_end]
    loop=""" ids=[]
 while True:
  page=query('FETCH FORWARD 10 FROM analytics_catalog;')
  if not page:break
  for raw in page:
NORMALIZE
   ids.append(ident);games+=1
   if games>100000:raise RuntimeError('catalog_capacity_exceeded')
   emit(json.dumps({'_kind':'game','game':game},ensure_ascii=False))
  if games%100==0:progress(phase='metadata',games=games,elapsedSeconds=round(time.monotonic()-started,1))
 progress(phase='history_start',games=games,elapsedSeconds=round(time.monotonic()-started,1))
 where=sqlparams(req['observation']).split('WHERE ',1)[1].split('ORDER BY ',1)[0]
 where=where.replace('universe_id=@id','universe_id=ANY(ARRAY['+','.join(str(v) for v in ids)+']::bigint[])')
 query("SET LOCAL enable_indexscan=off;SET LOCAL enable_indexonlyscan=off;SET LOCAL statement_timeout='8s';")
 select="SELECT json_build_array(id,universe_id,observed_at_utc,metric_key,value,unit_scale,persisted_at_utc,adapter_version)::text FROM game_observations WHERE "+where
 blocks=int(query("SELECT ceil(pg_relation_size('game_observations')/current_setting('block_size')::numeric)::bigint;")[0])
 # Physical TID ranges cap each statement to 8MiB of heap pages, avoiding both random seeks and an unbounded startup scan.
 def ranged(lo,hi):return select+" AND ctid >= '("+str(lo)+",0)'::tid AND ctid < '("+str(hi)+",0)'::tid"
 plan=query('EXPLAIN(FORMAT JSON) '+ranged(0,1024)+';')
 parsed=json.loads(''.join(plan))
 if parsed[0]['Plan']['Node Type']!='Tid Range Scan':raise RuntimeError('bounded_tid_range_plan_required')
 progress(phase='history_plan',node='Tid Range Scan',heapBlocks=blocks,blockSize=8192,blocksPerStatement=1024)
 batches=0
 for block in range(0,blocks,1024):
  tick=time.monotonic();page=query(ranged(block,min(block+1024,blocks))+';');elapsed=time.monotonic()-tick
  batches+=1;longest=max(longest,elapsed)
  for raw in page:out.write((raw+'\\n').encode())
  out.flush()
  observations+=len(page)
  if observations>12000000:raise RuntimeError('global_observation_capacity_exceeded')
  if batches%50==0:
   progress(phase='history',games=games,observations=observations,batches=batches,heapBlocksDone=min(block+1024,blocks),heapBlocks=blocks,elapsedSeconds=round(time.monotonic()-started,1),lastFetchSeconds=round(elapsed,3),load1m=os.getloadavg()[0])
   if os.getloadavg()[0]>1.5:time.sleep(3)
  if time.monotonic()-started>1500:raise RuntimeError('snapshot_deadline_exceeded')
  time.sleep(.015)
 query('ROLLBACK;')
 emit(json.dumps({'_kind':'end','Games':games,'Observations':observations,'ElapsedSeconds':round(time.monotonic()-started,3),'LongestFetchSeconds':round(longest,3),'Batches':batches}))
 progress(complete=True,games=games,observations=observations,elapsedSeconds=round(time.monotonic()-started,1))
""".replace('NORMALIZE',normalize.rstrip())
    tail=REMOTE[REMOTE.index('except Exception as error:'):]
    return (REMOTE[:begin]+loop+tail).replace('REQUEST',repr(req))

def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--key',type=Path,required=True);p.add_argument('--output',type=Path,required=True);args=p.parse_args()
 if args.output.exists():raise RuntimeError('Source already exists; no overwrite permitted')
 source=Path('src/Roblox.Trends.Infrastructure.Persistence/PostgresAnalyticsResearchReader.cs').read_text(encoding='utf-8-sig')
 sql=lambda name:re.search('private const string '+name+r' = """\n(.*?)\n        """;',source,re.S).group(1)
 req={'catalog':sql('CatalogSql'),'observation':sql('ObservationSql'),'qualification':'roblox-qualification-v1-experimental','carry':15,'pilot':0}
 script=remote_source(req);compile(script,'remote-readonly-compact','exec')
 args.output.parent.mkdir(parents=True,exist_ok=True);partial=args.output.with_suffix(args.output.suffix+'.partial');log=args.output.with_suffix('.progress.jsonl')
 cmd=['ssh','-i',str(args.key),'-o','BatchMode=yes','-o','IdentitiesOnly=yes','-o','StrictHostKeyChecking=yes','-o','ConnectTimeout=10','-o','ServerAliveInterval=15','root@168.113.171.225','python3 -B -']
 with partial.open('wb') as target,log.open('wb') as logs:
  child=subprocess.Popen(cmd,stdin=subprocess.PIPE,stdout=target,stderr=subprocess.PIPE)
  child.stdin.write(script.encode());child.stdin.close()
  for line in iter(child.stderr.readline,b''):
   logs.write(line);logs.flush();print(line.decode(errors='replace').rstrip(),flush=True)
  code=child.wait()
 if code:raise RuntimeError('Read-only source incomplete; no complete snapshot published')
 end=None;start=None
 with gzip.open(partial,'rt',encoding='utf-8') as data:
  for line in data:
   if line.startswith('{"_kind": "start"'):start=json.loads(line)
   if line.startswith('{"_kind": "end"'):end=json.loads(line)
 if start is None or end is None:raise RuntimeError('Snapshot missing start/end')
 partial.rename(args.output)
 args.output.with_suffix('.manifest.json').write_text(json.dumps({'start':start,'end':end,'compressedBytes':args.output.stat().st_size},indent=2)+'\n')
 print(json.dumps({'complete':True,'output':str(args.output),'games':end['Games'],'observations':end['Observations'],'compressedBytes':args.output.stat().st_size}))
if __name__=='__main__':main()
