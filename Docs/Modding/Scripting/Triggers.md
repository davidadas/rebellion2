# Triggers

Triggers activate events from typed gameplay results. An event uses either `Triggers` or `Schedule`, never both. Multiple triggers are alternatives: any matching result gives the event one activation opportunity.

If the event's top-level conditionals fail, that opportunity is discarded. The event waits for another matching result. Every trigger option is optional and narrows which results match.

All triggers support:

- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Contains explicit trigger-argument bindings. Each trigger lists its supported arguments below.

Alternative triggers must expose the same binding aliases and value types.
When a trigger explicitly binds an officer, that officer must be present for the trigger to match. For example, binding `Discoverer` skips discovery results without a discoverer and preserves the activation for a later match.

See [Bindings](Bindings.md#trigger-bindings) for binding scope, explicit arguments, and
evaluation order.

## Planet

### PlanetOwnershipChanged

Activates after a planet changes owner.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the planet that must have changed ownership.
- `PreviousOwnerFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have previously owned the planet.
- `NewOwnerFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must now own the planet.
- `Reason` **[Optional]:** Accepts `None`, `PopularSupport`, `GarrisonRemoved`, or `Assault`.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Planet`, `PreviousOwner`, `NewOwner`, and `Reason`.

```xml
<Triggers>
  <PlanetOwnershipChanged PlanetInstanceID="NABOO"
                          NewOwnerFactionInstanceID="FNALL1"/>
</Triggers>
```

### PlanetStatChanged

Activates after a recorded planet value changes.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the planet whose statistic must have changed.
- `FactionInstanceID` **[Optional]:** The `InstanceID` of the faction associated with the changed statistic.
- `Category` **[Optional]:** Accepts `Energy`, `EnergyAllocated`, `Loyalty`, `ProductionModifier`, `RawMaterial`, `RawMaterialAllocated`, `Smuggling`, `TroopWithdrawPercent`, `TroopSurplus`, `TroopRequired`, or `ControlUprising`.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Planet`, `Faction`, `Category`, `PreviousValue`, and `CurrentValue`.

```xml
<Triggers>
  <PlanetStatChanged PlanetInstanceID="NABOO" Category="Loyalty"/>
</Triggers>
```

### BlockadeChanged

Activates when a blockade begins or ends.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the planet whose blockade state must have changed.
- `IsBlockaded` **[Optional]:** Use `true` for a new blockade or `false` for a lifted blockade.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Planet`, `BlockadingFleet`, and `IsBlockaded`.

```xml
<Triggers>
  <BlockadeChanged PlanetInstanceID="CORUSCANT" IsBlockaded="true"/>
</Triggers>
```

### PlanetUprisingStarted

Activates when an uprising starts.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the planet where the uprising must have started.
- `InstigatorFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have instigated the uprising.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Planet` and `InstigatorFaction`.

```xml
<Triggers>
  <PlanetUprisingStarted PlanetInstanceID="NABOO" InstigatorFactionInstanceID="FNALL1"/>
</Triggers>
```

### PlanetUprisingEnded

Activates when an uprising ends.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the planet where the uprising must have ended.
- `FactionInstanceID` **[Optional]:** The `InstanceID` of the faction associated with the ended uprising.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Planet` and `Faction`.

```xml
<Triggers>
  <PlanetUprisingEnded PlanetInstanceID="NABOO" FactionInstanceID="FNALL1"/>
</Triggers>
```

### IntelligenceRevealed

Activates when intelligence is revealed to a faction. Both forms of `RevealToFaction`
activate this trigger. Category reports expose the observed planet in `Observations`.

**Optional options**

- `RecipientFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have received the intelligence.
- `ObservationInstanceID` **[Optional]:** The `InstanceID` of a scene node that must be among the revealed observations.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Recipient` and `Observations`.

```xml
<Triggers>
  <IntelligenceRevealed RecipientFactionInstanceID="FNALL1"
                        ObservationInstanceID="CORUSCANT"/>
</Triggers>
```

## Faction

### MaintenanceRequired

Activates when a faction falls short of maintenance capacity. The `Amount` binding gives the shortfall.

**Optional options**

- `FactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must require maintenance.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Faction` and `Amount`.

```xml
<Triggers>
  <MaintenanceRequired FactionInstanceID="FNALL1"/>
</Triggers>
```

### HeadquartersLost

Activates when a faction's headquarters is captured, neutralized, or destroyed.

A fixed capital is `Neutralized` if it remains neutral after the control changes resolve. If the
same action immediately hands it to an opponent, the trigger fires once with `Captured`. An
opponent taking a neutral capital in a later action also triggers `Captured`.

For a mobile headquarters lost in transit, `SourceEventInstanceID` identifies the event that sent
it. If the player sent it, the event that cut off the route can supply the ID instead.

`Defender` and `Attacker` are faction bindings. Use either in `RecipientFactionBinding` or compare
it with a faction ID using `EvaluateBinding`. A neutralization has no `Attacker`.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the headquarters planet.
- `DefenderFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that lost its headquarters.
- `AttackerFactionInstanceID` **[Optional]:** The `InstanceID` of the faction responsible for the loss.
- `Outcome` **[Optional]:** Accepts `Captured`, `Neutralized`, or `Destroyed`.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Planet`, `Defender`, `Attacker`, `Headquarters`, and `Outcome`. `Headquarters` contains the destroyed building when that detail is available.

```xml
<Triggers>
  <HeadquartersLost DefenderFactionInstanceID="FNEMP1"
                    Outcome="Destroyed">
    <Bindings>
      <Bind Argument="Planet" As="$location"/>
      <Bind Argument="Attacker" As="$attacker"/>
    </Bindings>
  </HeadquartersLost>
</Triggers>
```

### ResearchAdvanced

Activates once for each research entry a faction unlocks through facilities or a mission. Accumulating points without unlocking an entry does not activate the event.

**Optional options**

- `FactionInstanceID` **[Optional]:** The `InstanceID` of the faction whose research must have advanced.
- `Discipline` **[Optional]:** Accepts `None`, `ShipDesign`, `FacilityDesign`, or `TroopTraining`.
- `TechnologyTypeID` **[Optional]:** The `TypeID` of the technology that must have been researched.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Faction`, `Discipline`, `ResearchOrder`, `Capacity`, and `Technology`.

```xml
<Triggers>
  <ResearchAdvanced FactionInstanceID="FNALL1"
                    Discipline="ShipDesign"/>
</Triggers>
```

## Mission

### MissionStarted

Activates after a mission is created and its participants are dispatched. For a remote mission,
this occurs before its participants arrive at the target.

**Optional options**

- `MissionTypeID` **[Optional]:** The mission type that must have started.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have started the mission.
- `Participants` **[Optional]:** Activates when any main or decoy participant matches any direct
  `SelectOfficers` or `SelectSpecialForces` selector. These selectors support `InstanceID`,
  `OwnerFactionInstanceID`, and `PlanetInstanceID`; `SelectOfficers` also supports `IsCaptured`.
- `Bindings` **[Optional]:** Supports `Mission`, `MissionTypeID`, `Location`, and `Participants`.

```xml
<Triggers>
  <MissionStarted MissionTypeID="ESPIONAGE">
    <Participants>
      <SelectOfficers InstanceID="LUKE_SKYWALKER"/>
    </Participants>
  </MissionStarted>
</Triggers>
```

### MissionCompleted

Activates when a mission completes.

**Optional options**

- `MissionTypeID` **[Optional]:** The `TypeID` of the mission that must have completed.
- `Outcome` **[Optional]:** Accepts `Success`, `Failed`, or `Foiled`.
- `CompletionReason` **[Optional]:** Accepts `None`, `Success`, `Failure`, `Foiled`, `TargetUnavailable`, `TargetChangedSides`, `NoResearchFacilities`, `ResearchProgress`, `ResearchBreakthrough`, or `UprisingProgress`.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Participants` **[Optional]:** Activates when any actual mission participant matches any direct
  `SelectOfficers` or `SelectSpecialForces` selector. These selectors support `InstanceID`,
  `OwnerFactionInstanceID`, and `PlanetInstanceID`; `SelectOfficers` also supports `IsCaptured`.
- `Bindings` **[Optional]:** Supports `Mission`, `MissionName`, `MissionTypeID`, `TargetName`, `Location`, `ReturnDestination`, `Participants`, `Outcome`, `CompletionReason`, and `CanContinue`.

```xml
<Triggers>
  <MissionCompleted MissionTypeID="Sabotage" Outcome="Success">
    <Participants>
      <SelectOfficers InstanceID="HAN_SOLO"/>
      <SelectOfficers InstanceID="LEIA_ORGANA"/>
    </Participants>
  </MissionCompleted>
</Triggers>
```

## Officer

### OfficerCaptureChanged

Activates when an officer is captured or freed.

**Optional options**

- `OfficerInstanceID` **[Optional]:** The `InstanceID` of the officer whose capture state must have changed.
- `IsCaptured` **[Optional]:** Use `true` for capture or `false` for release.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Officer`, `IsCaptured`, `LinkedOfficer`, and `Context`.

```xml
<Triggers>
  <OfficerCaptureChanged OfficerInstanceID="HAN_SOLO" IsCaptured="true"/>
</Triggers>
```

### OfficerKilled

Activates when an officer is killed.

**Optional options**

- `OfficerInstanceID` **[Optional]:** The `InstanceID` of the officer who must have been killed.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Officer`, `Assassin`, and `Context`.

```xml
<Triggers>
  <OfficerKilled OfficerInstanceID="EMPEROR_PALPATINE"/>
</Triggers>
```

### OfficerInjuryChanged

Activates when an officer is injured or fully recovers. Full recovery reports `Severity` of zero.

**Optional options**

- `OfficerInstanceID` **[Optional]:** The `InstanceID` of the affected officer.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Officer` and `Severity`.

```xml
<Triggers>
  <OfficerInjuryChanged OfficerInstanceID="LUKE_SKYWALKER"/>
</Triggers>
```

### OfficerRecruited

Activates when an officer is recruited.

**Optional options**

- `OfficerInstanceID` **[Optional]:** The `InstanceID` of the officer who must have been recruited.
- `FactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have recruited the officer.
- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the planet where recruitment must have occurred.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Officer`, `Faction`, and `Planet`.

```xml
<Triggers>
  <OfficerRecruited OfficerInstanceID="HAN_SOLO" FactionInstanceID="FNALL1"/>
</Triggers>
```

### ForceDiscoveryChanged

Activates when an officer starts searching for Force users or when a Force user is discovered. Starting a campaign as a known Force user does not count as a discovery.

**Optional options**

- `OfficerInstanceID` **[Optional]:** Identifies the searching officer at the start of a search or the discovered officer on success.
- `DiscovererInstanceID` **[Optional]:** The `InstanceID` of the officer who must have made the discovery.
- `EventType` **[Optional]:** Use `DiscoveringForceUser` for the start of a search or `ForceUserDiscovered` for a successful discovery.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Officer`, `Discoverer`, `ForceRank`, and `EventType`.

```xml
<Triggers>
  <ForceDiscoveryChanged OfficerInstanceID="LEIA_ORGANA"
                         EventType="ForceUserDiscovered"/>
</Triggers>
```

### ForceRankChanged

Activates when training or experience crosses a campaign Force rank threshold. A gain within one rank produces no transition. Crossing several thresholds produces one transition to the final rank.

**Optional options**

- `OfficerInstanceID` **[Optional]:** The `InstanceID` of the officer whose rank changed.
- `PreviousRank` **[Optional]:** The rank before the change.
- `Rank` **[Optional]:** The rank after the change. Both rank filters accept `None`, `Novice`, `Trainee`, `ForceStudent`, `ForceKnight`, or `ForceMaster`.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Officer`, `PreviousForceRank`, and `ForceRank`. The last two are numeric ratings.

```xml
<Triggers>
  <ForceRankChanged Rank="ForceKnight"/>
</Triggers>
```

### OfficerCommandChanged

Activates when an officer takes command or is relieved of command.

**Optional options**

- `OfficerInstanceID` **[Optional]:** The `InstanceID` of the officer taking or leaving the post.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Officer`, `Context`, and `CommandTarget`. `Context` identifies the affected fleet or planet. `CommandTarget` is empty on relief.

```xml
<Triggers>
  <OfficerCommandChanged OfficerInstanceID="HAN_SOLO"/>
</Triggers>
```

### OfficerRankChanged

Activates when an officer’s military rank changes. Replacing an incumbent can produce a separate change for each officer.

**Optional options**

- `OfficerInstanceID` **[Optional]:** The `InstanceID` of the officer whose rank changed.
- `PreviousRank` **[Optional]:** The rank before the change.
- `Rank` **[Optional]:** The rank after the change. Both rank filters accept `Commander`, `Admiral`, `General`, or `None`. Use `None` for an officer without a command.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Officer`, `PreviousRank`, and `Rank`.

```xml
<Triggers>
  <OfficerRankChanged Rank="Admiral"/>
</Triggers>
```

## Unit lifecycle

### UnitOwnershipChanged

Activates after a unit changes owner.

**Optional options**

- `UnitInstanceID` **[Optional]:** The `InstanceID` of the unit whose ownership must have changed.
- `PreviousOwnerFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have previously owned the unit.
- `NewOwnerFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must now own the unit.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Unit`, `PreviousOwner`, and `NewOwner`.

```xml
<Triggers>
  <UnitOwnershipChanged UnitInstanceID="CAPTURED_SHIP"
                        NewOwnerFactionInstanceID="FNALL1"/>
</Triggers>
```

### UnitDestroyed

Activates when a unit is destroyed by any supported destruction path.

**Optional options**

- `UnitInstanceID` **[Optional]:** The `InstanceID` of the unit that must have been destroyed.
- `Reason` **[Optional]:** Accepts `Direct`, `Arrival`, `Maintenance`, `Sabotage`, `Combat`, or `Detection`.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Unit`, `DestroyedBy`, `Context`, and `Reason`.

```xml
<Triggers>
  <UnitDestroyed UnitInstanceID="DEATH_STAR" Reason="Sabotage"/>
</Triggers>
```

### UnitArrived

Activates when a unit finishes movement.

**Optional options**

- `UnitInstanceID` **[Optional]:** The `InstanceID` of the unit that must have arrived.
- `DestinationInstanceID` **[Optional]:** The `InstanceID` of the destination where the unit must have arrived.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Unit`, `Destination`, `OffMapDestination`, and `MovementGroupID`.

```xml
<Triggers>
  <UnitArrived UnitInstanceID="EMPEROR_PALPATINE"
               DestinationInstanceID="CORUSCANT"/>
</Triggers>
```

## Combat

### SpaceCombatCompleted

Activates after a space battle resolves.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the planet where combat must have occurred.
- `AttackerFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have attacked.
- `DefenderFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have defended.
- `Winner` **[Optional]:** Accepts `Attacker`, `Defender`, or `Draw`.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `AttackerFleet`, `DefenderFleet`, `Planet`, and `Winner`.

```xml
<Triggers>
  <SpaceCombatCompleted PlanetInstanceID="ENDOR" Winner="Attacker"/>
</Triggers>
```

### BombardmentCompleted

Activates after bombardment resolves.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the planet that must have been bombarded.
- `AttackerFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have bombarded the planet.
- `DefenderFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have defended the planet.
- `Type` **[Optional]:** Accepts `Military`, `Civilian`, `General`, or `DestroyPlanet`.
- `PlanetDestroyed` **[Optional]:** Limits the trigger by whether the planet was destroyed.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Planet`, `AttackingFaction`, `Type`, and `PlanetDestroyed`.

```xml
<Triggers>
  <BombardmentCompleted PlanetInstanceID="ALDERAAN"
                        Type="DestroyPlanet"
                        PlanetDestroyed="true"/>
</Triggers>
```

### PlanetaryAssaultCompleted

Activates after a planetary assault resolves.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the planet where the assault must have occurred.
- `AttackerFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have launched the assault.
- `DefenderFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have defended against the assault.
- `Success` **[Optional]:** Limits the trigger by assault success.
- `BlockedByShields` **[Optional]:** Limits the trigger by whether shields prevented the assault.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Planet`, `AttackingFaction`, `Success`, and `BlockedByShields`.

```xml
<Triggers>
  <PlanetaryAssaultCompleted PlanetInstanceID="HOTH"
                             AttackerFactionInstanceID="FNEMP1"
                             Success="true"/>
</Triggers>
```

### DuelCompleted

Activates after a duel resolves.

Actions run synchronously before mission processing continues. When another event requests the
duel, `HasEventActivated` and `IsEventComplete` can observe that event's committed activation and
completion state.

**Optional options**

- `FirstOfficerInstanceID` **[Optional]:** The `InstanceID` of the first officer who must have participated in the duel.
- `SecondOfficerInstanceID` **[Optional]:** The `InstanceID` of the second officer who must have participated in the duel.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `EncounteredParticipant`, `OpposingParticipant`,
  `EncounteredParticipantInstanceID`, `OpposingParticipantInstanceID`,
  `EncounteredParticipantOwnerInstanceID`, `OpposingParticipantOwnerInstanceID`,
  `EncounteredParticipantDefeated`, `OpposingParticipantDefeated`, `Location`, `ImagePath`, and
  `AudioPath`. Officer-only encounters also expose the compatibility arguments `FirstOfficer`,
  `SecondOfficer`, `FirstOfficerInstanceID`, `SecondOfficerInstanceID`,
  `FirstOfficerOwnerInstanceID`, `SecondOfficerOwnerInstanceID`, `FirstOfficerCaptured`,
  `FirstOfficerInjury`, and `SecondOfficerInjury`.

```xml
<Triggers>
  <DuelCompleted FirstOfficerInstanceID="LUKE_SKYWALKER"
                 SecondOfficerInstanceID="DARTH_VADER">
    <Bindings>
      <Bind Argument="EncounteredParticipant" As="$participant"/>
      <Bind Argument="OpposingParticipant" As="$opponent"/>
      <Bind Argument="OpposingParticipantDefeated" As="$opponentDefeated"/>
      <Bind Argument="ImagePath" As="$imagePath"/>
      <Bind Argument="AudioPath" As="$audioPath"/>
    </Bindings>
  </DuelCompleted>
</Triggers>
```

## Manufacturing

### ManufacturingOrderPlaced

Activates when a faction places a manufacturing order. The unit and its intended destination are available before construction finishes.

**Optional options**

- `FactionInstanceID` **[Optional]:** The `InstanceID` of the faction placing the order.
- `UnitInstanceID` **[Optional]:** The `InstanceID` of the unit ordered.
- `LocationInstanceID` **[Optional]:** The `InstanceID` of the intended destination.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Faction`, `DeployedObject`, and `Location`.

```xml
<Triggers>
  <ManufacturingOrderPlaced FactionInstanceID="FNALL1"
                            LocationInstanceID="YAVIN">
    <Bindings>
      <Bind Argument="DeployedObject" As="$unit"/>
      <Bind Argument="Location" As="$location"/>
    </Bindings>
  </ManufacturingOrderPlaced>
</Triggers>
```

### UnitQueuedForProduction

Activates when a unit enters its production queue, before construction finishes.

**Optional options**

- `UnitInstanceID` **[Optional]:** The `InstanceID` of the unit added to the queue.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `Unit`.

```xml
<Triggers>
  <UnitQueuedForProduction UnitInstanceID="ROGUE_SQUADRON"/>
</Triggers>
```

### ManufacturingQueueEmptied

Activates when a production queue becomes empty. Completing the last item, clearing the queue, or losing the last queued unit can cause this.

**Optional options**

- `ProductionPlanetInstanceID` **[Optional]:** The `InstanceID` of the production planet.
- `FactionInstanceID` **[Optional]:** The `InstanceID` of the faction that owns the planet.
- `ManufacturingType` **[Optional]:** Accepts `Ship`, `Troop`, or `Building`.
- `SourceEventInstanceID` **[Optional]:** The `InstanceID` of the authored event that must have produced the result.
- `Bindings` **[Optional]:** Supports `ProductionPlanet`, `Faction`, and `ManufacturingType`.

```xml
<Triggers>
  <ManufacturingQueueEmptied FactionInstanceID="FNALL1" ManufacturingType="Ship"/>
</Triggers>
```

---

<p align="center"><a href="Events/Schedules.md">← Schedules</a> · <a href="Events/Index.md">Event guide</a> · <a href="Conditionals.md">Conditionals →</a></p>
