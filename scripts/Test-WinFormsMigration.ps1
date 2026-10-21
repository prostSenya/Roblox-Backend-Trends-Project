#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$EvidenceDirectory,
    [switch]$RequireApiOnly,
    [string]$DotnetPath = 'C:/Program Files/dotnet/dotnet.exe',
    [string]$PsqlPath = 'C:/Program Files/PostgreSQL/18/bin/psql.exe',
    [string]$ApiDirectory = (Join-Path $PSScriptRoot '../artifacts/migration-api-runtime'),
    [string]$WorkerDirectory = (Join-Path $PSScriptRoot '../artifacts/migration-worker-runtime'),
    [string]$NativeTestsDll = (Join-Path $PSScriptRoot '../../Roblox-Trends-WinForms/tests/Roblox.Trends.Desktop.ContractTests/bin/Release/net10.0-windows/Roblox.Trends.Desktop.ContractTests.dll')
)

$ErrorActionPreference = 'Stop'
$migrationRepo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$migrationEvidence = [IO.Path]::GetFullPath($EvidenceDirectory)
$migrationApi = [IO.Path]::GetFullPath($ApiDirectory)
$migrationWorker = [IO.Path]::GetFullPath($WorkerDirectory)
$migrationNative = [IO.Path]::GetFullPath($NativeTestsDll)
$migrationApiEntry = Join-Path $migrationApi 'RobloxTrendsWebApi.exe'
$migrationWorkerEntry = Join-Path $migrationWorker 'Roblox.Trends.Worker.exe'
$migrationApiArguments = @()
$migrationWorkerArguments = @('--Worker:Role', 'analysis')
$migrationApiExecutable = $migrationApiEntry
$migrationWorkerExecutable = $migrationWorkerEntry
if (-not (Test-Path -LiteralPath $migrationApiEntry -PathType Leaf)) {
    $migrationApiEntry = Join-Path $migrationApi 'RobloxTrendsWebApi.dll'
    $migrationApiExecutable = $DotnetPath
    $migrationApiArguments = @($migrationApiEntry)
}
if (-not (Test-Path -LiteralPath $migrationWorkerEntry -PathType Leaf)) {
    $migrationWorkerEntry = Join-Path $migrationWorker 'Roblox.Trends.Worker.dll'
    $migrationWorkerExecutable = $DotnetPath
    $migrationWorkerArguments = @($migrationWorkerEntry) + $migrationWorkerArguments
}
$migrationFixtureDll = Join-Path $migrationRepo 'tools/Roblox.Trends.MigrationFixture/bin/Release/net10.0/Roblox.Trends.MigrationFixture.dll'
$migrationBase = 'http://127.0.0.1:5167'
# This is intentionally not configurable: never read dev-state or a user profile.
$migrationConnection = 'Host=127.0.0.1;Port=55879;Database=migration_smoke;Username=migration;Pooling=false;Timeout=5'
$migrationOwned = [Collections.Generic.List[Diagnostics.Process]]::new()
$migrationProcessIds = [ordered]@{}
$migrationEnvironment = @{
    ConnectionStrings__Trends = $migrationConnection
    ConnectionStrings__Redis = ''
    ROBLOX_TRENDS_MIGRATION_CONNECTION = $migrationConnection
    RobloxTrends__LocalDesktop = 'true'
    RemoteAccess__AuthEnabled = 'false'
    ASPNETCORE_ENVIRONMENT = 'Production'
    Worker__EnableCatalogMonitoring = 'false'
    Worker__Alerts__Enabled = 'false'
    Worker__DashboardHistory__Enabled = 'false'
    Worker__ResearchSchedule__Search__Enabled = 'false'
    Worker__ResearchSchedule__Recommendations__Enabled = 'false'
    Worker__ResearchSchedule__Developer__Enabled = 'false'
    Worker__ResearchSchedule__Lifecycle__Enabled = 'false'
    Roblox__Discovery__EnableOneShot = 'false'
    Roblox__SharedBudget__Enabled = 'false'
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
}

