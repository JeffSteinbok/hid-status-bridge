param([string]$Launcher = "$PSScriptRoot/../src/CLI/StartHidStatusBridge.vbs")
$ErrorActionPreference = 'Stop'
$temp = [IO.Directory]::CreateTempSubdirectory('Bridge launcher ')
$script = Join-Path $temp.FullName 'StartHidStatusBridge.vbs'
$exe = Join-Path $temp.FullName 'hidstatus.exe'

function Assert-Launch([int]$Expected, [string]$Extra = '') {
    $hostProcess = Start-Process cscript.exe -ArgumentList "//NoLogo `"$script`" $Extra" -WindowStyle Hidden -PassThru -Wait
    if ($hostProcess.ExitCode -ne $Expected) {
        throw "Launcher returned $($hostProcess.ExitCode), expected $Expected"
    }
}

try {
    Copy-Item -LiteralPath $Launcher -Destination $script
    Assert-Launch 2
    # Only this stand-in can be launched. No listener, HID access or user profile data.
    $source = Join-Path $temp.FullName 'Probe.cs'
    @'
using System.IO;
class Probe {
    static int Main(string[] args) {
        File.WriteAllLines("received.txt", args);
        return 42;
    }
}
'@ | Set-Content $source
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$exe" $source
    if ($LASTEXITCODE) { throw 'Could not compile probe' }
    Assert-Launch 3
    foreach ($name in 'bridge.yaml', 'bridge.yml', 'bridge.json') {
        $config = Join-Path $temp.FullName $name
        '{}' | Set-Content -LiteralPath $config
        Assert-Launch 42
        $received = Get-Content -LiteralPath (Join-Path $temp.FullName 'received.txt')
        if (($received -join '|') -cne "serve|--wait-for-address|--watchdog|--config|$name") { throw 'Wrong arguments' }
        Remove-Item -LiteralPath $config
    }
    '{}' | Set-Content -LiteralPath "$temp/bridge.yaml", "$temp/bridge.json"
    Assert-Launch 3
    Assert-Launch 3 '--config missing.json'
    $external = Join-Path $temp.FullName 'other config.json'
    '{}' | Set-Content -LiteralPath $external
    Assert-Launch 42 "--config `"$external`""
    if ((Get-Content -LiteralPath "$temp/received.txt")[-1] -cne $external) { throw 'Wrong external config' }
} finally {
    $temp.Delete($true)
}
