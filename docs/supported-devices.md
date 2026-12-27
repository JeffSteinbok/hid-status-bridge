# Supported devices

These devices have bundled templates and have been verified against real hardware. For operating system support, see the [OS compatibility table](../README.md#operating-systems).

`hidstatus list` discovers any HID interface, but readings are decoded only for devices with a template. The bridge selects a template by VID, PID and usage page. Other models can share those IDs and encode readings differently, so don't assume a match.

## CyberPower CP1500PFCLCDa

| | |
| --- | --- |
| Type | UPS |
| USB VID:PID | `0x0764:0x0601` |
| HID usage page | Power Device `0x84` (132) |
| Template | [`cyberpower-cp1500pfclcda.json`](../templates/cyberpower-cp1500pfclcda.json) |

Verified capabilities:

- Battery charge and runtime
- AC power, charging, battery-full and below-capacity flags
- Input and output voltage
- Load percentage
- Nominal watts and measured output watts

## Elgato Stream Deck MK.2

| | |
| --- | --- |
| Type | Stream Deck |
| USB VID:PID | `0x0FD9:0x0080` |
| HID usage page | Consumer `0x0C` (12), usage 1 |
| Template | [`elgato-stream-deck-mk2.json`](../templates/elgato-stream-deck-mk2.json) |

Verified capabilities:

- Key layout (3 × 5) and key image size (72 × 72 px)
- Display size (480 × 272 px)
- Configured sleep timeout (disabled during testing)

## Add a device

[Request support or report a match](https://github.com/JeffSteinbok/hid-status-bridge/issues/new?template=model.yml), then follow the [mapping guide](mapping.md) and [contribution instructions](../CONTRIBUTING.md). Share only sanitized evidence.
