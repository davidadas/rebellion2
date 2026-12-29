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

## Strategy advisors

Install the faction themes, advisor models, and idle portraits together. In
`StrategyAdvisor`, set `ProtocolModelPath` for reports and `DroidModelPath` for alerts.
Use pack paths without the `.glb` extension. Keep frame zero of each idle animation
for the Content Editor preview and HUD portrait dimensions. Each role loads independently.
A role without a usable model, or a cue missing from that model, can still use the
numbered images in its animation folder.

An explicit `AnimationPath` takes priority when it contains the complete image sequence.
If the images are missing from an old `Report` or `Alert` folder, the HUD can use the
matching clip from that faction and role. It never guesses a clip from a custom
folder's last path component. If neither source is available, the HUD keeps the
idle portrait for the cue's duration and plays its voice before moving on.

Name the notification clips `Notifications__Report__<animation>` and
`Notifications__Alert__<animation>`. To use the protocol model for briefings, set
`UseProtocolModel` in `StrategyBriefing` and include `Briefings__<animation>` clips.
Keep each cue's frame count and interval in sync with its intended playback time.
If a voice lasts longer than its animation, the last pose holds until the voice ends.

## Mission target artwork

The Create Mission planet preview displays the full-resolution `PlanetIconPath`
artwork inside a centered 37 × 37 layout area. A 37 × 37 icon fills the area
at its native size. Higher-resolution replacements fit the same area, preserving
their aspect ratio and point sampling.
