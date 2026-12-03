#!/usr/bin/env python3
"""Owned temporary-directory installer checks. No Docker, PostgreSQL or VPS calls."""
import importlib.util
import json
from pathlib import Path
import stat
import tempfile
import unittest
from unittest import mock

spec = importlib.util.spec_from_file_location('universe_update', Path(__file__).with_name('Apply-VpsUniverseScanUpdate.py'))
update = importlib.util.module_from_spec(spec)
spec.loader.exec_module(update)


class FakeServices:
    def __init__(self):
        self.active = {name: True for name in update.SERVICES}
        self.active['roblox-trends-worker@analysis.service'] = False
        self.active['roblox-trends-worker@export.service'] = True
        self.original = dict(self.active)
        self.events = []
        self.fail_restore_once = False

    def snapshot(self):
        return dict(self.active)

    def stop(self, units):
        self.events.append(('stop', tuple(sorted(units))))
        for unit in units:
            self.active[unit] = False

    def restore(self, original):
        self.events.append(('restore', tuple(sorted(original))))
        if self.fail_restore_once:
            self.fail_restore_once = False
            raise RuntimeError('simulated service start failure')
        self.active = dict(original)

    def verify(self, expected):
        self.events.append(('verify', tuple(sorted(expected))))
        if self.active != expected:
            raise RuntimeError('simulated unstable active set')


class FakeDatabase:
    def __init__(self, services):
        self.services = services
        self.ids = list(update.PREVIOUS_MIGRATIONS)
        self.events = []
        self.fail_backup = False
        self.interrupt_backup = False
        self.fail_migration = False
        self.interrupt_after_migration = False

    def verify(self):
        self.events.append('verify')

    def schema(self):
        return list(self.ids)

    def dump(self, destination):
        if any(self.services.active.values()):
            raise AssertionError('Database backup started with application writers active.')
        self.events.append('dump')
        if self.fail_backup:
            raise RuntimeError('simulated backup failure')
        destination.write_bytes(b'PGDMP:listable-but-incomplete' if self.interrupt_backup
                                else b'PGDMP:complete-fixture-' + str(self.events.count('dump')).encode())
        destination.chmod(0o600)
        if self.interrupt_backup:
            raise KeyboardInterrupt('simulated interrupted dump with readable TOC')
        self.validate_dump(destination)

    def validate_dump(self, path):
        self.events.append('validate')
        if not path.read_bytes().startswith(b'PGDMP:'):
            raise RuntimeError('invalid backup')

    def migrate(self, sql):
        if any(self.services.active.values()):
            raise AssertionError('Migration started with application writers active.')
        self.events.append('migrate')
        if self.fail_migration:
            raise RuntimeError('simulated migration failure')
        self.ids = sorted((*update.PREVIOUS_MIGRATIONS, update.MIGRATION_ID))
        if self.interrupt_after_migration:
            raise KeyboardInterrupt('simulated interruption after migration commit')

    def verify_permissions(self):
        self.events.append('permissions')


class UniverseScanUpdateTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name).resolve()
        self.package = self.root / 'package'
        self.package.mkdir()
        self.release = self.root / ('opt/roblox-trends/releases/statistics92-' + update.PREDECESSOR_ID)
        self.release.mkdir(parents=True)
        self.current = self.release.parent.parent / 'current'
        self.current.symlink_to(self.release, target_is_directory=True)
        (self.release / 'tools').mkdir()
        (self.release / 'tools/status.sh').write_bytes(b'preserved previous installer tool')
        baseline, files = {}, []
        for role in ('api', 'worker'):
            (self.release / role).mkdir()
            for name in ('Roblox.Trends.Application.dll', 'Roblox.Trends.Contracts.dll', 'libcoreclr.so'):
                content = (role + ':' + name).encode()
                relative = role + '/' + name
                (self.release / relative).write_bytes(content)
                baseline[relative] = update.sha(content)
                if name == 'Roblox.Trends.Application.dll':
                    changed = content + b':universe-scan-and-quota-fixes'
                    path = self.package / 'payload' / relative
                    path.parent.mkdir(parents=True, exist_ok=True)
                    path.write_bytes(changed)
                    files.append({'path': relative, 'oldSha256': update.sha(content),
                                  'newSha256': update.sha(changed), 'bytes': len(changed)})
        migration = b'BEGIN; -- additive fixture migration\nCOMMIT;\n'
        (self.package / 'db').mkdir()
        (self.package / 'db/universe-scan.sql').write_bytes(migration)
        self.manifest = {'format': 2, 'baselineArchiveSha256': update.BASELINE_SHA,
                         'predecessorUpdateId': update.PREDECESSOR_ID, 'runtime': '10.0.13', 'contracts': '1.1.0',
                         'previousMigrationCount': 23, 'migrationCount': 24,
                         'previousMigrationIds': list(update.PREVIOUS_MIGRATIONS),
                         'migrationIds': sorted((*update.PREVIOUS_MIGRATIONS, update.MIGRATION_ID)),
                         'files': files, 'baselineFiles': baseline,
                         'migrationSql': {'path': 'db/universe-scan.sql', 'id': update.MIGRATION_ID,
                                          'sha256': update.sha(migration), 'bytes': len(migration)}}
        self.save_manifest()
        self.state_dir = self.root / 'var/lib/roblox-trends-setup'
        self.state_dir.mkdir(parents=True)
        self.state_dir.chmod(0o700)
        (self.state_dir / 'state.json').write_text(json.dumps({'format': 1, 'installation': 'a' * 32,
            'complete': True, 'schema_ready': True, 'configuration_ready': True}))
        (self.state_dir / 'state.json').chmod(0o600)
        (self.state_dir / 'statistics92.json').write_text(json.dumps({'updateId': update.PREDECESSOR_ID,
            'installation': 'a' * 32, 'complete': True}))
        (self.state_dir / 'statistics92.json').chmod(0o600)
        (self.state_dir / 'bootstrap91.json').write_bytes(b'original immutable Search deadline')
        self.predecessor = (self.state_dir / 'statistics92.json').read_bytes()
        self.original = {}
        for relative in update.CONFIGS:
            path = self.root / 'etc/roblox-trends' / relative / 'appsettings.json'
            path.parent.mkdir(parents=True, exist_ok=True)
            config = {'ConnectionStrings': {'Trends': 'Host=127.0.0.1;Port=55432;Database=trends;Username=trends_runtime;Password=fixture-private'},
                      'Roblox': {'SharedBudget': {'Enabled': True, 'RequestsPerMinute': 24, 'MinimumIntervalMs': 2500}},
                      'Worker': {'Role': 'scheduler' if relative == 'worker/scheduler' else 'collection',
                                 'SourceId': 'roblox', 'EnableCatalogMonitoring': True,
                                 'CatalogStatistics': {'Enabled': True},
                                 'ResearchSchedule': {'BootstrapSearch': {'StartedAtUtc': '2026-10-23T12:00:00Z',
                                                                         'EndsAtUtc': '2026-10-24T12:00:00Z'}}},
                      'RemoteAccess': {'Credentials': ['private-fixture-token']}}
            original = (json.dumps(config) + '\n').encode()
            path.write_bytes(original)
            path.chmod(0o640)
            self.original[path] = original
        self.services = FakeServices()
        self.database = FakeDatabase(self.services)

    def save_manifest(self):
        self.manifest.pop('updateId', None)
        self.manifest['updateId'] = update.sha(json.dumps(self.manifest, sort_keys=True).encode())[:16]
        (self.package / 'manifest.json').write_text(json.dumps(self.manifest))

    def apply(self, checker=lambda: None):
        return update.apply(self.package, self.root, self.services, self.database, checker)

    def assert_original(self):
        self.assertEqual(self.release, self.current.resolve())
        self.assertEqual(self.services.original, self.services.active)
        for path, original in self.original.items():
            self.assertEqual(original, path.read_bytes())

    def test_success_preserves_private_values_and_stops_every_writer_for_backup(self):
        state = self.apply()
        self.assertTrue(state['complete'])
        self.assertTrue(state['migrationComplete'])
        self.assertEqual(self.services.original, self.services.active)
        self.assertEqual(('stop', tuple(sorted(self.services.original))), self.services.events[0])
        self.assertEqual(1, self.database.events.count('dump'))
        for path, original in self.original.items():
            before, after = json.loads(original), json.loads(path.read_bytes())
            self.assertEqual(before['ConnectionStrings'], after['ConnectionStrings'])
            self.assertEqual(before['RemoteAccess'], after['RemoteAccess'])
            self.assertEqual(before['Worker']['ResearchSchedule'], after['Worker']['ResearchSchedule'])
            self.assertEqual(before['Roblox']['SharedBudget'], after['Roblox']['SharedBudget'])
            if path.parent.name != 'api':
                self.assertTrue(after['Roblox']['UniverseScan']['Enabled'])
            else:
                self.assertEqual(original, path.read_bytes())
        self.assertEqual(self.predecessor, (self.state_dir / 'statistics92.json').read_bytes())
        self.assertEqual(b'original immutable Search deadline', (self.state_dir / 'bootstrap91.json').read_bytes())
        for name, expected in self.manifest['baselineFiles'].items():
            self.assertEqual(expected, update.file_sha(self.release / name))

    def test_second_run_does_not_redump_or_resnapshot_service_states(self):
        self.apply()
        self.services.active['roblox-trends-worker@analysis.service'] = True
        self.apply()
        self.assertEqual(1, self.database.events.count('dump'))
        self.assertEqual(1, self.database.events.count('migrate'))
        self.assertTrue(self.services.active['roblox-trends-worker@analysis.service'])

    def test_backup_failure_never_switches_release_configs_or_migrates(self):
        self.database.fail_backup = True
        with self.assertRaisesRegex(RuntimeError, 'backup failure'):
            self.apply()
        self.assert_original()
        self.assertNotIn('migrate', self.database.events)
        self.database.fail_backup = False
        self.assertTrue(self.apply()['complete'])

    def test_interrupted_listable_dump_is_quarantined_and_dumped_again_before_migration(self):
        self.database.interrupt_backup = True
        with self.assertRaises(KeyboardInterrupt):
            self.apply()
        self.assert_original()
        self.assertNotIn('migrate', self.database.events)
        self.database.interrupt_backup = False
        state = self.apply()
        self.assertTrue(state['complete'])
        self.assertEqual(2, self.database.events.count('dump'))
        backup_dir = self.state_dir / ('universe94-backup-' + self.manifest['updateId'])
        self.assertEqual(1, len(list(backup_dir.glob('interrupted-unverified-*.dump'))))
        self.assertEqual(b'PGDMP:complete-fixture-2', (backup_dir / state['databaseBackup']['path']).read_bytes())

    def test_migration_failure_restores_original_active_set_and_can_retry(self):
        self.database.fail_migration = True
        with self.assertRaisesRegex(RuntimeError, 'migration failure'):
            self.apply()
        self.assert_original()
        self.assertEqual(list(update.PREVIOUS_MIGRATIONS), self.database.ids)
        first_state = json.loads((self.state_dir / 'universe94.json').read_bytes())
        self.database.fail_migration = False
        state = self.apply()
        self.assertTrue(state['complete'])
        self.assertEqual(2, self.database.events.count('dump'))
        self.assertEqual([first_state['databaseBackup']], state['previousDatabaseBackups'])
        backup_dir = self.state_dir / ('universe94-backup-' + self.manifest['updateId'])
        self.assertEqual(first_state['databaseBackup']['sha256'],
                         update.file_sha(backup_dir / first_state['databaseBackup']['path']))
        self.assertNotEqual(state['databaseBackup']['sha256'], first_state['databaseBackup']['sha256'])

    def test_interruption_after_committed_schema_resumes_without_down_or_replacement_backup(self):
        self.database.interrupt_after_migration = True
        with self.assertRaises(KeyboardInterrupt):
            self.apply()
        self.assert_original()
        self.assertEqual(self.manifest['migrationIds'], self.database.ids)
        self.database.interrupt_after_migration = False
        self.assertTrue(self.apply()['complete'])
        self.assertEqual(1, self.database.events.count('dump'))

    def test_start_failure_rolls_back_binaries_configs_but_preserves_additive_schema(self):
        self.services.fail_restore_once = True
        with self.assertRaisesRegex(RuntimeError, 'start failure'):
            self.apply()
        self.assert_original()
        self.assertEqual(self.manifest['migrationIds'], self.database.ids)
        self.assertTrue(self.apply()['complete'])

    def test_health_failure_rolls_back_without_restoring_database(self):
        with self.assertRaisesRegex(RuntimeError, 'unhealthy'):
            self.apply(lambda: (_ for _ in ()).throw(RuntimeError('unhealthy')))
        self.assert_original()
        self.assertEqual(self.manifest['migrationIds'], self.database.ids)
        self.assertTrue(self.apply()['complete'])

    def test_worker_dying_while_api_health_passes_still_rolls_back(self):
        def healthy_api_but_failed_worker():
            self.services.active['roblox-trends-worker@cleanup.service'] = False
        with self.assertRaisesRegex(RuntimeError, 'unstable active set'):
            self.apply(healthy_api_but_failed_worker)
        self.assert_original()

    def test_inactive_api_and_analysis_are_not_started_or_health_checked(self):
        self.services.active['roblox-trends-api.service'] = False
        self.services.original = dict(self.services.active)
        self.apply(lambda: self.fail('Inactive API must not be started for health checks.'))
        self.assertEqual(self.services.original, self.services.active)

    def test_payload_tamper_is_rejected_before_stop_or_state_write(self):
        (self.package / 'payload' / self.manifest['files'][0]['path']).write_bytes(b'tampered')
        with self.assertRaisesRegex(RuntimeError, 'payload hash'):
            self.apply()
        self.assertEqual([], self.services.events)
        self.assertFalse((self.state_dir / 'universe94.json').exists())

    def test_migration_sql_tamper_is_rejected_before_database_access(self):
        (self.package / 'db/universe-scan.sql').write_bytes(b'tampered')
        with self.assertRaisesRegex(RuntimeError, 'SQL payload hash'):
            self.apply()
        self.assertEqual([], self.database.events)

    def test_unknown_schema_or_schema24_without_our_journal_is_rejected(self):
        for ids in ([], [*update.PREVIOUS_MIGRATIONS, '20990101000000_Foreign'], self.manifest['migrationIds']):
            with self.subTest(ids=len(ids)):
                self.database.ids = ids
                with self.assertRaises(RuntimeError):
                    self.apply()
                self.assertEqual([], self.services.events)

    def test_foreign_runtime_or_extra_binary_rejected_before_stop(self):
        (self.release / 'api/libcoreclr.so').write_bytes(b'foreign runtime')
        with self.assertRaisesRegex(RuntimeError, 'baseline'):
            self.apply()
        self.assertEqual([], self.services.events)

    def test_verified_backup_hash_is_checked_on_resume(self):
        self.database.fail_migration = True
        with self.assertRaises(RuntimeError):
            self.apply()
        state = json.loads((self.state_dir / 'universe94.json').read_bytes())
        backup = self.state_dir / ('universe94-backup-' + self.manifest['updateId']) / state['databaseBackup']['path']
        backup.write_bytes(b'PGDMP:changed')
        self.database.fail_migration = False
        with self.assertRaisesRegex(RuntimeError, 'backup changed'):
            self.apply()
        self.assert_original()
        self.assertEqual(1, self.database.events.count('migrate'))

    def test_config_drift_after_failure_is_rejected_without_overwriting_operator_values(self):
        self.database.fail_backup = True
        with self.assertRaises(RuntimeError):
            self.apply()
        path = self.root / 'etc/roblox-trends/worker/scheduler/appsettings.json'
        config = json.loads(path.read_bytes())
        config['Roblox']['SharedBudget']['RequestsPerMinute'] = 7
        changed = json.dumps(config).encode()
        path.write_bytes(changed)
        self.database.fail_backup = False
        with self.assertRaisesRegex(RuntimeError, 'configuration changed'):
            self.apply()
        self.assertEqual(changed, path.read_bytes())

    def test_new_worker_instance_after_interruption_requires_review(self):
        self.database.fail_backup = True
        with self.assertRaises(RuntimeError):
            self.apply()
        self.services.active['roblox-trends-worker@another-collection.service'] = True
        with self.assertRaisesRegex(RuntimeError, 'inventory changed'):
            self.apply()

    def test_backup_symlink_is_rejected(self):
        backup = self.state_dir / ('universe94-backup-' + self.manifest['updateId'])
        foreign = self.root / 'foreign'
        foreign.mkdir()
        backup.symlink_to(foreign, target_is_directory=True)
        with self.assertRaisesRegex(RuntimeError, 'symlink'):
            self.apply()
        self.assertEqual([], self.services.events)

    def test_private_config_symlink_is_rejected(self):
        path = next(iter(self.original))
        foreign = self.root / 'foreign-config.json'
        foreign.write_bytes(path.read_bytes())
        path.unlink()
        path.symlink_to(foreign)
        with self.assertRaisesRegex(RuntimeError, 'symlink'):
            self.apply()
        self.assertEqual([], self.services.events)

    def test_database_endpoint_change_is_rejected_without_disclosing_connection(self):
        path = next(iter(self.original))
        content = path.read_bytes().replace(b'Port=55432', b'Port=5432')
        path.write_bytes(content)
        with self.assertRaisesRegex(RuntimeError, 'endpoint differs') as error:
            self.apply()
        self.assertNotIn('fixture-private', str(error.exception))
        self.assertEqual([], self.database.events)

    def test_new_table_grants_include_runtime_read_and_write_without_control_reset(self):
        database = update.DockerDatabase('a' * 32)
        calls = []
        def sql(text):
            calls.append(text)
            return 't'
        database.sql = sql
        database.migrate(b'BEGIN; COMMIT;')
        statements = '\n'.join(calls)
        self.assertIn('GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE universe_scan_candidates', statements)
        self.assertIn('GRANT SELECT ON TABLE universe_candidate_eligibility', statements)
        self.assertIn('SET LOCAL ROLE trends_runtime', statements)
        self.assertNotIn('UPDATE scheduler_control', statements)


if __name__ == '__main__':
    unittest.main()
