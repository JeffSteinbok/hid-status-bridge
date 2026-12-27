# Installs the pinned Inno Setup compiler for the current user (CI and release builds). Needs no administrator rights.
$ErrorActionPreference = 'Stop'
$version = '6.7.3'
$sha256 = '9c73c3bae7ed48d44112a0f48e66742c00090bdb5bef71d9d3c056c66e97b732'
$dir = Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6'
if (Test-Path "$dir\ISCC.exe") { return "$dir\ISCC.exe" }
$file = Join-Path ([IO.Path]::GetTempPath()) "innosetup-$version.exe"
Invoke-WebRequest "https://github.com/jrsoftware/issrc/releases/download/is-6_7_3/innosetup-$version.exe" -OutFile $file
if ((Get-FileHash $file -Algorithm SHA256).Hash -ne $sha256) { throw 'Inno Setup download does not match the pinned SHA-256.' }
$p = Start-Process $file -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CURRENTUSER', '/SP-' -Wait -PassThru
if ($p.ExitCode) { throw "Inno Setup installer exited $($p.ExitCode)." }
"$dir\ISCC.exe"
