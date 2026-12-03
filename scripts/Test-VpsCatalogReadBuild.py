#!/usr/bin/env python3
"""Bounded package chain/extraction tests; no publish or external calls."""
import contextlib
import importlib.util
import io
import json
import os
from pathlib import Path
import re
import stat
import tarfile
import tempfile
import unittest
from unittest import mock


def module(name, filename):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    value = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(value)
    return value


previous = module('previous_fixture', 'Test-VpsUniverseScanBuild.py')
builder = module('catalog_builder', 'Build-VpsCatalogReadUpdate.py')


class CatalogReadBuildTests(unittest.TestCase):
    def setUp(self):
        previous.UniverseScanBuildTests.setUp(self)
        with mock.patch('builtins.print'):
            universe = previous.builder.build(self.baseline, self.bootstrap, self.predecessor,
                                              self.stage, self.output, self.repository)
        self.statistics = self.predecessor
        self.predecessor = self.output
        self.output = self.root / 'catalog-read.tar.gz'
        (self.repository / 'scripts/Apply-VpsCatalogReadUpdate.py').write_bytes(b'# reviewed read installer\n')
        for role in ('api', 'worker'):
            path = self.stage / 'app' / role / 'Roblox.App.dll'
            path.write_bytes(path.read_bytes() + b':catalog-read-fix')
        patcher = mock.patch.multiple(builder, BASELINE_SHA=self.baseline_sha,
            BOOTSTRAP_ID=self.bootstrap_id, BOOTSTRAP_SHA=builder.digest(self.bootstrap.read_bytes()),
            PREDECESSOR_ID=self.predecessor_id, PREDECESSOR_SHA=builder.digest(self.statistics.read_bytes()),
            UNIVERSE_ID=universe['updateId'], UNIVERSE_SHA=builder.digest(self.predecessor.read_bytes()))
        patcher.start()
        self.addCleanup(patcher.stop)

    write_sql = previous.UniverseScanBuildTests.write_sql
    overlay = previous.UniverseScanBuildTests.overlay

    def build(self):
        with mock.patch('builtins.print'):
            return builder.build(self.baseline, self.bootstrap, self.statistics, self.predecessor,
                                 self.stage, self.output, self.repository)

    def test_exact_chain_builds_binary_only_schema24_manifest(self):
        manifest = self.build()
        self.assertEqual(3, manifest['format'])
        self.assertEqual(builder.UNIVERSE_ID, manifest['predecessorUpdateId'])
        self.assertEqual(24, manifest['migrationCount'])
        self.assertNotIn('migrationSql', manifest)
        self.assertEqual(2, len(manifest['files']))
        with tarfile.open(self.output) as archive:
            self.assertEqual(4, len(archive.getnames()))
            self.assertFalse(any(name.startswith('db/') for name in archive.getnames()))

    def test_exact_contract_dll_is_reused_after_source_verification(self):
        for role in ('api', 'worker'):
            (self.stage / 'app' / role / 'Roblox.Trends.Contracts.dll').write_bytes(b'new build metadata only')
        manifest = self.build()
        self.assertFalse(any(item['path'].endswith('Contracts.dll') for item in manifest['files']))
        self.assertEqual(b'verified Contracts DLL', (self.stage / 'app/api/Roblox.Trends.Contracts.dll').read_bytes())

    def test_changed_contract_source_is_rejected(self):
        (self.stage / 'app/api/Roblox.Trends.Contracts.dll').write_bytes(b'new contract')
        (self.repository / 'src/Roblox.Trends.Contracts/Contract.cs').write_bytes(b'changed public contract')
        with self.assertRaisesRegex(RuntimeError, 'Contracts sources'):
            self.build()

    def test_changed_native_runtime_is_rejected(self):
        (self.stage / 'app/api/libcoreclr.so').write_bytes(b'changed runtime')
        with self.assertRaisesRegex(RuntimeError, 'Non-application'):
            self.build()

    def test_changed_external_dependency_is_rejected(self):
        path = self.stage / 'app/api/Roblox.App.deps.json'
        value = json.loads(path.read_text())
        value['libraries']['External/2.0'] = {'type': 'package'}
        path.write_text(json.dumps(value))
        with self.assertRaisesRegex(RuntimeError, 'dependencies changed'):
            self.build()

    def test_changed_runtimeconfig_is_rejected(self):
        (self.stage / 'app/api/Roblox.App.runtimeconfig.json').write_bytes(b'{}')
        with self.assertRaisesRegex(RuntimeError, 'Runtime configuration'):
            self.build()

    def test_new_migration_is_rejected(self):
        (self.migrations / '20261025030000_Unreviewed.cs').write_bytes(b'// unreviewed schema')
        with self.assertRaisesRegex(RuntimeError, 'schema SQL and migrations'):
            self.build()

    def test_changed_schema_sql_is_rejected(self):
        self.write_sql(self.baseline_sql + b'\n' + self.tail + b'\nCREATE TABLE changed(id int);')
        with self.assertRaisesRegex(RuntimeError, 'schema SQL and migrations'):
            self.build()

    def test_changed_universe_predecessor_is_rejected(self):
        self.predecessor.write_bytes(b'tampered predecessor')
        with self.assertRaisesRegex(RuntimeError, 'Universe scan97 archive SHA256'):
            self.build()

    def test_changed_statistics_chain_is_rejected(self):
        self.statistics.write_bytes(b'tampered earlier predecessor')
        with self.assertRaisesRegex(RuntimeError, 'Task 92 predecessor archive'):
            self.build()

    def test_extra_file_is_rejected(self):
        (self.stage / 'app/api/foreign.so').write_bytes(b'unknown dependency')
        with self.assertRaisesRegex(RuntimeError, 'file inventory'):
            self.build()

    def test_existing_output_is_not_overwritten(self):
        self.output.write_bytes(b'keep verified previous artifact')
        with self.assertRaisesRegex(RuntimeError, 'already exists'):
            self.build()
        self.assertEqual(b'keep verified previous artifact', self.output.read_bytes())

    def run_extractor(self, manifest):
        launcher = Path(__file__).with_name('Deploy-VpsCatalogRead.ps1').read_text(encoding='utf-8-sig')
        body = re.search(r"python3 - <<'PY'\n(.*?)\nPY\n", launcher.replace('\r\n','\n'), re.S).group(1)
        target = self.root / 'unpacked'
        body = body.replace("source = Path('/root/@@ARCHIVE@@')", 'source = Path(' + repr(self.output.as_posix()) + ')')
        body = body.replace("target = Path('/root/roblox-catalogread99-' + update_id)", 'target = Path(' + repr(target.as_posix()) + ')')
        body = body.replace('@@SHA@@', builder.digest(self.output.read_bytes())).replace('@@ID@@', manifest['updateId'])
        with contextlib.ExitStack() as stack:
            if os.name == 'nt':
                original_stat = Path.stat
                def private_stat(path, *args, **kwargs):
                    metadata = original_stat(path, *args, **kwargs)
                    values = list(metadata)
                    values[0] = stat.S_IFMT(metadata.st_mode) | (0o700 if stat.S_ISDIR(metadata.st_mode) else 0o600)
                    values[4] = 0
                    return os.stat_result(values)
                stack.enter_context(mock.patch.object(Path, 'stat', private_stat))
                stack.enter_context(mock.patch.object(os, 'O_NOFOLLOW', 0, create=True))
            stack.enter_context(contextlib.redirect_stdout(io.StringIO()))
            exec(compile(body, 'verified-read-launcher-extraction', 'exec'), {'__name__': '__main__'})
        return target

    def package_files(self):
        with tarfile.open(self.output) as archive:
            return {member.name: archive.extractfile(member).read() for member in archive.getmembers()}

    def test_launcher_extracts_verified_package_and_retries(self):
        manifest = self.build()
        target = self.run_extractor(manifest)
        self.assertEqual(target, self.run_extractor(manifest))
        self.assertEqual(b'# reviewed read installer\n', (target / 'apply.py').read_bytes())

    def test_launcher_rejects_escape_before_extraction(self):
        manifest = self.build()
        files = self.package_files()
        files['../escape'] = b'escape'
        previous.archive(self.output, files)
        with self.assertRaisesRegex(SystemExit, 'Unsafe archive inventory'):
            self.run_extractor(manifest)
        self.assertFalse((self.root / 'unpacked').exists())

    def test_launcher_rejects_tampered_payload_before_extraction(self):
        manifest = self.build()
        files = self.package_files()
        files['payload/' + manifest['files'][0]['path']] += b'tampered'
        previous.archive(self.output, files)
        with self.assertRaisesRegex(SystemExit, 'payload checksum'):
            self.run_extractor(manifest)
        self.assertFalse((self.root / 'unpacked').exists())

    def test_launcher_does_not_overwrite_changed_existing_package(self):
        manifest = self.build()
        target = self.run_extractor(manifest)
        (target / 'apply.py').write_bytes(b'operator change')
        with self.assertRaisesRegex(SystemExit, 'Existing package differs'):
            self.run_extractor(manifest)
        self.assertEqual(b'operator change', (target / 'apply.py').read_bytes())


if __name__ == '__main__':
    unittest.main()
