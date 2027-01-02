# Modding

Rebellion 2 loads modded art, audio, video, configuration, and game data from loose files. Most
content can therefore be changed without rebuilding the game.

## Choosing a project

Open **New project** from **Projects** or the **File** menu.

- **Campaign or challenge** gives players a separate campaign with its own starting conditions,
  objectives and rules.
- **Mod** adds ships, balance changes or artwork to an existing game pack.
- **Game pack** lets you start from scratch or build on an installed game pack.

## Creating a mod

A Rebellion 2 mod is a folder containing a `pack.xml` manifest and a `Content` folder. It can
replace art, audio, video, configuration, or game-data files without rebuilding the game.

Choose **New project > Mod** and pick a compatible game pack. The default location is
`Projects/<mod-id>`. You can edit and publish from other locations, but the **Library**
only finds mods directly inside `Projects` and `Mods`. Choose **Use Projects folder**
to return to the default location during creation.

To test your edits, open the mod in **Library**. If **Copy to use** appears, select your
project folder. Click **Use project**. To switch back, select the installed release
and click **Use installed copy**. Only one copy is active at a time.

New games follow the selected project folder across version changes. Installed copies stay
at the version you selected. A save made with a project requires the same folder and version
and reads its current files. Use the installed release to keep a campaign separate from edits.

Use **Export** to share a ZIP. Mods can add units, factions, or scenarios.
**Open project** supports both mods and game packs.
When the editor reopens a project at launch, it selects the first officer if one is available.

The editor starts in **Full mode**, showing every category and tab. Choose **Simplified mode**
above the sidebar search for the core faction, galaxy, and unit tools. Your choice is remembered.

Valid field edits are applied to the open project. If leaving an inspector would lose pending
input, choose **Discard** to continue or **Keep editing** to return to it. **Save** writes the
project to disk.

### 1. Find the Mods directory

Run Rebellion 2 once so the installer or launcher can finish creating the game directories. Open
the directory containing the installed `Content` folder, then open `Mods` beside it.

On Windows, the default installation has this layout:

```text
%LOCALAPPDATA%\Programs\AdasGames\Rebellion 2\
  Content\
  Mods\
  Rebellion2.exe
  rebellion2-launcher.exe
```

On macOS, press **Command+Shift+G** in Finder and open
`~/Library/Application Support/Rebellion 2`. The launcher stores player-managed content there,
regardless of where `Rebellion2.app` is installed:

```text
~/Library/Application Support/Rebellion 2/
  Content/
  Mods/
```

When developing from the Unity project, use `Assets/Mods`.

### 2. Create the mod definition

Create a new folder directly inside `Mods`. For this example, create `ModExample`, then add a
`pack.xml` file containing:

```xml
<ContentPackage Type="Mod">
  <ID>mod-example</ID>
  <Version>1.0.0</Version>
  <DisplayName>Mod Example</DisplayName>
  <BasePackID>classic-galactic-civil-war</BasePackID>
  <BasePackVersion>1.1.0</BasePackVersion>
</ContentPackage>
```

`ID` is the stable identifier stored in saves, `Version` identifies the installed revision, and
`DisplayName` is shown in the game. `BasePackID` and `BasePackVersion` identify the exact content
pack release the mod supports.

Existing mods with a `mod.xml` manifest continue to load.

For artwork, interface layouts or audio, choose **Visuals and audio** when creating a mod.
**Compatible with** defaults to **All game packs**. **Preview using** chooses the game pack
you see while editing. Change either choice later in **Mod settings**.

In the manifest, omit both `BasePackID` and `BasePackVersion` for all packs, or include both
to require one release. Both types of presentation mod use this setting.

```xml
<ClientOnly>true</ClientOnly>
```

