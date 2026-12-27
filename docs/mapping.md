# From a device to a template

1. Run `hidstatus list` on Windows. Find the VID/PID, decimal usage page, usage, maximum feature length and advertised `featureIds`. `interfaceIndex` is temporary: check it again after a reconnect or inventory change. Never probe keyboards, authentication devices or unrelated interfaces.
2. On your own status device, choose a known numeric feature. For example, if your device is interface 2, `hidstatus dump 2 8` reads feature `0x08` once. Both arguments are decimal. Byte zero is the ID. The CLI prints two-digit hex for mapped positions and `**` elsewhere. With no template only the ID is visible.
3. To inspect **one** additional numeric byte locally, use `hidstatus dump 2 8 --offset 1`. This can reveal sensitive content; do not sample string, serial or identity reports. Never post the capture. Compare readings at two known states using the display or manual. Do not interrupt power to critical equipment.
4. Start with the [bundled templates](../templates). Create `%APPDATA%\HidStatusBridge\templates` and save your own `.json` file there. Nothing writes to this directory automatically. Run `hidstatus validate "$env:APPDATA\HidStatusBridge\templates"` and [select the device](reference.md#select-devices) before restarting the host.

The directory is `HidStatusBridge/templates` beneath .NET's `ApplicationData` folder, or `templates` directly under an absolute `HIDSTATUS_HOME` when that variable is set. A user entry replaces the **whole** matching bundled entry by `(vid, pid, usagePage)`; duplicates in one layer fail. Do not mix different devices sharing that tuple. `validate` with no argument checks the shipped catalog, not user overrides.

## Format

Use `0x` plus four uppercase hex digits for VID and PID, a decimal usage page, and public vendor/model names. Each `reports` key is a lower-camel-case attribute with units in its name where appropriate. Feature IDs are 0–255. Payload offsets start at 1. Supported types are `u8`, `u16le` (two little-endian bytes), `i32le` (four signed little-endian bytes), and `bit` (also requires `bit` 0–7, least significant first). Optional `lengthPrefixed: true` requires the byte immediately before the field to equal its width in bytes (offset must be at least 2). Optional `minimum` sets an inclusive lower bound. A failed check marks that field unavailable. The bridge reads feature reports only: it has no input streaming, scaling rules or writes.

The [template schema](../schemas/template.schema.json) references the [report map](../schemas/report-map.schema.json). The CLI registers both locally; no schema download is needed. A minimal template:

```json
{
  "vendor": "Example",
  "model": "Meter",
  "vid": "0x1234",
  "pid": "0x0001",
  "usagePage": 132,
  "reports": { "loadPercent": { "id": 19, "offset": 1, "type": "u8" } }
}
```

Only share [sanitized evidence](../CONTRIBUTING.md), including when reporting that another model works.
