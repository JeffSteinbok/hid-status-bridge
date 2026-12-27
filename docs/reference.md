# Running HidStatusBridge

`hidstatus --help` lists commands. Use `version` to print the three-part release version, `list` for inventory, `dump` for [masked diagnostics](mapping.md), and `validate [directory]` for offline catalog validation. `serve` loads the bundled catalog and per-user overrides once at startup.

## REST

| GET route | Successful response |
| --- | --- |
| `/` | Responsive dashboard with manual refresh and 30-second polling while visible. Uses local assets only. |
| `/devices` | Array of interface metadata, including unmatched interfaces. Protected collections can have null usage/length and an empty feature list. |
| `/status` | Array of [normalized status objects](../schemas/status.schema.json), one per matching interface. No match gives `[]`. |
| `/v1/snapshot` | [Versioned discovery and readings](snapshot.md) for one shared Home Assistant poll. |

Each status contains `vendor`, `model`, `vid`, `pid`, a dictionary of numeric or boolean `attributes`, and the names of `unavailable` fields. Missing, short or mismatched reports do **not** become zero readings. See the [full example](../fixtures/status.json). Model names come from the template, not a device identity check. On this legacy route, multiple identical units have no persistent identifier or guaranteed ordering.

Reads are synchronous hardware queries on demand. Avoid tight polling; start with one request every 30 seconds. A concurrent status request can return 429; back off and retry. A failed discovery can return 500. There is no report-writing, raw report endpoint, authentication or built-in TLS.

## Settings

Pass `--config` explicitly. `.json`, `.yml` and `.yaml` follow the same [configuration schema](../schemas/config.schema.json) with case-sensitive keys. For example:

```json
{ "server": { "bindAddress": "127.0.0.1", "port": 8765 } }
```

| Key | Environment | CLI | Default |
| --- | --- | --- | --- |
| `server.bindAddress` | `HIDSTATUS_SERVER_BINDADDRESS` | `--bind` | `127.0.0.1` |
| `server.port` | `HIDSTATUS_SERVER_PORT` | `--port` | `8765` |
| `templateDirectory` | `HIDSTATUS_TEMPLATEDIRECTORY` | `--templates` | Per-user templates |

To use a separate local catalog, add `templateDirectory: ./local` alongside `server` in YAML. The directory must exist. Relative paths in the file resolve beside that file. CLI and environment paths resolve from the working directory. This replaces the user layer for `serve` only. Bundled mappings remain available. Use `validate ./local` to check your files. Standalone `dump` uses the default user layer.

CLI overrides environment, then file, then defaults. Use an IP literal (not a hostname or URL) and an integer port from 1 to 65535. For example, `hidstatus serve --config bridge.yaml --bind ::1 --port 9123` listens on IPv6 loopback. Wildcards like `0.0.0.0` expose device inventory and status to other machines; use loopback behind an authenticated reverse proxy instead.

## Windows service

First verify `serve` interactively. Place the published folder and config in a stable, administrator-controlled location. In an elevated PowerShell session in that folder, with `bridge.yaml` alongside the executable:

```powershell
$exe = (Resolve-Path .\hidstatus.exe).Path
$config = (Resolve-Path .\bridge.yaml).Path
$command = '"{0}" serve --config "{1}"' -f $exe, $config
New-Service -Name HidStatusBridge -BinaryPathName $command -StartupType Manual -Credential (Get-Credential)
Start-Service HidStatusBridge
```

Use a dedicated account with service logon rights, read access to the installation and HID device, and write access to its own log folder. Its profile determines the override and log directories, not the interactive user's. To remove, run `Stop-Service HidStatusBridge` then `sc.exe delete HidStatusBridge`. The service lifetime is selected by the Windows adapter when launched by the service manager.

## Logs and privacy

Structured JSON events go to stderr and `%APPDATA%\HidStatusBridge\logs` on Windows. Files roll daily or at approximately 1 MiB, retaining seven files. Logging accepts port, loopback flag, report ID and exception type, never device paths, raw payloads or exception text. Local configuration errors may name a field or template file on stderr; review before sharing. Keep configuration, logs and captures out of Git. Use only synthetic observations in public fixtures.
