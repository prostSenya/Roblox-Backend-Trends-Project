#!/usr/bin/env python3
"""Owned binary-only installer fault injection. No VPS/provider/database calls."""
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest import mock

spec = importlib.util.spec_from_file_location('statistics_scheduling_update', Path(__file__).with_name('Apply-VpsStatisticsSchedulingUpdate.py'))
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


class StatisticsSchedulingUpdateTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name).resolve()
        self.package = self.root / 'package'
        self.package.mkdir()
        self.release = self.root / ('opt/roblox-trends/releases/catalogread99-' + update.PREDECESSOR_ID)
        self.release.mkdir(parents=True)
        self.current = self.release.parent.parent / 'current'
        self.current.symlink_to(self.release, target_is_directory=True)
        files, baseline = [], {}
        for role in ('api', 'worker'):
            for name in ('Roblox.Trends.Infrastructure.Persistence.dll', 'Roblox.Trends.Contracts.dll', 'libcoreclr.so'):
                relative = role + '/' + name
                original = b'previous-persistence' if name == 'Roblox.Trends.Infrastructure.Persistence.dll' else ('previous:' + relative).encode()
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
        persistence_hash = update.sha(b'previous-persistence')
        patcher = mock.patch.object(update, 'PERSISTENCE_SHA', persistence_hash)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.manifest = {'format': 4, 'predecessorArchiveSha256': update.PREDECESSOR_ARCHIVE_SHA, 'baselineArchiveSha256': update.BASELINE_SHA,
                         'predecessorUpdateId': update.PREDECESSOR_ID, 'runtime': '10.0.13',
                         'contracts': '1.1.0', 'migrationCount': 24, 'migrationIds': list(update.MIGRATION_IDS),
                         'files': files, 'baselineFiles': baseline}
        self.save_manifest()
        self.state_dir = self.root / 'var/lib/roblox-trends-setup'
        self.state_dir.mkdir(parents=True)
        self.state_dir.chmod(0o700)
        self.save_private('state.json', {'format': 1, 'installation': 'a' * 32,
            'complete': True, 'schema_ready': True, 'configuration_ready': True})
        self.save_private('catalogread99.json', {'updateId': update.PREDECESSOR_ID,
                                            'installation': 'a' * 32, 'complete': True})
        self.predecessor = (self.state_dir / 'catalogread99.json').read_bytes()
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
        self.assertEqual(self.predecessor, (self.state_dir / 'catalogread99.json').read_bytes())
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
        self.save_private('statistics104.json', state)
        self.services.stop(self.services.active)
        resumed = self.apply()
        self.assertTrue(resumed['complete'])
        self.assert_preserved()

    def test_missing_or_wrong_predecessor_refuses_before_stopping_services(self):
        self.save_private('catalogread99.json', {'updateId': '0' * 16, 'installation': 'a' * 32, 'complete': True})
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
        with self.assertRaisesRegex(RuntimeError, 'path|inventory'):
            self.apply()

    def test_contracts_change_is_rejected(self):
        self.manifest['files'][0]['path'] = 'api/Roblox.Trends.Contracts.dll'
        self.save_manifest()
        with self.assertRaisesRegex(RuntimeError, 'path|inventory'):
            self.apply()

    def test_service_inventory_change_after_attempt_requires_review(self):
        self.apply()
        self.services.active['roblox-trends-worker@newrole.service'] = False
        with self.assertRaisesRegex(RuntimeError, 'service inventory'):
            self.apply()

    def test_database_adapter_wraps_schema_reads_in_read_only_transaction(self):
        with mock.patch.object(update, 'run_private', return_value=b'trends\n') as command:
            update.DockerDatabase('a' * 32).sql('SELECT current_database();')
        self.assertEqual(b"BEGIN READ ONLY; SET LOCAL statement_timeout='10s'; SET LOCAL lock_timeout='1s'; SELECT current_database(); ROLLBACK;", command.call_args.kwargs['data'])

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

    def test_health_verifies_authenticated_handshake_without_metric_freshness_gate(self):
        routes = []
        class Response:
            status = 200
            def __init__(self, route): self.route = route
            def __enter__(self): return self
            def __exit__(self, *args): return False
            def read(self):
                if self.route.endswith('/capabilities'): return b'{"profileScope":"configured_database"}'
                if self.route.endswith('/me'): return b'{"subject":"fixture_researcher"}'
                return b'{"status":"healthy"}'
        def request(value, timeout):
            routes.append(value)
            self.assertEqual(10, timeout)
            return Response(value.full_url)
        with mock.patch.object(update, 'regular', return_value=b'{"BearerToken":"private-fixture"}'), \
             mock.patch.object(update.urllib.request, 'urlopen', side_effect=request), \
             mock.patch.object(update.time, 'sleep'):
            update.check_health('127.0.0.1')
        self.assertEqual(12, len(routes))
        self.assertTrue(any(value.full_url.endswith('/api/v1/me') for value in routes))
        self.assertFalse(any('catalog/coverage' in value.full_url for value in routes))
        self.assertEqual('1.1.0', routes[0].get_header('X-roblox-trends-contracts-version'))

    def test_only_both_persistence_assemblies_can_be_changed(self):
        self.manifest['files'][0]['path'] = 'api/Roblox.Trends.Application.dll'
        self.save_manifest()
        with self.assertRaisesRegex(RuntimeError, 'inventory'):
            self.apply()
        self.assertEqual([], self.services.events)

    def test_api_and_worker_persistence_must_match(self):
        item = self.manifest['files'][0]
        value = b'another-new-assembly'
        (self.package / 'payload' / item['path']).write_bytes(value)
        item.update(newSha256=update.sha(value), bytes=len(value))
        self.save_manifest()
        with self.assertRaisesRegex(RuntimeError, 'same Persistence'):
            self.apply()
        self.assertEqual([], self.services.events)

    def test_changed_pinned_predecessor_archive_identity_is_rejected(self):
        self.manifest['predecessorArchiveSha256'] = 'f' * 64
        self.save_manifest()
        with self.assertRaisesRegex(RuntimeError, 'predecessor archive'):
            self.apply()

    def test_owned_postgres_resource_limits_are_verified_without_changing_them(self):
        installation = 'a' * 32
        container = {'Config': {'Labels': {update.LABEL: installation}, 'Image': update.POSTGRES_IMAGE},
                     'State': {'Running': True},
                     'HostConfig': {'NetworkMode': 'bridge', 'NanoCpus': 200000000, 'Memory': 1073741824,
                                    'PortBindings': {'5432/tcp': [{'HostIp': '127.0.0.1', 'HostPort': '55432'}]}},
                     'Mounts': [{'Type': 'volume', 'Name': update.VOLUME, 'Destination': '/var/lib/postgresql'},
                                {'Type': 'bind', 'Destination': '/run/secrets/postgres-password', 'RW': False,
                                 'Source': '/var/lib/roblox-trends-setup/postgres-password'}]}
        volume = {'Labels': {update.LABEL: installation}}
        def inspect(arguments, **kwargs):
            self.assertEqual('inspect', arguments[2])
            return json.dumps([container if arguments[1] == 'container' else volume]).encode()
        with mock.patch.object(update, 'run_private', side_effect=inspect), \
             mock.patch.object(update, 'private_owned'):
            database = update.DockerDatabase(installation, self.root)
            database.verify()
            for name, changed in [('NanoCpus', 0), ('Memory', 0)]:
                with self.subTest(setting=name):
                    original = container['HostConfig'][name]
                    container['HostConfig'][name] = changed
                    with self.assertRaisesRegex(RuntimeError, 'topology'):
                        database.verify()
                    container['HostConfig'][name] = original



if __name__ == '__main__':
    unittest.main()
