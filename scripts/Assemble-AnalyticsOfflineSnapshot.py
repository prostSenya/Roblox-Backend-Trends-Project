"""Assemble a compact read-only capture locally; no database or network access."""
import argparse
import datetime as dt
from decimal import Decimal
import gzip
import json
import math
import os
from pathlib import Path
import sqlite3
import tempfile
import uuid

MAX_GAMES = 100000
MAX_OBSERVATIONS = 12000000
MAX_PER_GAME = 50000
MAX_LINE_BYTES = 4 * 1024 * 1024
MAX_GAME_BYTES = 64 * 1024 * 1024
MAX_DECIMAL = 79228162514264337593543950335


def fail(message):
    raise ValueError(message)


def integer(value, name, minimum=0, maximum=MAX_DECIMAL):
    if isinstance(value, bool) or not isinstance(value, (int, Decimal)):
        fail(name + ' must be an exact integer')
    if isinstance(value, Decimal) and (not value.is_finite() or value != value.to_integral_value()):
        fail(name + ' must be an exact integer')
    if not minimum <= value <= maximum:
        fail(name + ' outside bounds')
    return int(value)


def utc(value):
    if not isinstance(value, str):
        fail('UTC timestamp required')
    parsed = dt.datetime.fromisoformat(value.replace('Z', '+00:00'))
    if parsed.tzinfo is None or parsed.utcoffset() != dt.timedelta(0):
        fail('UTC timestamp required')
    return parsed.isoformat().replace('+00:00', 'Z')


def normalize(value):
    if isinstance(value, Decimal):
        return integer(value, 'JSON decimal', -MAX_DECIMAL)
    if isinstance(value, dict):
        return {key: utc(item) if key.endswith('Utc') and item is not None else normalize(item)
                for key, item in value.items()}
    if isinstance(value, list):
        return [normalize(item) for item in value]
    return value


def encoded(value):
    return json.dumps(value, ensure_ascii=False, separators=(',', ':'), allow_nan=False)


def parse_line(raw):
    if len(raw) > MAX_LINE_BYTES:
        fail('Compact line exceeds capacity')
    def unique_object(pairs):
        result = {}
        for key, value in pairs:
            if key in result:
                fail('Duplicate JSON key')
            result[key] = value
        return result
    def invalid_constant(value):
        fail('Nonfinite JSON numeric value')
    return json.loads(raw, parse_float=Decimal, parse_constant=invalid_constant,
                      object_pairs_hook=unique_object)


