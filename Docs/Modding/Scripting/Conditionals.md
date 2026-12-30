# Conditionals

Conditionals inspect game state without changing it. Every top-level conditional must pass before
an event activates.

Conditionals that name an object by `InstanceID` inspect retained inactive objects as well as active
objects. Use `IsActive` when activity itself is part of the condition.

```xml
<Conditionals>
  <IsOwned PlanetInstanceID="NABOO" FactionInstanceID="FNALL1"/>
  <Not>
    <Any>
      <IsCaptured OfficerInstanceID="LEIA_ORGANA"/>
      <IsOnMission UnitInstanceID="LEIA_ORGANA"/>
      <IsInTransit UnitInstanceID="LEIA_ORGANA"/>
    </Any>
  </Not>
</Conditionals>
```

Sibling conditionals are ANDed. Use `Any` for OR, `Not` for negation, `All` for an explicit AND, and
`Xor` when exactly one nested conditional must pass.

## Collections and logic

### Conditionals

`Conditionals` is the XML collection used at the top level of an event. It accepts zero or more
conditionals and passes when all of them pass. An empty collection does not block execution.

**Optional options**

- Child conditionals **[Optional]:** Siblings are combined using AND.

```xml
<Conditionals>
  <IsOwned PlanetInstanceID="NABOO"/>
</Conditionals>
```

### All

`All` passes when every nested conditional passes.

**Required options**

- Child conditionals **[Required]:** One or more; every child must pass.

```xml
<All>
  <IsOwned PlanetInstanceID="NABOO" FactionInstanceID="FNALL1"/>
  <HasBuildingType Type="Defense"/>
</All>
```

### Any

`Any` passes when at least one nested conditional passes.

**Required options**

- Child conditionals **[Required]:** One or more; at least one child must pass.

```xml
<Any>
  <IsCaptured OfficerInstanceID="HAN_SOLO"/>
  <IsKilled OfficerInstanceID="HAN_SOLO"/>
</Any>
```

### Not

`Not` passes when every nested conditional fails.

**Required options**

- Child conditionals **[Required]:** One or more; every child must fail.

```xml
<Not>
  <IsInTransit UnitInstanceID="HAN_SOLO"/>
  <IsOnMission UnitInstanceID="HAN_SOLO"/>
</Not>
```

### Xor

`Xor` passes when exactly one nested conditional passes.

**Required options**

- Child conditionals **[Required]:** One or more; exactly one child must pass.

```xml
<Xor>
  <IsCaptured OfficerInstanceID="HAN_SOLO"/>
  <IsInTransit UnitInstanceID="HAN_SOLO"/>
</Xor>
```

## Time and event state

### TickCount

Compares the current campaign tick.

**Required options**

- `Comparison` **[Required]:** `Equal`, `NotEqual`, `GreaterThan`, `GreaterThanOrEqual`, `LessThan`, or `LessThanOrEqual`.
- `Ticks` **[Required]:** Non-negative integer.

```xml
<TickCount Comparison="GreaterThanOrEqual" Ticks="500"/>
```

### HasEventActivated

Passes after the referenced event has activated at least once.

**Required options**

- `EventInstanceID` **[Required]:** The `InstanceID` of the event to evaluate.

```xml
<HasEventActivated EventInstanceID="EVENT_A"/>
```

### IsEventComplete

Passes when the referenced event can no longer activate because it reached `MaximumActivations`,
matched a recurring schedule's `Until`, or completed a one-shot schedule.

**Required options**

- `EventInstanceID` **[Required]:** The `InstanceID` of the event to evaluate.

```xml
<IsEventComplete EventInstanceID="EVENT_B"/>
```

### EvaluateEventVariable

Compares a saved integer event variable.

**Required options**

- `Key` **[Required]:** The persistent key of the event variable to evaluate.
- `Comparison` **[Required]:** `Equal`, `NotEqual`, `GreaterThan`, `GreaterThanOrEqual`, `LessThan`, or `LessThanOrEqual`.
- `CompareTo` **[Required]:** The integer to compare against.

```xml
<EvaluateEventVariable Key="naboo.attacks"
                       Comparison="GreaterThanOrEqual"
                       CompareTo="3"/>
```

