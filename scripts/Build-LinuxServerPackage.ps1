[CmdletBinding()]
param(
    [string]$OutputPath,
    [ValidatePattern('^10\.0\.\d+$')][string]$RuntimeVersion = '10.0.13',
    [switch]$PublishOnly,
    [string]$RepackageFrom,
    [string]$PythonExecutable = 'python'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$packageRepositoryRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $packageRepositoryRoot ('artifacts/server-linux-x64-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
}
$packageRoot = [System.IO.Path]::GetFullPath($OutputPath)
$packageArchive = $packageRoot + '.tar.gz'
$packageBuildLogs = $packageRoot + '.build-logs'
foreach ($packageNewPath in @($packageRoot, $packageArchive, $packageArchive + '.sha256', $packageArchive + '.report.json', $packageBuildLogs)) {
    if (Test-Path -LiteralPath $packageNewPath) {
        throw "Output already exists; choose a new path: $packageNewPath"
    }
}
if ($RepackageFrom -and $PublishOnly) { throw 'RepackageFrom and PublishOnly cannot be combined.' }
if (-not $RepackageFrom) { $null = Get-Command dotnet -ErrorAction Stop }
$null = Get-Command git -ErrorAction Stop
if (-not $PublishOnly) { $null = Get-Command $PythonExecutable -ErrorAction Stop }
$packageUtf8 = New-Object System.Text.UTF8Encoding($false)
$packageBuildStartedAtUtc = [DateTime]::UtcNow.ToString('o')
$packageOriginalManifest = $null

function Write-PackageText([string]$Path, [string]$Value) {
    [System.IO.File]::WriteAllText($Path, $Value.Replace("`r`n", "`n").Replace("`r", "`n"), $packageUtf8)
}

function Get-PackageRelativePath([string]$Root, [string]$Path) {
    return $Path.Substring($Root.TrimEnd([System.IO.Path]::DirectorySeparatorChar).Length + 1).Replace('\', '/')
}

function Get-PackageTimestamp([object]$Value) {
    if ($Value -is [DateTimeOffset]) { return $Value.ToUniversalTime().ToString('o') }
    if ($Value -is [DateTime]) { return $Value.ToUniversalTime().ToString('o') }
    return [string]$Value
}

function Invoke-PackageDotnet([string]$LogName, [string[]]$Arguments) {
    & dotnet @Arguments 2>&1 | Tee-Object -FilePath (Join-Path $packageBuildLogs $LogName) | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed ($LASTEXITCODE); see $packageBuildLogs/$LogName" }
}

$packagePreservedLocks = @{}
foreach ($packageLock in Get-ChildItem -LiteralPath $packageRepositoryRoot -Filter 'packages*.lock.json' -File -Recurse |
    Where-Object { $_.FullName -notmatch '[\\/]artifacts[\\/]|[\\/]\.git[\\/]' -and $_.Name -ne 'packages.linux-x64.lock.json' }) {
    $packagePreservedLocks[$packageLock.FullName] = (Get-FileHash -LiteralPath $packageLock.FullName -Algorithm SHA256).Hash
}
$packageRevision = (& git -C $packageRepositoryRoot rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine source revision.' }
$packageSourceDirty = -not [string]::IsNullOrWhiteSpace((& git -C $packageRepositoryRoot status --porcelain | Out-String))
$packageTrackedGenerated = @{}
$packageTrackedPaths = @()
if (-not $RepackageFrom) { $packageTrackedPaths = @(& git -C $packageRepositoryRoot ls-files) }
foreach ($packageTrackedPath in $packageTrackedPaths) {
    if ($packageTrackedPath -match '(^|/)obj/') {
        $packageTrackedFullPath = Join-Path $packageRepositoryRoot $packageTrackedPath
        if (Test-Path -LiteralPath $packageTrackedFullPath -PathType Leaf) {
            $packageTrackedGenerated[$packageTrackedFullPath] = [System.IO.File]::ReadAllBytes($packageTrackedFullPath)
        }
        else { $packageTrackedGenerated[$packageTrackedFullPath] = $null }
    }
}
$packageSourceFolders = @('src', 'RobloxTrendsWebApi')
$packageSourceFiles = @()
foreach ($packageSourceFolder in $packageSourceFolders) {
    $packageSourceFiles += Get-ChildItem -LiteralPath (Join-Path $packageRepositoryRoot $packageSourceFolder) -File -Recurse |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Extension -in @('.cs', '.csproj') }
}
if ($RepackageFrom) {
    $packageOriginalRoot = (Resolve-Path -LiteralPath $RepackageFrom).Path
    $packageVerifyPython = @'
import hashlib, json, pathlib, re, subprocess, sys, xml.etree.ElementTree as ET
source = pathlib.Path(sys.argv[1]).resolve()
repository = pathlib.Path(sys.argv[2]).resolve()
expected_runtime = sys.argv[3]
def fail(message):
    raise SystemExit('Cannot reuse published binaries: ' + message)
def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()
def safe_relative(value):
    if not isinstance(value, str) or not value or '\\' in value or ':' in value or '\x00' in value:
        fail('invalid relative path')
    path = pathlib.PurePosixPath(value)
    if path.is_absolute() or '..' in path.parts or value != path.as_posix():
        fail('unsafe relative path: ' + value)
    return value
for path in source.rglob('*'):
    if path.is_symlink() or getattr(path.lstat(), 'st_file_attributes', 0) & 0x400:
        fail('links/reparse points are not accepted: ' + str(path))
checksums = {}
for line in (source / 'SHA256SUMS').read_text(encoding='utf-8').splitlines():
    match = re.fullmatch(r'([0-9a-f]{64}) ([ *])(.+)', line)
    if not match:
        fail('invalid checksum line')
    name = safe_relative(match[3])
    if name in checksums or name == 'SHA256SUMS':
        fail('duplicate/self checksum entry: ' + name)
    checksums[name] = match[1]
actual_files = {path.relative_to(source).as_posix() for path in source.rglob('*') if path.is_file()}
if actual_files != set(checksums) | {'SHA256SUMS'}:
    fail('original package file set differs from SHA256SUMS')
for name, expected in checksums.items():
    if digest(source / name) != expected:
        fail('original checksum mismatch: ' + name)
manifest = json.loads((source / 'package-manifest.json').read_text(encoding='utf-8'))
if manifest.get('schemaVersion') != 1 or manifest.get('runtimeIdentifier') != 'linux-x64' or manifest.get('runtimeFrameworkVersion') != expected_runtime:
    fail('unsupported runtime/package manifest')
if not re.fullmatch(r'[0-9a-f]{40,64}', manifest.get('sourceRevision', '')):
    fail('invalid recorded source revision')
indexed = {}
for item in manifest['files']:
    name = safe_relative(item['path'])
    if name in indexed or name not in checksums or item['sha256'] != checksums[name] or item['bytes'] != (source / name).stat().st_size:
        fail('original manifest file index mismatch: ' + name)
    indexed[name] = item
if set(indexed) != set(checksums) - {'package-manifest.json'}:
    fail('original manifest file set differs from checksum set')
for folder, host in [('api', 'RobloxTrendsWebApi'), ('worker', 'Roblox.Trends.Worker')]:
    binary = source / 'app' / folder / host
    with binary.open('rb') as stream:
        if stream.read(4) != b'\x7fELF':
            fail('not an ELF apphost: ' + str(binary))
    options = json.loads((binary.with_name(host + '.runtimeconfig.json')).read_text())['runtimeOptions']
    frameworks = options.get('includedFrameworks', [])
    if {item['name'] for item in frameworks} != {'Microsoft.NETCore.App', 'Microsoft.AspNetCore.App'} or any(item['version'] != expected_runtime for item in frameworks):
        fail('self-contained framework versions differ from manifest')
source_index = {safe_relative(item['path']): item['sha256'] for item in manifest['sourceFiles']}
if len(source_index) != len(manifest['sourceFiles']):
    fail('duplicate original source input')
current_inputs = {path.relative_to(repository).as_posix(): path for folder in ['src', 'RobloxTrendsWebApi']
                  for path in (repository / folder).rglob('*') if path.is_file() and path.suffix in ['.cs', '.csproj']
                  and not {'bin', 'obj'}.intersection(path.relative_to(repository).parts)}
if set(source_index) != set(current_inputs):
    fail('source/project input set changed; rebuild required')
for name, path in current_inputs.items():
    if digest(path) != source_index[name]:
        fail('source/project input changed; rebuild required: ' + name)
contracts = ET.parse(repository / 'src/Roblox.Trends.Contracts/Roblox.Trends.Contracts.csproj').findtext('./PropertyGroup/Version')
if contracts != manifest['contractsVersion']:
    fail('Contracts version differs from original build')
sql = (source / 'db/deploy.sql').read_text(encoding='utf-8')
current_sql = (repository / 'src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql').read_text(encoding='utf-8-sig').replace('\r\n', '\n').replace('\r', '\n')
if sql != current_sql:
    fail('schema deployment input changed; rebuild required')
migrations = sorted(set(re.findall(r"VALUES \('([0-9]{14}_[^']+)',", sql)))
if migrations != manifest['migrationIds'] or len(migrations) != manifest['migrationCount']:
    fail('schema migration manifest differs')
if manifest.get('buildInputs'):
    for item in manifest['buildInputs']:
        if digest(repository / safe_relative(item['path'])) != item['sha256']:
            fail('build input changed; rebuild required: ' + item['path'])
else:
    # Older verified packages record C#/project inputs but omit repository-wide MSBuild settings.
    # Require those settings to still match the exact recorded revision rather than guessing.
    settings = ['Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props',
                'global.json', 'NuGet.Config', 'nuget.config']
    recorded = subprocess.run(['git', '-C', str(repository), 'ls-tree', '-r', '--name-only',
                               manifest['sourceRevision'], '--', *settings], capture_output=True, text=True)
    current = {path.name for path in repository.iterdir() if path.is_file() and path.name.lower() in {name.lower() for name in settings}}
    if recorded.returncode != 0 or current != set(recorded.stdout.splitlines()):
        fail('legacy package MSBuild input set changed; rebuild required')
    result = subprocess.run(['git', '-C', str(repository), 'diff', '--quiet', manifest['sourceRevision'], '--',
                             *settings])
    if result.returncode != 0:
        fail('legacy package MSBuild inputs no longer match its revision; rebuild required')
print(json.dumps(manifest))
'@
    $packageVerifiedJson = (& $PythonExecutable -c $packageVerifyPython $packageOriginalRoot $packageRepositoryRoot $RuntimeVersion | Out-String)
    if ($LASTEXITCODE -ne 0) { throw 'Original package verification failed; no output was created.' }
    $packageJsonParameters = @{ InputObject = $packageVerifiedJson }
    if ((Get-Command ConvertFrom-Json).Parameters.ContainsKey('DateKind')) { $packageJsonParameters['DateKind'] = 'String' }
    $packageOriginalManifest = ConvertFrom-Json @packageJsonParameters
    $packageRevision = [string]$packageOriginalManifest.sourceRevision
    $packageSourceDirty = [bool]$packageOriginalManifest.sourceWorkingTreeDirty
    $packageOriginalManifestHash = (Get-FileHash -LiteralPath (Join-Path $packageOriginalRoot 'package-manifest.json') -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host 'Original package checksums, runtime, Contracts, schema and source inputs verified; reusing published app/db files.'
}
New-Item -ItemType Directory -Path $packageRoot, $packageBuildLogs -Force | Out-Null
Push-Location $packageRepositoryRoot
try {
    $packageProjects = @(
        @{ Project = 'RobloxTrendsWebApi/RobloxTrendsWebApi.csproj'; Name = 'api'; Host = 'RobloxTrendsWebApi' },
        @{ Project = 'src/Roblox.Trends.Worker/Roblox.Trends.Worker.csproj'; Name = 'worker'; Host = 'Roblox.Trends.Worker' }
    )
    if ($RepackageFrom) {
        Copy-Item -LiteralPath (Join-Path $packageOriginalRoot 'app') -Destination (Join-Path $packageRoot 'app') -Recurse
        Copy-Item -LiteralPath (Join-Path $packageOriginalRoot 'db') -Destination (Join-Path $packageRoot 'db') -Recurse
        foreach ($packageOriginalFile in $packageOriginalManifest.files | Where-Object { $_.path -match '^(app|db)/' }) {
            $packageCopiedPath = Join-Path $packageRoot $packageOriginalFile.path
            if ((Get-FileHash -LiteralPath $packageCopiedPath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $packageOriginalFile.sha256) {
                throw "Copied published input differs from original manifest: $($packageOriginalFile.path)"
            }
        }
    }
    else {
        foreach ($packageProject in $packageProjects) {
            $packageCommon = @('-r', 'linux-x64', '-p:SelfContained=true', "-p:RuntimeFrameworkVersion=$RuntimeVersion",
                '-p:NuGetAudit=true', '-p:NuGetAuditMode=all', '-p:NuGetAuditLevel=low', '-m:1', '--disable-build-servers')
            # Regenerate only the dedicated Linux RID graph; ordinary and Windows locks are checked below.
            Invoke-PackageDotnet ($packageProject.Name + '-restore-evaluate.log') (@('restore', $packageProject.Project, '--force-evaluate') + $packageCommon)
            Invoke-PackageDotnet ($packageProject.Name + '-restore-locked.log') (@('restore', $packageProject.Project, '--locked-mode') + $packageCommon)
            $packagePublishPath = Join-Path $packageRoot ('app/' + $packageProject.Name)
            Invoke-PackageDotnet ($packageProject.Name + '-publish.log') (@('publish', $packageProject.Project, '-c', 'Release',
                '--self-contained', 'true', '--no-restore', '-p:PublishSingleFile=false', '-p:PublishTrimmed=false',
                '-p:DebugType=None', '-p:DebugSymbols=false', '-p:RestoreLockedMode=true', '-o', $packagePublishPath) + $packageCommon)
            foreach ($packageGeneratedFile in Get-ChildItem -LiteralPath $packagePublishPath -File -Recurse |
                Where-Object { $_.Extension -in @('.pdb', '.cs') -or $_.Name -match '^packages.*\.lock\.json$|^appsettings(?:\..+)?\.json$' }) {
                if (-not $packageGeneratedFile.FullName.StartsWith($packageRoot + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
                    throw 'Refusing to remove a generated file outside this package.'
                }
                Remove-Item -LiteralPath $packageGeneratedFile.FullName
            }
            $packageHostPath = Join-Path $packagePublishPath $packageProject.Host
            $packageHostBytes = [System.IO.File]::ReadAllBytes($packageHostPath)
            if ($packageHostBytes.Length -lt 4 -or $packageHostBytes[0] -ne 127 -or $packageHostBytes[1] -ne 69 -or
                $packageHostBytes[2] -ne 76 -or $packageHostBytes[3] -ne 70) { throw "Not an ELF apphost: $packageHostPath" }
            $packageRuntimeConfigPath = Join-Path $packagePublishPath ($packageProject.Host + '.runtimeconfig.json')
            $packageRuntimeConfig = Get-Content -LiteralPath $packageRuntimeConfigPath -Raw | ConvertFrom-Json
            $packageFrameworks = @($packageRuntimeConfig.runtimeOptions.includedFrameworks)
            if ($packageFrameworks.Count -eq 0 -or @($packageFrameworks | Where-Object { $_.version -ne $RuntimeVersion }).Count -ne 0) {
                throw "Self-contained runtime must be exactly $RuntimeVersion in $packageRuntimeConfigPath"
            }
        }
    }
    foreach ($packageLockPath in $packagePreservedLocks.Keys) {
        if ((Get-FileHash -LiteralPath $packageLockPath -Algorithm SHA256).Hash -ne $packagePreservedLocks[$packageLockPath]) {
            throw "An ordinary/Windows lock changed unexpectedly: $packageLockPath"
        }
    }
    $packageSqlSource = Join-Path $packageRepositoryRoot 'src/Roblox.Trends.Infrastructure.Persistence/Migrations/deploy.sql'
    if (-not $RepackageFrom) {
        New-Item -ItemType Directory -Path (Join-Path $packageRoot 'db') -Force | Out-Null
        Write-PackageText (Join-Path $packageRoot 'db/deploy.sql') ([System.IO.File]::ReadAllText($packageSqlSource))
    }
    if ($PublishOnly) {
        Write-Host "Linux app publish passed: $packageRoot (no deploy archive requested)."
        return
    }
    $packageDeploySource = Join-Path $packageRepositoryRoot 'deploy/linux-x64'
    $packageRequiredAssets = @('install.sh', 'configure.py', 'deploy-certificate.sh', 'status.sh',
        'roblox-trends.slice', 'roblox-trends-api.service', 'roblox-trends-worker@.service')
    foreach ($packageRequiredAsset in $packageRequiredAssets) {
        if (-not (Test-Path -LiteralPath (Join-Path $packageDeploySource $packageRequiredAsset) -PathType Leaf)) {
            throw "Deployment asset not ready: $packageRequiredAsset. Published outputs are preserved."
        }
    }
    # Explicit inputs prevent an accidentally copied live configuration or credential file from shipping.
    $packageDeployAssets = $packageRequiredAssets + @('api/appsettings.example.json', 'worker/appsettings.example.json')
    $packageDeploymentInputs = @()
    foreach ($packageRelative in $packageDeployAssets) {
        $packageDeployFilePath = Join-Path $packageDeploySource $packageRelative
        if (-not (Test-Path -LiteralPath $packageDeployFilePath -PathType Leaf)) { continue }
        $packageTargetFile = Join-Path $packageRoot $packageRelative
        New-Item -ItemType Directory -Path (Split-Path -Parent $packageTargetFile) -Force | Out-Null
        Write-PackageText $packageTargetFile ([System.IO.File]::ReadAllText($packageDeployFilePath))
        $packageDeploymentInputs += [ordered]@{
            sourcePath = Get-PackageRelativePath $packageRepositoryRoot $packageDeployFilePath; packagePath = $packageRelative;
            sourceSha256 = (Get-FileHash -LiteralPath $packageDeployFilePath -Algorithm SHA256).Hash.ToLowerInvariant();
            packageSha256 = (Get-FileHash -LiteralPath $packageTargetFile -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
    $packageGuideSource = Join-Path $packageDeploySource 'PACKAGE_README.md'
    if (-not (Test-Path -LiteralPath $packageGuideSource -PathType Leaf)) { throw 'Portable PACKAGE_README.md is missing.' }
    $packageGuideTarget = Join-Path $packageRoot 'README.md'
    Write-PackageText $packageGuideTarget ([System.IO.File]::ReadAllText($packageGuideSource))
    $packageDeploymentInputs += [ordered]@{
        sourcePath = Get-PackageRelativePath $packageRepositoryRoot $packageGuideSource; packagePath = 'README.md';
        sourceSha256 = (Get-FileHash -LiteralPath $packageGuideSource -Algorithm SHA256).Hash.ToLowerInvariant();
        packageSha256 = (Get-FileHash -LiteralPath $packageGuideTarget -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $packageForbidden = @(Get-ChildItem -LiteralPath $packageRoot -File -Recurse | Where-Object {
        $_.Extension -in @('.cs', '.csproj', '.pdb', '.html', '.htm', '.js', '.mjs', '.css', '.exe', '.sln', '.slnx') -or
        $_.Name -match '^packages.*\.lock\.json$|System\.Windows\.Forms|Roblox\.Trends\.(Desktop|ServerContracts)|RobloxTrendsLauncher' -or
        $_.FullName -match '[\\/]wwwroot[\\/]'
    })
    if ($packageForbidden.Count -gt 0) { throw ('Unexpected source/UI/Windows files: ' + (($packageForbidden.Name) -join ', ')) }
    [xml]$packageContractsProject = Get-Content -LiteralPath (Join-Path $packageRepositoryRoot 'src/Roblox.Trends.Contracts/Roblox.Trends.Contracts.csproj') -Raw
    $packageContractVersion = [string]$packageContractsProject.Project.PropertyGroup.Version
    if ([string]::IsNullOrWhiteSpace($packageContractVersion)) { throw 'Contracts version is missing.' }
    $packageMigrationIds = @([regex]::Matches([System.IO.File]::ReadAllText($packageSqlSource), "VALUES \('([0-9]{14}_[^']+)',") |
        ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    if ($packageMigrationIds.Count -eq 0) { throw 'No schema migration IDs found.' }
    $packageFileIndex = @(Get-ChildItem -LiteralPath $packageRoot -File -Recurse | Sort-Object FullName | ForEach-Object {
        [ordered]@{ path = Get-PackageRelativePath $packageRoot $_.FullName; bytes = $_.Length;
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
    $packageSourceIndex = @($packageSourceFiles | Sort-Object FullName | ForEach-Object {
        [ordered]@{ path = Get-PackageRelativePath $packageRepositoryRoot $_.FullName;
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
    $packageBuildInputFiles = @('Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props',
        'global.json', 'NuGet.Config', 'nuget.config') | ForEach-Object { Join-Path $packageRepositoryRoot $_ } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }
    $packageBuildInputFiles += @(Get-ChildItem -LiteralPath (Join-Path $packageRepositoryRoot 'src'),
        (Join-Path $packageRepositoryRoot 'RobloxTrendsWebApi') -Filter 'packages.linux-x64.lock.json' -File -Recurse |
        ForEach-Object { $_.FullName })
    $packageBuildInputs = @($packageBuildInputFiles | Sort-Object -Unique | ForEach-Object {
        [ordered]@{ path = Get-PackageRelativePath $packageRepositoryRoot $_;
            sha256 = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
    if ($RepackageFrom) {
        $packageSourceIndex = @($packageOriginalManifest.sourceFiles)
        if ($packageOriginalManifest.PSObject.Properties.Name -contains 'builtAtUtc') {
            $packageBuildStartedAtUtc = Get-PackageTimestamp $packageOriginalManifest.builtAtUtc
        }
        else { $packageBuildStartedAtUtc = Get-PackageTimestamp $packageOriginalManifest.createdAtUtc }
        if ($packageOriginalManifest.PSObject.Properties.Name -contains 'buildInputs') {
            $packageBuildInputs = @($packageOriginalManifest.buildInputs)
        }
    }
    $packageManifest = [ordered]@{
        schemaVersion = 1; createdAtUtc = [DateTime]::UtcNow.ToString('o'); sourceRevision = $packageRevision;
        builtAtUtc = $packageBuildStartedAtUtc;
        sourceWorkingTreeDirty = $packageSourceDirty; runtimeIdentifier = 'linux-x64'; runtimeFrameworkVersion = $RuntimeVersion;
        contractsVersion = $packageContractVersion; migrationCount = $packageMigrationIds.Count; migrationIds = $packageMigrationIds;
        preservedOrdinaryAndWindowsLockCount = $packagePreservedLocks.Count; sourceFiles = $packageSourceIndex; buildInputs = $packageBuildInputs;
        deploymentInputs = $packageDeploymentInputs;
        fileIndexExcludes = @('package-manifest.json', 'SHA256SUMS'); files = $packageFileIndex
    }
    if ($RepackageFrom) {
        $packageManifest['repackagedFrom'] = [ordered]@{
            packageName = Split-Path -Leaf $packageOriginalRoot; manifestSha256 = $packageOriginalManifestHash;
            originalCreatedAtUtc = Get-PackageTimestamp $packageOriginalManifest.createdAtUtc;
            verification = 'Full original checksums, file index, ELF/runtime, Contracts, migrations and unchanged app/db source inputs';
            legacyBuildInputsCheckedAgainstSourceRevision = -not ($packageOriginalManifest.PSObject.Properties.Name -contains 'buildInputs')
        }
    }
    Write-PackageText (Join-Path $packageRoot 'package-manifest.json') (($packageManifest | ConvertTo-Json -Depth 12) + "`n")
    $packageChecksums = @(Get-ChildItem -LiteralPath $packageRoot -File -Recurse | Sort-Object FullName | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' +
            (Get-PackageRelativePath $packageRoot $_.FullName)
    })
    Write-PackageText (Join-Path $packageRoot 'SHA256SUMS') (($packageChecksums -join "`n") + "`n")
    $packageArchivePython = @'
import gzip, os, pathlib, sys, tarfile
root = pathlib.Path(sys.argv[1]).resolve()
archive = pathlib.Path(sys.argv[2])
with archive.open('xb') as raw:
    with gzip.GzipFile(filename='', mode='wb', fileobj=raw, mtime=0, compresslevel=6) as zipped:
        with tarfile.open(fileobj=zipped, mode='w') as tar:
            for path in sorted(root.rglob('*')):
                relative = path.relative_to(root).as_posix()
                info = tar.gettarinfo(str(path), arcname=relative)
                info.uid = info.gid = 0
                info.uname = info.gname = 'root'
                info.mtime = 0
                info.mode = 0o755 if path.is_dir() or path.suffix in ('.sh', '.py') or relative in ('app/api/RobloxTrendsWebApi', 'app/worker/Roblox.Trends.Worker') else 0o644
                if path.is_file():
                    with path.open('rb') as source:
                        tar.addfile(info, source)
                else:
                    tar.addfile(info)
with tarfile.open(archive, 'r:gz') as tar:
    for member in tar.getmembers():
        if member.name.startswith('/') or '..' in pathlib.PurePosixPath(member.name).parts or member.issym() or member.islnk():
            raise SystemExit('Unsafe archive entry: ' + member.name)
        expected = 0o755 if member.isdir() or pathlib.PurePosixPath(member.name).suffix in ('.sh', '.py') or member.name in ('app/api/RobloxTrendsWebApi', 'app/worker/Roblox.Trends.Worker') else 0o644
        if member.mode != expected or not (member.isdir() or member.isfile()):
            raise SystemExit('Unexpected archive mode/type: ' + member.name)
print('Archive entries and executable modes verified')
'@
    & $PythonExecutable -c $packageArchivePython $packageRoot $packageArchive
    if ($LASTEXITCODE -ne 0) { throw 'Archive generation failed; partial output is preserved.' }
    & $PythonExecutable (Join-Path $PSScriptRoot 'Verify-LinuxServerPackage.py') $packageArchive --repository $packageRepositoryRoot --runtime-version $RuntimeVersion |
        Tee-Object -FilePath (Join-Path $packageBuildLogs 'archive-verification.json') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Final archive verification failed; the previous ready descriptor is preserved.' }
    $packageArchiveHash = (Get-FileHash -LiteralPath $packageArchive -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-PackageText ($packageArchive + '.sha256') ($packageArchiveHash + '  ' + [System.IO.Path]::GetFileName($packageArchive) + "`n")
    $packageReport = [ordered]@{
        packagePath = $packageRoot; archivePath = $packageArchive; archiveBytes = (Get-Item -LiteralPath $packageArchive).Length;
        archiveSha256 = $packageArchiveHash; runtimeFrameworkVersion = $RuntimeVersion; contractsVersion = $packageContractVersion;
        migrationCount = $packageMigrationIds.Count; fileCount = $packageChecksums.Count + 1;
        sourceRevision = $packageRevision; binariesReused = [bool]$RepackageFrom; builtAtUtc = $packageBuildStartedAtUtc;
        archivePathsAndModesVerified = $true; preservedOrdinaryAndWindowsLockCount = $packagePreservedLocks.Count;
        deploymentInputs = $packageDeploymentInputs
    }
    Write-PackageText ($packageArchive + '.report.json') (($packageReport | ConvertTo-Json -Depth 5) + "`n")
    $packageArtifactsRoot = [System.IO.Path]::GetFullPath((Join-Path $packageRepositoryRoot 'artifacts')) + [System.IO.Path]::DirectorySeparatorChar
    if ($packageArchive.StartsWith($packageArtifactsRoot, [StringComparison]::OrdinalIgnoreCase)) {
        $packageReadyPath = Join-Path $packageArtifactsRoot 'VPS-READY.json'
        $packageReadyTemporary = $packageReadyPath + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
        $packageReady = [ordered]@{
            Archive = Get-PackageRelativePath $packageRepositoryRoot $packageArchive; Sha256 = $packageArchiveHash;
            Bytes = (Get-Item -LiteralPath $packageArchive).Length; VerifiedAtUtc = [DateTime]::UtcNow.ToString('o');
            RuntimeFrameworkVersion = $RuntimeVersion; ContractsVersion = $packageContractVersion;
            MigrationCount = $packageMigrationIds.Count; SourceRevision = $packageRevision
        }
        try {
            Write-PackageText $packageReadyTemporary (($packageReady | ConvertTo-Json -Depth 3) + "`n")
            if (Test-Path -LiteralPath $packageReadyPath -PathType Leaf) {
                [System.IO.File]::Replace($packageReadyTemporary, $packageReadyPath, $null)
            }
            else { [System.IO.File]::Move($packageReadyTemporary, $packageReadyPath) }
        }
        finally {
            if (Test-Path -LiteralPath $packageReadyTemporary -PathType Leaf) { Remove-Item -LiteralPath $packageReadyTemporary }
        }
        Write-Host "Verified launcher descriptor ready: $packageReadyPath"
    }
    else { Write-Host 'Archive is outside artifacts; the launcher descriptor was not changed.' }
    Write-Host "Linux server archive ready: $packageArchive"
    Write-Host "SHA256: $packageArchiveHash"
    Write-Host "Runtime $RuntimeVersion / Contracts $packageContractVersion / migrations $($packageMigrationIds.Count)"
}
finally {
    # This repository still tracks some generated files. Preserve their exact initial contents.
    foreach ($packageTrackedFullPath in $packageTrackedGenerated.Keys) {
        if ($null -eq $packageTrackedGenerated[$packageTrackedFullPath]) {
            if (Test-Path -LiteralPath $packageTrackedFullPath -PathType Leaf) {
                Remove-Item -LiteralPath $packageTrackedFullPath
            }
        }
        else {
            [System.IO.File]::WriteAllBytes($packageTrackedFullPath, $packageTrackedGenerated[$packageTrackedFullPath])
        }
    }
    Pop-Location
}