function Write-MigrationJson([string]$Name, $Value) {
    $Value | ConvertTo-Json -Depth 40 | Set-Content -LiteralPath (Join-Path $migrationEvidence $Name) -Encoding UTF8
}

function Start-MigrationProcess([string]$Name, [string[]]$Arguments, [string]$WorkingDirectory, [string]$ExecutablePath = $DotnetPath) {
    $migrationQuoted = foreach ($migrationArgument in $Arguments) {
        if ($migrationArgument.Contains('"')) { throw 'Unexpected quote in a process argument.' }
        '"' + $migrationArgument + '"'
    }
    $migrationStartArguments = @{
        FilePath = $ExecutablePath; WorkingDirectory = $WorkingDirectory; WindowStyle = 'Hidden'
        PassThru = $true; Environment = $migrationEnvironment
        RedirectStandardOutput = Join-Path $migrationEvidence ($Name + '.stdout.log')
        RedirectStandardError = Join-Path $migrationEvidence ($Name + '.stderr.log')
    }
    if (@($migrationQuoted).Count -gt 0) { $migrationStartArguments.ArgumentList = @($migrationQuoted) }
    $migrationProcess = Start-Process @migrationStartArguments
    $migrationOwned.Add($migrationProcess)
    $migrationProcessIds[$Name] = $migrationProcess.Id
    Write-MigrationJson 'owned-processes.json' $migrationProcessIds
    return $migrationProcess
}

function Wait-MigrationProcess([Diagnostics.Process]$Process, [string]$Name, [int]$Seconds = 60) {
    $migrationDeadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    while (-not $Process.HasExited -and [DateTime]::UtcNow -lt $migrationDeadline) { Start-Sleep -Milliseconds 200 }
    if (-not $Process.HasExited) { throw "$Name exceeded its bounded execution time." }
    $Process.WaitForExit()
    if ($Process.ExitCode -ne 0) { throw "$Name exited with code $($Process.ExitCode). See its owned evidence logs." }
}

function Invoke-MigrationApi([string]$Route, [string]$Method = 'GET', $Payload = $null) {
    $migrationArguments = @{ Uri = $migrationBase + $Route; Method = $Method; TimeoutSec = 10 }
    if ($null -ne $Payload) {
        $migrationArguments.ContentType = 'application/json; charset=utf-8'
        $migrationArguments.Body = [Text.Encoding]::UTF8.GetBytes(($Payload | ConvertTo-Json -Depth 30 -Compress))
    }
    return Invoke-RestMethod @migrationArguments
}

function Accept-MigrationClassification([string]$Kind, [string]$Id, [string]$LabelType, [string]$Label) {
    $migrationProposal = Invoke-MigrationApi '/api/v1/classifications/proposals' 'POST' @{
        targetKind = $Kind; targetId = $Id; labelType = $LabelType; labelValue = $Label
        reason = '[MIGRATION FIXTURE] explicit synthetic local integration evidence'
    }
    if ($migrationProposal.status -eq 'suggested') {
        $migrationProposal = Invoke-MigrationApi "/api/v1/classifications/$($migrationProposal.id)/review" 'POST' @{
            decision = 'accept'; expectedStatus = 'suggested'; reviewer = 'MIGRATION FIXTURE smoke'
            note = 'Synthetic disposable fixture; not a real researcher classification.'
        }
    }
    if ($migrationProposal.status -ne 'accepted') { throw 'Fixture classification was not accepted by the real API.' }
    Write-MigrationJson ("classification-$Id-$LabelType.json") $migrationProposal
}

