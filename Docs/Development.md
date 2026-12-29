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

## Mission target artwork

The Create Mission planet preview displays the full-resolution `PlanetIconPath`
artwork inside a centered 37 × 37 layout area. A 37 × 37 icon fills the area
at its native size. Higher-resolution replacements fit the same area, preserving
their aspect ratio and point sampling.

## Strategy map transit overlays

The galaxy and sector maps share one set of journeys per faction snapshot. Friendly
units use their current position, including movement inherited from a ship or fleet.
Enemy markers use only observed movement. Dated reports advance on a copy until
their reported ETA; undated reports stay at the recorded position. The overlay
does not change intelligence, mission eligibility, or orders.

`GalaxyMapProjector.GetTransitIconPath` selects the owning faction's normal planet
overlay artwork. Change this mapping to specialize unit icons without changing
either map. The renderer crops transparent padding and applies the faction color.
Units of the same type and faction sharing a position, route, and artwork use one
icon; other co-located journeys are arranged together over thin light-gray lines.
The HUD's six transit switches filter fleets, independently traveling starfighters,
officers, special forces, troops, and buildings in both views without refreshing
intelligence. Capital ships use the fleet filter, including ships traveling separately
to a fleet. Starfighters carried by a moving fleet or capital ship use the carrier's
fleet marker and filter; independently traveling starfighters remain separate.
Galaxy lines are hidden behind open sector windows. Sector windows clip each
remaining leg to the map interior, including routes crossing between two offscreen points.