Client-only mods can replace PNG/JPEG images, WAV/OGG/MP3 audio, MP4/WebM videos, GLB models,
artwork aliases, and UI themes. A pack uses only the themes it declares. Overrides in
`Content/Pack/pack.xml` are limited to interface layouts, artwork, music and videos.
Unit definitions, rules, scenarios, events and schemas remain gameplay content.
`ExtendsPack` must be omitted or `false`. Without `ClientOnly`, a mod remains shared gameplay content.

Multiplayer requires matching shared mods, versions, load order, and gameplay data. Each player can
use different client-only mods. Their enabled local mods remain selected when joining, loading,
or reconnecting, and are not recorded as required mods in the shared save. Client-only layers apply
after shared layers; their ordering rules cannot change shared gameplay priority. Shared mods cannot
require client-only mods. A mod containing both gameplay and presentation changes remains shared;
publish optional presentation changes as a separate client-only mod.

Use `Requires` for dependencies. Give each required mod an `ID` and optionally a `Version`.
`LoadAfter` and `LoadBefore` take mod IDs and set the order when those mods are enabled.
`IncompatibleWith` lists mods that need to be turned off before this one can load.

```xml
<Requires>
  <Mod><ID>ship-rebalance</ID><Version>1.2.0</Version></Mod>
</Requires>
<LoadAfter><ModID>fleet-art</ModID></LoadAfter>
<IncompatibleWith><ModID>alternate-balance</ModID></IncompatibleWith>
```

### 3. Add replacement content

Create a `Content` folder beside the manifest. Inside it, reproduce the path of each file
the mod replaces. For example:

```text
Mods/
  ModExample/
    pack.xml
    Content/
      Pack/
        Factions/
          Alliance/
            Data/
              capital-ships.xml
      Application/
        MainMenu/
          UI/
            optional-replacement.png
```

A mod replaces a complete file at the matching logical path. It does not normally merge individual
objects or XML fields within that file. Files beneath the mod's `Content/Pack` directory replace
files from the selected base pack; files beneath `Content/Application` replace shared application
files. Copy the original file into the matching mod path, edit the copy, and leave the installed
`Content` file unchanged. The pack `game.xml` is the exception: it remains a sparse override merged
over the application `game.xml`. Files can explicitly opt into setting inheritance with
`Inherit="true"`, as described below.

The game editor exposes **Game rules > AI decisions** for changing the number of ticks between
new AI assignments at each difficulty. The default intervals are 7 ticks on Easy, 5 on Normal
(`Medium` in XML), and 1 on Hard. Existing fleet orders continue every tick, including combat and
arrival checks; movement, construction, and ongoing missions also continue normally.

For example, a pack's `game.xml` can configure the intervals. Include every difficulty when
overriding this table, because lookup tables replace the inherited table:

```xml
<GameConfig>
  <AI>
    <DecisionTickIntervals>
      <Entry>
        <Key>Easy</Key>
        <Value>7</Value>
      </Entry>
      <Entry>
        <Key>Medium</Key>
        <Value>5</Value>
      </Entry>
      <Entry>
        <Key>Hard</Key>
        <Value>1</Value>
      </Entry>
    </DecisionTickIntervals>
  </AI>
</GameConfig>
```

Custom games expose **World generation > AI behavior > AI decision interval (ticks)**. An edited
value overrides the selected difficulty for that campaign and is retained in custom presets and
saves. Use a positive whole number; 1 evaluates new assignments every tick.

### Installed versions

Updates install required dependencies while keeping older versions and your current setup.
Select a release to activate or uninstall it. Missing content can be installed, found in the
catalog, or imported from a ZIP.

When several required game packs are missing, the editor suggests recorded sources and
unique name and version matches. Choose **View packs** to inspect or change them. If a
pack needs attention, choose **Resolve** and select a release or local ZIP. You can install
the selected packs first and return to the remaining ones.

**Download and continue** checks each pack against its selected source and that source’s
declared dependencies. A bundle can supply several packs. If verification fails, the
editor keeps the other choices and asks you to replace the rejected sources.

