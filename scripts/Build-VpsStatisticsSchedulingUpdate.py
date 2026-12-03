#!/usr/bin/env python3
"""Build the exact two-DLL scheduling repair above pinned catalogread99; no VPS calls."""

import argparse
import hashlib
import importlib.util
import io
import json
from pathlib import Path
import re
import tarfile


PREDECESSOR_ID = '3ba04b322d4317a6'
PREDECESSOR_SHA = '4e0ff021e1e683c30227c7e710cd23bbcd1e5f80208b843e2b54fc908564b1c4'
PERSISTENCE_SHA = '8ba356584221a6a07f1c0e9bd3df4d607c14ed109cb66e6ef8477855448f06a3'
OVERLAY_PATHS = {'api/Roblox.Trends.Infrastructure.Persistence.dll', 'worker/Roblox.Trends.Infrastructure.Persistence.dll'}
MAXIMUM_FILE_BYTES = 32 * 1024 * 1024


def module(name, filename):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    value = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(value)
    return value


legacy = module('catalog_read_build_inputs', 'Build-VpsCatalogReadUpdate.py')


def digest(content):
    return hashlib.sha256(content).hexdigest()


def regular(path):
    if path.is_symlink() or not path.is_file() or any(parent.is_symlink() for parent in path.parents):
        raise RuntimeError('Expected a regular file without symlink ancestors: ' + str(path))
    return path.read_bytes()


def predecessor(path):
    if digest(regular(path)) != PREDECESSOR_SHA:
        raise RuntimeError('Pinned catalogread99 archive checksum differs.')
    with tarfile.open(path, 'r:gz') as archive:
        inventory = legacy.members(archive)
        expected_names = {'manifest.json', 'apply.py'} | {'payload/' + name for name in OVERLAY_PATHS}
        if set(inventory) != expected_names or any(not item.isfile() for item in inventory.values()):
            raise RuntimeError('Unexpected catalogread99 archive inventory.')
        manifest = json.loads(legacy.read_member(archive, inventory, 'manifest.json', 2 * 1024 * 1024))
        identity = dict(manifest)
        if (identity.pop('updateId', None) != PREDECESSOR_ID
            or digest(json.dumps(identity, sort_keys=True).encode())[:16] != PREDECESSOR_ID):
            raise RuntimeError('Pinned predecessor identity differs.')
        if (manifest.get('format'), manifest.get('runtime'), manifest.get('contracts'),
            manifest.get('migrationCount')) != (3, '10.0.13', '1.1.0', 24):
            raise RuntimeError('Unexpected catalogread99 compatibility contract.')
        if manifest.get('migrationIds') != sorted(set(manifest.get('migrationIds', []))) or len(manifest['migrationIds']) != 24:
            raise RuntimeError('Invalid predecessor schema identity.')
        inventory_hashes = dict(manifest.get('baselineFiles', {}))
        if not inventory_hashes or any(not re.fullmatch(r'(api|worker)/[A-Za-z0-9_.-]+', name)
                                      or not re.fullmatch('[a-f0-9]{64}', value)
                                      for name, value in inventory_hashes.items()):
            raise RuntimeError('Invalid predecessor binary inventory.')
        files = manifest.get('files', [])
        if len(files) != 2 or {item['path'] for item in files} != OVERLAY_PATHS:
            raise RuntimeError('Unexpected catalogread99 replacements.')
        payload = {}
        for item in files:
            name = item['path']
            content = legacy.read_member(archive, inventory, 'payload/' + name, MAXIMUM_FILE_BYTES)
            if (inventory_hashes.get(name) != item['oldSha256'] or item['newSha256'] != PERSISTENCE_SHA
                or digest(content) != item['newSha256'] or len(content) != item['bytes']):
                raise RuntimeError('Predecessor application checksum differs.')
            inventory_hashes[name] = item['newSha256']
            payload[name] = content
    return manifest, inventory_hashes, payload


