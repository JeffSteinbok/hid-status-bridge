# Development

This page is for building and testing HidStatusBridge itself. To install a release, see the [README](README.md#install).

## Build from source

Install the [.NET 10 SDK](https://learn.microsoft.com/en-us/dotnet/core/install/windows) and run these commands in PowerShell from the repository root on Windows.

```powershell
dotnet publish src\CLI -c Release -o artifacts\app
Set-Location artifacts\app
.\hidstatus.exe choices
```

Then continue with [selecting devices and saving settings](README.md#install). A plain `dotnet publish` build does not include the Windows-only helper scripts. To produce the same layout as a release ZIP, add `-r win-x64 --self-contained`.

## Run the checks

[CONTRIBUTING](CONTRIBUTING.md#contributing) lists the build, test, validation and secret-scan commands that CI runs. On Windows, `tests\WindowsPackage.ps1` also publishes two throwaway versions, then checks staging, the junction switch, rollback, the task preview and backups in a temporary folder. It never registers a task or enumerates HID devices.

## Run an isolated instance

Windows resolves per-user folders through system APIs and ignores `LOCALAPPDATA` or `APPDATA` overrides in the environment. Set an absolute `HIDSTATUS_HOME` to give a test instance its own identity, templates and logs, and use a loopback port that nothing else uses.

```powershell
$env:HIDSTATUS_HOME = Join-Path $env:TEMP 'hidstatus-test'
.\hidstatus.exe serve --port 8799
```

An empty selection exposes nothing, so this is safe next to a real bridge. Use `HidStatusBridge-<name>` as the task name when trying `Manage-HidStatusBridge.ps1` so a test never replaces the real task, and use a temporary `-Root`.

## Shared development instances

Only one agent or person should restart a shared development instance at a time. Stop it by listening port and executable path, not by a saved PID file, which goes stale. A real installation may bind a specific LAN address instead of loopback, so health checks must use the exact address and port from its configuration.

## Releases

Bump the version in a PR with `scripts/release.ps1`, merge it and a draft release with the Windows ZIP and its `.sha256` appears. Review the draft, write the notes and press Publish. Nothing publishes automatically. See [CONTRIBUTING](CONTRIBUTING.md#releases) for details.
