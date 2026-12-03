#!/usr/bin/env python3
"""Build a binary-only catalog read overlay above exact Universe scan97. No VPS calls."""


import argparse
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import re
import tarfile
import textwrap




BASELINE_SHA = '65b482c90890165c02fdeccf85729b40015905b655bd70503ac2516b5567191d'
BOOTSTRAP_ID = '80f33780b873c961'
BOOTSTRAP_SHA = '0200e9b3692b5a611a2d2d1c9d756284b6186cd91a4eb61f70d1b53413a51241'
PREDECESSOR_ID = 'cfd79bce0ad0fa74'
PREDECESSOR_SHA = '84194480f07988d732ef5e989c1450eae9077cf3e97ad2c357903de6550bc653'
MIGRATION_ID = '20261024020000_UniverseCandidateLifecycle'
MIGRATION_PATH = 'db/universe-scan.sql'
MAXIMUM_FILE_BYTES = 32 * 1024 * 1024
MAXIMUM_OVERLAY_BYTES = 128 * 1024 * 1024
MAXIMUM_ARCHIVE_BYTES = 64 * 1024 * 1024

UNIVERSE_ID = '2d12b21e3136636a'
UNIVERSE_SHA = '89352754fd0c862d7b80f4812ab70ace86fc7fa3693a9ebca59cbeb6c6ca4401'



def digest(content):
    return hashlib.sha256(content).hexdigest()


def allowed(name):
    return bool(re.fullmatch(r'(api|worker)/Roblox[A-Za-z0-9.]*\.(dll|deps\.json|runtimeconfig\.json)', name))


def regular(path):
    if path.is_symlink() or not path.is_file() or any(parent.is_symlink() for parent in path.parents):
        raise RuntimeError('Expected a regular file without symlink ancestors: ' + str(path))
    return path.read_bytes()


def members(archive):
    result = {}
    for member in archive.getmembers():
        name = member.name
        if (not name or '\\' in name or name.startswith('/') or '//' in name
            or any(part in ('.', '..') for part in name.split('/'))
            or str(PurePosixPath(name)) != name or name in result
            or not (member.isfile() or member.isdir()) or member.size > 256 * 1024 * 1024):
            raise RuntimeError('Unsafe or duplicate archive member: ' + name)
        result[name] = member
    return result


def read_member(archive, inventory, name, maximum=MAXIMUM_OVERLAY_BYTES):
    member = inventory.get(name)
    if member is None or not member.isfile() or not 0 <= member.size <= maximum:
        raise RuntimeError('Missing or oversized archive input: ' + name)
    return archive.extractfile(member).read()


def read_baseline(path):
    if digest(regular(path)) != BASELINE_SHA:
        raise RuntimeError('Original server archive SHA256 does not match.')
    with tarfile.open(path, 'r:gz') as archive:
        inventory = members(archive)
        package = json.loads(read_member(archive, inventory, 'package-manifest.json', 16 * 1024 * 1024))
        if (package.get('runtimeFrameworkVersion'), package.get('contractsVersion'), package.get('migrationCount')) != ('10.0.13', '1.1.0', 23):
            raise RuntimeError('Unexpected baseline runtime, Contracts or schema.')
        sql = read_member(archive, inventory, 'db/deploy.sql')
        files = {name[4:]: read_member(archive, inventory, name)
                 for name, member in inventory.items()
                 if member.isfile() and name.startswith(('app/api/', 'app/worker/'))}
    return package, sql, files


