"""Archive trust-boundary regression tests; no extraction or external services."""
import copy
import hashlib
import importlib.util
import io
import json
from pathlib import Path
import tarfile
import tempfile
import unittest


SPEC = importlib.util.spec_from_file_location('verify_package', Path(__file__).with_name('Verify-LinuxServerPackage.py'))
verifier = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(verifier)


class ServerPackageTests(unittest.TestCase):
    def setUp(self):
        test_root = Path(__file__).resolve().parent.parent / 'artifacts/verification/package-unit'
        test_root.mkdir(parents=True, exist_ok=True)
        self.temporary = tempfile.TemporaryDirectory(prefix='trends-package-test-', dir=test_root)
        self.root = Path(self.temporary.name)
        self.archive = self.root / 'server.tar.gz'
        self.files = {name: b'fixture\n' for name in verifier.DEPLOYMENT_FILES}
        self.files['db/deploy.sql'] = b"VALUES ('20261022010000_Fixture', '10.0.10');\n"
        frameworks = [{'name': name, 'version': '10.0.13'} for name in ('Microsoft.NETCore.App', 'Microsoft.AspNetCore.App')]
        target = {'Roblox.Trends.Contracts/1.1.0': {}}
        target.update({'runtimepack.' + item['name'] + '.Runtime.linux-x64/10.0.13': {} for item in frameworks})
        dependencies = {'runtimeTarget': {'name': '.NETCoreApp,Version=v10.0/linux-x64'},
                        'targets': {'.NETCoreApp,Version=v10.0/linux-x64': target},
                        'libraries': {'Roblox.Trends.Contracts/1.1.0': {}}}
        for host in verifier.HOSTS:
            self.files[host] = b'\x7fELF\x02fixture-apphost'
            self.files[host + '.runtimeconfig.json'] = json.dumps({'runtimeOptions': {'includedFrameworks': frameworks}}).encode()
            self.files[host + '.deps.json'] = json.dumps(dependencies).encode()
        self.manifest = {'schemaVersion': 1, 'runtimeIdentifier': 'linux-x64', 'runtimeFrameworkVersion': '10.0.13',
                         'sourceRevision': 'a' * 40, 'contractsVersion': '1.1.0', 'migrationCount': 1,
                         'migrationIds': ['20261022010000_Fixture'],
                         'fileIndexExcludes': ['package-manifest.json', 'SHA256SUMS'],
                         'sourceFiles': [], 'buildInputs': [], 'deploymentInputs': []}

    def tearDown(self):
        self.temporary.cleanup()

    def package_files(self):
        files = copy.deepcopy(self.files)
        manifest = copy.deepcopy(self.manifest)
        manifest['files'] = [{'path': name, 'sha256': hashlib.sha256(content).hexdigest(), 'bytes': len(content)}
                             for name, content in sorted(files.items())]
        files['package-manifest.json'] = json.dumps(manifest).encode()
        files['SHA256SUMS'] = ''.join(hashlib.sha256(content).hexdigest() + '  ' + name + '\n'
                                    for name, content in sorted(files.items())).encode()
        return files

    def write_archive(self, files=None, extra=None, special=None):
        files = self.package_files() if files is None else files
        entries = list(files.items()) + list(extra or [])
        with tarfile.open(self.archive, 'w:gz') as tar:
            for name, content in entries:
                info = tarfile.TarInfo(name)
                info.size = len(content)
                info.uid = info.gid = 0
                info.uname = info.gname = 'root'
                info.mode = 0o755 if name in verifier.HOSTS or Path(name).suffix in ('.sh', '.py') else 0o644
                if special:
                    special(info)
                tar.addfile(info, io.BytesIO(content))
        return self.archive

    def test_valid_self_contained_archive_passes_without_extraction(self):
        result = verifier.verify_archive(self.write_archive())
        self.assertTrue(result['passed'])
        self.assertEqual('1.1.0', result['contractsVersion'])
        self.assertEqual(1, result['migrationCount'])
        self.assertEqual(['server.tar.gz'], [path.name for path in self.root.iterdir()])

    def test_tampered_binary_is_rejected(self):
        files = self.package_files()
        files['app/api/RobloxTrendsWebApi'] += b'tampered'
        with self.assertRaisesRegex(ValueError, 'checksum mismatch'):
            verifier.verify_archive(self.write_archive(files))

    def test_traversal_and_noncanonical_names_are_rejected(self):
        for name in ('../outside', '/outside', 'a/../outside', 'a//outside', './outside', 'C:/outside', 'a\\outside'):
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, 'unsafe|Unsafe|Noncanonical'):
                verifier.verify_archive(self.write_archive(extra=[(name, b'unsafe')]))

    def test_duplicate_member_is_rejected(self):
        with self.assertRaisesRegex(ValueError, 'Duplicate archive entry'):
            verifier.verify_archive(self.write_archive(extra=[('README.md', b'replacement')]))

    def test_missing_required_file_is_rejected(self):
        files = self.package_files()
        del files['configure.py']
        with self.assertRaisesRegex(ValueError, 'Required package files are missing'):
            verifier.verify_archive(self.write_archive(files))

    def test_valid_checksums_do_not_hide_wrong_runtime(self):
        name = 'app/api/RobloxTrendsWebApi.runtimeconfig.json'
        options = json.loads(self.files[name])
        options['runtimeOptions']['includedFrameworks'][0]['version'] = '10.0.12'
        self.files[name] = json.dumps(options).encode()
        with self.assertRaisesRegex(ValueError, 'Self-contained runtime mismatch'):
            verifier.verify_archive(self.write_archive())

    def test_dependency_contracts_mismatch_is_rejected(self):
        name = 'app/worker/Roblox.Trends.Worker.deps.json'
        deps = json.loads(self.files[name])
        deps['libraries'] = {'Roblox.Trends.Contracts/1.0.0': {}}
        self.files[name] = json.dumps(deps).encode()
        with self.assertRaisesRegex(ValueError, 'Dependency Contracts version mismatch'):
            verifier.verify_archive(self.write_archive())

    def test_symlink_is_rejected(self):
        def make_link(info):
            if info.name == 'README.md':
                info.type = tarfile.SYMTYPE
                info.linkname = '/etc/shadow'
                info.size = 0
        with self.assertRaisesRegex(ValueError, 'Links or special'):
            verifier.verify_archive(self.write_archive(special=make_link))

    def test_world_writable_entry_is_rejected(self):
        def make_writable(info):
            if info.name == 'configure.py':
                info.mode = 0o777
        with self.assertRaisesRegex(ValueError, 'Unexpected archive mode'):
            verifier.verify_archive(self.write_archive(special=make_writable))

    def test_schema_history_mismatch_is_rejected(self):
        self.manifest['migrationIds'] = ['20261022020000_Different']
        with self.assertRaisesRegex(ValueError, 'Schema migration manifest mismatch'):
            verifier.verify_archive(self.write_archive())

    def test_manifest_cannot_omit_file_even_with_valid_outer_checksums(self):
        files = self.package_files()
        manifest = json.loads(files['package-manifest.json'])
        manifest['files'] = [item for item in manifest['files'] if item['path'] != 'README.md']
        files['package-manifest.json'] = json.dumps(manifest).encode()
        files['SHA256SUMS'] = ''.join(hashlib.sha256(content).hexdigest() + '  ' + name + '\n'
                                    for name, content in sorted(files.items()) if name != 'SHA256SUMS').encode()
        with self.assertRaisesRegex(ValueError, 'Manifest file set differs'):
            verifier.verify_archive(self.write_archive(files))


if __name__ == '__main__':
    unittest.main()
