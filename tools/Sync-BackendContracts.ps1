# Rebuild exact contract snapshot from adjacent backend repository.
# Usage: .\tools\Sync-BackendContracts.ps1
# Changes to DTOs require review + new API compatibility checks before deployment.
param([string]$Backend = (Join-Path $PSScriptRoot '..\..\Roblox-Backend-Trends-Project'))
$ErrorActionPreference = 'Stop'
$backendPath = (Resolve-Path $Backend).Path
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$targetRoot = Join-Path $root 'src\Roblox.Trends.ServerContracts'
$manifest = @{}
$entries = @()
Get-ChildItem (Join-Path $backendPath 'src\Roblox.Trends.Contracts') -Filter '*.cs' -File | ForEach-Object {
    $entries += @{ Source = $_.FullName; Relative = 'src/Roblox.Trends.Contracts/' + $_.Name; Target = (Join-Path $targetRoot ('Contracts\' + $_.Name)) }
}
@('IDiscoveryCatalogBrowser.cs', 'DiscoveryOrigin.cs') | ForEach-Object {
    $entries += @{
        Source = (Join-Path $backendPath ('src\Roblox.Trends.Application\Discovery\' + $_));
        Relative = 'src/Roblox.Trends.Application/Discovery/' + $_;
        Target = (Join-Path $targetRoot ('Discovery\' + $_))
    }
}
$entries += @{
    Source = (Join-Path $backendPath 'src\Roblox.Trends.Application\Growth\GameGrowthPolicy.cs');
    Relative = 'src/Roblox.Trends.Application/Growth/GameGrowthPolicy.cs';
    Target = (Join-Path $targetRoot 'Growth\GameGrowthPolicy.cs')
}
@('GameQualificationPolicy.cs', 'GameGrowthCalculator.cs') | ForEach-Object {
    $entries += @{
        Source = (Join-Path $backendPath ('src\Roblox.Trends.Application\Growth\' + $_));
        Relative = 'src/Roblox.Trends.Application/Growth/' + $_;
        Target = (Join-Path $targetRoot ('Growth\' + $_))
    }
}
foreach ($entry in $entries) {
    if (-not (Test-Path -LiteralPath $entry.Source -PathType Leaf)) { throw "Missing source contract: $($entry.Source)" }
}
Get-ChildItem (Join-Path $targetRoot 'Contracts') -File -Filter '*.cs' | Remove-Item -Force
foreach ($entry in $entries) {
    Copy-Item -LiteralPath $entry.Source -Destination $entry.Target -Force
    $manifest[$entry.Relative] = (Get-FileHash -LiteralPath $entry.Target -Algorithm SHA256).Hash.ToLowerInvariant()
}
$data = [ordered]@{
    origin = $backendPath
    strategy = 'Verbatim source snapshot only (no hand-maintained DTO definitions)'
    files = $manifest
}
$data | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $targetRoot 'SOURCE_MANIFEST.json') -Encoding UTF8
Write-Host "Synced $($entries.Count) server contract files. Review diff before build!"