## Binding values

### EvaluateBinding

Compares a scalar binding with an authored value or another scalar binding. The binding may come
from a trigger or a top-level typed value source. Faction bindings compare by instance ID, so a
faction can be compared with another faction or its ID. Ordered comparisons require numeric values.

**Required options**

- `Binding` **[Required]:** `$alias` reference.
- `Comparison` **[Required]:** `Equal`, `NotEqual`, `GreaterThan`, `GreaterThanOrEqual`, `LessThan`, or `LessThanOrEqual`.
- Comparison value **[Required]:** Provide exactly one:
  - `CompareTo`: The authored scalar value to compare against.
  - `CompareToBinding`: The `$alias` of another compatible scalar binding.

```xml
<!-- Given a MissionCompleted trigger that binds Outcome as missionOutcome. -->
<EvaluateBinding Binding="$missionOutcome" Comparison="Equal" CompareTo="Success"/>
```

```xml
<!-- Given top-level bindings named hanCombat and vaderForce. -->
<EvaluateBinding Binding="$hanCombat"
                 Comparison="GreaterThan"
                 CompareToBinding="$vaderForce"/>
```

### BindingIncludesUnit

Passes when a bound collection contains the named unit.

**Required options**

- `Binding` **[Required]:** `$alias` reference to a collection.
- `UnitInstanceID` **[Required]:** The `InstanceID` of the unit to evaluate.

```xml
<!-- Given a MissionCompleted trigger that binds Participants as missionParticipants. -->
<BindingIncludesUnit Binding="$missionParticipants" UnitInstanceID="LUKE_SKYWALKER"/>
```

## Ownership and support

### IsOwned

Passes when the selected planet has a non-neutral owner.

**Required options**

- Planet source **[Required]:** Provide exactly one:
  - `PlanetInstanceID`: The `InstanceID` of the planet to evaluate.
  - `PlanetBinding`: A binding that resolves the planet to evaluate.

**Optional options**

- `FactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must own the planet.

```xml
<IsOwned PlanetInstanceID="NABOO" FactionInstanceID="FNALL1"/>
```

### RollAgainstPopularSupport

Rolls a random percentage against the selected faction's current support on a planet.

**Required options**

- `FactionInstanceID` **[Required]:** The `InstanceID` of the faction whose support is evaluated.
- Planet source **[Required]:** Provide exactly one:
  - `PlanetInstanceID`: The `InstanceID` of the planet to evaluate.
  - `PlanetBinding`: A binding that resolves the planet to evaluate.

```xml
<RollAgainstPopularSupport PlanetBinding="$planet" FactionInstanceID="FNALL1"/>
```

## Location and scene relationships

### IsAtLocation

Passes when the unit is the location itself or is contained anywhere beneath it.

**Required options**

- Unit source **[Required]:** Provide one child element:
  - `UnitInstanceID`: The `InstanceID` of the unit whose location is evaluated.
  - `UnitBinding`: A binding that resolves the unit whose location is evaluated.
- Location source **[Required]:** Provide one child element:
  - `LocationInstanceID`: The `InstanceID` of the location that must contain the unit.
  - `LocationBinding`: A binding that resolves the location that must contain the unit.

```xml
<IsAtLocation>
  <UnitBinding>$officer</UnitBinding>
  <LocationBinding>$planet</LocationBinding>
</IsAtLocation>
```

### HasParent

Passes when a node's immediate parent is the specified scene node. Use this when containment through
a fleet, ship, or mission should not count as a match.

**Required options**

- Unit source **[Required]:** Provide one:
  - `UnitInstanceID`: The `InstanceID` of the child unit to evaluate.
  - `UnitBinding`: A binding that resolves the child unit to evaluate.
- Parent source **[Required]:** Provide one:
  - `ParentInstanceID`: The `InstanceID` required as the unit's immediate parent.
  - `ParentBinding`: A binding that resolves the required immediate parent.

```xml
<HasParent UnitBinding="$officer" ParentBinding="$planet"/>
```

### ShareParent

Passes when every listed unit has the exact same immediate parent.

**Required options**

- Unit sources **[Required]:** Supply at least two distinct units using either or both:
  - `Units`: Child containing `Unit` elements. Each `UnitInstanceID` identifies one unit.
  - Direct selector elements: Select units dynamically, including from a binding. See
    [Selectors](Selectors.md).

```xml
<ShareParent>
  <SelectBinding Binding="$participants"/>
