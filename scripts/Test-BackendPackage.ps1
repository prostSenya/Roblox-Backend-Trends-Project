[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$Path)

$ErrorActionPreference = 'Stop'
$backendPackageRoot = (Resolve-Path -LiteralPath $Path).Path
foreach ($backendRequired in @('app/api/RobloxTrendsWebApi.exe', 'app/worker/Roblox.Trends.Worker.exe', 'db/deploy.sql')) {
    if (-not (Test-Path -LiteralPath (Join-Path $backendPackageRoot $backendRequired) -PathType Leaf)) {
        throw "Incomplete backend package: $backendRequired is missing."
    }
}
$backendForbidden = @(Get-ChildItem -LiteralPath $backendPackageRoot -Recurse -File | Where-Object {
    $_.Extension -in @('.html', '.htm', '.js', '.mjs', '.css', '.cs', '.sln', '.slnx') -or
    $_.Name -match 'Roblox\.Trends\.(Desktop|ServerContracts)|System\.Windows\.Forms|RobloxTrendsLauncher|^RobloxTrends\.exe$|^packages(?:\.[^.]+)?\.lock\.json$' -or
    $_.FullName -match '[\\/]wwwroot[\\/]'
})
if ($backendForbidden.Count -gt 0) {
    throw ('Backend package contains UI/source/legacy browser files: ' + (($backendForbidden | ForEach-Object {
        $_.FullName.Substring($backendPackageRoot.Length + 1)
    }) -join ', '))
}
Write-Host "Backend package boundary passed: $backendPackageRoot"
