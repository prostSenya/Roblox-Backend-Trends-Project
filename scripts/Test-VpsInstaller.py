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
                 'roblox-trends-api.service', 'roblox-trends-worker@.service']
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
