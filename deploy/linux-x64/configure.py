#!/usr/bin/env python3
"""Fresh, owned VPS provisioning. Secrets stay on the target host, never in the package."""
import argparse
import base64
import contextlib
import datetime as dt
import hashlib
import http.client
import ipaddress
import json
import os
from pathlib import Path
import pwd
import grp
import re
import secrets
import shutil
import socket
import ssl
import subprocess
import sys
import time
import urllib.error
import urllib.request
import uuid

ROOT = Path('/opt/roblox-trends')
CONFIG = Path('/etc/roblox-trends')
STATE_ROOT = Path('/var/lib/roblox-trends-setup')
ACCESS = Path('/root/roblox-trends-access')
STATE_FILE = STATE_ROOT / 'state.json'
LINEAGE = Path('/etc/letsencrypt/live/roblox-trends-ip')
CONTAINER = 'roblox-trends-postgres'
VOLUME = 'roblox-trends-postgres-data'
LABEL = 'com.roblox-trends.installation'
POSTGRES_IMAGE = 'postgres:18.6-bookworm@sha256:bbf83594798e144bff365a9c191c5d779f181fb3135902064ab8ff11918020fc'
DB_PORT = 55432
POSTGRES_NANO_CPUS = 200_000_000
EXPECTED_CPU_COUNT = 2
ROLES = {'analysis': 'analysis', 'collection-roblox': 'collection', 'cleanup': 'cleanup', 'scheduler': 'scheduler'}
UNITS = ['roblox-trends-api'] + ['roblox-trends-worker@' + role for role in ROLES]


def run(args, *, data=None, sensitive=False, capture=True):
    result = subprocess.run([str(x) for x in args], input=data, text=True,
                            stdout=subprocess.PIPE if capture else None,
                            stderr=subprocess.PIPE if capture else None, check=False)
    if result.returncode:
        detail = ' (details suppressed: contains credentials)' if sensitive else '\n' + (result.stderr or '')[-1800:]
        raise RuntimeError(f'{Path(str(args[0])).name} failed with exit {result.returncode}{detail}')
    return (result.stdout or '').strip()


def private_write(path, value, mode=0o600, group=None):
    path = Path(path)
    if path.is_symlink():
        raise RuntimeError(f'Refusing symlink: {path}')
    temporary = path.with_name(path.name + '.new-' + uuid.uuid4().hex)
    descriptor = os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_EXCL, mode)
    with os.fdopen(descriptor, 'w', encoding='utf-8', newline='\n') as output:
        output.write(value)
        output.flush()
        os.fsync(output.fileno())
    if group is not None:
        os.chown(temporary, 0, group)
    os.chmod(temporary, mode)
    os.replace(temporary, path)


def protected_directory(path, mode=0o700, group=None):
    path = Path(path)
    if path.is_symlink():
        raise RuntimeError(f'Refusing symlink: {path}')
    path.mkdir(parents=True, exist_ok=True)
    os.chmod(path, mode)
    os.chown(path, 0, 0 if group is None else group)


def load_state():
    if STATE_FILE.is_symlink() or not STATE_FILE.is_file():
        raise RuntimeError('No owned installation state; nothing was changed.')
    if STATE_FILE.stat().st_uid != 0 or STATE_FILE.stat().st_mode & 0o077:
        raise RuntimeError('Installation state must be root-owned mode 0600.')
    state = json.loads(STATE_FILE.read_text())
    if state.get('format') != 1 or not re.fullmatch('[a-f0-9]{32}', state.get('installation', '')):
        raise RuntimeError('Unrecognized installation state.')
    return state


def save_state(state):
    private_write(STATE_FILE, json.dumps(state, indent=2) + '\n')


def online_cpu_count():
    return len(os.sched_getaffinity(0)) if hasattr(os, 'sched_getaffinity') else os.cpu_count()


