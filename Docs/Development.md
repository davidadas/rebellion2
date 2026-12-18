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

## Intelligence arrival estimates

Units revealed in transit by espionage are assumed to have arrived once their
reported remaining travel time has elapsed. The faction view then shows their
normal unit state and permits applicable missions, including against delivered
units and cargo aboard an arriving fleet. This projection uses each movement's
original observation time, not a later unrelated planet report.

Saved intelligence and live units remain unchanged. Undated legacy observations
stay in transit until refreshed, and current visibility takes precedence over
an inferred arrival. Missions still check the real target when they arrive and
fail normally if it is absent or unavailable.
