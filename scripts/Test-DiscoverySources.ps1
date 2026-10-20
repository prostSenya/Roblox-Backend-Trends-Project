# TASK 26: strictly bounded, anonymous API contract probe (requires PowerShell 7).
# Review Roblox terms BEFORE running. This script does not authorize bulk collection.
#requires -Version 7.0
param(
    [long]$SeedUniverseId = 994732206,
    [string]$SearchQuery = 'obby',
    [switch]$FollowOnePage,
    [string]$OutputPath = './TestResults/task26-source-probe.json'
)
$ErrorActionPreference = 'Stop'
if ($SeedUniverseId -le 0 -or [string]::IsNullOrWhiteSpace($SearchQuery) -or $SearchQuery.Length -gt 64) {
    throw 'Invalid bounded probe configuration.'
}
$session = [guid]::NewGuid().ToString('D')
$baseSearch = 'https://apis.roblox.com/search-api/omni-search?searchQuery=' + [uri]::EscapeDataString($SearchQuery) + '&sessionId=' + $session
$baseRecommended = "https://games.roblox.com/v1/games/recommendations/game/$SeedUniverseId"
$client = [System.Net.Http.HttpClient]::new()
$client.Timeout = [timespan]::FromSeconds(20)
$client.DefaultRequestHeaders.TryAddWithoutValidation('Accept', 'application/json') | Out-Null
$results = @()
function Invoke-BoundedProbe([string]$Source, [string]$Url, [int]$Page) {
    $requestedAt = [DateTimeOffset]::UtcNow
    $httpStatus = $null
    $response = $null
    try {
        $response = $client.GetAsync($Url).GetAwaiter().GetResult()
        $httpStatus = [int]$response.StatusCode
        $bytes = $response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
        if ($bytes.Length -gt 1048576) { throw 'Response body exceeds the 1 MiB evidence bound.' }
        $json = [System.Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json -AsHashtable
        $rootKeys = @($json.Keys | Select-Object -First 40)
        $sampleUniverseIds = @([regex]::Matches([System.Text.Encoding]::UTF8.GetString($bytes), '"universeId"\s*:\s*(\d+)',
            [System.Text.RegularExpressions.RegexOptions]::IgnoreCase) |
            Select-Object -First 30 | ForEach-Object { [long]$_.Groups[1].Value })
        $nextToken = if ($Source -eq 'search') { $json['nextPageToken'] } else { $json['nextPaginationKey'] }
        if ($nextToken -isnot [string] -or $nextToken.Length -gt 512) { $nextToken = $null }
        $headers = @{}
        foreach ($h in @('Retry-After','x-ratelimit-limit','x-ratelimit-remaining','x-ratelimit-reset')) {
            if ($response.Headers.Contains($h)) { $headers[$h] = ($response.Headers.GetValues($h) -join ',') }
        }
        return @{ source=$Source; page=$Page; atUtc=$requestedAt.ToString('o'); status=$httpStatus;
            rootKeys=$rootKeys; sampleUniverseIds=$sampleUniverseIds;
            nextTokenPresent=($null -ne $nextToken); nextToken=$nextToken;
            bytes=$bytes.Length; headers=$headers; error=$null }
    } catch {
        return @{ source=$Source; page=$Page; atUtc=$requestedAt.ToString('o'); status=$httpStatus;
            rootKeys=@(); sampleUniverseIds=@(); nextTokenPresent=$false; nextToken=$null; headers=@{}; error=$_.Exception.Message }
    } finally {
        if ($null -ne $response) { $response.Dispose() }
    }
}
try {
    $search = Invoke-BoundedProbe 'search' $baseSearch 1
    $results += $search
    $recommended = Invoke-BoundedProbe 'recommended' $baseRecommended 1
    $results += $recommended
    if ($FollowOnePage) {
        if ($search.nextTokenPresent) { $results += Invoke-BoundedProbe 'search' ($baseSearch + '&pageToken=' + [uri]::EscapeDataString($search.nextToken)) 2 }
        if ($recommended.nextTokenPresent) { $results += Invoke-BoundedProbe 'recommended' ($baseRecommended + '?paginationKey=' + [uri]::EscapeDataString($recommended.nextToken)) 2 }
    }
    # Cursors may encode routing/personalization state: store their presence, never the values.
    foreach ($result in $results) { $null = $result.Remove('nextToken') }
    $target = [System.IO.Path]::GetFullPath($OutputPath)
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($target)) | Out-Null
    @{ testedAtUtc=[DateTimeOffset]::UtcNow.ToString('o'); anonymous=$true; query=$SearchQuery;
        seedUniverseId=$SeedUniverseId; results=$results } | ConvertTo-Json -Depth 8 | Set-Content -Path $target -Encoding utf8
    $results | Select-Object source,page,status,nextTokenPresent,error | Format-Table -AutoSize
    Write-Host "Wrote bounded evidence summary to $target"
} finally { $client.Dispose() }
