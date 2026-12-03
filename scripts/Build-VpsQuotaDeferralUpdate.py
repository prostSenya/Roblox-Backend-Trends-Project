#!/usr/bin/env python3
"""Build a small Task 93 overlay. Does not contact or modify a VPS.

Requires the exact original archive and a full, self-contained linux-x64 publish.
Runtime, Contracts, native files and migration identities must remain unchanged.
Debug symbols are omitted. The output requires the operator's manual SSH rollout.
"""
import argparse
import hashlib
import io
import json
from pathlib import Path
import re
import tarfile

PREDECESSOR_ID = 'cfd79bce0ad0fa74'
PREDECESSOR_SHA = '84194480f07988d732ef5e989c1450eae9077cf3e97ad2c357903de6550bc653'
BOOTSTRAP_ID = '80f33780b873c961'
BOOTSTRAP_SHA = '0200e9b3692b5a611a2d2d1c9d756284b6186cd91a4eb61f70d1b53413a51241'

BASELINE_SHA = '65b482c90890165c02fdeccf85729b40015905b655bd70503ac2516b5567191d'


def digest(content):
    return hashlib.sha256(content).hexdigest()


def allowed(path):
    return bool(re.fullmatch(r'(api|worker)/Roblox[A-Za-z0-9.]*\.(dll|deps\.json|runtimeconfig\.json)', path))


