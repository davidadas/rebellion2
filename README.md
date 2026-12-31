# Rebellion 2

An open-source remake of the 1998 strategy game *Star Wars: Rebellion*, built with Unity and the
improvements we have always wanted.

<img width="3840" height="2160" alt="readme-main-menu" src="https://github.com/user-attachments/assets/3c55d6a7-cf64-4d92-bbf7-317739c0ad4b" />

## Download

Rebellion 2 is available in early access for Windows, macOS, and Linux.

<table>
  <tr>
    <td align="center" width="33%">
      <a href="https://github.com/adasgames/rebellion2-installers/releases/latest/download/Rebellion2-Windows-Setup.exe">
        <img src="Docs/Assets/windows.svg" width="64" alt="Windows"><br>
        <strong>Install latest for Windows</strong>
      </a><br>
      <sub>64-bit Windows installer</sub>
    </td>
    <td align="center" width="33%">
      <a href="https://github.com/adasgames/rebellion2-installers/releases/download/latest-macos-download/Rebellion2-macOS.zip">
        <img src="Docs/Assets/apple.svg" width="64" alt="macOS"><br>
        <strong>Download latest for macOS</strong>
      </a><br>
      <sub>Universal Intel + Apple Silicon app</sub>
    </td>
    <td align="center" width="33%">
      <a href="https://github.com/adasgames/rebellion2-installers/releases/download/latest-linux-download/Rebellion2-Linux-x86_64.AppImage">
        <img src="Docs/Assets/linux.svg" width="64" alt="Linux"><br>
        <strong>Download latest for Linux</strong>
      </a><br>
      <sub>64-bit x86 AppImage</sub>
    </td>
  </tr>
</table>

### Running on Linux

The Linux download is an AppImage: a portable application that runs without a traditional
installer. After downloading it, open the file's properties, allow it to run as a program, and
double-click it. You can also launch it from a terminal:

```bash
cd ~/Downloads
chmod +x Rebellion2-*-x86_64.AppImage
./Rebellion2-*-x86_64.AppImage
```

[View release notes and all downloads](https://github.com/adasgames/rebellion2-installers/releases)
or browse the public [installer and launcher source code](https://github.com/adasgames/rebellion2-installers).

The installer verifies ownership automatically. You must own either *Star Wars: Rebellion* or
*Star Wars: Empire at War: Gold Pack* on GOG or Steam.

If a video crashes the game, open the gear menu in the launcher, check **Disable video playback**,
and select **Save** before launching again. This skips cinematics and editor previews. The
content pack editor can still check video file locations. To export or publish a package
that includes video files, re-enable playback and restart the editor. You can still export
packs that only inherit their videos. When starting the player directly, use `--disable-videos`
for the same effect.

## Project status

The first phase of the project (parity with the original game + QoL upgrades) is complete and the game is fully playable. This includes multiplayer, a server browser for finding games, and 3D combat. The current focus is now on additional UI enhancements, additional mod support, and improvements to space combat.

| Capability | Status |
| --- | ---: |
| Single-player campaign | 100% |
| Campaign UI | 100% |
| Campaign AI | 100% |
| Customizable campaigns | 100% |
| Saved games and settings | 100% |
| * 3D tactical combat | 100% |
| * 3D tactical combat UI | 100% |
| * 3D tactical combat AI | 100% |
| Multiplayer | 100% |
| Modding tools | 90% |
| UI upscaling | 70% |

\* This refers only to the original game's 3D combat. Note that the long term plan is to overhaul this and replace it with a more modernized RTS experience.

## Documentation

Browse the [community wiki](https://github.com/davidadas/rebellion2/wiki). Sign in to GitHub and choose **Edit** to improve a guide.

- **Play** · [First campaign](https://github.com/davidadas/rebellion2/wiki/Your-first-campaign) · [Multiplayer](https://github.com/davidadas/rebellion2/wiki/Multiplayer)
- **Use mods** · [Install mods](https://github.com/davidadas/rebellion2/wiki/Installing-mods) · [Resolve conflicts](https://github.com/davidadas/rebellion2/wiki/Mod-conflicts) · [Load a modded save](https://github.com/davidadas/rebellion2/wiki/Loading-a-modded-save)
- **Create mods** · [Modding guide](https://github.com/davidadas/rebellion2/wiki/Modding) · [First mod](https://github.com/davidadas/rebellion2/wiki/Creating-a-mod) · [Game packs](https://github.com/davidadas/rebellion2/wiki/Creating-a-game-pack)
- **Script events** · [First event](https://github.com/davidadas/rebellion2/wiki/Creating-an-event) · [XML reference](https://github.com/davidadas/rebellion2/wiki/Event-XML) · [Examples](https://github.com/davidadas/rebellion2/wiki/Event-examples)
- **Write C# mods** · [Build a DLL](https://github.com/davidadas/rebellion2/wiki/Building-a-code-mod) · [API](https://github.com/davidadas/rebellion2/wiki/Code-mod-API) · [Examples](https://github.com/davidadas/rebellion2/wiki/Code-mod-examples)
- **Get help** · [Troubleshooting](https://github.com/davidadas/rebellion2/wiki/Troubleshooting) · [Report a bug](https://github.com/davidadas/rebellion2/wiki/Reporting-a-bug)

Game assets and generated UI artifacts live outside this source repository. Development checkouts
use the separate `rebellion2-media` repository and the ignored asset directories described in the
[development guide](Docs/Development.md). CI installs its media checkout automatically.

## Contributing and reporting bugs

Focused fixes and improvements are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening
a pull request.

Before reporting a bug, search the [existing issues](https://github.com/davidadas/rebellion2/issues).
Include your platform, game version, reproduction steps, expected and actual behavior, and relevant
logs or screenshots. Do not attach copyrighted game assets or secrets.

## Legal

This unofficial fan project is not affiliated with or endorsed by Disney, Lucasfilm, or the owners
of *Star Wars*. Copyrighted game assets are not distributed in this repository and must not be
redistributed by players, modders, or contributors. Installed game data and copyrighted assets must
not be redistributed, uploaded, or shared.

Original source code authored by David Adams for this project is available under the
[PolyForm Noncommercial License 1.0.0](LICENSE.md). It may be used, modified, and redistributed for
permitted noncommercial purposes.

The license does not cover content or assets, including images, icons, artwork, 3D models, textures,
animations, audio, video, fonts, game data, other media, third-party software, names, or trademarks.
Those materials remain subject to their respective rights and licenses.
