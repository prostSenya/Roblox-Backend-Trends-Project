import bisect
import collections
import datetime as dt
import gzip
import json
import math
import sys
import time

MIN = 60
STEP = 5 * MIN
WINDOW = 6 * 60 * MIN
CADENCES = [5, 15, 30, 60, 120, 360]
PATH = sys.argv[1]
COVERAGE = float(sys.argv[2]) if len(sys.argv) > 2 else .85
def epoch(stamp):
    return dt.datetime.fromisoformat(stamp).timestamp()

def historical_points(game):
    groups = {}
    conflicts = set()
    for item in game['Observations']:
        if item['MetricKey'] != 'ccu':
            continue
        when = epoch(item['ObservedAtUtc'])
        value = item['Value']
        if when in groups and groups[when] != value:
            conflicts.add(when)
        groups[when] = value
    return sorted((when,value) for when,value in groups.items() if when not in conflicts)

def replay(points, cadence, carry, start, end):
    selected = []
    last_bucket = -1
    for observed, value in points:
        bucket = int(observed // (cadence * MIN))
        if bucket != last_bucket:
            selected.append((observed, value))
            last_bucket = bucket
    if not selected:
        return [], set(), 0, 0, {}
    blocked_hours = 0
    lefts = []
    rights = []
    amounts = []
    durations = [0.]
    weighted = [0.]
    for index,(left,value) in enumerate(selected):
        right = min(left + carry * MIN, selected[index+1][0]) if index+1<len(selected) else left+carry*MIN
        duration = right - left
        lefts.append(left)
        rights.append(right)
        amounts.append(value)
        durations.append(durations[-1] + duration)
        weighted.append(weighted[-1]+duration*value)
    def accumulator(at):
        index = bisect.bisect_right(lefts, at) - 1
        if index < 0:
            return 0., 0.
        duration = min(at, rights[index]) - lefts[index]
        return durations[index] + duration, weighted[index] + duration*amounts[index]
    acc = [accumulator(when) for when in range(start-2*WINDOW,end+1,STEP)]
    shift = WINDOW//STEP
    signals = set()
    means = {}
    eligible = 0
    for i in range(2*shift, len(acc)):
        dc = acc[i][0]-acc[i-shift][0]
        dp = acc[i-shift][0]-acc[i-2*shift][0]
        if min(dc,dp) < COVERAGE * WINDOW:
            continue
        eligible += 1
        mc = (acc[i][1]-acc[i-shift][1])/dc
        mp = (acc[i-shift][1]-acc[i-2*shift][1])/dp
        means[i-2*shift] = mc
        if mc >= 10 and mc - mp >= 10 and mc >= 1.5*mp:
            signals.add(i-2*shift)
    transitions = sorted(t for t in signals if t-1 not in signals)
    return transitions, signals, eligible, sum(start <= p[0] <= end for p in selected), means

def pct(v,q): 
    return sorted(v)[math.ceil(len(v)*q)-1] if v else None

profiles = [(c,15) for c in CADENCES]+[(c,min(2*c,360)) for c in CADENCES if c>=15]
metrics = {key: collections.Counter() for key in profiles}
delays = {key:[] for key in profiles}
games = points_n = 0
snapshots = collections.Counter()
t0=time.monotonic()
with gzip.open(PATH,'rt',encoding='utf-8') as f:
    header=json.loads(next(f))
    asof=epoch(header['AsOfUtc'])
    end=int(asof//STEP)*STEP
    start=end-72*60*MIN
    for line in f:
        game=json.loads(line)
        games += 1
        snap=game.get('QualificationSnapshotUtc')
        if snap:
            snapped=dt.datetime.fromisoformat(snap)
            snapshots[snapped.date().isoformat()] += 1
        points=historical_points(game)
        points_n += len(points)
        anchor_profiles={key: replay(points,*key,start,end) for key in profiles}
        baseline, bsig, belig, _, baseline_means = anchor_profiles[(5,15)]
        ordered_bsig=sorted(bsig)
        # Exclude left-censored run. Require baseline run to sustain >=30 minutes.
        episodes=[t for t in baseline if t>0 and all(t+i in bsig for i in range(6))]
        for key,(detected,signals,eligible,sampled,means) in anchor_profiles.items():
            total=metrics[key]
            residuals = [mean - baseline_means[t] for t, mean in means.items() if t in baseline_means]
            total['pairedWindows'] += len(residuals)
            total['absoluteErrorSum'] += sum(map(abs, residuals))
            total['signedErrorSum'] += sum(residuals)
            total['eligible'] += eligible
            total['sampled'] += sampled
            total['episodes'] += len(episodes)
            for onset in episodes:
                # Replay success: active at onset or any signal within the remaining 15 min.
                if onset in signals:
                    total['within15'] += 1
                    delays[key].append(0)
                    continue
                i = bisect.bisect_left(detected,onset)
                if i < len(detected) and detected[i] <= onset+72:
                    latency=(detected[i]-onset)*5
                    delays[key].append(latency)
                    if latency <= 15:
                        total['within15'] += 1
                    total['within6h'] += 1
                else:
                    total['unmatched6h'] += 1
            total['episode_at_same_time'] += sum(t in signals for t in episodes)
            total['profile_positive_ticks'] += len(signals)
            total['nonoverlap_positive_ticks'] += len(signals-bsig)
        if games % 500 == 0:
            print('progress',games,round(time.monotonic()-t0,1),flush=True)
print('cohort',games,points_n,dt.datetime.fromtimestamp(start,dt.UTC).isoformat(),dt.datetime.fromtimestamp(end,dt.UTC).isoformat())
print('qualification_snapshot_dates',json.dumps(snapshots,sort_keys=True))
for key,t in metrics.items():
    n = t['pairedWindows']
    mae = t['absoluteErrorSum'] / n if n else None
    bias = t['signedErrorSum'] / n if n else None
    print(key, dict(t), 'paired_mae_ccu', mae, 'paired_bias_ccu', bias,
          'median_detection_delay_min', pct(delays[key], .5), 'p95_detection_delay_min', pct(delays[key], .95))
print('seconds',round(time.monotonic()-t0,1))
