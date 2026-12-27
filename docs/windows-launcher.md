# Start HidStatusBridge at Windows sign-in

Extract the entire Windows ZIP to a private, stable local folder. Leave
`StartHidStatusBridge.vbs` beside `hidstatus.exe`. The launcher requires
Windows Script Host with VBScript enabled. It makes no Startup, service or firewall
changes. If scripts are disabled, use the [foreground CLI](reference.md).

## Configure and test

1. Place exactly one of `bridge.yaml`, `bridge.yml` or `bridge.json` beside the executable.
   Follow [device selection](reference.md#select-devices) under the account that will
   sign in. Only explicitly selected devices are shared. Keep this file private.
2. From that folder, test `.\hidstatus.exe serve --config bridge.yaml` with your
   actual filename. Check the dashboard and selected devices, then press Ctrl+C.
   Review [environment overrides](reference.md#settings) and restrict network access
   before using a LAN address. The launcher uses the same settings as the CLI.
3. Double-click the launcher once to run hidden. It uses its own folder as the
   working directory and passes `serve --wait-for-address --config` and the filename
   to the adjacent executable. For a specific network address the bridge waits up
   to two minutes for assignment. Loopback and wildcard binds start immediately.
   A timeout fails without changing the address or trying another port.

For troubleshooting, check the [bridge logs](reference.md#logs-and-privacy).
From PowerShell, `cscript.exe //NoLogo .\StartHidStatusBridge.vbs` waits for the
bridge to exit. Check `$LASTEXITCODE` afterwards. Code 2 means missing executable,
3 means missing or conflicting configuration files, and 1 indicates a launch or
bridge error. Stop any existing instance before testing again.

## Opt in to Startup

Press Win+R, enter `shell:startup` and create **one shortcut** to the extracted
`StartHidStatusBridge.vbs`. Check for older launchers first to avoid duplicate
listeners. Moving the shortcut out of Startup disables future launches without
stopping the current instance. To stop it, use Task Manager's Details tab and
verify the executable path and command line before ending the matching `hidstatus.exe`.

## Upgrade or roll back

Extract each release to a separate folder. Save the old shortcut and configuration
outside Startup. Keep the same account and [identity directory](snapshot.md).
Copy the configuration and any relative template overrides into the new folder.
Stop the old instance, test the new one, then retarget the single shortcut to the
new launcher. To roll back, stop the new instance, restore the old shortcut and
configuration, and start the old version once. Verify device selection after either change.
