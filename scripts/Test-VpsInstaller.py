#!/usr/bin/env python3
"""Negative safety and certificate-handoff tests. No Docker/CA/host services are changed."""
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import types
import unittest
from unittest import mock

SOURCE = Path(__file__).resolve().parents[1] / 'deploy/linux-x64/configure.py'
spec = importlib.util.spec_from_file_location('vps_installer', SOURCE)
installer = importlib.util.module_from_spec(spec)
spec.loader.exec_module(installer)


class InstallerSafetyTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix='trends-installer-test-')
        self.root = Path(self.temporary.name)

    def tearDown(self):
        self.temporary.cleanup()

    def state(self):
        return installer.new_state('127.0.0.1', '192.0.2.1', 'a' * 64, 'b' * 64)

    def package(self):
        names = ['app/api/RobloxTrendsWebApi', 'app/worker/Roblox.Trends.Worker', 'db/deploy.sql',
                 'configure.py', 'install.sh', 'deploy-certificate.sh', 'status.sh',
                 'roblox-trends.slice', 'roblox-trends-api.service', 'roblox-trends-worker@.service']
        lines = []
        for name in names:
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(name)
            lines.append(hashlib.sha256(path.read_bytes()).hexdigest() + '  ' + name)
        (self.root / 'SHA256SUMS').write_text('\n'.join(lines) + '\n')

    def test_package_rejects_modified_app_before_provisioning(self):
        self.package()
        installer.package_files(self.root)
        (self.root / 'app/api/RobloxTrendsWebApi').write_text('modified')
        with self.assertRaisesRegex(RuntimeError, 'checksum mismatch'):
            installer.package_files(self.root)

    def test_package_requires_the_resource_slice(self):
        self.package()
        slice_path = self.root / 'roblox-trends.slice'
        slice_path.unlink()
        lines = [line for line in (self.root / 'SHA256SUMS').read_text().splitlines()
                 if not line.endswith('  roblox-trends.slice')]
        (self.root / 'SHA256SUMS').write_text('\n'.join(lines) + '\n')
        with self.assertRaisesRegex(RuntimeError, 'Incomplete package manifest'):
            installer.package_files(self.root)

    def test_package_rejects_unlisted_files_and_path_traversal(self):
        self.package()
        (self.root / 'accidentally-copied-secret.json').write_text('private')
        with self.assertRaisesRegex(RuntimeError, 'Unlisted'):
            installer.package_files(self.root)
        (self.root / 'SHA256SUMS').write_text('a' * 64 + '  ../outside\n')
        with self.assertRaisesRegex(RuntimeError, 'Unsafe'):
            installer.package_files(self.root)

    def test_package_rejects_unlisted_symlink_directory(self):
        self.package()
        (self.root / 'app/api/unlisted').symlink_to(self.root / 'db', target_is_directory=True)
        with self.assertRaisesRegex(RuntimeError, 'symlink'):
            installer.package_files(self.root)

    def test_private_write_does_not_follow_a_symlink(self):
        existing = self.root / 'existing'
        existing.write_text('keep')
        link = self.root / 'link'
        link.symlink_to(existing)
        with self.assertRaisesRegex(RuntimeError, 'symlink'):
            installer.private_write(link, 'replace')
        self.assertEqual('keep', existing.read_text())

    def test_foreign_container_is_rejected_without_mutation(self):
        foreign = {'Config': {'Labels': {}}}
        with mock.patch.object(installer, 'docker_inspect', return_value=foreign), mock.patch.object(installer, 'run') as run:
            with self.assertRaisesRegex(RuntimeError, 'unowned'):
                installer.check_ownership(None)
            run.assert_not_called()

    def test_owned_container_requires_the_postgres_cpu_ceiling(self):
        state = self.state()
        container = {
            'Config': {'Labels': {installer.LABEL: state['installation']}, 'Image': installer.POSTGRES_IMAGE},
            'HostConfig': {
                'NetworkMode': 'bridge',
                'NanoCpus': installer.POSTGRES_NANO_CPUS,
                'PortBindings': {'5432/tcp': [{'HostIp': '127.0.0.1', 'HostPort': str(installer.DB_PORT)}]},
            },
            'Mounts': [
                {'Type': 'volume', 'Name': installer.VOLUME, 'Destination': '/var/lib/postgresql'},
                {'Type': 'bind', 'Destination': '/run/secrets/postgres-password', 'RW': False,
                 'Source': str(installer.STATE_ROOT / 'postgres-password')},
            ],
        }
        volume = {'Labels': {installer.LABEL: state['installation']}}
        with mock.patch.object(installer, 'docker_inspect', side_effect=[container, volume]):
            installer.check_ownership(state)
        container['HostConfig']['NanoCpus'] = 0
        with mock.patch.object(installer, 'docker_inspect', side_effect=[container, volume]):
            with self.assertRaisesRegex(RuntimeError, 'configuration changed'):
                installer.check_ownership(state)

    def test_missing_initialized_volume_cannot_be_replaced(self):
        state = self.state()
        state['schema_ready'] = True
        with mock.patch.object(installer, 'docker_inspect', return_value=None), mock.patch.object(installer, 'run') as run:
            with self.assertRaisesRegex(RuntimeError, 'volume is missing'):
                installer.check_ownership(state)
            run.assert_not_called()

    def test_foreign_service_directory_is_not_overwritten(self):
        with mock.patch.object(installer, 'docker_inspect', return_value=None), mock.patch.object(installer, 'ROOT', self.root), \
             mock.patch.object(installer, 'run') as run:
            with self.assertRaisesRegex(RuntimeError, 'Existing'):
                installer.check_ownership(None)
            run.assert_not_called()

    def test_runtime_configs_do_not_contain_client_bearer_tokens(self):
        state = self.state()
        api, workers = installer.application_configs(state)
        serialized = json.dumps([api, workers])
        for token, credential in zip(state['researcher_tokens'], state['credentials']):
            self.assertEqual(43, len(token))
            self.assertEqual(hashlib.sha256(token.encode()).hexdigest(), credential['TokenSha256'])
            self.assertNotIn(token, serialized)
        self.assertNotEqual(*state['researcher_tokens'])
        self.assertEqual('127.0.0.1', api['AllowedHosts'])
        self.assertEqual(set(installer.ROLES), set(workers))
        self.assertNotIn('Redis', api['ConnectionStrings'])
        self.assertTrue(all(not family['Enabled'] for family in api['Worker']['ResearchSchedule'].values()))

    def test_interrupted_rerun_preserves_operator_configuration_and_credentials(self):
        state = self.state()
        state['configuration_ready'] = True
        installation = self.root / 'installation'
        release = installation / 'releases' / state['package_hash'][:16]
        release.mkdir(parents=True)
        preserved = {
            self.root / 'config/api/appsettings.json': '{"operatorSetting": true}\n',
            self.root / 'access/researcher-1.json': '{"BearerToken": "operator-rotated-token"}\n',
        }
        for path, value in preserved.items():
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(value)
        before = {path: path.read_bytes() for path in preserved}
        state_before = json.dumps(state, sort_keys=True)
        with (
            mock.patch.object(installer, 'ROOT', installation),
            mock.patch.object(installer, 'CONFIG', self.root / 'config'),
            mock.patch.object(installer, 'ACCESS', self.root / 'access'),
            mock.patch.object(installer.pwd, 'getpwnam', return_value=types.SimpleNamespace(pw_shell='/usr/sbin/nologin')),
            mock.patch.object(installer.grp, 'getgrnam', return_value=types.SimpleNamespace(gr_gid=os.getgid())),
            mock.patch.object(installer.os, 'chown'),
            mock.patch.object(installer, 'private_write', side_effect=AssertionError('Configuration must not be rewritten')),
            mock.patch.object(installer, 'run', side_effect=AssertionError('Host commands must not run')),
        ):
            installer.service_files(state, self.root / 'unused-package')
        self.assertEqual(release, (installation / 'current').resolve())
        self.assertEqual(before, {path: path.read_bytes() for path in preserved})
        self.assertEqual(state_before, json.dumps(state, sort_keys=True))

    def test_completed_rerun_only_checks_health_without_provisioning_or_secret_rotation(self):
        state = self.state()
        state.update({'configuration_ready': True, 'complete': True})
        state_file = self.root / 'state.json'
        installer.private_write(state_file, json.dumps(state))
        before = state_file.read_bytes()
        original_read_text = Path.read_text
        original_is_file = Path.is_file

        def fixture_read_text(path, *args, **kwargs):
            if str(path).replace('\\', '/') == '/etc/os-release':
                return 'ID=ubuntu\nVERSION_ID="24.04"\n'
            return original_read_text(path, *args, **kwargs)

        def fixture_is_file(path):
            return str(path) == '/snap/bin/certbot' or original_is_file(path)

        def preflight_command(args, **kwargs):
            self.assertEqual(['/snap/bin/certbot', '--version'], [str(arg) for arg in args])
            return 'certbot 5.8.0'

        args = types.SimpleNamespace(package=str(self.root), check_only=False)
        with (
            mock.patch.object(installer, 'STATE_FILE', state_file),
            mock.patch.object(installer, 'package_files', return_value=({}, state['package_hash'])),
            mock.patch.object(Path, 'read_text', fixture_read_text),
            mock.patch.object(Path, 'is_file', fixture_is_file),
            mock.patch.object(installer.os, 'uname', return_value=types.SimpleNamespace(machine='x86_64'), create=True),
            mock.patch.object(installer, 'online_cpu_count', return_value=installer.EXPECTED_CPU_COUNT),
            mock.patch.object(installer.shutil, 'which', return_value='/fixture/tool'),
            mock.patch.object(installer, 'check_ownership') as ownership,
            mock.patch.object(installer, 'run', side_effect=preflight_command) as command,
            mock.patch.object(installer, 'health') as health,
            mock.patch.object(installer, 'new_state', side_effect=AssertionError('Secrets must not be regenerated')),
            mock.patch.object(installer, 'protected_directory', side_effect=AssertionError('Provisioning must not run')),
            mock.patch.object(installer, 'private_write', side_effect=AssertionError('Files must not be rewritten')),
            mock.patch.object(installer, 'database', side_effect=AssertionError('Database must not be provisioned')),
            mock.patch.object(installer, 'service_files', side_effect=AssertionError('Services must not be reconfigured')),
        ):
            installer.install(args)
        ownership.assert_called_once_with(state)
        health.assert_called_once_with(state)
        self.assertEqual(1, command.call_count)
        self.assertEqual(before, state_file.read_bytes())

    def test_wrong_cpu_count_is_rejected_before_ownership_or_provisioning(self):
        original_read_text = Path.read_text

        def fixture_read_text(path, *args, **kwargs):
            if str(path).replace('\\', '/') == '/etc/os-release':
                return 'ID=ubuntu\nVERSION_ID="24.04"\n'
            return original_read_text(path, *args, **kwargs)

        args = types.SimpleNamespace(package=str(self.root), check_only=True)
        with (
            mock.patch.object(installer, 'package_files', return_value=({}, 'a' * 64)),
            mock.patch.object(Path, 'read_text', fixture_read_text),
            mock.patch.object(installer.os, 'uname', return_value=types.SimpleNamespace(machine='x86_64'), create=True),
            mock.patch.object(installer, 'online_cpu_count', return_value=4),
            mock.patch.object(installer, 'check_ownership') as ownership,
            mock.patch.object(installer, 'new_state', side_effect=AssertionError('Provisioning must not start')),
        ):
            with self.assertRaisesRegex(RuntimeError, 'exactly 2'):
                installer.install(args)
        ownership.assert_not_called()


