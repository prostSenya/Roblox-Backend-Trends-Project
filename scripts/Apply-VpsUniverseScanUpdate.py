#!/usr/bin/env python3
"""Apply the verified Universe scan delta to the existing owned Task 92 VPS.

The operator explicitly launches this installer. It quiesces application services,
backs up the owned Docker database, applies one additive migration and restores
the original active-service set. Failure rolls back binaries/configuration, never
destructively restores or downgrades the database. Private data is not logged.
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
PREDECESSOR_ID = 'cfd79bce0ad0fa74'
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
    descriptor, temporary = tempfile.mkstemp(prefix='.universe94-', dir=path.parent)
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
    temporary = link.with_name('.universe94-current-' + uuid.uuid4().hex)
    temporary.symlink_to(release, target_is_directory=True)
    os.replace(temporary, link)


def verify_manifest(package):
    manifest = json.loads(regular(package / 'manifest.json'))
    expected = dict(manifest)
    update_id = expected.pop('updateId', '')
    if not re.fullmatch('[a-f0-9]{16}', update_id) or sha(json.dumps(expected, sort_keys=True).encode())[:16] != update_id:
        raise RuntimeError('Invalid update manifest identity.')
    if (manifest.get('format'), manifest.get('baselineArchiveSha256'), manifest.get('runtime'),
        manifest.get('contracts'), manifest.get('previousMigrationCount'), manifest.get('migrationCount'),
        manifest.get('predecessorUpdateId')) != (2, BASELINE_SHA, '10.0.13', '1.1.0', 23, 24, PREDECESSOR_ID):
        raise RuntimeError('Unexpected update compatibility contract.')
    if (manifest.get('previousMigrationIds') != list(PREVIOUS_MIGRATIONS)
        or manifest.get('migrationIds') != sorted((*PREVIOUS_MIGRATIONS, MIGRATION_ID))):
        raise RuntimeError('Unexpected migration identities.')
    baseline = manifest.get('baselineFiles', {})
    if not isinstance(baseline, dict) or not baseline:
        raise RuntimeError('Missing baseline inventory.')
    for name, expected_sha in baseline.items():
        if not re.fullmatch(r'(api|worker)/[A-Za-z0-9_.-]+', name) or not re.fullmatch('[a-f0-9]{64}', expected_sha):
            raise RuntimeError('Invalid baseline inventory.')
    files = manifest.get('files', [])
    if not 1 <= len(files) <= 48 or len({item['path'] for item in files}) != len(files):
        raise RuntimeError('Invalid update file count.')
    for item in files:
        name = item['path']
        if (not re.fullmatch(r'(api|worker)/Roblox[A-Za-z0-9.]*\.(dll|deps\.json|runtimeconfig\.json)', name)
            or name.endswith('/Roblox.Trends.Contracts.dll') or not 0 < item['bytes'] <= 32 * 1024 * 1024
            or baseline.get(name) != item['oldSha256']):
            raise RuntimeError('Invalid overlay path or baseline hash.')
        payload = regular(package / 'payload' / name)
        if len(payload) != item['bytes'] or sha(payload) != item['newSha256']:
            raise RuntimeError('Overlay payload hash mismatch: ' + name)
    migration = manifest.get('migrationSql', {})
    if migration.get('path') != 'db/universe-scan.sql' or migration.get('id') != MIGRATION_ID:
        raise RuntimeError('Unexpected migration SQL identity.')
    sql = regular(package / migration['path'])
    if not 0 < len(sql) <= 1024 * 1024 or len(sql) != migration.get('bytes') or sha(sql) != migration.get('sha256'):
        raise RuntimeError('Migration SQL payload hash mismatch.')
    return manifest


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


def connection_identity(config):
    # Original provisioning generates a fixed local endpoint and an unquoted hex password.
    # Refuse an operator-replaced or ambiguous endpoint rather than guessing its target.
    value = config.get('ConnectionStrings', {}).get('Trends')
    if not isinstance(value, str):
        raise RuntimeError('Existing database connection is missing.')
    fields = {}
    for part in value.split(';'):
        if not part.strip():
            continue
        key, separator, data = part.partition('=')
        key = key.strip().lower()
        if not separator or key in fields:
            raise RuntimeError('Ambiguous existing database connection; details suppressed.')
        fields[key] = data.strip()
    if (fields.get('host'), fields.get('port'), fields.get('database'), fields.get('username')) != (
        '127.0.0.1', '55432', 'trends', 'trends_runtime'):
        raise RuntimeError('Database endpoint differs from the owned VPS topology; details suppressed.')
    return 'trends'


def planned_config(original, relative):
    config = json.loads(original)
    connection_identity(config)
    if config.get('Roblox', {}).get('SharedBudget', {}).get('Enabled') is not True:
        raise RuntimeError('Existing shared Roblox request budget must remain enabled.')
    if relative == 'api':
        return original
    worker = config.setdefault('Worker', {})
    role = 'scheduler' if relative == 'worker/scheduler' else 'collection'
    if worker.get('Role') != role or worker.get('SourceId', 'roblox') != 'roblox':
        raise RuntimeError('Unexpected existing worker identity.')
    worker['EnableCatalogMonitoring'] = True
    worker.setdefault('CatalogStatistics', {})['Enabled'] = True
    scan = config['Roblox'].setdefault('UniverseScan', {})
    if not isinstance(scan, dict):
        raise RuntimeError('Invalid existing Universe scan settings.')
    scan['Enabled'] = True
    for key, default, minimum, maximum in (
        ('MaximumBatchesPerDay', 2000, 1, 20000), ('MaximumRecheckBatchesPerDay', 100, 0, 2000),
        ('EmptyBatchesBeforePause', 4, 2, 100), ('RecheckDays', 7, 1, 14)):
        value = scan.setdefault(key, default)
        if type(value) is not int or not minimum <= value <= maximum:
            raise RuntimeError('Invalid existing Universe scan bound: ' + key)
    seed = scan.get('StartingUniverseId')
    if seed is not None and (type(seed) is not int or not 0 < seed < 9223372036854775807 - 50):
        raise RuntimeError('Invalid existing Universe scan start.')
    return (json.dumps(config, indent=2) + '\n').encode()


def run_private(args, *, data=None, timeout=120):
    try:
        result = subprocess.run(args, input=data, capture_output=True, timeout=timeout)
    except (OSError, subprocess.TimeoutExpired):
        raise RuntimeError('Owned deployment command failed; private details suppressed.') from None
    if result.returncode:
        raise RuntimeError('Owned deployment command failed; private details suppressed.')
    return result.stdout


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
            or host.get('PortBindings') != {'5432/tcp': [{'HostIp': '127.0.0.1', 'HostPort': '55432'}]}
            or len(storage) != 1 or storage[0].get('Name') != VOLUME
            or storage[0].get('Destination') != '/var/lib/postgresql'
            or len(mounts) != 2 or len(password) != 1 or password[0].get('RW')
            or password[0].get('Source') != '/var/lib/roblox-trends-setup/postgres-password'):
            raise RuntimeError('Owned PostgreSQL Docker topology differs; no database operation permitted.')
        private_owned(self.root / 'var/lib/roblox-trends-setup/postgres-password', 0o600)

    def sql(self, sql):
        return run_private(['docker', 'exec', '-i', '--user', 'postgres', CONTAINER,
                            'psql', '-X', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', 'trends', '-At'],
                           data=sql.encode(), timeout=300).decode().strip()

    def schema(self):
        if self.sql('SELECT current_database();') != 'trends':
            raise RuntimeError('Unexpected database identity.')
        return sorted(self.sql('SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";').splitlines())

    def dump(self, destination):
        if destination.exists() or destination.is_symlink():
            raise RuntimeError('Database backup destination already exists.')
        descriptor = os.open(destination, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
        try:
            with os.fdopen(descriptor, 'wb') as stream:
                result = subprocess.run(['docker', 'exec', '--user', 'postgres', CONTAINER,
                                         'pg_dump', '-U', 'postgres', '-d', 'trends', '--format=custom'],
                                        stdout=stream, stderr=subprocess.PIPE, timeout=900)
                stream.flush()
                os.fsync(stream.fileno())
            if result.returncode:
                raise RuntimeError('Owned database backup failed; private details suppressed.')
            self.validate_dump(destination)
        except BaseException:
            # Only the newly created incomplete file is removed; the database is never restored.
            if destination.is_file() and not destination.is_symlink():
                destination.unlink()
            raise

    def validate_dump(self, path):
        private_owned(path, 0o600)
        if path.stat().st_size == 0:
            raise RuntimeError('Database backup is empty.')
        with path.open('rb') as stream:
            result = subprocess.run(['docker', 'exec', '-i', '--user', 'postgres', CONTAINER,
                                     'pg_restore', '--list'], stdin=stream,
                                    stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=120)
        if result.returncode or not result.stdout.strip():
            raise RuntimeError('Database backup catalog validation failed; private details suppressed.')

    def migrate(self, sql):
        self.sql(sql.decode())
        self.sql('GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE universe_scan_candidates TO trends_runtime; '
                 'GRANT SELECT ON TABLE universe_candidate_eligibility TO trends_runtime;')
        self.verify_permissions()

    def verify_permissions(self):
        self.sql('BEGIN; SET LOCAL ROLE trends_runtime; '
                 'SELECT universe_id FROM universe_scan_candidates LIMIT 0; '
                 'SELECT universe_id FROM universe_candidate_eligibility LIMIT 0; COMMIT;')
        if self.sql("SELECT has_table_privilege('trends_runtime','universe_scan_candidates','INSERT') "
                    "AND has_table_privilege('trends_runtime','universe_scan_candidates','UPDATE') "
                    "AND has_table_privilege('trends_runtime','universe_scan_candidates','DELETE');") != 't':
            raise RuntimeError('Runtime role lacks required campaign write permissions.')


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
            for route in ('/health/live', '/health/ready'):
                request = urllib.request.Request('https://' + address + ':8443' + route,
                    headers={'Authorization': 'Bearer ' + credential['BearerToken']})
                with urllib.request.urlopen(request, timeout=5) as response:
                    if response.status != 200:
                        raise RuntimeError('HTTPS readiness failed.')
            successes += 1
            if successes == 3:
                return
        except Exception:
            successes = 0
        time.sleep(2)
    raise RuntimeError('Trusted HTTPS readiness failed the stability check.')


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
    predecessor = json.loads(regular(state_dir / 'statistics92.json'))
    private_owned(state_dir / 'statistics92.json', 0o600)
    if (predecessor.get('updateId') != PREDECESSOR_ID or predecessor.get('complete') is not True
        or predecessor.get('installation') != provision['installation']):
        raise RuntimeError('Completed owned Task 92 predecessor is required.')
    link, releases = install / 'current', install / 'releases'
    plain_directory(releases)
    if not link.is_symlink():
        raise RuntimeError('Expected the existing current release symlink.')
    current = link.resolve(strict=True)
    if current.parent != releases.resolve():
        raise RuntimeError('Current release is outside the installation release directory.')
    state_file = state_dir / 'universe94.json'
    update_release = releases / ('universe94-' + manifest['updateId'])
    services = services or SystemdServices()
    database = database or DockerDatabase(provision['installation'], root)
    actual_services = services.snapshot()
    if not set(SERVICES) <= set(actual_services) or any(type(value) is not bool for value in actual_services.values()):
        raise RuntimeError('Invalid application service inventory.')
    if state_file.exists() or state_file.is_symlink():
        state = json.loads(regular(state_file))
        private_owned(state_file, 0o600)
        if state.get('updateId') != manifest['updateId'] or state.get('installation') != provision['installation']:
            raise RuntimeError('Another Universe update owns this state; manual review required.')
        if set(state.get('services', {})) != set(actual_services):
            raise RuntimeError('Application service inventory changed since update; manual review required.')
    else:
        state = {'updateId': manifest['updateId'], 'installation': provision['installation'],
                 'predecessorUpdateId': PREDECESSOR_ID, 'oldRelease': str(current),
                 'complete': False, 'services': actual_services, 'migrationStarted': False}
    prior = Path(state['oldRelease'])
    if prior != releases.resolve() / ('statistics92-' + PREDECESSOR_ID) or current not in (prior, update_release):
        raise RuntimeError('Current release differs from the verified Task 92 predecessor or this update.')
    verify_release_inventory(prior, manifest['baselineFiles'])
    expected_inventory = dict(manifest['baselineFiles'])
    if current == update_release:
        expected_inventory.update({item['path']: item['newSha256'] for item in manifest['files']})
    verify_release_inventory(current, expected_inventory)
    changes = []
    for relative in CONFIGS:
        path = configs / relative / 'appsettings.json'
        content = regular(path)
        private_owned(path, 0o640)
        updated = planned_config(content, relative)
        known = state.get('configHashes', {}).get(relative)
        if known and (sha(content) not in (known['old'], known['new']) or sha(updated) != known['new']):
            raise RuntimeError('Private configuration changed since update; details suppressed.')
        changes.append((path, relative, content, updated, path.stat()))
    database.verify()
    schema = database.schema()
    if schema not in (manifest['previousMigrationIds'], manifest['migrationIds']):
        raise RuntimeError('Database migration history differs; explicit review is required.')
    if schema == manifest['migrationIds'] and not state.get('migrationStarted'):
        raise RuntimeError('Schema 24 was applied outside this update; explicit review is required.')
    backup_dir = state_dir / ('universe94-backup-' + manifest['updateId'])
    if backup_dir.is_symlink():
        raise RuntimeError('Backup directory symlink rejected.')
    if state.get('complete'):
        if current != update_release or schema != manifest['migrationIds']:
            raise RuntimeError('Completed update was changed outside this installer.')
        if any(sha(content) != state['configHashes'][relative]['new'] for _, relative, content, _, _ in changes):
            raise RuntimeError('Completed update configuration changed outside this installer.')
        database.verify_permissions()
        services.verify(actual_services)
        if actual_services['roblox-trends-api.service']:
            checker()
        print('Already applied; Universe scan configuration and original service active set preserved.')
        return state
    if not state.get('configHashes'):
        state['configHashes'] = {relative: {'old': sha(original), 'new': sha(updated)}
                                 for _, relative, original, updated, _ in changes}
        atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
    backup_dir.mkdir(mode=0o700, exist_ok=True)
    plain_directory(backup_dir)
    if hasattr(os, 'geteuid') and (backup_dir.stat().st_uid != 0 or stat.S_IMODE(backup_dir.stat().st_mode) & ~0o700):
        raise RuntimeError('Expected private root-owned backup directory.')
    originals = {}
    for path, relative, original, updated, metadata in changes:
        destination = backup_dir / (relative.replace('/', '-') + '.json')
        if destination.exists() or destination.is_symlink():
            private_owned(destination, 0o600)
            if file_sha(destination) != state['configHashes'][relative]['old']:
                raise RuntimeError('Private backup differs; manual recovery required.')
        else:
            if sha(original) != state['configHashes'][relative]['old']:
                raise RuntimeError('Original private backup is missing; manual recovery required.')
            atomic(destination, original)
        originals[relative] = regular(destination)
    if update_release.exists() or update_release.is_symlink():
        plain_directory(update_release)
        inventory = dict(manifest['baselineFiles'])
        inventory.update({item['path']: item['newSha256'] for item in manifest['files']})
        verify_release_inventory(update_release, inventory)
    else:
        staging = releases / ('.universe94-' + uuid.uuid4().hex)
        shutil.copytree(prior, staging, copy_function=shutil.copy2)
        for item in manifest['files']:
            destination = staging / item['path']
            atomic(destination, regular(package / 'payload' / item['path']), destination.stat())
        staging.rename(update_release)
    try:
        print('Stopping application writers before database backup and migration...')
        services.stop(state['services'])
        # Check schema again only after every application writer has stopped.
        schema = database.schema()
        if schema not in (manifest['previousMigrationIds'], manifest['migrationIds']):
            raise RuntimeError('Database schema changed during update.')
        backup = backup_dir / 'database-before-universe-scan.dump'
        previous_backup = None
        if state.get('databaseBackup'):
            known = state['databaseBackup']
            if not re.fullmatch(r'database-before-universe-scan(?:-[a-f0-9]{32})?\.dump', known.get('path', '')):
                raise RuntimeError('Invalid database backup journal identity.')
            backup = backup_dir / known['path']
            if not backup.exists() or file_sha(backup) != known.get('sha256'):
                raise RuntimeError('Verified database backup changed or is missing; no migration permitted.')
            database.validate_dump(backup)
            if schema == manifest['previousMigrationIds']:
                # A prior failed attempt restored the old writers; their database may
                # have changed. Preserve that snapshot, then capture this attempt too.
                previous_backup = dict(known)
                backup = backup_dir / ('database-before-universe-scan-' + uuid.uuid4().hex + '.dump')
                print('Refreshing the private backup for this schema 23 retry...')
                database.dump(backup)
        else:
            if schema != manifest['previousMigrationIds']:
                raise RuntimeError('Original schema backup is missing; no replacement backup is permitted.')
            if backup.exists() or backup.is_symlink():
                # A killed pg_dump may leave a readable TOC with truncated data blocks.
                # Only a successful dump followed by a durable hash is a valid backup.
                private_owned(backup, 0o600)
                backup.rename(backup.with_name('interrupted-unverified-' + uuid.uuid4().hex + '.dump'))
            print('Creating and validating the private PostgreSQL backup...')
            database.dump(backup)
        if previous_backup:
            state.setdefault('previousDatabaseBackups', []).append(previous_backup)
        state['databaseBackup'] = {'path': backup.name, 'sha256': file_sha(backup), 'bytes': backup.stat().st_size}
        atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
        state['migrationStarted'] = True
        atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
        print('Applying additive schema migration 23 to 24...')
        database.migrate(regular(package / manifest['migrationSql']['path']))
        if database.schema() != manifest['migrationIds']:
            raise RuntimeError('Migration did not produce the exact expected schema.')
        state['migrationComplete'] = True
        atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
        for path, relative, original, updated, metadata in changes:
            if original != updated:
                atomic(path, updated, metadata)
        switch(link, update_release)
        services.restore(state['services'])
        services.verify(state['services'])
        if state['services']['roblox-trends-api.service']:
            checker()
        services.verify(state['services'])
        state['complete'] = True
        atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
    except BaseException:
        try:
            services.stop(state['services'])
            switch(link, prior)
            for path, relative, original, updated, metadata in changes:
                if regular(path) != originals[relative]:
                    atomic(path, originals[relative], metadata)
            services.restore(state['services'])
            state['complete'] = False
            atomic(state_file, (json.dumps(state, indent=2) + '\n').encode())
            print('Previous binaries/configuration and original active-service set restored. '
                  'The additive database schema is preserved; no automatic database restore was performed.')
        except BaseException:
            print('Automatic rollback could not be confirmed. Services may remain stopped; '
                  'retain the private update state and rerun this exact package or perform operator recovery.')
        raise
    print('Universe scan update applied. Private database backup retained; credentials, request budget and Search deadline preserved.')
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
                  '/var/lib/roblox-trends-setup/quota93.lock', '/var/lib/roblox-trends-setup/universe94.lock')
    with contextlib.ExitStack() as stack:
        for name in lock_names:
            descriptor = os.open(name, os.O_RDWR | os.O_CREAT | os.O_NOFOLLOW, 0o600)
            lock = stack.enter_context(os.fdopen(descriptor, 'a'))
            if os.fstat(lock.fileno()).st_uid != 0:
                raise RuntimeError('Deployment lock is not root owned.')
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        provision = json.loads(regular(Path('/var/lib/roblox-trends-setup/state.json')))
        return apply(args.package.resolve(), checker=lambda: check_health(provision['public_ip']))


if __name__ == '__main__':
    main()
