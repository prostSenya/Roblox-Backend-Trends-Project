#!/usr/bin/env python3
"""Apply the verified Task 91 delta as root on the existing Ubuntu installation.

No database/schema changes, no installer rerun and no credential output. The fixed
24-hour Search deadline survives retries. Other discovery families remain enabled
after that deadline; monitoring capacity stays 64/256. Target 2500 is a stop bound,
not a promise: provider results may overlap. A final in-flight page may overshoot.
Do not run concurrently with the original installer or certificate maintenance.
Failed restarts restore the prior release and exact private configuration bytes.
"""
import argparse
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import tempfile
import time
import urllib.request
import uuid

BASELINE_SHA = '65b482c90890165c02fdeccf85729b40015905b655bd70503ac2516b5567191d'
CONFIGS = ('api', 'worker/collection-roblox', 'worker/scheduler')
SERVICES = ('roblox-trends-api.service', 'roblox-trends-worker@collection-roblox.service',
            'roblox-trends-worker@scheduler.service')
QUERIES = ('obby', 'parkour', 'platformer', 'adventure', 'exploration', 'open world',
           'rpg', 'roleplay', 'fantasy', 'dungeon', 'quest', 'survival',
           'horror', 'zombie', 'escape', 'mystery', 'detective', 'puzzle',
           'simulator', 'tycoon', 'incremental', 'idle', 'clicker', 'factory',
           'farming', 'fishing', 'cooking', 'restaurant', 'building', 'sandbox',
           'racing', 'driving', 'vehicle', 'sports', 'football', 'basketball',
           'fighting', 'battle', 'shooter', 'strategy', 'tower defense', 'tactical',
           'pet', 'animal', 'collect', 'anime', 'social', 'minigames')


def sha(content):
    return hashlib.sha256(content).hexdigest()


def regular(path):
    if path.is_symlink() or not path.is_file():
        raise RuntimeError('Expected regular file: ' + str(path))
    for parent in path.parents:
        if parent.is_symlink():
            raise RuntimeError('Symlink parent rejected: ' + str(parent))
    return path.read_bytes()


def private_owned(path, maximum_mode):
    metadata = path.stat()
    if hasattr(os, 'geteuid') and (metadata.st_uid != 0 or stat.S_IMODE(metadata.st_mode) & ~maximum_mode):
        raise RuntimeError('Expected root-owned private file: ' + str(path))


def plain_directory(path):
    if not path.is_dir() or any(item.is_symlink() for item in (path, *path.parents)):
        raise RuntimeError('Unexpected directory or symlink ancestor: ' + str(path))


def atomic(path, content, metadata=None, mode=0o600):
    descriptor, temporary = tempfile.mkstemp(prefix='.bootstrap91-', dir=path.parent)
    try:
        with os.fdopen(descriptor, 'wb') as stream:
            stream.write(content)
            stream.flush()
            os.fsync(stream.fileno())
        if metadata is not None and hasattr(os, 'chown'):
            os.chown(temporary, metadata.st_uid, metadata.st_gid)
        os.chmod(temporary, stat.S_IMODE(metadata.st_mode) if metadata else mode)
        os.replace(temporary, path)
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)


def switch(link, release):
    temporary = link.with_name('.bootstrap91-current-' + uuid.uuid4().hex)
    temporary.symlink_to(release, target_is_directory=True)
    os.replace(temporary, link)


def verify_manifest(package):
    manifest = json.loads(regular(package / 'manifest.json'))
    expected = dict(manifest)
    update_id = expected.pop('updateId', '')
    if not re.fullmatch('[a-f0-9]{16}', update_id) or sha(json.dumps(expected, sort_keys=True).encode())[:16] != update_id:
        raise RuntimeError('Invalid update manifest identity.')
    if (manifest.get('format'), manifest.get('baselineArchiveSha256'), manifest.get('runtime'),
        manifest.get('contracts'), manifest.get('migrationCount')) != (1, BASELINE_SHA, '10.0.13', '1.1.0', 23):
        raise RuntimeError('Unexpected update compatibility contract.')
    files = manifest.get('files', [])
    if not 1 <= len(files) <= 48 or len({item['path'] for item in files}) != len(files):
        raise RuntimeError('Invalid update file count.')
    for item in files:
        name = item['path']
        if (not re.fullmatch(r'(api|worker)/Roblox[A-Za-z0-9.]*\.(dll|deps\.json|runtimeconfig\.json)', name)
            or name.endswith('/Roblox.Trends.Contracts.dll') or not 0 < item['bytes'] <= 32 * 1024 * 1024
            or manifest['baselineFiles'].get(name) != item['oldSha256']):
            raise RuntimeError('Invalid overlay path or baseline hash.')
        payload = regular(package / 'payload' / name)
        if len(payload) != item['bytes'] or sha(payload) != item['newSha256']:
            raise RuntimeError('Overlay payload hash mismatch: ' + name)
    for name, expected_sha in manifest['baselineFiles'].items():
        if (not re.fullmatch(r'(api|worker)/[A-Za-z0-9_.-]+', name)
            or not re.fullmatch('[a-f0-9]{64}', expected_sha)):
            raise RuntimeError('Invalid baseline inventory.')
    return manifest


