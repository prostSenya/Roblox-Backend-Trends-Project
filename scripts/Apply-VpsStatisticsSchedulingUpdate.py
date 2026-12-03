#!/usr/bin/env python3
"""Apply the binary-only statistics scheduling optimization to exact catalog read99.

Private configuration, database schema/data and scheduler controls are never written.
The operator launches this locally prepared installer on the owned VPS.
"""


import argparse
import contextlib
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
PREDECESSOR_ID = '3ba04b322d4317a6'
PREDECESSOR_ARCHIVE_SHA = '4e0ff021e1e683c30227c7e710cd23bbcd1e5f80208b843e2b54fc908564b1c4'
PERSISTENCE_SHA = '8ba356584221a6a07f1c0e9bd3df4d607c14ed109cb66e6ef8477855448f06a3'
OVERLAY_PATHS = {'api/Roblox.Trends.Infrastructure.Persistence.dll', 'worker/Roblox.Trends.Infrastructure.Persistence.dll'}
MIGRATION_ID = '20261024020000_UniverseCandidateLifecycle'
PREVIOUS_MIGRATIONS = (
    '20261017114000_InitialPersistence', '20261017201137_ContentClassificationReview',
    '20261017203421_ExternalContentMetadata', '20261017212958_GoogleTrendsManualImports',
    '20261017225747_RobloxChartsDiscovery', '20261018120000_RobloxChartsDiscoveryPayloadBound',
    '20261019140000_DiscoveryRetainedCatalog', '20261019160000_DiscoveryWorkFrontier',
    '20261019180000_DiscoveryPathReplay', '20261019200000_RobloxChartsMonitoring',
    '20261019220000_CandidateMonitoring', '20261019233000_SchedulerControl',
    '20261020210000_GameDescriptionEvidence', '20261020220000_TrendLifecycleCaptures',
    '20261020230000_MonitoringEvents', '20261020233000_MonitoringAlertIncidents',
    '20261020234500_WorkerHeartbeats', '20261020235500_WorkerHeartbeatIncidents',
    '20261021010000_SupervisorAndObservationDeadlines', '20261021120000_ReportListIndex',
    '20261021130000_ControlPlaneRetentionScope', '20261021140000_MetadataClassificationCompleteness',
    '20261021150000_DashboardKpiCaptures')
CONFIGS = ('api', 'worker/collection-roblox', 'worker/scheduler')
SERVICES = ('roblox-trends-api.service', 'roblox-trends-worker@analysis.service',
            'roblox-trends-worker@collection-roblox.service', 'roblox-trends-worker@cleanup.service',
            'roblox-trends-worker@scheduler.service')
CONTAINER = 'roblox-trends-postgres'
VOLUME = 'roblox-trends-postgres-data'
LABEL = 'com.roblox-trends.installation'
POSTGRES_IMAGE = 'postgres:18.6-bookworm@sha256:bbf83594798e144bff365a9c191c5d779f181fb3135902064ab8ff11918020fc'

MIGRATION_IDS = sorted((*PREVIOUS_MIGRATIONS, MIGRATION_ID))



def sha(content):
    return hashlib.sha256(content).hexdigest()


def regular_path(path):
    path = Path(path)
    if path.is_symlink() or not path.is_file() or any(parent.is_symlink() for parent in path.parents):
        raise RuntimeError('Expected regular file without symlink ancestors: ' + str(path))
    return path


def regular(path):
    return regular_path(path).read_bytes()


def file_sha(path):
    digest = hashlib.sha256()
    with regular_path(path).open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            digest.update(chunk)
    return digest.hexdigest()


def private_owned(path, maximum_mode):
    metadata = regular_path(path).stat()
    if hasattr(os, 'geteuid') and (metadata.st_uid != 0 or stat.S_IMODE(metadata.st_mode) & ~maximum_mode):
        raise RuntimeError('Expected root-owned private file: ' + str(path))


def plain_directory(path):
    if not path.is_dir() or any(item.is_symlink() for item in (path, *path.parents)):
        raise RuntimeError('Unexpected directory or symlink ancestor: ' + str(path))


