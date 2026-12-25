# Manual trade strategy settings

In the Android Validator, open **Settings → Strategy**. The editable **Default EUR/USD** starts with the standard Validator rules. Use one of three custom slots for alternatives. Viewing a slot loads its saved title and JSON into the editor. Edit the title or rules, then tap **Preview edits or import** and **Confirm save and activate**. Titles are local to each slot. The selector and trade screen show the saved title.

**Activate saved strategy** switches to the viewed slot’s saved rules. **Reset to standard rules and activate** restores the selected slot’s rules and keeps its title. The app asks before discarding edits when switching slots, activating the saved version, or returning to the trade form. Changing the active strategy clears previous trade results and queued checks.

## JSON version 1

**Copy saved strategy JSON** copies the viewed slot’s rules. You can paste them into Investment Navigator, another AI, or a text editor. Replace the contents of the **Strategy JSON** editor with the edited JSON, preview it, and compare the saved and proposed rules. **Confirm save and activate** replaces the viewed slot and makes it active. **Cancel preview** leaves the draft in the editor and keeps the saved strategy unchanged. Titles are excluded from exported JSON and validation requests.

```json
{
  "version": 1,
  "type": "manual-trade",
  "symbol": "EURUSD",
  "maxRiskPercent": 1,
  "minRewardToRisk": 2.5
}
```

| Field | Required value |
| --- | --- |
| `version` | `1` |
| `type` | `"manual-trade"` |
| `symbol` | `"EURUSD"` |
| `maxRiskPercent` | `null` to use the hard server cap, or a number from 0.0001 to 100 with at most four decimal places and at most the server's effective cap |
| `minRewardToRisk` | `null` for no additional target-distance requirement, or a number from 0.0001 to 100 with at most four decimal places |

All five fields must appear exactly once. Imports are limited to 1,024 ASCII bytes. Unknown fields, unsupported versions and replay strategy files are rejected. Only rules and format identifiers are exported. Account equity, credentials, trade prices, slot names and history are absent from the export. Settings are saved on the device.

The server still requires a valid stop and take-profit on the correct sides of entry and a USD account. The minimum reward-to-risk compares the absolute entry-to-target distance with the absolute entry-to-stop distance multiplied by the minimum. Equality passes. The custom cap limits planned risk as a percentage of equity. It can only tighten the hard server cap. Position sizing continues to use the planned risk in USD and the stop distance. The separately saved risk default remains an input suggestion.

## API compatibility

`POST /orders/validate` accepts an optional `strategy` object in the format above. Legacy clients can omit it and receive the same validation and response shape. The existing 2 KiB request limit, rate limits, no-store response and no trade-input logging or retention apply. `GET /ready` continues to report readiness version 1 and adds `strategyVersion: 1`. The new app requires that capability before it submits a custom check. Standard checks also work with the previous server.

Check your deployment’s `/ready` for `strategyVersion: 1` and the expected risk cap before testing a custom strategy.

## Pixel checklist

1. Install the hosted tester APK and open **Settings → Strategy**. View **Custom 1**, check that its saved JSON loads, and replace it with the example above. Set the title to **London setup**. Preview and cancel once. Try viewing another slot, then choose **Keep editing** and verify the draft remains. Preview again, confirm the save, and restart the app. Check that **London setup** is active and its saved JSON loads.
2. On the trade screen, select **Buy** and enter **1.1000** entry, **1.0900** stop, **1.1250** take-profit, **10,000 USD** equity and **100 USD** planned risk. Expect **Pass**, **10,000 EUR units**, and **100 USD** estimated risk.
3. Change only the target to **1.1200**. The old result clears. Check again and expect **Fail** with the minimum reward-to-risk reason. Switch to the unchanged default and check the same trade. Expect **Pass**.
4. Copy the saved strategy back out and verify it contains only the five fields above.
