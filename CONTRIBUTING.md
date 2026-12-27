# Contributing

Use the [required issue forms](https://github.com/JeffSteinbok/hid-status-bridge/issues/new/choose). Incomplete external reports receive a `missing-template` label until corrected.

Open a [model issue](https://github.com/JeffSteinbok/hid-status-bridge/issues/new?template=model.yml) or send a focused PR for **one model**. Include public vendor/model, VID/PID, usage page, observed units, offsets, byte order and how you cross-checked readings. If a match already exists, document compatibility instead of adding an ambiguous duplicate.

Follow the [mapping guide](docs/mapping.md). Add a JSON file under `templates/`, synthetic feature bytes and expected normalized output under `tests/fixtures/`, a decoding test, and compatibility notes. Use invented numeric readings, not raw captures. Remove serials, paths, machine names, addresses, credentials, private keys, logs and session data. Run from the repository root with .NET 10:

```sh
dotnet restore
dotnet build -c Release --no-restore -warnaserror
dotnet test -c Release --no-build
dotnet run --project src/CLI -c Release --no-build -- validate templates
git diff --check
gitleaks git --staged --redact
```

Inspect the staged diff manually too. CI validates schemas, fixtures and tests on Windows and macOS and scans Git history and the checkout. Passing CI is not hardware verification.

## Code layout

`Core` owns discovery contracts, matching, schema validation and normalization. `Hosting` owns REST, configuration and structured logs. `CLI` wires them to platform implementations. `Platform.Windows` contains HidSharp and the Windows service lifetime.

For macOS, implement `MacPlatform.Discover()` with IOHIDManager in `Platform.Mac`, returning `IHidInterface` objects. Keep native handles private, release them deterministically, report permission failures, and normalize feature bytes to exactly one leading ID (including zero). Validate against synthetic fixtures and real hardware before changing the [compatibility tables](README.md#compatibility). Do not add platform calls to Core or Hosting.

## Releases

From clean, up-to-date `main` with PowerShell 7, Git and authenticated GitHub CLI, run `.\scripts\release.ps1 -Bump patch` (or `minor` / `major`). Add `-DryRun` to preview the version without modifying Git or contacting GitHub. The script uses your existing login to create a version-only PR so normal PR checks run. Review it before merging. Merging the version PR publishes nothing. After it merges, run the **Publish release** workflow manually (Actions, Run workflow) on `main`. Tick `dry_run` first to build and validate the ZIP as a workflow artifact without creating a release. A normal run reruns CI, builds the self-contained Windows x64 ZIP, validates its contents, version and catalog, writes `hidstatus-win-x64.zip.sha256` and creates a **draft** release `vX.Y.Z` with both files. The workflow never publishes. Review the draft, verify the SHA-256, write the notes and click **Publish release** yourself. The tag is created when you publish. The archive is unsigned.

**[WinGet tracking issue](https://github.com/JeffSteinbok/hid-status-bridge/issues/2)** After the ZIP layout and release checksums stabilize, add and validate a Winget manifest and upgrade flow. No Winget package is currently provided.
