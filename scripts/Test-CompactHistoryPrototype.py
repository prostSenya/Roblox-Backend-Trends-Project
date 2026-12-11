#!/usr/bin/env python3
"""Standard-library tests for the offline storage prototype (not .NET/PG tests)."""
import csv
import importlib.util
import pathlib
import random
import sqlite3
import sys
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('compact_history', pathlib.Path(__file__).with_name('Prototype-CompactHistory.py'))
m = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = m
spec.loader.exec_module(m)
H = m.HOUR
M = 60*m.SECOND


def history(points):
    g=m.groups(points)
    return g,[t for t,_ in g]


def merge(points):
    g,t=history(points)
    return m.merge_six([m.ccu_window(g,t,h*H,(h+1)*H) for h in range(6)])


class RollupTests(unittest.TestCase):
    def test_constant_and_boundary(self):
        g,t=history([(i*5*M,100) for i in range(72)]+[(6*H,99999)])
        result=m.ccu_window(g,t,0,6*H)
        self.assertEqual(result.area,100*6*H)
        self.assertEqual(result.covered,6*H)
        self.assertEqual(result.peak,100)
        self.assertIsNone(result.reason())

    def test_weighted_not_mean_of_means(self):
        g,t=history([(0,100),(10*M,200)])
        result=m.ccu_window(g,t,0,H)
        self.assertEqual(result.area,100*10*M+200*15*M)
        self.assertEqual(result.covered,25*M)
        self.assertEqual(result.longest_gap,35*M)
        self.assertIsNotNone(result.reason())

    def test_conflict_blocks_carry(self):
        g,t=history([(0,100),(5*M,20),(5*M,30),(10*M,40)])
        result=m.ccu_window(g,t,0,H)
        self.assertEqual(result.covered,20*M)
        self.assertEqual(result.area,100*5*M+40*15*M)
        self.assertEqual(result.reason(),'conflicting_observations')

    def test_empty_and_zero_are_distinct(self):
        self.assertEqual(merge([]).reason(),'no_coverage')
        self.assertEqual(merge([]).longest_gap,6*H)
        zero=merge([(i*5*M,0) for i in range(72)])
        self.assertIsNone(zero.reason())
        self.assertEqual(zero.area,0)

    def test_carry_and_longest_gap_across_hours(self):
        points=[(-2*M,20),(58*M,50),(4*H+58*M,100)]
        merged=merge(points)
        self.assertEqual(merged,m.ccu_window(*history(points),0,6*H))
        self.assertEqual(merged.count,3)
        self.assertEqual(merged.longest_gap,4*H-15*M)

    def test_randomized_parity(self):
        rng=random.Random(118)
        for _ in range(200):
            points=[(rng.randrange(-15,360)*M,rng.randrange(-1,500)) for _ in range(rng.randrange(0,200))]
            self.assertEqual(merge(points),m.ccu_window(*history(points),0,6*H))

    def test_visits_exact_edges_and_reset(self):
        good=[(i*15*M,100+i) for i in range(5)]
        self.assertEqual(m.counter_window(*history(good),0,H)['delta'],4)
        self.assertIsNone(m.counter_window(*history(good[:-1]),0,H)['delta'])
        self.assertEqual(m.counter_window(*history(good[:-1]+[(H,1)]),0,H)['reason'],'counter_reset')
        self.assertEqual(m.counter_window(*history([(0,100),(H,200)]),0,H)['reason'],'interior_gap')

    def test_timestamp_precision(self):
        self.assertEqual(m.micros('1970-01-01T00:00:00.0000010Z'),1)
        with self.assertRaises(ValueError): m.micros('1970-01-01T00:00:00.0000011Z')

    def test_compact_roundtrip_missing_conflicting_and_favorites(self):
        with tempfile.TemporaryDirectory() as path:
            root=pathlib.Path(path); source=root/'input.csv'
            base={'UniverseId':'100','GameName':'Test','MatchedThemes':'test','SelectionProvenance':'keyword_heuristic:test',
                  'AsOfUtc':'2026-12-02T06:00:00Z','ObservedAtUtc':'2026-12-02T00:00:00Z',
                  'AdapterVersion':'test','DataQuality':'observed','PersistedAtUtc':'2026-12-02T00:00:01Z'}
            rows=[dict(base,MetricKey=k,Value=str(v),ObservationId=str(i),UnitScale=m.METRICS[k])
                  for i,(k,v) in enumerate([('ccu',100),('ccu',200),('visits',1000),('favorites',4)])]
            rows.append(dict(base,ObservedAtUtc='2026-12-02T00:10:00Z',PersistedAtUtc='2026-12-02T00:10:01Z',
                             MetricKey='visits',Value='1050',ObservationId='4',UnitScale='count'))
            with source.open('w',newline='',encoding='utf-8') as f:
                writer=csv.DictWriter(f,fieldnames=rows[0].keys()); writer.writeheader(); writer.writerows(rows)
            result=m.run(source,root/'out')
            self.assertEqual(result['raw_rows'],5)
            self.assertEqual(result['compact_rows'],3)
            self.assertEqual(result['roundtrip_rows'],5)
            self.assertEqual(result['raw_favorites'],1)
            with sqlite3.connect(root/'out'/'rollups.sqlite') as db:
                self.assertEqual(db.execute('SELECT ccu_reason FROM rollups WHERE hours=6').fetchone()[0],'conflicting_observations')
            with self.assertRaises(FileExistsError): m.run(source,root/'out')


if __name__=='__main__': unittest.main(verbosity=2)
