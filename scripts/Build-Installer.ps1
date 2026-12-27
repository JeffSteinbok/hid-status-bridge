# Compiles the unsigned per-user installer around a release ZIP and writes its own .sha256 file.
param(
    [Parameter(Mandatory)][string]$Zip,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$OutDir = (Join-Path $PSScriptRoot '..\artifacts'),
    [string]$Iscc = (& "$PSScriptRoot\Install-InnoSetup.ps1")
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory $OutDir -Force | Out-Null
& $Iscc /Q "/DAppVersion=$Version" "/DZipPath=$((Resolve-Path $Zip).Path)" "/DOutDir=$((Resolve-Path $OutDir).Path)" "$PSScriptRoot\..\installer\HidStatusBridge.iss" | Out-Host
if ($LASTEXITCODE) { throw 'Inno Setup compile failed.' }
$setup = Join-Path $OutDir "HidStatusBridge-$Version-win-x64-setup.exe"
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $setup -Leaf)" | Set-Content "$setup.sha256" -Encoding ascii
Write-Output $setup
