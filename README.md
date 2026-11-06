# ShipAutoExplore

**Version:** 0.1.5
**Status:** Beta — usable, looking for feedback
**Author:** RinSwift
**Game:** Captain of Industry
**Game Version:** 0.8.4–0.8.8b (verified on **0.8.8b** / Update 4.3)

---

## Overview

ShipAutoExplore is a small quality-of-life mod for Captain of Industry that automates the world-map exploration loop for your fleet ship.

When the ship is back at the home dock, fully refuelled, repaired, and crewed, the mod scans the world map for the nearest unexplored node the ship can safely visit and dispatches it automatically. If your ship has finished an exploration but is just sitting at a discovered town/resource node (vanilla doesn't always send it home until everything is explored), the mod also issues a return-home command to keep the cycle moving.

The result: turn it on, and your ship keeps exploring on its own without you having to babysit the world map.

---

## Features

- **Auto-dispatch from the home dock** — when the ship is settled (docked, refuelled, repaired, no cargo, no jobs), it's sent to the nearest viable unexplored node by roundtrip distance.
- **Auto return-home** — if the ship is parked idle at a discovered location with no path queued, the mod issues a return-home command so the next exploration cycle can begin.
- **Battle-score safety check** — by default, the ship will only auto-dispatch to nodes whose known enemy battle score is at least 10 points below the ship's. Configurable, or set to 0 to ignore enemy strength entirely.
- **Respects the game's own "can visit" gate** — uses `TravelingFleetManager.CanRequestLocationVisit()`, so all the vanilla checks (fuel, crew, HP, dock state, path reachability) still apply.
- **In-panel toggle** — a new "Auto-explore when idle" toggle is injected into the ship inspector, right under "Automatically return home". Flipping it takes effect on the next sim tick — no save reload.
- **Mod Settings tab (Alt+M)** — dedicated ShipAutoExplore panel with all options plus a **live shipyard fill** readout (stored/capacity, %, overload, dispatch-block status).
- **No save-file modifications** — controller state is in-memory; the only persistent value is the toggle, stored in the standard mod config. Safe to add to or remove from any save.

---

## Installation

### Prerequisites

- Captain of Industry **0.8.4** or newer (built and verified on **0.8.8b**)
- The mod system enabled in-game (Options → Mods & DLCs)

### Steps

1. Download the latest `ShipAutoExplore_<version>.zip` from the Releases page (or build from source — see below).
2. Locate your COI data folder:
   ```
   %APPDATA%\Captain of Industry
   ```
3. Open or create the `Mods` directory inside it.
4. Extract the zip so you have:
   ```
   Mods\ShipAutoExplore\manifest.json
   Mods\ShipAutoExplore\ShipAutoExplore.dll
   Mods\ShipAutoExplore\config.json
   Mods\ShipAutoExplore\readme.txt
   Mods\ShipAutoExplore\changelog.txt
   ```
5. Launch the game, enable the mod in **Options → Mods & DLCs**, then load your save.

### First-time activation

Auto-explore is **off by default** on each save to avoid surprise dispatches. Turn it on in either of two places — both are live, no reload needed:

- **In-game ship panel** — click your fleet ship on the world map, toggle **"Auto-explore when idle"** on. The ship will depart on the next tick.
- **Mod settings** — Options → Mods → ShipAutoExplore → set `auto_explore_enabled` to `true`.

---

## Configuration

Settings are exposed through the in-game **Mod Settings** window (HUD **M** button or **Alt+M**), with a dedicated **ShipAutoExplore** tab. Values are also in Options → Mods and stored in `config.json`:

| Variable | Default | Description |
| --- | --- | --- |
| `auto_explore_enabled` | `false` | Master toggle. Mirrors the in-panel "Auto-explore when idle" checkbox. |
| `min_battle_score_margin` | `10` | The ship's battle score must exceed a known-enemy node's score by at least this much before auto-dispatching there. Set to `0` to ignore battle score entirely. Range: 0–200. |
| `depart_with_cargo` | `false` | When `true`, the ship may auto-dispatch from home even if cargo is still aboard (e.g. shipyard storage is full and unloading is stuck). When `false`, the mod waits for an empty cargo bay. |
| `wait_for_shipyard_storage` | `true` | When `true`, the ship waits at home while the shipyard is at/above the fill limit below (same idea as the “overloaded with cargo” warning). |
| `max_shipyard_fill_percent_before_depart` | `100` | Max shipyard fill (%) allowed before auto-dispatch. Use `90` to leave headroom for return loot. |
| `min_fuel_percent_before_depart` | `95` | Minimum ship fuel tank fill (%) before auto-dispatch. |

All settings can be changed at any time from Mod Settings (**Alt+M**) and apply immediately.

Under **Departure conditions**, a live readout shows current shipyard cargo (`stored / capacity`, fill %, **overloaded** when above capacity) and whether auto-dispatch is blocked at your **Max shipyard fill before depart** limit.

---

## How It Works

ShipAutoExplore subscribes to `ISimLoopEvents.Update` (one tick = ~1/30 of a sim-second) and runs one of two short branches each tick when the toggle is on.

### Branch 1 — Ship is parked away from home

If the ship is "idle in world" (no current path, not at the home cell), the mod issues a `GoToLocationCmd` targeting the home location. This handles the case where vanilla logic decided not to auto-return because there are still unexplored nodes left, but the player hasn't manually picked the next one. A cooldown (~10 sim-seconds) prevents re-issuing the same command repeatedly.

### Branch 2 — Ship is settled at home

The mod first verifies the ship is *fully* settled, not just docked:

- At the home cell, docked, no path queued, not in battle
- Crew, HP, and dock state allow operation (`CanOperate`)
- Not currently being repaired (`!NeedsRepair`)
- Cargo bay is empty, unless `depart_with_cargo` is enabled (waits for the dock to extract by default)
- Shipyard stored cargo is below your fill limit when `wait_for_shipyard_storage` is on
- Fuel is at least `min_fuel_percent_before_depart` (default 95%) of capacity

Once settled, it scans every map location, filters down to `NotExplored` nodes, skips nodes whose **known** enemies cannot be fought (no usable weapons when `IsEnemyKnown`), drops any whose known enemy score is too high (per `min_battle_score_margin`), then drops any the game itself rejects via `CanRequestLocationVisit`. Of the survivors, it picks the one with the shortest roundtrip path and dispatches via `GoToLocationCmd`.

If no node is viable, the scan is repeated every ~10 sim-seconds, so transient blockers (waiting for refuel, waiting for cargo unload, waiting for repair) clear themselves naturally.

### Architecture

| Component | Role |
| --- | --- |
| `ShipAutoExploreMod` | `IMod` entry point. Owns `ModJsonConfig`, exposes config getters, runs zombie-controller repair on save load. |
| `ShipAutoExploreController` | `[GlobalDependency]` runtime controller. Subscribes to the sim loop and runs the per-tick logic above. Properly handles the COI "zombie deserialization" pattern so it survives save / reload. |
| `ShipAutoExploreUiInjector` | `[GlobalDependency]` UI injector. Hooks `IUnityInputMgr.ControllerActivated`, finds the `TravelingFleetInspector` MainBody column on first open, and inserts the toggle at index 1 (right below "Automatically return home"). No Harmony required. |
| `ShipAutoExploreModSettingsRegistrar` / `ShipAutoExploreModSettingsTab` | Registers the Alt+M tab (vendored CoI.AutoHelpers settings host). |
| `ShipAutoExploreShipyardStatus` | Live shipyard fill + shared departure gate math for controller and settings UI. |

---

## Logs

Game and mod logs are written to:
```
%APPDATA%\Captain of Industry\Logs\
```

The mod prefixes every log line with `ShipAutoExplore:`. Notable lines:

- `Ship settled at home — fuel=…/…, hp=…/…, cargo=…` — first scan of a settled period.
- `Scan — shipScore=…, notExplored=…, scoreBlocked=…, visitBlocked=…, pathBlocked=…, viable=…` — diagnostic counts when no node was chosen. Re-logs only when the result fingerprint changes, to avoid spam.
- `Dispatched to '<location>' (shipScore=…, roundtrip ~… km, …)` — successful auto-dispatch.
- `Ship parked at non-home location — issued return home.` — the auto-return-home branch fired.

---

## Building from Source

### Prerequisites

- .NET SDK with `net48` targeting pack
- Captain of Industry installed locally
- Environment variable `COI_ROOT` pointing at your install directory, e.g.
  ```
  C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry
  ```

### Build

```powershell
dotnet build ShipAutoExplore.csproj -c Release
```

The `.csproj` is configured to:

- Reference the COI managed DLLs from `%COI_ROOT%\Captain of Industry_Data\Managed\`
- Auto-stamp assembly version from `manifest.json` via PowerShell
- Auto-deploy `manifest.json`, `config.json`, `readme.txt`, `changelog.txt`, and the built `.dll` (and `.pdb` in Debug) to `%APPDATA%\Captain of Industry\Mods\ShipAutoExplore\`
- Produce a distributable `ShipAutoExplore_<version>.zip` next to the deployed mod folder

Set `<DeployToModsFolder>false</DeployToModsFolder>` in the `.csproj` if you don't want the auto-deploy behaviour.

---

## Troubleshooting

### The ship doesn't move after I enable the toggle

Check, in order:

1. The ship is **at the home cell, docked**, with cargo unloaded, fuel ≥ 95%, HP fully repaired, not in battle.
2. Open the latest log in `%APPDATA%\Captain of Industry\Logs\` and look for a line starting with `ShipAutoExplore: Scan —`. The blocker counts tell you why nothing was chosen:
   - `notExplored=0` — no unexplored nodes left on the map; nothing to do.
   - `weaponBlocked=N` — N targets have **revealed** enemies but the ship has no usable weapons. Install weapons or wait for other nodes; hidden enemies on fog-of-war nodes are not counted here.
   - `scoreBlocked=N` — N nodes have known enemies stronger than your ship + margin. Lower `min_battle_score_margin`, or set it to 0.
   - `visitBlocked=N` — game itself rejected those nodes (usually fuel range or path).
   - `pathBlocked=N` — path computation failed.
3. If nothing logs at all when settled, double-check the toggle is on in the ship panel **and** in Mod Settings.

### The toggle doesn't appear in the ship panel

A game update may have renamed the inspector's `MainBody` field. The mod logs `MainBody field not found — toggle NOT injected` in that case. The mod still works via the Mod Settings toggle; please open an issue with your game version.

### "Environment variable 'COI_ROOT' is not set" when building

Set it in PowerShell (current session):
```powershell
$env:COI_ROOT = "C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry"
```
Or set it permanently via System Properties → Environment Variables.

---

## Known Limitations

- **Single ship only.** The mod operates on `TravelingFleetManager.TravelingFleet` — the single map-traveling fleet. Multi-ship fleets are not yet supported.
- **No nearest-by-fuel-cost.** "Nearest" is computed via the game's roundtrip distance, not fuel cost. In practice these are usually the same, but a long high-fuel detour could in theory beat a shorter low-fuel route.
- **Battle-score check needs `BattleFleet.GetBattleScore`.** This is resolved via reflection. If a future game version renames or removes it, the score gate is silently disabled (a one-time warning is logged) and the mod falls back to "dispatch to anything `CanRequestLocationVisit` says yes to". The rest of the mod keeps working.

---

## Safety & Compatibility

- **Save-safe.** Controller state is in-memory only; the toggle is stored in the standard mod config. The mod can be added to or removed from a save at any time (`can_add_to_saved_game` and `can_remove_from_saved_game` are both `true` in the manifest).
- **Non-blocking.** All logic runs inside a normal sim-tick callback. There are no background threads, no polling loops, and no Harmony patches.
- **Error-isolated.** Reflection failures and dispatch exceptions are caught and logged, not propagated.
- **No save-file writes.** The mod never modifies save data directly.

---

## Version History

### 0.1.5 — Weapon gate only for known enemies

- Weapon skip uses `IsEnemyKnown` (same as battle-score gate), fixing false `weaponBlocked` on all unexplored nodes when the ship has no weapons
- Rebuilt and verified on game **v0.8.8b** (`max_verified_game_version` updated)

### 0.1.4 — Live shipyard fill in Mod Settings

- Live readout under departure conditions: shipyard stored/capacity, fill %, overload hint, and whether dispatch is blocked at your limit
- Shared `ShipAutoExploreShipyardStatus` helper keeps UI and departure gate in sync
- Hub: `changelog.txt` for COI Hub version history display

### 0.1.3 — Mod Settings tab (Alt+M)

- Registers a **ShipAutoExplore** tab in the shared Mod Settings window (same host as AFD/ATD)
- All exploration options in one panel: toggles and +/- steppers bound to live `JsonConfig`

### 0.1.2 — Shipyard storage gate and config options

- Wait for shipyard storage before auto-dispatch (`wait_for_shipyard_storage`, fill limit %)
- Expose minimum fuel % in Mod Settings (`min_fuel_percent_before_depart`)
- Log when blocked by full/overloaded shipyard

### 0.1.1 — Update 4.3 (0.8.8) compatibility and bug fixes

- Rebuilt against game **0.8.8** (`BattleShip.Cargo` API change; fixes auto-explore silently stopping on 4.3)
- Skip auto-dispatch to enemy nodes when the ship has no usable weapons (fixes repeat pirate visits)
- New config: `depart_with_cargo` for shipyard-full / stalled unload cases
- `max_verified_game_version` set to **0.8.8** for Hub compatibility checks

### 0.1.0 — Initial release

- Auto-dispatch from home dock with fuel/HP/cargo/operate/repair gating
- Auto return-home for ships idle at non-home locations
- In-panel "Auto-explore when idle" toggle
- Battle-score margin check (configurable, optional)
- Mod Settings entries for both config values, hot-reloadable via `OnValueChanged`
- Zombie-controller deserialization handling so the mod survives save / reload

---

## Credits

**Author:** RinSwift
**Game:** Captain of Industry by [Mafi Games](https://www.captain-of-industry.com/)
**Reference:** Architecture/UI-injection pattern inspired by [COI-ResearchQueue](https://github.com/CaptainOfIndustryMods/COI-ResearchQueue).

---

## License

MIT — see `LICENSE`.
