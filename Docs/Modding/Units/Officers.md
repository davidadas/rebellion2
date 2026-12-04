# Officers

Officers are unique authored characters. Add each officer as an `Officer` entry beneath the
`Officers` root in the faction's `OfficersPath` catalog.

## Example

```xml
<Officers>
  <Officer>
    <TypeID>OFFICER_TYPE_01</TypeID>
    <InstanceID>OFFICER_EXAMPLE</InstanceID>
    <DisplayName>Example Officer</DisplayName>
    <DisplayImagePath>Pack/Factions/Example/Units/Officers/OFFICER_TYPE_01/display</DisplayImagePath>
    <SmallDisplayImagePath>Pack/Factions/Example/Units/Officers/OFFICER_TYPE_01/small-display</SmallDisplayImagePath>
    <MessageImagePath>Pack/Factions/Example/Units/Officers/OFFICER_TYPE_01/message</MessageImagePath>
    <InjuredImagePath>Pack/Shared/Units/Officers/personnel-injured-status</InjuredImagePath>
    <CapturedOverlayImagePath>Pack/Factions/Example/Units/Officers/OFFICER_TYPE_01/captured-overlay</CapturedOverlayImagePath>
    <OwnerInstanceID>FACTION_EXAMPLE</OwnerInstanceID>
    <IsMain>false</IsMain>
    <IsRecruitable>true</IsRecruitable>
    <RecruitingFactionInstanceIDs>
      <String>FACTION_EXAMPLE</String>
    </RecruitingFactionInstanceIDs>
    <Ratings>
      <Entry><Key>Diplomacy</Key><Value>40</Value></Entry>
      <Entry><Key>Espionage</Key><Value>25</Value></Entry>
      <Entry><Key>Combat</Key><Value>30</Value></Entry>
      <Entry><Key>Leadership</Key><Value>45</Value></Entry>
    </Ratings>
    <Loyalty>60</Loyalty>
    <ShipResearch>0</ShipResearch>
    <TroopResearch>10</TroopResearch>
    <FacilityResearch>0</FacilityResearch>
    <CanBetray>true</CanBetray>
    <JediProbability>0</JediProbability>
    <JediLevel>0</JediLevel>
    <JediLevelVariance>0</JediLevelVariance>
    <CurrentRank>None</CurrentRank>
  </Officer>
</Officers>
```

## Identity and recruitment

| Field | Purpose |
| --- | --- |
| `InstanceID` | Stable identity used by events, missions, saves, and starting-officer rules. |
| `RosterOrder` | Stable order used for trainer selection and encounter candidates. |
| `OwnerInstanceID` | Faction that owns the officer when the definition is loaded. |
| `IsMain` | Marks a principal character. |
| `IsRecruitable` | Allows the officer to enter play through recruitment. |
| `RecruitingFactionInstanceIDs` | Factions that may recruit the officer. |
| `Loyalty` | Starting loyalty used by betrayal and allegiance mechanics. |
| `CanBetray` | Permits mission betrayal and global loyalty changes after battle losses. |

`CanBetray` belongs to the officer definition. Loading a campaign restores it from the active
content catalog by `TypeID`, preserving the saved loyalty score and current owner. An officer
without a matching template retains its saved protection value. The save field remains compatible.

The four entries in `Ratings` are the officer's base `Diplomacy`, `Espionage`, `Combat`, and
`Leadership` ratings. `ShipResearch`, `TroopResearch`, and `FacilityResearch` are stored separately
but participate in research missions as officer ratings.

Each rating may have a matching variance field: `DiplomacyVariance`, `EspionageVariance`,
`CombatVariance`, `LeadershipVariance`, `LoyaltyVariance`, `ShipResearchVariance`,
`TroopResearchVariance`, and `FacilityResearchVariance`. New-game generation adds an inclusive roll
from zero through a positive variance, or from a negative variance through zero. Use `0` for a fixed
value. `LoyaltyVariance` is ignored when `CanBetray` is `false` because that officer's loyalty is
fixed.

Injured officers recover while free, living, outside missions and transit, and at a location owned
by their faction. An effective Force rank at or above `Jedi.FastHealThreshold` selects the faster
configured recovery amount. Capture, injury, death, movement, and mission-return fields are runtime
state and should not be initialized in the officer catalog.

After a resolved battle establishes one controlling faction, every officer whose `CanBetray` value
is `true` receives the same global loyalty reaction. Officers owned by the controlling faction get
the calculated shift and officers owned by the other faction get its inverse; their location and
battle participation do not limit the reaction. Ordinary planet ownership changes do not cause this
shift by themselves.

## Force and command fields

