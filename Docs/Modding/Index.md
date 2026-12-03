# Modding

Rebellion 2 loads modded art, audio, video, configuration, and game data from loose files. Most
content can therefore be changed without rebuilding the game.

## Creating a mod

A Rebellion 2 mod is a folder containing a `pack.xml` manifest and a `Content` folder. It can
replace art, audio, video, configuration, or game-data files without rebuilding the game.

In the Content Pack Editor, choose **File > New > Mod** and pick the game pack it works
with. A mod saved in the default location appears in **Options > Mods**. Select **Apply** to
activate it.
Use **Export** to share a ZIP. Mods can add units, factions, or scenarios.
**Open project** supports both mods and game packs.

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
  <BasePackVersion>1.0.0</BasePackVersion>
</ContentPackage>
```

`ID` is the stable identifier stored in saves, `Version` identifies the installed revision, and
`DisplayName` is shown in the game. `BasePackID` and `BasePackVersion` identify the exact content
pack release the mod supports.

Existing mods with a `mod.xml` manifest continue to load.

For a mod that changes only local presentation, add this to its manifest:

```xml
<ClientOnly>true</ClientOnly>
```

Client-only mods can replace PNG/JPEG images, WAV/OGG/MP3 audio, MP4/WebM videos, GLB models,
artwork aliases, and UI theme XML files already declared by the game pack. Other files, including
unit definitions, rules, scenarios, events, schemas, and pack-manifest overrides, are rejected.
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

### 4. Enable the mod

Launch Rebellion 2 and open **Options > Mods**. A compatible definition appears by its
`DisplayName`:

![The Mods options page showing Mod Example enabled.](Images/mods-menu.png)

Use the switch to enable or disable the mod, then select **Apply**. The game reloads the selected
content and returns to the main menu without closing. If the mod does not appear, confirm that
the manifest is directly inside the mod folder and that its `BasePackID` and `BasePackVersion` match the
active game pack. Invalid definitions are skipped without preventing other mods from loading; the
game log identifies the invalid file and reason.

New compatible mods appear checked in the proposed selection. The game uses the last applied
selection until you select **Apply**. Dependency and ordering rules determine where new mods fit.

Drag a mod card or its left grip to change its position. Click the grip or press Enter on it
to open **Move earlier** and **Move later**. **Apply** checks the combined rules and campaign
startup before saving the selection. The Mods page
shows blocked mods and which mod wins when two mods replace the same file or write the same
setting. The mod that loads later wins. Files fall back to the selected pack and then shared
application content.

Each mod project needs its own ID. If multiple active folders declare the same ID, the Mods page
lists the folders and blocks the copies from loading for new games. A save can still load a unique
match for its recorded version. If that version appears in multiple folders, keep one copy and retry.

Mods can also register campaigns and factions with `ExtendsPack` set to `true` in their manifest.
Use a sparse `Content/Pack/pack.xml` to add paths under `ScenarioPaths` or `FactionPaths`.
Keep the base pack's identity in the base manifest. Registered campaigns appear under **Scenario**
in Custom Game when there is more than one available.

## Creating a game pack

Game packs are the selectable content packs from earlier releases.
Choose **New project > Game pack** in **Projects** when players should select your project as its own
game setup. Pick a base game pack. The editor saves your changes in the new project's folder.
Export records every inherited release in `pack.xml`, starting with the immediate parent.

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

Structured content XML can opt into setting inheritance by adding `Inherit="true"` to its root.
The game loads the inherited document first and applies only the values present in the overlay.
For example, a derived pack can change one Empire theme setting in
`Factions/Empire/Strategy/UI/theme.xml`:

```xml
<FactionThemes Inherit="true">
  <FactionTheme>
    <FactionInstanceID>FNEMP1</FactionInstanceID>
    <UseUpperButtonLayout>false</UseUpperButtonLayout>
  </FactionTheme>
