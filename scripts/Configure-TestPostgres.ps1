[CmdletBinding()]
param(
    [string]$HostName = '127.0.0.1',
    [ValidateRange(1, 65535)]
    [int]$Port = 5432,
    [string]$Username = 'postgres',
    [string]$PsqlPath,
    [Security.SecureString]$Password,
    [switch]$SessionOnly
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($HostName) -or [string]::IsNullOrWhiteSpace($Username)) {
    throw 'HostName and Username must not be empty.'
}
if ([string]::IsNullOrWhiteSpace($PsqlPath)) {
    $trendsPsqlCommand = Get-Command psql.exe -ErrorAction SilentlyContinue
    if ($trendsPsqlCommand) {
        $PsqlPath = $trendsPsqlCommand.Source
    } else {
        $trendsPostgresRoot = Join-Path $env:ProgramFiles 'PostgreSQL'
        $trendsPsqlCandidate = Get-ChildItem -LiteralPath $trendsPostgresRoot -Directory -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName 'bin/psql.exe' } |
            Where-Object { Test-Path -LiteralPath $_ } |
            Select-Object -First 1
        $PsqlPath = $trendsPsqlCandidate
    }
}
if ([string]::IsNullOrWhiteSpace($PsqlPath) -or -not (Test-Path -LiteralPath $PsqlPath -PathType Leaf)) {
    throw 'psql.exe was not found. Pass -PsqlPath with the path to PostgreSQL bin/psql.exe.'
}
if ($null -eq $Password) {
    $Password = Read-Host "PostgreSQL password for $Username at ${HostName}:$Port (kept outside the repository)" -AsSecureString
}

$trendsOriginalPgPassword = $env:PGPASSWORD
$trendsOriginalPgTimeout = $env:PGCONNECT_TIMEOUT
$trendsPasswordPointer = [IntPtr]::Zero
$trendsConnection = $null
try {
    $trendsPasswordPointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Password)
    $env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($trendsPasswordPointer)
    $env:PGCONNECT_TIMEOUT = '5'
    $trendsPermission = & $PsqlPath -X -w -h $HostName -p $Port -U $Username -d postgres -v ON_ERROR_STOP=1 -tAc 'SELECT rolcreatedb OR rolsuper FROM pg_roles WHERE rolname = current_user'
    if ($LASTEXITCODE -ne 0) {
        throw 'PostgreSQL connection failed. Check the running service, host, port, username and password. Test configuration was not changed.'
    }
    if (($trendsPermission -join '').Trim() -ne 't') {
        throw 'The PostgreSQL role needs CREATEDB rights for disposable test databases. Test configuration was not changed.'
    }

    $trendsConnection = New-Object System.Data.Common.DbConnectionStringBuilder
    $trendsConnection['Host'] = $HostName
    $trendsConnection['Port'] = $Port
    $trendsConnection['Database'] = 'postgres'
    $trendsConnection['Username'] = $Username
    $trendsConnection['Password'] = $env:PGPASSWORD
    if (-not $SessionOnly) {
        [Environment]::SetEnvironmentVariable('ROBLOX_TRENDS_TEST_CONNECTION', $trendsConnection.get_ConnectionString(), 'User')
    }
    $env:ROBLOX_TRENDS_TEST_CONNECTION = $trendsConnection.get_ConnectionString()
    Write-Output "PostgreSQL test connection configured for $HostName on port $Port. The password was not printed."
    if ($SessionOnly) {
        Write-Output 'Configuration applies to this PowerShell session only.'
    } else {
        Write-Output 'Configuration applies to this PowerShell session and new terminals for the current Windows user.'
    }
} finally {
    if ($trendsPasswordPointer -ne [IntPtr]::Zero) {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($trendsPasswordPointer)
    }
    $env:PGPASSWORD = $trendsOriginalPgPassword
    $env:PGCONNECT_TIMEOUT = $trendsOriginalPgTimeout
    if ($null -ne $trendsConnection) { $trendsConnection.Clear() }
}
