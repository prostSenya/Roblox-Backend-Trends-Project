# One-request-per-source contract probe; never creates jobs or changes PostgreSQL.
# Review Roblox third-party app rules before executing. For manual validation only.
param(
    [Parameter(Mandatory=$true)][string]$Query,
    [Parameter(Mandatory=$true)][long]$UniverseId,
    [string]$OutputDirectory = ""
)
$ErrorActionPreference = 'Stop'
if ($Query.Length -gt 80 -or $Query.Trim().Length -lt 2 -or $UniverseId -le 0) {
    throw 'Query must be 2..80 characters, and UniverseId must be positive.'
}
$searchUrl = 'https://apis.roblox.com/search-api/omni-search?searchQuery=' + [Uri]::EscapeDataString($Query) + '&sessionId=' + [guid]::NewGuid().ToString('D') + '&pageType=all'
$recommendationsUrl = 'https://games.roblox.com/v1/games/recommendations/game/' + $UniverseId
$targets = @(
    [PSCustomObject]@{Source='search';Url=$searchUrl;RequiredKey='searchResults'},
    [PSCustomObject]@{Source='recommendations';Url=$recommendationsUrl;RequiredKey='games'}
)
if ($OutputDirectory) { New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null }
foreach ($target in $targets) {
    try {
        $response = Invoke-WebRequest -Uri $target.Url -Method Get -TimeoutSec 15 -UseBasicParsing -MaximumRedirection 0
        if ($response.Content.Length -gt 2000000) { throw 'response_too_large' }
        $body = $response.Content | ConvertFrom-Json
        $shape = @($body.PSObject.Properties.Name)
        $result = [PSCustomObject]@{
            Source=$target.Source;StatusCode=[int]$response.StatusCode;
            RequiredKeyPresent=($shape -contains $target.RequiredKey);
            RootKeys=($shape -join ',');Bytes=$response.RawContentLength
        }
        if ($OutputDirectory) {
            # Provider response can change. Inspect before using as a parser fixture.
            Set-Content -Path (Join-Path $OutputDirectory ($target.Source + '.json')) -Value $response.Content -Encoding UTF8
        }
        $result
    } catch {
        [PSCustomObject]@{Source=$target.Source;StatusCode=$null;
            RequiredKeyPresent=$false;Error=$_.Exception.Message}
    }
}