</ShareParent>
```

### ShareAncestor

Passes when every listed unit shares the same nearest ancestor of the requested scene type.

**Required options**

- `Type` **[Required]:** `Galaxy`, `PlanetSector`, `Planet`, `Fleet`, `Mission`, or `CapitalShip`.
- Unit sources **[Required]:** Supply at least two distinct units using either or both:
  - `Units`: Child containing `Unit` elements. Each `UnitInstanceID` identifies one unit.
  - Direct selector elements: Select units dynamically, including from a binding. See
    [Selectors](Selectors.md).

```xml
<ShareAncestor Type="Planet">
  <SelectBinding Binding="$participants"/>
</ShareAncestor>
```

### AreOnOpposingFactions

Passes when exactly two supplied units exist and have different owners.

**Required options**

- Unit sources **[Required]:** Supply exactly two distinct units using either or both:
  - `UnitInstanceIDs`: Contains `String` values holding unit `InstanceID` values.
  - Direct selector elements: Select units dynamically, including from a binding. See
    [Selectors](Selectors.md).

```xml
<AreOnOpposingFactions>
  <SelectBinding Binding="$combatants"/>
</AreOnOpposingFactions>
```

## Unit and officer state

### IsActive

Passes when the scene node participates in normal gameplay queries. Inactive nodes remain retained and can still be inspected by conditionals that explicitly support them.

**Required options**

- Node source **[Required]:** Provide one:
  - `NodeInstanceID`: The `InstanceID` of the scene node to evaluate.
  - `NodeBinding`: A binding that resolves the scene node to evaluate.

```xml
<IsActive NodeBinding="$unit"/>
```

### IsOnMission

Passes when the unit has a mission parent.

**Required options**

- Unit source **[Required]:** Provide one:
  - `UnitInstanceID`: The `InstanceID` of the unit to evaluate.
  - `UnitBinding`: A binding that resolves the unit to evaluate.

```xml
<IsOnMission UnitBinding="$officer"/>
```

### IsInTransit

Passes when the unit currently has movement state.

**Required options**

- Unit source **[Required]:** Provide one:
  - `UnitInstanceID`: The `InstanceID` of the unit to evaluate.
  - `UnitBinding`: A binding that resolves the unit to evaluate.

```xml
<IsInTransit UnitBinding="$officer"/>
```

### IsCaptured

Passes when the officer is captured.

**Required options**

- Officer source **[Required]:** Provide exactly one:
  - `OfficerInstanceID`: The `InstanceID` of the officer to evaluate.
  - `OfficerBinding`: A binding that resolves the officer to evaluate.

**Optional options**

- `CaptorFactionInstanceID` **[Optional]:** The `InstanceID` of the faction that must have captured the officer.

```xml
<IsCaptured OfficerInstanceID="HAN_SOLO"/>
<IsCaptured OfficerInstanceID="HAN_SOLO" CaptorFactionInstanceID="FNEMP1"/>
```

### IsKilled

Passes when the officer is killed.

**Required options**

- Officer source **[Required]:** Provide exactly one:
  - `OfficerInstanceID`: The `InstanceID` of the officer to evaluate.
  - `OfficerBinding`: A binding that resolves the officer to evaluate.

```xml
<IsKilled OfficerInstanceID="HAN_SOLO"/>
```

### IsInjured

Passes when the officer is injured.

**Required options**

- Officer source **[Required]:** Provide exactly one:
  - `OfficerInstanceID`: The `InstanceID` of the officer to evaluate.
  - `OfficerBinding`: A binding that resolves the officer to evaluate.

```xml
<IsInjured OfficerInstanceID="HAN_SOLO"/>
```

### IsForceEligible

Passes when the officer is eligible to use and develop Force ability.

**Required options**

- Officer source **[Required]:** Provide exactly one:
  - `OfficerInstanceID`: The `InstanceID` of the officer to evaluate.
  - `OfficerBinding`: A binding that resolves the officer to evaluate.

```xml
<IsForceEligible OfficerInstanceID="LUKE_SKYWALKER"/>
```

### IsForceSensitive

Passes when the officer has latent Force potential, whether or not that potential has been revealed.

**Required options**

- Officer source **[Required]:** Provide exactly one:
  - `OfficerInstanceID`: The `InstanceID` of the officer to evaluate.
  - `OfficerBinding`: A binding that resolves the officer to evaluate.

```xml
<IsForceSensitive OfficerInstanceID="LEIA_ORGANA"/>
```

### HasOfficerTrait

Passes when an officer has the specified authored or event-granted trait.

**Required options**

- Officer source **[Required]:** Provide exactly one:
  - `OfficerInstanceID`: The `InstanceID` of the officer to evaluate.
  - `OfficerBinding`: A binding that resolves the officer to evaluate.
- `TraitID` **[Required]:** The identifier of the trait the officer must currently have.

```xml
<HasOfficerTrait OfficerBinding="$officer" TraitID="DUELIST"/>
```

### HasOfficerRank

Passes when the officer holds the specified military rank.

**Required options**

- Officer source **[Required]:** Provide exactly one:
  - `OfficerInstanceID`: The `InstanceID` of the officer to evaluate.
  - `OfficerBinding`: A binding that resolves to the officer to evaluate.
- `Rank` **[Required]:** Accepts `Commander`, `Admiral`, `General`, or `None` for no command.

Use `OfficerInstanceID` in reservation release conditions because event bindings expire after activation.

```xml
<HasOfficerRank OfficerBinding="$officer" Rank="Admiral"/>
```

## Ratings, Force, and planet state

### HasForceRank

Compares an officer's effective Force rank against a named rank.

**Required options**

- Officer source **[Required]:** Provide exactly one:
  - `OfficerInstanceID`: The `InstanceID` of the officer to evaluate.
  - `OfficerBinding`: A binding that resolves the officer to evaluate.
- `Comparison` **[Required]:** `Equal`, `NotEqual`, `GreaterThan`, `GreaterThanOrEqual`, `LessThan`, or `LessThanOrEqual`.
- `Rank` **[Required]:** `None`, `Novice`, `Trainee`, `ForceStudent`, `ForceKnight`, or `ForceMaster`.

```xml
<HasForceRank OfficerInstanceID="LUKE_SKYWALKER"
              Comparison="GreaterThanOrEqual"
              Rank="ForceKnight"/>
