# Modding

A **mod** changes a game pack that players already use. A **game pack** appears as a
separate choice when starting a game. You can create either in the Content Pack Editor.

## Installing mods

Use **Browse** in the editor to install a package and its dependencies from Thunderstore,
or **Install from file…** for a ZIP. In **Library**, choose the default game pack and enable
mods for the next launch. Close the game before updating or uninstalling content.

In the game, open **Options > Mods**, choose a game pack, switch on compatible mods,
and select **Apply**. Restart the game if the enabled C# code changes.
Only approve code from authors you trust.

Drag a mod card to change its priority, even when disabled. Dependencies can limit where
it goes. If two mods replace the same file, the one loaded later wins. Hover over the
information icon to see conflicts or errors.

## Creating a mod

1. Open **Projects > New project > Mod** or choose **File > New > Mod**.
2. Choose a mod type.
   - **Gameplay** covers units, rules, scenarios, events, and C# code. Select the required game pack.
   - **Visuals and audio** covers artwork, layouts, and sound. For a universal mod, select
     **All game packs**. The **Preview using** field controls which pack you see in the editor.
3. Give the mod a name, a unique ID, and a version. Keep the default folder to make the mod
   available in **Options > Mods**.
4. Make your changes. Switch from **Simplified mode** to **Full mode** above the sidebar search
   if a category or tab is missing.
5. Choose **File > Save**, then **File > Validate**. Open **Test** and choose a faction to
   try your changes in a campaign.

## Creating a game pack

Choose **Projects > New project > Game pack** and select a base pack. The editor saves your
changes separately. The new pack inherits files you leave unchanged.

## Authoring guides

- [Mod files, manifests, and dependencies](Manifests.md)
- [Artwork, interfaces, cutscenes, and ship models](Artwork.md)
- [Creating game events](Scripting/Events/Index.md) and [using the visual editor](Scripting/Events/Editor.md)
- [XML scripting reference](Scripting/Index.md#xml-events)
- [Building a gameplay mod in C#](Scripting/Index.md#c-gameplay-mods) and [sample mod](../../Tools/Modding/Examples/LastArrival.cs)

## Compatibility

**Multiplayer** requires the same gameplay mods, versions, load order, gameplay data, and
DLLs. Each player can use different **Visuals and audio** mods.

**Saved games** restore the campaign's scenario, game pack, and gameplay mods in their
recorded order. Your choices for new games stay unchanged. Keep the required pack and mod
versions, including the exact DLLs. The game also checks `Mods/.versions` for older releases.

If a mod is unavailable, check the required pack and version, its dependencies, and the
[manifest location](Manifests.md#finding-the-mods-folder). Keep only one active folder for
each mod ID.

## Sharing a mod

Use **File > Export** to share a ZIP. Include only files you have permission to distribute.
Players install the [base game](../../README.md#download) separately.

If your package includes video files, enable video playback in the launcher and restart
the editor before exporting or publishing. This check does not apply to inherited videos.

### Publishing on Thunderstore

Open a working project and choose **File > Publish**. Enter a package name, description,
readme, and 256 × 256 icon. Under **Dependencies**, include required packages and any downloaded
base pack. Choose **Save draft** to finish later or **Export ZIP…** for manual upload.

To upload from the editor, open the Thunderstore connection link. Create a service account in
[your team's settings](https://thunderstore.io/settings/teams/) and paste its token into the editor.
On Linux, this requires libsecret and a running Secret Service.

Select **Review release**, then **Publish release**. Every update needs a new project version.
If submission times out, check the package's Thunderstore page before retrying.