def package_files(package):
    """Check bytes and refuse path traversal/symlinks before privileged changes."""
    package = Path(package).resolve()
    if any(item.is_symlink() for item in package.rglob('*')):
        raise RuntimeError('Package contains a symlink; use the original extracted archive.')
    expected = {}
    for line in (package / 'SHA256SUMS').read_text(encoding='utf-8').splitlines():
        match = re.fullmatch(r'([0-9a-f]{64}) [ *](.+)', line)
        if not match:
            raise RuntimeError('Invalid SHA256SUMS entry.')
        digest, name = match.groups()
        relative = Path(name)
        if relative.is_absolute() or '..' in relative.parts or name in expected:
            raise RuntimeError('Unsafe or duplicate package path.')
        target = package / relative
        if target.is_symlink() or package not in target.resolve().parents:
            raise RuntimeError('Package symlink/path escape.')
        if hashlib.sha256(target.read_bytes()).hexdigest() != digest:
            raise RuntimeError(f'Package checksum mismatch: {name}')
        expected[name] = digest
    required = ['app/api/RobloxTrendsWebApi', 'app/worker/Roblox.Trends.Worker',
                'db/deploy.sql', 'configure.py', 'install.sh', 'deploy-certificate.sh',
                'status.sh', 'roblox-trends.slice', 'roblox-trends-api.service', 'roblox-trends-worker@.service']
    if any(name not in expected for name in required):
        raise RuntimeError('Incomplete package manifest.')
    actual = {str(item.relative_to(package)).replace(os.sep, '/')
              for item in package.rglob('*') if item.is_file()}
    if actual != set(expected) | {'SHA256SUMS'}:
        raise RuntimeError('Unlisted package files; use the original extracted archive.')
    return expected, hashlib.sha256((package / 'SHA256SUMS').read_bytes()).hexdigest()


def new_state(public_ip, client_ip, package_hash, schema_hash):
    credentials = []
    tokens = []
    expiry = (dt.datetime.now(dt.timezone.utc) + dt.timedelta(days=90)).isoformat().replace('+00:00', 'Z')
    for number in (1, 2):
        token = base64.urlsafe_b64encode(secrets.token_bytes(32)).decode().rstrip('=')
        tokens.append(token)
        credentials.append({'Subject': f'researcher_{number}', 'DisplayName': f'Researcher {number}',
                            'TokenSha256': hashlib.sha256(token.encode()).hexdigest(), 'ExpiresAtUtc': expiry,
                            'Permissions': ['research.read', 'research.write'] + (['scheduler.control'] if number == 1 else [])})
    return {'format': 1, 'installation': uuid.uuid4().hex, 'public_ip': public_ip, 'client_ip': client_ip,
            'package_hash': package_hash, 'schema_hash': schema_hash, 'schema_ready': False,
            'admin_password': secrets.token_hex(32), 'runtime_password': secrets.token_hex(32),
            'control_token': secrets.token_urlsafe(32), 'researcher_tokens': tokens, 'credentials': credentials}


def application_configs(state):
    connection = (f'Host=127.0.0.1;Port={DB_PORT};Database=trends;Username=trends_runtime;'
                  f'Password={state["runtime_password"]};Maximum Pool Size=12;Minimum Pool Size=0;Timeout=10;'
                  'Command Timeout=30;Include Error Detail=false')
    common = {'ConnectionStrings': {'Trends': connection},
              'Roblox': {'SharedBudget': {'Enabled': True, 'RequestsPerMinute': 24, 'MinimumIntervalMs': 2500}},
              'Worker': {'EnableCatalogMonitoring': False, 'Alerts': {'Enabled': False},
                         'DashboardHistory': {'Enabled': False}, 'ResearchSchedule': {
                             family: {'Enabled': False} for family in ('Search', 'Recommendations', 'Developer', 'Lifecycle')}},
              'Logging': {'LogLevel': {'Default': 'Information', 'Microsoft.AspNetCore': 'Warning',
                          'Microsoft.EntityFrameworkCore.Database.Command': 'Warning', 'System.Net.Http.HttpClient': 'Warning'}}}
    api = json.loads(json.dumps(common))
    api.update({'RobloxTrends': {'LocalDesktop': False}, 'RemoteAccess': {'AuthEnabled': True, 'Credentials': state['credentials']},
                'AllowedHosts': state['public_ip'], 'SchedulerControl': {'WriteToken': state['control_token']},
                'Kestrel': {'Endpoints': {'Https': {'Url': 'https://0.0.0.0:8443', 'Certificate': {
                    'Path': '/etc/roblox-trends/tls/current/server.crt', 'KeyPath': '/etc/roblox-trends/tls/current/server.key'}}}}})
    workers = {}
    for instance, role in ROLES.items():
        config = json.loads(json.dumps(common))
        config['ConnectionStrings']['Trends'] = connection.replace('Maximum Pool Size=12', 'Maximum Pool Size=6')
        config['Worker'].update({'Role': role, 'SourceId': 'roblox'})
        workers[instance] = config
    return api, workers


