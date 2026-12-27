# Running HidStatusBridge

`hidstatus --help` lists commands. Use `version` to print the three-part release version, `list` for inventory, `dump` for [masked diagnostics](mapping.md), and `validate [directory]` for offline catalog validation. `serve` loads the bundled catalog and per-user overrides once at startup.

## REST

| GET route | Successful response |
| --- | --- |
| `/` | Responsive dashboard with manual refresh and 30-second polling while visible. Uses local assets only. |
| `/devices` | Selected interfaces only. Indexes are local to this response. Use CLI `list` for dump indexes. |
| `/status` | Array of [normalized status objects](../schemas/status.schema.json), one per selected interface. No match gives `[]`. |
| `/v1/snapshot` | [Versioned discovery and readings](snapshot.md) for one shared Home Assistant poll. |

Each status contains `vendor`, `model`, `vid`, `pid`, a dictionary of numeric or boolean `attributes`, and the names of `unavailable` fields. Missing, short or mismatched reports do **not** become zero readings. Model names come from the template, not a device identity check. On this legacy route, multiple identical units have no persistent identifier or guaranteed ordering.

Reads are synchronous hardware queries on demand. Avoid tight polling; start with one request every 30 seconds. A concurrent status request can return 429; back off and retry. A failed discovery can return 500. There is no report-writing, raw report endpoint, authentication or built-in TLS.

## Select devices

**Upgrading:** Stop the previous host before editing its configuration. Preserve the same Windows account and `%LOCALAPPDATA%\HidStatusBridge\identity` directory (see [Upgrade](../README.md#upgrade)). A missing config, a legacy file without `deviceIds`, or an empty array shares nothing. Restart after editing. Remove an ID and restart to revoke access. Clear previously exported data separately in downstream clients.

1. Run `.\hidstatus.exe choices` locally as the serving user. Use `choices --config bridge.yaml` if the file specifies a custom catalog. For full local discovery use `list`. Neither command reads telemetry.
2. Copy each desired `deviceId` into the top-level array. Keep IDs private. The following example uses an invented UPS ID. The [install guide](../README.md#install) shows a JSON file. YAML takes the same keys.
3. Start `.\hidstatus.exe serve --config bridge.json` and verify `/devices` before enabling clients. Use the matching filename for YAML. For a service, perform selection under its account first.

Every ID must be a unique string of exactly 32 lowercase hexadecimal characters. Quote IDs in YAML. Invalid selections stop startup. Unknown or disconnected IDs match nothing. Units with missing or ambiguous serials show `deviceId: null` in local choices and cannot be shared. Matching reads identity metadata locally before any feature reads. The bridge never selects by model, enumeration order or USB port. Only use hardware with truthful unique serials. See [identity limitations](snapshot.md).

## Settings

Pass `--config` explicitly. `.json`, `.yml` and `.yaml` follow the same [configuration schema](../schemas/config.schema.json) with case-sensitive keys. For example:

```json
{
  "server": { "bindAddress": "127.0.0.1", "port": 8765 },
  "deviceIds": ["0123456789abcdef0123456789abcdef"]
}
```

| Key | Environment | CLI | Default |
| --- | --- | --- | --- |
| `deviceIds` | none | none | `[]` |
| `server.bindAddress` | `HIDSTATUS_SERVER_BINDADDRESS` | `--bind` | `127.0.0.1` |
| `server.port` | `HIDSTATUS_SERVER_PORT` | `--port` | `8765` |
| `server.allowedHosts` | none | none | `[]` |
| `templateDirectory` | `HIDSTATUS_TEMPLATEDIRECTORY` | `--templates` | Per-user templates |

To use a separate local catalog, add `templateDirectory: ./local` alongside `server` in YAML. The directory must exist. Relative paths in the file resolve beside that file. CLI and environment paths resolve from the working directory. This replaces the user layer for `serve` and `choices`. Bundled mappings remain available. Use `validate ./local` to check your files. Standalone `dump` uses the default user layer.

CLI overrides environment, then file, then defaults. Use an IP literal (not a hostname or URL) and an integer port from 1 to 65535. For example, `hidstatus serve --config bridge.yaml --bind ::1 --port 9123` listens on IPv6 loopback. Wildcards like `0.0.0.0` expose device inventory and status to other machines; use loopback behind an authenticated reverse proxy instead.

**Host header check:** The server answers `421 Misdirected Request` unless the request's `Host` is an IP literal, `localhost`, or a name listed in `server.allowedHosts` (names only, no port or scheme, case-insensitive). This blocks DNS rebinding from web pages. If a client such as Home Assistant reaches the bridge by a DNS name, for example `http://bridge.example:8765`, add it: `"server": { "allowedHosts": ["bridge.example"] }`.

For hidden startup under your own account, see [Windows sign-in launcher](windows-launcher.md).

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

Structured JSON events go to stderr and `%APPDATA%\HidStatusBridge\logs` on Windows. Files roll daily or at approximately 1 MiB, retaining seven files. Logging accepts port, loopback flag, report ID and exception type, never device paths, raw payloads or exception text. Local configuration errors may name a field or template file on stderr; review before sharing. Set an absolute `HIDSTATUS_HOME` to relocate per-user `logs`, `templates` and `identity` for an isolated instance. Keep configuration, logs and captures out of Git. Use only synthetic observations in public examples.

## Isolated instances

Windows resolves per-user folders through system APIs and ignores `LOCALAPPDATA` or `APPDATA` overrides in the environment, so `HIDSTATUS_HOME` is the supported way to give an instance its own identity, templates and logs. See [Development](../DEVELOPMENT.md#run-an-isolated-instance).