For missing Thunderstore packages, the editor groups the known requirements and looks
for the exact releases. Choose a matching ZIP for each unavailable release. The editor
resumes the original request after installation. A missing bundled game pack requires
the matching game files.

### 4. Enable the mod

Launch Rebellion 2 and open **Options > Mods**. A compatible definition appears by its
`DisplayName`:

![The Mods options page showing Mod Example enabled.](Images/mods-menu.png)

Use the switch to enable or disable the mod, then select **Apply**. The game reloads the selected
content and returns to the main menu. If the mod is missing from the list, confirm that the manifest
is directly inside the mod folder and that its `BasePackID` and `BasePackVersion` match the active
game pack.

Drag a compatible mod card or its left grip to change its priority, even while the mod is off.
Dependency and ordering rules limit where each card can go. **Pending Apply** appears at the bottom
of the window while changes are staged. **Apply** validates the selected content before saving the
selection and priority.

Hover over a mod's information icon to see errors or file and setting conflicts. The mod that loads
later wins a conflict. Files fall back to the selected pack and then shared application content.

Each mod needs its own ID. If two installed folders supply the same ID and version, keep one
copy of that release. A working copy under `Projects` can share the installed ID and version.

Mods can also register campaigns and factions with `ExtendsPack` set to `true` in their manifest.
Use a sparse `Content/Pack/pack.xml` to add paths under `ScenarioPaths` or `FactionPaths`.
Keep the base pack's identity in the base manifest. Registered campaigns appear under **Scenario**
in Custom Game when there is more than one available.

## Creating a game pack

Choose **New project > Game pack** and leave the base game pack set to **None** to start
an independent draft in `Projects/<pack-id>` with empty catalogs, a neutral theme and a
scenario to configure. The first two factions you add join its starting scenario. The first is
the default player. Adding factions to an existing campaign leaves its roster unchanged.
Add your planets, rules and assets, then validate the pack before playing or publishing.

Select a base game pack to use its content wherever you make no changes. **Campaign or challenge**
always uses a base pack. Your edits stay in a separate folder and the base pack stays unchanged.
Players need both packs installed and choose your project under **Game pack** in Custom Game.
The editor records the selected release and its parent versions in `pack.xml` when you
create the project. Export preserves that chain, starting with the immediate parent.

```xml
<ContentPackage Type="GamePack">
  <ID>example-derived-pack</ID>
  <BasePackID>example-base-pack</BasePackID>
  <InheritedPacks>
    <Pack ID="example-base-pack" Version="1.0.0" />
  </InheritedPacks>
  <!-- The remaining pack definition is omitted here. -->
</ContentPackage>
```

Game packs also open with the legacy `ContentPack` root or `Type="Era"`.

Files present in the derived pack override files at the same `Pack/` address. Missing files fall
back through the declared base-pack chain. Each derived pack still provides a complete `pack.xml`
so its scenarios, factions, preload manifests, and identity remain explicit. Circular inheritance,
missing base packs, and duplicate IDs in the active inheritance chain are rejected during loading.

### Setting inheritance

For files that inherit settings, the editor shows inherited values and saves only your overrides.
Use the tab's reset button, such as **Reset artwork**, to restore inherited values.

When editing XML by hand, add `Inherit="true"` to the root and include only the settings you want
to change. Keep existing record IDs. Leave a setting out to inherit it. Ordered lists are replaced
in full.

### Main menu

Open **Interfaces > Main menu** to preview the default scenario's cockpit and launch controls.
The preview starts paused. Select **Play** to see it animate. Drag a highlighted control to move
it, or double-click its artwork to open the image or model field. The fields below the preview
also let you edit background artwork. Replacement images for Load Game,
Multiplayer, and Exit display as still artwork. Medallions use the selected faction's GLB.
Galaxy size controls have separate fields for the monitor artwork and the selection icon.
Drag a selection frame by its visible outline to position it independently of its icon.
The **Advanced** tab lets you edit the layout XML. Zero offsets restore the generated positions.

