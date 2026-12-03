[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$archive = Join-Path $PSScriptRoot '../artifacts/vps-bootstrap91.tar.gz'
$expected = '0200e9b3692b5a611a2d2d1c9d756284b6186cd91a4eb61f70d1b53413a51241'
if (-not (Test-Path -LiteralPath $archive -PathType Leaf)) { throw 'Verified bootstrap update archive is missing.' }
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) {
    throw 'Bootstrap update checksum differs; nothing was uploaded.'
}
Write-Host '[1/2] Uploading the small verified update. Enter the VPS root password when SSH asks.'
& scp $archive 'root@168.113.171.225:/root/vps-bootstrap91.tar.gz'
if ($LASTEXITCODE -ne 0) { throw 'Upload failed; server installation was not started.' }
Write-Host '[2/2] Applying the update, preserving the database and existing credentials.'
$remote = "set -e; cd /root; echo '$expected  vps-bootstrap91.tar.gz' | sha256sum -c -; mkdir -p /root/roblox-bootstrap91-80f33780b873c961; tar -xzf /root/vps-bootstrap91.tar.gz -C /root/roblox-bootstrap91-80f33780b873c961; python3 /root/roblox-bootstrap91-80f33780b873c961/apply.py"
& ssh -t -o ServerAliveInterval=30 'root@168.113.171.225' $remote
if ($LASTEXITCODE -ne 0) { throw 'Update stopped. Keep the error output; retrying preserves the original bootstrap deadline.' }