def reconstruct_stage(baseline, bootstrap, statistics, universe, previous, stage):
    """Recreate the pinned effective release locally before overlaying the validated new DLL."""
    if stage.exists() or stage.is_symlink() or any(parent.is_symlink() for parent in stage.parents):
        raise RuntimeError('Stage must be a new path without symlink ancestors.')
    package, sql, files = legacy.read_baseline(baseline)
    legacy.apply_predecessor(bootstrap, legacy.BOOTSTRAP_ID, legacy.BOOTSTRAP_SHA, files, 'Task 91')
    legacy.apply_predecessor(statistics, legacy.PREDECESSOR_ID, legacy.PREDECESSOR_SHA, files, 'Task 92')
    ids, sql = legacy.apply_universe(universe, files, sql, sorted(package.get('migrationIds', [])))
    previous_manifest, expected, overlay = predecessor(previous)
    base_inventory = {name: digest(content) for name, content in files.items() if not name.endswith('.pdb')}
    if base_inventory != previous_manifest['baselineFiles'] or ids != previous_manifest['migrationIds']:
        raise RuntimeError('Pinned predecessor chain does not match catalogread99.')
    files.update(overlay)
    if {name: digest(content) for name, content in files.items() if not name.endswith('.pdb')} != expected:
        raise RuntimeError('Reconstructed binary inventory differs.')
    with tarfile.open(baseline, 'r:gz') as archive:
        modes = {member.name[4:]: member.mode & 0o777 for member in archive.getmembers()
                 if member.isfile() and member.name.startswith(('app/api/', 'app/worker/'))}
    stage.mkdir(parents=True)
    for name, content in files.items():
        path = stage / 'app' / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content)
        path.chmod(modes[name])
    (stage / 'db').mkdir()
    (stage / 'db/deploy.sql').write_bytes(sql)
    (stage / 'effective-baseline.json').write_text(json.dumps(expected, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({'stage': str(stage), 'predecessorUpdateId': PREDECESSOR_ID,
                      'files': len(expected), 'schema': len(ids), 'databaseTouched': False}))
    return expected


def build(previous, stage, output, repository):
    if output.exists() or output.is_symlink() or output.with_suffix(output.suffix + '.sha256').exists():
        raise RuntimeError('Output already exists; choose a new archive path.')
    if any(parent.is_symlink() for parent in output.parents):
        raise RuntimeError('Output has a symlink ancestor.')
    previous_manifest, baseline, _ = predecessor(previous)
    _, published = legacy.published_files(stage)
    published = {name: content for name, content in published.items() if not name.endswith('.pdb')}
    if set(published) != set(baseline):
        raise RuntimeError('Staged runtime file inventory differs from the pinned predecessor.')
    for name, content in published.items():
        if name not in OVERLAY_PATHS and digest(content) != baseline[name]:
            raise RuntimeError('Unrelated runtime/Contracts/application change rejected: ' + name)
    entries, payload = [], {}
    if published['api/Roblox.Trends.Infrastructure.Persistence.dll'] != published['worker/Roblox.Trends.Infrastructure.Persistence.dll']:
        raise RuntimeError('API and worker must receive the exact same Persistence assembly.')
    for name in sorted(OVERLAY_PATHS):
        content = published[name]
        if not 0 < len(content) <= MAXIMUM_FILE_BYTES or digest(content) == baseline[name]:
            raise RuntimeError('Expected a nonempty changed Persistence assembly.')
        entries.append({'path': name, 'oldSha256': baseline[name], 'newSha256': digest(content), 'bytes': len(content)})
        payload['payload/' + name] = content
    directory = repository / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations'
    ids = sorted(path.stem for path in directory.glob('*.cs')
                 if re.fullmatch(r'\d{14}_.+', path.stem) and not path.stem.endswith('.Designer'))
    if ids != previous_manifest['migrationIds']:
        raise RuntimeError('Schema migration inventory changed; a binary repair cannot deploy it.')
    source_sql = regular(directory / 'deploy.sql').replace(b'\r\n', b'\n')
    if regular(stage / 'db/deploy.sql').replace(b'\r\n', b'\n').strip() != source_sql.strip():
        raise RuntimeError('Staged schema differs from current reviewed schema.')
    manifest = {'format': 4, 'predecessorUpdateId': PREDECESSOR_ID, 'predecessorArchiveSha256': PREDECESSOR_SHA,
                'baselineArchiveSha256': previous_manifest['baselineArchiveSha256'], 'runtime': '10.0.13',
                'contracts': '1.1.0', 'migrationCount': 24, 'migrationIds': ids,
                'files': entries, 'baselineFiles': baseline}
    manifest['updateId'] = digest(json.dumps(manifest, sort_keys=True).encode())[:16]
    payload['manifest.json'] = (json.dumps(manifest, indent=2) + '\n').encode()
    payload['apply.py'] = regular(repository / 'scripts/Apply-VpsStatisticsSchedulingUpdate.py')
    if not 0 < len(payload['apply.py']) <= 1024 * 1024:
        raise RuntimeError('Missing or oversized installer script.')
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open('xb') as stream:
        with tarfile.open(fileobj=stream, mode='w:gz') as archive:
            for name, content in sorted(payload.items()):
                member = tarfile.TarInfo(name)
                member.size, member.mode = len(content), 0o600
                archive.addfile(member, io.BytesIO(content))
    if output.stat().st_size > 64 * 1024 * 1024:
        raise RuntimeError('Compressed overlay exceeds the deployment limit.')
    checksum = digest(regular(output))
    with output.with_suffix(output.suffix + '.sha256').open('x', encoding='utf-8') as stream:
        stream.write(checksum + '  ' + output.name + '\n')
    print(json.dumps({'archive': str(output), 'sha256': checksum, 'bytes': output.stat().st_size,
                      'changedFiles': 2, 'updateId': manifest['updateId'], 'runtime': '10.0.13',
                      'contracts': '1.1.0', 'migrationCount': 24}))
    return manifest


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--prepare-stage', action='store_true')
    for name in ('baseline', 'bootstrap', 'statistics', 'universe', 'predecessor', 'stage', 'output'):
        parser.add_argument('--' + name, type=Path)
    parser.add_argument('--repository', type=Path, default=Path(__file__).resolve().parent.parent)
    args = parser.parse_args()
    required = ('baseline', 'bootstrap', 'statistics', 'universe', 'predecessor', 'stage') if args.prepare_stage else ('predecessor', 'stage', 'output')
    if any(getattr(args, name) is None for name in required):
        parser.error('Missing required inputs: ' + ', '.join(required))
    if args.prepare_stage:
        reconstruct_stage(args.baseline, args.bootstrap, args.statistics, args.universe, args.predecessor, args.stage)
    else:
        build(args.predecessor, args.stage, args.output, args.repository)