### Shared interfaces

Open the matching **Finder window** entry directly under **Interfaces**. Search and results
placement apply to all six Finder modes for the selected faction.
Use **Construction window** for the build dialog and **Facilities window** for planet inventory.
Edit galaxy map filter artwork in **Galactic information display**.
In **Messages window**, choose **Mission response** to place the Continue and Abort buttons.

In **Interfaces > Planet sector window**, use **Shared layout** to place the Swap and Close
buttons and set a solid color or background image. Use **Faction artwork** to edit the
sector icons and overlays for the selected theme.

**Planet window header** and **Confirmation window** also apply to all factions. Drag a control
in the preview to move it, or select it and use the arrow keys or WASD.

### Audio

Open **Audio > Strategy screen** to edit music, sound effects or voice lines. Choose a faction
when the selector appears. **Replace…** changes one assignment. **Replace all…** changes the
recording wherever it is used. Hover over the button to see which assignments share it.

Restoring a shared file removes the local recording. The editor shows how many assignments
will change and asks for confirmation. You can undo the restore.

In **Audio > Tactical screen**, client-only mods can replace existing clips. To add or remove
variants, use a game pack or a gameplay mod.

### Cutscenes

Open **Cutscenes** to edit the startup videos or a faction's videos. Each entry shows a still
from the assigned video. Use **Replace** to choose a new video and the preview dropdown to play
it fullscreen at a supported resolution. Click during playback to return to the editor.

### Faction and neutral themes

Set **Faction icon** in the faction's **Identity** section to use the same image in the editor,
save lists, and custom game presets.

Use a faction's **Default backgrounds > Victory screen** image to replace the built-in
victory summary background. A 16:9 image is recommended; leave the field empty to use
the placeholder. The heading identifies the winning faction ("Rebel Victory" or
"Imperial Victory" for the standard factions), and the first row names the selected
base game pack, not its active mods. The summary counts completed facilities on
intact owned planets and shows each side's currently captive officers as a snapshot.
The standard Alliance and Empire use provisional faction-colored frames and controls;
other factions use the neutral style.
The side-by-side campaign tables show each faction's battles won and capital ships destroyed,
that faction's officers captured and killed, gross resources mined and refined, raw material
consumed by refining, and mission MVPs by successful mission type (including ties). Manufacturing
consumption is not currently tracked, so the resource-use total is not a manufacturing total.
Battles count decisive space battles and defended ground assaults; ship totals count capital
ships. Each primary officer participating in a successful mission receives credit.
Games loaded from older saves show partial history from the day tracking began;
events before that day are not included. If tracking has not begun, history is unavailable.
Tables can be scrolled when extra factions, mission types, or long names exceed the available space.
See the [example victory screen](../Assets/victory-screen-empire-preview.png) for a mockup
with fictional statistics.

In the Content Pack Editor, open a faction's **Colors** tab to set its primary
color, selected menu text color, and individual interface tints. **Reset colors**
restores the inherited or default colors for that theme.

Check **Use primary color** to link a color to the primary palette. Matching
colors start linked and existing custom colors start independent. In
**Interfaces > Strategy screen**, scroll over the preview, pinch on a Mac trackpad,
or use the zoom buttons. Drag wherever the hand cursor appears to pan. Drag
movable artwork directly, or hold Alt (Option on Mac) and drag to move a custom
galaxy background. **Fit to view** restores the full scene.

Open a faction's **Messages** tab to find and edit its starting messages.
In **Galaxy > Map markers**, choose a theme to edit the galaxy stars, unexplored marker, and
faction headquarters badge. Find mission and research artwork under **Missions**.

For ships with `CanDestroyPlanets` enabled, edit the success chances under
**Missions > Death Star Sabotage > Rules**. Use `DeathStarSabotage` in faction restrictions,
special forces permissions and mission triggers. Both sabotage missions use the timing and
icon configured under **Sabotage**.