def bootstrap_config(start):
    return {'Enabled': True, 'StartedAtUtc': start.isoformat().replace('+00:00', 'Z'),
            'EndsAtUtc': (start + dt.timedelta(hours=24)).isoformat().replace('+00:00', 'Z'),
            'Queries': ';'.join(QUERIES), 'MaximumCatalogGames': 2500, 'PagesPerQuery': 2}


def planned_config(original, relative, bootstrap):
    config = json.loads(original)
    if config.get('Roblox', {}).get('SharedBudget', {}).get('Enabled') is not True:
        raise RuntimeError('Existing shared Roblox request budget must remain enabled.')
    worker = config.setdefault('Worker', {})
    if relative in ('api', 'worker/scheduler'):
        worker['EnableCatalogMonitoring'] = True
        worker['CandidateMonitoring'] = {'MaximumJobsPerTick': 64, 'MaximumCandidatesPerTick': 256}
    if relative.startswith('worker/'):
        role = 'scheduler' if relative.endswith('scheduler') else 'collection'
        if worker.get('Role') != role:
            raise RuntimeError('Unexpected worker role: ' + relative)
        research = worker.setdefault('ResearchSchedule', {})
        research['BootstrapSearch'] = bootstrap
    return (json.dumps(config, indent=2) + '\n').encode()


def restart():
    subprocess.run(['systemctl', 'restart', *SERVICES], check=True, timeout=120)


