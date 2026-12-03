#!/usr/bin/env python3
"""Build the verified Universe scan delta for the exact statistics92 V2 release.

This command only reads local inputs and produces an archive. It never contacts
the VPS. The only schema change is the separately hashed, additive migration24.
"""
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


def migration_payload(package, baseline_sql, stage, repository):
    old_ids = sorted(package.get('migrationIds', []))
    if (len(old_ids) != 23 or len(set(old_ids)) != 23
        or any(not re.fullmatch(r'\d{14}_[A-Za-z0-9_]+', item) for item in old_ids)):
        raise RuntimeError('Invalid original migration identities.')
    directory = repository / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations'
    current_ids = sorted(path.stem for path in directory.glob('*.cs')
                         if re.fullmatch(r'\d{14}_.+', path.stem) and not path.stem.endswith('.Designer'))
    if current_ids != sorted(old_ids + [MIGRATION_ID]):
        raise RuntimeError('Only the additive Universe candidate migration may be added.')
    sql = regular(stage / 'db/deploy.sql').replace(b'\r\n', b'\n')
    source_sql = regular(directory / 'deploy.sql').replace(b'\r\n', b'\n')
    old_sql = baseline_sql.replace(b'\r\n', b'\n')
    if sql != source_sql or not sql.startswith(old_sql):
        raise RuntimeError('Staged SQL differs from source or changes the existing schema SQL.')
    tail = sql[len(old_sql):].strip() + b'\n'
    if (not tail.startswith(b'START TRANSACTION;\nDO $EF$\n') or not tail.endswith(b'COMMIT;\n')
        or tail.count(b'START TRANSACTION;') != 1
        or set(re.findall(rb"'([0-9]{14}_[A-Za-z0-9_]+)'", tail)) != {MIGRATION_ID.encode()}
        or len(re.findall(rb'INSERT\s+INTO\s+"__EFMigrationsHistory"', tail, re.I)) != 1
        or re.search(rb'^\s*(DROP|TRUNCATE|DELETE|UPDATE|ALTER|GRANT|REVOKE|COPY)\b', tail, re.I | re.M)):
        raise RuntimeError('Expected one additive idempotent migration transaction.')
    source = regular(directory / (MIGRATION_ID + '.cs')).decode('utf-8-sig').replace('\r\n', '\n')
    match = re.search(r'migrationBuilder\.Sql\("""\n(.*?)\n\s*"""\);', source, re.S)
    if not match or textwrap.dedent(match.group(1)).strip().encode() not in tail:
        raise RuntimeError('Deployment SQL does not contain the exact reviewed migration Up body.')
    if len(tail) > 1024 * 1024:
        raise RuntimeError('Migration SQL is too large.')
    return old_ids, sorted(old_ids + [MIGRATION_ID]), tail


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


def build(baseline, bootstrap, predecessor, stage, output, repository):
    if output.exists() or output.is_symlink() or output.with_suffix(output.suffix + '.sha256').exists():
        raise RuntimeError('Output already exists; choose a new archive path.')
    if any(parent.is_symlink() for parent in output.parents):
        raise RuntimeError('Output has a symlink ancestor.')
    package, baseline_sql, original = read_baseline(baseline)
    apply_predecessor(bootstrap, BOOTSTRAP_ID, BOOTSTRAP_SHA, original, 'Task 91')
    apply_predecessor(predecessor, PREDECESSOR_ID, PREDECESSOR_SHA, original, 'Task 92')
    old_ids, migration_ids, sql = migration_payload(package, baseline_sql, stage, repository)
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
    entries, payload = [], {MIGRATION_PATH: sql}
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
    apply_script = regular(repository / 'scripts/Apply-VpsUniverseScanUpdate.py')
    if not 0 < len(apply_script) <= 1024 * 1024:
        raise RuntimeError('Missing or oversized update application script.')
    manifest = {'format': 2, 'predecessorUpdateId': PREDECESSOR_ID, 'baselineArchiveSha256': BASELINE_SHA,
                'runtime': '10.0.13', 'contracts': '1.1.0', 'previousMigrationCount': 23, 'migrationCount': 24,
                'previousMigrationIds': old_ids, 'migrationIds': migration_ids,
                'migrationSql': {'path': MIGRATION_PATH, 'id': MIGRATION_ID, 'sha256': digest(sql), 'bytes': len(sql)},
                'files': entries, 'baselineFiles': {name: digest(original[name]) for name in sorted(old_paths)}}
    manifest['updateId'] = digest(json.dumps(manifest, sort_keys=True).encode())[:16]
    payload['manifest.json'] = (json.dumps(manifest, indent=2) + '\n').encode()
    payload['apply.py'] = apply_script
    # Keep the local smoke stage identical to the resulting deployed Contracts.
    # Source and build inputs were checked above before normalizing these two DLLs.
    for name in normalized_contracts:
        (app / name).write_bytes(original[name])
    output.parent.mkdir(parents=True, exist_ok=True)
    # Exclusive creation prevents accidentally overwriting another verified build.
    with output.open('xb') as destination:
        with tarfile.open(fileobj=destination, mode='w:gz') as archive:
            for name, content in sorted(payload.items()):
                member = tarfile.TarInfo(name)
                member.size, member.mode = len(content), 0o600
                archive.addfile(member, io.BytesIO(content))
    if output.stat().st_size > MAXIMUM_ARCHIVE_BYTES:
        output.unlink()
        raise RuntimeError('Compressed overlay exceeds the launcher archive size limit.')
    checksum = digest(regular(output))
    with output.with_suffix(output.suffix + '.sha256').open('x', encoding='utf-8') as checksum_file:
        checksum_file.write(checksum + '  ' + output.name + '\n')
    print(json.dumps({'archive': str(output), 'sha256': checksum, 'bytes': output.stat().st_size,
                      'changedFiles': len(entries), 'updateId': manifest['updateId'],
                      'runtime': manifest['runtime'], 'contracts': manifest['contracts'], 'migrationCount': 24}))
    return manifest


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ('baseline', 'bootstrap', 'predecessor', 'stage', 'output'):
        parser.add_argument('--' + argument, type=Path, required=True)
    parser.add_argument('--repository', type=Path, default=Path(__file__).resolve().parent.parent)
    arguments = parser.parse_args()
    build(arguments.baseline, arguments.bootstrap, arguments.predecessor, arguments.stage,
          arguments.output, arguments.repository)
