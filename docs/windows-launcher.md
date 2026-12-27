# Windows sign-in and recovery

Use a Windows x64 release ZIP that contains `Manage-HidStatusBridge.ps1` and
`hidstatus-background.exe`. Releases up to v0.1.1 don't include them. For a short
ordered version of these steps, see [Install](../README.md#install),
[Start at sign-in](../README.md#start-at-sign-in-and-recover-from-failures) and
[Upgrade](../README.md#upgrade). The scheduled task runs under your interactive
Windows account after sign-in. It stops at sign-out. A locked session can keep
monitoring. Use [service hosting](reference.md#windows-service) with a separate
administrator-controlled installation if monitoring before login is necessary.

## Prepare a versioned installation

The [unsigned setup program](../README.md#installer-recommended) creates exactly this layout and task for you,
by running the release's own `Manage-HidStatusBridge.ps1`. The steps below do the same by hand.

Use PowerShell 7.2 or newer as the intended user without elevation. Choose a
private local NTFS folder writable only by trusted accounts. The default layout is:

```text
%LOCALAPPDATA%\HidStatusBridge\
  versions\<version>\      complete, immutable release
  current\                 junction to one version
  config\bridge.json       external user settings
  config\overrides\        optional local templates
  identity\                existing profile key and ambiguity records
```

1. Download the [release ZIP](https://github.com/JeffSteinbok/hid-status-bridge/releases/latest).
   Compare its SHA-256 with the published asset digest **before** extracting
   or executing anything. Extract to a separate temporary folder. Run the
   following from that folder. Keep it until verification and rollback are complete.
2. Stage the verified ZIP. The helper checks the checksum again, runs the candidate's
   version and catalog checks and creates a new version directory. It refuses to
   overwrite an existing version. No task, listener or junction changes at this step.
   Extracting the ZIP into `$root\versions\<version>` by hand, as in the README,
   gives the same layout. Staging adds the second checksum and catalog check.

```powershell
$manage = (Resolve-Path .\Manage-HidStatusBridge.ps1).Path
$root = Join-Path $env:LOCALAPPDATA HidStatusBridge
$zip = Read-Host 'Full path to the release ZIP'
$hash = Read-Host 'Published SHA-256 (hex only)'
& $manage -Zip $zip -Sha256 $hash
$new = Read-Host 'Staged version number'
```

3. Follow [device selection](reference.md#select-devices). Copy your private
   configuration and relative overrides together outside the release. Keep the
   same Windows account and identity directory. Back up existing settings first.
   For an existing external JSON or YAML file, point `$config` at that file
   instead. Keep using that path for every operation. Check environment overrides,
   especially if a previous launcher supplied explicit bind, port or template flags.
   The task uses configuration and the normal [settings precedence](reference.md#settings).
   No firewall changes are made. Keep LAN access restricted to trusted clients.

```powershell
$config = Join-Path $root 'config\bridge.json'
& "$root\versions\$new\hidstatus.exe" check-config --config $config
$plan = & $manage -Config $config
$plan.Actions
$plan.Triggers
$plan.Settings
```

The offline check validates configuration and templates without opening devices.
Verify the selection against local choices separately. The preview builds an
in-memory task only. Check the path and settings before proceeding.

## First cutover

Keep the old installation available for immediate recovery. Save old launchers
and shortcuts together outside Startup. Disable competing launch mechanisms and
stop only the verified old instance. Confirm the expected port is free. Run the
commands individually and stop on any error.

```powershell
& $manage -Config $config -Activate $new -ExpectedCurrent none
& $manage -Config $config -Register
Start-ScheduledTask -TaskName HidStatusBridge
```

Registration is explicit and creates a new task only. Check for one process with
the intended executable and listener. Verify current readings for only the selected
devices over two poll intervals. When Home Assistant is already polling, use its
existing updates and confirm identity continuity without adding another poller.
Keep the old installation until the next sign-in has also succeeded.

## Validate without touching a running bridge

Use a separate task name, root, configuration and loopback port. `-TaskName` accepts
`HidStatusBridge` or `HidStatusBridge-<name>`, so a test task never replaces the real one.
Use an empty `deviceIds` list unless the test needs that device. Remove the test task with
`Unregister-ScheduledTask -TaskName HidStatusBridge-Test -Confirm:$false` when finished.
Identity and logs are per-profile paths, not per-root, so a test shares the real bridge ID.

## Backups and old startup

Before any cutover, copy launchers, settings and the current version. Nothing is stopped or
changed. Each run creates a new `$root\backups\<time>-<id>` folder with a hash manifest and an
exported task, if one exists. Backups are never deleted or overwritten by the helper.

```powershell
& $manage -Config $config -Backup -Launcher "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\Old.vbs"
```

To return to the old startup, disable the task, stop the bridge, then restore. The helper
checks every saved hash first and refuses to replace a different launcher. A replaced settings
file is renamed beside the original with `.replaced-<time>`. It does not alter the task or junction.

```powershell
& $manage -Config $config -Restore "$root\backups\<folder>"
```

## Recovery behavior

- Task Scheduler runs the console-free host with limited privileges 30 seconds
  after login. It ignores duplicate starts, permits battery operation and has no
  execution deadline. The logon trigger repeats every five minutes and a separate
  time trigger also repeats every five minutes indefinitely. Together they start a
  missing instance. The logon repetition alone did not re-arm after a manual start or
  restart a killed bridge, which is why both exist. The repetition is the only restart
  mechanism that works after the bridge exits: Task Scheduler's own retry setting did
  not restart a process that exited with a non-zero code, including 70, when tested
  on Windows 11. A task registered by an earlier helper has only the logon trigger.
  Back it up, then unregister and register it again to add the time trigger. Expect a restart
  within five minutes after a crash, an exit or a stop. Disable the task before
  stopping it for maintenance, or the next repetition starts it again.
- `serve --wait-for-address` waits up to two minutes for a specific network address.
  Loopback and wildcard binds start immediately. It never substitutes another address.
- `--watchdog` arms one timer only during an active device scan on any device route.
  A two-minute stall logs an error and exits with code 70 so the task can restart.
  Idle time, unavailable readings and completed scans with no selected devices do
  not count as hangs. The watchdog adds no USB or HTTP polls. A frozen runtime
  may also freeze its timer. Monitor [snapshot freshness](snapshot.md) independently.
- Investigate persistent failures using Task Scheduler history and the
  [bridge logs](reference.md#logs-and-privacy). Disable the task while fixing
  configuration errors or port conflicts. No watchdog is enabled for ordinary
  foreground runs unless explicitly requested.

## Upgrade and rollback

Stage the next verified ZIP and check the external configuration as above.
Keep the same configuration path and task. Export the task and save the old version
number and a private configuration backup outside the installation before switching.

```powershell
$old = Split-Path (Get-Item "$root\current").LinkTarget -Leaf
Disable-ScheduledTask -TaskName HidStatusBridge
Stop-ScheduledTask -TaskName HidStatusBridge
# Confirm the task process has exited and the listener is free.
& $manage -Config $config -Activate $new -ExpectedCurrent $old
Enable-ScheduledTask -TaskName HidStatusBridge
Start-ScheduledTask -TaskName HidStatusBridge
```

Verify as for first cutover. The helper checks the old junction target and the
candidate, then renames a prepared junction into place. This is a two-step switch.
It retains the preceding junction and attempts to restore it if the second rename
fails. If interrupted with no current junction, verify the old version directory
and use `-Activate $old -ExpectedCurrent none` while the task is disabled.

For a failed upgrade, disable and stop the task again. Restore the saved configuration
and overrides if changed. Run `& $manage -Config $config -Activate $old -ExpectedCurrent $new`,
then enable, start and verify. For a failed first cutover from a portable version,
leave the task disabled and restore the original launch method and configuration.
Keep identity records intact. Never recursively clean through a junction.

Each switch leaves the old link as `$root\.previous-<guid>`. After the new version
has survived a sign-in, remove only the link itself. `Remove-Item -Recurse` could
follow it into a real version folder.

```powershell
Get-ChildItem $root -Force -Directory -Filter '.previous-*' |
    Where-Object LinkType -eq Junction | ForEach-Object { [IO.Directory]::Delete($_.FullName, $false) }
```

## Portable shortcut alternative

Without Task Scheduler, leave `StartHidStatusBridge.vbs` beside `hidstatus.exe`.
Use exactly one adjacent `bridge.yaml`, `bridge.yml` or `bridge.json`, or pass
`--config "C:\path with spaces\bridge.json"` using an absolute path without percent
tokens. Windows Script Host and VBScript must be available. A shortcut in
`shell:startup` can target `wscript.exe` with the quoted full launcher path and
optional config arguments. Use only one launch method. The launcher waits for
the hidden bridge and returns its exit code. It provides no automatic restart.
For diagnostics run it with `cscript.exe //NoLogo`. Exit 2 means a missing executable,
3 means invalid launcher arguments or missing or ambiguous configuration, and
1 signals a launch or bridge error.
