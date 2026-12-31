# Combat Lab

A local balance-testing frontend for single ships, whole starfighter squadrons,
and arbitrary mixed forces. Rosters come from the installed content pack and its
mod dependencies, including research-locked designs. No ship lists or combat
formulas are maintained in Python.

## Requirements and startup

- Python 3.10 or later; standard library only.
- The licensed Unity Editor version in `ProjectSettings/ProjectVersion.txt`.
- Complete installed content, including the selected mod's dependencies.
- Optional: a game executable built from the same revision, for manual tactical play.

From the repository root in PowerShell:

```powershell
python Tools\combat_lab\server.py --pack MyMod --game build\rebellion2.exe
```

Open <http://127.0.0.1:8765>. Omit `--pack` to use the active pack in
`Assets\Content\catalog.xml`. The host finds Unity Hub's Windows installation
using the project's editor version and Windows' `ProgramFiles` location (not a
fixed drive). Checkout paths are derived from the host script's location, so the
repository can be moved. Relative overrides are resolved from your current
working directory; Unity receives absolute paths at runtime so worker directory
changes do not break them. Override paths when necessary:

```powershell
python Tools\combat_lab\server.py `
  --unity "$env:ProgramFiles\Unity\Hub\Editor\YOUR_VERSION\Editor\Unity.exe" `
  --content "..\GameContent\Content" `
  --pack MyMod `
  --game "build\rebellion2.exe"
```

For custom Unity installations or systems without `ProgramFiles`, supply
`--unity` explicitly; this bypasses automatic discovery. Keep machine-specific
launch shortcuts and the generated worker/job directories out of commits.
After moving a checkout that already has a worker cache, select a fresh
`--work-dir` or remove `.combat-lab` after stopping the host and Unity. Worker
ownership markers intentionally refer to the original checkout.

`--content` is the same content root accepted by the game. It must contain
`catalog.xml`; preserve the game's normal Application/Packs and sibling Mods
layout. Do not install the same pack/version in both Packs and Mods: the engine
rejects duplicate identities. Incorrect or incomplete content fails visibly
instead of silently substituting a different pack.

Additional options: `--open-browser`, `--port`, `--work-dir`, and `--timeout` (Unity wall-clock
seconds, default 1200). The server binds only to loopback; do not expose this
development tool through a public reverse proxy. It can launch a configured
local executable. POST requests require a per-session token and a local
Host/Origin.

The first request copies source/configuration into `.combat-lab\unity` and lets
Unity compile it. Expect several minutes and space for a separate Unity Library.
Later requests synchronize changed source files, reuse that cache, and start a
fresh batch editor. Installed mod/media directories are **not** copied into or
imported by this worker. User game settings and saves are not overwritten.
Only one Unity job runs at a time. Stop the host with Ctrl+C; it waits for the
current job (or its timeout) before exiting.

## Selecting forces

Choose a different faction on each side and enter quantities beside designs.
One starfighter entry represents a **full squadron**, not an individual fighter.
Filtering hides rows without clearing their quantities. Reload mod roster after
editing installed content; this clears the current selections.

Each force header shows live total construction **Cost** and **Upkeep**, counting
all selected ships and full squadrons, including filtered-out rows. Invalid
quantities display `--` instead of misleading totals. Thumbnails use the active
content layers' small-display artwork (including image aliases), falling back
to display artwork when needed. Missing artwork is explicitly marked "No image".

For reproducible comparisons, set a seed and trial count. The dice button beside
Seed picks a random seed from 0 through 2147483647. Trials use consecutive
seeds, wrapping after 2147483647. Limits are 512 ships/squadrons per side and
100 trials; large battles can still take substantial time.

- **Run now / Auto-resolve** calls `SpaceCombatAutoResolver.Resolve` with the
  active authored rules. No withdrawal, officers, or planetary shields are
  supplied. Defender updates first (the engine default); swap sides to compare
  both roles. Retreat-threshold behavior otherwise remains the engine default.
- **Run now / Headless tactical AI** creates a real campaign encounter using
  `TacticalCombatFactory`, attaches `TacticalCombatPlanner`, and automates both
  sides. It advances the real simulation in fixed 50 ms steps without rendering
  or sleeping. This is not an auto-resolve approximation. The time limit is
  simulated seconds (up to 3600); unfinished trials explicitly report
  **Time limit**, never a fabricated draw. Normal tactical AI retreat rules
  apply, including the engine's asymmetric player-automation versus opponent-AI
  policies. Attacker is the player side; swap factions to test the other role.
  Presentation-only attack-run movies complete immediately; their underlying
  attack outcomes still use the native rules.
- **Generate save** creates a fresh campaign and a paused tactical encounter at
  a neutral planet, with the attacker controlled by `PLAYER1`. It uses the seed
  and selected forces, not losses from the last run or the trial count. The save
  is reloaded and its tactical encounter restored/checked before success.
  Fighter-only battles do not require invented carriers.
- **Launch game (load last save)** starts the configured executable with that
  job's dedicated save directory and the same content root. In the main menu,
  choose **Load Game**, then the Combat Lab save. Enable **3D combat** before
  loading. There is no automatic-load startup flag or asset-preload bypass.
  The existing game's first tactical asset load may still take time.

Every trial starts with fresh, fully repaired capitals and full fighter
squadrons. Carriers do not add free fighters. Selected squadrons start airborne,
even when the force exceeds available hangars; this deliberately isolates the
requested combat matchup from campaign transport constraints. Tactical saves
start at the battle, rather than relying on campaign encounter detection for
fighter-only forces.

Results show winner, side outcomes, survivors by design, remaining capital hull
or individual fighters, native auto-resolve iterations, and timing. A surviving
unit may have withdrawn; consult the side outcome. Unfinished tactical results
are live snapshots. Auto-resolve has no simulated-duration output. Downloadable
JSON includes the exact request, seeds, active pack identity/gameplay-mod versions,
and per-trial results.

Job inputs, JSON results, unique saves and worker logs remain under
`.combat-lab\jobs`. These are local, ignored files; the host does not upload
anything. The UI offers save/results downloads and the last 64 KB of the
current worker log. The worker cache and job history can be removed after the
host and its Unity process have stopped.

## Tests

Python request, isolation, subprocess-failure and HTTP boundary tests:

```powershell
python -m unittest discover -s Tools\tests -p test_combat_lab.py -v
```

Unity EditMode filter:
`Rebellion.Tests.Editor.Simulation.CombatLabBatchTests`. These tests use installed
content (`RequiresMedia`), check production auto-resolve parity and template
immutability, reject invalid quantities/designs, exercise explicit tactical
timeouts, and round-trip fighter-only saves.
