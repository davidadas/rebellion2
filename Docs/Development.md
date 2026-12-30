# Development

## Requirements

- Unity 6000.4.12f1
- Git LFS and Python 3.11 or later
- .NET SDK, Bash, and ripgrep for local checks

The game, local builds, and media-dependent tests require access to `rebellion2-media` and a
[supported GOG or Steam copy](../README.md#download).

## Setup

1. Clone `rebellion2` and `rebellion2-media` beside one another. Run `git lfs pull` in the media
   checkout.
2. Close Unity. From the `rebellion2` checkout, preview the changes, then install the media.
   On Windows, use `python` if `python3` is unavailable.

   ```bash
   python3 Tools/install_build_media.py --dry-run ../rebellion2-media Assets
   python3 Tools/install_build_media.py ../rebellion2-media Assets
   ```

   Setup mirrors `Assets/Content`, including local packs. Before replacing or removing a
   local edit, setup copies it and its import metadata to `UserSettings/previous-media-*`
   using the original paths relative to `Assets`. Restore related model files and XML
   together. The first install backs up all differing files. Later runs use
   `UserSettings/installed-media.json` to recognize unchanged files. The `--ci` option
   skips backups and is intended for disposable checkouts.

3. Open `rebellion2` in Unity and choose **Rebellion > Build > Build All UI**.

Runtime files live in `Content/Application` or `Content/Packs/<pack>` in the media repo.
Unity-authored assets under `UnityAssets/Art` install into `Assets/Art` with their
import settings. The UI builder generates menu render targets in
`Assets/Art/MainMenu/Generated`.

After updating the cockpit art or controls, reinstall the matching media. Under
**Rebellion > Build**, run **Build Main Menu UI** and **Build Content Pack Editor UI**.
To check the transition, select each faction in the main menu. The selection chime
should play immediately. After 0.2 seconds, the cockpit should turn toward the
selected button. The music should continue through the turn without engine noise,
then fade as the hyperspace sound begins. The screen should fade to black before
the faction arrival plays. Press Space during the turn or the jump to skip the
flight. The opening briefing should still follow the player's settings.
Repeat from Custom Game. A faction without a medallion in the current menu
should launch directly.

Keep development media private. Leave copied media, generated prefabs, and generated scenes
out of Git.

## Mission target artwork

The Create Mission planet preview displays the full-resolution `PlanetIconPath`
artwork inside a centered 37 × 37 layout area. A 37 × 37 icon fills the area
at its native size. Higher-resolution replacements fit the same area, preserving
their aspect ratio and point sampling.

## Intelligence arrival estimates

Units revealed in transit by espionage are assumed to have arrived once their
reported remaining travel time has elapsed. The faction view then shows their
normal unit state and permits applicable missions, including against delivered
units and cargo aboard an arriving fleet. Each estimate uses the original
observation time. An unrelated planet report leaves that time unchanged.

The projection leaves the stored report and live units unchanged. Undated
observations stay in transit until refreshed. A hidden planet keeps the
last report even if the fleet diverts. When a scout or mission team checks
the planet, it clears ships that diverted without revealing their new
destination. Ships still inbound keep their original estimate. A newer
passenger sighting takes precedence. On or after the expected day an
empty orbit clears the report. The AI can
count a reported fleet as a possible reinforcement after arrival even when
the report covered only fleets or capital ships.

Abduction, assassination, rescue and sabotage teams check the actual target
when they arrive. A target that returns in time is eligible. A missing or
unavailable target fails the mission. If the target or its carrier is still
inbound and a newer report predicts a later arrival, the faction keeps it.
Losing the team or the destination planet can still end the mission during
travel.

## Exposing simulation results to events

Declare a `ScriptField` property on a `GameResult` subclass to expose it to scripts.
The event name is the class name without the final `Result`. For example,
`ManufacturingIdleResult` becomes `<ManufacturingIdle>`. Subscriptions also receive
derived results. Inherited fields alone do not create additional subscriptions.

- `[ScriptField("ProductionPlanet", "ProductionPlanetInstanceID")]` binds the planet and compares its instance ID.
- `[ScriptField("ManufacturingType", "ManufacturingType")]` binds and filters an enum.
- Supply only the first name for a binding, or pass `null` first for a filter alone.

Use a read-only property with `[PersistableIgnore]` for a derived value.
The game indexes these declarations once. Matching and binding read the
delivered result directly. Keep campaign-specific rules such as crossing a
Force rank threshold in gameplay.

The editor and content loader both use the installed `game-events.xsd`.
Update the companion media schema alongside published results, arguments and
filters. Renaming a published result class changes the event XML contract.
Keep the old XML name readable with `[PersistableReadAlias("OldName", Deprecated = true)]`
on the result class and a matching XSD choice using the current trigger type.
Update shipped events to use the current name.