</FactionThemes>
```

Every other Empire theme setting, including image paths, remains inherited. The file also retains
other factions supplied by the inherited document. Explicit `0`, `false`, and empty string values
are overrides; omitting a setting inherits it.

Unit and sector records are matched by `TypeID`. Planets, factions, and events use `InstanceID`;
themes use `FactionInstanceID`, officer traits use their `ID` attribute, and dictionary entries use
`Key`. Omitted identified records remain inherited. Remove an identified record explicitly with
`Remove="true"` on that record and its identifying member. An overlay can remove an optional
member with `Remove="true"` on that member, or remove an attribute with
`RemoveAttributes="AttributeName"` on its containing element. Resetting an override instead removes
the local instruction and restores the inherited value.

Ordered or unidentified collections, such as action lists, conditions, and rank lists, replace the
inherited collection as a whole when supplied. An empty ordered collection clears the list. Do not
expect individual actions to be matched by their position or by the variables they reference.
Documents whose root is itself an ordered or unidentified collection use a complete replacement
when edited, including when the last entry is removed.

The content editor displays resolved inherited values while keeping their authored overrides
separate. Editing an inherited document saves only the changed settings. Authored overrides use a
distinct input color. The reset button names what it resets, for example **Reset artwork**.
It clears the overrides shown in the active tab and uses the inherited or built-in defaults.
Resetting the last override removes the unnecessary local file. Undo, redo, exports, and test
snapshots retain the authored overrides rather than copying displayed defaults into the pack.

Artwork edits count as unsaved changes. Save commits them, and Discard restores the last save.
If an XML file changes on disk, **Load disk version** keeps other XML drafts and artwork already
on disk, and clears undo history. **Overwrite with edits** saves the editor's version of the file.
**Keep disk files** discards editor changes while keeping the files on disk.

If a save fails partway through writing settings, the editor attempts to restore every written
document. Blocked restores keep the pack marked as unsaved and retain the preceding files with
a recovery manifest. After resolving the reported file conflict or permissions, retry Save or
Discard to finish recovery.

Artwork undo and redo belong to the open editing session. Temporary revisions are stored in a
separate `.rebellion2-editor/History/<session>` directory for each open project and are removed
when that project closes, is replaced, or the editor exits normally. Ordinary saves and refreshing
the same project preserve its undo history. Cleanup preserves authored artwork, editable layer
sources, conversion backups, and revisions owned by other open projects. Files left by older
editor versions or interrupted sessions are not automatically deleted.

Existing files without `Inherit="true"` keep their full-replacement behavior. Resetting a setting
in an existing replacement retains its other authored values. The package manifest carries the
complete identity and dependency information. Packs using setting overlays require game and editor
builds that support this format; distribution metadata must require a compatible game version.

Message definitions with stable `InstanceID` values inherit per report and per setting. Changing
one report's picture keeps the other reports and its unedited text inherited. Keep an existing
report's ID when changing its text or outcome; give a new report its own unique ID. Removing a
report records an explicit removal so future base updates do not bring it back.

Older anonymous message lists remain complete replacements, including their omissions. They are
not automatically converted or rewritten. Explicitly reordering existing reports also retains a
complete replacement because their lookup order affects which report is selected.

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

### Cutscenes

Open **Cutscenes** to edit the startup videos or a faction's videos. Each entry shows a still
from the assigned video. Use **Replace** to choose a new video and the preview dropdown to play
it fullscreen at a supported resolution. Click during playback to return to the editor.

### Faction and neutral themes

Set **Faction icon** in the faction's **Identity** section to use the same image in the editor,
save lists, and custom game presets.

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

### Unit artwork

In **Artwork**, the **Messages and encyclopedia** section holds the two 1800 × 900 images.
Choose **Use message image** or **Use encyclopedia image** to share one file between them.
**Generate cuts** uses the source image's actual dimensions to prevent upscaling.
Uncheck any cut you want to keep before choosing **Save cuts**.
For capital ships and starfighters, full-size display art can also be framed at native scale
on an encyclopedia canvas with the configured unit or faction background.
Message and encyclopedia images can also supply gameplay cuts.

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

### Publishing a game pack or mod

Open a working folder from **Projects**, then choose **Publish…**. Provide a package name,
description, readme, and 256 × 256 icon. Choose required packages, including any downloaded
base pack, under **Dependencies**.
**Save draft** retains unfinished work; **Export ZIP…** creates a package for manual upload.

For direct publishing, click the Thunderstore connection link. Create a service account in
[your team's settings](https://thunderstore.io/settings/teams/) and paste its token. The token is
stored in the operating system's credential store, never in the project or export. Linux requires
libsecret and a running Secret Service. Click the connection link after restarting to reconnect.

Select **Review release**, then **Publish release**. Every update needs a new project version.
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

- [Creating game events](Scripting/Events/Index.md)
- [Creating and modifying units](Units/Index.md)

## Compatibility

Saves require the active pack ID, version, scenario, and ordered mod IDs and versions to match.
Increment a mod's version when publishing compatibility-breaking changes, then test both new games
and existing saves. Use the Options menu's Mods page to select a game pack and enable or disable
its compatible mods. Select **Apply** to reload those changes and return to the main menu.

The game restores a save's recorded mod order for that campaign and keeps your new-game
preferences. You can keep an older pack or mod
release in its own folder under `Mods/.versions`. The game checks there for the exact saved version
when the active installation has a different version. For exported derived packs, keep the exact
inherited releases available there or installed. Older derived packs without these version
declarations continue to resolve their parents by ID.
The mod manager retains intact replaced or removed releases for exact-version loading.