For special forces with this permission, the AI uses `SaboteursPerEnemyDefense` to plan
reserves for each known enemy planet destroyer eligible for sabotage. A positive value
reserves at least one leader and one decoy in addition to agents guarding manufacturing
sites. Set it to zero to disable this reserve.

Legacy rules files that define only `ProbabilityTables/Mission/Sabotage` use those odds
for both missions. Define `DeathStarSabotage` alongside `Sabotage` to give it separate odds.
With `Inherit="true"` on the file, each mission inherits scores independently. Set
`Inherit="false"` on a mission table to replace all its scores, including any added later
by the parent pack. The editor keeps existing legacy tables this way when you override
one score in another table. Clearing the Death Star curve uses `DefaultSuccessProbability`.

### Fixed capital support

In each faction's `faction.xml`, `Settings/FixedCapitalSupportShift` sets how many points that
faction contributes when it gains or loses a fixed capital. A direct takeover adds both values.
A change to or from neutral control uses only the faction involved. Set both values to zero to
disable the effect.

The new owner gains support across the sector. If the capital goes neutral, the previous
owner's opponent gains support. Populated planets qualify only when the opposing side's
support is below the beneficiary's `FixedCapitalOpposingSupportLimit`. Sector suppression
applies separately to this shift. Mobile headquarters do not trigger it.

### Capital ship mobility

Completed capital ships need an operational hyperdrive to travel between planets. Ships
without a hyperdrive can still be delivered to their assigned destination after construction
and transferred between fleets at that planet.

### Unit artwork

In **Artwork**, the **Messages and encyclopedia** section holds the two 1800 × 900 images.
Choose **Use message image** or **Use encyclopedia image** to share one file between them.
**Generate cuts** uses the source image's actual dimensions to prevent upscaling.
Uncheck any cut you want to keep before choosing **Save cuts**.
For capital ships and starfighters, full-size display art can also be framed at native scale
on an encyclopedia canvas with the configured unit or faction background.
Message and encyclopedia images can also supply gameplay cuts.

### Tactical ship models

The ship's **Model** tab previews the GLB with the same imported materials used in battle.
When the file includes material variants, animations, or cameras, the preview offers those choices
next to the model controls. Animations start disabled, and authored camera views reuse the preview
camera. Use **Material variant** and
**Animation clip** in the ship's model settings to choose by name what plays in battle.
Leave the fields empty to use the GLB's default materials and resting pose.

The preview and battle renderer support HDR emissive strength, anisotropy, sheen, iridescence,
index of refraction, specular controls, clearcoat, and transmissive materials with volume and
dispersion. The graphics **Bloom** setting controls the glow in battle. Clearcoat uses the base
surface normal in the current render pipeline. Native GLB detail groups and separate detail scenes
can both be used. Within one GLB, reuse a texture reference across detail scenes to share its
runtime texture when the sampler and color interpretation match. A detail scene can also use
its own artwork, such as a baked hull texture for distant ships.

For a ship with embedded GLB LODs, set only `ModelPath`. For separate scenes or fighter sprites,
use **Detail levels** on the **Model** tab. The XML lists levels from highest to lowest detail.
The first level has no cutoff. Each later `MaxScreenHeight` is the largest fraction of the
viewport height at which to show that level. Combat measures the width, height, and length of the
highest-detail artwork and uses its largest dimension for a consistent cutoff as the ship turns.
For example, `0.04` means 4%. Cutoffs must be finite, positive, and strictly decrease.
The final level remains visible at all smaller sizes. During export, the editor checks each ship's
levels and verifies that every selected GLB scene contains mesh geometry.

```xml
<LevelOfDetails>
  <LevelOfDetail><Scene>Near</Scene></LevelOfDetail>
  <LevelOfDetail><Scene>Middle</Scene><MaxScreenHeight>0.15</MaxScreenHeight></LevelOfDetail>
  <LevelOfDetail><Scene>Far</Scene><MaxScreenHeight>0.04</MaxScreenHeight></LevelOfDetail>
</LevelOfDetails>
```

