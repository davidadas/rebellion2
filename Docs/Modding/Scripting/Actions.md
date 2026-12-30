# Actions

Actions change game state. They execute from top to bottom against one shared context, so later
actions observe earlier state changes.

Direct `InstanceID` and binding targets resolve retained inactive objects. Collection selectors are
active-only unless `IncludeInactive="true"` is set. Actions that inherently require active
participation, such as `SendUnits` and `TriggerDuel`, still reject inactive targets.

Requests and results produced by event actions retain the source event's `InstanceID`. They can
activate other result-triggered events, but they do not generate automatic strategy messages.
Use `SendMessage` when the event should communicate with a player.

Every action belongs inside an event's `Actions` collection:

```xml
<Actions>
  <SetEventVariable>
    <Key>example.activations</Key>
    <Operation>Add</Operation>
    <Operand>1</Operand>
  </SetEventVariable>
  <SendMessage RecipientFactionInstanceID="FNALL1" Type="Advice">
    <Subject>Event executed</Subject>
    <Body>The action list ran in authored order.</Body>
  </SendMessage>
</Actions>
```

## Flow and event state

### If

Conditionally executes one action collection.

**Required options**

- `Conditionals` **[Required]:** The conditionals that determine which branch executes.
- `Actions` **[Required]:** The actions to execute when every conditional passes.

**Optional options**

- `Else` **[Optional]:** The actions to execute when any conditional fails.

```xml
<If>
  <Conditionals>
    <IsCaptured OfficerInstanceID="HAN_SOLO"/>
  </Conditionals>
  <Actions>
    <SendMessage RecipientFactionInstanceID="FNALL1" Type="Mission">
      <Subject>Han is a captive</Subject>
      <Body>A rescue may now be attempted.</Body>
    </SendMessage>
  </Actions>
  <Else>
    <SetDisplayStatus TargetInstanceID="HAN_SOLO" Status="Available"/>
  </Else>
</If>
```

### RollOutcome

Executes one randomly selected eligible outcome.

**Required options**

- `Outcomes` **[Required]:** One or more outcomes from which to choose.
- `Weight` **[Required]:** The positive relative selection weight assigned to an `Outcome`.
- `Actions` **[Required]:** The actions to execute when an `Outcome` is selected.

**Optional options**

- `Conditionals` **[Optional]:** The conditionals an `Outcome` must satisfy to be eligible.

Outcomes whose conditionals fail are excluded. Weights are relative, so weights `30` and `70` produce
a 30/70 split. The action does nothing when no outcome remains eligible.

```xml
<RollOutcome>
  <Outcomes>
    <Outcome Weight="30">
      <Actions>
        <ChangeRawResourceNodes PlanetInstanceID="NABOO">
          <Amount>1</Amount>
        </ChangeRawResourceNodes>
      </Actions>
    </Outcome>
    <Outcome Weight="70">
      <Actions>
        <SendMessage RecipientFactionInstanceID="FNALL1" Type="Resource">
          <Subject>No discovery</Subject>
          <Body>The survey found no useful deposits.</Body>
        </SendMessage>
      </Actions>
    </Outcome>
  </Outcomes>
</RollOutcome>
```

### RollChance

Executes an action collection when one probability roll succeeds.

**Required options**

- `Actions` **[Required]:** The actions executed when the probability roll succeeds.
- Probability source **[Required]:** Provide exactly one:
  - `Probability`: A fixed probability from `0` through `1`.
  - `ProbabilityBinding`: A binding containing a probability from `0` through `1`.
  - `RollDouble`: Generates the probability from its inclusive `Minimum` and exclusive `Maximum`.

```xml
<RollChance Probability="0.25">
  <Actions>
    <SendMessage RecipientFactionInstanceID="FNALL1" Type="Advice">
      <Subject>Discovery</Subject>
      <Body>Scouts discovered something useful.</Body>
    </SendMessage>
  </Actions>
</RollChance>
```

### PerformSkillCheck

Executes success or failure actions from an officer rating check.

**Required options**

- `OfficerInstanceID` **[Required]:** The `InstanceID` of the officer whose rating is checked.
- `Rating` **[Required]:** The officer rating used for the check: `Diplomacy`, `Espionage`, `Combat`, `Leadership`, `ShipResearch`, `TroopResearch`, or `FacilityResearch`.
- `ProbabilityTable` **[Required]:** The name of the mission probability table used for the check.

**Optional options**

- `RatingMultiplier` **[Optional]:** The nonzero multiplier applied to the effective rating; defaults to `1`.
- `OnSuccess` **[Optional]:** The actions to execute when the check succeeds.
- `OnFailure` **[Optional]:** The actions to execute when the check fails.

The check looks up the named mission probability table using the officer's effective rating
multiplied by `RatingMultiplier`. It does not emit a separate result.

