import copy
import gzip
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('assembler', Path(__file__).with_name('Assemble-AnalyticsOfflineSnapshot.py'))
assembler = importlib.util.module_from_spec(spec)
spec.loader.exec_module(assembler)


class OfflineAssemblyTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        self.source, self.output = self.root / 'compact.gz', self.root / 'offline.gz'
        self.start = {'_kind': 'start', 'AsOfUtc': '2026-11-30T00:00:00Z',
                      'VisibilityUtc': '2026-11-30T00:00:00+00:00',
                      'HistoryStartUtc': '2026-11-16T00:00:00Z',
                      'CarryStartUtc': '2026-11-15T23:45:00Z', 'Scope': 'fixture'}
        self.game = {'_kind': 'game', 'game': {'UniverseId': 9007199254740993,
                     'Name': 'Exact\n😀', 'AcceptedLabels': ['theme:test'], 'CensusSources': ['fixture'],
                     'FirstSeenUtc': '2026-11-16T00:00:00+00:00'}}
        self.observation = ['00000000-0000-0000-0000-000000000001', 9007199254740993,
                            '2026-11-29T23:00:00+00:00', 'ccu', 9007199254740997,
                            'concurrent_players', '2026-11-29T23:01:00Z', 'fixture']

    def write(self, rows):
        with gzip.open(self.source, 'wt', encoding='utf-8') as target:
            for row in rows:
                target.write(json.dumps(row, ensure_ascii=False) + '\n')

    def fixture(self):
        return [self.start, self.game, self.observation, {'_kind': 'end', 'Games': 1, 'Observations': 1}]

    def rejected(self, rows):
        self.write(rows)
        with self.assertRaises((ValueError, assembler.sqlite3.IntegrityError, EOFError)):
            assembler.assemble(self.source, self.output)
        self.assertFalse(self.output.exists())
        self.assertEqual([], list(self.root.glob('.analytics-assemble-*')))

    def test_exact_large_numeric_ids_values_and_utc(self):
        self.write(self.fixture())
        result = assembler.assemble(self.source, self.output)
        with gzip.open(self.output, 'rt', encoding='utf-8') as source:
            summary, game = map(json.loads, source)
        self.assertEqual(result, summary)
        self.assertEqual(9007199254740993, game['UniverseId'])
        self.assertEqual(9007199254740997, game['Observations'][0]['Value'])
        self.assertEqual('2026-11-29T23:00:00Z', game['Observations'][0]['ObservedAtUtc'])
        self.assertEqual('observed', game['Observations'][0]['DataQuality'])
        self.assertEqual('Exact\n😀', game['Name'])

    def test_scientific_integer_json_preserves_exact_decimal(self):
        row = assembler.parse_line(b'[1,9007199254740997.0,9.007199254740997e15]')
        self.assertEqual(9007199254740997, assembler.integer(row[1], 'value'))
        self.assertEqual(9007199254740997, assembler.integer(row[2], 'value'))

    def test_sorts_games_and_observations_and_preserves_missing_game(self):
        second = copy.deepcopy(self.game)
        second['game']['UniverseId'] = 1
        rows = self.fixture()
        rows.insert(2, second)
        rows[-1]['Games'] = 2
        self.write(rows)
        assembler.assemble(self.source, self.output)
        with gzip.open(self.output, 'rt', encoding='utf-8') as source:
            records = list(map(json.loads, source))
        self.assertEqual([1, 9007199254740993], [row['UniverseId'] for row in records[1:]])
        self.assertEqual([], records[1]['Observations'])

    def test_duplicate_observation_id_rejected_globally(self):
        rows = self.fixture()
        rows.insert(3, copy.deepcopy(self.observation))
        rows[-1]['Observations'] = 2
        self.rejected(rows)

    def test_duplicate_id_across_different_games_rejected(self):
        rows = self.fixture()
        other_game = copy.deepcopy(self.game)
        other_game['game']['UniverseId'] = 2
        other_observation = copy.deepcopy(self.observation)
        other_observation[1] = 2
        rows.insert(2, other_game)
        rows.insert(4, other_observation)
        rows[-1].update(Games=2, Observations=2)
        self.rejected(rows)

    def test_fractional_second_order_is_chronological(self):
        rows = self.fixture()
        later = copy.deepcopy(self.observation)
        later[0] = '00000000-0000-0000-0000-000000000002'
        later[2] = '2026-11-29T23:00:00.5Z'
        rows.insert(2, later)
        rows[-1]['Observations'] = 2
        self.write(rows)
        assembler.assemble(self.source, self.output)
        with gzip.open(self.output, 'rt', encoding='utf-8') as source:
            _, game = map(json.loads, source)
        self.assertEqual([self.observation[0], later[0]], [row['Id'] for row in game['Observations']])

    def test_duplicate_game_rejected(self):
        rows = self.fixture()
        rows.insert(2, self.game)
        self.rejected(rows)

    def test_missing_end_and_mismatched_counts_rejected(self):
        self.rejected(self.fixture()[:-1])
        rows = self.fixture()
        rows[-1]['Observations'] = 2
        self.rejected(rows)

    def test_unknown_universe_and_invalid_values_rejected(self):
        for position, value in ((1, 99), (4, -1), (4, .5), (5, 'count'), (6, '2026-12-01T00:00:00Z')):
            with self.subTest(position=position, value=value):
                rows = copy.deepcopy(self.fixture())
                rows[2][position] = value
                self.rejected(rows)

    def test_trailing_records_rejected(self):
        self.rejected(self.fixture() + [self.game])

    def test_truncated_gzip_rejected_without_output(self):
        self.write(self.fixture())
        self.source.write_bytes(self.source.read_bytes()[:-7])
        with self.assertRaises(EOFError):
            assembler.assemble(self.source, self.output)
        self.assertFalse(self.output.exists())

    def test_capacities_fail_closed(self):
        for name in ('MAX_GAMES', 'MAX_OBSERVATIONS', 'MAX_PER_GAME'):
            with self.subTest(capacity=name), patch.object(assembler, name, 0):
                self.rejected(self.fixture())

    def test_existing_destination_preserved(self):
        self.write(self.fixture())
        self.output.write_bytes(b'original')
        with self.assertRaises(ValueError):
            assembler.assemble(self.source, self.output)
        self.assertEqual(b'original', self.output.read_bytes())

    def test_nonutc_and_duplicate_json_keys_rejected(self):
        with self.assertRaises(ValueError):
            assembler.utc('2026-11-30T00:00:00+03:00')
        with self.assertRaises(ValueError):
            assembler.parse_line(b'{"id":1,"id":2}')
        with self.assertRaises(ValueError):
            assembler.integer(assembler.Decimal('1e1000000000'), 'Value')


if __name__ == '__main__':
    unittest.main()