def atomic(path, content, metadata=None, mode=0o600):
    if path.is_symlink():
        raise RuntimeError('Destination symlink rejected: ' + str(path))
    descriptor, temporary = tempfile.mkstemp(prefix='.statistics104-', dir=path.parent)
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
    temporary = link.with_name('.statistics104-current-' + uuid.uuid4().hex)
    temporary.symlink_to(release, target_is_directory=True)
    os.replace(temporary, link)


def verify_release_inventory(release, expected):
    actual = set()
    for path in release.rglob('*'):
        if path.is_symlink():
            raise RuntimeError('Release tree contains symlinks.')
        if path.is_file() and path.relative_to(release).parts[0] in ('api', 'worker') and not path.name.endswith('.pdb'):
            actual.add(path.relative_to(release).as_posix())
    if actual != set(expected):
        raise RuntimeError('Deployed release file inventory differs from verified baseline.')
    for name, expected_sha in expected.items():
        if file_sha(release / name) != expected_sha:
            raise RuntimeError('Deployed release differs from verified baseline: ' + name)


def run_private(args, *, data=None, timeout=120):
    try:
        result = subprocess.run(args, input=data, capture_output=True, timeout=timeout)
    except (OSError, subprocess.TimeoutExpired):
        raise RuntimeError('Owned deployment command failed; private details suppressed.') from None
    if result.returncode:
        raise RuntimeError('Owned deployment command failed; private details suppressed.')
    return result.stdout


class SystemdServices:
    def snapshot(self):
        rows = run_private(['systemctl', 'list-units', '--all', '--type=service', '--no-legend', '--plain',
                            'roblox-trends-worker@*.service']).decode().splitlines()
        units = set(SERVICES)
        for row in rows:
            if not row.strip():
                continue
            name = row.split()[0]
            if not re.fullmatch(r'roblox-trends-worker@[A-Za-z0-9_-]+\.service', name):
                raise RuntimeError('Unexpected worker service identity.')
            units.add(name)
        result = {}
        for name in sorted(units):
            if run_private(['systemctl', 'show', '--property=LoadState', '--value', name]).strip() != b'loaded':
                raise RuntimeError('Expected application service is not loaded: ' + name)
            active = run_private(['systemctl', 'show', '--property=ActiveState', '--value', name]).strip()
            if active not in (b'active', b'inactive', b'failed'):
                raise RuntimeError('Application service is transitioning; retry later: ' + name)
            result[name] = active == b'active'
        return result

    def stop(self, units):
        run_private(['systemctl', 'stop', *sorted(units)], timeout=180)
        for name in units:
            active = run_private(['systemctl', 'show', '--property=ActiveState', '--value', name]).strip()
            if active not in (b'inactive', b'failed'):
                raise RuntimeError('Application service did not stop: ' + name)

    def restore(self, original):
        inactive = [name for name, active in original.items() if not active]
        active = [name for name, enabled in original.items() if enabled]
        if inactive:
            self.stop(inactive)
        if active:
            run_private(['systemctl', 'start', *sorted(active)], timeout=180)
        actual = self.snapshot()
        if set(actual) != set(original) or any(actual[name] != original[name] for name in original):
            raise RuntimeError('Application service states did not return to their original active set.')

    def verify(self, expected):
        for attempt in range(3):
            if self.snapshot() != expected:
                raise RuntimeError('Application services did not retain a stable active set.')
            if attempt < 2:
                time.sleep(2)


def check_health(public_ip):
    import ipaddress
    address = str(ipaddress.IPv4Address(public_ip))
    credential = json.loads(regular(Path('/root/roblox-trends-access/researcher-1.json')))
    deadline, successes = time.monotonic() + 45, 0
    while time.monotonic() < deadline:
        try:
            for route in ('/health/live', '/health/ready', '/api/v1/capabilities', '/api/v1/me'):
                request = urllib.request.Request('https://' + address + ':8443' + route,
                    headers={'Authorization': 'Bearer ' + credential['BearerToken'],
                             'X-Roblox-Trends-Contracts-Version': '1.1.0'})
                with urllib.request.urlopen(request, timeout=10) as response:
                    if response.status != 200:
                        raise RuntimeError('Trusted HTTPS readiness or authentication failed.')
                    payload = json.load(response)
                    if route == '/api/v1/capabilities' and payload.get('profileScope') != 'configured_database':
                        raise RuntimeError('Unexpected remote API capability scope.')
                    if route == '/api/v1/me' and not payload.get('subject'):
                        raise RuntimeError('Unexpected researcher identity response.')
            successes += 1
            if successes == 3:
                return
        except Exception:
            successes = 0
        time.sleep(2)
    raise RuntimeError('Trusted HTTPS readiness or authentication failed the stability check.')


