#!/usr/bin/env python3
"""Binary repair package and launcher fault injection; no publish, SSH, or database calls."""
import contextlib
import importlib.util
import io
import json
from pathlib import Path
import re
import tarfile
import tempfile
import unittest
from unittest import mock


def module(name, filename):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    value = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(value)
    return value


builder = module('statistics_scheduling_builder', 'Build-VpsStatisticsSchedulingUpdate.py')
updater = module('statistics_scheduling_schema', 'Apply-VpsStatisticsSchedulingUpdate.py')


def archive(path, files):
    with tarfile.open(path, 'w:gz') as value:
        for name, content in sorted(files.items()):
            item = tarfile.TarInfo(name)
            item.size, item.mode = len(content), 0o600
            value.addfile(item, io.BytesIO(content))


class StatisticsSchedulingBuildTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name).resolve()
        self.stage = self.root / 'stage'
        self.repository = self.root / 'repository'
        self.predecessor = self.root / 'catalogread.tar.gz'
        self.output = self.root / 'statistics-scheduling.tar.gz'
        self.old = b'previous-persistence'
        self.new = b'new-optimized-persistence'
        baseline, previous_files = {}, []
        self.stage_files = {}
        for role in ('api', 'worker'):
            for name in ('Roblox.Trends.Infrastructure.Persistence.dll', 'Roblox.Trends.Contracts.dll', 'libcoreclr.so'):
                relative = role + '/' + name
                content = self.old if name.endswith('Persistence.dll') else ('unchanged:' + relative).encode()
                baseline[relative] = builder.digest(content)
                path = self.stage / 'app' / relative
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(self.new if name.endswith('Persistence.dll') else content)
                self.stage_files[relative] = content
                if name.endswith('Persistence.dll'):
                    previous_files.append({'path': relative, 'oldSha256': 'f' * 64,
                                           'newSha256': builder.digest(self.old), 'bytes': len(self.old)})
                    baseline[relative] = 'f' * 64
        self.previous = {'format': 3, 'runtime': '10.0.13', 'contracts': '1.1.0', 'migrationCount': 24,
                         'migrationIds': list(updater.MIGRATION_IDS), 'baselineArchiveSha256': updater.BASELINE_SHA,
                         'baselineFiles': baseline, 'files': previous_files}
        self.previous['updateId'] = builder.digest(json.dumps(self.previous, sort_keys=True).encode())[:16]
        files = {'manifest.json': json.dumps(self.previous).encode(), 'apply.py': b'# old verified updater\n'}
        files.update({'payload/' + name: self.old for name in builder.OVERLAY_PATHS})
        archive(self.predecessor, files)
        self.migrations = self.repository / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations'
        self.migrations.mkdir(parents=True)
        for identity in updater.MIGRATION_IDS:
            (self.migrations / (identity + '.cs')).write_bytes(b'// fixture migration identity')
        (self.migrations / 'deploy.sql').write_bytes(b'SELECT 1;\n')
        (self.stage / 'db').mkdir()
        (self.stage / 'db/deploy.sql').write_bytes(b'SELECT 1;\n')
        (self.repository / 'scripts').mkdir()
        (self.repository / 'scripts/Apply-VpsStatisticsSchedulingUpdate.py').write_bytes(b'# verified scheduling updater\n')
        patcher = mock.patch.multiple(builder, PREDECESSOR_ID=self.previous['updateId'],
                                     PREDECESSOR_SHA=builder.digest(self.predecessor.read_bytes()),
                                     PERSISTENCE_SHA=builder.digest(self.old))
        patcher.start()
        self.addCleanup(patcher.stop)

    def build(self):
        with contextlib.redirect_stdout(io.StringIO()):
            return builder.build(self.predecessor, self.stage, self.output, self.repository)

    def package_files(self):
        with tarfile.open(self.output, 'r:gz') as value:
            return {member.name: value.extractfile(member).read() for member in value.getmembers()}

    def run_extractor(self, manifest):
        launcher = Path(__file__).with_name('Deploy-VpsStatisticsScheduling.ps1').read_text(encoding='utf-8-sig').replace('\r\n', '\n')
        body = re.search(r"python3 - <<'PY'\n(.*?)\nPY\n", launcher, re.S).group(1)
        target = self.root / 'unpacked'
        body = body.replace("source = Path('/root/@@ARCHIVE@@')", 'source = Path(' + repr(self.output.as_posix()) + ')')
        body = body.replace("target = Path('/root/roblox-statistics104-' + update_id)", 'target = Path(' + repr(target.as_posix()) + ')')
        body = body.replace("(4, '3ba04b322d4317a6', '10.0.13', '1.1.0', 24)", "(4, '" + builder.PREDECESSOR_ID + "', '10.0.13', '1.1.0', 24)")
        body = body.replace('@@SHA@@', builder.digest(self.output.read_bytes())).replace('@@ID@@', manifest['updateId'])
        with contextlib.redirect_stdout(io.StringIO()):
            exec(compile(body, 'verified-statistics-scheduling-extraction', 'exec'), {'__name__': '__main__'})
        return target

    def test_exact_two_dll_binary_package_preserves_runtime_contracts_schema(self):
        manifest = self.build()
        self.assertEqual(4, manifest['format'])
        self.assertEqual(builder.PREDECESSOR_ID, manifest['predecessorUpdateId'])
        self.assertEqual(set(builder.OVERLAY_PATHS), {item['path'] for item in manifest['files']})
        self.assertEqual(24, manifest['migrationCount'])
        self.assertNotIn('migrationSql', manifest)
        with tarfile.open(self.output, 'r:gz') as value:
            self.assertEqual(4, len(value.getmembers()))
            self.assertTrue(all(member.mode == 0o600 for member in value.getmembers()))

    def test_unrelated_runtime_change_is_rejected(self):
        (self.stage / 'app/api/libcoreclr.so').write_bytes(b'changed runtime')
        with self.assertRaisesRegex(RuntimeError, 'Unrelated'):
            self.build()

    def test_contracts_change_is_rejected(self):
        (self.stage / 'app/api/Roblox.Trends.Contracts.dll').write_bytes(b'new public contract')
        with self.assertRaisesRegex(RuntimeError, 'Contracts'):
            self.build()

    def test_api_and_worker_must_receive_identical_assembly(self):
        (self.stage / 'app/api/Roblox.Trends.Infrastructure.Persistence.dll').write_bytes(b'other build')
        with self.assertRaisesRegex(RuntimeError, 'same Persistence'):
            self.build()

    def test_unchanged_payload_is_rejected(self):
        for name in builder.OVERLAY_PATHS:
            (self.stage / 'app' / name).write_bytes(self.old)
        with self.assertRaisesRegex(RuntimeError, 'changed Persistence'):
            self.build()

    def test_existing_archive_is_not_overwritten(self):
        self.output.write_bytes(b'keep prior package')
        with self.assertRaisesRegex(RuntimeError, 'already exists'):
            self.build()
        self.assertEqual(b'keep prior package', self.output.read_bytes())

    def test_schema_identity_change_is_rejected(self):
        (self.migrations / '20261119000000_Unreviewed.cs').write_bytes(b'// change')
        with self.assertRaisesRegex(RuntimeError, 'Schema migration'):
            self.build()

    def test_staged_sql_change_is_rejected(self):
        (self.stage / 'db/deploy.sql').write_bytes(b'SELECT 2;')
        with self.assertRaisesRegex(RuntimeError, 'Staged schema'):
            self.build()

    def test_predecessor_archive_tampering_is_rejected(self):
        self.predecessor.write_bytes(b'tampered predecessor')
        with self.assertRaisesRegex(RuntimeError, 'checksum'):
            self.build()

    def test_unexpected_stage_file_is_rejected(self):
        (self.stage / 'app/api/unknown.dll').write_bytes(b'unknown')
        with self.assertRaisesRegex(RuntimeError, 'inventory'):
            self.build()

    def test_launcher_extracts_only_verified_files_and_retry_is_idempotent(self):
        manifest = self.build()
        self.output.chmod(0o600)
        target = self.run_extractor(manifest)
        self.assertEqual(target, self.run_extractor(manifest))
        self.assertEqual(b'# verified scheduling updater\n', (target / 'apply.py').read_bytes())

    def test_launcher_rejects_traversal_before_writing(self):
        manifest = self.build()
        files = self.package_files()
        files['../escape'] = b'escape'
        archive(self.output, files)
        self.output.chmod(0o600)
        with self.assertRaisesRegex(SystemExit, 'Unsafe archive'):
            self.run_extractor(manifest)
        self.assertFalse((self.root / 'unpacked').exists())

    def test_launcher_rejects_payload_tampering_before_writing(self):
        manifest = self.build()
        files = self.package_files()
        files['payload/api/Roblox.Trends.Infrastructure.Persistence.dll'] += b'tampered'
        archive(self.output, files)
        self.output.chmod(0o600)
        with self.assertRaisesRegex(SystemExit, 'payload checksum'):
            self.run_extractor(manifest)
        self.assertFalse((self.root / 'unpacked').exists())

    def test_launcher_preserves_operator_modified_existing_package(self):
        manifest = self.build()
        self.output.chmod(0o600)
        target = self.run_extractor(manifest)
        (target / 'apply.py').write_bytes(b'operator change')
        with self.assertRaisesRegex(SystemExit, 'Existing package differs'):
            self.run_extractor(manifest)
        self.assertEqual(b'operator change', (target / 'apply.py').read_bytes())

    def test_prepare_stage_refuses_existing_directory(self):
        with self.assertRaisesRegex(RuntimeError, 'new path'):
            builder.reconstruct_stage(self.predecessor, self.predecessor, self.predecessor,
                                      self.predecessor, self.predecessor, self.stage)


if __name__ == '__main__':
    unittest.main()
