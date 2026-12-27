# Windows packaging and junction smoke test. Never register a task or enumerate HID devices.
$ErrorActionPreference = 'Stop'
$temp = [IO.Directory]::CreateTempSubdirectory('Bridge upgrade ')
$root = Join-Path $temp.FullName 'local install'
$config = Join-Path $root 'config\private settings.json'
$manage = "$PSScriptRoot\..\scripts\Manage-HidStatusBridge.ps1"
$settings = @{ Root = $root; Config = $config }
function Assert-Rejection([scriptblock]$Action, $Pattern) {
    try { & $Action } catch { if ($_.Exception.Message -match $Pattern) { return }; throw }
    throw "Expected rejection matching $Pattern"
}
try {
    New-Item -ItemType Directory "$root\config\overrides","$root\identity" | Out-Null
    '{"server":{},"deviceIds":[],"templateDirectory":"./overrides"}' | Set-Content $config
    'preserve' | Set-Content "$root\identity\sentinel"
    $before = (Get-FileHash $config).Hash
    foreach ($version in '1.2.3','1.2.4') {
        $out = "$temp\payload $version"
        dotnet publish "$PSScriptRoot\..\src\CLI" -c Release -r win-x64 --self-contained -p:Version=$version -o $out
        if ($LASTEXITCODE) { throw 'Publish failed' }
        $zip = "$temp\$version.zip"
        Compress-Archive "$out\*" $zip
        $hash = (Get-FileHash $zip).Hash
        Assert-Rejection { & $manage @settings -Zip $zip -Sha256 ('0'*64) } 'checksum'
        & $manage @settings -Zip $zip -Sha256 $hash
        if (Test-Path "$root\versions\$version\bridge.*") { throw 'Packaged private settings' }
        $manage = "$root\versions\$version\Manage-HidStatusBridge.ps1"
    }
    & "$PSScriptRoot\Launcher.ps1" "$root\versions\1.2.4\StartHidStatusBridge.vbs"
    & $manage @settings -Activate 1.2.3 -ExpectedCurrent none
    Assert-Rejection { & $manage @settings -Activate 1.2.4 -ExpectedCurrent none } 'first install'
    & $manage @settings -Activate 1.2.4 -ExpectedCurrent 1.2.3
    if ((& "$root\current\hidstatus.exe" version) -ne '1.2.4') { throw 'Upgrade failed' }
    $plan = & $manage @settings
    if ($plan.Actions.Execute -ne "$root\current\hidstatus-background.exe" -or
        $plan.Actions.Arguments -ne ('serve --wait-for-address --watchdog --config "' + $config + '"') -or
        $plan.Settings.RestartCount -ne 10 -or $plan.Settings.RestartInterval -ne 'PT1M' -or
        $plan.Settings.ExecutionTimeLimit -ne 'PT0S' -or $plan.Settings.MultipleInstances -ne 'IgnoreNew' -or
        $plan.Settings.StopIfGoingOnBatteries -or $plan.Settings.DisallowStartIfOnBatteries -or
        $plan.Principal.LogonType -ne 'Interactive' -or $plan.Principal.RunLevel -ne 'Limited' -or
        $plan.Triggers.Delay -ne 'PT30S' -or $plan.Triggers.Repetition.Interval -ne 'PT5M') {
        throw 'Unexpected task plan'
    }
    $hostPath = $plan.Actions.Execute
    $image = [IO.File]::ReadAllBytes($hostPath)
    $pe = [BitConverter]::ToInt32($image, 60)
    if ([BitConverter]::ToUInt16($image, $pe + 92) -ne 2) { throw 'Console subsystem' }
    $probe = Start-Process $hostPath -ArgumentList ('check-config --config "' + $config + '"') -WindowStyle Hidden -Wait -PassThru
    if ($probe.ExitCode) { throw 'Background config check failed' }
    & $manage @settings -Activate 1.2.3 -ExpectedCurrent 1.2.4
    if ((& "$root\current\hidstatus.exe" version) -ne '1.2.3' -or
        (Get-FileHash $config).Hash -ne $before -or (Get-Content "$root\identity\sentinel") -ne 'preserve') {
        throw 'Rollback or preservation failed'
    }
    'Verified upgrade, task preview, background host and rollback.'
} finally {
    # Unlink test junctions explicitly before removing their targets. Recursive deletion
    # can treat them as volume mount points on Windows Server.
    if ($temp.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        $temp.Name.StartsWith('Bridge upgrade ')) {
        if (Test-Path -LiteralPath $root) {
            foreach ($child in Get-ChildItem -LiteralPath $root -Force -Directory) {
                if ($child.LinkType -eq 'Junction') { [IO.Directory]::Delete($child.FullName, $false) }
            }
        }
        $temp.Delete($true)
    }
}