def build(baseline, bootstrap, predecessor, stage, output, repository):
    if output.exists():
        raise RuntimeError('Output already exists; choose a new archive path.')
    if digest(baseline.read_bytes()) != BASELINE_SHA:
        raise RuntimeError('Original server archive SHA256 does not match.')
    baseline_files = {}
    with tarfile.open(baseline, 'r:gz') as archive:
        package = json.load(archive.extractfile('package-manifest.json'))
        baseline_sql = archive.extractfile('db/deploy.sql').read()
        if (package['runtimeFrameworkVersion'], package['contractsVersion'], package['migrationCount']) != ('10.0.13', '1.1.0', 23):
            raise RuntimeError('Unexpected baseline runtime, Contracts or schema.')
        for member in archive:
            if member.isfile() and member.name.startswith(('app/api/', 'app/worker/')):
                baseline_files[member.name[4:]] = archive.extractfile(member).read()
    for overlay, expected_id, expected_sha, label in (
        (bootstrap, BOOTSTRAP_ID, BOOTSTRAP_SHA, 'Task 91'),
        (predecessor, PREDECESSOR_ID, PREDECESSOR_SHA, 'Task 92')):
        if digest(overlay.read_bytes()) != expected_sha:
            raise RuntimeError(label + ' predecessor archive SHA256 does not match.')
        with tarfile.open(overlay, 'r:gz') as archive:
            previous = json.load(archive.extractfile('manifest.json'))
            identity = dict(previous)
            if (identity.pop('updateId', None) != expected_id
                or digest(json.dumps(identity, sort_keys=True).encode())[:16] != expected_id):
                raise RuntimeError(label + ' predecessor update identity differs.')
            if label == 'Task 92' and previous.get('predecessorUpdateId') != BOOTSTRAP_ID:
                raise RuntimeError('Task 92 predecessor chain differs.')
            if (previous.get('format'), previous.get('baselineArchiveSha256'), previous.get('runtime'),
                previous.get('contracts'), previous.get('migrationCount')) != (1, BASELINE_SHA, '10.0.13', '1.1.0', 23):
                raise RuntimeError(label + ' predecessor compatibility differs.')
            baseline_inventory = {name: digest(content) for name, content in baseline_files.items()
                                  if not name.endswith('.pdb')}
            if baseline_inventory != previous['baselineFiles']:
                raise RuntimeError(label + ' predecessor baseline inventory differs.')
            seen = set()
            if not 1 <= len(previous['files']) <= 48:
                raise RuntimeError(label + ' invalid predecessor file count.')
            for item in previous['files']:
                name = item['path']
                if name in seen or name not in baseline_files or name.endswith('/Roblox.Trends.Contracts.dll') or not allowed(name):
                    raise RuntimeError(label + ' invalid predecessor path: ' + name)
                seen.add(name)
                content = archive.extractfile('payload/' + name).read()
                if (digest(baseline_files[name]) != item['oldSha256']
                    or digest(content) != item['newSha256'] or len(content) != item['bytes']):
                    raise RuntimeError(label + ' predecessor payload differs: ' + name)
                baseline_files[name] = content
    migrations = sorted(path.stem for path in (repository / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations').glob('*.cs')
                        if re.fullmatch(r'\d{14}_.+', path.stem) and not path.stem.endswith('.Designer'))
    if migrations != sorted(package['migrationIds']):
        raise RuntimeError('Migration identities changed; this delta cannot apply schema updates.')
    schema = stage / 'db/deploy.sql'
    if not schema.is_file() or schema.read_bytes().replace(b'\r\n', b'\n') != baseline_sql.replace(b'\r\n', b'\n'):
        raise RuntimeError('Generated schema SQL must match the original package exactly.')
    app = stage / 'app' if (stage / 'app').is_dir() else stage
    published = {}
    for role in ('api', 'worker'):
        for path in (app / role).rglob('*'):
            if path.is_symlink():
                raise RuntimeError('Publish contains a symlink.')
            if path.is_file():
                published[path.relative_to(app).as_posix()] = path.read_bytes()
    old_paths = {key for key in baseline_files if not key.endswith('.pdb')}
    new_paths = {key for key in published if not key.endswith('.pdb')}
    if old_paths != new_paths:
        raise RuntimeError('Publish file inventory changed; full package review required.')
    # A new Git revision changes informational assembly metadata even when the
    # Contracts source is identical. Reuse the exact deployed DLL only after
    # checking every Contracts source/project and all recorded build inputs.
    contract_inputs = [item for item in package['sourceFiles']
                       if item['path'].startswith('src/Roblox.Trends.Contracts/')]
    recorded = {item['path'] for item in contract_inputs}
    actual = {path.relative_to(repository).as_posix()
              for path in (repository / 'src/Roblox.Trends.Contracts').rglob('*')
              if path.is_file() and path.suffix in ('.cs', '.csproj')
              and not {'bin', 'obj'}.intersection(path.relative_to(repository).parts)}
    for role in ('api', 'worker'):
        name = role + '/Roblox.Trends.Contracts.dll'
        if published[name] == baseline_files[name]:
            continue
        if recorded != actual or any(digest((repository / item['path']).read_bytes()) != item['sha256']
                                     for item in contract_inputs + package['buildInputs']):
            raise RuntimeError('Contracts sources/build inputs changed; baseline DLL cannot be reused.')
        published[name] = baseline_files[name]
        (app / name).write_bytes(baseline_files[name])
    entries, payload = [], {}
    for name in sorted(old_paths):
        old, new = baseline_files[name], published[name]
        if old == new:
            continue
        if not allowed(name) or name.endswith('/Roblox.Trends.Contracts.dll'):
            raise RuntimeError('Non-application or Contracts change rejected: ' + name)
        if name.endswith('.runtimeconfig.json') and json.loads(old) != json.loads(new):
            raise RuntimeError('Runtime configuration changed: ' + name)
        if name.endswith('.deps.json'):
            old_deps, new_deps = json.loads(old), json.loads(new)
            def external(value):
                return {key: item for key, item in value['libraries'].items() if not key.startswith('Roblox')}
            if old_deps['runtimeTarget'] != new_deps['runtimeTarget'] or external(old_deps) != external(new_deps):
                raise RuntimeError('Framework/package dependencies changed: ' + name)
        if len(new) > 32 * 1024 * 1024:
            raise RuntimeError('Oversize application assembly: ' + name)
        entries.append({'path': name, 'oldSha256': digest(old), 'newSha256': digest(new), 'bytes': len(new)})
        payload['payload/' + name] = new
    if not entries or len(entries) > 48:
        raise RuntimeError('Expected 1..48 changed application files.')
    manifest = {'format': 1, 'predecessorUpdateId': PREDECESSOR_ID, 'baselineArchiveSha256': BASELINE_SHA, 'runtime': '10.0.13',
                'contracts': '1.1.0', 'migrationCount': 23, 'files': entries,
                'baselineFiles': {name: digest(baseline_files[name]) for name in sorted(old_paths)}}
    manifest['updateId'] = digest(json.dumps(manifest, sort_keys=True).encode())[:16]
    payload['manifest.json'] = (json.dumps(manifest, indent=2) + '\n').encode()
    payload['apply.py'] = (repository / 'scripts/Apply-VpsQuotaDeferralUpdate.py').read_bytes()
    output.parent.mkdir(parents=True, exist_ok=True)
    with tarfile.open(output, 'w:gz') as archive:
        for name, content in sorted(payload.items()):
            member = tarfile.TarInfo(name)
            member.size, member.mode = len(content), 0o600
            archive.addfile(member, io.BytesIO(content))
    checksum = digest(output.read_bytes())
    output.with_suffix(output.suffix + '.sha256').write_text(checksum + '  ' + output.name + '\n')
    print(json.dumps({'archive': str(output), 'sha256': checksum, 'bytes': output.stat().st_size,
                      'changedFiles': len(entries), 'updateId': manifest['updateId']}))
    return manifest


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--baseline', type=Path, required=True)
    parser.add_argument('--bootstrap', type=Path, required=True)
    parser.add_argument('--predecessor', type=Path, required=True)
    parser.add_argument('--stage', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--repository', type=Path, default=Path(__file__).resolve().parent.parent)
    args = parser.parse_args()
    build(args.baseline, args.bootstrap, args.predecessor, args.stage, args.output, args.repository)
