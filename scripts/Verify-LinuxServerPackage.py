#!/usr/bin/env python3
"""Verify a server archive without extracting or executing its contents."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import sys
import tarfile
import xml.etree.ElementTree as ET


HOSTS = {'app/api/RobloxTrendsWebApi', 'app/worker/Roblox.Trends.Worker'}
DEPLOYMENT_FILES = {
    'install.sh', 'configure.py', 'deploy-certificate.sh', 'status.sh',
    'roblox-trends.slice', 'roblox-trends-api.service', 'roblox-trends-worker@.service', 'README.md',
    'api/appsettings.example.json', 'worker/appsettings.example.json',
}
BUILD_SETTINGS = {
    'directory.build.props', 'directory.build.targets', 'directory.packages.props',
    'global.json', 'nuget.config',
}
DIGEST = re.compile(r'[0-9a-f]{64}')


def require(condition, message):
    if not condition:
        raise ValueError(message)


def safe_path(value):
    require(isinstance(value, str) and bool(value), 'Empty or non-string archive path')
    require(not any(character in value for character in '\\:')
            and not any(ord(character) < 32 or ord(character) == 127 for character in value),
            'Unsafe archive path: ' + value)
    path = PurePosixPath(value)
    require(not path.is_absolute() and '..' not in path.parts and value == path.as_posix() and value != '.',
            'Noncanonical or unsafe archive path: ' + value)
    return value


def parse_json(value, name):
    def unique_keys(pairs):
        result = {}
        for key, item in pairs:
            require(key not in result, 'Duplicate JSON key in ' + name + ': ' + key)
            result[key] = item
        return result
    return json.loads(value, object_pairs_hook=unique_keys)


def digest_file(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def indexed_inputs(items, label):
    require(isinstance(items, list), label + ' must be an array')
    result = {}
    for item in items:
        name = safe_path(item['path'])
        require(name not in result, 'Duplicate ' + label + ' path: ' + name)
        require(DIGEST.fullmatch(item['sha256']) is not None, 'Invalid ' + label + ' hash: ' + name)
        result[name] = item
    return result


def repository_inputs(repository, manifest, hashes):
    repository = repository.resolve(strict=True)
    current_sources = {}
    current_build = {}
    for folder in ('src', 'RobloxTrendsWebApi'):
        for path in (repository / folder).rglob('*'):
            relative = path.relative_to(repository)
            if not path.is_file() or {'bin', 'obj'}.intersection(relative.parts):
                continue
            if path.suffix in ('.cs', '.csproj'):
                current_sources[relative.as_posix()] = path
            if path.name == 'packages.linux-x64.lock.json':
                current_build[relative.as_posix()] = path
    for path in repository.iterdir():
        if path.is_file() and path.name.lower() in BUILD_SETTINGS:
            current_build[path.name] = path
    for label, current in (('sourceFiles', current_sources), ('buildInputs', current_build)):
        recorded = indexed_inputs(manifest[label], label)
        require(set(recorded) == set(current), label + ' file set differs from checkout')
        for name, path in current.items():
            require(digest_file(path) == recorded[name]['sha256'], label + ' differs from checkout: ' + name)
    version = ET.parse(repository / 'src/Roblox.Trends.Contracts/Roblox.Trends.Contracts.csproj').findtext('./PropertyGroup/Version')
    require(version == manifest['contractsVersion'], 'Contracts version differs from checkout')
    deployment = manifest['deploymentInputs']
    require(isinstance(deployment, list), 'deploymentInputs must be an array')
    recorded_deployment = set()
    for item in deployment:
        source_name = safe_path(item['sourcePath'])
        package_name = safe_path(item['packagePath'])
        require(source_name.startswith('deploy/linux-x64/'), 'Unexpected deployment source: ' + source_name)
        require(package_name in DEPLOYMENT_FILES and package_name not in recorded_deployment,
                'Unexpected or duplicate deployment input: ' + package_name)
        recorded_deployment.add(package_name)
        path = repository / source_name
        require(digest_file(path) == item['sourceSha256'], 'Deployment source differs from checkout: ' + source_name)
        normalized = path.read_text(encoding='utf-8-sig').replace('\r\n', '\n').replace('\r', '\n').encode('utf-8')
        require(hashlib.sha256(normalized).hexdigest() == hashes[package_name] == item['packageSha256'],
                'Packaged deployment input differs from checkout: ' + package_name)
    require(recorded_deployment == DEPLOYMENT_FILES, 'Deployment input set is incomplete')
    sql = (repository / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql').read_text(encoding='utf-8-sig')
    sql = sql.replace('\r\n', '\n').replace('\r', '\n').encode('utf-8')
    require(hashlib.sha256(sql).hexdigest() == hashes['db/deploy.sql'], 'Packaged schema differs from checkout')


def verify_archive(archive, runtime_version='10.0.13', repository=None):
    archive = Path(archive)
    hashes, sizes, payloads, names = {}, {}, {}, set()
    metadata = {'SHA256SUMS', 'package-manifest.json', 'db/deploy.sql'}
    metadata.update(host + suffix for host in HOSTS for suffix in ('.runtimeconfig.json', '.deps.json'))
    with tarfile.open(archive, mode='r|gz') as tar:
        for member in tar:
            name = safe_path(member.name)
            require(name not in names, 'Duplicate archive entry: ' + name)
            names.add(name)
            require(member.isdir() or member.isfile(), 'Links or special archive entries are forbidden: ' + name)
            executable = member.isdir() or PurePosixPath(name).suffix in ('.sh', '.py') or name in HOSTS
            require(member.mode == (0o755 if executable else 0o644), 'Unexpected archive mode: ' + name)
            require(member.uid == 0 and member.gid == 0 and member.uname == 'root' and member.gname == 'root',
                    'Unexpected archive owner: ' + name)
            if member.isdir():
                continue
            require(member.size >= 0, 'Invalid archive member size: ' + name)
            if name in metadata:
                require(member.size <= 16 * 1024 * 1024, 'Metadata file is too large: ' + name)
            stream = tar.extractfile(member)
            hasher, content, read_size = hashlib.sha256(), bytearray(), 0
            with stream:
                while chunk := stream.read(256 * 1024):
                    if name in HOSTS and read_size == 0:
                        require(chunk.startswith(b'\x7fELF'), 'Not an ELF apphost: ' + name)
                    hasher.update(chunk)
                    read_size += len(chunk)
                    if name in metadata:
                        content.extend(chunk)
            require(read_size == member.size, 'Truncated archive member: ' + name)
            if name in HOSTS:
                require(read_size >= 4, 'Empty ELF apphost: ' + name)
            hashes[name], sizes[name] = hasher.hexdigest(), read_size
            if name in metadata:
                payloads[name] = bytes(content)
    required = metadata | HOSTS | DEPLOYMENT_FILES
    require(required <= hashes.keys(), 'Required package files are missing: ' + ', '.join(sorted(required - hashes.keys())))
    for name in names:
        for parent in PurePosixPath(name).parents:
            require(parent.as_posix() not in hashes, 'Archive file is also a parent directory: ' + name)
    checksums = {}
    for line in payloads['SHA256SUMS'].decode('utf-8').splitlines():
        match = re.fullmatch(r'([0-9a-f]{64}) [ *](.+)', line)
        require(match is not None, 'Invalid SHA256SUMS line')
        name = safe_path(match[2])
        require(name not in checksums and name != 'SHA256SUMS', 'Duplicate/self checksum entry: ' + name)
        checksums[name] = match[1]
    require(set(checksums) == hashes.keys() - {'SHA256SUMS'}, 'SHA256SUMS file set differs from archive')
    for name, expected in checksums.items():
        require(hashes[name] == expected, 'Archive checksum mismatch: ' + name)
    manifest = parse_json(payloads['package-manifest.json'], 'package-manifest.json')
    require(manifest['schemaVersion'] == 1 and manifest['runtimeIdentifier'] == 'linux-x64', 'Unsupported package schema/runtime identifier')
    require(manifest['runtimeFrameworkVersion'] == runtime_version, 'Manifest runtime version mismatch')
    require(re.fullmatch(r'[0-9a-f]{40,64}', manifest['sourceRevision']) is not None, 'Invalid source revision')
    require(re.fullmatch(r'\d+\.\d+\.\d+', manifest['contractsVersion']) is not None, 'Invalid Contracts version')
    require(set(manifest['fileIndexExcludes']) == {'package-manifest.json', 'SHA256SUMS'}, 'Unexpected manifest file exclusions')
    index = indexed_inputs(manifest['files'], 'manifest files')
    require(set(index) == hashes.keys() - {'package-manifest.json', 'SHA256SUMS'}, 'Manifest file set differs from archive')
    for name, item in index.items():
        require(item['bytes'] == sizes[name] and item['sha256'] == hashes[name], 'Manifest file index mismatch: ' + name)
    sql = payloads['db/deploy.sql'].decode('utf-8')
    migrations = sorted(set(re.findall(r"VALUES \('([0-9]{14}_[^']+)',", sql)))
    require(bool(migrations) and migrations == manifest['migrationIds'] and len(migrations) == manifest['migrationCount'],
            'Schema migration manifest mismatch')
    for host in sorted(HOSTS):
        runtime = parse_json(payloads[host + '.runtimeconfig.json'], host + '.runtimeconfig.json')['runtimeOptions']
        frameworks = runtime.get('includedFrameworks', [])
        require(len(frameworks) == 2 and {item['name'] for item in frameworks} == {'Microsoft.NETCore.App', 'Microsoft.AspNetCore.App'}
                and all(item['version'] == runtime_version for item in frameworks), 'Self-contained runtime mismatch: ' + host)
        deps = parse_json(payloads[host + '.deps.json'], host + '.deps.json')
        target_name = deps['runtimeTarget']['name']
        require(target_name.endswith('/linux-x64'), 'Dependency runtime target mismatch: ' + host)
        contract = 'Roblox.Trends.Contracts/' + manifest['contractsVersion']
        target = deps['targets'][target_name]
        require({name for name in target if name.startswith('Roblox.Trends.Contracts/')} == {contract}
                and {name for name in deps['libraries'] if name.startswith('Roblox.Trends.Contracts/')} == {contract},
                'Dependency Contracts version mismatch: ' + host)
        for framework in ('Microsoft.NETCore.App', 'Microsoft.AspNetCore.App'):
            prefix = 'runtimepack.' + framework + '.Runtime.linux-x64/'
            require({name for name in target if name.startswith(prefix)} == {prefix + runtime_version},
                    'Dependency runtime pack mismatch: ' + host)
    if repository is not None:
        repository_inputs(Path(repository), manifest, hashes)
    return {'passed': True, 'archive': str(archive.resolve()), 'archiveSha256': digest_file(archive),
            'fileCount': len(hashes), 'runtimeFrameworkVersion': runtime_version,
            'contractsVersion': manifest['contractsVersion'], 'migrationCount': len(migrations),
            'repositoryInputsVerified': repository is not None}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('--runtime-version', default='10.0.13')
    parser.add_argument('--repository', type=Path)
    args = parser.parse_args()
    try:
        print(json.dumps(verify_archive(args.archive, args.runtime_version, args.repository)))
    except (ValueError, KeyError, TypeError, OSError, tarfile.TarError, ET.ParseError) as error:
        print('Server archive verification failed: ' + str(error), file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
