#!/usr/bin/env python3
"""Offline TASK 118/111 pilot for the TASK 113 thematic CSV. No network or production writes.
SQLite sizes are measurements of this prototype, NOT PostgreSQL capacity estimates.
"""
import argparse
import bisect
import collections
from contextlib import closing
import csv
import dataclasses
import datetime as dt
import itertools
import json
from pathlib import Path
import sqlite3
import time

SECOND = 1_000_000
HOUR = 3600 * SECOND
CARRY = 15 * 60 * SECOND
EPOCH = dt.datetime(1970, 1, 1, tzinfo=dt.timezone.utc)
METRICS = {'ccu': 'concurrent_players', 'visits': 'count', 'favorites': 'count'}
CONTEXT = ('UniverseId', 'GameName', 'MatchedThemes', 'SelectionProvenance', 'AsOfUtc')
FIELDS = set(CONTEXT) | {'ObservedAtUtc', 'MetricKey', 'Value', 'UnitScale', 'DataQuality',
                         'PersistedAtUtc', 'AdapterVersion', 'ObservationId'}


def micros(stamp):
    if not stamp.endswith('Z'):
        raise ValueError('UTC Z timestamp required')
    fraction = stamp.split('.')[-1][:-1] if '.' in stamp else ''
    if len(fraction) > 6 and any(c != '0' for c in fraction[6:]):
        raise ValueError('Sub-microsecond timestamps not supported')
    delta = dt.datetime.fromisoformat(stamp[:-1] + '+00:00') - EPOCH
    return (delta.days * 86400 + delta.seconds) * SECOND + delta.microseconds


def groups(points):
    result = collections.defaultdict(set)
    for stamp, value in points:
        result[stamp].add(value)
    return sorted(result.items())


@dataclasses.dataclass(frozen=True)
class Ccu:
    start: int
    end: int
    area: int
    covered: int
    parts: tuple
    leading_gap: int
    trailing_gap: int
    longest_gap: int
    first: int | None
    last: int | None
    count: int
    peak: int | None
    minimum: int | None
    conflict: bool
    invalid: bool

    def reason(self):
        duration = self.end - self.start
        if self.conflict: return 'conflicting_observations'
        if self.invalid: return 'invalid_observation'
        if not self.covered: return 'no_coverage'
        if self.end - self.last > CARRY: return 'latest_stale'
        if self.covered * 100 < duration * 85: return 'insufficient_coverage'
        if any(c * 400 < duration * 85 for c in self.parts):
            return 'insufficient_part_coverage'
        return None


def ccu_window(points, times, start, end):
    """TASK 106-like bounded carry on half-open UTC window; exact integer area."""
    if end <= start or (end - start) % 4:
        raise ValueError('Invalid fixed window')
    area = covered = longest = count = 0
    parts = [0] * 4
    cursor = start
    leading = end - start
    first = last = peak = minimum = None
    conflict = invalid = False
    quarter = (end - start) // 4
    lo = bisect.bisect_left(times, start - CARRY)
    hi = bisect.bisect_left(times, end)
    for i in range(lo, hi):
        stamp, values = points[i]
        left = max(start, stamp)
        right = min(end, stamp + CARRY, times[i+1] if i+1 < hi else end)
        if right <= left: continue
        if len(values) != 1 or min(values) < 0:
            conflict |= len(values) != 1
            invalid |= min(values) < 0
            continue
        value = next(iter(values))
        if first is None: first, leading = stamp, left - start
        last = stamp
        count += 1
        longest = max(longest, left - cursor)
        cursor = right
        span = right - left
        area += span * value
        covered += span
        for k in range(4):
            parts[k] += max(0, min(right, start+(k+1)*quarter) - max(left, start+k*quarter))
        if stamp >= start:
            peak = value if peak is None else max(peak, value)
            minimum = value if minimum is None else min(minimum, value)
    tail = end - cursor
    return Ccu(start, end, area, covered, tuple(parts), leading, tail,
               max(longest, tail), first, last, count, peak, minimum, conflict, invalid)


