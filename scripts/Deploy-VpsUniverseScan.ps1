[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$archive = Join-Path $PSScriptRoot '../artifacts/vps-universe-scan.tar.gz'
$expectedArchiveSha256 = '89352754fd0c862d7b80f4812ab70ace86fc7fa3693a9ebca59cbeb6c6ca4401'
$expectedUpdateId = '2d12b21e3136636a'
if ($expectedArchiveSha256 -notmatch '^[a-f0-9]{64}$' -or $expectedUpdateId -notmatch '^[a-f0-9]{16}$') {
    throw 'The Universe scan update has not been verified and pinned for deployment yet.'
}
if (-not (Test-Path -LiteralPath $archive -PathType Leaf)) {
    throw 'Verified Universe scan update archive is missing.'
}
if ((Get-Item -LiteralPath $archive).Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'The update archive must be a regular file.'
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expectedArchiveSha256) {
    throw 'Universe scan update checksum differs; nothing was uploaded.'
}
$uploadNonce = [guid]::NewGuid().ToString('N')
$remoteArchive = 'vps-universe-scan-' + $expectedUpdateId + '-' + $uploadNonce + '.tar.gz'
Write-Host '[1/2] Uploading the verified update. Enter the VPS root password when SSH asks.'
& scp $archive ('root@168.113.171.225:/root/' + $remoteArchive)
if ($LASTEXITCODE -ne 0) { throw 'Upload failed; server installation was not started.' }
Write-Host '[2/2] Verifying the package, backing up the database and applying the update.'
Write-Host 'The installer preserves credentials and the original Search deadline. Services pause during the update.'
$remote = @'
set -eu
umask 077
python3 - <<'PY'
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import tarfile

expected = '@@SHA@@'
update_id = '@@ID@@'
source = Path('/root/@@ARCHIVE@@')
target = Path('/root/roblox-universe94-' + update_id)
if source.is_symlink() or not source.is_file() or any(parent.is_symlink() for parent in source.parents):
    raise SystemExit('Expected a regular uploaded archive in /root.')
if source.stat().st_uid != 0 or source.stat().st_mode & 0o022 or source.stat().st_size > 64 * 1024 * 1024:
    raise SystemExit('Unexpected uploaded archive ownership, permissions or size.')
checksum = hashlib.sha256()
with source.open('rb') as stream:
    for chunk in iter(lambda: stream.read(1024 * 1024), b''):
        checksum.update(chunk)
if checksum.hexdigest() != expected:
    raise SystemExit('Uploaded archive checksum differs; installation was not started.')

def permitted(name):
    return name in ('manifest.json', 'apply.py', 'db/universe-scan.sql') or bool(re.fullmatch(
        r'payload/(api|worker)/Roblox[A-Za-z0-9.]*\.(dll|deps\.json|runtimeconfig\.json)', name))

with tarfile.open(source, 'r:gz') as archive:
    members = archive.getmembers()
    names = [member.name for member in members]
    if (not 4 <= len(members) <= 51 or len(names) != len(set(names))
        or sum(member.size for member in members) > 128 * 1024 * 1024
        or any(not member.isfile() or not 0 < member.size <= 32 * 1024 * 1024
               or not permitted(member.name) or '\\' in member.name
               or any(part in ('', '.', '..') for part in member.name.split('/')) for member in members)
        or not {'manifest.json', 'apply.py', 'db/universe-scan.sql'}.issubset(names)):
        raise SystemExit('Unsafe archive inventory; nothing was extracted.')
    manifest_member = next(member for member in members if member.name == 'manifest.json')
    if manifest_member.size > 2 * 1024 * 1024:
        raise SystemExit('Oversized update manifest.')
    manifest = json.load(archive.extractfile(manifest_member))
    identity = dict(manifest)
    claimed = identity.pop('updateId', None)
    if claimed != update_id or hashlib.sha256(json.dumps(identity, sort_keys=True).encode()).hexdigest()[:16] != update_id:
        raise SystemExit('Unexpected package identity; nothing was extracted.')
    files = manifest.get('files', [])
    if not 1 <= len(files) <= 48 or len({item['path'] for item in files}) != len(files):
        raise SystemExit('Unexpected manifest file inventory.')
    expected_names = {'manifest.json', 'apply.py', 'db/universe-scan.sql'} | {'payload/' + item['path'] for item in files}
    if set(names) != expected_names or any(item['path'].endswith('/Roblox.Trends.Contracts.dll') for item in files):
        raise SystemExit('Archive inventory differs from the manifest.')
    payload = {member.name: archive.extractfile(member).read() for member in members}
    for item in files:
        content = payload['payload/' + item['path']]
        if len(content) != item['bytes'] or hashlib.sha256(content).hexdigest() != item['newSha256']:
            raise SystemExit('Application payload checksum mismatch.')
    migration = manifest.get('migrationSql', {})
    content = payload['db/universe-scan.sql']
    if (migration.get('path') != 'db/universe-scan.sql'
        or len(content) != migration.get('bytes') or hashlib.sha256(content).hexdigest() != migration.get('sha256')):
        raise SystemExit('Migration payload checksum mismatch.')

if target.is_symlink() or any(parent.is_symlink() for parent in target.parents):
    raise SystemExit('Package destination symlink rejected.')
if target.exists():
    if not target.is_dir() or target.stat().st_uid != 0 or stat.S_IMODE(target.stat().st_mode) & 0o077:
        raise SystemExit('Expected a root-owned private package directory.')
    for path in target.rglob('*'):
        if path.is_symlink() or not (path.is_file() or path.is_dir()):
            raise SystemExit('Existing package has an unsafe entry.')
        if path.is_file() and path.relative_to(target).as_posix() not in expected_names:
            raise SystemExit('Existing package contains an unexpected file.')
else:
    target.mkdir(mode=0o700)
for name, content in payload.items():
    destination = target / name
    destination.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    if any(parent.is_symlink() for parent in destination.parents):
        raise SystemExit('Package parent symlink rejected.')
    if destination.exists() or destination.is_symlink():
        if (destination.is_symlink() or not destination.is_file()
            or destination.stat().st_uid != 0 or stat.S_IMODE(destination.stat().st_mode) & 0o077
            or destination.read_bytes() != content):
            raise SystemExit('Existing package differs; manual review required.')
        continue
    descriptor = os.open(destination, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600)
    with os.fdopen(descriptor, 'wb') as stream:
        stream.write(content)
        stream.flush()
        os.fsync(stream.fileno())
print('Verified package extracted. Starting the controlled database update.')
PY
python3 /root/roblox-universe94-@@ID@@/apply.py --package /root/roblox-universe94-@@ID@@
'@
$remote = $remote.Replace('@@SHA@@', $expectedArchiveSha256).Replace('@@ID@@', $expectedUpdateId).Replace('@@ARCHIVE@@', $remoteArchive)
& ssh -t -o ServerAliveInterval=30 'root@168.113.171.225' $remote
if ($LASTEXITCODE -ne 0) {
    throw 'Universe scan update stopped. Keep the output above; do not run an older installer to recover.'
}