```xml
<PerformSkillCheck OfficerInstanceID="HAN_SOLO"
                   Rating="Combat"
                   ProbabilityTable="Abduction"
                   RatingMultiplier="-1">
  <OnSuccess>
    <SetCaptureStatus OfficerInstanceID="HAN_SOLO"
                      IsCaptured="true"
                      CaptorFactionInstanceID="FNEMP1"/>
  </OnSuccess>
  <OnFailure>
    <SendMessage RecipientFactionInstanceID="FNALL1"
                 SubjectInstanceID="HAN_SOLO"
                 Type="Mission">
      <Subject>Han evades capture</Subject>
      <Body>The attackers failed to capture Han Solo.</Body>
    </SendMessage>
  </OnFailure>
</PerformSkillCheck>
```

### SetEventVariable

Updates a saved integer shared by all events.

**Required options**

- `Key` **[Required]:** The persistent key identifying the event variable.
- Operand source **[Required]:** Provide exactly one:
  - `Operand`: The fixed integer used by the selected operation.
  - `OperandBinding`: A binding containing the operation's integer.
  - `RollInteger`: Generates the operation's integer from its inclusive `Minimum` and `Maximum`.

**Optional options**

- `Operation` **[Optional]:** The operation applied to the variable: `Set`, `Add`, `Minimum`, or `Maximum`; defaults to `Set`.

```xml
<SetEventVariable>
  <Key>naboo.attacks</Key>
  <Operation>Add</Operation>
  <Operand>1</Operand>
</SetEventVariable>
```

Use [`EvaluateEventVariable`](Conditionals.md) to read the value from a conditional.

## Information and messages

### RevealToFaction

Provides a faction with current intelligence about selected game objects.

**Required options**

- `FactionInstanceID` **[Required]:** The `InstanceID` of the faction receiving the intelligence.
- Intelligence source **[Required]:** Provide exactly one:
  - `Targets`: Selectors identifying individual game objects to reveal.
  - `Category`: One of the intelligence categories listed below, with exactly one
    `PlanetInstanceID` or `PlanetBinding` identifying the planet to observe.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The planet to observe when using `Category`; required when
  `PlanetBinding` is omitted. Do not supply both planet references.
- `PlanetBinding` **[Optional]:** A bound planet to observe when using `Category`; required when
  `PlanetInstanceID` is omitted.
- `IncludeDescendants` **[Optional]:** For officer, regiment, special-forces, and starfighter
  categories, include units inside fleets, ships, and missions; defaults to `true`. Set `false`
  to restrict individual unit-category reports to units directly stationed on the planet. Fleet
  and capital-ship hierarchy reports retain their documented cargo behavior.

```xml
<RevealToFaction FactionInstanceID="FNALL1">
  <Targets>
    <SelectCapitalShips PlanetInstanceID="CORUSCANT"
                        OwnerFactionInstanceID="FNEMP1"
                        ManufacturingStatus="Complete"/>
    <SelectOfficers PlanetInstanceID="CORUSCANT"
                    OwnerFactionInstanceID="FNEMP1"/>
  </Targets>
</RevealToFaction>
```

If the selectors resolve no observations, the action does nothing.

Selection granularity controls what is recorded. A planet records its current planet-level state,
and a planet sector records that state for each of its planets. A fleet records its complete ship
and cargo hierarchy. Selecting one capital ship records that ship without unselected cargo;
selecting a carried officer, regiment, special-forces unit, or starfighter records that subject and
only the parent structure needed to locate it. Buildings, missions, and manufacturing orders are
recorded individually.

Category reports refresh one kind of planet intelligence while retaining unrelated remembered
information. Omit `Targets` when using this form:

```xml
<RevealToFaction FactionInstanceID="FNALL1"
                 PlanetInstanceID="CORUSCANT"
                 Category="PlanetResources"/>
```

A scoped event can use its target binding instead of a literal planet ID:

```xml
<RevealToFaction FactionInstanceID="FNALL1"
                 PlanetBinding="$planet"
                 Category="Starfighters"
                 IncludeDescendants="false"/>
```

**Category values**

- `Planet`: Planet control, resources, uprising status, and headquarters status.
- `PlanetControl`: Ownership and popular support.
- `PlanetResources`: Energy capacity and raw-resource nodes.
- `Fleets`: Complete fleet, ship, and cargo hierarchies.
- `CapitalShips`: Capital ships, preserving unreported cargo.
- `Starfighters`: Starfighters.
- `GroundForces`: Regiments and special forces.
- `Regiments`: Regiments only.
- `SpecialForces`: Special-forces units only.
- `Buildings`: All buildings, including planetary defenses and production facilities.
- `PlanetaryDefenses`: Planetary defenses only.
- `ProductionFacilities`: Production facilities only.
- `Officers`: Officers.
- `Missions`: Missions and their participants.
- `Manufacturing`: Manufacturing queues.
- `PlanetMilitaryProduction`: Planet details, capital ships and their combat cargo, stationed
  starfighters and regiments, buildings, and manufacturing queues.
- `All`: Every intelligence category.

### SendMessage

Delivers a strategy message to a faction identified directly or through a binding.

**Required options**

- Recipient **[Required]:** Provide `RecipientFactionInstanceID` or `RecipientFactionBinding`.
  The binding accepts a faction or its instance ID and takes precedence when both are provided.
  If an optional binding has no value, such as the attacker of a neutralized capital, the event
  skips that message and continues with the next action.

**Optional options**

