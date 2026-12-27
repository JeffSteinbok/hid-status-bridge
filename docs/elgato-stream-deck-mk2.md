# Elgato Stream Deck MK.2

The [bundled template](../templates/elgato-stream-deck-mk2.json) reads the configured sleep timeout and display geometry. It cannot tell whether the display is currently asleep. It reads no button events or images. The bridge uses the serial locally for device selection.

## Check your device on Windows

1. Run `hidstatus list`. Look for VID `0x0FD9`, PID `0x0080`, usage page 12, usage 1 and advertised feature IDs 8 and 10. The tested interface has a maximum feature length of 32 bytes. Other Stream Deck variants can have different IDs.
2. Run `hidstatus validate`, [select the Stream Deck](reference.md#select-devices) and start `hidstatus serve --config bridge.yaml`. If the server was running during an upgrade, restart it to load the new template.
3. From a second PowerShell window, select the device by VID and PID. Other devices can appear in any order.

```powershell
$devices = Invoke-RestMethod http://127.0.0.1:8765/status
$devices | Where-Object { $_.vid -eq '0x0FD9' -and $_.pid -eq '0x0080' } |
    Select-Object attributes, unavailable | Format-List
```

Compare the timeout with the configured sleep interval in Stream Deck settings. Zero means disabled. A missing field listed in `unavailable` means the bridge could not decode it. For masked CLI diagnostics, use the current interface index from step 1 with `hidstatus dump <index> 8` or `hidstatus dump <index> 10`.

## Verified mapping

Byte 0 is the report ID. The [Classic family reference](https://docs.elgato.com/streamdeck/hid/stream-deck-classic/) identifies this PID and its display dimensions. The [main protocol](https://docs.elgato.com/streamdeck/hid/general/) defines the getters and little-endian types.

| Feature | Byte offsets | Attributes | Meaning |
| --- | --- | --- | --- |
| Get Unit Information (8) | 1, 2 | `keyRows`, `keyColumns` | 3 rows and 5 columns |
| 8 | 3–4, 5–6 | `keyWidthPixels`, `keyHeightPixels` | 72 × 72 pixels per key, unsigned 16-bit |
| 8 | 7–8, 9–10 | `lcdWidthPixels`, `lcdHeightPixels` | 480 × 272 pixels, unsigned 16-bit |
| Get Sleep Mode Duration (10) | 2–5 | `sleepTimeoutSeconds` | Signed 32-bit seconds. Byte 1 must be 4 and the duration must be nonnegative. |

On Windows, independent HID feature reads agreed with the CLI and REST results. The geometry matched Elgato’s specifications. Hardware verification covered the disabled timeout. The [synthetic reports](../fixtures/elgato-reports.json) and [expected status](../fixtures/elgato-status.json) exercise a nonzero duration larger than 16 bits. Elgato notes that firmware can vary the unit information layout. Check the dimensions before using these fields on another firmware version.
