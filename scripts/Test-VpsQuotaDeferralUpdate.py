#!/usr/bin/env python3
"""Temporary-directory safety checks; never contact PostgreSQL, providers or a VPS."""
import datetime as dt
import importlib.util
import json
import io
import tarfile
from pathlib import Path
import stat
import tempfile
import unittest
from unittest import mock

spec = importlib.util.spec_from_file_location('bootstrap_apply', Path(__file__).with_name('Apply-VpsQuotaDeferralUpdate.py'))
update = importlib.util.module_from_spec(spec)
spec.loader.exec_module(update)


class QuotaDeferralUpdateTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.package = self.root / 'package'
        self.package.mkdir()
        self.release = self.root / ('opt/roblox-trends/releases/statistics92-' + update.PREDECESSOR_ID)
        self.release.mkdir(parents=True)
        self.current = self.release.parent.parent / 'current'
        self.current.symlink_to(self.release, target_is_directory=True)
        (self.release / 'tools').mkdir()
        (self.release / 'tools/status.sh').write_bytes(b'preserved original installer tool')
        baseline = {}
        files = []
        for role in ('api', 'worker'):
            (self.release / role).mkdir()
            for name in ('Roblox.Trends.Application.dll', 'Roblox.Trends.Contracts.dll', 'libcoreclr.so'):
                content = (role + ':' + name).encode()
                path = role + '/' + name
                (self.release / path).write_bytes(content)
                baseline[path] = update.sha(content)
                if name == 'Roblox.Trends.Application.dll':
                    new = content + b':new'
                    target = self.package / 'payload' / path
                    target.parent.mkdir(parents=True, exist_ok=True)
                    target.write_bytes(new)
                    files.append({'path': path, 'oldSha256': update.sha(content),
                                  'newSha256': update.sha(new), 'bytes': len(new)})
        self.manifest = {'format': 1, 'baselineArchiveSha256': update.BASELINE_SHA,
                         'runtime': '10.0.13', 'contracts': '1.1.0', 'migrationCount': 23,
                         'predecessorUpdateId': update.PREDECESSOR_ID, 'files': files, 'baselineFiles': baseline}
        self.save_manifest()
        state_dir = self.root / 'var/lib/roblox-trends-setup'
        state_dir.mkdir(parents=True)
        provision = state_dir / 'state.json'
        provision.write_text(json.dumps({'format': 1, 'installation': 'a' * 32,
                                        'complete': True, 'schema_ready': True, 'configuration_ready': True}))
        provision.chmod(0o600)
        predecessor = state_dir / 'statistics92.json'
        predecessor.write_text(json.dumps({'updateId': update.PREDECESSOR_ID,
            'installation': 'a' * 32, 'complete': True,
            'bootstrap': {'StartedAtUtc': '2026-10-23T12:00:00Z', 'EndsAtUtc': '2026-10-24T12:00:00Z'}}))
        predecessor.chmod(0o600)
        self.predecessor_bytes = predecessor.read_bytes()
        bootstrap = state_dir / 'bootstrap91.json'
        bootstrap.write_bytes(b'preserved bootstrap deadline fixture')
        bootstrap.chmod(0o600)
        self.original = {}
        for relative in update.CONFIGS:
            path = self.root / 'etc/roblox-trends' / relative / 'appsettings.json'
            path.parent.mkdir(parents=True, exist_ok=True)
            config = {'ConnectionStrings': {'Trends': 'private-fixture-not-real'},
                      'Roblox': {'SharedBudget': {'Enabled': True, 'RequestsPerMinute': 9}},
                      'Worker': {'Role': 'scheduler' if relative.endswith('scheduler') else 'collection',
                                 'ResearchSchedule': {'Developer': {'Enabled': True},
                                                      'Search': {'Enabled': False}, 'BootstrapSearch': {'EndsAtUtc': '2026-10-24T12:00:00Z'}}}}
            original = json.dumps(config).encode()
            path.write_bytes(original)
            path.chmod(0o640)
            self.original[path] = original
        self.start = dt.datetime(2026, 10, 23, 12, 0, tzinfo=dt.timezone.utc)

    def save_manifest(self):
        self.manifest.pop('updateId', None)
        self.manifest['updateId'] = update.sha(json.dumps(self.manifest, sort_keys=True).encode())[:16]
        (self.package / 'manifest.json').write_text(json.dumps(self.manifest))

    def test_applies_without_modifying_previous_release_and_keeps_deadline_on_retry(self):
        calls = []
        state = update.apply(self.package, self.root, lambda: calls.append(True), self.start)
        end = '2026-10-24T12:00:00Z'
        update.apply(self.package, self.root, lambda: calls.append(True), self.start + dt.timedelta(days=3))
        self.assertEqual(1, len(calls))
        self.assertEqual(b'preserved original installer tool', (self.current / 'tools/status.sh').read_bytes())
        self.assertEqual(b'preserved bootstrap deadline fixture', (self.root / 'var/lib/roblox-trends-setup/bootstrap91.json').read_bytes())
        self.assertEqual('2026-10-24T12:00:00Z', end)
        self.assertEqual(self.predecessor_bytes, (self.root / 'var/lib/roblox-trends-setup/statistics92.json').read_bytes())
        for name, expected in self.manifest['baselineFiles'].items():
            self.assertEqual(expected, update.sha((self.release / name).read_bytes()))
        for path, original in self.original.items():
            config = json.loads(path.read_bytes())
            self.assertEqual(json.loads(original)['ConnectionStrings'], config['ConnectionStrings'])
            self.assertEqual(9, config['Roblox']['SharedBudget']['RequestsPerMinute'])
            self.assertEqual(original, path.read_bytes())
            old_research = json.loads(original)['Worker']['ResearchSchedule']
            self.assertEqual(old_research, config['Worker']['ResearchSchedule'])
            self.assertEqual(0o640, stat.S_IMODE(path.stat().st_mode))
            backup = (self.root / 'var/lib/roblox-trends-setup' /
                      ('quota93-backup-' + self.manifest['updateId']) /
                      (path.parent.relative_to(self.root / 'etc/roblox-trends').as_posix().replace('/', '-') + '.json'))
            self.assertEqual(original, backup.read_bytes())
            self.assertEqual(path.stat().st_uid, backup.stat().st_uid)
            self.assertEqual(path.stat().st_gid, backup.stat().st_gid)

    def test_restart_failure_restores_exact_configs_and_link_and_can_retry(self):
        calls = []
        def fail_once():
            calls.append(True)
            if len(calls) == 1:
                raise RuntimeError('simulated restart failure')
        with self.assertRaisesRegex(RuntimeError, 'restart failure'):
            update.apply(self.package, self.root, fail_once, self.start)
        self.assertEqual(self.release, self.current.resolve())
        for path, original in self.original.items():
            self.assertEqual(original, path.read_bytes())
        state = update.apply(self.package, self.root, lambda: None, self.start + dt.timedelta(hours=3))
        self.assertEqual(self.predecessor_bytes, (self.root / 'var/lib/roblox-trends-setup/statistics92.json').read_bytes())

    def test_payload_tamper_refused_before_mutation(self):
        (self.package / 'payload' / self.manifest['files'][0]['path']).write_bytes(b'tampered')
        with self.assertRaisesRegex(RuntimeError, 'payload hash'):
            update.apply(self.package, self.root, lambda: self.fail('must not restart'), self.start)
        self.assertEqual(self.release, self.current.resolve())

    def test_interruption_after_link_switch_resumes_original_deadline(self):
        def interrupted():
            raise KeyboardInterrupt('simulated process interruption')
        with self.assertRaises(KeyboardInterrupt):
            update.apply(self.package, self.root, interrupted, self.start)
        self.assertNotEqual(self.release, self.current.resolve())
        state = update.apply(self.package, self.root, lambda: None, self.start + dt.timedelta(days=2))
        self.assertEqual(self.predecessor_bytes, (self.root / 'var/lib/roblox-trends-setup/statistics92.json').read_bytes())

    def test_interruption_after_state_write_leaves_configs_and_release_unchanged(self):
        real_atomic = update.atomic
        def interrupted(path, content, *args, **kwargs):
            result = real_atomic(path, content, *args, **kwargs)
            if path.name == 'quota93.json':
                raise KeyboardInterrupt('simulated interruption after state creation')
            return result
        with mock.patch.object(update, 'atomic', interrupted):
            with self.assertRaises(KeyboardInterrupt):
                update.apply(self.package, self.root, lambda: None, self.start)
        self.assertEqual(self.release, self.current.resolve())
        for path, original in self.original.items():
            self.assertEqual(original, path.read_bytes())
        update.apply(self.package, self.root, lambda: None, self.start + dt.timedelta(days=2))
        self.assertEqual(self.predecessor_bytes, (self.root / 'var/lib/roblox-trends-setup/statistics92.json').read_bytes())

    def test_foreign_runtime_change_refused_before_mutation(self):
        (self.release / 'api/libcoreclr.so').write_bytes(b'foreign runtime')
        with self.assertRaisesRegex(RuntimeError, 'baseline'):
            update.apply(self.package, self.root, lambda: self.fail('must not restart'), self.start)
        for path, original in self.original.items():
            self.assertEqual(original, path.read_bytes())

    def test_unexpected_extra_binary_refused_before_mutation(self):
        (self.release / 'api/unverified.dll').write_bytes(b'foreign assembly')
        with self.assertRaisesRegex(RuntimeError, 'file inventory'):
            update.apply(self.package, self.root, lambda: self.fail('must not restart'), self.start)
        self.assertEqual(self.release, self.current.resolve())
        for path, original in self.original.items():
            self.assertEqual(original, path.read_bytes())

    def test_path_traversal_and_contract_overlay_refused(self):
        for malicious in ('api/../../private', 'api/Roblox.Trends.Contracts.dll'):
            self.manifest['files'][0]['path'] = malicious
            self.save_manifest()
            with self.assertRaisesRegex(RuntimeError, 'overlay path'):
                update.verify_manifest(self.package)

    def test_foreign_configuration_change_after_success_refused(self):
        update.apply(self.package, self.root, lambda: None, self.start)
        path = next(iter(self.original))
        config = json.loads(path.read_bytes())
        config['Worker']['ForeignEdit'] = True
        path.write_text(json.dumps(config))
        with self.assertRaisesRegex(RuntimeError, 'configuration changed'):
            update.apply(self.package, self.root, lambda: self.fail('must not restart'), self.start)

    def test_incomplete_or_foreign_predecessor_is_refused_before_mutation(self):
        path = self.root / 'var/lib/roblox-trends-setup/statistics92.json'
        state = json.loads(path.read_bytes())
        for key, value in (('complete', False), ('installation', 'b' * 32), ('updateId', 'c' * 16)):
            changed = dict(state)
            changed[key] = value
            path.write_text(json.dumps(changed))
            with self.assertRaisesRegex(RuntimeError, 'predecessor'):
                update.apply(self.package, self.root, lambda: self.fail('must not restart'), self.start)
        self.assertEqual(self.release, self.current.resolve())
        for path, original in self.original.items():
            self.assertEqual(original, path.read_bytes())

    def test_health_failure_restores_previous_release_and_private_configuration(self):
        checks = []
        def check():
            checks.append(True)
            if len(checks) == 1:
                raise RuntimeError('simulated health failure')
        with self.assertRaisesRegex(RuntimeError, 'health failure'):
            update.apply(self.package, self.root, lambda: None, self.start, checker=check)
        self.assertEqual(2, len(checks))
        self.assertEqual(self.release, self.current.resolve())
        self.assertEqual(self.predecessor_bytes,
                         (self.root / 'var/lib/roblox-trends-setup/statistics92.json').read_bytes())
        for path, original in self.original.items():
            self.assertEqual(original, path.read_bytes())

    def test_unexpected_predecessor_manifest_is_refused(self):
        self.manifest['predecessorUpdateId'] = 'a' * 16
        self.save_manifest()
        with self.assertRaisesRegex(RuntimeError, 'predecessor'):
            update.apply(self.package, self.root, lambda: self.fail('must not restart'), self.start)

    def test_symlink_config_is_refused(self):
        path = next(iter(self.original))
        target = self.root / 'foreign.json'
        target.write_bytes(path.read_bytes())
        path.unlink()
        path.symlink_to(target)
        with self.assertRaisesRegex(RuntimeError, 'regular file'):
            update.apply(self.package, self.root, lambda: self.fail('must not restart'), self.start)


