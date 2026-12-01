# Facilities

Facilities are serialized as `Building` entries beneath the shared `Buildings` root. Unlike the
other repeatable unit catalogs, their file is selected by the pack's `BuildingsPath`.

## Example

```xml
<Buildings>
  <Building>
    <TypeID>FACILITY_EXAMPLE</TypeID>
    <DisplayName>Example Shipyard</DisplayName>
    <DisplayImagePath>Pack/Shared/Units/Facilities/FACILITY_EXAMPLE/display</DisplayImagePath>
    <SmallDisplayImagePath>Pack/Shared/Units/Facilities/FACILITY_EXAMPLE/small-display</SmallDisplayImagePath>
    <EncyclopediaImagePath>Pack/Shared/Units/Facilities/FACILITY_EXAMPLE/encyclopedia</EncyclopediaImagePath>
    <ManufacturingFactionInstanceIDs>
      <String>FACTION_EXAMPLE</String>
    </ManufacturingFactionInstanceIDs>
    <BuildingType>Shipyard</BuildingType>
    <ProductionRates>
      <Entry><Key>Ship</Key><Value>6</Value></Entry>
      <Entry><Key>Building</Key><Value>4</Value></Entry>
    </ProductionRates>
    <ConstructionCost>40</ConstructionCost>
    <MaintenanceCost>20</MaintenanceCost>
    <ResearchOrder>0</ResearchOrder>
    <ResearchDifficulty>0</ResearchDifficulty>
  </Building>
</Buildings>
```

## Facility behavior

`BuildingType` accepts `Mine`, `Refinery`, `Shipyard`, `TrainingFacility`,
`ConstructionFacility`, `Defense`, `Weapon`, or `Headquarters`. `None` supplies no category
behavior.

| Field | Purpose |
| --- | --- |
| `ProductionRates` | Cycle length for each output (`Ship`, `Building`, or `Troop`). Lower positive values are faster. Zero disables that output. |
| `ProcessRate` | Cycle length for a mine or refinery. |
| `Bombardment` | Bombardment value supplied by the facility. |
| `ShieldStrength` | Planetary shield strength supplied by a defense facility. |
| `WeaponPower` | Strength of a planetary defense weapon. |
| `DefenseWeaponEffect` | Whether the weapon inflicts `HullDamage` or `ShieldDamage`. |
| `ProtectedUnitTypeIDs` | Unit types protected by a unit-specific shield facility. |
| `Upgrades` | Facility `TypeID` values that may replace this facility as authored upgrades. |

Each output advances its own queue when it has work. One facility with two outputs uses one energy
slot and pays its maintenance cost once. Mods can override a single entry by its `Key`.

`ProductionModifier` is a legacy field retained for pack compatibility.

`BuildingType` controls category-specific behavior such as ship repairs. For mines and refineries,
the category and game configuration determine their resource inputs and outputs.

## Starting facilities

The scenario's `FacilityGeneration` section controls ordinary starting facilities. Use its weighted
core and rim facility tables, `MineTypeID`, and `HQLoadouts` to reference facility `TypeID` values.
Defining a facility in `buildings.xml` alone does not place it on a planet.

---

<p align="center"><a href="Officers.md">← Officers</a> · <a href="Index.md">Unit guide</a> · <a href="CapitalShips.md">Capital ships →</a></p>
