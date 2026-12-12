# Tactical combat design decisions

Bring back the ship equipment model from the older 3D combat branch and preserve the original game's combat rules. Use one live battle unit model for simulation and saves. The decisions below describe the intended design for PR #840.

## Battle units and save data

- Keep `ActiveBattle` and `CombatUnit` in `Game/Combat`. Each combat unit owns an independent copy of an existing `CapitalShip` or `Starfighter`. Read identity, equipment, and other shared ship properties from that copy. Keep live battle state in the saved model, with the precision combat uses. This includes position, orders, and current damage.
- Fold the persisted fields in `CombatUnit.Simulation.cs` into `CombatUnit.cs`. Remove the duplicate `TacticalCombatUnit` model and replace the current `TacticalCombatSystems` and `TacticalCombatWeapons` design with state owned by the unit, its components, and its batteries. Firing, movement, targeting, and damage calculations belong in `Tactical/Core`.
- Save one flat `List<CombatUnit>` as `<Combatants>`. Each entry keeps its ship's owner ID and the source unit ID used to apply the result. Build the faction lookup in memory from that data. During battle setup, collect each faction's roster as units enter and derive the simulation's ordered roster using the existing registration order.
- A combat unit is any participant the simulation tracks individually. A docked fighter squadron still counts. An embarked regiment is cargo for a space battle. Docking and participation are independent of hierarchy depth.
- Save a fighter's carrier reference and its current status. The ID matches the carrier's source unit ID. A launched fighter can retain a carrier association. The session resolves that relationship through the flat battle roster. Each tactical carrier owns its berth counts, launch queue, and recovery reservations. The campaign records stationed units through the existing parent and child relationships.
- For the all-hostile scenario with more than two factions, the proposed XML has `<AttackingFactionIDs>` and `<DefendingFactionIDs>`. Either list can contain multiple factions. The lists retain factions after their last combatant is lost. A faction's role describes how it entered the encounter.

## Ship components and firing arcs