def merge_six(hours):
    if len(hours) != 6 or any(h.end-h.start != HOUR for h in hours) or any(
            a.end != b.start for a, b in zip(hours, hours[1:])) or hours[0].start % (6*HOUR):
        raise ValueError('Six contiguous UTC-aligned hourly buckets required')
    leading = trailing = longest = count = 0
    first = last = None
    for h in hours:
        longest = max(longest, trailing+h.leading_gap, h.longest_gap)
        if first is None: leading += h.leading_gap
        if h.covered:
            first = h.first if first is None else first
            count += h.count - int(last is not None and last == h.first)
            last = h.last
            trailing = h.trailing_gap
        else:
            trailing += HOUR
    sub = [v for h in hours for v in h.parts]
    peaks = [h.peak for h in hours if h.peak is not None]
    minima = [h.minimum for h in hours if h.minimum is not None]
    return Ccu(hours[0].start, hours[-1].end, sum(h.area for h in hours),
               sum(h.covered for h in hours), tuple(sum(sub[i:i+6]) for i in range(0,24,6)),
               leading, trailing, longest, first, last, count, max(peaks, default=None),
               min(minima, default=None), any(h.conflict for h in hours), any(h.invalid for h in hours))


def counter_window(points, times, start, end, counter=True):
    """Actual endpoints; Visits exact-edge policy, no fabricated delta. Favorites is a gauge."""
    data = points[bisect.bisect_left(times,start):bisect.bisect_right(times,end)]
    conflict = any(len(v)!=1 for _,v in data)
    invalid = any(min(v)<0 for _,v in data)
    clean = [(t,next(iter(v))) for t,v in data if len(v)==1 and min(v)>=0]
    reset = counter and any(b[1]<a[1] for a,b in zip(clean,clean[1:]))
    gap = max((b[0]-a[0] for a,b in zip(data,data[1:])), default=0)
    first = clean[0] if clean else (None,None)
    last = clean[-1] if clean else (None,None)
    reason = ('conflicting_observations' if conflict else 'invalid_observation' if invalid else
              'boundary_observation_missing' if len(clean)<2 or first[0]!=start or last[0]!=end else None)
    if reason is None:
        for a,b in zip(clean,clean[1:]):
            if counter and b[1]<a[1]: reason='counter_reset'; break
            if b[0]-a[0]>CARRY: reason='interior_gap'; break
    return dict(first_at=first[0], first_value=first[1], last_at=last[0], last_value=last[1],
                count=len(data), max_gap_us=gap, conflict=conflict, invalid=invalid, reset=bool(reset),
                delta=last[1]-first[1] if counter and reason is None else None,
                reason=reason, minimum=min((v for _,v in clean),default=None),
                maximum=max((v for _,v in clean),default=None))


def prepare(db, compact):
    db.execute('CREATE TABLE context(id INTEGER PRIMARY KEY, universe TEXT, name TEXT, themes TEXT, provenance TEXT, asof TEXT)')
    if compact:
        cols = ','.join(f'{m}_value INTEGER,{m}_persisted TEXT,{m}_id TEXT' for m in METRICS)
        db.execute(f'CREATE TABLE samples(context_id INTEGER, observed TEXT, adapter TEXT, quality TEXT, ordinal INTEGER,{cols}, PRIMARY KEY(context_id,observed,adapter,quality,ordinal))')
    else:
        db.execute('CREATE TABLE observations(context_id INTEGER, observed TEXT, adapter TEXT, quality TEXT, metric TEXT, value INTEGER, persisted TEXT, id TEXT PRIMARY KEY, unit TEXT)')
        db.execute('CREATE INDEX observations_history ON observations(context_id, observed, metric)')


