# Starfighters

Starfighters are reusable squadron definitions. Add `Starfighter` entries beneath the faction
catalog's `Starfighters` root.

## Example

```xml
<Starfighters>
  <Starfighter>
    <TypeID>STARFIGHTER_EXAMPLE</TypeID>
    <DisplayName>Example Fighter Squadron</DisplayName>
    <DisplayImagePath>Pack/Factions/Example/Units/Starfighters/STARFIGHTER_EXAMPLE/display</DisplayImagePath>
    <SmallDisplayImagePath>Pack/Factions/Example/Units/Starfighters/STARFIGHTER_EXAMPLE/small-display</SmallDisplayImagePath>
    <ManufacturingFactionInstanceIDs>
      <String>FACTION_EXAMPLE</String>
    </ManufacturingFactionInstanceIDs>
    <ConstructionCost>6</ConstructionCost>
    <MaintenanceCost>4</MaintenanceCost>
    <ResearchOrder>0</ResearchOrder>
    <ResearchDifficulty>0</ResearchDifficulty>
    <UprisingDefense>0</UprisingDefense>
    <MaxSquadronSize>12</MaxSquadronSize>
    <CurrentSquadronSize>12</CurrentSquadronSize>
    <DetectionRating>10</DetectionRating>
    <Bombardment>1</Bombardment>
    <MaximumVelocity X="0" Y="0" Z="8" />
    <Agility>5</Agility>
    <Components>
      <ShieldGenerator ComponentID="shields"><Capacity>4</Capacity></ShieldGenerator>
      <Hyperdrive ComponentID="drive"><Rating>60</Rating></Hyperdrive>
      <Hardpoints>
        <HardpointGroup>
          <Hardpoint ComponentID="lasers">
            <Banks>
              <Bank>
                <WeaponType>LaserCannon</WeaponType>
                <Range>10</Range>
                <Projectile><Damage>5</Damage></Projectile>
              </Bank>
            </Banks>
          </Hardpoint>
        </HardpointGroup>
      </Hardpoints>
    </Components>
  </Starfighter>
</Starfighters>
```

## Squadron fields

| Field | Purpose |
| --- | --- |
| `Role` | One combat role: `Interceptor`, `Multirole`, `Bomber`, or `HeavyAssault`. Without an explicit formation order, present designs are ordered by role, then type ID. Leave unset to order after classified designs. |
| `FormationOrder` | Optional fixed place in the faction's formation order, including when the design is absent. Lower numbers come first and override role ordering. |
| `MaxSquadronSize` | Full number of fighters in one squadron. |
| `CurrentSquadronSize` | Starting number copied from the definition; normally equal to the maximum. |
| `DetectionRating` | Detection strength. |
| `Bombardment` | Planetary bombardment strength. |
| `ShieldGenerator` | Shield capacity per fighter. |
| `UprisingDefense` | Value contributed when the complete squadron is destroyed in the global officer-loyalty battle calculation; partial fighter losses do not count. |
| `Hyperdrive` | Strategic travel rating. A non-hyperdrive fighter must travel aboard a carrier. |
| `MaximumVelocity` | Ship-local speed limits. Positive Z points forward. |
| `Agility` | Tactical agility. |
| `Hardpoints` | Per-fighter weapon mounts. The bank defines range and the projectile defines damage. |

Battle reports may use `BattleResultImagePath`, `BattleResultInTransitImagePath`, and
`BattleResultDamagedImagePath`. Strategy views use the common normal, in-transit, and damaged image
paths described by the [unit guide](Index.md#common-fields).

Starfighters use shipyards and the `Ship` research sequence. Starting squadrons are created through
fixed-fleet cargo or scenario unit-deployment budgets.

---

<p align="center"><a href="CapitalShips.md">← Capital ships</a> · <a href="Index.md">Unit guide</a> · <a href="Regiments.md">Regiments →</a></p>
