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

Repeat steps 2 and 3 after updating the media checkout. Keep development media private.
Leave copied media, generated prefabs, and generated scenes out of Git.