def apply_predecessor(path, expected_id, expected_sha, files, label):
    if digest(regular(path)) != expected_sha:
        raise RuntimeError(label + ' predecessor archive SHA256 does not match.')
    with tarfile.open(path, 'r:gz') as archive:
        inventory = members(archive)
        previous = json.loads(read_member(archive, inventory, 'manifest.json', 2 * 1024 * 1024))
        identity = dict(previous)
        if (identity.pop('updateId', None) != expected_id
            or digest(json.dumps(identity, sort_keys=True).encode())[:16] != expected_id):
            raise RuntimeError(label + ' predecessor update identity differs.')
        if label == 'Task 92' and previous.get('predecessorUpdateId') != BOOTSTRAP_ID:
            raise RuntimeError('Task 92 predecessor chain differs.')
        if (previous.get('format'), previous.get('baselineArchiveSha256'), previous.get('runtime'),
            previous.get('contracts'), previous.get('migrationCount')) != (1, BASELINE_SHA, '10.0.13', '1.1.0', 23):
            raise RuntimeError(label + ' predecessor compatibility differs.')
        expected = {name: digest(content) for name, content in files.items() if not name.endswith('.pdb')}
        if previous.get('baselineFiles') != expected:
            raise RuntimeError(label + ' predecessor baseline inventory differs.')
        entries = previous.get('files', [])
        if not 1 <= len(entries) <= 48 or len({item['path'] for item in entries}) != len(entries):
            raise RuntimeError(label + ' invalid predecessor file count.')
        for item in entries:
            name = item['path']
            if name not in files or not allowed(name) or name.endswith('/Roblox.Trends.Contracts.dll'):
                raise RuntimeError(label + ' invalid predecessor path: ' + name)
            content = read_member(archive, inventory, 'payload/' + name, MAXIMUM_FILE_BYTES)
            if (digest(files[name]) != item['oldSha256'] or digest(content) != item['newSha256']
                or len(content) != item['bytes']):
                raise RuntimeError(label + ' predecessor payload differs: ' + name)
            files[name] = content


def published_files(stage):
    app = stage / 'app' if (stage / 'app').is_dir() else stage
    if app.is_symlink() or any(parent.is_symlink() for parent in app.parents):
        raise RuntimeError('Publish root has a symlink ancestor.')
    result = {}
    for role in ('api', 'worker'):
        directory = app / role
        if not directory.is_dir() or directory.is_symlink():
            raise RuntimeError('Missing or symlinked publish role: ' + role)
        for path in directory.rglob('*'):
            if path.is_symlink():
                raise RuntimeError('Publish contains a symlink.')
            if path.is_file():
                result[path.relative_to(app).as_posix()] = regular(path)
    return app, result


def compatible_contracts(package, repository):
    inputs = [item for item in package.get('sourceFiles', [])
              if item['path'].startswith('src/Roblox.Trends.Contracts/')]
    recorded = {item['path'] for item in inputs}
    actual = {path.relative_to(repository).as_posix()
              for path in (repository / 'src/Roblox.Trends.Contracts').rglob('*')
              if path.is_file() and path.suffix in ('.cs', '.csproj')
              and not {'bin', 'obj'}.intersection(path.relative_to(repository).parts)}
    if not inputs or recorded != actual:
        return False
    return all(digest(regular(repository / item['path'])) == item['sha256']
               for item in inputs + package.get('buildInputs', []))


