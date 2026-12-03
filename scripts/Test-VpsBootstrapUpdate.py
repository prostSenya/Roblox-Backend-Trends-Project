#!/usr/bin/env python3
"""Temporary-directory safety checks; never contact PostgreSQL, providers or a VPS."""
import datetime as dt
import importlib.util
import json
from pathlib import Path
import stat
import tempfile
import unittest
from unittest import mock

spec = importlib.util.spec_from_file_location('bootstrap_apply', Path(__file__).with_name('Apply-VpsBootstrapUpdate.py'))
update = importlib.util.module_from_spec(spec)
spec.loader.exec_module(update)


class BootstrapUpdateTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.package = self.root / 'package'
        self.package.mkdir()
        self.release = self.root / 'opt/roblox-trends/releases/original-manifest-id'
        self.release.mkdir(parents=True)
        self.current = self.release.parent.parent / 'current'
        self.current.symlink_to(self.release, target_is_directory=True)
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
                         'files': files, 'baselineFiles': baseline}
        self.save_manifest()
        state_dir = self.root / 'var/lib/roblox-trends-setup'
        state_dir.mkdir(parents=True)
        provision = state_dir / 'state.json'
        provision.write_text(json.dumps({'format': 1, 'installation': 'a' * 32,
                                        'complete': True, 'schema_ready': True, 'configuration_ready': True}))
        provision.chmod(0o600)
        self.original = {}
        for relative in update.CONFIGS:
            path = self.root / 'etc/roblox-trends' / relative / 'appsettings.json'
            path.parent.mkdir(parents=True, exist_ok=True)
            config = {'ConnectionStrings': {'Trends': 'private-fixture-not-real'},
                      'Roblox': {'SharedBudget': {'Enabled': True, 'RequestsPerMinute': 9}},
                      'Worker': {'Role': 'scheduler' if relative.endswith('scheduler') else 'collection',
                                 'ResearchSchedule': {'Developer': {'Enabled': True},
                                                      'Search': {'Enabled': False}}}}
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
        end = state['bootstrap']['EndsAtUtc']
        update.apply(self.package, self.root, lambda: calls.append(True), self.start + dt.timedelta(days=3))
        self.assertEqual(1, len(calls))
        self.assertEqual('2026-10-24T12:00:00Z', end)
        self.assertEqual(end, json.loads((self.root / 'var/lib/roblox-trends-setup/bootstrap91.json').read_text())['bootstrap']['EndsAtUtc'])
        for name, expected in self.manifest['baselineFiles'].items():
            self.assertEqual(expected, update.sha((self.release / name).read_bytes()))
        for path, original in self.original.items():
            config = json.loads(path.read_bytes())
            self.assertEqual(json.loads(original)['ConnectionStrings'], config['ConnectionStrings'])
            self.assertEqual(9, config['Roblox']['SharedBudget']['RequestsPerMinute'])
            if 'worker' in str(path):
                bootstrap = config['Worker']['ResearchSchedule']['BootstrapSearch']
                self.assertEqual(48, len(bootstrap['Queries'].split(';')))
                self.assertEqual(end, bootstrap['EndsAtUtc'])
            if path.parent.name in ('api', 'scheduler'):
                self.assertEqual(64, config['Worker']['CandidateMonitoring']['MaximumJobsPerTick'])
            self.assertEqual(0o640, stat.S_IMODE(path.stat().st_mode))
            backup = (self.root / 'var/lib/roblox-trends-setup' /
                      ('bootstrap91-backup-' + self.manifest['updateId']) /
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
        self.assertEqual('2026-10-23T12:00:00Z', state['bootstrap']['StartedAtUtc'])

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
        self.assertEqual('2026-10-24T12:00:00Z', state['bootstrap']['EndsAtUtc'])

    def test_interruption_during_configuration_resume_accepts_only_known_bytes(self):
        real_atomic = update.atomic
        def interrupted(path, content, *args, **kwargs):
            if str(path).endswith('worker/collection-roblox/appsettings.json'):
                raise KeyboardInterrupt('simulated interrupted configuration update')
            return real_atomic(path, content, *args, **kwargs)
        with mock.patch.object(update, 'atomic', interrupted):
            with self.assertRaises(KeyboardInterrupt):
                update.apply(self.package, self.root, lambda: None, self.start)
        self.assertEqual(self.release, self.current.resolve())
        state = update.apply(self.package, self.root, lambda: None, self.start + dt.timedelta(days=2))
        self.assertEqual('2026-10-23T12:00:00Z', state['bootstrap']['StartedAtUtc'])

    def test_foreign_runtime_change_refused_before_mutation(self):
        (self.release / 'api/libcoreclr.so').write_bytes(b'foreign runtime')
        with self.assertRaisesRegex(RuntimeError, 'baseline'):
            update.apply(self.package, self.root, lambda: self.fail('must not restart'), self.start)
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

    def test_symlink_config_is_refused(self):
        path = next(iter(self.original))
        target = self.root / 'foreign.json'
        target.write_bytes(path.read_bytes())
        path.unlink()
        path.symlink_to(target)
        with self.assertRaisesRegex(RuntimeError, 'regular file'):
            update.apply(self.package, self.root, lambda: self.fail('must not restart'), self.start)


if __name__ == '__main__':
    unittest.main()
