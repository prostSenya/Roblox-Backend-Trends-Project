#requires -Version 7.0
# Local, explicitly opt-in 18/A process supervisor. Never controls unrelated processes.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)]
    [ValidateSet('start', 'stop', 'status')]
    [string]$Action,
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Local process supervisor requires Windows. Run worker roles with your process manager on Linux.' }
$repo = Split-Path $PSScriptRoot -Parent
$dotnet = Join-Path $env:USERPROFILE '.dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_ROOT = Split-Path $dotnet -Parent
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$directory = Join-Path $env:LOCALAPPDATA 'RobloxTrends'
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$manifest = Join-Path $directory 'charts-monitoring-processes.json'
$logDirectory = Join-Path $directory 'charts-monitor-logs'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$mutex = [System.Threading.Mutex]::new($false, 'Local\RobloxTrends_ChartsMonitor_18A')
$acquired = $false
try {
    try { $acquired = $mutex.WaitOne([TimeSpan]::FromSeconds(10)) }
    catch [System.Threading.AbandonedMutexException] { $acquired = $true }
    if (-not $acquired) { throw 'Another Charts monitor start/stop operation is in progress.' }

    function Load-Manifest {
        if (-not (Test-Path -LiteralPath $manifest)) { return @() }
        return @((Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).Processes)
    }
    function Is-Ours($entry) {
        if ($null -eq $entry -or $entry.Pid -le 0) { return $false }
        $proc = Get-CimInstance Win32_Process -Filter "ProcessId = $($entry.Pid)" -ErrorAction SilentlyContinue
        if ($null -eq $proc) { return $false }
        $cmd = [string]$proc.CommandLine
        # Check the full absolute DLL path, not only a PID or executable name.
        return $cmd.Contains([string]$entry.Assembly, [StringComparison]::OrdinalIgnoreCase) -and
            $cmd.Contains([string]$entry.ExpectedArgument, [StringComparison]::OrdinalIgnoreCase)
    }
    function Save-Manifest($entries) {
        $temporary = "$manifest.tmp"
        [pscustomobject]@{ Version = 1; Processes = @($entries) } |
            ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $temporary -Encoding utf8
        Move-Item -LiteralPath $temporary -Destination $manifest -Force
    }
    function Get-ApiStatus {
        try {
            return Invoke-RestMethod -Uri 'http://127.0.0.1:5167/api/v1/monitoring/charts/status' -TimeoutSec 4
        } catch { return [pscustomobject]@{ error = $_.Exception.Message } }
    }
    if ($Action -eq 'status') {
        $entries = Load-Manifest
        [pscustomobject]@{
            Processes = @($entries | ForEach-Object { [pscustomobject]@{ Role = $_.Role; Pid = $_.Pid; Running = (Is-Ours $_) } })
            Monitoring = Get-ApiStatus
        } | ConvertTo-Json -Depth 7
        return
    }
    if ($Action -eq 'stop') {
        $entries = Load-Manifest
        foreach ($entry in @($entries | Sort-Object { if ($_.Role -eq 'api') { 1 } else { 0 } })) {
            if (Is-Ours $entry) { Stop-Process -Id $entry.Pid -Force -ErrorAction Stop }
        }
        if (Test-Path -LiteralPath $manifest) { Remove-Item -LiteralPath $manifest -Force }
        Write-Host 'Roblox Charts monitor processes stopped. Persisted jobs will recover through leases on restart.'
        return
    }

    $entries = @(Load-Manifest)
    if ($entries.Count -gt 0 -and @($entries | Where-Object { -not (Is-Ours $_) }).Count -eq 0) {
        Write-Host 'Charts monitor is already running; no duplicate processes started.'
        return
    }
    if (@($entries | Where-Object { Is-Ours $_ }).Count -gt 0) {
        throw 'Partial Charts monitor process set exists. Run -Action stop before starting again.'
    }
    # Refuse an occupied loopback port even when no manifest exists. An orphaned
    # service or unrelated application must never be mistaken for our API.
    $listener = [System.Net.Sockets.TcpClient]::new()
    try {
        $connection = $listener.ConnectAsync('127.0.0.1', 5167)
        try { $connected = $connection.Wait(400) }
        catch [System.AggregateException] { $connected = $false }
        if ($connected -and $listener.Connected) {
            throw 'Port 5167 is already occupied. Stop the existing listener manually before starting Charts monitor.'
        }
    } finally { $listener.Dispose() }
    $stateFile = Join-Path $directory 'dev-state.json'
    if ([string]::IsNullOrWhiteSpace($env:ConnectionStrings__Trends) -and (Test-Path -LiteralPath $stateFile)) {
        $env:ConnectionStrings__Trends = (Get-Content -Raw -LiteralPath $stateFile | ConvertFrom-Json).ConnectionString
    }
    if ([string]::IsNullOrWhiteSpace($env:ConnectionStrings__Trends)) {
        throw 'Configure ConnectionStrings__Trends or dev-state.json before starting.'
    }
    $apiAssembly = Join-Path $repo 'RobloxTrendsWebApi/bin/Debug/net10.0/RobloxTrendsWebApi.dll'
    $workerAssembly = Join-Path $repo 'src/Roblox.Trends.Worker/bin/Debug/net10.0/Roblox.Trends.Worker.dll'
    if (-not $NoBuild) {
        & $dotnet build (Join-Path $repo 'RobloxTrendsWebApi.sln') --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Solution build failed. No process was started.' }
    }
    if (-not (Test-Path -LiteralPath $apiAssembly) -or -not (Test-Path -LiteralPath $workerAssembly)) {
        throw 'Missing compiled API/Worker. Build first or omit -NoBuild.'
    }
    # This mode never binds to all network interfaces.
    $env:RobloxTrends__LocalDesktop = 'true'
    $env:ASPNETCORE_URLS = 'http://127.0.0.1:5167'
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    try {
        $roles = @(
            @{ Role = 'api'; Assembly = $apiAssembly; Arguments = @(); Expected = 'RobloxTrendsWebApi.dll' },
            @{ Role = 'collection'; Assembly = $workerAssembly; Arguments = @('--Worker:Role', 'collection', '--Worker:SourceId', 'roblox'); Expected = '--Worker:Role collection' },
            @{ Role = 'scheduler'; Assembly = $workerAssembly; Arguments = @('--Worker:Role', 'scheduler', '--Worker:SourceId', 'roblox'); Expected = '--Worker:Role scheduler' },
            @{ Role = 'cleanup'; Assembly = $workerAssembly; Arguments = @('--Worker:Role', 'cleanup', '--Worker:SourceId', 'roblox'); Expected = '--Worker:Role cleanup' }
        )
        $entries = @()
        foreach ($role in $roles) {
            $arguments = @("`"$($role.Assembly)`"") + @($role.Arguments)
            $process = Start-Process -FilePath $dotnet -ArgumentList $arguments -WorkingDirectory $repo -PassThru -WindowStyle Hidden `
                -RedirectStandardOutput (Join-Path $logDirectory "$($role.Role).out.log") `
                -RedirectStandardError (Join-Path $logDirectory "$($role.Role).err.log")
            $entries += [pscustomobject]@{ Role = $role.Role; Pid = $process.Id;
                Assembly = $role.Assembly; ExpectedArgument = $role.Expected }
            Save-Manifest $entries
        }
        # Readiness validates PostgreSQL connectivity and pending schema migrations.
        $ready = $false
        for ($attempt = 0; $attempt -lt 20; $attempt++) {
            try {
                $health = Invoke-RestMethod -Uri 'http://127.0.0.1:5167/health/ready' -TimeoutSec 2
                if ($health.status -eq 'ready') { $ready = $true; break }
            } catch { Start-Sleep -Milliseconds 500 }
        }
        if (-not $ready) { throw 'API did not become ready; check migrations and charts-monitor-logs.' }
        Write-Host 'Charts monitor running on http://127.0.0.1:5167 (API, collection, scheduler, cleanup).'
    } catch {
        foreach ($entry in $entries) { if (Is-Ours $entry) { Stop-Process -Id $entry.Pid -Force -ErrorAction SilentlyContinue } }
        if (Test-Path -LiteralPath $manifest) { Remove-Item -LiteralPath $manifest -Force }
        throw
    }
} finally {
    if ($acquired) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
