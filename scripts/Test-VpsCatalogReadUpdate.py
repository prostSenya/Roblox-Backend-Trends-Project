#!/usr/bin/env python3
"""Owned binary-only installer fault injection. No VPS/provider/database calls."""
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest import mock

spec = importlib.util.spec_from_file_location('catalog_read_update', Path(__file__).with_name('Apply-VpsCatalogReadUpdate.py'))
update = importlib.util.module_from_spec(spec)
spec.loader.exec_module(update)


class Services:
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
        self.events.append('stop')
        for name in units:
            self.active[name] = False

    def restore(self, original):
        self.events.append('restore')
        if self.fail_restore_once:
            self.fail_restore_once = False
            raise RuntimeError('fixture start failure')
        self.active = dict(original)

    def verify(self, expected):
        self.events.append('verify')
        if self.active != expected:
            raise RuntimeError('fixture unstable services')


class Database:
    def __init__(self):
        self.ids = list(update.MIGRATION_IDS)
        self.events = []

    def verify(self):
        self.events.append('verify')

    def schema(self):
        self.events.append('schema')
        return list(self.ids)


class CatalogReadUpdateTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name).resolve()
        self.package = self.root / 'package'
        self.package.mkdir()
        self.release = self.root / ('opt/roblox-trends/releases/universe94-' + update.PREDECESSOR_ID)
        self.release.mkdir(parents=True)
        self.current = self.release.parent.parent / 'current'
        self.current.symlink_to(self.release, target_is_directory=True)
        files, baseline = [], {}
        for role in ('api', 'worker'):
            for name in ('Roblox.Trends.Infrastructure.Persistence.dll', 'Roblox.Trends.Contracts.dll', 'libcoreclr.so'):
                relative = role + '/' + name
                original = ('previous:' + relative).encode()
                destination = self.release / relative
                destination.parent.mkdir(exist_ok=True)
                destination.write_bytes(original)
                baseline[relative] = update.sha(original)
                if name == 'Roblox.Trends.Infrastructure.Persistence.dll':
                    payload = original + b':optimized-query'
                    path = self.package / 'payload' / relative
                    path.parent.mkdir(parents=True, exist_ok=True)
                    path.write_bytes(payload)
                    files.append({'path': relative, 'oldSha256': update.sha(original),
                                  'newSha256': update.sha(payload), 'bytes': len(payload)})
        self.manifest = {'format': 3, 'baselineArchiveSha256': update.BASELINE_SHA,
                         'predecessorUpdateId': update.PREDECESSOR_ID, 'runtime': '10.0.13',
                         'contracts': '1.1.0', 'migrationCount': 24, 'migrationIds': list(update.MIGRATION_IDS),
                         'files': files, 'baselineFiles': baseline}
        self.save_manifest()
        self.state_dir = self.root / 'var/lib/roblox-trends-setup'
        self.state_dir.mkdir(parents=True)
        self.state_dir.chmod(0o700)
        self.save_private('state.json', {'format': 1, 'installation': 'a' * 32,
            'complete': True, 'schema_ready': True, 'configuration_ready': True})
        self.save_private('universe94.json', {'updateId': update.PREDECESSOR_ID,
                                            'installation': 'a' * 32, 'complete': True})
        self.predecessor = (self.state_dir / 'universe94.json').read_bytes()
        self.configs = self.root / 'etc/roblox-trends'
        self.original_configs = {}
        for relative in (*update.CONFIGS, 'worker/analysis', 'worker/cleanup', 'worker/export'):
            path = self.configs / relative / 'appsettings.json'
            path.parent.mkdir(parents=True, exist_ok=True)
            original = b'{"credentials":"private-fixture","quota":24,"deadline":"immutable","controls":false}\n'
            path.write_bytes(original)
            path.chmod(0o640)
            self.original_configs[path] = original
        self.services, self.database = Services(), Database()

    def save_private(self, name, value):
        path = self.state_dir / name
        path.write_text(json.dumps(value))
        path.chmod(0o600)

    def save_manifest(self):
        self.manifest.pop('updateId', None)
        self.manifest['updateId'] = update.sha(json.dumps(self.manifest, sort_keys=True).encode())[:16]
        (self.package / 'manifest.json').write_text(json.dumps(self.manifest))

    def apply(self, checker=lambda: None):
        return update.apply(self.package, self.root, self.services, self.database, checker)

    def assert_preserved(self):
        self.assertEqual(self.services.original, self.services.active)
        self.assertEqual(self.predecessor, (self.state_dir / 'universe94.json').read_bytes())
        for path, original in self.original_configs.items():
            self.assertEqual(original, path.read_bytes())

    def test_success_changes_only_binaries_and_preserves_all_private_configurations(self):
        state = self.apply()
        self.assertTrue(state['complete'])
        self.assertNotEqual(self.release, self.current.resolve())
        self.assert_preserved()
        self.assertEqual(['verify', 'schema', 'schema'], self.database.events)

    def test_repeat_is_idempotent_without_service_stop(self):
        self.apply()
        self.services.events.clear()
        self.apply()
        self.assertNotIn('stop', self.services.events)
        self.assert_preserved()

    def test_health_failure_restores_previous_binaries_and_original_service_set(self):
        with self.assertRaisesRegex(RuntimeError, 'health'):
            self.apply(lambda: (_ for _ in ()).throw(RuntimeError('health')))
        self.assertEqual(self.release, self.current.resolve())
        self.assert_preserved()
        self.assertTrue(self.apply()['complete'])

    def test_start_failure_rolls_back_then_retry_succeeds(self):
        self.services.fail_restore_once = True
        with self.assertRaisesRegex(RuntimeError, 'start'):
            self.apply()
        self.assertEqual(self.release, self.current.resolve())
        self.assert_preserved()
        self.assertTrue(self.apply()['complete'])

    def test_interruption_is_rolled_back_without_touching_database(self):
        with self.assertRaises(KeyboardInterrupt):
            self.apply(lambda: (_ for _ in ()).throw(KeyboardInterrupt()))
        self.assertEqual(self.release, self.current.resolve())
        self.assert_preserved()

    def test_killed_after_switch_resumes_with_durable_original_service_set(self):
        state = self.apply()
        state['complete'] = False
        self.save_private('catalogread99.json', state)
        self.services.stop(self.services.active)
        resumed = self.apply()
        self.assertTrue(resumed['complete'])
        self.assert_preserved()

    def test_missing_or_wrong_predecessor_refuses_before_stopping_services(self):
        self.save_private('universe94.json', {'updateId': '0' * 16, 'installation': 'a' * 32, 'complete': True})
        with self.assertRaisesRegex(RuntimeError, 'predecessor'):
            self.apply()
        self.assertEqual([], self.services.events)

    def test_schema_mismatch_refuses_without_migration_or_restart(self):
        self.database.ids.pop()
        with self.assertRaisesRegex(RuntimeError, 'schema24'):
            self.apply()
        self.assertEqual([], self.services.events)

    def test_configuration_change_after_failed_attempt_refuses_without_rewriting_values(self):
        with self.assertRaises(RuntimeError):
            self.apply(lambda: (_ for _ in ()).throw(RuntimeError('health')))
        path = next(iter(self.original_configs))
        path.write_bytes(b'operator-changed-private-config')
        with self.assertRaisesRegex(RuntimeError, 'configuration changed'):
            self.apply()
        self.assertEqual(b'operator-changed-private-config', path.read_bytes())

    def test_payload_tampering_refuses_before_stopping_services(self):
        (self.package / 'payload' / self.manifest['files'][0]['path']).write_bytes(b'tampered')
        with self.assertRaisesRegex(RuntimeError, 'checksum'):
            self.apply()
        self.assertEqual([], self.services.events)

    def test_predecessor_tampering_refuses_before_stopping_services(self):
        (self.release / self.manifest['files'][0]['path']).write_bytes(b'tampered')
        with self.assertRaisesRegex(RuntimeError, 'predecessor|baseline'):
            self.apply()
        self.assertEqual([], self.services.events)

    def test_extra_native_release_file_is_rejected(self):
        (self.release / 'api/unreviewed.so').write_bytes(b'unknown')
        with self.assertRaisesRegex(RuntimeError, 'inventory'):
            self.apply()

    def test_configuration_symlink_is_rejected(self):
        path = next(iter(self.original_configs))
        target = path.with_suffix('.original')
        path.rename(target)
        path.symlink_to(target)
        with self.assertRaisesRegex(RuntimeError, 'Unsafe'):
            self.apply()

    def test_manifest_schema_change_is_rejected(self):
        self.manifest['migrationIds'].append('20261025000000_Unreviewed')
        self.save_manifest()
        with self.assertRaisesRegex(RuntimeError, 'schema'):
            self.apply()

    def test_manifest_cannot_include_migration_payload(self):
        self.manifest['migrationSql'] = {'path': 'db/change.sql'}
        self.save_manifest()
        with self.assertRaisesRegex(RuntimeError, 'schema'):
            self.apply()

    def test_path_traversal_is_rejected(self):
        self.manifest['files'][0]['path'] = 'api/../unsafe.dll'
        self.save_manifest()
        with self.assertRaisesRegex(RuntimeError, 'path'):
            self.apply()

    def test_contracts_change_is_rejected(self):
        self.manifest['files'][0]['path'] = 'api/Roblox.Trends.Contracts.dll'
        self.save_manifest()
        with self.assertRaisesRegex(RuntimeError, 'path'):
            self.apply()

    def test_service_inventory_change_after_attempt_requires_review(self):
        self.apply()
        self.services.active['roblox-trends-worker@newrole.service'] = False
        with self.assertRaisesRegex(RuntimeError, 'service inventory'):
            self.apply()

    def test_database_adapter_wraps_schema_reads_in_read_only_transaction(self):
        with mock.patch.object(update, 'run_private', return_value=b'trends\n') as command:
            update.DockerDatabase('a' * 32).sql('SELECT current_database();')
        self.assertEqual(b'BEGIN READ ONLY; SELECT current_database(); ROLLBACK;', command.call_args.kwargs['data'])

    def test_existing_certificate_current_symlink_is_preserved(self):
        tls = self.configs / 'tls'
        certificate = tls / 'releases/existing'
        certificate.mkdir(parents=True)
        (certificate / 'server.crt').write_bytes(b'existing trusted certificate')
        (certificate / 'server.key').write_bytes(b'existing private fixture key')
        (tls / 'current').symlink_to(certificate, target_is_directory=True)
        self.apply()
        self.assertEqual(certificate, (tls / 'current').resolve())
        self.assertEqual(b'existing trusted certificate', (certificate / 'server.crt').read_bytes())
        self.assert_preserved()

    def test_health_verifies_the_failing_catalog_route_with_contract_header(self):
        routes = []
        class Response:
            status = 200
            def __enter__(self): return self
            def __exit__(self, *args): return False
            def read(self): return b'{"items":[],"total":0}'
        def request(value, timeout):
            routes.append(value)
            self.assertEqual(10, timeout)
            return Response()
        with mock.patch.object(update, 'regular', return_value=b'{"BearerToken":"private-fixture"}'), \
             mock.patch.object(update.urllib.request, 'urlopen', side_effect=request), \
             mock.patch.object(update.time, 'sleep'):
            update.check_health('127.0.0.1')
        catalog = [value for value in routes if '/candidates/search?' in value.full_url]
        self.assertEqual(3, len(catalog))
        self.assertEqual('1.1.0', catalog[0].get_header('X-roblox-trends-contracts-version'))


if __name__ == '__main__':
    unittest.main()
