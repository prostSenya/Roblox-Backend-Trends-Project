#!/usr/bin/env python3
"""Owned Docker PG/native Linux acceptance. No public providers, user DB or real CA."""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import ssl
import subprocess
import sys
import time
import types
import urllib.error
import urllib.request
import uuid

TLS_PROBE = r'''
import json, ssl, time, urllib.request, urllib.error
from pathlib import Path
tokens = json.loads(Path('/fixture/client.json').read_text())
context = ssl.create_default_context(cafile='/fixture/tls/ca.crt')
def request(path, token=None, tls=context):
    headers = {'X-Roblox-Trends-Contracts-Version': '1.1.0'}
    if token:
        headers['Authorization'] = 'Bearer ' + token
    try:
        with urllib.request.urlopen(urllib.request.Request('https://127.0.0.1:8443' + path, headers=headers), context=tls, timeout=5) as response:
            return response.status, json.load(response)
    except urllib.error.HTTPError as error:
        return error.code, {}
for attempt in range(45):
    try:
        if request('/health/live')[0] == 200:
            break
    except (OSError, ValueError):
        pass
    time.sleep(1)
else:
    raise RuntimeError('Native API trusted HTTPS startup failed')
assert request('/health/live')[0] == 200
assert request('/health/ready')[0] == 401
assert request('/health/ready', tokens[0])[0] == 200
assert request('/health/ready', 'unknown-token')[0] == 401
checks = {'trusted_https_live_ready_authentication': True}
try:
    request('/health/live', tls=ssl.create_default_context())
except urllib.error.URLError as error:
    assert isinstance(error.reason, ssl.SSLCertVerificationError), repr(error.reason)
    checks['untrusted_tls_rejected'] = True
else:
    raise RuntimeError('Unexpected trust of synthetic CA')
for number, token in enumerate(tokens, 1):
    code, identity = request('/api/v1/me', token)
    assert code == 200 and identity['subject'] == f'researcher_{number}', identity
    code, capabilities = request('/api/v1/capabilities', token)
    assert code == 200 and capabilities['contractsVersion'] == '1.1.0', capabilities
checks['two_identities_contracts11_capabilities'] = True
print(json.dumps(checks))
'''


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--package', required=True, type=Path)
    parser.add_argument('--output', type=Path)
    parser.add_argument('--catalog-statistics', action='store_true', help='Also start opted-in scheduler/collection with paused controls.')
    args = parser.parse_args()
    repository = Path(__file__).resolve().parent.parent
    package = args.package.resolve()
    output = (args.output or repository / 'artifacts/verification/task90' /
              ('runtime-smoke-' + time.strftime('%Y%m%d-%H%M%S'))).resolve()
    output.mkdir(parents=True, exist_ok=False)
    fixture = output / 'fixture'
    fixture.mkdir()
    docker_command = shutil.which('docker')
    if not docker_command:
        raise RuntimeError('Docker CLI is not available on PATH.')
    docker = Path(docker_command)
    docker_bin = docker.parent
    environment = dict(os.environ)
    environment['PATH'] = str(docker_bin) + os.pathsep + environment['PATH']
    identifier = uuid.uuid4().hex[:12]
    prefix = 'trends90-' + identifier
    label = 'com.roblox-trends.acceptance=' + identifier
    network = prefix + '-net'
    postgres = prefix + '-pg'
    api_name = prefix + '-api'
    worker_name = prefix + '-analysis'
    containers = []
    network_created = False
    private_values = []
    manifest = {'installation': identifier, 'passed': False, 'checks': {}, 'cleanup': False,
                'scope': 'Owned internal Docker network, PostgreSQL and native Linux API/analysis; no systemd/VPS/realCA/providers.',
                'package': str(package), 'failures': []}

    def redact(value):
        for secret in private_values:
            value = value.replace(secret, '<REDACTED>')
        return value

    def command(arguments, data=None, expected=0):
        result = subprocess.run([str(item) for item in arguments], input=data, text=True,
                                encoding='utf-8', errors='replace', capture_output=True, env=environment)
        if result.returncode != expected:
            raise RuntimeError(Path(str(arguments[0])).name + ' exit=' + str(result.returncode) + '\n' +
                               redact((result.stderr or result.stdout)[-3000:]))
        return result.stdout.strip()

    def d(*arguments, data=None):
        return command([docker, '--context', 'desktop-linux', *arguments], data=data)

    def write_json(path, value):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(value, indent=2) + '\n', encoding='utf-8')

    def sql(statement, expect_success=True):
        result = subprocess.run([str(docker), '--context', 'desktop-linux', 'exec', '-i', '--user', 'postgres',
                                 postgres, 'psql', '-X', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', 'trends', '-At'],
                                input=statement, text=True, encoding='utf-8', errors='replace', capture_output=True, env=environment)
        if expect_success != (result.returncode == 0):
            raise RuntimeError('SQL expectation failed: ' + redact(result.stderr[-1800:]))
        return result.stdout.strip(), result.stderr

    def labelled_container(name):
        data = json.loads(d('container', 'inspect', name))[0]
        return data['Config'].get('Labels', {}).get('com.roblox-trends.acceptance') == identifier

    try:
        # Windows cannot import POSIX identity modules; only pure generation functions are used here.
        if os.name == 'nt':
            sys.modules.setdefault('pwd', types.ModuleType('pwd'))
            sys.modules.setdefault('grp', types.ModuleType('grp'))
        spec = importlib.util.spec_from_file_location('server_configuration', repository / 'deploy/linux-x64/configure.py')
        helper = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(helper)
        state = helper.new_state('127.0.0.1', '127.0.0.1', 'fixture', 'fixture')
        private_values.extend([state['admin_password'], state['runtime_password'], state['control_token'], *state['researcher_tokens']])
        api, workers = helper.application_configs(state)
        manifest['checks']['generated_two_distinct_credentials'] = (
            len({x['TokenSha256'] for x in state['credentials']}) == 2 and
            all(len(token) == 43 for token in state['researcher_tokens']))
        assert manifest['checks']['generated_two_distinct_credentials']
        sql_text = (package / 'db/deploy.sql').read_text(encoding='utf-8-sig')
        expected_migrations = len(set(re.findall(r'INSERT INTO "__EFMigrationsHistory".*?VALUES\s*\(\x27([^\x27]+)\x27', sql_text, re.S)))
        assert expected_migrations == 23, expected_migrations
        manifest['expected_migrations'] = expected_migrations
        manifest['inputs'] = {str(path.relative_to(repository)): hashlib.sha256(path.read_bytes()).hexdigest()
                              for path in (repository / 'deploy/linux-x64/configure.py', repository / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql')}
        manifest['binary_sha256'] = {
            name: hashlib.sha256((package / 'app' / folder / name).read_bytes()).hexdigest()
            for folder, name in [('api', 'RobloxTrendsWebApi'), ('worker', 'Roblox.Trends.Worker')]}

        openssl = Path('C:/Program Files/Git/usr/bin/openssl.exe') if os.name == 'nt' else Path(shutil.which('openssl'))
        tls = fixture / 'tls'
        tls.mkdir()
        command([openssl, 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '2', '-subj', '/CN=Owned Task90 Test CA',
                 '-keyout', tls / 'ca.key', '-out', tls / 'ca.crt'])
        command([openssl, 'req', '-newkey', 'rsa:2048', '-nodes', '-subj', '/CN=Owned Task90 fixture',
                 '-keyout', tls / 'server.key', '-out', tls / 'server.csr'])
        (tls / 'extensions.cnf').write_text('subjectAltName=IP:127.0.0.1\nextendedKeyUsage=serverAuth\n', encoding='ascii')
        command([openssl, 'x509', '-req', '-in', tls / 'server.csr', '-CA', tls / 'ca.crt', '-CAkey', tls / 'ca.key',
                 '-CAcreateserial', '-days', '2', '-extfile', tls / 'extensions.cnf', '-out', tls / 'server.crt'])
        (fixture / 'postgres-password').write_text(state['admin_password'] + '\n', encoding='ascii')

        d('pull', helper.POSTGRES_IMAGE)
        d('network', 'create', '--internal', '--label', label, network)
        network_created = True
        d('run', '-d', '--name', postgres, '--label', label, '--network', network, '--network-alias', 'pg',
          '--memory', '512m', '--tmpfs', '/var/lib/postgresql:rw,size=512m',
          '--mount', f'type=bind,src={fixture / "postgres-password"},dst=/run/secrets/postgres-password,readonly',
          '-e', 'POSTGRES_DB=trends', '-e', 'POSTGRES_PASSWORD_FILE=/run/secrets/postgres-password',
          '-e', 'POSTGRES_HOST_AUTH_METHOD=scram-sha-256', helper.POSTGRES_IMAGE,
          '-c', 'shared_buffers=64MB', '-c', 'max_connections=40')
        containers.append(postgres)
        for _ in range(60):
            result = subprocess.run([str(docker), '--context', 'desktop-linux', 'exec', postgres,
                                     'pg_isready', '-U', 'postgres', '-d', 'trends'], capture_output=True, env=environment)
            if result.returncode == 0:
                break
            time.sleep(1)
        else:
            raise RuntimeError('Owned PostgreSQL readiness timeout')
        sql(sql_text)
        sql(helper.bootstrap_sql(state))
        count, _ = sql('SELECT count(*) FROM "__EFMigrationsHistory";')
        assert count == str(expected_migrations), count
        manifest['checks']['actual_pg_schema23'] = True
        properties, _ = sql("SELECT rolsuper,rolcreatedb,rolcreaterole FROM pg_roles WHERE rolname='trends_runtime';")
        assert properties == 'f|f|f', properties
        manifest['checks']['runtime_role_no_superuser_createdb_createrole'] = True
        _, denied = sql('SET ROLE trends_runtime; CREATE TABLE should_not_exist(id int);', expect_success=False)
        assert 'permission denied' in denied
        manifest['checks']['runtime_role_ddl_denied'] = True
        value, _ = sql('SET ROLE trends_runtime; SELECT count(*) FROM "__EFMigrationsHistory";')
        assert value.endswith(str(expected_migrations))
        sql('SET ROLE trends_runtime; UPDATE scheduler_control SET revision=revision WHERE id=1;')
        manifest['checks']['runtime_role_read_dml'] = True
        paused, _ = sql('SELECT charts_discovery_enabled,charts_measurements_enabled,candidate_monitoring_enabled,catalog_maintenance_enabled FROM scheduler_control;')
        assert paused == 'f|f|f|f', paused
        manifest['checks']['all_scheduler_controls_paused'] = True

        # Use the exact generated production options; change only fixture transport locations.
        for config in [api, *workers.values()]:
            config['ConnectionStrings']['Trends'] = config['ConnectionStrings']['Trends'].replace('Host=127.0.0.1;Port=55432', 'Host=pg;Port=5432')
        certificate = api['Kestrel']['Endpoints']['Https']['Certificate']
        certificate['Path'] = '/fixture/tls/server.crt'
        certificate['KeyPath'] = '/fixture/tls/server.key'
        write_json(fixture / 'api/appsettings.json', api)
        write_json(fixture / 'analysis/appsettings.json', workers['analysis'])
        if args.catalog_statistics:
            for role in ('scheduler', 'collection-roblox'):
                workers[role]['Worker']['CatalogStatistics'] = {'Enabled': True}
                workers[role]['Roblox']['SharedBudget']['Enabled'] = True
                write_json(fixture / role / 'appsettings.json', workers[role])
        write_json(fixture / 'client.json', state['researcher_tokens'])
        (fixture / 'tls_probe.py').write_text(TLS_PROBE, encoding='utf-8')
        runtime_image = 'mcr.microsoft.com/dotnet/runtime-deps:10.0.13-noble'
        d('pull', runtime_image)
        client_image = 'python:3.12-slim-bookworm'
        d('pull', client_image)
        d('run', '-d', '--name', api_name, '--label', label, '--network', network, '--memory', '768m',
          '--user', '65532:65532', '--cap-drop', 'ALL', '--security-opt', 'no-new-privileges',
          '--read-only', '--tmpfs', '/tmp:rw,nosuid,nodev,size=64m',
          '--mount', f'type=bind,src={package / "app/api"},dst=/app,readonly',
          '--mount', f'type=bind,src={fixture},dst=/fixture,readonly',
          '-e', 'ASPNETCORE_ENVIRONMENT=Production', '-e', 'DOTNET_ENVIRONMENT=Production',
          runtime_image, '/app/RobloxTrendsWebApi', '--contentRoot', '/fixture/api')
        containers.append(api_name)
        probe = d('run', '--rm', '--network', 'container:' + api_name, '--user', '65532:65532',
                  '--read-only', '--cap-drop', 'ALL', '--security-opt', 'no-new-privileges',
                  '--mount', f'type=bind,src={fixture},dst=/fixture,readonly',
                  client_image, 'python', '-B', '/fixture/tls_probe.py')
        manifest['checks'].update(json.loads(probe))

        d('run', '-d', '--name', worker_name, '--label', label, '--network', network, '--memory', '512m',
          '--user', '65532:65532', '--cap-drop', 'ALL', '--security-opt', 'no-new-privileges', '--read-only',
          '--tmpfs', '/tmp:rw,nosuid,nodev,size=64m',
          '--mount', f'type=bind,src={package / "app/worker"},dst=/app,readonly',
          '--mount', f'type=bind,src={fixture},dst=/fixture,readonly', '-e', 'DOTNET_ENVIRONMENT=Production',
          runtime_image, '/app/Roblox.Trends.Worker', '--contentRoot', '/fixture/analysis')
        containers.append(worker_name)
        for _ in range(40):
            heartbeat, _ = sql("SELECT count(*) FROM monitoring_worker_heartbeats WHERE role='analysis' AND stopped_at_utc IS NULL;")
            if heartbeat == '1':
                break
            time.sleep(1)
        else:
            raise RuntimeError('Native analysis worker heartbeat failed; see analysis.log')
        manifest['checks']['native_analysis_heartbeat'] = True
        d('stop', '--signal', 'SIGINT', '--timeout', '15', worker_name)
        stopped, _ = sql("SELECT count(*) FROM monitoring_worker_heartbeats WHERE role='analysis' AND stopped_at_utc IS NOT NULL;")
        assert stopped == '1', stopped
        manifest['checks']['native_analysis_graceful_stopped_heartbeat'] = True
        if args.catalog_statistics:
            for role in ('scheduler', 'collection-roblox'):
                native_name = prefix + '-' + role
                d('run', '-d', '--name', native_name, '--label', label, '--network', network, '--memory', '512m',
                  '--user', '65532:65532', '--cap-drop', 'ALL', '--security-opt', 'no-new-privileges', '--read-only',
                  '--tmpfs', '/tmp:rw,nosuid,nodev,size=64m',
                  '--mount', f'type=bind,src={package / "app/worker"},dst=/app,readonly',
                  '--mount', f'type=bind,src={fixture},dst=/fixture,readonly', '-e', 'DOTNET_ENVIRONMENT=Production',
                  runtime_image, '/app/Roblox.Trends.Worker', '--contentRoot', '/fixture/' + role)
                containers.append(native_name)
                expected_role = 'scheduler' if role == 'scheduler' else 'collection'
                for _ in range(40):
                    heartbeat, _ = sql("SELECT count(*) FROM monitoring_worker_heartbeats WHERE role='" + expected_role + "' AND stopped_at_utc IS NULL;")
                    if heartbeat == '1':
                        break
                    time.sleep(1)
                else:
                    raise RuntimeError('Opted-in native worker startup failed: ' + role)
                time.sleep(2)
                assert d('inspect', '--format', '{{.State.Running}}', native_name).strip() == 'true'
                (output / (role + '.log')).write_text(redact(d('logs', '--tail', '100', native_name)), encoding='utf-8')
                d('stop', '--signal', 'SIGINT', '--timeout', '15', native_name)
                manifest['checks']['native_catalog_statistics_' + role + '_paused'] = True
        jobs, _ = sql('SELECT count(*) FROM jobs;')
        assert jobs == '0', jobs
        manifest['checks']['zero_jobs_and_no_provider_network'] = True
        manifest['passed'] = True
    except Exception as error:
        manifest['failures'].append(redact(str(error)))
    finally:
        for name in containers:
            try:
                if labelled_container(name):
                    if name in (api_name, worker_name):
                        stdout = d('logs', '--tail', '150', name)
                        (output / ('api.log' if name == api_name else 'analysis.log')).write_text(redact(stdout), encoding='utf-8')
                    d('rm', '-f', name)
                else:
                    raise RuntimeError('Refusing cleanup of unowned container ' + name)
            except Exception as error:
                manifest['failures'].append('Cleanup: ' + redact(str(error)))
        if network_created:
            try:
                data = json.loads(d('network', 'inspect', network))[0]
                assert data['Labels'].get('com.roblox-trends.acceptance') == identifier
                d('network', 'rm', network)
            except Exception as error:
                manifest['failures'].append('Cleanup network: ' + redact(str(error)))
        # The fixture contains only generated synthetic credentials/keys and is owned by this run.
        if fixture.resolve().parent == output and fixture.name == 'fixture':
            shutil.rmtree(fixture)
        manifest['cleanup'] = not any(message.startswith('Cleanup') for message in manifest['failures'])
        manifest['passed'] = manifest['passed'] and not manifest['failures']
        write_json(output / 'acceptance-manifest.json', manifest)
        print(json.dumps({'passed': manifest['passed'], 'checks': manifest['checks'], 'failures': manifest['failures'],
                          'manifest': str(output / 'acceptance-manifest.json')}, indent=2))
    return 0 if manifest['passed'] else 1


if __name__ == '__main__':
    sys.exit(main())