def assemble(source, destination):
    source, destination = Path(source), Path(destination)
    if destination.exists():
        fail('Refusing to replace an existing snapshot')
    if source.resolve() == destination.resolve():
        fail('Input and output must differ')
    destination.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.analytics-assemble-', dir=destination.parent) as temporary:
        temporary = Path(temporary)
        database = sqlite3.connect(temporary / 'capture.sqlite')
        try:
            database.executescript('''PRAGMA journal_mode=OFF; PRAGMA synchronous=OFF;
                PRAGMA cache_size=-16384; PRAGMA temp_store=FILE;
                CREATE TABLE games(id INTEGER PRIMARY KEY, metadata TEXT NOT NULL, observations INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE observations(id TEXT NOT NULL, universe_id INTEGER NOT NULL, observed INTEGER NOT NULL, record TEXT NOT NULL);''')
            start, end = None, None
            games, observations = 0, 0
            with gzip.open(source, 'rb') as input_file:
                while True:
                    raw = input_file.readline(MAX_LINE_BYTES + 1)
                    if not raw:
                        break
                    if not raw.endswith(b'\n'):
                        fail('Truncated compact record')
                    row = parse_line(raw)
                    if start is None:
                        if not isinstance(row, dict) or row.get('_kind') != 'start':
                            fail('Missing compact start record')
                        start = row
                        for field in ('AsOfUtc', 'VisibilityUtc', 'HistoryStartUtc', 'CarryStartUtc'):
                            start[field] = utc(start[field])
                        if not isinstance(start.get('Scope'), str) or not start['Scope']:
                            fail('Missing snapshot scope')
                        moment = lambda field: dt.datetime.fromisoformat(start[field].replace('Z', '+00:00'))
                        asof, history, carry = moment('AsOfUtc'), moment('HistoryStartUtc'), moment('CarryStartUtc')
                        if history != asof - dt.timedelta(days=14) or not asof - dt.timedelta(days=15) <= carry <= history:
                            fail('Invalid compact historical bounds')
                        continue
                    if end is not None:
                        fail('Records after compact end')
                    if isinstance(row, dict) and row.get('_kind') == 'end':
                        end = row
                        continue
                    if isinstance(row, dict) and row.get('_kind') == 'game':
                        game = row.get('game')
                        if not isinstance(game, dict) or 'Observations' in game:
                            fail('Invalid compact game metadata')
                        ident = integer(game.get('UniverseId'), 'UniverseId', 1, 9223372036854775807)
                        game = normalize(game)
                        game['UniverseId'] = ident
                        database.execute('INSERT INTO games(id,metadata) VALUES (?,?)', (ident, encoded(game)))
                        games += 1
                        if games > MAX_GAMES:
                            fail('Game capacity exceeded')
                        continue
                    if not isinstance(row, list) or len(row) != 8:
                        fail('Unexpected compact record')
                    ident = integer(row[1], 'UniverseId', 1, 9223372036854775807)
                    observed, persisted = utc(row[2]), utc(row[6])
                    observed_at = dt.datetime.fromisoformat(observed.replace('Z', '+00:00'))
                    persisted_at = dt.datetime.fromisoformat(persisted.replace('Z', '+00:00'))
                    if not carry <= observed_at <= asof or persisted_at > asof:
                        fail('Observation outside as-of bounds')
                    if (row[3], row[5]) not in (('ccu', 'concurrent_players'), ('visits', 'count')):
                        fail('Noncomparable metric/unit')
                    value = integer(row[4], 'Value')
                    if not isinstance(row[0], str) or not isinstance(row[7], str):
                        fail('Invalid observation identity/version')
                    guid = str(uuid.UUID(row[0]))
                    updated = database.execute('UPDATE games SET observations=observations+1 WHERE id=? AND observations<?',
                                               (ident, MAX_PER_GAME))
                    if updated.rowcount != 1:
                        fail('Unknown game or per-game observation capacity exceeded')
                    observation = dict(zip(('Id', 'UniverseId', 'ObservedAtUtc', 'MetricKey', 'Value',
                                            'UnitScale', 'PersistedAtUtc', 'AdapterVersion'),
                                           (guid, ident, observed, row[3], value, row[5], persisted, row[7])))
                    observation['DataQuality'] = 'observed'
                    # A numeric UTC key sorts fractional and whole-second ISO timestamps identically.
                    order_key = ((observed_at.toordinal() * 86400 + observed_at.hour * 3600
                                  + observed_at.minute * 60 + observed_at.second) * 1000000 + observed_at.microsecond)
                    database.execute('INSERT INTO observations VALUES (?,?,?,?)', (guid, ident, order_key, encoded(observation)))
                    observations += 1
                    if observations > MAX_OBSERVATIONS:
                        fail('Global observation capacity exceeded')
            if start is None or end is None:
                fail('Missing compact start/end record')
            if integer(end.get('Games'), 'Games', 0, MAX_GAMES) != games or integer(end.get('Observations'), 'Observations', 0, MAX_OBSERVATIONS) != observations:
                fail('Compact completion counts differ')
            summary = {'Version': 'analytics-research-export-v1', 'Scope': start['Scope'],
                       **{key: start[key] for key in ('AsOfUtc', 'VisibilityUtc', 'HistoryStartUtc', 'CarryStartUtc')},
                       'Games': games, 'Pages': math.ceil(games / 100), 'Observations': observations,
                       'CatalogPlan': [], 'ObservationPlan': []}
            database.execute('CREATE UNIQUE INDEX observation_identity ON observations(id)')
            database.execute('CREATE INDEX observation_order ON observations(universe_id, observed, id)')
            output = temporary / 'assembled.jsonl.gz'
            with output.open('wb') as raw_output, gzip.GzipFile(fileobj=raw_output, mode='wb', compresslevel=1, mtime=0) as result:
                result.write((encoded(summary) + '\n').encode('utf-8'))
                for ident, metadata in database.execute('SELECT id,metadata FROM games ORDER BY id'):
                    prefix = metadata[:-1] + ',"Observations":['
                    size = len(prefix.encode('utf-8')) + 3
                    result.write(prefix.encode('utf-8'))
                    separator = ''
                    for record, in database.execute('SELECT record FROM observations WHERE universe_id=? ORDER BY observed,id', (ident,)):
                        fragment = (separator + record).encode('utf-8')
                        size += len(fragment)
                        if size > MAX_GAME_BYTES:
                            fail('Offline game record exceeds64MiB')
                        result.write(fragment)
                        separator = ','
                    result.write(b']}\n')
            if destination.exists():
                fail('Destination appeared during assembly')
            os.replace(output, destination)
            return summary
        finally:
            database.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    try:
        summary = assemble(args.source, args.destination)
        print(encoded({'complete': True, 'games': summary['Games'], 'observations': summary['Observations']}))
        return 0
    except Exception as error:
        print(encoded({'complete': False, 'errorCategory': type(error).__name__}), file=__import__('sys').stderr)
        return 1


if __name__ == '__main__':
    raise SystemExit(main())