@unittest.skipUnless(shutil.which('openssl'), 'openssl required')
class CertificateSafetyTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix='trends-certificate-test-')
        self.root = Path(self.temporary.name)
        self.lineage = self.root / 'lineage'
        self.lineage.mkdir()
        self.trust = self.root / 'trust'
        self.trust.mkdir()
        self.command(['req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '3', '-subj', '/CN=Installer test CA',
                      '-keyout', self.root / 'ca.key', '-out', self.trust / 'ca.pem'])
        self.command(['rehash', self.trust])
        self.real_run = installer.run
        self.real_subprocess = subprocess.run
        def fixture_run(args, **kwargs):
            args = [self.trust if str(arg) == '/etc/ssl/certs' else arg for arg in args]
            return self.real_run(args, **kwargs)
        self.patches = [mock.patch.object(installer, 'LINEAGE', self.lineage),
                        mock.patch.object(installer, 'CONFIG', self.root / 'config'),
                        mock.patch.object(installer, 'run', side_effect=fixture_run)]
        for patch in self.patches:
            patch.start()

    def tearDown(self):
        for patch in reversed(self.patches):
            patch.stop()
        self.temporary.cleanup()

    def state(self):
        return installer.new_state('127.0.0.1', '192.0.2.1', 'a' * 64, 'b' * 64)

    def command(self, args):
        subprocess.run(['openssl'] + [str(arg) for arg in args], check=True,
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def leaf(self, ip):
        self.command(['req', '-new', '-newkey', 'rsa:2048', '-nodes', '-subj', '/CN=fixture',
                      '-keyout', self.lineage / 'privkey.pem', '-out', self.root / 'request.csr'])
        extensions = self.root / 'extensions'
        extensions.write_text(f'subjectAltName=IP:{ip}\nextendedKeyUsage=serverAuth\nbasicConstraints=CA:FALSE\n')
        self.command(['x509', '-req', '-in', self.root / 'request.csr', '-CA', self.trust / 'ca.pem',
                      '-CAkey', self.root / 'ca.key', '-CAcreateserial', '-days', '2', '-extfile', extensions,
                      '-out', self.lineage / 'cert.pem'])
        (self.lineage / 'fullchain.pem').write_text((self.lineage / 'cert.pem').read_text() + (self.trust / 'ca.pem').read_text())

    def test_actual_ip_mismatch_is_rejected_before_key_installation(self):
        self.leaf('127.0.0.2')
        with self.assertRaisesRegex(RuntimeError, 'failed'):
            installer._deploy_certificate(self.state(), self.lineage)
        self.assertFalse((self.root / 'config/tls/current').exists())

    def test_actual_private_key_mismatch_is_rejected(self):
        self.leaf('127.0.0.1')
        self.command(['genrsa', '-out', self.lineage / 'privkey.pem', '2048'])
        with self.assertRaisesRegex(RuntimeError, 'do not match'):
            installer._deploy_certificate(self.state(), self.lineage)
        self.assertFalse((self.root / 'config/tls/current').exists())

    def test_valid_pair_is_installed_atomically_with_private_permissions(self):
        self.leaf('127.0.0.1')
        def no_services(args, **kwargs):
            if args[0] == 'systemctl':
                return types.SimpleNamespace(returncode=3)
            return self.real_subprocess(args, **kwargs)
        with mock.patch.object(installer.grp, 'getgrnam', return_value=types.SimpleNamespace(gr_gid=os.getgid())), \
             mock.patch.object(installer.subprocess, 'run', side_effect=no_services):
            installer._deploy_certificate(self.state(), self.lineage)
        current = self.root / 'config/tls/current'
        self.assertTrue(current.is_symlink())
        for name in ('server.crt', 'server.key'):
            self.assertEqual(0o640, (current / name).stat().st_mode & 0o777)


if __name__ == '__main__':
    unittest.main(verbosity=2)