def docker_inspect(kind, name):
    result = subprocess.run(['docker', kind, 'inspect', name], capture_output=True, text=True)
    if result.returncode == 0:
        return json.loads(result.stdout)[0]
    # Distinguish a missing resource from an unavailable daemon.
    run(['docker', 'info', '--format', '{{.ServerVersion}}'])
    if 'no such' not in result.stderr.lower():
        raise RuntimeError('Cannot inspect Docker resource: ' + name)
    return None


def check_ownership(state):
    if state and state['schema_ready'] and docker_inspect('volume', VOLUME) is None:
        raise RuntimeError('Owned database volume is missing. Restore/recovery is required; refusing an empty replacement.')
    for kind, name in (('container', CONTAINER), ('volume', VOLUME)):
        resource = docker_inspect(kind, name)
        if resource is not None:
            labels = resource.get('Config', {}).get('Labels', {}) if kind == 'container' else resource.get('Labels', {})
            if state is None or (labels or {}).get(LABEL) != state['installation']:
                raise RuntimeError(f'Existing unowned {kind} {name}; installer refuses to touch it.')
            if kind == 'container':
                host = resource['HostConfig']
                bindings = host.get('PortBindings', {})
                mounts = resource.get('Mounts', [])
                volume = [mount for mount in mounts if mount.get('Type') == 'volume']
                password = [mount for mount in mounts if mount.get('Destination') == '/run/secrets/postgres-password']
                if (resource['Config']['Image'] != POSTGRES_IMAGE or host.get('NetworkMode') not in ('bridge', 'default')
                        or bindings != {'5432/tcp': [{'HostIp': '127.0.0.1', 'HostPort': str(DB_PORT)}]}
                        or host.get('NanoCpus') != POSTGRES_NANO_CPUS
                        or len(volume) != 1 or volume[0].get('Name') != VOLUME
                        or volume[0].get('Destination') != '/var/lib/postgresql'
                        or len(mounts) != 2 or len(password) != 1 or password[0].get('RW')
                        or password[0].get('Source') != str(STATE_ROOT / 'postgres-password')):
                    raise RuntimeError('Owned PostgreSQL configuration changed; review image/mounts/ports before resuming.')
    if state is None:
        for path in (ROOT, CONFIG, ACCESS, STATE_ROOT,
                     Path('/etc/systemd/system/roblox-trends.slice'),
                     Path('/etc/systemd/system/roblox-trends-api.service'),
                     Path('/etc/systemd/system/roblox-trends-worker@.service'),
                     Path('/etc/letsencrypt/renewal-hooks/deploy/50-roblox-trends')):
            if path.exists() or path.is_symlink():
                raise RuntimeError(f'Existing {path}; this installer only creates a new installation.')
        for name in ('roblox-trends-api', 'roblox-trends-worker'):
            try:
                pwd.getpwnam(name)
            except KeyError:
                continue
            raise RuntimeError('Existing service account without owned state: ' + name)
        for folder in ('/lib/systemd/system', '/usr/lib/systemd/system'):
            for name in ('roblox-trends.slice', 'roblox-trends-api.service', 'roblox-trends-worker@.service'):
                if (Path(folder) / name).exists():
                    raise RuntimeError('Existing vendor unit; refusing replacement: ' + name)


def bootstrap_sql(state):
    password = state['runtime_password']
    if not re.fullmatch('[0-9a-f]{64}', password):
        raise RuntimeError('Invalid generated runtime credential.')
    return f"""DO $$ BEGIN
IF NOT EXISTS(SELECT FROM pg_roles WHERE rolname='trends_runtime') THEN
 CREATE ROLE trends_runtime LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD '{password}';
END IF; END $$;
REVOKE ALL ON DATABASE trends FROM PUBLIC;
GRANT CONNECT ON DATABASE trends TO trends_runtime;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO trends_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO trends_runtime;
REVOKE ALL ON TABLE "__EFMigrationsHistory" FROM trends_runtime;
GRANT SELECT ON TABLE "__EFMigrationsHistory" TO trends_runtime;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO trends_runtime;
UPDATE scheduler_control SET charts_discovery_enabled=false, charts_measurements_enabled=false,
candidate_monitoring_enabled=false, catalog_maintenance_enabled=false, revision=revision+1,
updated_at_utc=statement_timestamp() WHERE id=1;
"""