To add a fourth level, append a `LevelOfDetail` with a smaller cutoff and the new scene name. For a
fighter sprite level, supply `SpritePaths` with one `Path` per squadron color in display order.
An entry with no scene or sprites uses the default GLB scene. An entry can include both a scene and sprites. A matching scene takes priority. Reduced detail
skips the highest level when the model has at least two.

### Planet artwork

The content editor's planet **General** page offers a thumbnail picker for the sector-map image.
The planet's **Encyclopedia** page has a separate picker for article artwork. Each picker lists
images already used for that purpose, including inherited images. **Add image…** copies an external
file into `Pack/Shared/Planets/`; other planets can then select it from the same picker.
**Replace shared image…** asks for confirmation before updating every planet using that file.
For inherited artwork, the replacement is written into the mod, leaving the base pack untouched.

### Artwork layers

In the travel or damage artwork editor, choose an output size and click **Add image…**.
PNG and JPEG files become independent layers you can move, scale, hide, and reorder.
When you save the artwork, the editor copies the source image into the pack and saves the layer
with that output so you can edit it again later.

Image pickers reopen in the last folder you imported from. On Windows and macOS, you can
also drag a PNG or JPEG onto an image slot or onto the artwork canvas to add a layer.

## Sharing a mod

### Community mods

Use **Browse** to install Thunderstore packages and their dependencies. Use **Library** to
choose the default game pack or enable mods for the next game startup. **Install from file…**
accepts ZIP files. Close the game before updating or uninstalling its content; local edits are protected.

When only some required game packs are ready, choose **View packs** to review and install
those packs together. The editor keeps the remaining packs on the list.

If an older working folder in `Mods` conflicts with an installation, choose **Move to Projects**
to keep your edits and continue installing. For a missing project, choose **Restore and open**
when a single backup is available, or **Locate folder…** to find your working folder.
**Forget** removes a missing folder from the list and leaves its files alone. If the editor
cannot read a project, **Show folder** opens its files for repair.

On a new device, connect your Thunderstore team in **Projects** and choose **Import**. This
creates a working copy from a single published project and its Thunderstore listing, including
the README and icon. Unpublished edits stay on the other device. Choose **Edit** to open the copy.
If an older draft on this device matches the team, package name, project ID and type, **Import**
links it to the release and preserves your edits.

### Publishing a game pack or mod

Open a working folder from **Projects**, then choose **Publish…**. Provide a package name,
description, readme, and 256 × 256 icon. The preview and review show the required game pack
versions. When an installed Thunderstore release supplies a required pack, the editor suggests
the exact download if your selected dependencies do not already provide it. Use **Choose packages…**
on the **Release** step to add it and check the version. Bundled content needs no download.

**Save draft** keeps the listing and release version. **Export ZIP…** creates a package for manual upload.

