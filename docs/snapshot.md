# Home Assistant snapshot v1

Use one GET to `/v1/snapshot` at the configured bridge base URL. The response includes discovery,
metadata and values only for [explicitly selected units](reference.md#select-devices). [JSON Schema](../schemas/snapshot-v1.schema.json)
and [synthetic response](../fixtures/snapshot-v1.json). This is a contract for an integration.
A stock REST sensor won't discover entities automatically. Keep the bridge on a trusted network
or use an authenticated proxy as described in [the server guide](reference.md).

## One poll per bridge

1. On setup, check `schemaVersion == 1` and use `bridgeId` as the config entry unique ID.
   Reject a changed bridge ID at the same address until the user confirms a new setup.
   Use one [DataUpdateCoordinator](https://developers.home-assistant.io/docs/integration_fetching_data)
   for discovery and updates. Reconcile new devices and keys on every success.
2. Wait at least `pollIntervalSeconds` (30) between polls. Each poll discovers once and queries
   each mapped report once per interface. There is no background sampler. Concurrent requests
   to either this route or `/status` share one slot. On 429 honor `Retry-After` (30 seconds)
   and add jitter. Back off on timeouts or 500. Never retry per entity.
3. `sampledAt` is UTC at scan start, shared conservatively by all values. `stale` says the scan
   already reached `expiresAt` (90 seconds later) before delivery. Keep clocks synchronized.
   Reject stale or expired data and expire retained readings even when requests stop.
   Mark entities unavailable on failed updates, absence, ambiguity, device or field
   `available: false`, or expiry. Keep registry entries for reconnects. No matches gives
   `devices: []`. A connected device is available if at least one field decoded.
4. Iterate the `fields` object even when values are missing. A failed field has `value: null`
   and retains its metadata. Use `type` and the native JSON integer or boolean directly.
   Zero and false are valid. Trigger outage automations only on an observed AC **on → off**
   transition. Missing data, startup and recovery from unavailable are not transitions.

## Identity and privacy

Use `(domain, bridgeId + ":" + deviceId)` as the device identifier. Use
`bridgeId + ":" + deviceId + ":" + fieldKey` as the entity unique ID. Keys are case-sensitive
template report names. Keep them stable across display edits. Never use position, address,
friendly name or the short display suffix. Set device manufacturer, model and name from
`manufacturer`, `model`, `suggestedName`. Use [has_entity_name](https://developers.home-assistant.io/docs/core/entity)
with the field's `entity.name`. Let HA generate its own entity IDs.

The first snapshot creates a random 32-byte key in the serving account's
`%LOCALAPPDATA%\HidStatusBridge\identity\bridge.key` on Windows. Keep this directory private,
writable and persistent. One profile represents one bridge, even across port changes.
Separate accounts get different IDs. Losing the directory resets identity and collision history.
Do not copy it between active installations. Errors loading identity fail all device routes.
The bridge and device tokens are separately scoped 128-bit truncations of HMAC-SHA256.
Device input combines the matching template tuple (`templateId`, VID:PID:decimal usage page)
and trimmed device serial. Template replacement at that tuple preserves identity. The API
does not include the serial, path, report bytes, machine name or key.

This server omits ambiguous devices. For compatibility with older hosts, skip automatic registration for `ambiguous: true` (`deviceId: null`). Missing, unreadable,
blank and all-zero serials have no stable identity. If the same token occurs twice in a scan,
both interfaces are ambiguous and a local `.ambiguous` marker keeps that token blocked even
after disconnects and restarts. Different serials survive reorder and USB port changes.
This relies on truthful unique serials. Clones presenting the same nonzero serial only at
different times cannot be distinguished. Do not use automatic assignment for such hardware.

## Entity mapping

Read properties under each field's `entity`. Null means omit the property. Use `unit` as the
native unit, `deviceClass`, `stateClass` and `category` as HA's corresponding properties.
Prefer HA's class icons. When supplied, apply `iconOn` or `iconOff` only for a known boolean
state, falling back to `icon` or HA's default. See the official
[sensor](https://developers.home-assistant.io/docs/core/entity/sensor) and
[binary sensor](https://developers.home-assistant.io/docs/core/entity/binary-sensor) guidance.

| Key | Name | Platform | Unit | Device class | State class / notes |
| --- | --- | --- | --- | --- | --- |
| batteryPercent | Battery | sensor | % | battery | measurement |
| runtimeSeconds | Remaining runtime | sensor | s | duration | measurement |
| acPowerConnected | AC power | binary_sensor | — | power | true when mains present |
| batteryCharging | Charging | binary_sensor | — | battery_charging | true while charging |
| batteryFull | Battery full | binary_sensor | — | — | state icons |
| belowCapacity | Low battery | binary_sensor | — | battery | true when low |
| inputVoltage | Input voltage | sensor | V | voltage | measurement |
| outputVoltage | Output voltage | sensor | V | voltage | measurement |
| loadPercent | Load | sensor | % | — | measurement |
| nominalWatts | Rated power | sensor | W | power | diagnostic rating, no state class |
| outputWatts | Output power | sensor | W | power | measurement, instantaneous |
| keyRows, keyColumns | Key rows, Key columns | sensor | — | — | diagnostic counts |
| keyWidthPixels, keyHeightPixels | Key width, Key height | sensor | px | — | diagnostic |
| lcdWidthPixels, lcdHeightPixels | LCD width, LCD height | sensor | px | — | diagnostic |
| sleepTimeoutSeconds | Sleep timeout | sensor | s | duration | diagnostic setting, zero disables sleep |

The first eleven rows describe the CyberPower CP1500PFCLCDa. For estimated kWh use HA's
[Integral helper](https://www.home-assistant.io/integrations/integration/) on **Output power**
with prefix `k` and time `h`. Gaps and sampling affect accuracy. The bridge has no energy
counter. Keep Rated power out of the integral. The last four rows describe Stream Deck MK.2
keys when a matching template is installed. These have no state class. Respect
`zeroMeansDisabled` on the configured timeout while preserving the numeric value.

## Custom templates

Existing templates need no edits. A matching key and type use the table. Other bits become
generic binary sensors and other numbers become unitless sensors, without statistics.
Use `kind: "generic"` to opt out of a reserved meaning. Optional top-level `entities`
hints can reuse any table key as a kind, override the name or set a static MDI icon.
For example, for an integer report field named `pumpWatts`, add this property alongside `reports`.

```json
{
  "entities": {
    "pumpWatts": { "kind": "outputWatts", "name": "Pump power", "icon": "mdi:pump" }
  }
}
```

Run `hidstatus validate <directory>` before restarting. Unknown fields, incompatible kinds,
invalid icon syntax and extra properties fail validation. Names and icons are public data.
Use only trusted numeric mappings and public labels. Templates cannot run code.

## Dashboard icons

The dashboard reads only `/v1/snapshot` once per refresh. Opening it uses the same
profile key and identity handling as any other snapshot request. Each field's resolved
`entity` supplies its label, unit and icon semantics, including for custom field keys.
Leave `icon` unset on standard measurements so Home Assistant can choose class icons
and the dashboard can show battery level and AC connection state.

For a custom load reading, use `"rackLoad": {"kind":"loadPercent","name":"Rack load","icon":"mdi:gauge"}`
inside `entities`. A static hint replaces the kind's icon and clears its on/off hints.
The dashboard tries the current boolean state's hint first, then the static hint.
It draws a small local set of SVGs, including the bundled templates' gauge, table,
dimension and monitor symbols. Other valid MDI names remain in the API and fall back
to a class or generic symbol on the page. No icon library or network lookup is needed.
Missing readings always show “Unavailable” with a separate symbol.
