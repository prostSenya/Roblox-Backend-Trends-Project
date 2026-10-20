[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/contracts')
)

$ErrorActionPreference = 'Stop'
$contractsRepo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$contractsProject = Join-Path $contractsRepo 'src/Roblox.Trends.Contracts/Roblox.Trends.Contracts.csproj'
[xml]$contractsXml = Get-Content -LiteralPath $contractsProject -Raw
$contractsVersion = [string]$contractsXml.Project.PropertyGroup.Version
if ([string]::IsNullOrWhiteSpace($contractsVersion)) {
    throw 'Contracts project must declare an explicit package version.'
}
$contractsOutput = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($contractsOutput) | Out-Null
& dotnet pack $contractsProject --configuration Release --no-restore --output $contractsOutput --nologo -m:1 --disable-build-servers
if ($LASTEXITCODE -ne 0) {
    throw "Contracts pack failed with exit code $LASTEXITCODE."
}
$contractsPackage = Join-Path $contractsOutput ("Roblox.Trends.Contracts.$contractsVersion.nupkg")
# NuGet's core-property relationship IDs and ZIP times can depend on the output
# directory. Canonicalize only the unsigned container; the compiled DLL is unchanged.
$contractsEntries = [Collections.Generic.SortedDictionary[string, byte[]]]::new([StringComparer]::Ordinal)
$contractsArchive = [IO.Compression.ZipFile]::OpenRead($contractsPackage)
try {
    foreach ($contractsEntry in $contractsArchive.Entries) {
        $contractsEntryName = $contractsEntry.FullName
        $contractsBuffer = [IO.MemoryStream]::new()
        $contractsStream = $contractsEntry.Open()
        try { $contractsStream.CopyTo($contractsBuffer) }
        finally { $contractsStream.Dispose() }
        $contractsBytes = $contractsBuffer.ToArray()
        $contractsBuffer.Dispose()
        if ($contractsEntryName.EndsWith('.psmdcp')) {
            $contractsEntryName = 'package/services/metadata/core-properties/contracts.psmdcp'
        }
        if ($contractsEntryName -eq '_rels/.rels') {
            $contractsRelations = '<?xml version="1.0" encoding="utf-8"?>' +
                '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">' +
                '<Relationship Type="http://schemas.microsoft.com/packaging/2010/07/manifest" Target="/Roblox.Trends.Contracts.nuspec" Id="Manifest" />' +
                '<Relationship Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="/package/services/metadata/core-properties/contracts.psmdcp" Id="Metadata" />' +
                '</Relationships>'
            $contractsBytes = [Text.Encoding]::UTF8.GetBytes($contractsRelations)
        }
        $contractsEntries.Add($contractsEntryName, $contractsBytes)
    }
} finally { $contractsArchive.Dispose() }
$contractsTemporaryPackage = $contractsPackage + '.normalizing'
$contractsOutputStream = [IO.File]::Create($contractsTemporaryPackage)
$contractsCanonicalArchive = [IO.Compression.ZipArchive]::new($contractsOutputStream, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($contractsEntryName in $contractsEntries.Keys) {
        $contractsEntry = $contractsCanonicalArchive.CreateEntry($contractsEntryName, [IO.Compression.CompressionLevel]::Optimal)
        $contractsEntry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
        $contractsEntry.ExternalAttributes = 0
        $contractsStream = $contractsEntry.Open()
        try { $contractsStream.Write($contractsEntries[$contractsEntryName], 0, $contractsEntries[$contractsEntryName].Length) }
        finally { $contractsStream.Dispose() }
    }
} finally { $contractsCanonicalArchive.Dispose(); $contractsOutputStream.Dispose() }
[IO.File]::Move($contractsTemporaryPackage, $contractsPackage, $true)
$contractsFiles = [ordered]@{}
Get-ChildItem -LiteralPath (Split-Path $contractsProject -Parent) -Recurse -File |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Extension -in @('.cs', '.csproj', '.md') } |
    Sort-Object FullName | ForEach-Object {
        $contractsRelative = $_.FullName.Substring($contractsRepo.Length + 1).Replace('\', '/')
        $contractsFiles[$contractsRelative] = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
$contractsManifest = [ordered]@{
    packageId = 'Roblox.Trends.Contracts'
    version = $contractsVersion
    targetFramework = 'net10.0'
    sha256 = (Get-FileHash -LiteralPath $contractsPackage -Algorithm SHA256).Hash.ToLowerInvariant()
    sourceFiles = $contractsFiles
}
$contractsManifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $contractsOutput 'manifest.json') -Encoding UTF8
Write-Host "Published Roblox.Trends.Contracts $contractsVersion and SHA-256 manifest to $contractsOutput"
