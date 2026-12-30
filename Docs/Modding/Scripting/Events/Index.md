# Creating game events

An event can run on a schedule or react to a gameplay result. Use the
[visual editor](Editor.md) or [edit the XML](#adding-an-event) in a gameplay mod or game pack.
See [examples](Examples.md) and [testing](Testing.md) for complete events and ways to check them.

## How events work

Each event has a unique `InstanceID`. A scheduled event checks campaign time. A triggered
event waits for a matching result. The game resolves bindings, checks the schedule and
conditions, then runs the actions in order. Saves track activations and the next eligible
tick by event ID.

## Adding an event

Find `GameEventsPath` in the game pack's `pack.xml`. For the classic pack it points to
`Shared/Data/game-events.xml`. To change it in a mod, copy that file to
`Content/Pack/Shared/Data/game-events.xml` inside the mod folder. Keep the existing events
you want to use. The mod replaces the whole catalog.

This example sends the Alliance a message on tick 10. Add it inside the `GameEvents` root.

```xml
<GameEvent>
  <InstanceID>MY_FIRST_EVENT</InstanceID>
  <Schedule>
    <At Tick="10"/>
  </Schedule>
  <Actions>
    <SendMessage RecipientFactionInstanceID="FNALL1" Type="Advice">
      <Subject>My First Event</Subject>
      <Body>The event is working.</Body>
    </SendMessage>
  </Actions>
</GameEvent>
```

## Event structure

Begin with `InstanceID`. The order of the next elements depends on how the event starts.

- **Scheduled events** can include `ForEach` for recurring schedules and optional `Bindings`
  before `Schedule`.
- **Triggered events** put `Triggers` before any `Bindings` so bindings can use trigger results.

Both forms can end with `Conditionals` followed by `Actions`.

### InstanceID

Other events and saved campaigns refer to this ID. Keep it unique and stable across releases.

### MaximumActivations

Set this attribute to limit how many times an event can activate. The example below runs
every 50 ticks and completes after three activations.

```xml
<GameEvent MaximumActivations="3">
  <InstanceID>EVENT_ACTIVATES_THREE_TIMES</InstanceID>
  <Schedule>
    <Every Ticks="50"/>
  </Schedule>
  <Actions>
    <!-- Add the actions that should run on each activation. -->
  </Actions>
</GameEvent>
```

Omit the attribute for a one-time schedule. Values above one are invalid for that schedule.
A recurring event can also end through `Until`. With `ForEach`, the limit counts activations
across all targets. Reaching it ends the event for everyone.

### ForEach

Runs a recurring schedule independently for every selected scene node. Place `ForEach` immediately
after `InstanceID`, before optional `Bindings` and the required `Schedule`.

- `As` **[Required]:** The exact, unique binding name assigned to the current target. Ordinary
  event bindings, conditionals, and actions may consume it.
- `From` **[Required]:** Exactly one deterministic [selector](../Selectors.md): `SelectPlanets`,
  `SelectOfficers`, `SelectSpecialForces`, `SelectFleets`, `SelectMissions`, `SelectCapitalShips`,
  `SelectStarfighters`, `SelectRegiments`, `SelectBuildings`, or `SelectManufacturingOrders`.

```xml
<GameEvent>
  <InstanceID>PER_PLANET_REPORT</InstanceID>
  <ForEach As="$planet">
    <From>
      <SelectPlanets IsOwned="true"/>
    </From>
  </ForEach>
  <Schedule>
    <RandomInterval MinimumTicks="30" MaximumTicks="1000"/>
  </Schedule>
  <Actions>
    <RevealToFaction FactionInstanceID="FNALL1" PlanetBinding="$planet" Category="PlanetControl"/>
  </Actions>
</GameEvent>
```

`As` follows the same naming rules as [`Bind`](../Bindings.md). Scope selection must be independent
of activation bindings: `SelectRandom`, `SelectBinding`, composite selectors, and selectors with
`PlanetBinding` are rejected. Use literal filters in `From`; ordinary event bindings and actions
may still perform random selection after the target is bound.

Only `Every` and `RandomInterval` are supported; `ForEach` cannot accompany `Triggers` or a one-shot
schedule. Each target's first delay starts when it enters the scope, rather than at campaign tick
zero. A target that leaves loses its pending timer; returning starts a fresh delay. A change that
keeps it selected, such as changing between owners with `IsOwned="true"`, preserves the timer.
Planet ownership changes update scope membership between scheduled passes.

Targets are discovered at the start of each scheduled pass and processed in ordinal `InstanceID`
order. After an activation changes game state, remaining targets are checked against the selector
again. Newly matching targets become candidates on the next pass. Ordinary bindings are evaluated
separately for each target, after binding `As`; failed conditionals leave that target's due time
unchanged.

`Until` permanently completes only the current target's schedule. Its completion record survives
leaving, returning, and saving. An empty selection or completion of all current targets does not
complete the event, because future targets can still enter. `MaximumActivations` is the event-wide
completion limit. Event references such as `After`, `HasEventActivated`, and `IsEventComplete`
continue to use the event's aggregate history. Persistent event variables keep their existing
shared values; they do not become target-local.

### Bindings

[Bindings](../Bindings.md) name selected objects, rolls, and values for this evaluation.
A scheduled event can use them in `Until`. A triggered event can use the matched result
in its bindings.

### Schedule

Use a [schedule](Schedules.md) to start an event at a particular tick, after another event,
or at intervals.

### Triggers

Use [triggers](../Triggers.md) to react to gameplay results and read their arguments.

### Conditionals

All top-level [conditions](../Conditionals.md) must pass for the event to activate.

### Actions

[Actions](../Actions.md) run in order. An event without actions can still mark a point in
time for another event.

---

<p align="center"><a href="../Selectors.md">Selectors →</a></p>
