#requires -Version 5.1
# Task 58: explicitly invoked, anonymous, bounded Roblox source-contract evidence probe.
# NOT a discovery worker, not a license to crawl, not coordinated with the app's HTTP budget.
# Review Roblox terms before running. Stop the normal workers while probing.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Query,
    [Parameter(Mandatory = $true)][long]$UniverseId,
    [string]$OutputDirectory = './TestResults/task58-live-gate',
    [switch]$FollowOnePage,
    [switch]$SaveRawResponses
)

$ErrorActionPreference = 'Stop'
# System.Net.Http is not always preloaded by Windows PowerShell 5.1.
Add-Type -AssemblyName System.Net.Http
# Windows PowerShell 5.1 uses .NET Framework and may not negotiate TLS 1.2 by default.
if ($PSVersionTable.PSVersion.Major -eq 5) {
    [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12
}
if ($Query.Trim().Length -lt 2 -or $Query.Length -gt 80 -or $UniverseId -le 0) {
    throw 'Query must be 2..80 characters and UniverseId must be positive.'
}

# 1 MiB of decoded response bytes, per request. The stream is checked while reading.
$maximumBytes = 1048576
$maximumSamples = 20
$sessionId = [guid]::NewGuid().ToString('D')
$searchUrl = 'https://apis.roblox.com/search-api/omni-search?searchQuery=' +
    [uri]::EscapeDataString($Query.Trim()) + '&sessionId=' + $sessionId + '&pageType=all'
$recommendationUrl = 'https://games.roblox.com/v1/games/recommendations/game/' +
    $UniverseId.ToString([globalization.cultureinfo]::InvariantCulture)
$targetDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
[System.IO.Directory]::CreateDirectory($targetDirectory) | Out-Null

$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$handler.UseCookies = $false
$handler.UseDefaultCredentials = $false
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(20)
$client.DefaultRequestHeaders.Accept.ParseAdd('application/json')

function Get-LimitedResponseText {
    param([System.Net.Http.HttpContent]$Content, [System.Threading.CancellationToken]$Token)
    $stream = $Content.ReadAsStreamAsync().GetAwaiter().GetResult()
    try {
        $memory = [System.IO.MemoryStream]::new()
        try {
            $buffer = New-Object byte[] 8192
            while ($true) {
                $read = $stream.ReadAsync($buffer, 0, $buffer.Length, $Token).GetAwaiter().GetResult()
                if ($read -eq 0) { break }
                if ($memory.Length + $read -gt $maximumBytes) {
                    throw [System.InvalidOperationException]::new('response_too_large')
                }
                $memory.Write($buffer, 0, $read)
            }
            $utf8 = [System.Text.UTF8Encoding]::new($false, $true)
            return $utf8.GetString($memory.ToArray())
        } finally { $memory.Dispose() }
    } finally { $stream.Dispose() }
}

# Windows PowerShell 5.1 ConvertFrom-Json returns PSCustomObject, unlike -AsHashtable
# available in newer PowerShell. Recursively normalize only the bounded 1 MiB JSON.
function ConvertTo-HashtableTree {
    param([AllowNull()][object]$Value, [int]$CurrentDepth = 0)
    if ($CurrentDepth -gt 32) {
        throw [System.InvalidOperationException]::new('json_depth_exceeded')
    }
    if ($null -eq $Value) { return $null }
    if ($Value -is [pscustomobject]) {
        $dictionary = @{}
        foreach ($property in $Value.PSObject.Properties) {
            $dictionary[$property.Name] = ConvertTo-HashtableTree -Value $property.Value -CurrentDepth ($CurrentDepth + 1)
        }
        return ,$dictionary
    }
    if ($Value -is [array]) {
        $items = [System.Collections.Generic.List[object]]::new()
        foreach ($item in $Value) {
            $items.Add((ConvertTo-HashtableTree -Value $item -CurrentDepth ($CurrentDepth + 1)))
        }
        return ,($items.ToArray())
    }
    return $Value
}

function Get-OptionalCursor {
    param([System.Collections.IDictionary]$Root, [string]$Key)
    if (-not $Root.Contains($Key) -or $null -eq $Root[$Key] -or $Root[$Key] -eq '') {
        return $null
    }
    if ($Root[$Key] -isnot [string] -or $Root[$Key].Length -gt 512) {
        throw [System.InvalidOperationException]::new('invalid_continuation_token')
    }
    return [string]$Root[$Key]
}

function Get-PageEvidence {
    param([string]$Source, [System.Collections.IDictionary]$Root)
    $expectedKey = if ($Source -eq 'search') { 'searchResults' } else { 'games' }
    $cursorKey = if ($Source -eq 'search') { 'nextPageToken' } else { 'nextPaginationKey' }
    if (-not $Root.Contains($expectedKey) -or $Root[$expectedKey] -isnot [array]) {
        throw [System.InvalidOperationException]::new('unexpected_root_schema')
    }

    $sampleIds = [System.Collections.Generic.List[long]]::new()
    $sampleItemKeys = [System.Collections.Generic.List[string]]::new()
    $gameCount = 0
    $missingUniverseId = 0
    $placeIdOnly = 0
    $groups = [System.Collections.Generic.List[string]]::new()
    $entries = [System.Collections.Generic.List[object]]::new()
    if ($Source -eq 'search') {
        foreach ($group in $Root['searchResults']) {
            if ($group -isnot [System.Collections.IDictionary]) {
                throw [System.InvalidOperationException]::new('invalid_search_group')
            }
            $groupType = [string]$group['contentGroupType']
            if ($groups.Count -lt $maximumSamples) { $groups.Add($groupType) }
            if ($groupType -notin @('Game', 'Games')) { continue }
            if ($group['contents'] -isnot [array]) {
                throw [System.InvalidOperationException]::new('invalid_game_contents')
            }
            foreach ($item in $group['contents']) { $entries.Add($item) }
        }
    } else {
        foreach ($item in $Root['games']) { $entries.Add($item) }
    }

    foreach ($item in $entries) {
        if ($item -isnot [System.Collections.IDictionary]) {
            throw [System.InvalidOperationException]::new('invalid_game_entry')
        }
        $gameCount++
        if ($sampleItemKeys.Count -lt 3) {
            $sampleItemKeys.Add((@($item.Keys | Select-Object -First 25) -join ','))
        }
        $id = 0L
        if ($item.Contains('universeId') -and
            [long]::TryParse([string]$item['universeId'], [ref]$id) -and $id -gt 0) {
            if ($sampleIds.Count -lt $maximumSamples) { $sampleIds.Add($id) }
        } else {
            $missingUniverseId++
            if ($item.Contains('placeId') -or $item.Contains('rootPlaceId')) { $placeIdOnly++ }
        }
    }
    $cursor = Get-OptionalCursor -Root $Root -Key $cursorKey
    return [pscustomobject]@{
        Evidence = [ordered]@{
            RootKeys = @($Root.Keys | Select-Object -First 40)
            SearchGroupTypes = @($groups.ToArray())
            ExampleGameFieldNames = @($sampleItemKeys.ToArray())
            GameEntries = $gameCount
            ExplicitUniverseIds = $gameCount - $missingUniverseId
            EntriesWithoutUniverseId = $missingUniverseId
            PlaceIdPresentWithoutUniverseId = $placeIdOnly
            SampleUniverseIds = @($sampleIds.ToArray())
            NextPagePresent = ($null -ne $cursor)
        }
        NextToken = $cursor
    }
}

function Invoke-BoundedPage {
    param([string]$Source, [string]$Url, [int]$Page)
    $summary = [ordered]@{
        Source = $Source
        Page = $Page
        RequestedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        StatusCode = $null
        ByteCount = $null
        RetryAfter = $null
        RateLimitHeaders = @{}
        Contract = 'not_checked'
        Evidence = $null
        Error = $null
    }
    $response = $null
    $tokenSource = [System.Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(20))
    try {
        $response = $client.GetAsync($Url,
            [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead,
            $tokenSource.Token).GetAwaiter().GetResult()
        $summary.StatusCode = [int]$response.StatusCode
        if ($response.Headers.RetryAfter) {
            $summary.RetryAfter = [string]$response.Headers.RetryAfter
        }
        foreach ($key in @('x-ratelimit-limit', 'x-ratelimit-remaining', 'x-ratelimit-reset')) {
            if ($response.Headers.Contains($key)) {
                $summary.RateLimitHeaders[$key] = (@($response.Headers.GetValues($key)) -join ',')
            }
        }
        if (-not $response.IsSuccessStatusCode) {
            $summary.Error = 'http_' + $summary.StatusCode
            return [pscustomobject]@{ Summary = $summary; NextToken = $null }
        }
        $text = Get-LimitedResponseText -Content $response.Content -Token $tokenSource.Token
        $summary.ByteCount = [Text.Encoding]::UTF8.GetByteCount($text)
        if ($SaveRawResponses) {
            # Keep even unexpected JSON schemas for local contract inspection.
            $rawPath = Join-Path $targetDirectory ("$Source-page$Page.raw.json")
            [System.IO.File]::WriteAllText($rawPath, $text, [System.Text.UTF8Encoding]::new($false))
        }
        if ($PSVersionTable.PSVersion.Major -eq 5) {
            $root = ConvertTo-HashtableTree -Value (ConvertFrom-Json -InputObject $text)
        } else {
            $root = ConvertFrom-Json -InputObject $text -AsHashtable -Depth 32
        }
        if ($root -isnot [System.Collections.IDictionary]) {
            throw [System.InvalidOperationException]::new('root_not_object')
        }
        $pageEvidence = Get-PageEvidence -Source $Source -Root $root
        $summary.Contract = 'candidate_shape_only'
        $summary.Evidence = $pageEvidence.Evidence
        return [pscustomobject]@{ Summary = $summary; NextToken = $pageEvidence.NextToken }
    } catch {
        # Do not persist raw exceptions (they can embed URLs/session IDs).
        $summary.Error = if ($_.Exception -is [System.InvalidOperationException]) {
            $_.Exception.Message
        } elseif ($_.Exception -is [System.OperationCanceledException]) {
            'request_timeout'
        } else {
            'request_or_json_error_' + $_.Exception.GetType().Name
        }
        return [pscustomobject]@{ Summary = $summary; NextToken = $null }
    } finally {
        if ($null -ne $response) { $response.Dispose() }
        $tokenSource.Dispose()
    }
}

try {
    if ($SaveRawResponses) {
        Write-Warning 'Raw provider JSON may contain opaque cursors or context. Keep fixtures private and review before sharing.'
    }
    $results = [System.Collections.Generic.List[object]]::new()
    $targets = @(
        [pscustomobject]@{ Source = 'search'; Url = $searchUrl },
        [pscustomobject]@{ Source = 'recommendations'; Url = $recommendationUrl }
    )
    $stop = $false
    foreach ($target in $targets) {
        if ($stop) { break }
        $first = Invoke-BoundedPage -Source $target.Source -Url $target.Url -Page 1
        $results.Add($first.Summary)
        if ($first.Summary.StatusCode -eq 429 -or $first.Summary.RetryAfter) {
            $stop = $true
            continue
        }
        if ($FollowOnePage -and $first.NextToken) {
            $parameter = if ($target.Source -eq 'search') { 'pageToken' } else { 'paginationKey' }
            $separator = if ($target.Url.Contains('?')) { '&' } else { '?' }
            $nextUrl = $target.Url + $separator + $parameter + '=' +
                [uri]::EscapeDataString($first.NextToken)
            $second = Invoke-BoundedPage -Source $target.Source -Url $nextUrl -Page 2
            if ($null -ne $second.Summary.Evidence) {
                $second.Summary.Evidence['RepeatedNextPageToken'] =
                    ($null -ne $second.NextToken -and $second.NextToken -ceq $first.NextToken)
                $second.Summary.Evidence['SampleUniverseIdOverlapWithPageOne'] =
                    @($second.Summary.Evidence.SampleUniverseIds | Where-Object {
                        $_ -in $first.Summary.Evidence.SampleUniverseIds
                    }).Count
            }
            $results.Add($second.Summary)
            if ($second.Summary.StatusCode -eq 429 -or $second.Summary.RetryAfter) {
                $stop = $true
            }
        }
    }
    $report = [ordered]@{
        Task = 58
        ContractEvidence = 'unverified_until_reviewed'
        GeneratedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        AnonymousRequests = $true
        DatabaseWrites = $false
        BackgroundWorker = $false
        SearchQuery = $Query.Trim()
        RecommendationSeedUniverseId = $UniverseId
        PageTwoRequested = [bool]$FollowOnePage
        Results = @($results.ToArray())
    }
    $reportPath = Join-Path $targetDirectory 'summary.json'
    $report | ConvertTo-Json -Depth 12 | Set-Content -Path $reportPath -Encoding utf8
    $results | ForEach-Object { [pscustomobject]$_ } |
        Select-Object Source, Page, StatusCode, Contract, Error | Format-Table -AutoSize
    Write-Host "Summary: $reportPath"
    Write-Host 'A candidate JSON shape is NOT approval for automated collection or proof of a stable contract.'
} finally {
    $client.Dispose()
}