try {
    foreach ($migrationRequired in @($DotnetPath, $PsqlPath, $migrationFixtureDll,
        $migrationApiEntry, $migrationWorkerEntry, $migrationNative)) {
        if (-not (Test-Path -LiteralPath $migrationRequired -PathType Leaf)) { throw "Required executable/artifact is missing: $migrationRequired" }
    }
    if ((Test-Path -LiteralPath $migrationEvidence) -and @(Get-ChildItem -LiteralPath $migrationEvidence -Force).Count -ne 0) {
        throw 'Choose a new evidence directory to avoid mixing separate smoke attempts.'
    }
    [IO.Directory]::CreateDirectory($migrationEvidence) | Out-Null
    $migrationListeners = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
    if (@($migrationListeners | Where-Object Port -eq 5167).Count -ne 0) {
        throw 'Port 5167 is already occupied; no existing process will be stopped or reused.'
    }
    $migrationIdentity = & $PsqlPath -X --no-password -h 127.0.0.1 -p 55879 -U migration -d migration_smoke -At `
        -c 'SELECT current_database(), current_user, inet_server_port(), count(*) FROM "__EFMigrationsHistory" GROUP BY 1,2,3'
    if ($LASTEXITCODE -ne 0 -or [string]$migrationIdentity -notlike 'migration_smoke|migration|55879|*') {
        throw 'The owned disposable PostgreSQL identity/schema check failed.'
    }
    Write-MigrationJson 'profile.json' @{ fixture = $true; identity = [string]$migrationIdentity; api = $migrationBase
        apiEntryPoint = $migrationApiEntry; workerEntryPoint = $migrationWorkerEntry; providersCalled = $false }
    Write-Host 'Disposable PostgreSQL identity/schema confirmed.'
    $migrationSeed = Start-MigrationProcess 'seed' @($migrationFixtureDll, (Join-Path $migrationEvidence 'fixtures.json')) $migrationRepo
    Wait-MigrationProcess $migrationSeed 'Fixture seed'
    $migrationFixtures = Get-Content -LiteralPath (Join-Path $migrationEvidence 'fixtures.json') -Raw | ConvertFrom-Json
    Write-Host 'Labelled local fixtures persisted through real backend stores.'
    $migrationApiProcess = Start-MigrationProcess -Name 'api' -Arguments $migrationApiArguments -WorkingDirectory $migrationApi -ExecutablePath $migrationApiExecutable
    $migrationReadyDeadline = [DateTime]::UtcNow.AddSeconds(45)
    $migrationReady = $false
    while ([DateTime]::UtcNow -lt $migrationReadyDeadline -and -not $migrationApiProcess.HasExited) {
        try {
            $migrationHealth = Invoke-MigrationApi '/health/ready'
            if ($migrationHealth.status -eq 'ready') { $migrationReady = $true; break }
        } catch { Start-Sleep -Milliseconds 250 }
    }
    if (-not $migrationReady) { throw 'Owned API did not reach PostgreSQL/schema readiness.' }
    if ($migrationApiProcess.HasExited) { throw 'Owned API exited after readiness.' }
    Write-Host "Owned API ready: PID $($migrationApiProcess.Id)."
    if ($RequireApiOnly) {
        $migrationApiOnlyChecks = foreach ($migrationUiRoute in @('/', '/app/', '/app/index.html', '/app/main.mjs', '/app/styles.css', '/discovery-lab/')) {
            $migrationUiResponse = Invoke-WebRequest -Uri ($migrationBase + $migrationUiRoute) -SkipHttpErrorCheck -TimeoutSec 10
            $migrationUiType = [string]$migrationUiResponse.Headers['Content-Type']
            if ([int]$migrationUiResponse.StatusCode -ne 404 -or $migrationUiType -like 'text/html*') {
                throw "Published API still exposes a product route: $migrationUiRoute ($($migrationUiResponse.StatusCode), $migrationUiType)."
            }
            @{ path = $migrationUiRoute; status = [int]$migrationUiResponse.StatusCode; contentType = $migrationUiType }
        }
        $migrationLive = Invoke-MigrationApi '/health/live'
        if ($migrationLive.status -ne 'healthy') { throw 'Published API liveness is unavailable after UI cutover.' }
        Write-MigrationJson 'api-only-http.json' @{ status = 'passed'; routes = @($migrationApiOnlyChecks); live = $migrationLive; ready = $migrationHealth }
        Write-Host 'Published Kestrel API-only routes and health checks passed.'
    }
    foreach ($migrationId in $migrationFixtures.gameIds) {
        $migrationGame = Invoke-MigrationApi "/api/v1/games/$migrationId"
        if (-not $migrationGame.game.name.StartsWith('[MIGRATION FIXTURE]')) { throw 'API did not return the selected labelled disposable fixture.' }
        if ($migrationGame.metadata.rootPlaceId -ne ($migrationId + 100) -or $null -eq $migrationGame.metadata.creatorId -or
            $null -eq $migrationGame.metadata.updatedAtUtc -or $migrationGame.metadata.quality -ne 'observed' -or
            $null -ne $migrationGame.metadata.iconUrl) { throw 'Game metadata lost known fields or invented an unknown icon.' }
        Write-MigrationJson ("game-$migrationId.json") $migrationGame
    }
    $migrationContent = Invoke-MigrationApi '/api/v1/content?sourceId=youtube&pageSize=25'
    $migrationVideo = @($migrationContent.items | Where-Object id -eq $migrationFixtures.contentId)
    if ($migrationVideo.Count -ne 1 -or $migrationVideo[0].durationSeconds -ne 123 -or
        [string]::IsNullOrWhiteSpace($migrationVideo[0].description) -or $null -eq $migrationVideo[0].contentMetadataObservedAtUtc) {
        throw 'The retained synthetic video lost its independent content metadata.'
    }
    Write-MigrationJson 'external-content.json' $migrationContent
    foreach ($migrationId in $migrationFixtures.gameIds) {
        Accept-MigrationClassification 'game' ([string]$migrationId) 'mechanic' 'fixture-survival'
        Accept-MigrationClassification 'game' ([string]$migrationId) 'theme' 'fixture-space'
        Accept-MigrationClassification 'game' ([string]$migrationId) 'owner_group' ('fixture-owner-' + [string]$migrationId)
        Accept-MigrationClassification 'game' ([string]$migrationId) 'origin_group' 'fixture-roblox-origin'
        $migrationSocial = if ($migrationId -eq $migrationFixtures.gameIds[-1]) { 'solo' } else { 'competitive' }
        Accept-MigrationClassification 'game' ([string]$migrationId) 'social_format' $migrationSocial
    }
    Accept-MigrationClassification 'external_entity' ([string]$migrationFixtures.contentId) 'game_link' ([string]$migrationFixtures.gameIds[0])
    $migrationPending = Invoke-MigrationApi '/api/v1/classifications/proposals' 'POST' @{
        targetKind = 'game'; targetId = [string]$migrationFixtures.gameIds[2]; labelType = 'mechanic'
        labelValue = 'fixture-review-pending'; reason = '[MIGRATION FIXTURE] unreviewed UI example'
    }
    Write-MigrationJson 'pending-classification.json' $migrationPending
    foreach ($migrationRun in $migrationFixtures.runIds) {
        $migrationRunResult = Invoke-MigrationApi "/api/v1/roblox/discovery/runs/$migrationRun"
        if ($migrationRunResult.charts.Count -ne 2) { throw 'Persisted legacy fixture run did not pass real API validation.' }
        Write-MigrationJson ("run-$migrationRun.json") $migrationRunResult
    }
    $migrationDeveloper = Invoke-MigrationApi '/api/v1/roblox/discovery/candidates/search?source=roblox_developer&pageSize=25'
    if ($migrationDeveloper.items.universeId -notcontains $migrationFixtures.gameIds[1]) { throw 'Developer fixture origin did not reach the real bounded browse API.' }
    Write-MigrationJson 'developer-browse.json' $migrationDeveloper
    $migrationAccepted = Invoke-MigrationApi '/api/v1/analysis/jobs' 'POST' @{
        periodPreset = '7d'; sourceIds = @('roblox'); regions = @(); languages = @()
        filters = @{ universeIds = @($migrationFixtures.gameIds); mechanic = $null; theme = $null }; priority = 'normal'
    }
    Write-MigrationJson 'analysis-accepted.json' $migrationAccepted
    $migrationAnalysis = Start-MigrationProcess -Name 'analysis' -Arguments $migrationWorkerArguments -WorkingDirectory $migrationWorker -ExecutablePath $migrationWorkerExecutable
    $migrationAnalysisDeadline = [DateTime]::UtcNow.AddSeconds(60)
    do {
        if ($migrationAnalysis.HasExited) { throw 'Owned analysis worker exited before producing the snapshot.' }
        $migrationStatus = Invoke-MigrationApi "/api/v1/analysis/jobs/$($migrationAccepted.jobId)"
        if ($migrationStatus.status -in @('completed', 'failed')) { break }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $migrationAnalysisDeadline)
    Write-MigrationJson 'analysis-status.json' $migrationStatus
    if ($migrationStatus.status -ne 'completed' -or [string]::IsNullOrWhiteSpace($migrationStatus.snapshotId)) {
        throw 'Owned API -> analysis worker -> PostgreSQL job did not complete.'
    }
    Write-Host "Analysis worker produced retained snapshot $($migrationStatus.snapshotId)."
    $migrationSnapshot = Invoke-MigrationApi "/api/v1/snapshots/$($migrationStatus.snapshotId)"
    if ($migrationSnapshot.games.Count -ne 3 -or @($migrationSnapshot.games | Where-Object { $_.name -notlike '[[]MIGRATION FIXTURE[]]*' }).Count -ne 0) {
        throw 'Snapshot does not contain exactly the three labelled synthetic games.'
    }
    Write-MigrationJson 'snapshot.json' $migrationSnapshot
    if ($migrationSnapshot.algorithmVersion -ne 'v7-product-pilot') { throw 'The owned analysis worker did not produce the accepted v7 policy.' }
    $migrationCapabilities = Invoke-MigrationApi '/api/v1/capabilities'
    if ($migrationCapabilities.contractsVersion -ne '1.1.0' -or $migrationCapabilities.authenticationRequired -ne $false) {
        throw 'The owned LocalDesktop capabilities/version scope is incorrect.'
    }
    Write-MigrationJson 'capabilities.json' $migrationCapabilities
    $migrationReports = Invoke-MigrationApi '/api/v1/reports?pageSize=1'
    if ($migrationReports.items.snapshotId -notcontains $migrationStatus.snapshotId) { throw 'The new report is missing from the real report list.' }
    Write-MigrationJson 'reports-page.json' $migrationReports
    $migrationRanking = Invoke-MigrationApi "/api/v1/snapshots/$($migrationStatus.snapshotId)/rankings/games?pageSize=2"
    if ($migrationRanking.context.snapshotId -ne $migrationStatus.snapshotId -or $migrationRanking.context.cohortGames -ne 3 -or
        $migrationRanking.context.experimental -ne $true -or $migrationRanking.games.items.Count -ne 2) {
        throw 'Snapshot rankings lost immutable identity, bounds or experimental context.'
    }
    Write-MigrationJson 'rankings-games-page.json' $migrationRanking
    $migrationLabels = Invoke-MigrationApi "/api/v1/snapshots/$($migrationStatus.snapshotId)/rankings/labels?labelType=mechanic"
    Write-MigrationJson 'rankings-mechanics.json' $migrationLabels
    $migrationHistory = Invoke-MigrationApi '/api/v1/dashboard/history?historyDays=7'
    if ($migrationHistory.historyDays -ne 7 -or $migrationHistory.days.Count -ne 7) { throw 'Daily KPI history lost its bounded UTC days.' }
    Write-MigrationJson 'dashboard-history.json' $migrationHistory
    foreach ($migrationFormat in @('json', 'csv')) {
        $migrationFile = Join-Path $migrationEvidence ("download.$migrationFormat")
        $migrationDownload = Invoke-WebRequest -Uri "$migrationBase/api/v1/reports/$($migrationStatus.snapshotId)/download?format=$migrationFormat" `
            -OutFile $migrationFile -PassThru -TimeoutSec 10
        $migrationMime = if ($migrationFormat -eq 'json') { 'application/json' } else { 'text/csv' }
        if ([string]$migrationDownload.Headers['Content-Type'] -notlike "$migrationMime*" -or
            [string]$migrationDownload.Headers['Content-Disposition'] -notlike '*attachment*') { throw 'Server download MIME/attachment contract was lost.' }
        if ($migrationFormat -eq 'json') {
            $migrationDownloadedSnapshot = Get-Content -LiteralPath $migrationFile -Raw | ConvertFrom-Json
            if ($migrationDownloadedSnapshot.snapshotId -ne $migrationStatus.snapshotId) { throw 'Downloaded snapshot identity changed.' }
        } elseif ((Get-Content -LiteralPath $migrationFile -Raw) -notlike 'snapshotId,algorithmVersion,*') { throw 'Server CSV header is missing.' }
    }
    $migrationUnfinishedProviders = & $PsqlPath -X --no-password -h 127.0.0.1 -p 55879 -U migration -d migration_smoke -At `
        -c "SELECT count(*) FROM jobs WHERE status IN ('queued','running') AND job_type <> 'analysis'"
    if ($LASTEXITCODE -ne 0 -or [int]$migrationUnfinishedProviders -ne 0) { throw 'Unexpected unfinished non-analysis work exists in the disposable profile.' }
    Write-MigrationJson 'server-checks.json' @{
        status = 'passed'; fixture = $true; snapshotId = $migrationStatus.snapshotId
        gameIds = $migrationFixtures.gameIds; runIds = $migrationFixtures.runIds
        classifications = 'proposed and accepted through REST'; downloads = @('json', 'csv')
        workerRoles = @('analysis'); providersCalled = $false
    }
    Write-Host 'Server fixture, classifications, discovery, analysis and JSON/CSV checks passed.'
    $migrationNativeProcess = Start-MigrationProcess 'native' @($migrationNative, '--native-api', $migrationBase,
        (Join-Path $migrationEvidence 'native'), [string]$migrationStatus.snapshotId) (Split-Path $migrationNative -Parent)
    Write-Host "Native WinForms smoke started: owned PID $($migrationNativeProcess.Id)."
    Wait-MigrationProcess $migrationNativeProcess 'Native WinForms smoke' 120
    $migrationUnfinishedProviders = & $PsqlPath -X --no-password -h 127.0.0.1 -p 55879 -U migration -d migration_smoke -At `
        -c "SELECT count(*) FROM jobs WHERE status IN ('queued','running') AND job_type <> 'analysis'"
    if ($LASTEXITCODE -ne 0 -or [int]$migrationUnfinishedProviders -ne 0) { throw 'Native smoke created unexpected unfinished provider/export work.' }
    Write-MigrationJson 'result.json' @{
        status = 'passed'; fixture = $true; snapshotId = $migrationStatus.snapshotId; gameIds = $migrationFixtures.gameIds
        runIds = $migrationFixtures.runIds; native = 'owned local WinForms controls against real disposable API/worker/PostgreSQL'
        workerRoles = @('analysis'); providersCalled = $false
    }
    Write-Host "PASS disposable API -> analysis worker -> PostgreSQL -> download -> native WinForms. Evidence: $migrationEvidence"
} catch {
    if (Test-Path -LiteralPath $migrationEvidence) { $_.Exception.Message | Set-Content -LiteralPath (Join-Path $migrationEvidence 'failure.txt') -Encoding UTF8 }
    throw
} finally {
    foreach ($migrationProcess in $migrationOwned) {
        if (-not $migrationProcess.HasExited) {
            Stop-Process -InputObject $migrationProcess -Force
            $migrationProcess.WaitForExit(5000) | Out-Null
        }
        $migrationProcess.Dispose()
    }
    # The root agent owns PostgreSQL and disposable database cleanup.
}
