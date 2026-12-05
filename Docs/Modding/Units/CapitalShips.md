# Capital Ships

Capital ships are reusable `CapitalShip` definitions beneath the faction catalog's `CapitalShips`
root. Runtime ships can contain officers, regiments, special forces, and starfighter squadrons.

## Example

```xml
<CapitalShips>
  <CapitalShip>
    <TypeID>CAPITAL_SHIP_EXAMPLE</TypeID>
    <DisplayName>Example Cruiser</DisplayName>
    <ShipNamePoolID>CRUISER_NAMES</ShipNamePoolID>
    <DisplayImagePath>Pack/Factions/Example/Units/CapitalShips/CAPITAL_SHIP_EXAMPLE/display</DisplayImagePath>
    <SmallDisplayImagePath>Pack/Factions/Example/Units/CapitalShips/CAPITAL_SHIP_EXAMPLE/small-display</SmallDisplayImagePath>
    <ManufacturingFactionInstanceIDs>
      <String>FACTION_EXAMPLE</String>
    </ManufacturingFactionInstanceIDs>
    <Roles>
      <CapitalShipRole>SecondaryLine</CapitalShipRole>
    </Roles>
    <ConstructionCost>45</ConstructionCost>
    <MaintenanceCost>30</MaintenanceCost>
    <ResearchOrder>0</ResearchOrder>
    <ResearchDifficulty>0</ResearchDifficulty>
    <UprisingDefense>18</UprisingDefense>
    <MaxHullStrength>900</MaxHullStrength>
    <CurrentHullStrength>900</CurrentHullStrength>
    <DamageControl>8</DamageControl>
    <MaximumVelocity X="0" Y="0" Z="4" />
    <Maneuverability>2</Maneuverability>
    <Components>
      <SublightEngine ComponentID="engine-main"><Thrust>4</Thrust></SublightEngine>
      <Hyperdrive ComponentID="hyperdrive-1">
        <Rating>80</Rating>
      </Hyperdrive>
      <ShieldGenerator ComponentID="shield-generator-1">
        <Capacity>200</Capacity>
        <RechargeRate>10</RechargeRate>
      </ShieldGenerator>
      <StarfighterBay ComponentID="starfighter-bay-1">
        <Capacity>1</Capacity>
      </StarfighterBay>
      <TractorBeam ComponentID="tractor-beam-1">
        <Power>1</Power>
        <Range>20</Range>
      </TractorBeam>
      <Hardpoints>
        <HardpointGroup>
          <Hardpoint ComponentID="bow-turbolaser">
            <FacingDegrees>0</FacingDegrees>
            <Banks>
              <Bank>
                <WeaponType>Turbolaser</WeaponType>
                <Range>20</Range>
                <Projectile><Damage>20</Damage></Projectile>
              </Bank>
            </Banks>
          </Hardpoint>
        </HardpointGroup>
      </Hardpoints>
    </Components>
    <RegimentCapacity>2</RegimentCapacity>
    <WeaponRecharge>6</WeaponRecharge>
    <Bombardment>1</Bombardment>
    <CanDestroyPlanets>false</CanDestroyPlanets>
    <DetectionRating>10</DetectionRating>
  </CapitalShip>
</CapitalShips>
```

## Roles and naming

`Roles` supplies AI and fleet-composition classifications. Accepted values are `PrimaryLine`,
`SecondaryLine`, `Escort`, `Interdictor`, `Transport`, `Carrier`, and `Flagship`.

`ShipNamePoolID` selects a faction name pool. If naming is enabled and the pool can supply a name,
the runtime ship receives a name without changing its `TypeID`.

Name pools are authored in the faction data selected by `FactionDataPath`:

```xml
<ShipNamePools>
  <NamePool>
    <NamePoolID>CRUISER_NAMES</NamePoolID>
    <FallbackNamePoolID>GENERAL_SHIP_NAMES</FallbackNamePoolID>
    <Names>
      <Name>Valiant</Name>
      <Name>Resolute</Name>
    </Names>
  </NamePool>
</ShipNamePools>
```

`FallbackNamePoolID` is optional. It supplies another pool when the selected pool is exhausted.
`NextNameIndex` is runtime state and should not be authored.

## Combat, movement, and capacity

| Field | Purpose |
| --- | --- |
| `MaxHullStrength` | Maximum hull points. |
| `CurrentHullStrength` | Starting hull points copied from the definition; normally equal to the maximum. |
| `DamageControl` | Hull repair capability. |
| `ShieldGenerator` | Maximum shield points and recovery rate. |
| `UprisingDefense` | Value contributed when the complete ship is destroyed in the global officer-loyalty battle calculation. |
| `Hyperdrive` | One installed drive and its hyperspace travel rating. |
| `MaximumVelocity` | Ship-local speed limits. Positive Z points forward. |
| `Maneuverability` | Tactical maneuver rating. |
| `StarfighterBay` | Capacity for starfighter squadrons. |
| `TractorBeam` | The emitter's holding power and range. |
| `RegimentCapacity` | Number of regiments the ship can carry. |
| `Hardpoints` | Weapon mounts and firing groups. Each mount carries its weapon bank and projectile settings. |
| `WeaponRecharge` | Recharge budget for groups powered by the ship. |
| `Bombardment` | Planetary bombardment strength. |
| `GravityWellGenerator` | Installed component that enables gravity-well behavior. |
| `CanDestroyPlanets` | Enables planet-destroying behavior. |
| `DetectionRating` | Detection strength. |

`ProductionCapacity` is loaded on a capital ship but is not currently used to manufacture cargo.
Do not use it to model a mobile shipyard.

## Starting fleets

Scenario generation's `UnitDeployment/FixedFleets` and faction budget tables create capital ships by
`TypeID`. A fixed fleet may also declare cargo entries. Keep fighter and regiment counts within each
ship's authored capacities.

---

<p align="center"><a href="Facilities.md">← Facilities</a> · <a href="Index.md">Unit guide</a> · <a href="Starfighters.md">Starfighters →</a></p>
