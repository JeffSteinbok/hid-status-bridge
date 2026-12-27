# HidStatusBridge

[![CI](https://github.com/JeffSteinbok/hid-status-bridge/actions/workflows/ci.yml/badge.svg)](https://github.com/JeffSteinbok/hid-status-bridge/actions/workflows/ci.yml) [![Latest release](https://img.shields.io/github/v/release/JeffSteinbok/hid-status-bridge?display_name=tag)](https://github.com/JeffSteinbok/hid-status-bridge/releases/latest) [![Home Assistant integration](https://img.shields.io/badge/Home_Assistant-Integration-0077B6?logo=homeassistant&logoColor=white)](https://github.com/JeffSteinbok/hass-hid-status-bridge)

> [!TIP]
> ## Help us support more HID devices
> Have a device you can test? Follow the [mapping guide](docs/mapping.md) and share your tested template in a pull request. If you don't have a template yet, [tell us which model you can test](https://github.com/JeffSteinbok/hid-status-bridge/issues/new?template=model.yml).

**Read USB HID status from a local REST endpoint.** Connect a UPS or Stream Deck to a Windows PC and choose which devices to share. Check readings in the dashboard or request normalized JSON from the API. No vendor service or cloud account required.

Built first for the CyberPower CP1500PFCLCDa UPS, then generalized to any device described by a JSON template. The [Home Assistant integration](https://github.com/JeffSteinbok/hass-hid-status-bridge) pairs with it through `GET /v1/snapshot`.

[Install](#install) · [Installer](#installer-recommended) · [Upgrade](#upgrade) · [Start at sign-in](#start-at-sign-in-and-recover-from-failures) · [Home Assistant](#home-assistant) · [Compatibility](#compatibility) · [Supported devices](docs/supported-devices.md) · [Development](DEVELOPMENT.md)

```mermaid
flowchart TD
    USB["USB HID device"] --> HID["Windows HID adapter"]
    HID -->|"Local diagnostics"| CLI["list / masked dump"]
    HID -->|"Selected devices"| Decode["Decode feature reports"]
    Template["JSON device template"] -->|"Field mapping"| Decode
    Decode -->|"Normalized JSON"| Status["GET /status"]
    Decode -->|"Discovery and readings"| Snapshot["GET /v1/snapshot"]
    Snapshot --> HA["Home Assistant integration"]
```

- **Read-only.** The bridge reads HID **feature reports** only. It does not read input or output reports, speak HID++, use Bluetooth or other non-HID sources, or write to a device.
- **You choose what is shared.** Nothing is exposed until you select a device by its `deviceId`.
- **Discover before decoding.** List interfaces and advertised feature IDs without printing serial numbers or device paths.
- **Map a device without recompiling.** Add a per-user template, validate it, then share a synthetic test case.
- **Keep reads local.** The API defaults to `127.0.0.1:8765`. Diagnostics are CLI-only and report bytes stay out of logs.

## Install

Windows x64 only for now. macOS is [coming soon](https://github.com/JeffSteinbok/hid-status-bridge/issues/3). The release includes the .NET runtime, so you don't need to install .NET. Choose the installer or the ZIP.

### Installer (recommended)

The installer needs no administrator rights and installs for your Windows account only. It needs [PowerShell 7.2 or newer](https://learn.microsoft.com/en-us/powershell/scripting/install/installing-powershell-on-windows) (`winget install Microsoft.PowerShell`), which it checks first.

1. Download **`HidStatusBridge-<version>-win-x64-setup.exe`** and its **`.sha256`** from **Assets** on the [latest release](https://github.com/JeffSteinbok/hid-status-bridge/releases/latest). Compare the hash with the `sha256:` digest beside the asset.

   ```powershell
   (Get-FileHash "$env:USERPROFILE\Downloads\HidStatusBridge-0.3.0-win-x64-setup.exe" -Algorithm SHA256).Hash
   ```

2. Run it. The installer and ZIP are **not code-signed**, so Windows SmartScreen may say "Windows protected your PC". Check the hash first, then choose **More info** and **Run anyway**. Never run a file whose hash differs.
3. It installs under `%LOCALAPPDATA%\HidStatusBridge` (the layout in the [sign-in guide](docs/windows-launcher.md#prepare-a-versioned-installation)): the release goes to `versions\<version>`, `current` is a junction to it, and a scheduled task named `HidStatusBridge` runs `hidstatus-background.exe serve --wait-for-address --watchdog` hidden and without elevation. The task starts 30 seconds after sign-in and repeats every five minutes to restart a missing bridge. See [recovery behavior](docs/windows-launcher.md#recovery-behavior).
4. A first install creates `config\bridge.json` on `127.0.0.1:8765` with **no devices selected**, so nothing is shared yet. Run `hidstatus.exe choices` from `%LOCALAPPDATA%\HidStatusBridge\current`, then add the `deviceId` of each device you want to share to `deviceIds` in that file, as in [ZIP steps 3 and 4](#zip-manual). Restart the task afterwards.

   ```powershell
   $root = Join-Path $env:LOCALAPPDATA HidStatusBridge
   & "$root\current\hidstatus.exe" choices
   Stop-ScheduledTask HidStatusBridge; Start-ScheduledTask HidStatusBridge
   ```

If an installed task already exists, the installer **never replaces it** (see [Upgrade](#upgrade)). It also **never changes the firewall**. The bridge listens on loopback by default, which needs no rule. If you bind a LAN address for Home Assistant on another computer, add an inbound rule yourself, limited to the trusted client and the bridge port, for example `New-NetFirewallRule` as an administrator with `-LocalPort 8765 -RemoteAddress <client> -Program "%LOCALAPPDATA%\HidStatusBridge\current\hidstatus-background.exe"`. The API is unauthenticated.

**Silent install and testing.** `HidStatusBridge-<version>-win-x64-setup.exe /VERYSILENT /TASKS=startnow` installs and starts it. `/DIR="C:\path"` chooses another folder, `/PORT=n` sets the port of a new config file and `/TASKNAME=HidStatusBridge-Test` registers a separately named task. Use all three with `/TASKS=""` to try the installer without touching a real bridge. Setup logs to `tools\install.log` in the install folder.

**Uninstall** from **Settings > Apps**, or run `%LOCALAPPDATA%\HidStatusBridge\tools\unins000.exe`. It stops and removes the task and deletes the program files. It **keeps** `config` and `identity` unless you answer Yes to the prompt (or pass `/PURGEDATA` when silent), so a reinstall finds your settings and device IDs.

### ZIP (manual)

Run these steps in PowerShell as the Windows account that will run the bridge. Each release lives in its own folder under `versions`, and your settings live outside every release, so an upgrade never touches them.

```powershell
# Set these once. Take the version from the release tag without the "v".
$version = '0.3.0'
$root    = Join-Path $env:LOCALAPPDATA HidStatusBridge
$config  = "$root\config\bridge.json"
$exe     = "$root\versions\$version\hidstatus.exe"
```

**1. Download and verify.** Download **`hidstatus-win-x64.zip`** from **Assets** on the [latest release](https://github.com/JeffSteinbok/hid-status-bridge/releases/latest). Skip the **Source code** archives. Compare the hash with the `sha256:` digest shown beside the asset. If they differ, delete the file. The ZIP is unsigned.

```powershell
$zip = "$env:USERPROFILE\Downloads\hidstatus-win-x64.zip"
(Get-FileHash $zip -Algorithm SHA256).Hash
```

**2. Extract to a new versioned folder.** Keep the DLLs, `templates` and `schemas` beside `hidstatus.exe`. Never extract over an older version.

```powershell
Expand-Archive $zip "$root\versions\$version"
& $exe version      # must print $version
& $exe validate     # must report the bundled templates as valid
```

**3. Select devices.** Connect your device, then list what the bridge can share. Keep the output private.

```powershell
& $exe choices
```

**4. Save your settings outside the release.** Copy the `deviceId` of each device you want to share into `deviceIds`, one quoted ID per line. A device with a `null` ID cannot be shared. **No devices are shared by default**, even on loopback. See [device selection](docs/reference.md#select-devices) and [settings](docs/reference.md#settings).

```powershell
New-Item -ItemType Directory "$root\config" -Force | Out-Null
@'
{
  "server": { "bindAddress": "127.0.0.1", "port": 8765 },
  "deviceIds": ["0123456789abcdef0123456789abcdef"]
}
'@ | Set-Content $config        # replace the example ID, then check it:
& $exe check-config --config $config
```

YAML works too: save the same keys as `bridge.yaml` and pass that path instead. The API is unauthenticated. Keep it on loopback unless you have set up network isolation and an authenticated TLS proxy.

**5. Run and verify.**

```powershell
& $exe serve --config $config
```

Leave that window open. In a second window, check that `/devices` lists only the devices you selected, then read them.

```powershell
Invoke-RestMethod http://127.0.0.1:8765/devices
(Invoke-RestMethod http://127.0.0.1:8765/status).attributes
```

Open the [dashboard](http://127.0.0.1:8765/) for readings. If `/status` returns `[]`, check the USB connection and compare the config with `choices`. For an unlisted model, see the [mapping guide](docs/mapping.md). Press Ctrl+C to stop. Restart after changing your selection.

**6. Optional: start at sign-in.** (The installer above does this for you.) Follow [Start at sign-in](#start-at-sign-in-and-recover-from-failures) so the bridge runs hidden and restarts after a crash.

## Start at sign-in and recover from failures

The installer already did all of this. For a ZIP install, this needs a release whose ZIP contains `Manage-HidStatusBridge.ps1` and `hidstatus-background.exe`. Releases up to v0.1.1 don't include them, so use v0.2.0 or newer, or the foreground run above. It needs PowerShell 7.2 or newer. The task runs under your own Windows account, hidden and without elevation. The helper never changes the firewall, so keep network access restricted to trusted clients.

Stop any foreground bridge first, then run these from the folder you installed in step 2. They use the variables from [Install](#install).

```powershell
$manage = "$root\versions\$version\Manage-HidStatusBridge.ps1"
& $manage -Config $config                                          # preview only, nothing registered
& $manage -Config $config -Activate $version -ExpectedCurrent none # create the current junction
& $manage -Config $config -Register                                # register task HidStatusBridge
Start-ScheduledTask -TaskName HidStatusBridge
```

- `%LOCALAPPDATA%\HidStatusBridge\current` is a junction to one version folder. The task always starts `current\hidstatus-background.exe`, so switching versions never edits the task.
- **Restart behavior.** The task starts 30 seconds after sign-in and also on a time trigger every five minutes, forever. A missing bridge starts again within five minutes. A running one is left alone. `--watchdog` exits with code 70 if a device scan stalls for two minutes, and the next trigger restarts it.
- **Stop for maintenance** with `Disable-ScheduledTask` then `Stop-ScheduledTask`. Otherwise the next trigger starts it again.

More detail, backups and a test-task procedure are in the [Windows sign-in guide](docs/windows-launcher.md).

## Upgrade

> [!IMPORTANT]
> Since v0.3.0 the server rejects requests whose `Host` header is not an IP literal, `localhost` or a name in `server.allowedHosts` (it answers `421`). If Home Assistant or another client reaches the bridge by a DNS name, add that name to `allowedHosts` in your config **before** upgrading from an older version: `"server": { "allowedHosts": ["bridge.example"] }`. Names only, no port or scheme. Clients using an IP address or `localhost` need no change. See [settings](docs/reference.md#settings).

### How upgrades and the version junction work

Every release lives in its own folder, `%LOCALAPPDATA%\HidStatusBridge\versions\<version>`. `current` is a junction (a folder link) that points at exactly one of them, and the scheduled task always starts `current\hidstatus-background.exe`. An upgrade therefore never overwrites a release: it adds a new folder, stops the task, repoints `current`, and starts the task again. Your `config` and `identity` folders sit outside every release and are never touched. The previous version stays on disk and the old link is kept as `.previous-<guid>`, so rolling back is the same switch pointed at the old version. The installer and the ZIP steps below do the same thing; the installer just does it for you.

**With the installer:** download and verify the newer `...-setup.exe` as in [Install](#installer-recommended) and run it. Choose the same folder (it is remembered). It stops the task, adds `versions\<new>` beside the old one, switches `current`, then starts the task again if it was running. Your `config`, `identity` and every earlier version stay. To roll back, use the [ZIP switch in step 5](#zip-upgrade-rollback), pointing `$old` and `$new` at the two version folders. Remove old versions with step 6 once the new one has survived a sign-in. **The installer never replaces an existing `HidStatusBridge` task.** To change a registered task's definition, uninstall and reinstall.

<a id="zip-upgrade-rollback"></a>

**With the ZIP:** do not edit the installed release. Add the new version beside it, check your existing settings against it, switch, then verify. Rolling back is the same switch in reverse.

```powershell
$old = '0.2.0'; $new = '0.3.0'      # the installed and the new version
$exe = "$root\versions\$new\hidstatus.exe"
```

1. **Download, verify and extract the new ZIP** with [steps 1 and 2 of Install](#install), using `$new` as the version.
2. **Check your settings with the new build.** Your `deviceIds` carry over. Keep the same Windows account and the `%LOCALAPPDATA%\HidStatusBridge\identity` folder so device IDs stay stable. A config without `deviceIds` shares nothing, so [select devices](#install) first.

   ```powershell
   & $exe check-config --config $config
   & $exe choices      # IDs must match the ones in your config
   ```

3. **Switch.**
   - *Foreground:* press Ctrl+C in the old window, then run `& $exe serve --config $config`.
   - *Start at sign-in:* stop the task and wait for the port to free, switch the junction, then start it.

   ```powershell
   $manage = "$root\versions\$new\Manage-HidStatusBridge.ps1"
   Disable-ScheduledTask -TaskName HidStatusBridge | Out-Null
   Stop-ScheduledTask -TaskName HidStatusBridge
   Get-NetTCPConnection -LocalPort 8765 -State Listen -ErrorAction SilentlyContinue   # must print nothing
   & $manage -Config $config -Activate $new -ExpectedCurrent $old
   Enable-ScheduledTask -TaskName HidStatusBridge | Out-Null
   Start-ScheduledTask -TaskName HidStatusBridge
   ```

4. **Verify.** `& $exe version` prints the new version, `/devices` lists only your selected devices, and `/status` shows current readings. Home Assistant picks the bridge up on its next poll.
5. **Roll back if needed.** Repeat step 3 with the versions swapped. Your settings and identity are untouched.

   ```powershell
   $manage = "$root\versions\$old\Manage-HidStatusBridge.ps1"
   Disable-ScheduledTask -TaskName HidStatusBridge | Out-Null
   Stop-ScheduledTask -TaskName HidStatusBridge
   & $manage -Config $config -Activate $old -ExpectedCurrent $new
   Enable-ScheduledTask -TaskName HidStatusBridge | Out-Null
   Start-ScheduledTask -TaskName HidStatusBridge
   ```

6. **Tidy up after the next sign-in works.** Each switch leaves the old `current` link as `.previous-<guid>` beside `versions`. Remove only the link itself, never with `-Recurse`. Delete an old version folder only when `current` does not point to it.

   ```powershell
   Get-ChildItem $root -Force -Directory -Filter '.previous-*' |
       Where-Object LinkType -eq Junction | ForEach-Object { [IO.Directory]::Delete($_.FullName, $false) }
   Remove-Item "$root\versions\$old" -Recurse
   ```

## Home Assistant

The [HidStatusBridge integration](https://github.com/JeffSteinbok/hass-hid-status-bridge) creates read-only entities for selected devices using one shared [snapshot](docs/snapshot.md) per poll. Leave USB devices connected to the Windows PC. Follow the integration's [install and upgrade guide](https://github.com/JeffSteinbok/hass-hid-status-bridge#install) and enter the bridge base URL without an endpoint path. For a separate Home Assistant host, restrict access to that host and use a trusted private network. Keep the configuration and snapshot IDs private.

## Compatibility

### Operating systems

| OS | Live HID access |
| --- | --- |
| Windows | **Supported.** Discover devices and read feature reports in the console, at sign-in or as a Windows service. |
| macOS | [Coming soon (#3)](https://github.com/JeffSteinbok/hid-status-bridge/issues/3). Live HID access is not yet available. |

### Verified devices

See [supported devices](docs/supported-devices.md) for the verified models, identifiers, capabilities and templates: CyberPower CP1500PFCLCDa and Elgato Stream Deck MK.2.

`hidstatus list` discovers interfaces even without a template. The bridge selects a template by VID, PID and usage page. Other models can share those IDs and encode readings differently. Check the [mapping](docs/mapping.md) against your device display, settings or specifications before relying on the readings.

For another model, [request support or report a match](https://github.com/JeffSteinbok/hid-status-bridge/issues/new?template=model.yml) and follow the [contribution instructions](CONTRIBUTING.md) for sharing sanitized evidence. An evaluation of read-only Logitech HID++ support is tracked in [#19](https://github.com/JeffSteinbok/hid-status-bridge/issues/19).

HidStatusBridge monitors status only. It cannot shut down a UPS.

## Guides

- [REST, CLI, JSON/YAML settings, Windows service and privacy](docs/reference.md)
- [Windows sign-in, backups and rollback](docs/windows-launcher.md)
- [Inspect features and author templates](docs/mapping.md)
- [Build from source, run checks and test an isolated instance](DEVELOPMENT.md)
- [Contribute a model or prepare a release](CONTRIBUTING.md)
- [Schemas](schemas) · [Issues](https://github.com/JeffSteinbok/hid-status-bridge/issues)
