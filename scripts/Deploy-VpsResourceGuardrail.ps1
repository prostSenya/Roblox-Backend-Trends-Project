[CmdletBinding()]
param(
    [string]$PublicIp = '168.113.171.225',
    [ValidateRange(1, 65535)][int]$SshPort = 22,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$guardrailRepository = Split-Path -Parent $PSScriptRoot
$guardrailApply = Join-Path $PSScriptRoot 'Apply-VpsResourceGuardrail.py'
$guardrailTests = Join-Path $PSScriptRoot 'Test-VpsResourceGuardrail.py'
if (-not (Test-Path -LiteralPath $guardrailApply -PathType Leaf) -or
    -not (Test-Path -LiteralPath $guardrailTests -PathType Leaf)) {
    throw 'Resource guardrail scripts are incomplete.'
}
$guardrailAddress = [System.Net.IPAddress]::Parse($PublicIp)
if ($guardrailAddress.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) {
    throw 'The reviewed VPS guardrail requires an IPv4 target.'
}
$PublicIp = $guardrailAddress.ToString()
$null = Get-Command python.exe -ErrorAction Stop
& python.exe $guardrailTests
if ($LASTEXITCODE -ne 0) { throw 'Offline resource guardrail tests failed; nothing was uploaded.' }
$guardrailHash = (Get-FileHash -LiteralPath $guardrailApply -Algorithm SHA256).Hash.ToLowerInvariant()
$guardrailRemote = "/root/roblox-resource-guardrail-$($guardrailHash.Substring(0, 16)).py"
$guardrailHost = "root@$PublicIp"
$null = Get-Command ssh.exe -ErrorAction Stop
$null = Get-Command scp.exe -ErrorAction Stop
if ($CheckOnly) {
    Write-Host "PASS: guardrail tests, IPv4, SHA256 and OpenSSH tools. No VPS connection made. SHA256: $guardrailHash"
    return
}

Write-Host '[1/2] Uploading the reviewed CPU guardrail. Enter the VPS root password when SSH asks.'
& scp.exe -P $SshPort -o ServerAliveInterval=30 -o ServerAliveCountMax=6 $guardrailApply ("{0}:{1}" -f $guardrailHost, $guardrailRemote)
if ($LASTEXITCODE -ne 0) { throw 'Guardrail upload failed; the VPS was not changed.' }

Write-Host '[2/2] Applying the 40%-of-host backend ceiling and verifying effective cgroups.'
$guardrailRemoteCommand = "printf '%s  %s\n' '$guardrailHash' '$guardrailRemote' | sha256sum -c - && chmod 0700 '$guardrailRemote' && python3 '$guardrailRemote' apply && python3 '$guardrailRemote' verify"
& ssh.exe -tt -p $SshPort -o ServerAliveInterval=30 -o ServerAliveCountMax=6 $guardrailHost $guardrailRemoteCommand
if ($LASTEXITCODE -ne 0) {
    throw 'Guardrail application failed. The updater attempted rollback; keep the remote output for diagnosis.'
}
$guardrailHealth = Invoke-WebRequest -UseBasicParsing -Uri "https://${PublicIp}:8443/health/live" -TimeoutSec 20
if ($guardrailHealth.StatusCode -ne 200) { throw 'Guardrail applied, but external HTTPS liveness did not return 200.' }
Write-Host 'PASS: VPS guardrail applied and external API liveness is healthy.'