def database(state, package):
    marker = LABEL + '=' + state['installation']
    if docker_inspect('volume', VOLUME) is None:
        run(['docker', 'volume', 'create', '--label', marker, VOLUME])
    container = docker_inspect('container', CONTAINER)
    if container is None:
        with socket.socket() as probe:
            probe.bind(('127.0.0.1', DB_PORT))
        run(['docker', 'pull', POSTGRES_IMAGE], capture=False)
        run(['docker', 'create', '--name', CONTAINER, '--label', marker, '--restart', 'unless-stopped',
             '--memory', '1g', '--cpus', '0.20', '--shm-size', '128m', '-p', f'127.0.0.1:{DB_PORT}:5432',
             '-e', 'POSTGRES_DB=trends', '-e', 'POSTGRES_PASSWORD_FILE=/run/secrets/postgres-password',
             '-e', 'POSTGRES_HOST_AUTH_METHOD=scram-sha-256',
             '-v', f'{VOLUME}:/var/lib/postgresql',
             '--mount', f'type=bind,src={STATE_ROOT / "postgres-password"},dst=/run/secrets/postgres-password,readonly',
             POSTGRES_IMAGE, '-c', 'shared_buffers=128MB', '-c', 'max_connections=60', '-c', 'work_mem=4MB'])
    run(['docker', 'start', CONTAINER])
    for attempt in range(90):
        result = subprocess.run(['docker', 'exec', CONTAINER, 'pg_isready', '-h', '127.0.0.1', '-U', 'postgres', '-d', 'trends'],
                                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        if result.returncode == 0:
            break
        time.sleep(2)
    else:
        raise RuntimeError('Owned PostgreSQL did not become ready; no existing database was changed.')
    def sql(text):
        return run(['docker', 'exec', '-i', '--user', 'postgres', CONTAINER, 'psql', '-X', '-v', 'ON_ERROR_STOP=1',
                    '-U', 'postgres', '-d', 'trends', '-At'], data=text, sensitive=True)
    if not state['schema_ready']:
        sql((package / 'db/deploy.sql').read_text(encoding='utf-8'))
        sql(bootstrap_sql(state))
    expected = set(re.findall(r"VALUES\s*\('([^']+)',\s*'10\.", (package / 'db/deploy.sql').read_text()))
    actual = set(sql('SELECT "MigrationId" FROM "__EFMigrationsHistory";').splitlines())
    if actual != expected or not expected:
        raise RuntimeError('Schema history does not match package; explicit review/restore is required.')
    if not state['schema_ready']:
        state['schema_ready'] = True
        save_state(state)


def service_files(state, package):
    for name in ('roblox-trends-api', 'roblox-trends-worker'):
        try:
            account = pwd.getpwnam(name)
            if account.pw_shell != '/usr/sbin/nologin':
                raise RuntimeError('Unexpected service account shell: ' + name)
        except KeyError:
            run(['useradd', '--system', '--user-group', '--home-dir', '/nonexistent', '--shell', '/usr/sbin/nologin', name])
    api_group = grp.getgrnam('roblox-trends-api').gr_gid
    worker_group = grp.getgrnam('roblox-trends-worker').gr_gid
    protected_directory(ROOT, 0o755)
    protected_directory(ROOT / 'releases', 0o755)
    release = ROOT / 'releases' / state['package_hash'][:16]
    if not release.exists():
        release.parent.mkdir(parents=True, exist_ok=True)
        staging = release.with_name(release.name + '.stage-' + uuid.uuid4().hex)
        staging.mkdir()
        os.chmod(staging, 0o755)
        for role in ('api', 'worker'):
            shutil.copytree(package / 'app' / role, staging / role)
        (staging / 'tools').mkdir()
        for name in ('configure.py', 'deploy-certificate.sh', 'status.sh'):
            shutil.copyfile(package / name, staging / 'tools' / name)
        for item in staging.rglob('*'):
            os.chmod(item, 0o755 if item.is_dir() or item.name in ('RobloxTrendsWebApi', 'Roblox.Trends.Worker') or item.suffix == '.sh' else 0o644)
        staging.rename(release)
    link = ROOT / ('.current-' + uuid.uuid4().hex)
    link.symlink_to(release, target_is_directory=True)
    os.replace(link, ROOT / 'current')
    if state.get('configuration_ready'):
        return  # An interrupted rerun must not reset operator opt-ins, credentials or unit customizations.
    protected_directory(CONFIG, 0o751)
    api, workers = application_configs(state)
    protected_directory(CONFIG / 'api', 0o750, api_group)
    private_write(CONFIG / 'api/appsettings.json', json.dumps(api, indent=2) + '\n', 0o640, api_group)
    protected_directory(CONFIG / 'worker', 0o750, worker_group)
    for instance, config in workers.items():
        folder = CONFIG / 'worker' / instance
        protected_directory(folder, 0o750, worker_group)
        private_write(folder / 'appsettings.json', json.dumps(config, indent=2) + '\n', 0o640, worker_group)
    protected_directory(CONFIG / 'tls', 0o750, api_group)
    for name in ('roblox-trends.slice', 'roblox-trends-api.service', 'roblox-trends-worker@.service'):
        unit = (package / name).read_text()
        if name != 'roblox-trends.slice':
            unit = unit.replace('After=network-online.target', 'After=network-online.target docker.service')
        private_write(Path('/etc/systemd/system') / name, unit, 0o644)
    protected_directory(ACCESS)
    for index, token in enumerate(state['researcher_tokens'], 1):
        value = {'ApiUrl': f'https://{state["public_ip"]}:8443', 'Subject': f'researcher_{index}',
                 'BearerToken': token, 'ExpiresAtUtc': state['credentials'][index - 1]['ExpiresAtUtc']}
        if index == 1:
            value['SchedulerControlToken'] = state['control_token']
        private_write(ACCESS / f'researcher-{index}.json', json.dumps(value, indent=2) + '\n')
    run(['systemctl', 'daemon-reload'])
    run(['systemd-analyze', 'verify', '/etc/systemd/system/roblox-trends.slice',
         '/etc/systemd/system/roblox-trends-api.service',
         '/etc/systemd/system/roblox-trends-worker@.service'])
    state['configuration_ready'] = True
    save_state(state)


def deploy_certificate(state, lineage=LINEAGE):
    import fcntl
    with open('/run/lock/roblox-trends-certificate.lock', 'w') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        _deploy_certificate(state, lineage)


def _deploy_certificate(state, lineage):
    if Path(lineage).absolute() != LINEAGE:
        return  # Other Certbot lineages must not change this application.
    cert, key, fullchain = LINEAGE / 'cert.pem', LINEAGE / 'privkey.pem', LINEAGE / 'fullchain.pem'
    # x509 -checkip can print a mismatch but return zero; the verifier enforces IP SAN.
    run(['openssl', 'verify', '-verify_ip', state['public_ip'], '-purpose', 'sslserver',
         '-CApath', '/etc/ssl/certs', '-untrusted', fullchain, cert])
    run(['openssl', 'x509', '-in', cert, '-noout', '-checkend', '86400'])
    fingerprint = ['openssl', 'x509', '-noout', '-fingerprint', '-sha256', '-in']
    if run(fingerprint + [cert]) != run(fingerprint + [fullchain]):
        raise RuntimeError('Full chain contains a different leaf certificate; old pair kept.')
    public_cert = run(['openssl', 'x509', '-in', cert, '-pubkey', '-noout'])
    public_key = run(['openssl', 'pkey', '-in', key, '-pubout'], sensitive=True)
    if public_cert != public_key:
        raise RuntimeError('Certificate and private key do not match; old pair kept.')
    group = grp.getgrnam('roblox-trends-api').gr_gid
    destination = CONFIG / 'tls'
    protected_directory(destination, 0o750, group)
    digest = hashlib.sha256((LINEAGE / 'fullchain.pem').read_bytes()).hexdigest()
    generation = destination / ('pair-' + digest)
    protected_directory(generation, 0o750, group)
    private_write(generation / 'server.crt', (LINEAGE / 'fullchain.pem').read_text(), 0o640, group)
    private_write(generation / 'server.key', key.read_text(), 0o640, group)
    link = destination / ('.current-' + uuid.uuid4().hex)
    link.symlink_to(generation.name, target_is_directory=True)
    os.replace(link, destination / 'current')
    if subprocess.run(['systemctl', 'is-active', '--quiet', 'roblox-trends-api']).returncode == 0:
        run(['systemctl', 'restart', 'roblox-trends-api'])


def health(state):
    base = f'https://{state["public_ip"]}:8443'
    def request(path, authenticated=True):
        headers = {'X-Roblox-Trends-Contracts-Version': '1.1.0'}
        if authenticated:
            headers['Authorization'] = 'Bearer ' + state['researcher_tokens'][0]
        class VerifiedLoopbackHTTPS(http.client.HTTPSConnection):
            def connect(self):
                self.sock = self._context.wrap_socket(
                    socket.create_connection(('127.0.0.1', 8443), self.timeout), server_hostname=self.host)
        connection = VerifiedLoopbackHTTPS(state['public_ip'], port=8443, context=ssl.create_default_context(), timeout=15)
        try:
            connection.request('GET', path, headers=headers)
            response = connection.getresponse()
            body = response.read()
            return response.status, json.loads(body) if response.status == 200 else {}
        finally:
            connection.close()
    for attempt in range(30):
        try:
            if request('/health/ready')[0] == 200:
                break
        except (OSError, ValueError, http.client.HTTPException):
            pass
        time.sleep(2)
    else:
        raise RuntimeError('HTTPS readiness did not pass. Inspect: journalctl -u roblox-trends-api -n 40')
    if request('/health/live', False)[0] != 200 or request('/health/ready', False)[0] != 401:
        raise RuntimeError('Liveness/authentication acceptance failed.')
    for path in ('/api/v1/capabilities', '/api/v1/me'):
        code, _ = request(path)
        if code != 200:
            raise RuntimeError('Contract/identity acceptance failed: ' + path)
    if not state.get('complete'):
        code, controls = request('/api/v1/monitoring/scheduler/control')
        names = ('chartsDiscoveryEnabled', 'chartsMeasurementsEnabled', 'candidateMonitoringEnabled', 'catalogMaintenanceEnabled')
        if code != 200 or any(controls.get(name) is not False for name in names):
            raise RuntimeError('Initial scheduling controls must be paused; installer will not enable source collection.')
    for unit in UNITS:
        run(['systemctl', 'is-active', '--quiet', unit])
    print('PASS: trusted HTTPS, database readiness, authentication, capabilities, identity, API and worker services.')
    print('WinForms address: ' + base)
    print('Client credentials (root-only; do not paste into chat): ' + str(ACCESS))
    print('New database is empty; source scheduling starts paused. Existing local history was not copied.')


def install(args):
    package = Path(args.package).resolve()
    _, package_hash = package_files(package)
    os_release = dict(line.split('=', 1) for line in Path('/etc/os-release').read_text().splitlines() if '=' in line)
    if os_release.get('ID', '').strip('"') != 'ubuntu' or os_release.get('VERSION_ID', '').strip('"') != '24.04' or os.uname().machine != 'x86_64':
        raise RuntimeError('This package targets Ubuntu 24.04 x86_64.')
    if online_cpu_count() != EXPECTED_CPU_COUNT:
        raise RuntimeError(f'This resource policy requires exactly {EXPECTED_CPU_COUNT} online CPUs; nothing was changed.')
    state = load_state() if STATE_FILE.exists() else None
    check_ownership(state)
    for executable in ('docker', 'openssl', 'ufw', 'systemctl', 'systemd-analyze', 'useradd', 'apt-get'):
        if shutil.which(executable) is None:
            raise RuntimeError('Required Ubuntu tool is missing: ' + executable)
    certbot = Path('/snap/bin/certbot')
    if not certbot.is_file():
        raise RuntimeError('Certbot snap is missing. Install: snap install --classic certbot; then rerun.')
    version = re.search(r'(\d+)\.(\d+)\.(\d+)', run([certbot, '--version']))
    if not version or tuple(map(int, version.groups())) < (5, 3, 0):
        raise RuntimeError('Certbot 5.3 or newer is required for an IP certificate.')
    if state:
        if state['package_hash'] != package_hash:
            raise RuntimeError('A different package is already installed. Upgrades require a separate reviewed procedure.')
    else:
        client_ip = args.client_ip or os.environ.get('SSH_CONNECTION', '').split(' ')[0]
        public_ip = str(ipaddress.IPv4Address(args.public_ip))
        client_ip = str(ipaddress.ip_address(client_ip))
        state = new_state(public_ip, client_ip, package_hash, hashlib.sha256((package / 'db/deploy.sql').read_bytes()).hexdigest())
    if args.check_only:
        print('Preflight PASS: package, OS and resource ownership. No provisioning performed.')
        return
    if state.get('complete'):
        print('This package is already installed; preserving all configuration and data.')
        health(state)
        return
    protected_directory(STATE_ROOT)
    save_state(state)
    private_write(STATE_ROOT / 'postgres-password', state['admin_password'] + '\n')
    print('[1/6] Preparing Ubuntu dependencies and owned PostgreSQL...')
    run(['apt-get', 'update'], capture=False)
    run(['apt-get', 'install', '-y', 'ca-certificates', 'curl', 'openssl', 'libicu74', 'libssl3t64',
         'libgssapi-krb5-2', 'zlib1g', 'libstdc++6'], capture=False)
    run(['systemctl', 'enable', '--now', 'docker'])
    database(state, package)
    print('[2/6] Installing API, workers and private configuration...')
    service_files(state, package)
    print('[3/6] Obtaining trusted HTTPS certificate (email/terms may be requested)...')
    run([certbot, 'certonly', '--standalone', '--preferred-challenges', 'http', '--preferred-profile', 'shortlived',
         '--ip-address', state['public_ip'], '--cert-name', 'roblox-trends-ip', '--keep-until-expiring'], capture=False)
    deploy_certificate(state)
    hook = Path('/etc/letsencrypt/renewal-hooks/deploy/50-roblox-trends')
    hook.parent.mkdir(parents=True, exist_ok=True)
    private_write(hook, (package / 'deploy-certificate.sh').read_text(), 0o700)
    run(['systemctl', 'is-active', '--quiet', 'snap.certbot.renew.timer'])
    print('[4/6] Testing certificate renewal and installation hook...')
    run([certbot, 'renew', '--cert-name', 'roblox-trends-ip', '--dry-run', '--run-deploy-hooks'], capture=False)
    print('[5/6] Starting backend and allowing this computer through the firewall...')
    run(['ufw', 'allow', 'from', state['client_ip'], 'to', 'any', 'port', '8443', 'proto', 'tcp'])
    run(['systemctl', 'enable', '--now'] + UNITS)
    print('[6/6] Checking HTTPS, database and authentication...')
    health(state)
    state['complete'] = True
    save_state(state)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    actions = parser.add_subparsers(dest='action', required=True)
    installation = actions.add_parser('install')
    installation.add_argument('--package', required=True)
    installation.add_argument('--public-ip', default='168.113.171.225')
    installation.add_argument('--client-ip')
    installation.add_argument('--check-only', action='store_true')
    actions.add_parser('status')
    certificate = actions.add_parser('certificate')
    certificate.add_argument('--lineage', default=str(LINEAGE))
    args = parser.parse_args()
    if os.geteuid() != 0:
        parser.error('Run as root on the VPS.')
    # Only one provisioning/certificate handoff can update host configuration at a time.
    import fcntl
    with contextlib.ExitStack() as stack:
        if args.action == 'install':
            lock = stack.enter_context(open('/run/lock/roblox-trends-install.lock', 'w'))
            fcntl.flock(lock, fcntl.LOCK_EX)
        try:
            if args.action == 'install':
                install(args)
            elif args.action == 'certificate':
                deploy_certificate(load_state(), args.lineage)
            else:
                health(load_state())
        except (OSError, ValueError, RuntimeError, KeyError) as error:
            print('STOP: ' + str(error), file=sys.stderr)
            print('Progress and owned database are preserved. Correct the reported problem and rerun the SAME package.', file=sys.stderr)
            return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