- Reuse the `Game/ShipComponents` model from #335. Each ship owns its installed sublight engines, hyperdrives, shield generators, starfighter bays, and hardpoints. Copy that equipment with the ship. [3D combat foundations](https://github.com/davidadas/rebellion2/pull/335)
- Each hardpoint can author `FiringArcs`. The stock bank locations retain the original sector coverage.
- Load the current ship format directly from the campaign catalogs. Older campaign saves require a fresh campaign.
- Derive each arc's laser, ion, and turbolaser totals from the authored mounts. Preserve the original ranges, shared recharge budget and queue order, system damage levels, target selection, and damage math. #532's independent per-gun targeting and cooldowns would change those rules. [Hardpoint follow-up](https://github.com/davidadas/rebellion2/pull/532)

### Hardpoint and projectile follow-up

- Give each hardpoint one `Banks` list, with a `Bank` entry for each firing profile. A bank owns its range, burst timing, `RandomCooldownSeconds`, and projectile. Banks share the mount's model, muzzles, and health. The legacy single-weapon accessor reads the first bank.
- Put multiple hardpoints in a group when they should fire together. Each gun uses its own readiness rules. The group waits for every participating gun. Stock energy banks retain ship recharge and authored cooldowns use timed fire.
- Place `<Hardpoints>` under `<Components>`. Put standalone mounts directly in the list and grouped mounts in their `<HardpointGroup>`. Each mount is authored once.
- Give the hardpoint an optional turret `ModelPath` and attach it at `ModelNodePath` in the ship model. Use fixed turret attachments in the first pass. Place named muzzle nodes at the barrel tips in the turret model and reference them from the hardpoint. Alternating cycles through those nodes one shot at a time using the hardpoint's existing burst and cooldown settings.
- Store optional `YawPivot` and `PitchPivot` entries on the hardpoint. Each names a model node and gives its speed in degrees per second. Author travel limits relative to the rest pose when the pivot has mechanical stops. Keep the allowed targeting directions in `FiringArcs`.
- Component health determines whether an installed hardpoint can fire. Component targeting and hit detection can use the authored targeting fields in a future update.
- Change the ship damage model and battle results to carry individual mount damage into the campaign save. A destroyed turret stays disabled on the surviving ship until the campaign repair system restores it.
- Allow optional component-local `Bounds` in the serialized `ShipComponent` model for future hitboxes on turrets, engines, and shield generators. Using those bounds for hit detection is a separate follow-up.
- Put custom shield and hull hit visuals on the projectile. Combat reports the hit outcome and the renderer plays the authored effect for that hit, using the current default when the projectile leaves it unspecified. The destroyed ship or mount owns its explosion.
- Author turn times and other movement values on the ship. Turret pivots hold their own travel limits.
- Store a projectile's lifetime, damage type, hit-location factors, and shockwave data with the projectile.
- Keep one named `FlightPaths` list in each ship. Launch, recovery, and approach references select a route with `PathName` and can reverse it. A hangar owns the docking ports installed inside it. Standalone hull ports are ship components.
- Give each fighter bay an optional `LaunchDelaySeconds` for a fixed wait between squadron launches.

## Code ownership

- `TacticalCombatSession` advances the live battle through one scheduler. Gameplay and tests use the same scheduler with their respective clocks. The simulation owns ordered timing and random draws that affect the fight. UI owns camera work and audio playback.
- `SpaceCombatCommands` applies a completed result to the campaign once. Multiplayer validates the incoming payload before handing it to that path. Keep the serialized `TacticalCombatOutcome` beside the existing results in `Game/Results` and construct it in Tactical.
- The ship owns each installed hyperdrive rating. Campaign recovery uses the ship's existing repair schedule. Existing ship, faction, and planet records own battle visuals and audio. The gameplay system applies battle support rules from `GameConfig`.

## Fighter recovery after battle

- Use the existing campaign fleet and its parent links as the starting layout. Read each surviving squadron's landing destination from `FighterRecoveryResult`. A recovery result without a carrier sends the squadron to the battle planet. The squadron's updated parent records where it is stationed in the save.
- Put the transfer in `Gameplay/Movement`. Combat supplies the landing decisions. The existing scene graph applies the parent changes, and carriers and planets own their capacity rules. Remove the fighter-specific `MoveStarfighters` method from `GameRoot` and use the existing recovery result in place of `StarfighterHostAssignment`.
- Check the whole batch against the final hangar layout before changing any parent. Count losses and outgoing squadrons before checking room for arrivals, so two full carriers can swap squadrons. Reject an invalid batch before any transfer begins. This removes the need for `StarfighterRosterSnapshot` to undo a rejected landing.

## Action items

- Remove `Game/SpaceCombat` after moving its responsibilities to their existing owners.
  - Fold readiness into `Fleet` and blockade checks into the existing `Planet` logic.
  - Replace `SpaceCombatMilitaryRoster` and `SpaceCombatLossLedger` with the existing campaign unit indexes and destruction results. Verify the same units count at the same point in battle aftermath, including neutral and delivering units where applicable.
  - Put `SpaceCombatSupportConfig` beside `GameConfig`. Gameplay selects and applies those settings.
  - Load tactical artwork, audio, and effects from the existing ship catalogs, faction themes, and planet records.
- Review and ship tactical snapshots and synchronization with the multiplayer driver in PR #735.
- Put arrival animation, briefing playback, display cycling, and highlights in the tactical UI. Keep the rules for when orders are accepted and what orders do in Tactical Core.
- Use the campaign ship's repair schedule to fix damaged components after the battle.
- Store backup drive ratings alongside the other installed hyperdrives.
- Settle destruction, withdrawal, and blockade reactions explicitly at battle completion before applying loyalty and support. Verify the current ordering before removing the dedicated result-bus phases and pending result source.
- Apply the final fighter counts and ship damage once through the campaign result path. Bring PR #735 onto that path, then remove the extra `BattleResultReconciler` once the result-path tests cover those updates.
- Validate one battle-entry roster and deploy that same roster. Use the same admission checks when reporting availability and starting the battle. Preserve eligibility filters and registration order for fleets, ships, fighters, and other carried units. Verify neutral and third-faction handling separately before changing who enters a battle.
- Give each carrier one owner for occupied, reserved, and available berths. Keep occupied and reserved counts distinct. Preserve the existing launch order, random draws, and timing, and check every attach, reserve, launch, recover, and detach transition before deriving counts from the lists. Preserve end-of-battle reassignment and station fallback.
- Store movement collision and turn limits on the ship. Preserve the original effective values when moving their ownership.
- Give Death Star attack eligibility one gameplay owner. Share the common station, fighter-count, and existing-run checks across targeting, briefing, and order admission. Preserve any extra checks tied to the caller, including withdrawal, command authority, and the AI's pending attack request.
- Reuse the battle roster when building reports. Capture the extra report fields needed for cargo and personnel without making a second full copy of every unit.
- Record active and requested group membership once each. Derive reverse lookups when applying multiplayer snapshots.
- Share the equipment and component-damage representation used to enter and leave automatic and manual combat. Preserve each mode's simulation rules. Track auto-resolve's missing component damage as a separate source-parity fix.
- Complete battle resume through the normal save and load path. Rebuild the encounter, scheduler phase, clock, random stream, and queued work before accepting a mid-battle save. Restore the original paused-on-load behavior and compare the next commands and final result with an uninterrupted battle.
- Remove the unused `_torpedoStrength` field and the unused unit-level `TargetID` that only passes through snapshots. Keep the target fields used by actual orders and events.
- Replace the seven ending flags in the completed network result with the information the receiving path uses. Preserve the separate local path that asks for an immediate result.

## Source checks for the cleanup

Reviewed the recovered source at `b3a8dc64`. Use the following checks when implementing these actions.

- **Equipment and physics.** Preserve the original per-arc weapon totals, recharge math, and firing order when replacing the component model. The original capital-ship constructor uses a collision diameter of `19.0f` and a special turn cap for resource `0x15`. The other capital-ship fallback is stored as `0x40666667`. #840 currently uses `3.6f` (`0x40666666`) for that fallback. The recovered engine can override the collision diameter and half-height with the model bounds. Treat existing differences as source-parity work separate from moving the fields. [Capital initialization](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/CapitalShipArcAttackTacticalObject.cpp#L189) · [Model bounds](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/TacticalShipGroupCommandManagerBase.cpp#L902)
- **Carrier state.** The recovered code tracks occupied and reserved berths separately. Initial docking increments both, a recovery reservation increments reserved, a recovered landing increments occupied, and the survivor assignment increments occupied alone. Original launch and survivor selection depend on stable traversal order. The relationship refactor must preserve those transitions and the final landing assignments. [Carrier transitions](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/TacticalEngagementHelper.cpp#L242) · [Launch timing](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/TacticalEngagementHelper.cpp#L390) · [Survivors](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/TacticalShipGroupCommandManagerFullState.cpp#L101)
- **Tactical input and presentation.** Keep the simulation's order admission, pause and clock boundaries, selection-driven orders, and the order in which cues are triggered. The recovered briefing reads a shared Death Star gate. The AI also checks its request latch before submitting an attack. Preserve those separate checks when sharing the common gate and moving playback into UI. [Death Star gate and notifications](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/TacticalShipGroupCommandManagerBase.cpp#L1253) · [AI request](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/TacticalCommandManagerSideDisplayStateBase.cpp#L795)
- **Campaign recovery and aftermath.** The original tries the primary drive before the backup and repairs hull before attempting one weighted component repair on the same campaign pulse. Preserve both. Apply the final fighter links and ship damage through one campaign result path. Preserve blockade, loss accounting, and support and loyalty event order. The original chooses the aftermath side from forces still at the planet, so verify that check before replacing the loss ledger or removing the special result-bus phases. Keep equivalent report coverage and before-and-after values when removing extra copies. [Hyperdrive](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/LargeShipCombatUnitBase.cpp#L613) · [Repair](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/LargeShipCombatUnitBase.cpp#L1217) · [Blockade](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/WorldLocationBase.cpp#L66) · [Aftermath](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/Galaxy.cpp#L5960)
- **Abstract and played results.** Both original modes use the same battle-state builder and result applier, which read and write ship component damage. #840's auto-resolver starts its damage array at zero and reports hull only. Sharing the representation preserves the original handoff, but closing that existing gap changes our current auto-resolve outcomes and needs its own comparison. The played-battle immediate-result flag can start an abstract continuation. Keep that branch when shrinking the completed network outcome. [Mode setup](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/MainGameLoopStartupController.cpp#L1250) · [Mode completion](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/MainGameLoopStartupController.cpp#L1339) · [Result import](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/TacticalBattleResultApplier.cpp#L689)
- **Replication and resume.** Keep requests distinct from applied orders and group membership. Derive reverse indexes from the appropriate membership list. Compare host and guest command order, final results, and presentation cues after moving replication. The original save includes the command manager's clock and dispatch phase, ordered object lists, and notification state. It sets pause on load. Resume tests must cover pending launches, shots, recovery, and the next random draws. [Original save](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/TacticalShipGroupCommandManagerBase.cpp#L4323) · [Original load](https://github.com/tjaworski/rebexe-source/blob/b3a8dc64/recovered/TacticalShipGroupCommandManagerBase.cpp#L4617)

## Decisions still open

- Define what the full resume checkpoint needs beyond unit state, including the clock, random stream, and pending launch, firing, and movement work. Verify resume by comparing an uninterrupted fight with a save and reload.

Preserve source behavior by comparing seeded fights before and after the model change. Check firing arcs, shot timing, targets, recharge order, damage, and campaign outcomes.
