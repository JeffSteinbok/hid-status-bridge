# HidStatusBridge

[![CI](https://github.com/JeffSteinbok/hid-status-bridge/actions/workflows/ci.yml/badge.svg)](https://github.com/JeffSteinbok/hid-status-bridge/actions/workflows/ci.yml) [![Latest release](https://img.shields.io/github/v/release/JeffSteinbok/hid-status-bridge?display_name=tag)](https://github.com/JeffSteinbok/hid-status-bridge/releases)

**Read USB HID status from a local REST endpoint.** Connect a UPS to a Windows machine, [select a device](#configuration), run `hidstatus serve --config bridge.yaml`, and poll `/status` for battery charge, runtime, voltage and measured power. No vendor service or cloud account required.

[Quickstart](#quickstart) · [Compatibility](#compatibility) · [Device templates](templates) · [Configuration](docs/reference.md) · [Report a model](https://github.com/JeffSteinbok/hid-status-bridge/issues/new?template=model.yml) · [Releases](https://github.com/JeffSteinbok/hid-status-bridge/releases)

```text
USB device  ->  Windows HID adapter  ->  JSON template  ->  GET /status
                list / masked dump       feature map       normalized JSON
```

- **Discover before decoding.** List interfaces and advertised feature IDs without printing serial numbers or device paths.
- **Map a device without recompiling.** Add a per-user template, validate it, then share a synthetic test case.
- **Keep reads local.** The API defaults to `127.0.0.1:8765`. Diagnostics are CLI-only and report bytes stay out of logs.

## Quickstart

Use Windows and the [.NET 10 SDK](https://learn.microsoft.com/en-us/dotnet/core/install/windows). In PowerShell:

```powershell
git clone https://github.com/JeffSteinbok/hid-status-bridge.git
cd hid-status-bridge
dotnet publish src\CLI -c Release -o artifacts\app
cd artifacts\app
.\hidstatus.exe list
.\hidstatus.exe choices
```

Check the installed build with `.\hidstatus.exe version`. The published Windows ZIP contains the executable, schemas and bundled templates; it does not include or require a cloud account.

Alternatively, when a Windows x64 ZIP is available under [Releases](https://github.com/JeffSteinbok/hid-status-bridge/releases), extract **the entire archive** and run the last two commands there. The self-contained ZIP includes the runtime, schemas and catalog.

Copy only the desired `deviceId` into [bridge.yaml](#configuration) and start `.\hidstatus.exe serve --config bridge.yaml`. Without an explicit selection the bridge shares **no devices**, even on loopback.

Open [the dashboard](http://127.0.0.1:8765/) to see current readings. It refreshes every 30 seconds while visible. To query the same data from a second terminal, run the following commands.

```powershell
$ups = Invoke-RestMethod http://127.0.0.1:8765/status
$ups[0].attributes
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

An empty array means no selected unit is available. Check `hidstatus choices` locally and follow the [mapping guide](docs/mapping.md). Press Ctrl+C to stop the server.

## Compatibility

### Operating systems

| OS | Live HID access |
| --- | --- |
| Windows | Native Windows HID supports discovery and read-only feature reports. Run in the console or as a Windows service. |
| macOS | [Planned (#3)](https://github.com/JeffSteinbok/hid-status-bridge/issues/3). The adapter is a stub. |
| Linux | No HID adapter. Offline template validation and shared tests work. |

[CI](.github/workflows/ci.yml) builds, runs tests and validates templates on all three systems without physical devices.

### Verified devices

| Model | USB VID:PID | HID usage page | Tested on | Verified readings |
| --- | --- | --- | --- | --- |
| CyberPower CP1500PFCLCDa ([template](templates/cyberpower-cp1500pfclcda.json)) | `0x0764:0x0601` | Power Device `0x84` (132) | Windows | Battery charge, runtime, AC and battery flags, input/output voltage, load, nominal watts and measured output watts |
| Elgato Stream Deck MK.2 ([template](https://github.com/JeffSteinbok/hid-status-bridge/blob/a461e259bb39c7ec9e7df3d3264987efff987818/templates/elgato-stream-deck-mk2.json)) | `0x0FD9:0x0080` | Consumer `0x0C` (12), usage 1 | [Windows (PR #5)](https://github.com/JeffSteinbok/hid-status-bridge/pull/5) | 3 × 5 layout, 72 × 72 px key images, 480 × 272 px display and configured sleep timeout (disabled during testing) |

Stream Deck support requires a build that includes [PR #5](https://github.com/JeffSteinbok/hid-status-bridge/pull/5). Check its merge status for availability on `main`. The bridge does not read key presses or detect whether the display is asleep.

`hidstatus list` discovers interfaces even without a template. The bridge selects a template by VID, PID and usage page. Other models can share those IDs and encode readings differently. Check the [mapping](docs/mapping.md) against your device display, settings or specifications before relying on the readings.

For another model, [request support or report a match](https://github.com/JeffSteinbok/hid-status-bridge/issues/new?template=model.yml) and follow the [contribution instructions](CONTRIBUTING.md) for sharing sanitized evidence.

HidStatusBridge monitors status only. It cannot shut down a UPS.

## Configuration

For a UPS-only setup, run `.\hidstatus.exe choices` under the account that will run the bridge. Find the CyberPower row and replace the synthetic ID below with its `deviceId`. Save as `bridge.yaml` beside the executable and run `.\hidstatus.exe serve --config bridge.yaml`.

```yaml
server:
  bindAddress: "127.0.0.1"
  port: 8765
deviceIds:
  - "0123456789abcdef0123456789abcdef"
```

To share a Stream Deck too, add its own quoted ID on a second list line and restart. New devices stay private. [Upgrading or using a service account?](docs/reference.md#select-devices)

The API is unauthenticated. Keep it on loopback unless you have set up network isolation and an authenticated TLS proxy.

## Guides

- [REST, CLI, JSON/YAML settings, Windows service and privacy](docs/reference.md)
- [Inspect features, author templates and interpret the CyberPower mapping](docs/mapping.md)
- [Contribute a model, run checks, extend macOS or prepare a release](CONTRIBUTING.md)
- [Schemas](schemas) · [Fixtures](fixtures) · [Issues](https://github.com/JeffSteinbok/hid-status-bridge/issues)