class QuotaDeferralBuilderTests(unittest.TestCase):
    def setUp(self):
        spec = importlib.util.spec_from_file_location('statistics_builder',
            Path(__file__).with_name('Build-VpsQuotaDeferralUpdate.py'))
        self.builder = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(self.builder)
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.stage = self.root / 'stage'
        self.repo = self.root / 'repo'
        migrations = self.repo / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations'
        migrations.mkdir(parents=True)
        migration_ids = [f'2026102300{index:04}_Fixture' for index in range(23)]
        for name in migration_ids:
            (migrations / (name + '.cs')).write_text('// fixture')
        (self.stage / 'db').mkdir(parents=True)
        (self.stage / 'db/deploy.sql').write_bytes(b'-- unchanged fixture sql')
        content = {'db/deploy.sql': b'-- unchanged fixture sql'}
        inventory, overlays = {}, []
        for role in ('api', 'worker'):
            for name in ('Roblox.Trends.Application.dll', 'Roblox.Trends.Contracts.dll', 'libcoreclr.so'):
                relative = role + '/' + name
                original = (relative + ':original').encode()
                previous = original + b':task91' if name.endswith('Application.dll') else original
                current = previous + b':task92:task93' if name.endswith('Application.dll') else previous
                content['app/' + relative] = original
                inventory[relative] = self.builder.digest(original)
                path = self.stage / 'app' / relative
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(current)
                if previous != original:
                    overlays.append({'path': relative, 'oldSha256': self.builder.digest(original),
                        'newSha256': self.builder.digest(previous), 'bytes': len(previous)})
        content['package-manifest.json'] = json.dumps({'runtimeFrameworkVersion': '10.0.13',
            'contractsVersion': '1.1.0', 'migrationCount': 23, 'migrationIds': migration_ids,
            'sourceFiles': [], 'buildInputs': []}).encode()
        self.baseline = self.root / 'original.tar.gz'
        self.write_archive(self.baseline, content)
        self.builder.BASELINE_SHA = self.builder.digest(self.baseline.read_bytes())
        previous = {'format': 1, 'baselineFiles': inventory, 'files': overlays,
                    'baselineArchiveSha256': self.builder.BASELINE_SHA, 'runtime': '10.0.13',
                    'contracts': '1.1.0', 'migrationCount': 23}
        previous['updateId'] = self.builder.digest(json.dumps(previous, sort_keys=True).encode())[:16]
        self.builder.BOOTSTRAP_ID = previous['updateId']
        content = {'manifest.json': json.dumps(previous).encode()}
        for item in overlays:
            content['payload/' + item['path']] = (item['path'] + ':original:task91').encode()
        self.bootstrap = self.root / 'bootstrap.tar.gz'
        self.write_archive(self.bootstrap, content)
        self.builder.BOOTSTRAP_SHA = self.builder.digest(self.bootstrap.read_bytes())
        previous_inventory = dict(inventory)
        previous_overlays = []
        for item in overlays:
            name = item['path']
            previous_inventory[name] = item['newSha256']
            current = (name + ':original:task91:task92').encode()
            previous_overlays.append({'path': name, 'oldSha256': item['newSha256'],
                'newSha256': self.builder.digest(current), 'bytes': len(current)})
        previous = {'format': 1, 'baselineFiles': previous_inventory, 'files': previous_overlays,
                    'predecessorUpdateId': self.builder.BOOTSTRAP_ID,
                    'baselineArchiveSha256': self.builder.BASELINE_SHA, 'runtime': '10.0.13',
                    'contracts': '1.1.0', 'migrationCount': 23}
        previous['updateId'] = self.builder.digest(json.dumps(previous, sort_keys=True).encode())[:16]
        self.builder.PREDECESSOR_ID = previous['updateId']
        self.previous = previous
        content = {'manifest.json': json.dumps(previous).encode()}
        for item in previous_overlays:
            content['payload/' + item['path']] = (item['path'] + ':original:task91:task92').encode()
        self.predecessor = self.root / 'previous.tar.gz'
        self.write_archive(self.predecessor, content)
        self.builder.PREDECESSOR_SHA = self.builder.digest(self.predecessor.read_bytes())
        script = self.repo / 'scripts/Apply-VpsQuotaDeferralUpdate.py'
        script.parent.mkdir()
        script.write_text('# fixture only')
        self.output = self.root / 'update.tar.gz'

    @staticmethod
    def write_archive(path, content):
        with tarfile.open(path, 'w:gz') as archive:
            for name, data in content.items():
                member = tarfile.TarInfo(name)
                member.size = len(data)
                archive.addfile(member, io.BytesIO(data))

    def test_build_uses_predecessor_release_hashes_and_verifies_full_inventory(self):
        result = self.builder.build(self.baseline, self.bootstrap, self.predecessor, self.stage, self.output, self.repo)
        self.assertEqual(self.builder.PREDECESSOR_ID, result['predecessorUpdateId'])
        self.assertEqual(2, len(result['files']))
        previous = {item['path']: item['newSha256'] for item in self.previous['files']}
        for item in result['files']:
            self.assertEqual(previous[item['path']], item['oldSha256'])
        self.assertEqual(6, len(result['baselineFiles']))
        self.assertTrue(self.output.with_suffix('.gz.sha256').is_file())

    def test_changed_native_runtime_is_refused(self):
        (self.stage / 'app/api/libcoreclr.so').write_bytes(b'changed native runtime')
        with self.assertRaisesRegex(RuntimeError, 'Non-application'):
            self.builder.build(self.baseline, self.bootstrap, self.predecessor, self.stage, self.output, self.repo)
        self.assertFalse(self.output.exists())

    def test_changed_schema_is_refused(self):
        (self.stage / 'db/deploy.sql').write_bytes(b'changed schema')
        with self.assertRaisesRegex(RuntimeError, 'schema SQL'):
            self.builder.build(self.baseline, self.bootstrap, self.predecessor, self.stage, self.output, self.repo)
        self.assertFalse(self.output.exists())

    def test_task91_chain_tamper_refused(self):
        self.bootstrap.write_bytes(b'corrupt chain archive')
        with self.assertRaisesRegex(RuntimeError, 'Task 91 predecessor archive SHA256'):
            self.builder.build(self.baseline, self.bootstrap, self.predecessor, self.stage, self.output, self.repo)
        self.assertFalse(self.output.exists())

    def test_task92_chain_tamper_refused(self):
        self.predecessor.write_bytes(b'corrupt chain archive')
        with self.assertRaisesRegex(RuntimeError, 'Task 92 predecessor archive SHA256'):
            self.builder.build(self.baseline, self.bootstrap, self.predecessor, self.stage, self.output, self.repo)
        self.assertFalse(self.output.exists())


if __name__ == '__main__':
    unittest.main()
