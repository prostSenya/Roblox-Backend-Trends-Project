# Run locally after starting the updated API and collection worker with PostgreSQL configured.
#requires -Version 7.0
param(
    [string]$BaseUrl = 'http://127.0.0.1:5167',
    [int]$TimeoutSeconds = 300
)
$ErrorActionPreference = 'Stop'
$base = $BaseUrl.TrimEnd('/')
$catalog = Invoke-RestMethod -Uri "$base/api/v1/roblox/discovery/catalog"
if ($catalog.genres.Count -ne 17 -or $catalog.sorts.Count -ne 16) {
    throw 'Unexpected pinned genre catalog size.'
}
$created = Invoke-RestMethod -Uri "$base/api/v1/roblox/discovery/jobs/genres" -Method Post
Write-Host "Genre discovery job $($created.jobId)"
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 3
    $job = Invoke-RestMethod -Uri "$base/api/v1/roblox/discovery/jobs/$($created.jobId)"
    if ($job.status -in @('completed', 'failed', 'dead')) { break }
}
if ($job.status -ne 'completed') { throw "Genre job did not complete: $($job.status), $($job.errorCode)" }
$run = Invoke-RestMethod -Uri "$base/api/v1/roblox/discovery/runs/$($created.jobId)"
if ($run.planVersion -ne 2 -or $run.charts.Count -ne 16) {
    throw 'Persisted run does not contain the complete 16-sort plan.'
}
$games = Invoke-RestMethod -Uri "$base/api/v1/roblox/discovery/runs/$($created.jobId)/games?page=1&pageSize=25"
Write-Host "Run status: $($run.status); Unique universes: $($run.universeIds.Count); catalog audit: $($run.catalogAudit.status)"
$run.charts | ForEach-Object {
    Write-Host "  $($_.sortId): $($_.status), $($_.games.Count) games, reason=$($_.reasonCode)"
}
Write-Host "Paged read: $($games.totalCount) distinct games, first page: $($games.items.Count)."
Write-Host 'This smoke checks persistence/coverage, not permanent content availability or absence.'