- `SubjectInstanceID` **[Optional]:** The `InstanceID` of the message subject; `SubjectBinding` takes precedence when both are provided.
- `SubjectBinding` **[Optional]:** A binding that resolves the message subject; takes precedence over `SubjectInstanceID`.
- `ShowSubjectImage` **[Optional]:** Whether to use the subject officer's current message image as the overlay; defaults to `false`. Only officer subjects currently provide a subject image, and an explicit `OverlayImage` takes precedence.
- `RelatedSubjectInstanceID` **[Optional]:** The `InstanceID` of a secondary subject associated with the message.
- `RelatedSubjectBinding` **[Optional]:** A scene-node binding for the secondary subject; takes precedence over `RelatedSubjectInstanceID`.
- `LocationInstanceID` **[Optional]:** The `InstanceID` of the message location; `LocationBinding` takes precedence when both are provided.
- `LocationBinding` **[Optional]:** A binding that resolves the message location; takes precedence over `LocationInstanceID`.
- `Type` **[Optional]:** The message category: `PopularSupport`, `Fleet`, `Mission`, `Resource`, `Manufacturing`, `Defense`, `Conflict`, `Story`, or `Advice`; defaults to `Advice`. Use `Story` for narrative event reports. Player chat is separate from campaign messages; `Chat` remains readable for existing data.
- `Subject` **[Optional]:** The message title; supports context tokens such as `{subject}` and `{location}`.
- `Body` **[Optional]:** The message body; supports context tokens such as `{subject}` and `{location}`.
- `BodySections` **[Optional]:** Ordered `Section` entries containing `Text` and optional `Conditionals`.
  Each section whose conditions all pass appends its text after `Body`. Include any spaces or
  newlines in the authored text; sections add no separators automatically.
- `BackgroundImage` **[Optional]:** The message background, supplied by exactly one `Key`, `Path`, or string-valued `Binding`.
- `OverlayImage` **[Optional]:** The `Path` to an explicit message overlay; takes precedence over the image selected by `ShowSubjectImage`.
- `BackgroundAudio` **[Optional]:** The message background audio, supplied by exactly one `Path` or string-valued `Binding`.
- `OfficerVoice` **[Optional]:** Explicit `Path` or `Preset`; presets are `Order`, `PersonnelArrived`, `MissionSuccess`, `MissionFailure`, `MissionAbort`, `Released`, `Recovered`, `EnemyDetected`, `ForceGrowth`, `ForceUserDiscovered`, `TraitorDiscovered`, `RescueAttempt`, `RescueOrder`, and `ForceDiscoveryReport`, and require an officer subject.
- `AdvisorNotification` **[Optional]:** Optional `LifetimeTicks`, `Droid`, and `Protocol` settings plus a `Preset` of `None`, `PositivePopularSupport`, `NegativePopularSupport`, `Manufacturing`, `Research`, `FleetArrived`, `UnitsArrived`, `CapitalShipRepaired`, `StarfighterRepaired`, `Maintenance`, `BlockadeInitiated`, `BlockadeDetected`, `FieldPersonnel`, `AgentReport`, `PlanetaryStatus`, `PrisonerEscaped`, `InterceptedCommunication`, `Bombardment`, `PlanetaryAssault`, `SubjectReport`, `SubjectCaptured`, or `SubjectReleased`.

```xml
<SendMessage RecipientFactionInstanceID="FNALL1"
             SubjectInstanceID="LUKE_SKYWALKER"
             LocationInstanceID="YAVIN"
             Type="Mission"
             ShowSubjectImage="true">
  <Subject>Luke Returns</Subject>
  <Body>Luke has completed his training.</Body>
  <BackgroundImage Key="mission_report"/>
  <BackgroundAudio Path="Pack/Factions/Alliance/Strategy/Messages/Audio/message-faction-report"/>
  <OfficerVoice Path="Pack/Factions/Alliance/Units/Officers/OFAL003/Voice/dagobah-completed-01"/>
  <AdvisorNotification Preset="SubjectReport"/>
</SendMessage>
```

## Planets and resources

### ChangeEnergyCapacity

Adjusts the energy capacity of one or more planets without reducing it below zero.

**Required options**

- Planet source **[Required]:** Provide at least one:
  - `PlanetInstanceID`: The `InstanceID` of a planet to adjust; `PlanetBinding` takes precedence when both attributes are present.
  - `PlanetBinding`: A binding that resolves a planet to adjust; takes precedence over `PlanetInstanceID`.
  - `Planets`: Selectors identifying planets to adjust; may be combined with the direct or bound planet.
- Adjustment source **[Required]:** Provide exactly one:
  - `Amount`: A signed fixed adjustment.
  - `AmountBinding`: A binding containing a signed adjustment.
  - `RollInteger`: Generates a signed adjustment from its inclusive `Minimum` and `Maximum`.
  - `PercentOfCurrent`: A signed percentage of the current value.

```xml
<ChangeEnergyCapacity PlanetInstanceID="NABOO">
  <RollInteger Minimum="1" Maximum="3"/>
</ChangeEnergyCapacity>
```

### ChangePopularSupport

Adjusts one faction's popular support on one or more planets and applies the planet's normal support-rebalancing rules.

**Required options**