def verify_manifest(package):
    manifest = json.loads(regular(package / 'manifest.json'))
    identity = dict(manifest)
    update_id = identity.pop('updateId', '')
    if (not re.fullmatch('[a-f0-9]{16}', update_id)
        or sha(json.dumps(identity, sort_keys=True).encode())[:16] != update_id):
        raise RuntimeError('Invalid update manifest identity.')
    if (manifest.get('format'), manifest.get('baselineArchiveSha256'), manifest.get('runtime'),
        manifest.get('contracts'), manifest.get('migrationCount'), manifest.get('predecessorUpdateId')) != (
            4, BASELINE_SHA, '10.0.13', '1.1.0', 24, PREDECESSOR_ID):
        raise RuntimeError('Unexpected statistics scheduling compatibility contract.')
    if manifest.get('predecessorArchiveSha256') != PREDECESSOR_ARCHIVE_SHA:
        raise RuntimeError('Pinned predecessor archive identity differs.')
    if manifest.get('migrationIds') != MIGRATION_IDS or 'migrationSql' in manifest:
        raise RuntimeError('Statistics scheduling update must preserve the exact existing schema.')
    baseline = manifest.get('baselineFiles', {})
    if not isinstance(baseline, dict) or not baseline:
        raise RuntimeError('Missing predecessor inventory.')
    for name, checksum in baseline.items():
        if not re.fullmatch(r'(api|worker)/[A-Za-z0-9_.-]+', name) or not re.fullmatch('[a-f0-9]{64}', checksum):
            raise RuntimeError('Invalid predecessor inventory.')
    files = manifest.get('files', [])
    if len(files) != 2 or {item['path'] for item in files} != OVERLAY_PATHS:
        raise RuntimeError('Invalid update file inventory.')
    for item in files:
        name = item['path']
        if (name not in OVERLAY_PATHS
            or name.endswith('/Roblox.Trends.Contracts.dll') or not 0 < item['bytes'] <= 32 * 1024 * 1024
            or baseline.get(name) != item['oldSha256'] or item['oldSha256'] != PERSISTENCE_SHA
            or item['newSha256'] == item['oldSha256']):
            raise RuntimeError('Invalid overlay path or predecessor hash.')
        payload = regular(package / 'payload' / name)
        if len(payload) != item['bytes'] or sha(payload) != item['newSha256']:
            raise RuntimeError('Overlay checksum mismatch: ' + name)
    if len({item['newSha256'] for item in files}) != 1:
        raise RuntimeError('API and worker must receive the exact same Persistence assembly.')
    return manifest


def configuration_inventory(directory):
    """Hash application settings only; certificate renewal owns the separate TLS tree."""
    plain_directory(directory)
    files = {}
    for application in (directory / 'api', directory / 'worker'):
        plain_directory(application)
        for path in application.rglob('*'):
            if path.is_symlink() or not (path.is_dir() or path.is_file()):
                raise RuntimeError('Unsafe private configuration tree.')
            if path.is_file():
                private_owned(path, 0o640)
                files[path.relative_to(directory).as_posix()] = file_sha(path)
    if not files or any(relative + '/appsettings.json' not in files for relative in CONFIGS):
        raise RuntimeError('Expected existing application configuration files.')
    return files