def check_health(public_ip):
    import ipaddress
    address = str(ipaddress.IPv4Address(public_ip))
    credential = json.loads(regular(Path('/root/roblox-trends-access/researcher-1.json')))
    deadline, successes = time.monotonic() + 45, 0
    while time.monotonic() < deadline:
        try:
            subprocess.run(['systemctl', 'is-active', '--quiet', *SERVICES], check=True,
                           timeout=10, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            for route in ('/health/live', '/health/ready'):
                request = urllib.request.Request('https://' + address + ':8443' + route,
                    headers={'Authorization': 'Bearer ' + credential['BearerToken']})
                with urllib.request.urlopen(request, timeout=5) as response:
                    if response.status != 200:
                        raise RuntimeError('HTTPS readiness did not return 200.')
            successes += 1
            if successes == 3:
                return
        except Exception:
            successes = 0
        time.sleep(2)
    raise RuntimeError('Services or trusted HTTPS readiness failed the stability check.')


def apply(package, root=Path('/'), runner=restart, now=None, checker=lambda: None):
    manifest = verify_manifest(package)
    install = root / 'opt/roblox-trends'
    configs = root / 'etc/roblox-trends'
    state_dir = root / 'var/lib/roblox-trends-setup'
    for directory in (install, configs, state_dir):
        plain_directory(directory)
    provision = json.loads(regular(state_dir / 'state.json'))
    private_owned(state_dir / 'state.json', 0o600)
    if provision.get('format') != 1 or not re.fullmatch('[a-f0-9]{32}', provision.get('installation', '')):
        raise RuntimeError('Expected an owned existing installation.')
    if any(provision.get(key) is not True for key in ('complete', 'schema_ready', 'configuration_ready')):
        raise RuntimeError('Original installation must already be complete before this update.')
    link = install / 'current'
    if not link.is_symlink():
        raise RuntimeError('Expected the existing current release symlink.')
    current = link.resolve(strict=True)
    releases = install / 'releases'
    if releases.is_symlink() or current.parent != releases.resolve():
        raise RuntimeError('Current release is outside the installation release directory.')
    state_file = state_dir / 'bootstrap91.json'
    update_release = releases / ('bootstrap91-' + manifest['updateId'])
    if state_file.exists() or state_file.is_symlink():
        state = json.loads(regular(state_file))
        private_owned(state_file, 0o600)
        if state.get('updateId') != manifest['updateId'] or state.get('installation') != provision['installation']:
            raise RuntimeError('Another bootstrap update owns this state; manual review required.')
    else:
        state = {'updateId': manifest['updateId'], 'installation': provision['installation'],
                 'bootstrap': bootstrap_config(now or dt.datetime.now(dt.timezone.utc)),
                 'oldRelease': str(current), 'complete': False}
    prior = Path(state['oldRelease'])
    if prior.parent != releases.resolve() or current not in (prior, update_release):
        raise RuntimeError('Current release changed outside this update.')
    expected_inventory = dict(manifest['baselineFiles'])
    if current == update_release:
        expected_inventory.update({item['path']: item['newSha256'] for item in manifest['files']})
    for name, expected in expected_inventory.items():
        if sha(regular(current / name)) != expected:
            raise RuntimeError('Deployed release differs from verified baseline: ' + name)
    changes = []
    for relative in CONFIGS:
        path = configs / relative / 'appsettings.json'
        content = regular(path)
        private_owned(path, 0o640)
        updated = planned_config(content, relative, state['bootstrap'])
        known = state.get('configHashes', {}).get(relative)
        if known and (sha(content) not in (known['old'], known['new'])
                      or sha(updated) != known['new']):
            raise RuntimeError('Private configuration changed since update; manual review required.')
        changes.append((path, relative, content, updated, path.stat()))
    if state.get('complete'):
        if current != update_release:
            raise RuntimeError('Completed update release is no longer current.')
        if any(sha(content) != state['configHashes'][relative]['new'] for _, relative, content, _, _ in changes):
            raise RuntimeError('Completed update configuration was rolled back outside this script.')
        checker()
        print('Already applied; original Search deadline preserved: ' + state['bootstrap']['EndsAtUtc'])
        return state
    if not state.get('configHashes'):
        state['configHashes'] = {relative: {'old': sha(original), 'new': sha(updated)}
                                 for _, relative, original, updated, _ in changes}
        atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
    backup = state_dir / ('bootstrap91-backup-' + manifest['updateId'])
    if backup.is_symlink():
        raise RuntimeError('Backup symlink rejected.')
    backup.mkdir(mode=0o700, exist_ok=True)
    for path, relative, original, updated, metadata in changes:
        destination = backup / (relative.replace('/', '-') + '.json')
        if destination.exists():
            if sha(regular(destination)) != state['configHashes'][relative]['old']:
                raise RuntimeError('Private backup differs; manual recovery required.')
        else:
            if sha(original) != state['configHashes'][relative]['old']:
                raise RuntimeError('Original private backup is missing; manual recovery required.')
            atomic(destination, original, metadata)
    if update_release.exists() or update_release.is_symlink():
        new_inventory = dict(manifest['baselineFiles'])
        new_inventory.update({item['path']: item['newSha256'] for item in manifest['files']})
        for name, expected in new_inventory.items():
            if sha(regular(update_release / name)) != expected:
                raise RuntimeError('Existing update release has changed; manual review required.')
    else:
        staging = releases / ('.bootstrap91-' + uuid.uuid4().hex)
        if any(path.is_symlink() for path in current.rglob('*')):
            raise RuntimeError('Release tree contains symlinks.')
        shutil.copytree(current, staging, copy_function=shutil.copy2)
        for item in manifest['files']:
            destination = staging / item['path']
            atomic(destination, regular(package / 'payload' / item['path']), destination.stat())
        staging.rename(update_release)
    try:
        for path, relative, original, updated, metadata in changes:
            atomic(path, updated, metadata)
        switch(link, update_release)
        runner()
        checker()
    except Exception:
        switch(link, prior)
        for path, relative, original, updated, metadata in reversed(changes):
            atomic(path, regular(backup / (relative.replace('/', '-') + '.json')), metadata)
        try:
            runner()
            checker()
        except Exception:
            print('Rollback files restored; previous services require operator attention.')
        raise
    state['complete'] = True
    atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
    print('Bootstrap update applied. Search stops at ' + state['bootstrap']['EndsAtUtc'])
    print('Candidate capacity: 64 jobs / 256 scanned per tick. Existing request budgets preserved.')
    return state


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--package', type=Path, default=Path(__file__).resolve().parent)
    args = parser.parse_args()
    if not hasattr(os, 'geteuid') or os.geteuid() != 0:
        raise SystemExit('Run as root on the existing Ubuntu VPS.')
    import fcntl
    os.umask(0o077)
    with open('/var/lib/roblox-trends-setup/bootstrap91.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        install_state = json.loads(regular(Path('/var/lib/roblox-trends-setup/state.json')))
        apply(args.package.resolve(), checker=lambda: check_health(install_state['public_ip']))
