[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$archive = Join-Path $PSScriptRoot '../artifacts/vps-statistics92-v2.tar.gz'
$expected = '84194480f07988d732ef5e989c1450eae9077cf3e97ad2c357903de6550bc653'
if (-not (Test-Path -LiteralPath $archive -PathType Leaf)) { throw 'Verified catalog statistics update archive is missing.' }
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) {
    throw 'Catalog statistics update checksum differs; nothing was uploaded.'
}
Write-Host '[1/2] Uploading the small verified update. Enter the VPS root password when SSH asks.'
& scp $archive 'root@168.113.171.225:/root/vps-statistics92-v2.tar.gz'
if ($LASTEXITCODE -ne 0) { throw 'Upload failed; server installation was not started.' }
Write-Host '[2/2] Applying the update, preserving the database and existing credentials.'
$remote = "set -e; cd /root; echo '$expected  vps-statistics92-v2.tar.gz' | sha256sum -c -; mkdir -p /root/roblox-statistics92-cfd79bce0ad0fa74; tar -xzf /root/vps-statistics92-v2.tar.gz -C /root/roblox-statistics92-cfd79bce0ad0fa74; python3 /root/roblox-statistics92-cfd79bce0ad0fa74/apply.py"
& ssh -t -o ServerAliveInterval=30 'root@168.113.171.225' $remote
if ($LASTEXITCODE -ne 0) { throw 'Update stopped. Keep the error output; retrying preserves the original Search deadline.' }