def apply(package, root=Path('/'), services=None, database=None, checker=lambda: None):
    manifest = verify_manifest(package)
    install, configs = root / 'opt/roblox-trends', root / 'etc/roblox-trends'
    state_dir = root / 'var/lib/roblox-trends-setup'
    for directory in (install, configs, state_dir):
        plain_directory(directory)
    provision = json.loads(regular(state_dir / 'state.json'))
    private_owned(state_dir / 'state.json', 0o600)
    if (provision.get('format') != 1 or not re.fullmatch('[a-f0-9]{32}', provision.get('installation', ''))
        or any(provision.get(key) is not True for key in ('complete', 'schema_ready', 'configuration_ready'))):
        raise RuntimeError('Expected a completed owned installation.')
    predecessor = json.loads(regular(state_dir / 'catalogread99.json'))
    private_owned(state_dir / 'catalogread99.json', 0o600)
    if (predecessor.get('updateId') != PREDECESSOR_ID or predecessor.get('complete') is not True
        or predecessor.get('installation') != provision['installation']):
        raise RuntimeError('Completed owned catalog read99 predecessor is required.')
    link, releases = install / 'current', install / 'releases'
    plain_directory(releases)
    if not link.is_symlink():
        raise RuntimeError('Expected the existing current release symlink.')
    current = link.resolve(strict=True)
    if current.parent != releases.resolve():
        raise RuntimeError('Current release is outside the owned release directory.')
    state_file = state_dir / 'statistics104.json'
    update_release = releases / ('statistics104-' + manifest['updateId'])
    services = services or SystemdServices()
    database = database or DockerDatabase(provision['installation'], root)
    actual_services = services.snapshot()
    if not set(SERVICES) <= set(actual_services) or any(type(value) is not bool for value in actual_services.values()):
        raise RuntimeError('Invalid application service inventory.')
    if state_file.exists() or state_file.is_symlink():
        state = json.loads(regular(state_file))
        private_owned(state_file, 0o600)
        if state.get('updateId') != manifest['updateId'] or state.get('installation') != provision['installation']:
            raise RuntimeError('Another statistics scheduling update owns this state; manual review required.')
        if set(state.get('services', {})) != set(actual_services):
            raise RuntimeError('Application service inventory changed since update; manual review required.')
    else:
        state = {'updateId': manifest['updateId'], 'installation': provision['installation'],
                 'predecessorUpdateId': PREDECESSOR_ID, 'oldRelease': str(current), 'complete': False,
                 'services': actual_services, 'configHashes': configuration_inventory(configs)}
    prior = Path(state['oldRelease'])
    if prior != releases.resolve() / ('catalogread99-' + PREDECESSOR_ID) or current not in (prior, update_release):
        raise RuntimeError('Current release differs from exact catalog read99 or this update.')
    verify_release_inventory(prior, manifest['baselineFiles'])
    new_inventory = dict(manifest['baselineFiles'])
    new_inventory.update({item['path']: item['newSha256'] for item in manifest['files']})
    verify_release_inventory(current, new_inventory if current == update_release else manifest['baselineFiles'])
    if configuration_inventory(configs) != state['configHashes']:
        raise RuntimeError('Private configuration changed since update; values suppressed.')
    database.verify()
    if database.schema() != manifest['migrationIds']:
        raise RuntimeError('Expected exact schema24; this update never changes database schema.')
    if state.get('complete'):
        if current != update_release:
            raise RuntimeError('Completed update is no longer current.')
        services.verify(actual_services)
        if actual_services['roblox-trends-api.service']:
            checker()
        print('Already applied; statistics scheduling optimization and private configuration preserved.')
        return state
    atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
    if update_release.exists() or update_release.is_symlink():
        plain_directory(update_release)
        verify_release_inventory(update_release, new_inventory)
    else:
        staging = releases / ('.statistics104-' + uuid.uuid4().hex)
        shutil.copytree(prior, staging, copy_function=shutil.copy2)
        for item in manifest['files']:
            destination = staging / item['path']
            atomic(destination, regular(package / 'payload' / item['path']), destination.stat())
        staging.rename(update_release)
    try:
        print('Stopping application services for the verified statistics scheduling binary update...')
        services.stop(state['services'])
        if database.schema() != manifest['migrationIds'] or configuration_inventory(configs) != state['configHashes']:
            raise RuntimeError('Database schema or private configuration changed during update.')
        switch(link, update_release)
        services.restore(state['services'])
        services.verify(state['services'])
        if state['services']['roblox-trends-api.service']:
            checker()
        services.verify(state['services'])
        if configuration_inventory(configs) != state['configHashes']:
            raise RuntimeError('Private configuration changed during health verification.')
        state['complete'] = True
        atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
    except BaseException:
        try:
            services.stop(state['services'])
            switch(link, prior)
            services.restore(state['services'])
            state['complete'] = False
            atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
            print('Previous binaries and original active-service set restored. Database and private configuration were never changed.')
        except BaseException:
            print('Automatic service rollback could not be confirmed. Retain this package and private state for operator recovery.')
        raise
    print('Statistics scheduling update applied. Database, credentials, request budget, controls and Search deadline preserved.')
    return state


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--package', type=Path, default=Path(__file__).resolve().parent)
    args = parser.parse_args()
    if not hasattr(os, 'geteuid') or os.geteuid() != 0:
        raise SystemExit('Run as root on the existing Ubuntu VPS.')
    import fcntl
    os.umask(0o077)
    lock_names = ('/run/lock/roblox-trends-install.lock', '/run/lock/roblox-trends-certificate.lock',
                  '/var/lib/roblox-trends-setup/bootstrap91.lock', '/var/lib/roblox-trends-setup/statistics92.lock',
                  '/var/lib/roblox-trends-setup/quota93.lock', '/var/lib/roblox-trends-setup/universe94.lock',
                  '/var/lib/roblox-trends-setup/catalogread99.lock',
                  '/var/lib/roblox-trends-setup/statistics104.lock')
    with contextlib.ExitStack() as stack:
        for name in lock_names:
            descriptor = os.open(name, os.O_RDWR | os.O_CREAT | os.O_NOFOLLOW, 0o600)
            lock = stack.enter_context(os.fdopen(descriptor, 'a'))
            if os.fstat(lock.fileno()).st_uid != 0:
                raise RuntimeError('Deployment lock is not root owned.')
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        provision = json.loads(regular(Path('/var/lib/roblox-trends-setup/state.json')))
        return apply(args.package.resolve(), checker=lambda: check_health(provision['public_ip']))