For direct publishing, click the Thunderstore connection link. Create a service account in
[your team's settings](https://thunderstore.io/settings/teams/) and paste its token. The token is
stored in the operating system's credential store, never in the project or export. Linux requires
libsecret and a running Secret Service. Click the connection link after restarting to reconnect.

Enter a new **Release version** for each update, then choose **Review release** and
**Publish release**. When Thunderstore confirms the upload, choose **View release** to open
the release page. The release version goes into both manifests in the published package.
Your working project keeps its own version.
If submission times out, check the package's Thunderstore page before retrying.

### Sharing an add-on mod

Package the mod folder containing its manifest and `Content`. Players install it by extracting that
folder directly into `Mods`. The installer, launcher, and application and content updaters do not
overwrite `Mods`.

Only distribute files you have the right to distribute. For mods based on the classic pack,
distribute only your mod definition and replacement files. Players and mod developers must own
*Star Wars: Rebellion* or *Star Wars: Empire at War: Gold Pack* and obtain the original content
through the ownership-verifying installer.

## Guides

- [Building a gameplay mod in C#](Scripting/Index.md#c-gameplay-mods) · [LastArrival example](../../Tools/Modding/Examples/LastArrival.cs)
- [Creating game events](Scripting/Events/Index.md)

## Compatibility

Saves require the active pack ID, version, scenario, and ordered mod IDs and versions to match.
Increment a mod's version when publishing compatibility-breaking changes, then test both new games
and existing saves. Use the Options menu's Mods page to select a game pack and enable or disable
its compatible mods. Select **Apply** to reload changes. If the enabled gameplay code changes,
restart the game. Only approve code from authors you trust.

The game restores a save's recorded mod order for that campaign and keeps your new-game
preferences. You can keep an older pack or mod
release in its own folder under `Mods/.versions`. The game checks there for the exact saved version
when the active installation has a different version. For exported derived packs, keep the exact
inherited releases available there or installed. Older derived packs without these version
declarations continue to resolve their parents by ID.
The mod manager retains intact replaced or removed releases for exact-version loading.
If you reinstall and remove the same release, saves use the newly verified copy.
If another program has the older copy open, the manager stores the verified copy beside it.
Saves can use that copy immediately, even while the older one is locked.
The manager keeps any different files from the previous copy in recovery.

In the mod manager's **Library**, select **Clean up…** to see how much space you can free.
Confirm to delete cached ZIPs and redundant backups. The manager compares each backup with
another copy of the same release and keeps at least one copy of each distinct set of files.
Cleanup skips read-only and locked files and leaves installed content and `Mods/.versions` alone.
Canceling stops further work. Files already removed stay removed.
If you reinstall a mod later, you may need to download or import its ZIP again.

## Officer trait modifiers

`OfficerTraitsPath` in `pack.xml` selects the trait definitions. Assign them to an officer using
`Traits` containing `TraitID` entries. A trait can adjust any of `Diplomacy`, `Espionage`, `Combat`,
`Leadership`, `ShipResearch`, `TroopResearch`, `FacilityResearch`, and
`PersonnelTravelTime`:

```xml
<OfficerTraits>
  <Trait ID="veteran">
    <Modifiers>
      <Modifier Stat="Combat" Amount="10"/>
      <Modifier Stat="Diplomacy" Amount="-10"/>
      <Modifier Stat="Leadership" Percent="25"/>
      <Modifier Stat="Espionage" Percent="-20"/>
      <Modifier Stat="PersonnelTravelTime" Percent="-50" Scope="Group"/>
    </Modifiers>
  </Trait>
</OfficerTraits>
```

For skills, `Amount` adds or subtracts points; `Percent` adds or subtracts a percentage of the stored rating.
Choose Flat or Percentage for each modifier row. Flat writes `Amount`; Percentage writes `Percent`.
To apply both, add two rows for the same stat. Across active traits,
percentages are added together and applied to the stored rating before flat amounts are added.
For example, a stored rating of 80 with one `Amount="10"` row and another `Percent="25"` row becomes 110. Fractional
points are truncated toward zero after combining percentages. Force bonuses also use the stored
rating, and combat injuries are subtracted after the bonuses. Stored ratings are never changed
by traits. The same trait applies once even when granted by several events.

The editor displays a modifier with both attributes as two rows. This keeps both adjustments
and leaves the document unchanged until you edit it.

For `PersonnelTravelTime`, `Amount` changes the journey by ticks and `Percent` changes its duration
by a percentage. For example, `Percent="-50"` halves the journey; `Amount="-2"` then removes two
more ticks. Percentage changes across an officer's active traits combine before rounding the
duration down and applying flat tick changes. Existing minimum travel times still apply.

`Scope="Self"` affects only the officer who has the trait. `Scope="Group"` also lets that modifier
affect an officer-only travel group. The group uses the fastest group-scoped result supplied by an
officer in the group; mixed groups containing other unit types receive no personnel travel
modifiers. `Self` is the default when `Scope` is omitted.