def apply_universe(path, files, old_sql, previous_ids):
    if digest(regular(path)) != UNIVERSE_SHA:
        raise RuntimeError('Universe scan97 archive SHA256 differs.')
    with tarfile.open(path, 'r:gz') as archive:
        inventory = members(archive)
        manifest = json.loads(read_member(archive, inventory, 'manifest.json', 2 * 1024 * 1024))
        identity = dict(manifest)
        if (identity.pop('updateId', None) != UNIVERSE_ID
            or digest(json.dumps(identity, sort_keys=True).encode())[:16] != UNIVERSE_ID):
            raise RuntimeError('Universe scan97 manifest identity differs.')
        migration_ids = sorted(previous_ids + [MIGRATION_ID])
        if (manifest.get('format'), manifest.get('baselineArchiveSha256'), manifest.get('runtime'),
            manifest.get('contracts'), manifest.get('migrationCount'), manifest.get('predecessorUpdateId'),
            manifest.get('previousMigrationCount')) != (2, BASELINE_SHA, '10.0.13', '1.1.0', 24, PREDECESSOR_ID, 23):
            raise RuntimeError('Universe scan97 compatibility differs.')
        if manifest.get('previousMigrationIds') != previous_ids or manifest.get('migrationIds') != migration_ids:
            raise RuntimeError('Universe scan97 migration identities differ.')
        expected = {name: digest(content) for name, content in files.items() if not name.endswith('.pdb')}
        if manifest.get('baselineFiles') != expected:
            raise RuntimeError('Universe scan97 predecessor inventory differs.')
        entries = manifest.get('files', [])
        if not 1 <= len(entries) <= 48 or len({item['path'] for item in entries}) != len(entries):
            raise RuntimeError('Invalid Universe scan97 overlay inventory.')
        for item in entries:
            name = item['path']
            if name not in files or not allowed(name) or name.endswith('/Roblox.Trends.Contracts.dll'):
                raise RuntimeError('Invalid Universe scan97 application path.')
            payload = read_member(archive, inventory, 'payload/' + name, MAXIMUM_FILE_BYTES)
            if digest(files[name]) != item['oldSha256'] or digest(payload) != item['newSha256'] or len(payload) != item['bytes']:
                raise RuntimeError('Universe scan97 application checksum differs.')
            files[name] = payload
        migration = manifest.get('migrationSql', {})
        sql = read_member(archive, inventory, MIGRATION_PATH, 1024 * 1024)
        if (migration.get('id') != MIGRATION_ID or migration.get('path') != MIGRATION_PATH
            or digest(sql) != migration.get('sha256') or len(sql) != migration.get('bytes')):
            raise RuntimeError('Universe scan97 schema payload differs.')
    return migration_ids, old_sql.replace(b'\r\n', b'\n').rstrip() + b'\n\n' + sql.replace(b'\r\n', b'\n')


