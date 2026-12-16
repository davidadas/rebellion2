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

## Starfighter sector raids

Completed, planet-garrisoned squadrons with operational hyperdrives can be ordered
to raid neutral or enemy planets in their departure sector. Select only the
squadrons and issue an ordinary movement order. Unsupported orders, including
attacks outside that sector, use the standard invalid-order advisor response.

Raids use normal group travel and space combat, including tactical combat.
Survivors return directly to their departure planet after victory or withdrawal;
unopposed raids return immediately. Raiders cannot remain at the target, receive
new movement orders before returning, or participate in bombardment. Ordinary
friendly transfers are unchanged. The return planet is saved with each squadron.
If it is no longer friendly or has been destroyed, the existing safe-relocation
rules select a friendly fallback; squadrons with no safe return are lost.

Feature changes are recorded in the [changelog](Changelog.md).
