# Changelog

## Unreleased

### Added

- Starfighter sector raids: completed, planet-garrisoned squadrons with operational
  hyperdrives can attack neutral or enemy planets within their departure sector
  using ordinary movement orders and the existing space-combat rules.
- Automatic, coordinated return travel after victory, withdrawal, or an unopposed
  visit, including tactical combat. Raiders cannot remain at the target, receive
  new movement orders before returning, or participate in bombardment.
- Standard invalid-order advisor feedback for unsupported starfighter orders,
  including attacks outside the departure sector. Friendly transfers are unchanged.
- Saved raid origins and friendly fallback destinations when the departure planet
  is captured or destroyed. Squadrons without a reachable friendly return are lost.
- Regression coverage for raid eligibility, grouped travel, combat outcomes,
  tactical recovery, withdrawal, save persistence, bombardment, and advisor feedback.
- Incoming raiders remain hidden from opponents unless observed by espionage during transit;
  that intelligence does not reveal later raids.
