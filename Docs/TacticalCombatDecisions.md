# Tactical combat

## Battle state and saves

[ActiveBattle](../Assets/Scripts/Game/Combat/ActiveBattle.cs) stores the attacking and
defending faction IDs and a flat roster of combatants. Each
[CombatUnit](../Assets/Scripts/Game/Combat/CombatUnit.cs) holds a copy of a campaign ship
or squadron with the same instance ID. A squadron records its carrier ID separately, so it
can launch and return without changing the campaign fleet during the battle.

[TacticalCombatSession](../Assets/Scripts/Tactical/Core/TacticalCombatSession.cs) advances
the battle through the [scheduler](../Assets/Scripts/Tactical/Core/TacticalCombatScheduler.cs).
The [save and restore code](../Assets/Scripts/Tactical/Core/TacticalCombatSession.Save.cs)
preserves the clock, random state, queued commands, and shots in flight alongside the roster.

## Ship components and weapons

The ship's [component collection](../Assets/Scripts/Game/ShipComponents/ShipComponentCollection.cs)
holds its equipment and hardpoints. A [hardpoint](../Assets/Scripts/Game/ShipComponents/Hardpoint.cs)
defines the firing arcs, pivots, and muzzle names shared by its weapon banks. Each bank has
its own ID, projectile, and firing settings. The session handles
[weapon fire](../Assets/Scripts/Tactical/Core/TacticalCombatSession.Weapons.cs) and
[damage](../Assets/Scripts/Tactical/Core/TacticalCombatSession.Damage.cs).

## Applying the result

[SpaceCombatCommands](../Assets/Scripts/Gameplay/SpaceCombat/SpaceCombatCommands.cs) applies
the battle outcome to the campaign. It plans fighter recovery before applying losses or
moving surviving squadrons. [MovementCommands](../Assets/Scripts/Gameplay/Movement/MovementCommands.cs)
checks the proposed landings against available hangar space, accounting for pending losses
and ship damage, then moves the surviving squadrons to their assigned destinations.
