# Changelog

## Unreleased

### Added

- [Combat Lab](CombatLab.md): a local web frontend for comparing ships, full
  starfighter squadrons, and mixed fleets using the production combat rules.
- Active-mod faction rosters with existing 2D artwork, live construction/upkeep
  totals, filtering, and a random-seed dice button.
- Repeatable auto-resolve and headless tactical AI trials, explicit tactical
  time limits, survivor summaries, and downloadable JSON results.
- Native, reload-validated battle saves over a neutral planet, including
  fighter-only encounters, with optional local game launch.
- A standard-library Python host and isolated Unity worker that keep installed
  media, generated jobs, and user game settings separate from source changes.
- Regression tests for combat parity, save restoration, artwork export, request
  validation, local HTTP boundaries, and portable path handling.

### Portability

- Resolve checkout paths from the host script and accept relative path overrides.
- Discover Unity using the project version and Windows Program Files location,
  with an explicit executable override for custom installations.
