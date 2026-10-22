[CmdletBinding()]
param(
    [string]$PublicIp = '168.113.171.225',
    [ValidateRange(1, 65535)][int]$SshPort = 22,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$deployRepository = Split-Path -Parent $PSScriptRoot
$deployReadyPath = Join-Path $deployRepository 'artifacts/VPS-READY.json'
if (-not (Test-Path -LiteralPath $deployReadyPath -PathType Leaf)) {
    throw 'The verified server archive has not been prepared yet (artifacts/VPS-READY.json is missing).'
}
$deployReady = Get-Content -LiteralPath $deployReadyPath -Raw | ConvertFrom-Json
$deployIpAddress = [System.Net.IPAddress]::Parse($PublicIp)
if ($deployIpAddress.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) {
    throw 'This installer currently requires the VPS IPv4 address.'
}
$PublicIp = $deployIpAddress.ToString()
$deployArchive = [System.IO.Path]::GetFullPath((Join-Path $deployRepository $deployReady.Archive))
$deployArtifacts = [System.IO.Path]::GetFullPath((Join-Path $deployRepository 'artifacts')) + [System.IO.Path]::DirectorySeparatorChar
if (-not $deployArchive.StartsWith($deployArtifacts, [StringComparison]::OrdinalIgnoreCase) -or
    $deployReady.Sha256 -notmatch '^[a-fA-F0-9]{64}$') {
    throw 'Invalid verified-archive descriptor.'
}
$deployHash = (Get-FileHash -LiteralPath $deployArchive -Algorithm SHA256).Hash.ToLowerInvariant()
if ($deployHash -ne $deployReady.Sha256.ToLowerInvariant()) {
    throw 'Archive checksum mismatch; deployment has not started.'
}
$null = Get-Command ssh.exe -ErrorAction Stop
$null = Get-Command scp.exe -ErrorAction Stop
if ($CheckOnly) {
    Write-Host "PASS: verified archive, SHA256, IPv4 and OpenSSH tools. No VPS connection made. Archive: $deployArchive"
    return
}
$deployId = $deployHash.Substring(0, 16)
$deployRemoteArchive = "/root/roblox-trends-$deployId.tar.gz"
$deployRemoteFolder = "/root/roblox-trends-install-$deployId"
$deployHostName = "root@$PublicIp"

Write-Host "[1/2] Copying the verified backend archive to $PublicIp. Enter the VPS root password when SSH asks."
& scp.exe -P $SshPort -o ServerAliveInterval=30 -o ServerAliveCountMax=6 $deployArchive ("{0}:{1}" -f $deployHostName, $deployRemoteArchive)
if ($LASTEXITCODE -ne 0) { throw 'Archive transfer failed. The installer was not started.' }

# Every interpolated shell value is either validated IPv4 or derived exclusively from a SHA256 digest.
$deployRemoteCommand = "printf '%s  %s\n' '$deployHash' '$deployRemoteArchive' | sha256sum -c - && mkdir -p '$deployRemoteFolder' && tar --no-same-owner -xzf '$deployRemoteArchive' -C '$deployRemoteFolder' && bash '$deployRemoteFolder/install.sh' --public-ip '$PublicIp'"
Write-Host '[2/2] Installing the backend. Enter the VPS password again if requested.'
Write-Host 'Certbot may ask for an email address and acceptance of its subscriber agreement.'
& ssh.exe -tt -p $SshPort -o ServerAliveInterval=30 -o ServerAliveCountMax=6 $deployHostName $deployRemoteCommand
if ($LASTEXITCODE -ne 0) {
    throw 'Installation stopped. Its progress and database are preserved; keep the error text and rerun this same launcher after the problem is corrected.'
}
Write-Host 'Checking trusted HTTPS access from this Windows computer...'
$deployHealth = Invoke-WebRequest -UseBasicParsing -Uri "https://${PublicIp}:8443/health/live" -TimeoutSec 20
if ($deployHealth.StatusCode -ne 200) { throw 'External HTTPS liveness check did not return 200.' }
Write-Host "Backend installed. API: https://${PublicIp}:8443"
Write-Host 'Client credentials are kept in /root/roblox-trends-access on the VPS; do not paste them into chat.'