- `FactionInstanceID` **[Required]:** The `InstanceID` of the faction whose support changes.
- Planet source **[Required]:** Provide at least one:
  - `PlanetInstanceID`: The `InstanceID` of a planet to adjust.
  - `PlanetBinding`: A binding that resolves a planet to adjust.
  - `Planets`: Selectors identifying planets to adjust.
- Adjustment source **[Required]:** Provide exactly one:
  - `Amount`: A signed fixed adjustment.
  - `AmountBinding`: A binding containing a signed adjustment.
  - `RollInteger`: Generates a signed adjustment from its inclusive `Minimum` and `Maximum`.
  - `PercentOfCurrent`: A signed percentage of the faction's current support.

```xml
<ChangePopularSupport PlanetInstanceID="NABOO" FactionInstanceID="FNALL1">
  <Amount>10</Amount>
</ChangePopularSupport>
```

### ChangeRawResourceNodes

Adjusts the raw-resource nodes of one or more planets without reducing them below zero. It supports the same planet targets and adjustment modes as `ChangeEnergyCapacity`.

```xml
<ChangeRawResourceNodes PlanetBinding="$planet">
  <Amount>1</Amount>
</ChangeRawResourceNodes>
```

### DamagePlanetResources

Randomly removes raw-resource nodes and energy capacity without reducing either below zero.

**Required options**

- Planet source **[Required]:** Provide exactly one:
  - `PlanetInstanceID`: The `InstanceID` of the affected planet.
  - `PlanetBinding`: A binding that resolves the affected planet.
- Loss-probability source **[Required]:** Provide exactly one:
  - `LossProbabilityPerResource`: A fixed probability from `0` through `1`, rolled independently for each current point.
  - `ProbabilityBinding`: A binding containing the per-point probability.
  - `RollDouble`: Generates the per-point probability from its inclusive `Minimum` and exclusive `Maximum`.

**Optional options**

- `MinimumTotalLoss` **[Optional]:** The minimum combined loss, capped by the available points; defaults to `1`.

```xml
<DamagePlanetResources PlanetInstanceID="NABOO"
                       LossProbabilityPerResource="0.05"
                       MinimumTotalLoss="1"/>
```

### SetPopularSupport

Sets one faction's popular support on one or more planets to an absolute value and applies the planet's normal support-rebalancing rules.

**Required options**

- `FactionInstanceID` **[Required]:** The `InstanceID` of the faction whose support is set.
- Planet source **[Required]:** Provide at least one:
  - `PlanetInstanceID`: The `InstanceID` of a planet to update.
  - `PlanetBinding`: A binding that resolves a planet to update.
  - `Planets`: Selectors identifying planets to update.
- Support source **[Required]:** Provide exactly one:
  - `Support`: A fixed support value.
  - `SupportBinding`: A binding containing the support value.
  - `RollInteger`: Generates the support value from its inclusive `Minimum` and `Maximum`.

```xml
<SetPopularSupport PlanetInstanceID="NABOO" FactionInstanceID="FNALL1">
  <Support>50</Support>
</SetPopularSupport>
```

## Units and ownership

### DestroyUnits

Permanently deletes the selected units. Destroying a fleet removes the ships present in it. Ships still under construction or traveling to join it are assigned to a replacement fleet at the same planet.

Destroying a carrier also destroys the fighters, troops and special forces aboard it, along with special forces still training for that ship. Officers follow the normal relocation rules. Incoming units and unfinished fighter and regiment orders divert if another destination is available. Select them explicitly to destroy them too.

**Required options**

- `Units` **[Required]:** The selectors identifying the units to destroy.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The `InstanceID` of the planet recorded as the destruction context; does not filter selected units.
- `PlanetBinding` **[Optional]:** A binding that resolves the planet recorded as the destruction context; takes precedence over `PlanetInstanceID` and does not filter selected units.

```xml
<DestroyUnits>
  <Units>
    <SelectRandom ChancePercent="25" MinimumCount="1" MaximumCount="3">
      <From>
        <SelectBuildings PlanetBinding="$planet" Category="PlanetaryDefense"/>
        <SelectRegiments PlanetBinding="$planet"/>
      </From>
    </SelectRandom>
  </Units>
</DestroyUnits>
```

### ChangeOwner

Transfers selected planets or units to another faction.

**Required options**

- `FactionInstanceID` **[Required]:** The `InstanceID` of the faction receiving ownership.
- Ownership target **[Required]:** Provide exactly one:
  - `Planets`: Selectors identifying planets to transfer.
  - `Units`: Selectors identifying units to transfer.

Planet transfers use planetary-control rules. Unit transfers leave units at their current scene
locations. Only selected nodes change owner.

```xml
<ChangeOwner FactionInstanceID="FNALL1">
  <Units>
    <SelectCapitalShips InstanceID="STAR_DESTROYER_12"/>
    <SelectOfficers InstanceID="OFFICER_7"/>
  </Units>
</ChangeOwner>
```

### AddOfficer

Creates an officer on a planet owned by the receiving faction. Until the action runs, the
officer is absent from the roster and encyclopedia. Event officers cannot be recruited.

**Required options**