class DockerDatabase:
    def __init__(self, installation, root=Path('/')):
        self.installation = installation
        self.root = root

    def verify(self):
        container = json.loads(run_private(['docker', 'container', 'inspect', CONTAINER]))[0]
        volume = json.loads(run_private(['docker', 'volume', 'inspect', VOLUME]))[0]
        mounts = container.get('Mounts', [])
        storage = [item for item in mounts if item.get('Type') == 'volume']
        password = [item for item in mounts if item.get('Destination') == '/run/secrets/postgres-password']
        config = container.get('Config', {})
        host = container.get('HostConfig', {})
        if (config.get('Labels', {}).get(LABEL) != self.installation
            or volume.get('Labels', {}).get(LABEL) != self.installation
            or config.get('Image') != POSTGRES_IMAGE or not container.get('State', {}).get('Running')
            or host.get('NetworkMode') not in ('bridge', 'default')
            or host.get('NanoCpus') != 200000000 or host.get('Memory') != 1073741824
            or host.get('PortBindings') != {'5432/tcp': [{'HostIp': '127.0.0.1', 'HostPort': '55432'}]}
            or len(storage) != 1 or storage[0].get('Name') != VOLUME
            or storage[0].get('Destination') != '/var/lib/postgresql'
            or len(mounts) != 2 or len(password) != 1 or password[0].get('RW')
            or password[0].get('Source') != '/var/lib/roblox-trends-setup/postgres-password'):
            raise RuntimeError('Owned PostgreSQL Docker topology differs; no database operation permitted.')
        private_owned(self.root / 'var/lib/roblox-trends-setup/postgres-password', 0o600)

    def sql(self, sql):
        transaction = "BEGIN READ ONLY; SET LOCAL statement_timeout='10s'; SET LOCAL lock_timeout='1s'; " + sql + " ROLLBACK;"
        return run_private(["docker", "exec", "-i", "--user", "postgres", CONTAINER,
                            "psql", "-X", "-q", "-v", "ON_ERROR_STOP=1", "-U", "postgres", "-d", "trends", "-At"],
                           data=transaction.encode(), timeout=30).decode().strip()

    def schema(self):
        if self.sql('SELECT current_database();') != 'trends':
            raise RuntimeError('Unexpected database identity.')
        return sorted(self.sql('SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";').splitlines())


if __name__ == '__main__':
    main()
