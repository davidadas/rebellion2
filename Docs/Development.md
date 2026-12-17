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
2. With Unity closed, install the media from the `rebellion2` checkout. On Windows, use
   `python` if `python3` is unavailable.

   ```bash
   python3 Tools/install_build_media.py ../rebellion2-media Assets
   ```

3. Open `rebellion2` in Unity and choose **Rebellion > Build > Build All UI**.

Keep development media private. Leave copied media, generated prefabs, and generated scenes
out of Git.

## Saving mod data

Use the gameplay mod's `ContentModDefinition` from `ContentFileResolver.GameplayMods`.
Its `Data` accessor scopes keys to the manifest ID across versions. Client-only mods
cannot use this API. This is a C# API for engine integrations. Installing a content
pack does not execute C# code.

```csharp
mod.Data.Set(game, "phase", "started");
mod.Data.Set(fighter, "origin", planet.InstanceID);
if (mod.Data.TryGet(fighter, "origin", out string origin) && origin == destination.InstanceID)
    mod.Data.Remove(fighter, "origin");
```

Keys are case-sensitive and must contain a non-whitespace character. Values are XML-safe
strings. An empty string is a stored value. A missing key returns `false` from `TryGet`.
The campaign and each scene node save their own values. Detached gameplay copies inherit
independent values. Fresh units created from templates and fog-of-war copies omit them.
