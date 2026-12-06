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

The editor starts in **Full mode**, showing every category and tab. Choose **Simplified mode**
above the sidebar search for the core faction, galaxy, and unit tools. Your choice is remembered.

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

### Installed versions

The mod manager keeps multiple releases of a package installed together. Installing an update
also installs its exact dependencies; it does not replace another release or change the applied
campaign selection. Select a release in the package details to enable it, use its game pack as
the default, or uninstall that release.

For example, a mod requiring 25th Anniversary 1.0.7 can keep using it after 1.0.8 is installed.
Each game-pack release remembers its own applied mod versions and load order. Saves continue
to request their recorded releases, and multiplayer still requires matching gameplay versions.
Incompatible releases cannot be enabled together in one campaign. Numbered content versions sort
numerically and take precedence over named version labels.

Existing content folders stay in place. The manager protects locally edited files and prevents
removing a release required by another installed package. Its dependency error provides a button
to inspect that package. Uninstall the dependent package first if you want to remove its dependency.

If a required game pack cannot be found, the editor searches recorded installations and the community
catalog. When a recorded source provides the required content, **Install and continue** downloads that
exact community release, verifies the required pack ID and content version before installing, and resumes
opening the project. Other installed versions remain available.

For an unknown source, **Find required pack** opens focused results, including when only one listing
matches. Choose a package and release, then select **Install and continue**. Community release numbers
and content versions are independent; the editor does not infer one from the other. The downloaded pack
definition determines whether the chosen release satisfies the requirement.
You can also use **Import from file** for a local ZIP. ZIP imports
resolve declared community dependencies using the cached catalog and recorded download sources.
If those references are absent from the cache, installation refreshes the catalog once and retries.
For a pack with an unversioned `BasePackID`, exact package dependencies also lock its native parent
release. An explicit `InheritedPacks` chain remains authoritative.
After installation, the manager also checks the pack XML's inherited releases, even when the
publisher omitted them from the community dependency list. Recorded sources can be repaired
automatically; an unknown source opens the same install-or-import recovery flow.

Errors retain a clickable correction after their dialog is dismissed.
Use the offered action to inspect a blocking package, retry the exact download, reload a stale load
order, or close a project before replacing files it uses. Errors without an editable setting offer
**Open log** for diagnostic details. Canceling recovery prevents later installations from reopening
the abandoned project.

An incorrect release, canceled download, or protected local edit leaves the installed content intact.
The normal game log retains the searched installation paths and discovered pack definitions.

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
Edit a mod's name and version under **File > Mod settings > Name and version**, then save.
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
