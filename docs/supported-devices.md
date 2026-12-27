# Supported devices

These devices have bundled templates and have been verified against real hardware. Readings come from HID feature reports only, and a device is shared only after you select its `deviceId` in your settings. For operating system support, see the [OS compatibility table](../README.md#operating-systems).

`hidstatus list` discovers any HID interface, but readings are decoded only for devices with a template. The bridge selects a template by VID, PID and usage page. Other models can share those IDs and encode readings differently, so don't assume a match.

| Brand | Type | Model | Identifiers (VID:PID) | Template | Notes |
| --- | --- | --- | --- | --- | --- |
| CyberPower | UPS | CP1500PFCLCDa | `0x0764:0x0601` | [`cyberpower-cp1500pfclcda.json`](../templates/cyberpower-cp1500pfclcda.json) | Power Device usage page `0x84`. Verified: battery charge and runtime; AC power, charging, battery-full and below-capacity flags; input and output voltage; load percentage; nominal and measured output watts. |
| Elgato | Stream Deck | Stream Deck MK.2 | `0x0FD9:0x0080` | [`elgato-stream-deck-mk2.json`](../templates/elgato-stream-deck-mk2.json) | Consumer usage page `0x0C`, usage 1. Verified: key layout (3 × 5) and key image size (72 × 72 px); display size (480 × 272 px); configured sleep timeout (disabled during testing). |

## Add a device

[Request support or report a match](https://github.com/JeffSteinbok/hid-status-bridge/issues/new?template=model.yml), then follow the [mapping guide](mapping.md) and [contribution instructions](../CONTRIBUTING.md). Share only sanitized evidence.
