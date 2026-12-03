#!/usr/bin/env python3
"""Bounded temporary-file packaging checks. No publish, database, SSH or provider calls."""
import importlib.util
import contextlib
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

spec = importlib.util.spec_from_file_location('universe_build', Path(__file__).with_name('Build-VpsUniverseScanUpdate.py'))
builder = importlib.util.module_from_spec(spec)
spec.loader.exec_module(builder)


def archive(path, files):
    with tarfile.open(path, 'w:gz') as target:
        for name, content in sorted(files.items()):
            member = tarfile.TarInfo(name)
            member.mode, member.size = 0o600, len(content)
            target.addfile(member, io.BytesIO(content))


class UniverseScanBuildTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.repository = self.root / 'repository'
        self.stage = self.root / 'stage'
        self.migrations = self.repository / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations'
        self.migrations.mkdir(parents=True)
        self.old_ids = [f'202610{day:02}000000_Migration{day:02}' for day in range(1,24)]
        for name in self.old_ids:
            (self.migrations / (name + '.cs')).write_text('// verified previous migration')
        body = 'CREATE TABLE universe_scan_candidates (universe_id bigint);'
        self.body = body
        (self.migrations / (builder.MIGRATION_ID + '.cs')).write_text(
            'migrationBuilder.Sql("""\n' + body + '\n""");')
        self.baseline_sql = b'-- verified previous schema\n'
        self.tail = (
            'START TRANSACTION;\nDO $EF$\nBEGIN\n'
            'IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '
            f"'{builder.MIGRATION_ID}') THEN\n{body}\n"
            'INSERT INTO "__EFMigrationsHistory" ("MigrationId","ProductVersion") '
            f"VALUES ('{builder.MIGRATION_ID}','10.0.10');\n"
            'END IF;\nEND $EF$;\nCOMMIT;\n').encode()
        self.write_sql(self.baseline_sql + b'\n' + self.tail)
        contracts = self.repository / 'src/Roblox.Trends.Contracts'
        contracts.mkdir(parents=True)
        (contracts / 'Contract.cs').write_bytes(b'verified contract source')
        (self.repository / 'Directory.Build.props').write_bytes(b'verified build inputs')
        self.package = {
            'runtimeFrameworkVersion': '10.0.13', 'contractsVersion': '1.1.0', 'migrationCount': 23,
            'migrationIds': self.old_ids,
            'sourceFiles': [{'path': 'src/Roblox.Trends.Contracts/Contract.cs',
                             'sha256': builder.digest(b'verified contract source')}],
            'buildInputs': [{'path': 'Directory.Build.props', 'sha256': builder.digest(b'verified build inputs')}]}
        self.files = {}
        deps = json.dumps({'runtimeTarget': {'name': 'linux-x64'},
                           'libraries': {'Roblox.Api/1.0': {'type': 'project'},
                                         'External/1.0': {'type': 'package'}}}).encode()
        runtime = json.dumps({'runtimeOptions': {'includedFrameworks': [
            {'name': 'Microsoft.NETCore.App', 'version': '10.0.13'}]}}).encode()
        for role in ('api', 'worker'):
            for name, content in {
                'Roblox.App.dll': (role + ':application').encode(),
                'Roblox.Trends.Contracts.dll': b'verified Contracts DLL',
                'Roblox.App.deps.json': deps, 'Roblox.App.runtimeconfig.json': runtime,
                'libcoreclr.so': b'verified native runtime'
            }.items():
                self.files[role + '/' + name] = content
        self.baseline = self.root / 'baseline.tar.gz'
        archive(self.baseline, {'package-manifest.json': json.dumps(self.package).encode(),
                                'db/deploy.sql': self.baseline_sql,
                                **{'app/' + key: content for key, content in self.files.items()}})
        self.baseline_sha = builder.digest(self.baseline.read_bytes())
        self.bootstrap = self.root / 'bootstrap.tar.gz'
        self.bootstrap_id = self.overlay(self.bootstrap, b':bootstrap')
        self.predecessor = self.root / 'statistics.tar.gz'
        self.predecessor_id = self.overlay(self.predecessor, b':statistics', self.bootstrap_id)
        for name, content in self.files.items():
            path = self.stage / 'app' / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(content + (b':new feature' if name.endswith('/Roblox.App.dll') else b''))
        scripts = self.repository / 'scripts'
        scripts.mkdir()
        (scripts / 'Apply-VpsUniverseScanUpdate.py').write_bytes(b'# reviewed installer fixture\n')
        self.output = self.root / 'universe.tar.gz'
        patcher = mock.patch.multiple(builder, BASELINE_SHA=self.baseline_sha,
            BOOTSTRAP_ID=self.bootstrap_id, BOOTSTRAP_SHA=builder.digest(self.bootstrap.read_bytes()),
            PREDECESSOR_ID=self.predecessor_id, PREDECESSOR_SHA=builder.digest(self.predecessor.read_bytes()))
        patcher.start()
        self.addCleanup(patcher.stop)

    def write_sql(self, content):
        directory = self.stage / 'db'
        directory.mkdir(parents=True, exist_ok=True)
        (directory / 'deploy.sql').write_bytes(content)
        (self.migrations / 'deploy.sql').write_bytes(content)

    def overlay(self, target, suffix, predecessor=None):
        entries, payload = [], {}
        manifest = {'format': 1, 'baselineArchiveSha256': self.baseline_sha, 'runtime': '10.0.13',
                    'contracts': '1.1.0', 'migrationCount': 23,
                    'baselineFiles': {name: builder.digest(value) for name, value in self.files.items()}}
        if predecessor:
            manifest['predecessorUpdateId'] = predecessor
        for name in sorted(self.files):
            if not name.endswith('/Roblox.App.dll'):
                continue
            before = self.files[name]
            after = before + suffix
            entries.append({'path': name, 'oldSha256': builder.digest(before),
                            'newSha256': builder.digest(after), 'bytes': len(after)})
            payload['payload/' + name] = after
            self.files[name] = after
        manifest['files'] = entries
        manifest['updateId'] = builder.digest(json.dumps(manifest, sort_keys=True).encode())[:16]
        archive(target, {'manifest.json': json.dumps(manifest).encode(), **payload})
        return manifest['updateId']

    def build(self):
        with mock.patch('builtins.print'):
            return builder.build(self.baseline, self.bootstrap, self.predecessor,
                                 self.stage, self.output, self.repository)

    def test_builds_exact_schema_delta_and_verified_chain(self):
        manifest = self.build()
        self.assertEqual(2, manifest['format'])
        self.assertEqual(self.predecessor_id, manifest['predecessorUpdateId'])
        self.assertEqual(self.old_ids, manifest['previousMigrationIds'])
        self.assertEqual(sorted(self.old_ids + [builder.MIGRATION_ID]), manifest['migrationIds'])
        self.assertEqual(2, len(manifest['files']))
        with tarfile.open(self.output) as package:
            names = package.getnames()
            self.assertEqual(5, len(names))
            sql = package.extractfile('db/universe-scan.sql').read()
            self.assertEqual(self.tail, sql)
            self.assertNotIn(self.baseline_sql, sql)
            self.assertEqual(builder.digest(sql), manifest['migrationSql']['sha256'])
            self.assertEqual(len(sql), manifest['migrationSql']['bytes'])
        identity = dict(manifest)
        identity.pop('updateId')
        self.assertEqual(builder.digest(json.dumps(identity, sort_keys=True).encode())[:16], manifest['updateId'])
        self.assertTrue(self.output.with_suffix('.gz.sha256').read_text().startswith(builder.digest(self.output.read_bytes())))

    def test_contracts_reuse_requires_exact_source_and_build_inputs(self):
        for role in ('api', 'worker'):
            (self.stage / 'app' / role / 'Roblox.Trends.Contracts.dll').write_bytes(b'new build metadata only')
        manifest = self.build()
        self.assertFalse(any(item['path'].endswith('Contracts.dll') for item in manifest['files']))
        for role in ('api', 'worker'):
            self.assertEqual(b'verified Contracts DLL', (self.stage / 'app' / role / 'Roblox.Trends.Contracts.dll').read_bytes())

    def test_refuses_changed_contract_source_when_dll_needs_reuse(self):
        (self.repository / 'src/Roblox.Trends.Contracts/Contract.cs').write_bytes(b'changed API')
        (self.stage / 'app/api/Roblox.Trends.Contracts.dll').write_bytes(b'different DLL')
        with self.assertRaisesRegex(RuntimeError, 'Contracts sources/build inputs'):
            self.build()

    def test_refuses_changed_contract_build_inputs(self):
        (self.repository / 'Directory.Build.props').write_bytes(b'changed compiler inputs')
        (self.stage / 'app/api/Roblox.Trends.Contracts.dll').write_bytes(b'different DLL')
        with self.assertRaisesRegex(RuntimeError, 'Contracts sources/build inputs'):
            self.build()

    def test_refuses_runtime_or_native_change(self):
        (self.stage / 'app/api/libcoreclr.so').write_bytes(b'foreign runtime')
        with self.assertRaisesRegex(RuntimeError, 'Non-application'):
            self.build()

    def test_refuses_external_dependency_change(self):
        path = self.stage / 'app/api/Roblox.App.deps.json'
        value = json.loads(path.read_text())
        value['libraries']['External/2.0'] = {'type': 'package'}
        path.write_text(json.dumps(value))
        with self.assertRaisesRegex(RuntimeError, 'dependencies changed'):
            self.build()

    def test_refuses_runtime_configuration_change(self):
        path = self.stage / 'app/api/Roblox.App.runtimeconfig.json'
        path.write_text('{"runtimeOptions":{"includedFrameworks":[]}}')
        with self.assertRaisesRegex(RuntimeError, 'Runtime configuration'):
            self.build()

    def test_refuses_extra_published_file(self):
        (self.stage / 'app/api/unknown.dll').write_bytes(b'unknown binary')
        with self.assertRaisesRegex(RuntimeError, 'file inventory'):
            self.build()

    def test_refuses_existing_output_without_overwriting(self):
        self.output.write_bytes(b'existing archive')
        with self.assertRaisesRegex(RuntimeError, 'already exists'):
            self.build()
        self.assertEqual(b'existing archive', self.output.read_bytes())

    def test_refuses_wrong_original_archive(self):
        self.baseline.write_bytes(b'not the verified archive')
        with self.assertRaisesRegex(RuntimeError, 'Original server archive SHA256'):
            self.build()

    def test_refuses_wrong_predecessor_archive(self):
        self.predecessor.write_bytes(b'changed predecessor')
        with self.assertRaisesRegex(RuntimeError, 'Task 92 predecessor archive SHA256'):
            self.build()

    def test_refuses_change_to_previous_schema(self):
        self.write_sql(b'-- changed old schema\n' + self.tail)
        with self.assertRaisesRegex(RuntimeError, 'existing schema SQL'):
            self.build()

    def test_refuses_stage_sql_different_from_source(self):
        (self.stage / 'db/deploy.sql').write_bytes(self.baseline_sql + self.tail + b'-- difference\n')
        with self.assertRaisesRegex(RuntimeError, 'Staged SQL differs'):
            self.build()

    def test_refuses_an_additional_migration(self):
        (self.migrations / '20261025010000_Unexpected.cs').write_text('// additional migration')
        with self.assertRaisesRegex(RuntimeError, 'Only the additive'):
            self.build()

    def test_refuses_migration_body_drift(self):
        (self.migrations / (builder.MIGRATION_ID + '.cs')).write_text(
            'migrationBuilder.Sql("""\nCREATE TABLE changed (id bigint);\n""");')
        with self.assertRaisesRegex(RuntimeError, 'exact reviewed migration'):
            self.build()

    def test_refuses_destructive_statement_in_new_sql(self):
        content = self.baseline_sql + b'\n' + self.tail.replace(b'COMMIT;', b'TRUNCATE games;\nCOMMIT;')
        self.write_sql(content)
        with self.assertRaisesRegex(RuntimeError, 'additive idempotent'):
            self.build()

    def test_archive_reader_refuses_links_and_traversal(self):
        for name, kind in (('../escape', tarfile.REGTYPE), ('link', tarfile.SYMTYPE)):
            with self.subTest(name=name), tempfile.TemporaryDirectory() as directory:
                path = Path(directory) / 'unsafe.tar'
                with tarfile.open(path, 'w') as target:
                    entry = tarfile.TarInfo(name)
                    entry.type = kind
                    entry.linkname = '/etc/passwd' if kind == tarfile.SYMTYPE else ''
                    target.addfile(entry, io.BytesIO())
                with tarfile.open(path) as source, self.assertRaisesRegex(RuntimeError, 'Unsafe'):
                    builder.members(source)

    def run_extractor(self, manifest):
        launcher = Path(__file__).with_name('Deploy-VpsUniverseScan.ps1').read_text(encoding='utf-8-sig')
        body = re.search(r"python3 - <<'PY'\n(.*?)\nPY\n", launcher.replace('\r\n','\n'), re.S).group(1)
        target = self.root / 'unpacked'
        body = body.replace("source = Path('/root/@@ARCHIVE@@')", 'source = Path(' + repr(self.output.as_posix()) + ')')
        body = body.replace("target = Path('/root/roblox-universe94-' + update_id)", 'target = Path(' + repr(target.as_posix()) + ')')
        body = body.replace('@@SHA@@', builder.digest(self.output.read_bytes())).replace('@@ID@@', manifest['updateId'])
        # Windows cannot represent POSIX uid/mode or O_NOFOLLOW. The fixture only
        # emulates metadata there; archive/path/content checks execute unchanged.
        # Linux runs exercise the same script with its real private permissions.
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
            exec(compile(body, 'verified-launcher-extraction', 'exec'), {'__name__': '__main__'})
        return target

    def package_files(self):
        with tarfile.open(self.output, 'r:gz') as source:
            return {member.name: source.extractfile(member).read() for member in source.getmembers()}

    def test_launcher_extracts_verified_package_and_retries_idempotently(self):
        manifest = self.build()
        target = self.run_extractor(manifest)
        self.assertEqual(self.tail, (target / 'db/universe-scan.sql').read_bytes())
        self.assertEqual(target, self.run_extractor(manifest))

    def test_launcher_rejects_path_escape_before_creating_destination(self):
        manifest = self.build()
        files = self.package_files()
        files['../escape'] = b'escape'
        archive(self.output, files)
        with self.assertRaisesRegex(SystemExit, 'Unsafe archive inventory'):
            self.run_extractor(manifest)
        self.assertFalse((self.root / 'unpacked').exists())
        self.assertFalse((self.root / 'escape').exists())

    def test_launcher_rejects_payload_tampering_before_extraction(self):
        manifest = self.build()
        files = self.package_files()
        files['payload/' + manifest['files'][0]['path']] += b'tampered'
        archive(self.output, files)
        with self.assertRaisesRegex(SystemExit, 'payload checksum'):
            self.run_extractor(manifest)
        self.assertFalse((self.root / 'unpacked').exists())

    def test_launcher_rejects_manifest_identity_tampering_before_extraction(self):
        manifest = self.build()
        files = self.package_files()
        changed = dict(manifest)
        changed['migrationCount'] = 999
        files['manifest.json'] = json.dumps(changed).encode()
        archive(self.output, files)
        with self.assertRaisesRegex(SystemExit, 'package identity'):
            self.run_extractor(manifest)
        self.assertFalse((self.root / 'unpacked').exists())

    def test_launcher_refuses_to_overwrite_changed_existing_payload(self):
        manifest = self.build()
        target = self.run_extractor(manifest)
        (target / 'apply.py').write_bytes(b'changed existing installer')
        with self.assertRaisesRegex(SystemExit, 'Existing package differs'):
            self.run_extractor(manifest)
        self.assertEqual(b'changed existing installer', (target / 'apply.py').read_bytes())


if __name__ == '__main__':
    unittest.main()
