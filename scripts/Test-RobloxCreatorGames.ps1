#requires -Version 5.1
# Read-only Task 58 creator-games contract probe; Windows PowerShell 5.1 supported.
# Explicit opt-in, maximum two creator GETs; -VerifyMetadata adds at most two metadata GETs.
# No credentials, retries, redirects, cookies, database writes, or background work.
[CmdletBinding()]
param(
    [long]$UserId = 0,
    [long]$GroupId = 0,
    [ValidateRange(1, 10)][int]$Limit = 10,
    [string]$OutputDirectory = './TestResults/task58-creators',
    [switch]$SaveRawResponses,
    [switch]$VerifyMetadata
)

$ErrorActionPreference = 'Stop'
if ($UserId -lt 0 -or $GroupId -lt 0 -or ($UserId -eq 0 -and $GroupId -eq 0)) {
    throw 'Supply a positive UserId and/or GroupId (different creator namespaces).'
}
Add-Type -AssemblyName System.Net.Http
if ($PSVersionTable.PSVersion.Major -eq 5) {
    [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12
}
$maxBytes = 1048576
$target = [System.IO.Path]::GetFullPath($OutputDirectory)
[System.IO.Directory]::CreateDirectory($target) | Out-Null

$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$handler.UseCookies = $false
$handler.UseDefaultCredentials = $false
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(20)
$client.DefaultRequestHeaders.Accept.ParseAdd('application/json')

function Read-BoundedUtf8 {
    param([System.Net.Http.HttpContent]$Content, [System.Threading.CancellationToken]$Token)
    $stream = $Content.ReadAsStreamAsync().GetAwaiter().GetResult()
    try {
        $output = [System.IO.MemoryStream]::new()
        try {
            $bytes = New-Object byte[] 8192
            while ($true) {
                $read = $stream.ReadAsync($bytes, 0, $bytes.Length, $Token).GetAwaiter().GetResult()
                if ($read -eq 0) { break }
                if ($output.Length + $read -gt $maxBytes) {
                    throw [System.InvalidOperationException]::new('response_too_large')
                }
                $output.Write($bytes, 0, $read)
            }
            return ([System.Text.UTF8Encoding]::new($false, $true)).GetString($output.ToArray())
        } finally { $output.Dispose() }
    } finally { $stream.Dispose() }
}

function Get-ContractEvidence {
    param([object]$Root)
    if ($null -eq $Root -or $Root -isnot [pscustomobject]) {
        throw [System.InvalidOperationException]::new('root_not_object')
    }
    $props = @($Root.PSObject.Properties.Name)
    $data = $Root.PSObject.Properties['data']
    if ($null -eq $data -or $data.Value -isnot [array]) {
        throw [System.InvalidOperationException]::new('missing_data_array')
    }
    $items = @($data.Value)
    $sampleFields = @()
    $sampleIds = @()
    $explicitUniverse = 0
    $itemIdCount = 0
    $invalidItems = 0
    $count = 0
    foreach ($game in $items) {
        if ($game -isnot [pscustomobject]) { $invalidItems++; continue }
        if ($count -lt 3) { $sampleFields += ,@($game.PSObject.Properties.Name) }
        $count++
        $universe = 0L
        if ($null -ne $game.PSObject.Properties['universeId'] -and
            [long]::TryParse([string]$game.universeId, [ref]$universe) -and $universe -gt 0) {
            $explicitUniverse++
        }
        $candidate = 0L
        if ($null -ne $game.PSObject.Properties['id'] -and
            [long]::TryParse([string]$game.id, [ref]$candidate) -and $candidate -gt 0) {
            $itemIdCount++
            if ($sampleIds.Count -lt 10) { $sampleIds += $candidate }
        }
    }
    $cursor = $null
    if ($null -ne $Root.PSObject.Properties['nextPageCursor'] -and
        $Root.nextPageCursor -is [string] -and $Root.nextPageCursor.Length -gt 0) {
        $cursor = $Root.nextPageCursor
    }
    return [ordered]@{
        RootKeys = $props
        ReturnedItems = $items.Count
        ValidObjectItems = $count
        InvalidItems = $invalidItems
        ExplicitUniverseIdEntries = $explicitUniverse
        ProviderIdEntries = $itemIdCount
        SampleProviderIdsNotYetVerifiedAsUniverseIds = @($sampleIds)
        ExampleItemFieldNames = @($sampleFields)
        NextPageCursorPresent = ($null -ne $cursor)
        NextPageCursorType = if ($null -eq $Root.PSObject.Properties['nextPageCursor']) { 'absent' } elseif ($null -eq $Root.nextPageCursor) { 'null' } else { $Root.nextPageCursor.GetType().Name }
    }
}

# Additional opt-in identity check: one metadata GET per creator (at most 10 IDs).
# No provider id is accepted unless the metadata response echoes it as data[].id
# AND supplies creator.type and creator.id matching the explicitly chosen owner.
function Verify-AgainstGamesMetadata {
    param([string]$Kind, [long]$CreatorId, [object[]]$Items)
    $candidateIds = @()
    $conflicts = 0
    foreach ($item in $Items) {
        if ($item -isnot [pscustomobject]) { continue }
        $id = 0L
        if ($null -eq $item.PSObject.Properties['id'] -or
            -not [long]::TryParse([string]$item.id, [ref]$id) -or $id -le 0) { continue }
        $explicit = 0L
        if ($null -ne $item.PSObject.Properties['universeId'] -and
            [long]::TryParse([string]$item.universeId, [ref]$explicit) -and
            $explicit -gt 0 -and $explicit -ne $id) { $conflicts++; continue }
        if ($candidateIds -notcontains $id -and $candidateIds.Count -lt 10) { $candidateIds += $id }
    }
    $verification = [ordered]@{
        StatusCode = $null
        RequestedUniverseCandidates = @($candidateIds)
        IdentityConflictsInSource = $conflicts
        VerifiedUniverseIds = @()
        MissingMetadata = @()
        WrongOrUnknownOwner = @()
        Error = $null
    }
    if ($candidateIds.Count -eq 0) { return $verification }
    $url = 'https://games.roblox.com/v1/games?universeIds=' + ($candidateIds -join ',')
    $response = $null
    $cts = [System.Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(20))
    try {
        $response = $client.GetAsync($url,
            [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead,
            $cts.Token).GetAwaiter().GetResult()
        $verification.StatusCode = [int]$response.StatusCode
        if (-not $response.IsSuccessStatusCode) {
            $verification.Error = 'metadata_http_' + [int]$response.StatusCode
            return $verification
        }
        $payload = Read-BoundedUtf8 -Content $response.Content -Token $cts.Token
        $root = ConvertFrom-Json -InputObject $payload
        if ($null -eq $root -or $root -isnot [pscustomobject] -or
            $null -eq $root.PSObject.Properties['data'] -or $root.data -isnot [array] -or
            @($root.data).Count -gt 100) { throw 'metadata_invalid_data' }
        $metadataById = @{}
        foreach ($game in @($root.data)) {
            if ($game -isnot [pscustomobject]) { throw 'metadata_non_object' }
            $gameId = 0L
            if ($null -eq $game.PSObject.Properties['id'] -or
                -not [long]::TryParse([string]$game.id, [ref]$gameId) -or $gameId -le 0 -or
                $metadataById.ContainsKey($gameId)) { throw 'metadata_duplicate_or_invalid_id' }
            $metadataById[$gameId] = $game
        }
        foreach ($id in $candidateIds) {
            if (-not $metadataById.ContainsKey($id)) {
                $verification.MissingMetadata += $id
                continue
            }
            $game = $metadataById[$id]
            $ownerId = 0L
            if ($null -eq $game.PSObject.Properties['creator'] -or
                $null -eq $game.creator -or
                $null -eq $game.creator.PSObject.Properties['id'] -or
                -not [long]::TryParse([string]$game.creator.id, [ref]$ownerId) -or
                $null -eq $game.creator.PSObject.Properties['type'] -or
                [string]$game.creator.type -ne $Kind -or $ownerId -ne $CreatorId) {
                $verification.WrongOrUnknownOwner += $id
            } else { $verification.VerifiedUniverseIds += $id }
        }
        return $verification
    } catch {
        # A partial body or schema error invalidates all candidate verification on this page.
        $verification.VerifiedUniverseIds = @()
        $verification.Error = 'metadata_request_or_contract_error_' + $_.Exception.GetType().Name
        return $verification
    } finally {
        if ($null -ne $response) { $response.Dispose() }
        $cts.Dispose()
    }
}

function Invoke-Source {
    param([string]$Kind, [long]$Id, [string]$Url)
    $result = [ordered]@{
        Kind = $Kind
        CreatorId = $Id
        RequestedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        StatusCode = $null
        ResponseBytes = $null
        RateLimitHeaders = @{}
        RetryAfter = $null
        Contract = 'unverified'
        Evidence = $null
        Error = $null
        MetadataVerification = $null
    }
    $response = $null
    $cancellation = [System.Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(20))
    try {
        $response = $client.GetAsync($Url,
            [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead,
            $cancellation.Token).GetAwaiter().GetResult()
        $result.StatusCode = [int]$response.StatusCode
        if ($response.Headers.RetryAfter) { $result.RetryAfter = [string]$response.Headers.RetryAfter }
        foreach ($key in @('x-ratelimit-limit','x-ratelimit-remaining','x-ratelimit-reset')) {
            if ($response.Headers.Contains($key)) {
                $result.RateLimitHeaders[$key] = @($response.Headers.GetValues($key)) -join ','
            }
        }
        if (-not $response.IsSuccessStatusCode) {
            $result.Error = 'http_' + $result.StatusCode
            return $result
        }
        $json = Read-BoundedUtf8 -Content $response.Content -Token $cancellation.Token
        $result.ResponseBytes = [Text.Encoding]::UTF8.GetByteCount($json)
        if ($SaveRawResponses) {
            [IO.File]::WriteAllText((Join-Path $target "$Kind.raw.json"), $json,
                [System.Text.UTF8Encoding]::new($false))
        }
        $parsed = ConvertFrom-Json -InputObject $json
        $result.Evidence = Get-ContractEvidence -Root $parsed
        $result.Contract = 'candidate_shape_only'
        if ($VerifyMetadata -and $result.Evidence.ProviderIdEntries -gt 0) {
            $result.MetadataVerification = Verify-AgainstGamesMetadata -Kind $Kind -CreatorId $Id -Items @($parsed.data)
        }
        return $result
    } catch {
        $result.Error = if ($_.Exception -is [System.InvalidOperationException]) {
            $_.Exception.Message
        } elseif ($_.Exception -is [System.OperationCanceledException]) {
            'request_timeout'
        } else {
            'request_or_json_error_' + $_.Exception.GetType().Name
        }
        return $result
    } finally {
        if ($null -ne $response) { $response.Dispose() }
        $cancellation.Dispose()
    }
}

try {
    if ($SaveRawResponses) {
        Write-Warning 'Raw JSON may contain contextual/provider data. Review before sharing.'
    }
    $results = @()
    # Parameters are deliberately fixed to one public page per explicitly provided creator.
    if ($UserId -gt 0) {
        $url = 'https://games.roblox.com/v2/users/' + $UserId +
            '/games?accessFilter=2&limit=' + $Limit + '&sortOrder=Asc'
        $entry = Invoke-Source -Kind 'user' -Id $UserId -Url $url
        $results += $entry
    }
    # Stop on 429, error Retry-After, or provider failure; never try to evade throttling.
    if ($GroupId -gt 0 -and ($results.Count -eq 0 -or
        ($results[-1].StatusCode -eq 200 -and -not $results[-1].RetryAfter -and
         ($null -eq $results[-1].MetadataVerification -or
          $results[-1].MetadataVerification.StatusCode -eq 200)))) {
        $url = 'https://games.roblox.com/v2/groups/' + $GroupId +
            '/gamesV2?accessFilter=2&limit=' + $Limit + '&sortOrder=Asc'
        $results += (Invoke-Source -Kind 'group' -Id $GroupId -Url $url)
    }
    $summary = [ordered]@{
        Task = 58
        Phase = 'developer_creator_contract_probe'
        GeneratedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        AnonymousRequests = $true
        DatabaseWrites = $false
        WorkersStarted = $false
        FollowedPagination = $false
        ProviderIdIsVerifiedUniverseId = $false
        MetadataVerificationRequested = [bool]$VerifyMetadata
        Results = @($results)
    }
    $summaryFile = Join-Path $target 'summary.json'
    [IO.File]::WriteAllText($summaryFile, ($summary | ConvertTo-Json -Depth 14),
        [System.Text.UTF8Encoding]::new($false))
    $results | Select-Object Kind, CreatorId, StatusCode, Contract, Error | Format-Table -AutoSize
    Write-Host "Summary: $summaryFile"
    Write-Host 'Creator ids are candidates; only VerifiedUniverseIds from HTTP 200 metadata checks have matched ownership.'
} finally {
    $client.Dispose()
    $handler.Dispose()
}
