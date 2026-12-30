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

Add `ScriptResult` to a `GameResult` in the game assembly. Give each exported
property a `ScriptField` with a stable binding name and an optional filter name.
For example, the idle queue result declares its production planet like this.

```csharp
[ScriptResult("ManufacturingIdle")]
public class ManufacturingIdleResult : GameResult
{
    [ScriptField("ProductionPlanet", "ProductionPlanetInstanceID")]
    public Planet ProductionPlanet { get; set; }

    [ScriptField("Faction", "FactionInstanceID")]
    public Faction Faction { get; set; }

    [ScriptField("ManufacturingType", "ManufacturingType")]
    public ManufacturingType ManufacturingType { get; set; }
}
```

A single argument exposes a binding only. Pass `null` as the first argument for
a filter without a binding. The generator compares node references by instance ID
and scalar fields by equality. Every subscription supports `SourceEventInstanceID`.
Unmarked members stay private to the simulation. Keep the external names stable
when renaming C# members. Result timing and the meaning of each exported value are
also part of the modding API.

Use positional constructor arguments for the annotations. For a derived value,
annotate a static method on `GameTriggerMatcher` that takes one result and returns
the value. For a custom rule, use the literal `Predicate = true` and add a typed
`Qualifies` overload. Include the result and only the other inputs the rule needs,
such as the generated trigger or `GameRoot`. Declare extra filter fields with
`ScriptFilter`. See `ForceProgressionResult` for a threshold crossing.

From the game repository, run the following with the matching media checkout.

```bash
./build.sh contracts ../rebellion2-media/Content/Application/Schemas/game-events.xsd
./build.sh contracts ../rebellion2-media/Content/Application/Schemas/game-events.xsd --check
```

Commit both generated C# files and the media schema together with the source change.
Reinstall the schema for local editor tests. The generator only replaces the marked
schema sections. It reuses existing enum simple types, so define a matching XSD type
when introducing a new enum. The XML classes preserve existing event files and
provide typed filters. Gameplay reads result members through compiled accessors.

With no schema path the command generates just C#. The standalone build regenerates
C# and the installed schema when present. CI checks the committed C# without
requiring private media. Media tests check the editor schema against the runtime.
