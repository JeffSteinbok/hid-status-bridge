# Builds the Inno Setup installer for two throwaway versions and checks install, upgrade,
# uninstall and purge in an isolated root with its own task name and port.
# It never touches the real install, task, junction or firewall, never starts the task and never enumerates HID devices.
param([string]$Iscc)
$ErrorActionPreference = 'Stop'
if (!$Iscc) {
    $Iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
    if (!$Iscc) {
        $Iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
            Where-Object { Test-Path $_ } | Select-Object -First 1
    }
}
if (!$Iscc) { $Iscc = & "$PSScriptRoot\..\scripts\Install-InnoSetup.ps1" }

$taskName = 'HidStatusBridge-InstallerTest'
$port = 8798
$real = Join-Path $env:LOCALAPPDATA 'HidStatusBridge'
$temp = [IO.Directory]::CreateTempSubdirectory('Bridge installer ')
$root = Join-Path $temp.FullName 'local install'
# Never run against the production install or task.
if ($root -eq $real -or $taskName -eq 'HidStatusBridge') { throw 'Refusing to test against the real installation.' }
if (Get-ScheduledTask -TaskPath '\' -ErrorAction SilentlyContinue | Where-Object TaskName -eq $taskName) {
    throw "Task $taskName already exists. Remove it before testing."
}
function Assert($Condition, [string]$Message) { if (!$Condition) { throw $Message } }
function Wait-For([scriptblock]$Condition, [string]$Message) {
    $deadline = (Get-Date).AddSeconds(60)
    while (!(& $Condition)) { if ((Get-Date) -gt $deadline) { throw $Message }; Start-Sleep -Milliseconds 300 }
}
function Invoke-Setup([string]$Path, [string[]]$Arguments) {
    $log = Join-Path $temp.FullName 'setup.log'
    $p = Start-Process $Path -ArgumentList (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"") + $Arguments) -Wait -PassThru
    if ($p.ExitCode) { throw "Setup exited $($p.ExitCode). $(Get-Content $log -Raw -ErrorAction SilentlyContinue)" }
}
$setupArgs = @("/DIR=`"$root`"", "/TASKNAME=$taskName", "/PORT=$port", '/TASKS=""')
$uninstall = "$root\tools\unins000.exe"
try {
    $installers = @{}
    foreach ($version in '1.2.3', '1.2.4') {
        $out = "$($temp.FullName)\payload $version"
        dotnet publish "$PSScriptRoot\..\src\CLI" -c Release -r win-x64 --self-contained -p:Version=$version -o $out
        if ($LASTEXITCODE) { throw 'Publish failed' }
        $zip = "$($temp.FullName)\$version.zip"
        Compress-Archive "$out\*" $zip
        & $Iscc /Q "/DAppVersion=$version" "/DZipPath=$zip" "/DOutDir=$($temp.FullName)\setup" "$PSScriptRoot\..\installer\HidStatusBridge.iss"
        if ($LASTEXITCODE) { throw 'Inno Setup compile failed' }
        $installers[$version] = "$($temp.FullName)\setup\HidStatusBridge-$version-win-x64-setup.exe"
    }

    Invoke-Setup $installers['1.2.3'] $setupArgs
    $link = Get-Item "$root\current"
    Assert ($link.LinkType -eq 'Junction' -and $link.LinkTarget -eq "$root\versions\1.2.3") 'current must point to 1.2.3'
    $config = "$root\config\bridge.json"
    $json = Get-Content $config -Raw | ConvertFrom-Json
    Assert ($json.server.port -eq $port -and $json.server.bindAddress -eq '127.0.0.1' -and @($json.deviceIds).Count -eq 0) 'Unexpected default config'
    Assert (!(Get-Process hidstatus, hidstatus-background -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$root\*" })) 'Setup must not start the bridge when the task is not selected'
    $plan = Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -eq $taskName
    Assert ($plan) 'Task was not registered'
    $logon = @($plan.Triggers) | Where-Object { $_.CimClass.CimClassName -match 'Logon' }
    $timer = @($plan.Triggers) | Where-Object { $_.CimClass.CimClassName -match 'Time' }
    Assert ($plan.Actions.Execute -eq "$root\current\hidstatus-background.exe" -and
        $plan.Actions.Arguments -eq ('serve --wait-for-address --watchdog --config "' + $config + '"') -and
        $plan.Settings.MultipleInstances -eq 'IgnoreNew' -and
        $plan.Principal.RunLevel -eq 'Limited' -and $plan.Principal.LogonType -eq 'Interactive' -and
        @($plan.Triggers).Count -eq 2 -and $logon -and $timer -and $timer.Repetition.Interval -eq 'PT5M') 'Unexpected task definition'
    Assert ($plan.State -ne 'Running') 'The test task must not be running'

    # Settings and identity must survive an upgrade untouched.
    New-Item -ItemType Directory "$root\identity", "$root\config\overrides" -Force | Out-Null
    'preserve' | Set-Content "$root\identity\sentinel"
    '{"server":{"bindAddress":"127.0.0.1","port":8798},"deviceIds":[],"templateDirectory":"./overrides"}' | Set-Content $config
    $hash = (Get-FileHash $config).Hash

    Invoke-Setup $installers['1.2.4'] $setupArgs
    Assert ((Get-Item "$root\current").LinkTarget -eq "$root\versions\1.2.4") 'current must point to 1.2.4 after upgrade'
    Assert ((Test-Path "$root\versions\1.2.3\hidstatus.exe") -and (Test-Path "$root\versions\1.2.4\hidstatus.exe")) 'Previous version must be kept for rollback'
    Assert ((Get-FileHash $config).Hash -eq $hash -and (Get-Content "$root\identity\sentinel") -eq 'preserve') 'Config or identity changed'
    Assert (@(Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -eq $taskName).Count -eq 1) 'Expected one task after upgrade'
    Assert ((& "$root\current\hidstatus.exe" version) -eq '1.2.4') 'Upgrade did not install 1.2.4'
    # Same version again must be harmless.
    Invoke-Setup $installers['1.2.4'] $setupArgs
    Assert ((Get-Item "$root\current").LinkTarget -eq "$root\versions\1.2.4") 'Reinstall changed current'

    # Run the installed build in an isolated profile on a separate loopback port. Nothing is selected.
    $env:HIDSTATUS_HOME = Join-Path $temp.FullName 'home'
    try {
        $server = Start-Process "$root\current\hidstatus.exe" -ArgumentList "serve --port 8799" -WindowStyle Hidden -PassThru
        Wait-For { try { (Invoke-RestMethod http://127.0.0.1:8799/devices).Count -eq 0 } catch { $false } } 'Installed bridge did not answer'
    } finally {
        Remove-Item Env:HIDSTATUS_HOME
        if ($server) { Stop-Process $server -Force -ErrorAction SilentlyContinue; $server.WaitForExit() }
    }

    # Uninstall removes the task and program files but keeps settings and identity.
    Start-Process $uninstall -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
    Wait-For { !(Test-Path "$root\versions") -and !(Test-Path $uninstall) } 'Uninstall did not finish'
    Assert (!(Get-ScheduledTask -TaskPath '\' -ErrorAction SilentlyContinue | Where-Object TaskName -eq $taskName)) 'Task was not removed'
    Assert (!(Test-Path "$root\current")) 'current junction was not removed'
    Assert ((Test-Path $config) -and (Test-Path "$root\identity\sentinel")) 'Uninstall removed settings or identity'

    # Reinstall over the kept settings, then uninstall with the purge option.
    Invoke-Setup $installers['1.2.3'] $setupArgs
    Assert ((Get-FileHash $config).Hash -eq $hash) 'Reinstall replaced existing settings'
    Start-Process $uninstall -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/PURGEDATA' -Wait
    Wait-For { !(Test-Path "$root\versions") -and !(Test-Path "$root\config") } 'Purge did not finish'
    Assert (!(Test-Path "$root\identity")) 'Purge left identity'
    Assert (!(Get-ScheduledTask -TaskPath '\' -ErrorAction SilentlyContinue | Where-Object TaskName -eq $taskName)) 'Task remained after purge'
    # A failed install must exit non-zero and leave nothing registered.
    $bad = Start-Process $installers['1.2.4'] -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$root`"", '/TASKNAME=NotOurs', "/PORT=$port", '/TASKS=""' -Wait -PassThru
    Assert ($bad.ExitCode -ne 0 -and !(Test-Path "$root\current")) 'A rejected task name must fail the install'
    Write-Output 'Installer checks passed.'
}
catch {
    Get-ChildItem "$root\tools\*.log" -ErrorAction SilentlyContinue | ForEach-Object { Write-Output "--- $($_.Name)"; Get-Content $_ }
    throw
}
finally {
    # Only ever remove the test task.
    if ($taskName -ne 'HidStatusBridge') {
        Get-ScheduledTask -TaskPath '\' -ErrorAction SilentlyContinue | Where-Object TaskName -eq $taskName |
            ForEach-Object { Stop-ScheduledTask -InputObject $_ -ErrorAction SilentlyContinue; Unregister-ScheduledTask -InputObject $_ -Confirm:$false }
    }
    # Remove junctions without following them, then the folder.
    foreach ($link in Get-ChildItem $root -Force -Directory -ErrorAction SilentlyContinue | Where-Object LinkType -eq 'Junction') {
        [IO.Directory]::Delete($link.FullName, $false)
    }
    Remove-Item $temp.FullName -Recurse -Force -ErrorAction SilentlyContinue
}