def normalized(r, context_id):
    metric = r['MetricKey']
    if metric not in METRICS or r['UnitScale'] != METRICS[metric] or r['DataQuality'] != 'observed':
        raise ValueError('Only comparable observed CCU/Visits/Favorites allowed')
    value = int(r['Value'])
    if str(value) != r['Value'] or not -(2**63) <= value < 2**63:
        raise ValueError('Noncanonical or out-of-range integer')
    if micros(r['ObservedAtUtc']) > micros(r['AsOfUtc']) or micros(r['PersistedAtUtc']) > micros(r['AsOfUtc']):
        raise ValueError('Future observation or persistence timestamp')
    if not r['ObservationId']: raise ValueError('Missing observation ID')
    return (context_id,r['ObservedAtUtc'],r['AdapterVersion'],r['DataQuality'],metric,value,
            r['PersistedAtUtc'],r['ObservationId'],r['UnitScale'])


def run(source, output):
    started=time.monotonic()
    output.mkdir(parents=True,exist_ok=False)
    rawpath, widepath, rollpath=(output/n for n in ('raw.sqlite','compact.sqlite','rollups.sqlite'))
    stats=collections.Counter(); contexts={}; seen=set(); snapshot=None
    with closing(sqlite3.connect(rawpath)) as raw, closing(sqlite3.connect(widepath)) as wide, closing(sqlite3.connect(rollpath)) as roll:
        prepare(raw,False); prepare(wide,True)
        roll.execute('CREATE TABLE rollups(universe TEXT, start_us INTEGER, hours INTEGER, area INTEGER, covered_us INTEGER, q1 INTEGER,q2 INTEGER,q3 INTEGER,q4 INTEGER, leading_gap_us INTEGER,trailing_gap_us INTEGER,longest_gap_us INTEGER,first_us INTEGER,last_us INTEGER,sample_count INTEGER,peak INTEGER,minimum INTEGER,conflict INTEGER,invalid INTEGER,ccu_reason TEXT,visits_json TEXT,favorites_json TEXT,PRIMARY KEY(universe,start_us,hours))')
        def save_roll(uid, h, histories):
            visits=counter_window(*histories['visits'],h.start,h.end)
            favorites=counter_window(*histories['favorites'],h.start,h.end,counter=False)
            roll.execute('INSERT INTO rollups VALUES ('+','.join(['?']*22)+')',
                (uid,h.start,(h.end-h.start)//HOUR,h.area,h.covered,*h.parts,h.leading_gap,h.trailing_gap,h.longest_gap,h.first,h.last,h.count,h.peak,h.minimum,h.conflict,h.invalid,h.reason(),json.dumps(visits,separators=(',',':')),json.dumps(favorites,separators=(',',':'))))
            stats[f'rollups_{(h.end-h.start)//HOUR}h']+=1
            stats[f'complete_ccu_{(h.end-h.start)//HOUR}h']+=h.reason() is None
            stats[f'complete_visits_{(h.end-h.start)//HOUR}h']+=visits['reason'] is None
        with source.open(encoding='utf-8-sig',newline='') as f:
            reader=csv.DictReader(f)
            if set(reader.fieldnames or [])!=FIELDS or len(reader.fieldnames or [])!=len(FIELDS): raise ValueError('Unexpected CSV columns')
            for uid, game in itertools.groupby(reader,key=lambda r:r['UniverseId']):
                if uid in seen or int(uid)<=0: raise ValueError('Input must be grouped by positive UniverseId')
                seen.add(uid); rows=[]; ids=set(); points=collections.defaultdict(list); packed=collections.defaultdict(lambda:collections.defaultdict(list))
                for r in game:
                    if snapshot is None: snapshot=r['AsOfUtc']
                    if snapshot!=r['AsOfUtc']: raise ValueError('Mixed as-of snapshots')
                    context=tuple(r[k] for k in CONTEXT)
                    if context not in contexts:
                        contexts[context]=len(contexts)+1
                        for db in (raw,wide): db.execute('INSERT INTO context VALUES (?,?,?,?,?,?)',(contexts[context],*context))
                    cid=contexts[context]; ids.add(cid)
                    item=normalized(r,cid); rows.append(item)
                    packed[item[:4]][item[4]].append(item[5:8])
                    points[item[4]].append((micros(item[1]),item[5]))
                    stats['raw_'+item[4]]+=1
                raw.executemany('INSERT INTO observations VALUES (?,?,?,?,?,?,?,?,?)',rows)
                inserts=[]
                for key, metrics in packed.items():
                    for values in metrics.values(): values.sort(key=lambda t:(t[1],t[2]))
                    for i in range(max(map(len,metrics.values()))):
                        flat=[]
                        for m in METRICS:
                            values=metrics.get(m,[]); flat.extend(values[i] if i<len(values) else (None,None,None))
                        inserts.append((*key,i,*flat))
                wide.executemany('INSERT INTO samples VALUES ('+','.join(['?']*14)+')',inserts)
                restored=[]
                for cid in ids:
                    for s in wide.execute('SELECT * FROM samples WHERE context_id=?',(cid,)):
                        for i,m in enumerate(METRICS):
                            v,p,oid=s[5+i*3:8+i*3]
                            if oid is not None: restored.append((*s[:4],m,v,p,oid,METRICS[m]))
                    if raw.execute('SELECT * FROM context WHERE id=?',(cid,)).fetchone()!=wide.execute('SELECT * FROM context WHERE id=?',(cid,)).fetchone():
                        raise AssertionError('Context mismatch')
                if collections.Counter(rows)!=collections.Counter(restored): raise AssertionError('Round-trip mismatch')
                stats['raw_rows']+=len(rows); stats['compact_rows']+=len(inserts); stats['roundtrip_rows']+=len(restored)
                histories={m:(g,[t for t,_ in g]) for m in METRICS for g in [groups(points[m])]}
                if not histories['ccu'][0]: continue
                start=histories['ccu'][1][0]//HOUR*HOUR; end=micros(snapshot)//HOUR*HOUR
                hours=[]
                for t in range(start,end,HOUR):
                    h=ccu_window(*histories['ccu'],t,t+HOUR); save_roll(uid,h,histories)
                    if t%(6*HOUR)==0: hours=[]
                    if hours or t%(6*HOUR)==0: hours.append(h)
                    if len(hours)==6:
                        merged=merge_six(hours)
                        direct=ccu_window(*histories['ccu'],merged.start,merged.end)
                        if merged!=direct: raise AssertionError(f'CCU merge mismatch {uid} {merged.start}')
                        save_roll(uid,merged,histories); stats['six_hour_parity']+=1; hours=[]
        if not seen: raise ValueError('Empty CSV')
        for db in (raw,wide,roll):
            db.execute('CREATE TABLE pilot_metadata(key TEXT PRIMARY KEY,value TEXT NOT NULL)')
            db.executemany('INSERT INTO pilot_metadata VALUES (?,?)',[
                ('version','compact-history-offline-v1'),('as_of',snapshot),('time_unit','UTC microseconds'),
                ('maximum_carry_minutes','15'),('minimum_coverage','0.85'),('coverage_parts','4'),
                ('minimum_part_coverage','0.85'),('scope','research CSV only; expiry/provenance incomplete; not production')])
            db.commit()
            if db.execute('PRAGMA integrity_check').fetchone()!=('ok',): raise AssertionError('SQLite integrity check failed')
    result=dict(kind='offline_sqlite_pilot_not_postgres_benchmark',as_of=snapshot,games=len(seen),**stats,
                raw_bytes=rawpath.stat().st_size,compact_bytes=widepath.stat().st_size,rollup_bytes=rollpath.stat().st_size,
                elapsed_seconds=round(time.monotonic()-started,3))
    (output/'summary.json').write_text(json.dumps(result,indent=2)+'\n',encoding='utf-8')
    return result


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--input',required=True,type=Path)
    parser.add_argument('--output-dir',required=True,type=Path,help='Must not already exist. Local disk only.')
    args=parser.parse_args(); print(json.dumps(run(args.input,args.output_dir),indent=2))


if __name__=='__main__': main()