```

### HasStarfighterTypes

Passes when the selected faction has at least one completed squadron of each requested type at the selected planet. Squadrons aboard stationary carriers count. Squadrons in transit do not.

**Required options**

- `PlanetInstanceID` **[Required]:** The `InstanceID` of the planet to evaluate.
- `OwnerFactionInstanceID` **[Required]:** The `InstanceID` of the faction that owns the squadrons.
- `TypeIDs` **[Required]:** One or more `TypeID` elements identifying the required starfighter types.

```xml
<Conditionals>
  <HasStarfighterTypes PlanetInstanceID="NABOO" OwnerFactionInstanceID="FNALL1">
    <TypeIDs>
      <TypeID>SFAL01</TypeID>
      <TypeID>SFAL02</TypeID>
    </TypeIDs>
  </HasStarfighterTypes>
</Conditionals>
```

### HasBuildingType

Passes when the selected planet contains a completed building of the requested type.

**Required options**

- `Type` **[Required]:** `Mine`, `Refinery`, `Shipyard`, `TrainingFacility`, `ConstructionFacility`, `Defense`, `Weapon`, or `Headquarters`.
- Planet source **[Required]:** Provide exactly one:
  - `PlanetInstanceID`: The `InstanceID` of the planet to evaluate.
  - `PlanetBinding`: A binding that resolves the planet to evaluate.

```xml
<Conditionals>
  <HasBuildingType Type="Defense" PlanetInstanceID="NABOO"/>
</Conditionals>
```

---

<p align="center"><a href="Triggers.md">← Triggers</a> · <a href="Events/Index.md">Event guide</a> · <a href="Actions.md">Actions →</a></p>