def build(baseline, bootstrap, statistics, predecessor, stage, output, repository):
    if output.exists() or output.is_symlink() or output.with_suffix(output.suffix + '.sha256').exists():
        raise RuntimeError('Output already exists; choose a new archive path.')
    if any(parent.is_symlink() for parent in output.parents):
        raise RuntimeError('Output has a symlink ancestor.')
    package, old_sql, original = read_baseline(baseline)
    apply_predecessor(bootstrap, BOOTSTRAP_ID, BOOTSTRAP_SHA, original, 'Task 91')
    apply_predecessor(statistics, PREDECESSOR_ID, PREDECESSOR_SHA, original, 'Task 92')
    old_ids = sorted(package.get('migrationIds', []))
    if len(old_ids) != 23 or len(set(old_ids)) != 23:
        raise RuntimeError('Invalid original migration identities.')
    migration_ids, predecessor_sql = apply_universe(predecessor, original, old_sql, old_ids)
    directory = repository / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations'
    current_ids = sorted(path.stem for path in directory.glob('*.cs')
                         if re.fullmatch(r'\d{14}_.+', path.stem) and not path.stem.endswith('.Designer'))
    sql = regular(stage / 'db/deploy.sql').replace(b'\r\n', b'\n')
    source_sql = regular(directory / 'deploy.sql').replace(b'\r\n', b'\n')
    if current_ids != migration_ids or sql != source_sql or sql.strip() != predecessor_sql.strip():
        raise RuntimeError('Catalog read update must preserve the exact existing schema SQL and migrations.')
    app, published = published_files(stage)
    old_paths = {name for name in original if not name.endswith('.pdb')}
    if old_paths != {name for name in published if not name.endswith('.pdb')}:
        raise RuntimeError('Publish file inventory changed; full package review required.')
    normalized_contracts = []
    for role in ('api', 'worker'):
        name = role + '/Roblox.Trends.Contracts.dll'
        if published.get(name) != original.get(name):
            if name not in published or not compatible_contracts(package, repository):
                raise RuntimeError('Contracts sources/build inputs changed; baseline DLL cannot be reused.')
            published[name] = original[name]
            normalized_contracts.append(name)
    entries, payload = [], {}
    for name in sorted(old_paths):
        old, new = original[name], published[name]
        if old == new:
            continue
        if not allowed(name) or name.endswith('/Roblox.Trends.Contracts.dll'):
            raise RuntimeError('Non-application or Contracts change rejected: ' + name)
        if name.endswith('.runtimeconfig.json') and json.loads(old) != json.loads(new):
            raise RuntimeError('Runtime configuration changed: ' + name)
        if name.endswith('.deps.json'):
            previous, current = json.loads(old), json.loads(new)
            def external(value):
                return {key: item for key, item in value['libraries'].items() if not key.startswith('Roblox')}
            if previous['runtimeTarget'] != current['runtimeTarget'] or external(previous) != external(current):
                raise RuntimeError('Framework/package dependencies changed: ' + name)
        if not 0 < len(new) <= MAXIMUM_FILE_BYTES:
            raise RuntimeError('Empty or oversized application file: ' + name)
        entries.append({'path': name, 'oldSha256': digest(old), 'newSha256': digest(new), 'bytes': len(new)})
        payload['payload/' + name] = new
    if not 1 <= len(entries) <= 48 or sum(len(content) for content in payload.values()) > MAXIMUM_OVERLAY_BYTES:
        raise RuntimeError('Expected 1..48 bounded application changes.')
    apply_script = regular(repository / 'scripts/Apply-VpsCatalogReadUpdate.py')
    if not 0 < len(apply_script) <= 1024 * 1024:
        raise RuntimeError('Missing or oversized application script.')
    manifest = {'format': 3, 'predecessorUpdateId': UNIVERSE_ID, 'baselineArchiveSha256': BASELINE_SHA,
                'runtime': '10.0.13', 'contracts': '1.1.0', 'migrationCount': 24, 'migrationIds': migration_ids,
                'files': entries, 'baselineFiles': {name: digest(original[name]) for name in sorted(old_paths)}}
    manifest['updateId'] = digest(json.dumps(manifest, sort_keys=True).encode())[:16]
    payload['manifest.json'] = (json.dumps(manifest, indent=2) + '\n').encode()
    payload['apply.py'] = apply_script
    for name in normalized_contracts:
        (app / name).write_bytes(original[name])
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open('xb') as destination:
        with tarfile.open(fileobj=destination, mode='w:gz') as archive:
            for name, content in sorted(payload.items()):
                member = tarfile.TarInfo(name)
                member.size, member.mode = len(content), 0o600
                archive.addfile(member, io.BytesIO(content))
    if output.stat().st_size > MAXIMUM_ARCHIVE_BYTES:
        output.unlink()
        raise RuntimeError('Compressed overlay exceeds launcher archive size limit.')
    checksum = digest(regular(output))
    with output.with_suffix(output.suffix + '.sha256').open('x', encoding='utf-8') as checksum_file:
        checksum_file.write(checksum + '  ' + output.name + '\n')
    print(json.dumps({'archive': str(output), 'sha256': checksum, 'bytes': output.stat().st_size,
                      'changedFiles': len(entries), 'updateId': manifest['updateId'],
                      'runtime': manifest['runtime'], 'contracts': manifest['contracts'], 'migrationCount': 24}))
    return manifest


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ('baseline', 'bootstrap', 'statistics', 'predecessor', 'stage', 'output'):
        parser.add_argument('--' + argument, type=Path, required=True)
    parser.add_argument('--repository', type=Path, default=Path(__file__).resolve().parent.parent)
    args = parser.parse_args()
    build(args.baseline, args.bootstrap, args.statistics, args.predecessor, args.stage, args.output, args.repository)