- `Officer` **[Required]:** The officer definition, including these elements.
  - `TypeID` identifies the officer's template and encyclopedia entry.
  - `InstanceID` uniquely identifies the officer in the campaign.
  - `OwnerInstanceID` identifies the faction the officer joins.
  - `DisplayName` gives the officer's name.

**Optional options**

- `PlanetInstanceID` **[Optional]:** The planet where the officer joins. If omitted, the action uses faction headquarters or the first owned colony in ordinal `InstanceID` order if headquarters is unavailable.
- Officer settings **[Optional]:** Within `Officer`, you can specify ranks, traits, ratings, research, loyalty, variance, Force settings, AI behavior, artwork, and encyclopedia details.
- `VoiceSet` **[Optional]:** Voice lines within `Officer`, using the categories in [`SetOfficerVoiceSet`](#setofficervoiceset).

```xml
<AddOfficer PlanetInstanceID="NABOO">
  <Officer>
    <TypeID>AGENT_1</TypeID>
    <InstanceID>FIELD_AGENT</InstanceID>
    <OwnerInstanceID>FNALL1</OwnerInstanceID>
    <DisplayName>Field agent</DisplayName>
    <EncyclopediaDescription>A field operative.</EncyclopediaDescription>
  </Officer>
</AddOfficer>
```

If the officer already exists, the specified planet belongs to another faction, or
the faction has no valid destination, the sequence stops before any later messages
or rewards. If no irreversible action has run, the event undoes provisional arrivals
and their random rolls without consuming an activation.

For `Every` and `RandomInterval`, a rejected arrival starts the next interval.
A one-shot schedule remains eligible for retry.

Use `MaximumActivations="1"` to prevent a second attempt to add the same officer. Place
`AddOfficer` before any [`SendMessage`](#sendmessage) that uses the officer as its subject.
The officer's starting attributes are ready for subsequent actions in the same event.
Alternative branches may place the same officer at different planets if their inline
officer definitions are identical. The owner must be a faction in the campaign.

Only the faction that received the officer can see the encyclopedia entry after the
officer joins. This also applies to a separately authored personnel entry with the same
`TypeID`. Discovery stays with that faction if the officer later changes sides.

### PlaceUnits

Immediately places existing or newly spawned units at one valid destination.

**Required options**

- Unit source **[Required]:** Provide at least one:
  - `UnitInstanceID`: The `InstanceID` of an existing unit to place.
  - `Units`: Selectors and `SpawnUnits` entries producing units to place; may be combined with `UnitInstanceID`.
- Destination source **[Required]:** Provide exactly one:
  - `DestinationInstanceID`: The `InstanceID` of the destination.
  - `Destination`: Selectors that must resolve exactly one destination.

```xml
<PlaceUnits DestinationInstanceID="NABOO">
  <Units>
    <SelectOfficers InstanceID="LUKE_SKYWALKER"/>
    <SpawnUnits TypeID="SFAL02" Count="3" OwnerFactionInstanceID="FNALL1"/>
    <SpawnUnits TypeID="REAL002" Count="2" OwnerFactionInstanceID="FNALL1"/>
  </Units>
</PlaceUnits>
```

Each spawned unit receives a new runtime instance ID and starts complete and stationary.

### SendUnits

Moves active, already-placed units through normal validation and transit.

**Required options**

- Unit source **[Required]:** Provide at least one:
  - `UnitInstanceID`: The `InstanceID` of an existing unit to send.
  - `Units`: Selectors identifying existing units to send; may be combined with `UnitInstanceID`.
- Destination source **[Required]:** Provide exactly one:
  - `DestinationInstanceID`: The `InstanceID` of the destination.
  - `Destination`: Selectors that must resolve exactly one destination.
- `DepartureUnitInstanceID` **[Optional]:** An officer selected by this action whose current planet is
  the shared departure for the group. This option supports scripted officer travel when the story
  retains officers at different locations.

```xml
<SendUnits UnitInstanceID="DARTH_VADER" DestinationInstanceID="YAVIN"/>
```

Transfer actions submit requests to the normal movement rules. If no destination accepts the whole
group, existing units remain where they were and newly spawned units are not retained; the event
activation itself is still consumed. Use `SelectFirst` to provide ordered fallback destinations.

### SetNodeState

Activates or deactivates retained scene nodes. Inactive nodes remain
attached to the scene graph and are preserved in saves, but ordinary gameplay queries ignore them.
Deactivating an assigned participant withdraws them to the mission location if it can receive them,
or to a valid return location. The mission continues if the remaining team still qualifies.
Participants in transit must arrive before they can be withdrawn this way.
Reactivate a returning unit before placing or sending it.
When reactivated on a nonfriendly planet, a free officer who is stationary travels to the nearest
safe friendly planet if one is available.

**Required options**

- `State` **[Required]:** The gameplay state to apply. Accepts `Active` or `Inactive`.
- Node source **[Required]:** Provide at least one:
  - `InstanceID`: The `InstanceID` of a scene node to update.
  - `Targets`: Selectors identifying scene nodes to update; may be combined with `InstanceID`.

```xml
<SetNodeState InstanceID="LUKE_SKYWALKER" State="Inactive"/>

<SetNodeState State="Inactive">
  <Targets>
    <SelectOfficers OwnerFactionInstanceID="FNALL1"/>
  </Targets>
</SetNodeState>

<SetNodeState InstanceID="LUKE_SKYWALKER" State="Active"/>
<PlaceUnits UnitInstanceID="LUKE_SKYWALKER">
  <Destination>
    <SelectPreviousLocation UnitInstanceID="LUKE_SKYWALKER"/>
  </Destination>
</PlaceUnits>
```

## Officers

### SetCaptureStatus

Captures or releases one or more officers. Capturing an officer immediately interrupts any mission
containing them before the next event action executes; ending that mission may move its participants.
Custody transfer is handled later, when the event's results are processed, and may then move the
officer to a captor-controlled location.

**Required options**

- `IsCaptured` **[Required]:** Whether the selected officers are captured (`true`) or released (`false`).
- Officer source **[Required]:** Provide at least one:
  - `OfficerInstanceID`: The `InstanceID` of an officer to capture or release.
  - `Officers`: Selectors identifying officers to capture or release; may be combined with `OfficerInstanceID`.

**Conditionally required options**

- `CaptorFactionInstanceID` **[Conditionally required]:** The `InstanceID` of the capturing faction when `IsCaptured` is `true`; omit when releasing.

**Optional options**

- `CanEscape` **[Optional]:** Whether captured officers may escape; defaults to `true`. Releasing always resets it
  to `true`.

```xml
<SetCaptureStatus OfficerInstanceID="HAN_SOLO"
                  IsCaptured="true"
                  CaptorFactionInstanceID="FNEMP1"
                  CanEscape="true"/>
```

### ChangeOfficerRating

Adjusts one rating for one or more officers.

**Required options**

- `Rating` **[Required]:** The officer rating to adjust: `Diplomacy`, `Espionage`, `Combat`, `Leadership`, `ShipResearch`, `TroopResearch`, or `FacilityResearch`.
- Officer source **[Required]:** Provide at least one:
  - `OfficerInstanceID`: The `InstanceID` of an officer to adjust.
  - `Officers`: Selectors identifying officers to adjust; may be combined with `OfficerInstanceID`.
- Adjustment source **[Required]:** Provide exactly one:
  - `Amount`: A signed integer added to the stored rating.
  - `AmountBinding`: A binding containing the signed integer added to the stored rating.
  - `RollInteger`: Generates the signed integer adjustment from its inclusive `Minimum` and `Maximum`.
  - `PercentOfStored`: A signed change calculated from the stored rating.
  - `PercentOfEffective`: A signed change calculated from the effective rating and applied to the stored rating.
  - `PercentOfPositiveGap`: A non-negative percentage of the effective-rating gap to `ReferenceOfficerInstanceID`.

**Conditionally required options**

- `ReferenceOfficerInstanceID` **[Conditionally required]:** The `InstanceID` of the comparison officer when using `PercentOfPositiveGap`.

**Optional options**

- `MinimumAmount` **[Optional]:** Non-negative lower bound used only with `PercentOfPositiveGap`.

```xml
<ChangeOfficerRating OfficerInstanceID="LUKE_SKYWALKER" Rating="Combat">
  <Amount>5</Amount>
</ChangeOfficerRating>
```

### IncreaseForceRank

Increases Force progression for one or more officers.

**Required options**

- Officer source **[Required]:** Provide at least one:
  - `OfficerInstanceID`: The `InstanceID` of an officer whose Force progression will increase.
  - `Officers`: Selectors identifying officers whose Force progression will increase; may be combined with `OfficerInstanceID`.
- Adjustment source **[Required]:** Provide exactly one:
  - `Amount`: A positive fixed adjustment.
  - `AmountBinding`: A binding containing the positive fixed adjustment.
  - `RollInteger`: Generates the positive adjustment from its inclusive `Minimum` and `Maximum`.
  - `PercentOfStored`: A positive percentage calculated from the signed `ForceValue`.
  - `PercentOfEffective`: A positive percentage calculated from the signed effective `ForceRank`.
  - `PercentOfPositiveGap`: A positive percentage of the effective-rank gap to `ReferenceOfficerInstanceID`.

**Conditionally required options**

- `ReferenceOfficerInstanceID` **[Conditionally required]:** The `InstanceID` of the comparison officer when using `PercentOfPositiveGap`.

**Optional options**

- `MinimumAmount` **[Optional]:** Non-negative lower bound used only with `PercentOfPositiveGap`.

Percentage calculations truncate toward zero. A zero adjustment leaves the rating unchanged;
a percentage of a negative stored or effective rating produces a negative adjustment. Stored
Force values retain their signed 16-bit representation when arithmetic crosses its bounds.

```xml
<IncreaseForceRank OfficerInstanceID="LUKE_SKYWALKER"
                      ReferenceOfficerInstanceID="DARTH_VADER"
                      MinimumAmount="1">
  <PercentOfPositiveGap>25</PercentOfPositiveGap>
</IncreaseForceRank>
```

### SetForceSensitive

Marks an officer as having latent Force potential.

**Required options**

- `OfficerInstanceID` **[Required]:** The `InstanceID` of the officer whose Force sensitivity will be enabled.

```xml
<SetForceSensitive OfficerInstanceID="LEIA_ORGANA"/>
```

### SetForceEligible

Makes a Force-sensitive officer eligible to develop Force ability.
Eligibility requires sensitivity, so use both actions when revealing a previously unknown candidate.
On the first eligibility change, a zero `ForceValue` is initialized to `JediLevel` plus a uniformly
rolled value from zero through `JediLevelVariance`. Existing nonzero values are preserved.

**Required options**

- `OfficerInstanceID` **[Required]:** The `InstanceID` of the officer whose Force eligibility will be enabled.

```xml
<SetForceEligible OfficerInstanceID="LEIA_ORGANA"/>
```

### ApplyOfficerInjury

Applies injury to one or more officers. The legacy inclusive range remains supported for existing
content.

**Required options**

- Officer source **[Required]:** Provide at least one:
  - `OfficerInstanceID`: The `InstanceID` of an officer to injure.
  - `Officers`: Selectors identifying officers to injure; may be combined with `OfficerInstanceID`.
- Injury source **[Required]:** Provide exactly one:
  - `Amount`: A positive fixed injury amount applied to each officer.
  - `AmountBinding`: A binding containing the positive injury amount applied to each officer.
  - `RollInteger`: Rolls a positive injury amount for each officer from its inclusive `Minimum` and
    `Maximum`.
  - Legacy range: `MinimumInjury` and `MaximumInjury` form an inclusive range retained for existing
    event content.

```xml
<ApplyOfficerInjury OfficerInstanceID="LUKE_SKYWALKER">
  <RollInteger Minimum="1" Maximum="5"/>
</ApplyOfficerInjury>
```

### HealOfficer

Removes injury from one or more officers. Each officer that reaches zero injury produces a recovery
result.

**Required options**

- Officer source **[Required]:** Provide at least one:
  - `OfficerInstanceID`: The `InstanceID` of an officer to heal.
  - `Officers`: Selectors identifying officers to heal; may be combined with `OfficerInstanceID`.
- Healing source **[Required]:** Provide exactly one:
  - `Amount`: A positive fixed amount of injury to remove from each officer.
  - `AmountBinding`: A binding containing the positive amount to remove from each officer.
  - `RollInteger`: Rolls a positive amount for each officer from its inclusive `Minimum` and
    `Maximum`.

```xml
<HealOfficer>
  <Amount>10</Amount>
  <Officers>
    <SelectBinding Binding="$injuredOfficers"/>
  </Officers>
</HealOfficer>
```

### TriggerDuel

Requests duel resolution between active officers or special-forces units. Configure either one
fixed officer pair or a `Combatants` selector collection, but not both.

**Fixed-pair options**

- `FirstOfficerInstanceID` **[Required with `SecondOfficerInstanceID`]:** The `InstanceID` of the
  first officer in a fixed duel.
- `SecondOfficerInstanceID` **[Required with `FirstOfficerInstanceID`]:** The `InstanceID` of the
  second officer in a fixed duel.

**Selector option**

- `Combatants` **[Required instead of a fixed pair]:** One or more direct `SelectOfficers` or
  `SelectSpecialForces` selectors. Every eligible selected participant fights. When unmatched
  combatants remain, the healthiest eligible opponent may fight again.

**Optional options**

- `ImagePath` **[Optional]:** The image shown when presenting this duel instead of the default image.
- `AudioPath` **[Optional]:** The audio played when presenting this duel instead of the default audio.

```xml
<TriggerDuel FirstOfficerInstanceID="LUKE_SKYWALKER"
             SecondOfficerInstanceID="DARTH_VADER">
  <ImagePath>Pack/Factions/Alliance/Strategy/Messages/Images/luke-encounters-vader-trained</ImagePath>
  <AudioPath>Pack/Shared/Events/JediConfrontation/Audio/luke-vader-dagobah-complete</AudioPath>
</TriggerDuel>
```

```xml
<TriggerDuel>
  <Combatants>
    <SelectOfficers OwnerFactionInstanceID="FNALL1" PlanetInstanceID="CORUSCANT"/>
    <SelectOfficers OwnerFactionInstanceID="FNEMP1" PlanetInstanceID="CORUSCANT"/>
    <SelectSpecialForces InstanceID="JEDI_KNIGHTS_1" PlanetInstanceID="CORUSCANT"/>
  </Combatants>
</TriggerDuel>
```

The duel produces a result consumed by the typed [`DuelCompleted`](Triggers.md#duelcompleted) trigger.

### PlayVideo

Queues a content-addressed video for strategy-scene playback after the current event result wave
settles. Multiple requests retain their authored order.

**Required options**

- `Path` **[Required]:** The content-relative path of the video to play.

```xml
<PlayVideo Path="Pack/Shared/Events/JediConfrontation/Videos/vader-defeated.mp4"/>
```

### SetOfficerImages

Updates the images used to present an officer.

**Required options**

Supply exactly one of `OfficerInstanceID` for a specific officer or `OfficerBinding`
for an officer selected by the event. See [combining command and Force ranks](Triggers.md#combining-command-and-force-ranks)
for an example that uses the officer from either trigger.

A unit binding may also refer to a regiment or another non-officer. In that case
the selected action list containing the image change is skipped. Use an `If`
branch to handle other units separately.

**Optional options**

- `DisplayImagePath` **[Optional]:** The path to the officer's large display image; omission preserves the current path.
- `SmallDisplayImagePath` **[Optional]:** The path to the officer's small display image; omission preserves the current path.
- `MessageImagePath` **[Optional]:** The path to the officer image shown in messages; omission preserves the current path.
- `EncyclopediaImagePath` **[Optional]:** The path to the officer's encyclopedia image; omission preserves the current path.

```xml
<SetOfficerImages OfficerInstanceID="LUKE_SKYWALKER">
  <DisplayImagePath>Pack/Factions/Alliance/Units/Officers/OFAL003/jedi-display</DisplayImagePath>
  <SmallDisplayImagePath>Pack/Factions/Alliance/Units/Officers/OFAL003/jedi-small-display</SmallDisplayImagePath>
  <MessageImagePath>Pack/Factions/Alliance/Units/Officers/OFAL003/message</MessageImagePath>
  <EncyclopediaImagePath>Pack/Factions/Alliance/Units/Officers/OFAL003/jedi-encyclopedia</EncyclopediaImagePath>
</SetOfficerImages>
```

### SetOfficerVoiceSet

Updates the voice lines used to present an officer.

**Required options**

- `OfficerInstanceID` **[Required]:** The `InstanceID` of the officer whose voice lines will be updated.

**Optional options**

- `Order` **[Optional]:** The paths to voice lines played when the officer receives an order.
- `PersonnelArrived` **[Optional]:** The paths to voice lines played when the officer arrives.
- `MissionSuccess` **[Optional]:** The paths to voice lines played after mission success.
- `MissionFailure` **[Optional]:** The paths to voice lines played after mission failure.
- `MissionAbort` **[Optional]:** The paths to voice lines played after mission cancellation.
- `Released` **[Optional]:** The paths to voice lines played when the officer is released.
- `Recovered` **[Optional]:** The paths to voice lines played when the officer recovers.
- `EnemyDetected` **[Optional]:** The paths to voice lines played when the officer detects an enemy.
- `ForceGrowth` **[Optional]:** The paths to voice lines played when the officer's Force ability grows.
- `ForceUserDiscovered` **[Optional]:** The paths to voice lines played when another Force user is discovered.
- `TraitorDiscovered` **[Optional]:** The paths to voice lines played when a traitor is discovered.
- `RescueAttempt` **[Optional]:** The paths to voice lines played during a rescue attempt.
- `RescueOrder` **[Optional]:** The paths to voice lines played when the officer accepts a rescue mission. Defaults to `Order`.
- `ForceDiscoveryReport` **[Optional]:** The paths to voice lines played when the officer reports discovering another officer's Force potential.

```xml
<SetOfficerVoiceSet OfficerInstanceID="LUKE_SKYWALKER">
  <PersonnelArrived>
    <Path>Pack/Factions/Alliance/Units/Officers/OFAL003/Voice/advanced-personnel-arrived-01</Path>
    <Path>Pack/Factions/Alliance/Units/Officers/OFAL003/Voice/advanced-personnel-arrived-02</Path>
  </PersonnelArrived>
  <MissionSuccess>
    <Path>Pack/Factions/Alliance/Units/Officers/OFAL003/Voice/mission-success-01</Path>
  </MissionSuccess>
</SetOfficerVoiceSet>
```

## Display metadata

### SetDisplayName

Changes the display name of one or more scene nodes.

**Required options**

- `Name` **[Required]:** The display name assigned to every selected node.
- Target source **[Required]:** Provide at least one:
  - `TargetInstanceID`: The `InstanceID` of a node to rename.
  - `Targets`: Selectors identifying nodes to rename; may be combined with `TargetInstanceID`.

```xml
<SetDisplayName TargetInstanceID="LUKE_SKYWALKER" Name="Luke Skywalker (Jedi)"/>
```

### SetDisplayStatus

Changes the supplemental status text shown for one or more scene nodes.

**Required options**

- `Status` **[Required]:** The supplemental status text assigned to every selected node.
- Target source **[Required]:** Provide at least one:
  - `TargetInstanceID`: The `InstanceID` of a node whose status will change.
  - `Targets`: Selectors identifying nodes whose status will change; may be combined with `TargetInstanceID`.

```xml
<SetDisplayStatus TargetInstanceID="LUKE_SKYWALKER" Status="On Mission (Dagobah)"/>
```

### ClearDisplayStatus

Removes the supplemental status text shown for one or more scene nodes.

**Required options**

- Target source **[Required]:** Provide at least one:
  - `TargetInstanceID`: The `InstanceID` of a node whose status will be cleared.
  - `Targets`: Selectors identifying nodes whose status will be cleared; may be combined with `TargetInstanceID`.

```xml
<ClearDisplayStatus TargetInstanceID="LUKE_SKYWALKER"/>
```

---

<p align="center"><a href="Conditionals.md">← Conditionals</a> · <a href="Events/Index.md">Event guide</a> · <a href="Events/Examples.md">Examples →</a></p>
