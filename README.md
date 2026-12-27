# HidStatusBridge

> [!TIP]
> ## Help us support more HID devices
> Have a device you can test? Follow the [mapping guide](docs/mapping.md) and share your tested template in a pull request. If you don't have a template yet, [tell us which model you can test](https://github.com/JeffSteinbok/hid-status-bridge/issues/new?template=model.yml).

[![CI](https://github.com/JeffSteinbok/hid-status-bridge/actions/workflows/ci.yml/badge.svg)](https://github.com/JeffSteinbok/hid-status-bridge/actions/workflows/ci.yml) [![Latest release](https://img.shields.io/github/v/release/JeffSteinbok/hid-status-bridge?display_name=tag)](https://github.com/JeffSteinbok/hid-status-bridge/releases/latest) [![Home Assistant integration](https://img.shields.io/badge/Home_Assistant-Integration-0077B6?logo=homeassistant&logoColor=white)](https://github.com/JeffSteinbok/hass-hid-status-bridge)

**Read USB HID status from a local REST endpoint.** Connect a UPS or Stream Deck to a Windows PC and choose which devices to share. Check readings in the dashboard or request normalized JSON from the API. No vendor service or cloud account required.

[Quickstart](#quickstart) · [Compatibility](#compatibility) · [Device templates](templates) · [Configuration](#configuration) · [Latest release](https://github.com/JeffSteinbok/hid-status-bridge/releases/latest)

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

- **Discover before decoding.** List interfaces and advertised feature IDs without printing serial numbers or device paths.
- **Map a device without recompiling.** Add a per-user template, validate it, then share a synthetic test case.
- **Keep reads local.** The API defaults to `127.0.0.1:8765`. Diagnostics are CLI-only and report bytes stay out of logs.

## Quickstart

### Install on Windows x64

Download **`hidstatus-win-x64.zip`** from **Assets** on the [latest GitHub release](https://github.com/JeffSteinbok/hid-status-bridge/releases/latest). Skip the **Source code** archives. The Windows ZIP includes the .NET runtime, so you don't need to install .NET or the SDK.

Extract the entire ZIP to a new folder. Keep the DLLs, `templates` and `schemas` beside `hidstatus.exe`. Connect your device and open PowerShell in that folder under the Windows account that will run the bridge.

```powershell
.\hidstatus.exe version
.\hidstatus.exe validate
.\hidstatus.exe choices
```

Check that the version matches the release and the bundled templates validate. Keep the output of `choices` private.

## Configuration

**No devices are shared by default**, even on loopback. Save the following as `bridge.yaml` beside `hidstatus.exe`. Replace the example ID with the `deviceId` from `choices` for the device you want to share. Add one quoted ID per line for additional devices. A device with a `null` ID cannot be shared. See [device selection](docs/reference.md#select-devices) for details.

```yaml
server:
  bindAddress: "127.0.0.1"
  port: 8765
deviceIds:
  - "0123456789abcdef0123456789abcdef"
```

The API is unauthenticated. Keep it on loopback unless you have set up network isolation and an authenticated TLS proxy.

### Start and verify

```powershell
.\hidstatus.exe serve --config .\bridge.yaml
```

Leave that window open. Check that [the device list](http://127.0.0.1:8765/devices) shows only the devices you selected. Open [the dashboard](http://127.0.0.1:8765/) for readings or query the API from a second PowerShell window.

```powershell
$devices = Invoke-RestMethod http://127.0.0.1:8765/status
$devices.attributes
```

Example from the [synthetic fixture](fixtures/status.json), abbreviated:

```json
{
  "batteryPercent": 90,
  "runtimeSeconds": 900,
  "acPowerConnected": true,
  "outputWatts": 320
}
```

If `/status` returns `[]`, check the USB connection and compare `bridge.yaml` with `.\hidstatus.exe choices`. For an unlisted model, see the [mapping guide](docs/mapping.md). Press Ctrl+C to stop the server. Restart after changing your selection.

## Home Assistant

The [HidStatusBridge integration](https://github.com/JeffSteinbok/hass-hid-status-bridge)
creates read-only entities for selected devices using one shared [snapshot](docs/snapshot.md)
per poll. Leave USB devices connected to the Windows PC. Follow the integration's
[installation guide](https://github.com/JeffSteinbok/hass-hid-status-bridge#install-and-configure)
and enter the bridge base URL without an endpoint path. For a separate Home Assistant
host, restrict access to that host and use a trusted private network. Keep the
configuration and snapshot IDs private.

## Start at sign-in and recover from failures

For ZIPs containing `Manage-HidStatusBridge.ps1`, follow the [Windows sign-in guide](docs/windows-launcher.md)
to stage versioned releases, keep configuration separate and run a hidden scheduled
task as your Windows user. It includes recovery for crashes and stalled scans.
Registration is opt-in. Earlier ZIPs can still use the foreground instructions above.

## Upgrade

For a managed installation, use the [junction upgrade and rollback procedure](docs/windows-launcher.md#upgrade-and-rollback).
For a portable installation, follow these steps.

1. Download `hidstatus-win-x64.zip` from the [latest release](https://github.com/JeffSteinbok/hid-status-bridge/releases/latest) and extract it into a fresh folder.
2. Stop the old server. Copy your `bridge.yaml` to the new folder. Keep the same Windows account and preserve `%LOCALAPPDATA%\HidStatusBridge\identity` so device IDs stay stable.
3. Repeat the [version, validation and device checks](#install-on-windows-x64) in the new folder. If your old configuration lacks `deviceIds`, [select devices](#configuration) before starting. [Start and verify](#start-and-verify) the new version.

## Compatibility

### Operating systems

| OS | Live HID access |
| --- | --- |
| Windows | **Supported.** Discover devices and read feature reports in the console, at sign-in or as a Windows service. |
| macOS | [Coming soon (#3)](https://github.com/JeffSteinbok/hid-status-bridge/issues/3). Live HID access is not yet available. |
| Linux | Offline template validation and shared tests only. No live HID adapter. |

### Verified devices

| Model | USB VID:PID | HID usage page | Tested on | Verified readings |
| --- | --- | --- | --- | --- |
| CyberPower CP1500PFCLCDa ([template](templates/cyberpower-cp1500pfclcda.json)) | `0x0764:0x0601` | Power Device `0x84` (132) | Windows | Battery charge, runtime, AC and battery flags, input/output voltage, load, nominal watts and measured output watts |
| Elgato Stream Deck MK.2 ([template](templates/elgato-stream-deck-mk2.json)) | `0x0FD9:0x0080` | Consumer `0x0C` (12), usage 1 | [Windows (PR #5)](https://github.com/JeffSteinbok/hid-status-bridge/pull/5) | 3 × 5 layout, 72 × 72 px key images, 480 × 272 px display and configured sleep timeout (disabled during testing) |

The bridge does not read key presses or detect whether the Stream Deck display is asleep.

`hidstatus list` discovers interfaces even without a template. The bridge selects a template by VID, PID and usage page. Other models can share those IDs and encode readings differently. Check the [mapping](docs/mapping.md) against your device display, settings or specifications before relying on the readings.

For another model, [request support or report a match](https://github.com/JeffSteinbok/hid-status-bridge/issues/new?template=model.yml) and follow the [contribution instructions](CONTRIBUTING.md) for sharing sanitized evidence.

HidStatusBridge monitors status only. It cannot shut down a UPS.

## Build from source

For development, install the [.NET 10 SDK](https://learn.microsoft.com/en-us/dotnet/core/install/windows) and run these commands in PowerShell from the repository root on Windows.

```powershell
dotnet publish src\CLI -c Release -o artifacts\app
Set-Location artifacts\app
.\hidstatus.exe choices
```

Continue with [configuration](#configuration).

## Guides

- [REST, CLI, JSON/YAML settings, Windows service and privacy](docs/reference.md)
- [Inspect features, author templates and interpret the CyberPower mapping](docs/mapping.md)
- [Contribute a model, run checks, extend macOS or prepare a release](CONTRIBUTING.md)
- [Schemas](schemas) · [Fixtures](fixtures) · [Issues](https://github.com/JeffSteinbok/hid-status-bridge/issues)
