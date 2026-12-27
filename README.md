# HidStatusBridge

[![CI](https://github.com/JeffSteinbok/hid-status-bridge/actions/workflows/ci.yml/badge.svg)](https://github.com/JeffSteinbok/hid-status-bridge/actions/workflows/ci.yml) [![Latest release](https://img.shields.io/github/v/release/JeffSteinbok/hid-status-bridge?display_name=tag)](https://github.com/JeffSteinbok/hid-status-bridge/releases)

**Read USB HID status from a local REST endpoint.** Connect a UPS to a Windows machine, run `hidstatus serve`, and poll `/status` for battery charge, runtime, voltage and measured power. No vendor service or cloud account required.

[Quickstart](#quickstart) · [Device templates](templates) · [Configuration](docs/reference.md) · [Report a model](https://github.com/JeffSteinbok/hid-status-bridge/issues/new/choose) · [Releases](https://github.com/JeffSteinbok/hid-status-bridge/releases)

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
.\hidstatus.exe serve
```

Check the installed build with `.\hidstatus.exe version`. The published Windows ZIP contains the executable, schemas and bundled templates; it does not include or require a cloud account.

Alternatively, when a Windows x64 ZIP is available under [Releases](https://github.com/JeffSteinbok/hid-status-bridge/releases), extract **the entire archive** and run the last two commands there. The self-contained ZIP includes the runtime, schemas and catalog.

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

An empty array means no interface matched a template. Check `/devices` and follow the [mapping guide](docs/mapping.md). Press Ctrl+C to stop the server.

## Compatibility

| Device or platform | Status |
| --- | --- |
| [CyberPower CP1500PFCLCDa](templates/cyberpower-cp1500pfclcda.json) | **First verified device** · `0x0764:0x0601` · Power Device page `0x84` |
| Windows | HID enumeration, read-only feature reports, console and service hosting |
| macOS | Adapter stub only; no device access yet |
| Linux | Offline validation and shared tests only |

USB IDs can be shared across models. Compare readings with the device display before relying on them. **If another model works, [please report it](https://github.com/JeffSteinbok/hid-status-bridge/issues/new/choose)** with the model name and sanitized evidence. This is a monitor, not a UPS shutdown controller.

## Configuration

Save as `bridge.yaml` and run `.\hidstatus.exe serve --config bridge.yaml`:

```yaml
server:
  bindAddress: "127.0.0.1"
  port: 8765
```

The API is unauthenticated. Keep it on loopback unless you have set up network isolation and an authenticated TLS proxy.

## Guides

- [REST, CLI, JSON/YAML settings, Windows service and privacy](docs/reference.md)
- [Inspect features, author templates and interpret the CyberPower mapping](docs/mapping.md)
- [Contribute a model, run checks, extend macOS or prepare a release](CONTRIBUTING.md)
- [Schemas](schemas) · [Fixtures](fixtures) · [Issues](https://github.com/JeffSteinbok/hid-status-bridge/issues)
