# Mod files and manifests

The [Content Pack Editor](Index.md#creating-a-mod) creates the files for you. If you edit
them by hand, work in your project folder and leave the installed game files alone.

## Finding the Mods folder

`Mods` sits beside the game's `Content` folder. These are the default locations.

- Windows — `%LOCALAPPDATA%\Programs\AdasGames\Rebellion 2\Mods`
- macOS — `~/Library/Application Support/Rebellion 2/Mods`
- Unity project — `Assets/Mods`

Each mod has its own folder. For example, a mod that replaces the Alliance capital ship
catalog has this layout.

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
```

## Defining a mod

This `pack.xml` targets one release of a game pack. Use the ID and version from the
pack you are editing.

```xml
<ContentPackage Type="Mod">
  <ID>mod-example</ID>
  <Version>1.0.0</Version>
  <DisplayName>Mod Example</DisplayName>
  <BasePackID>classic-galactic-civil-war</BasePackID>
  <BasePackVersion>1.1.0</BasePackVersion>
</ContentPackage>
```

Saves identify a mod by `ID` and `Version`. Keep the ID stable and unique. Players see
`DisplayName` in the Mods menu.

## Visuals and audio

To make a mod local to each player, add this element inside `ContentPackage`.

```xml
<ClientOnly>true</ClientOnly>
```

Include both `BasePackID` and `BasePackVersion` to require a specific release. Omit both to
support all game packs. A pack uses only the themes it declares.

Client-only mods can replace images, audio, video, GLB models, artwork aliases, and UI themes.
Changes in `Content/Pack/pack.xml` are limited to interface layouts, artwork, music, and videos.
Omit `ExtendsPack` or set it to `false`. Put unit definitions, rules, scenarios, events, and
C# code in a gameplay mod.

## Dependencies and load order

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

Place these elements inside `ContentPackage`. Gameplay mods cannot require client-only mods.
The game loads local visuals and audio after gameplay mods.

## Replacing files

Copy each file you want to change into your mod, keeping its path relative to the pack
or application folder.

| Source | Mod folder |
| --- | --- |
| `Content/Packs/<pack>/` | `Content/Pack/` |
| `Content/Application/` | `Content/Application/` |

A replacement normally overrides the whole file. For example, when editing one ship in
`capital-ships.xml`, keep the other ships in the catalog.

### Setting inheritance

For settings files that support inheritance, the editor shows inherited values and saves
only your overrides. Use the tab's reset button to restore inherited values.

When editing these files by hand, put `Inherit="true"` on the root. Keep existing record IDs
and omit settings you want to inherit. If you change an ordered list, include the whole list.

### Adding scenarios or factions

Set `ExtendsPack` to `true` in a gameplay mod's manifest. Add the new paths to `ScenarioPaths`
or `FactionPaths` in `Content/Pack/pack.xml`. Leave the base pack's identity in its own manifest.
Custom Game shows the **Scenario** choice when more than one scenario is available.

## Game packs

A derived game pack has a complete `pack.xml` with its own identity, scenarios, factions,
and preload manifests. A file in the derived pack overrides the same path in its parent.
Missing files fall back through the parent chain.

Export records the inherited releases in `InheritedPacks`, starting with the immediate
parent. This fragment shows the parent fields inside `ContentPackage` for a game pack.

```xml
<BasePackID>example-base-pack</BasePackID>
<InheritedPacks>
  <Pack ID="example-base-pack" Version="1.0.0" />
</InheritedPacks>
```

Keep those releases available when you distribute or load the pack. The game rejects
missing parents, duplicate IDs in the chain, and circular inheritance.
