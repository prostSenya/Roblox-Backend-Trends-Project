[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CsvPath,
    [Parameter(Mandatory)][string]$MappingPath,
    [Parameter(Mandatory)][Guid]$ImportId,
    [Parameter(Mandatory)][string]$RangeStartUtc,
    [Parameter(Mandatory)][string]$RangeEndUtc,
    [Parameter(Mandatory)][string]$ExportedAtUtc,
    [Parameter(Mandatory)][string]$SourceUrl,
    [Parameter(Mandatory)][string]$ImportedBy,
    [Parameter(Mandatory)][bool]$LastBucketIsPartial,
    [Parameter(Mandatory)][switch]$ConfirmSingleComparison,
    [string]$Region = '',
    [string]$BackendUrl = 'http://127.0.0.1:5167'
)

$ErrorActionPreference = 'Stop'
if (!$ConfirmSingleComparison) { throw 'Confirm that all columns belong to one Google Trends comparison export.' }
if ($ImportId -eq [Guid]::Empty) { throw 'Provide a stable nonempty ImportId; reuse it for retries.' }

function ConvertTo-TrendsUtc([string]$TrendsValue) {
    $trendsDate = [DateTimeOffset]::MinValue
    if (!$TrendsValue.EndsWith('Z') -or ![DateTimeOffset]::TryParse($TrendsValue,
        [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$trendsDate)) {
        throw 'Use an ISO UTC timestamp ending in Z.'
    }
    return $trendsDate.UtcDateTime
}

$trendsCsvFile = (Resolve-Path -LiteralPath $CsvPath).Path
$trendsMappingFile = (Resolve-Path -LiteralPath $MappingPath).Path
$trendsBytes = [IO.File]::ReadAllBytes($trendsCsvFile)
if ($trendsBytes.Length -gt 65536) { throw 'CSV must be at most 64 KiB.' }
$trendsUtf8 = [Text.UTF8Encoding]::new($false, $true)
$trendsCsv = $trendsUtf8.GetString($trendsBytes)
$trendsMapping = @([IO.File]::ReadAllText($trendsMappingFile) | ConvertFrom-Json)
$trendsBody = @{
    importId = $ImportId.ToString('D')
    csvText = $trendsCsv
    sourceUrl = $SourceUrl
    exportedAtUtc = ConvertTo-TrendsUtc $ExportedAtUtc
    importedBy = $ImportedBy
    lastBucketIsPartial = $LastBucketIsPartial
    context = @{
        rangeStartUtc = ConvertTo-TrendsUtc $RangeStartUtc
        rangeEndUtc = ConvertTo-TrendsUtc $RangeEndUtc
        region = $Region
        timeZone = 'UTC'
        searchProperty = 'web'
        categoryId = 0
        comparisonConfirmed = $true
    }
    series = $trendsMapping
} | ConvertTo-Json -Depth 20
$trendsResponse = Invoke-RestMethod -Method Post -Uri ($BackendUrl.TrimEnd('/') + '/api/v1/search-imports/google-trends') `
    -ContentType 'application/json; charset=utf-8' -Body $trendsUtf8.GetBytes($trendsBody) -TimeoutSec 30 -MaximumRedirection 0
$trendsResponse