| Field | Purpose |
| --- | --- |
| `JediProbability` | Percentage chance that new-game generation marks the officer Force-sensitive. |
| `JediLevel` | Base Force value used when the officer becomes eligible. It is not a probability. |
| `JediLevelVariance` | Random variation applied when Force eligibility is initialized. |
| `IsKnownJedi` | Whether the officer's Force ability begins publicly known. |
| `IsJediTrainer` | Whether the officer may lead Force training and discover Force abilities after meeting the configured rank thresholds. |
| `ForceDiscoveryConditionals` | Additional scripting conditions required for discovery. `$discoverer` contains the scanning officer. |
| `GrowsForceOnMission` | Whether successfully evading capture may advance Force ability after that ability has been discovered. |
| `CurrentRank` | Initial command rank: `None`, `Commander`, `General`, or `Admiral`. |
| `AllowedRanks` | Command ranks this officer may hold. Each item is an `OfficerRank` value. |

Capture evasion advances configured officers by `Jedi.ForceGrowthPerMission`; the serialized field
names are retained for compatibility. Force progression reports cover experience and training,
including numeric rank changes within the same displayed rank label. Initializing a zero rank
does not produce a separate growth report.

Qualified trainers scan stationary officers sharing their immediate container and faction.
The first scan runs on the following campaign tick. Scans run by deadline, with insertion order
breaking ties. Recurring scans advance from their previous deadline and process overdue scans
before advancing beyond the current tick. Saves retain that insertion order; older saves without
it initialize scans in their existing officer order. Older saves without a scan deadline start
scanning on the following campaign tick instead of replaying scans from before the save.

Discovery initializes a zero stored Force value and preserves an existing nonzero value.
Additional `ForceDiscoveryConditionals` use the existing [condition syntax](../Scripting/Conditionals.md).

## AI behavior

An officer entry may contain one optional `AIBehavior`. The supported type is `HoldPosition`.
Its `Conditionals` use the existing [condition syntax](../Scripting/Conditionals.md).

```xml
<AIBehavior Type="HoldPosition">
  <Conditionals>
    <HasParent UnitInstanceID="EMPEROR_PALPATINE" ParentInstanceID="CORUSCANT"/>
    <IsOwned PlanetInstanceID="CORUSCANT" FactionInstanceID="FNEMP1"/>
  </Conditionals>
</AIBehavior>
```

When every condition matches, the AI keeps the officer's new mission assignments on their current
planet. Local missions, including recruitment, remain available. Remote missions, remote decoy roles,
mission staging on another planet, and assignments to attack fleets are excluded. An empty condition
list applies this restriction unconditionally. Conditions are evaluated once when assessing the
faction's next AI turn. If they stop matching, the next assessment permits normal assignment again.

The behavior uses the active content catalog, including after loading an existing campaign. Neither
the configuration nor the evaluated hold decision is written into saved officers. Omitted behavior
preserves normal AI assignment.

This setting controls new AI assignments. It does not cancel existing missions, prevent player
orders, block forced displacement, or stop a carrier containing the officer from moving.
Gameplay bonuses continue to use their existing definitions and events.

## Voice sets

In the content editor, open an officer's **Audio** tab to add, preview, or remove clips in any
supported response category, including for new officers. **Add clip…** copies an external audio
file into the pack. Choose a clip from the list to preview or remove it; removing it from a response
does not delete the file. Empty categories remain absent from the saved XML until edited.

Each voice category contains zero or more extensionless asset paths. The game may choose among
multiple paths in a category.

```xml
<VoiceSet>
  <Order>
    <Path>Pack/Factions/Example/Units/Officers/OFFICER_TYPE_01/Voice/order-01</Path>
  </Order>
  <PersonnelArrived>
    <Path>Pack/Factions/Example/Units/Officers/OFFICER_TYPE_01/Voice/personnel-arrived-01</Path>
  </PersonnelArrived>
  <MissionSuccess>
    <Path>Pack/Factions/Example/Units/Officers/OFFICER_TYPE_01/Voice/mission-success-01</Path>
  </MissionSuccess>
</VoiceSet>
```

Supported categories are `Order`, `PersonnelArrived`, `MissionSuccess`, `MissionFailure`,
`MissionAbort`, `Released`, `Recovered`, `EnemyDetected`, `ForceGrowth`, `ForceUserDiscovered`,
`TraitorDiscovered`, and `RescueAttempt`.

## Starting officers

Scenario generation refers to the officer's `InstanceID`, not `TypeID`:

```xml
<Officers>
  <NumStartingOfficers>
    <Small>1</Small>
    <Medium>1</Medium>
    <Large>1</Large>
  </NumStartingOfficers>
  <StartingOfficers>
    <StartingOfficerRule>
      <OfficerInstanceID>OFFICER_EXAMPLE</OfficerInstanceID>
      <GalaxySizes>
        <GameSize>Small</GameSize>
        <GameSize>Medium</GameSize>
        <GameSize>Large</GameSize>
      </GalaxySizes>
      <DestinationInstanceID>PLANET_EXAMPLE</DestinationInstanceID>
    </StartingOfficerRule>
  </StartingOfficers>
</Officers>
```

Omit the destination to let generation choose a valid starting planet. `DestinationTypeID` targets
a generated planet type; `DestinationInstanceID` targets one stable planet instance.

---

<p align="center"><a href="../Index.md#guides">← Modding guide</a> · <a href="Facilities.md">Facilities →</a></p>
