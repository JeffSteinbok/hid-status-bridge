# Windows packaging and junction smoke test. Never register a task or enumerate HID devices.
$ErrorActionPreference = 'Stop'
$temp = [IO.Directory]::CreateTempSubdirectory('Bridge upgrade ')
$root = Join-Path $temp.FullName 'local install'
$config = Join-Path $root 'config\private settings.json'
$manage = "$PSScriptRoot\..\scripts\Manage-HidStatusBridge.ps1"
# Never share the default task name, or a machine with a real bridge task would block activation.
$settings = @{ Root = $root; Config = $config; TaskName = 'HidStatusBridge-PackageTest' }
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
    # A relative HIDSTATUS_HOME must fail cleanly, without an unhandled exception or stack trace.
    $env:HIDSTATUS_HOME = 'relative'
    try { $failure = & "$root\versions\1.2.4\hidstatus.exe" validate 2>&1 | Out-String; $code = $LASTEXITCODE }
    finally { Remove-Item Env:HIDSTATUS_HOME }
    if ($code -ne 1 -or $failure -notmatch 'must be an absolute path' -or $failure -match 'Unhandled|   at ') {
        throw "Relative HIDSTATUS_HOME was not handled: $failure"
    }
    & $manage @settings -Activate 1.2.3 -ExpectedCurrent none
    Assert-Rejection { & $manage @settings -Activate 1.2.4 -ExpectedCurrent none } 'first install'
    & $manage @settings -Activate 1.2.4 -ExpectedCurrent 1.2.3
    if ((& "$root\current\hidstatus.exe" version) -ne '1.2.4') { throw 'Upgrade failed' }
    $plan = & $manage @settings
    $logon = @($plan.Triggers) | Where-Object { $_.CimClass.CimClassName -match 'Logon' }
    $timer = @($plan.Triggers) | Where-Object { $_.CimClass.CimClassName -match 'Time' }
    if ($plan.Actions.Execute -ne "$root\current\hidstatus-background.exe" -or
        $plan.Actions.Arguments -ne ('serve --wait-for-address --watchdog --config "' + $config + '"') -or
        $plan.Settings.RestartCount -ne 10 -or $plan.Settings.RestartInterval -ne 'PT1M' -or
        $plan.Settings.ExecutionTimeLimit -ne 'PT0S' -or $plan.Settings.MultipleInstances -ne 'IgnoreNew' -or
        $plan.Settings.StopIfGoingOnBatteries -or $plan.Settings.DisallowStartIfOnBatteries -or
        $plan.Principal.LogonType -ne 'Interactive' -or $plan.Principal.RunLevel -ne 'Limited' -or
        @($plan.Triggers).Count -ne 2 -or $logon.Delay -ne 'PT30S' -or $logon.Repetition.Interval -ne 'PT5M' -or
        !$timer -or $timer.Repetition.Interval -ne 'PT5M' -or $timer.Repetition.Duration -or $timer.Delay) {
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
    # A test task name must be accepted for the preview and a production-like lookalike must not.
    & $manage @settings | Out-Null
    $lookalike = @{ Root = $root; Config = $config; TaskName = 'Other' }
    Assert-Rejection { & $manage @lookalike } 'TaskName'

    # Backups copy launchers and every setting file, record the prior version and are never overwritten.
    $launcher = "$temp\old startup\Old Launcher.vbs"
    New-Item -ItemType Directory (Split-Path $launcher) | Out-Null
    'old launcher' | Set-Content $launcher
    'override' | Set-Content "$root\config\overrides\local.json"
    $line = (& $manage @settings -Backup -Launcher $launcher) | Select-Object -Last 1
    $folder = $line -replace '^Backup saved at ', ''
    $manifest = Get-Content "$folder\manifest.json" -Raw | ConvertFrom-Json
    if ($manifest.PreviousVersion -ne '1.2.3' -or @($manifest.Settings).Count -ne 2 -or @($manifest.Launchers).Count -ne 1) {
        throw 'Incomplete backup'
    }
    $other = (& $manage @settings -Backup) | Select-Object -Last 1
    if ($other -eq $line) { throw 'Backup was reused' }

    # Restore refuses a changed backup, never overwrites a different launcher and keeps replaced settings.
    Remove-Item $launcher
    'private' | Set-Content $config
    & $manage @settings -Restore $folder | Out-Null
    if ((Get-Content $launcher) -ne 'old launcher' -or (Get-FileHash $config).Hash -ne $before -or
        !(Get-ChildItem "$root\config" -Filter 'private settings.json.replaced-*')) { throw 'Restore failed' }
    'someone else' | Set-Content $launcher
    Assert-Rejection { & $manage @settings -Restore $folder } 'different launcher'
    if ((Get-Content $launcher) -ne 'someone else') { throw 'Restore overwrote a launcher' }
    Add-Content "$folder\settings\private settings.json" 'tamper'
    Assert-Rejection { & $manage @settings -Restore $folder } 'missing or changed'
    if (!(Test-Path "$folder\manifest.json")) { throw 'Backup lost' }

    # A failed activation leaves the junction and creates no staging junction.
    Assert-Rejection { & $manage @settings -Activate 1.2.9 -ExpectedCurrent 1.2.3 } 'Cannot find'
    if ((Get-Item "$root\current").LinkTarget -ne "$root\versions\1.2.3" -or
        (Get-ChildItem $root -Force -Filter '.next-*')) { throw 'Failed activation changed state' }

    # Provisioning must never edit firewall rules.
    if (Select-String -Path "$PSScriptRoot\..\scripts\*.ps1" -Pattern 'NetFirewall|netsh|advfirewall') { throw 'Firewall change' }
    'Verified upgrade, task preview, background host, backups and rollback.'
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
