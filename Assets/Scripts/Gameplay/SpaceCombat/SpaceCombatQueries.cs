using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Tactical;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Answers encounter and withdrawal questions without starting or resolving combat.
    /// </summary>
    public sealed class SpaceCombatQueries
    {
        private readonly GameRoot _game;
        private readonly SpaceCombatWithdrawalPlanner _withdrawalPlanner;

        /// <summary>
        /// Resolves the two participants in campaign order so their slots are stable across attacks and defense.
        /// </summary>
        /// <param name="campaignFactions">The campaign's ordered factions.</param>
        /// <param name="attackerID">The attacking faction's instance ID.</param>
        /// <param name="defenderID">The defending faction's instance ID.</param>
        /// <param name="factions">The participants in campaign order.</param>
        /// <returns>Whether both participants are present.</returns>
        internal static bool TryResolveBattleFactions(
            List<Faction> campaignFactions,
            string attackerID,
            string defenderID,
            out (Faction First, Faction Second) factions
        )
        {
            factions = default;
            if (
                string.IsNullOrEmpty(attackerID)
                || string.IsNullOrEmpty(defenderID)
                || attackerID == defenderID
            )
                return false;
            int attacker = campaignFactions.FindIndex(faction => faction.InstanceID == attackerID);
            int defender = campaignFactions.FindIndex(faction => faction.InstanceID == defenderID);
            if (attacker < 0 || defender < 0)
                return false;

            factions = (
                campaignFactions[Math.Min(attacker, defender)],
                campaignFactions[Math.Max(attacker, defender)]
            );
            return true;
        }

        /// <summary>
        /// Orders fighter designs using the faction roster and the designs present in battle.
        /// </summary>
        /// <param name="templates">The campaign's available fighter designs.</param>
        /// <param name="deployed">The squadrons in this battle.</param>
        /// <param name="ownerID">The faction deploying the squadrons.</param>
        /// <returns>The unique design IDs in formation order.</returns>
        internal static List<string> GetFighterTypeOrder(
            IEnumerable<Starfighter> templates,
            IEnumerable<Starfighter> deployed,
            string ownerID
        )
        {
            Dictionary<string, Starfighter> designs = new(StringComparer.Ordinal);
            foreach (Starfighter design in templates)
                if (
                    design.FormationOrder.HasValue
                    && design.ManufacturingFactionInstanceIDs?.Contains(ownerID) == true
                )
                    designs.TryAdd(design.TypeID ?? string.Empty, design);
            foreach (Starfighter fighter in deployed)
                designs.TryAdd(fighter.TypeID ?? string.Empty, fighter);

            return designs
                .OrderBy(entry => entry.Value.GetFormationOrder())
                .ThenBy(entry => entry.Key, StringComparer.Ordinal)
                .Select(entry => entry.Key)
                .ToList();
        }

        /// <summary>
        /// Creates space-combat queries for the current game.
        /// </summary>
        /// <param name="game">The game containing fleets, factions, and planets.</param>
        /// <param name="movement">The movement queries supplying evacuation eligibility.</param>
        public SpaceCombatQueries(GameRoot game, MovementQueries movement)
        {
            _game = game;
            _withdrawalPlanner = new SpaceCombatWithdrawalPlanner(movement);
        }

        /// <summary>
        /// Reads the military value of a ship, squadron, or regiment.
        /// </summary>
        /// <param name="unit">The battle participant being evaluated or updated.</param>
        /// <returns>The unit's military value, or zero for other entities.</returns>
        internal static int GetMilitaryValue(ISceneNode unit) =>
            unit switch
            {
                Regiment regiment => regiment.UprisingDefense,
                CapitalShip ship => ship.UprisingDefense,
                Starfighter fighter => fighter.UprisingDefense,
                _ => 0,
            };

        /// <summary>
        /// Returns whether both sides belong to AI-controlled factions.
        /// </summary>
        /// <param name="decision">The combat decision to evaluate.</param>
        /// <returns>True when both sides are AI-controlled.</returns>
        internal bool BothSidesAIControlled(SpaceCombatDecision decision)
        {
            Faction attacker = _game.GetFactionByOwnerInstanceID(decision.AttackerOwnerInstanceID);
            Faction defender = _game.GetFactionByOwnerInstanceID(decision.DefenderOwnerInstanceID);
            return attacker != null
                && defender != null
                && _game.IsFactionAIControlled(attacker)
                && _game.IsFactionAIControlled(defender);
        }

        /// <summary>
        /// Gets the same pending participants used when entering tactical combat.
        /// </summary>
        /// <param name="decision">The current campaign encounter.</param>
        /// <param name="factory">The tactical deployment rules available for this session.</param>
        /// <param name="roster">The participants admitted by the deployment rules.</param>
        /// <returns>Whether the pending combat can be deployed.</returns>
        internal bool TryGetTacticalRoster(
            SpaceCombatDecision decision,
            TacticalCombatFactory factory,
            out TacticalCombatFactory.EncounterRoster roster
        )
        {
            roster = null;
            if (factory == null || !factory.TryPrepare(decision, out roster))
                return false;

            // In a shared battle neither player can use the solo immediate-result action.
            // Leave Fight available if neither side can damage hulls or withdraw.
            if (
                _game.Metadata?.IsMultiplayer == true
                && !TacticalCombatFireControl.CanDamageHulls(
                    roster.Units.Select(entry => (entry.Source, entry.Side))
                )
            )
            {
                if (
                    !CanRetreatTactically(roster, roster.Attacker, roster.Defender)
                    && !CanRetreatTactically(roster, roster.Defender, roster.Attacker)
                )
                {
                    roster = null;
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Checks whether the deployed side can move a surviving unit to a strategic fallback.
        /// </summary>
        /// <param name="roster">The units admitted to the encounter.</param>
        /// <param name="side">The force considering withdrawal.</param>
        /// <param name="opponents">The force that can block withdrawal.</param>
        /// <returns>True when a tactical departure has a legal campaign destination.</returns>
        private bool CanRetreatTactically(
            TacticalCombatFactory.EncounterRoster roster,
            TacticalCombatFactory.EncounterSide side,
            TacticalCombatFactory.EncounterSide opponents
        )
        {
            if (IsRetreatBlockedByGravityWell(roster.Planet, opponents.Fleets))
                return false;

            var eligible = roster
                .Units.Where(entry =>
                    entry.Side == side.Side
                    && (
                        entry.Source is not CapitalShip ship
                        || TacticalCombatDamage.GetDamage(ship, TacticalShipSystem.Engines) < 4
                    )
                )
                .Select(entry => (ISceneNode)entry.Source)
                .ToHashSet();
            return GetWithdrawalPlan(
                side.Fleets,
                roster.Planet,
                side.OwnerID,
                eligible
            ).CanWithdraw;
        }

        /// <summary>
        /// Builds the result that pauses a player-involved encounter.
        /// </summary>
        /// <param name="decision">The pending combat decision.</param>
        /// <returns>The pending-combat result.</returns>
        internal PendingCombatResult BuildPendingCombatResult(SpaceCombatDecision decision)
        {
            List<Fleet> attackerFleets = GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenderFleets = GetFleets(decision.DefenderFleetInstanceIDs);
            Planet planet = ResolveCombatPlanet(decision);

            return new PendingCombatResult
            {
                AttackerOwnerInstanceID = decision.AttackerOwnerInstanceID,
                DefenderOwnerInstanceID = decision.DefenderOwnerInstanceID,
                PlanetInstanceID = planet?.InstanceID,
                RequiresBothResponses =
                    _game.GetFactionPlayer(decision.AttackerOwnerInstanceID)?.ControllerType
                        == PlayerControllerType.Human
                    && _game.GetFactionPlayer(decision.DefenderOwnerInstanceID)?.ControllerType
                        == PlayerControllerType.Human,
                AttackerRetreatResponse = decision.AttackerRetreatResponse,
                DefenderRetreatResponse = decision.DefenderRetreatResponse,
                AttackerCanRetreat = CanRetreatForces(
                    attackerFleets,
                    defenderFleets,
                    planet,
                    decision.AttackerOwnerInstanceID
                ),
                DefenderCanRetreat = CanRetreatForces(
                    defenderFleets,
                    attackerFleets,
                    planet,
                    decision.DefenderOwnerInstanceID
                ),
                Tick = _game.CurrentTick,
            };
        }

        /// <summary>
        /// Finds the first pair of hostile space forces occupying the same planet.
        /// </summary>
        /// <param name="excludedFleetIds">Fleet instance IDs to skip.</param>
        /// <param name="contestedPlanet">The planet occupied by both sides.</param>
        /// <param name="attackerOwnerInstanceId">The attacking owner identifier.</param>
        /// <param name="defenderOwnerInstanceId">The defending owner identifier.</param>
        /// <param name="attackerFleets">The attacking fleets.</param>
        /// <param name="defenderFleets">The defending fleets.</param>
        /// <returns>True if hostile space forces were found.</returns>
        internal bool TryFindContestedForces(
            HashSet<string> excludedFleetIds,
            out Planet contestedPlanet,
            out string attackerOwnerInstanceId,
            out string defenderOwnerInstanceId,
            out List<Fleet> attackerFleets,
            out List<Fleet> defenderFleets
        )
        {
            contestedPlanet = null;
            attackerOwnerInstanceId = null;
            defenderOwnerInstanceId = null;
            attackerFleets = null;
            defenderFleets = null;

            foreach (Planet planet in _game.GetSceneNodesByType<Planet>())
            {
                List<Fleet> fleets = planet
                    .GetChildren<Fleet>()
                    .Where(fleet =>
                        !fleet.IsInCombat
                        && !excludedFleetIds.Contains(fleet.GetInstanceID())
                        && fleet.Movement == null
                        && HasActiveSpaceUnits(fleet)
                    )
                    .ToList();

                List<string> ownerInstanceIds = GetSpaceForceOwners(planet, fleets)
                    .OrderBy(ownerInstanceId => ownerInstanceId)
                    .ToList();

                if (ownerInstanceIds.Count < 2)
                    continue;

                string firstOwnerInstanceId = ownerInstanceIds[0];
                string secondOwnerInstanceId = ownerInstanceIds[1];
                List<Fleet> firstFleets = fleets
                    .Where(fleet => fleet.GetOwnerInstanceID() == firstOwnerInstanceId)
                    .ToList();
                List<Fleet> secondFleets = fleets
                    .Where(fleet => fleet.GetOwnerInstanceID() == secondOwnerInstanceId)
                    .ToList();

                string planetOwnerInstanceId = planet.GetOwnerInstanceID();
                bool firstOwnerDefends = planetOwnerInstanceId == firstOwnerInstanceId;
                bool secondOwnerDefends = planetOwnerInstanceId == secondOwnerInstanceId;
                attackerOwnerInstanceId = firstOwnerDefends
                    ? secondOwnerInstanceId
                    : firstOwnerInstanceId;
                defenderOwnerInstanceId = firstOwnerDefends
                    ? firstOwnerInstanceId
                    : secondOwnerInstanceId;
                attackerFleets = firstOwnerDefends ? secondFleets : firstFleets;
                defenderFleets = firstOwnerDefends ? firstFleets : secondFleets;

                if (
                    !firstOwnerDefends
                    && !secondOwnerDefends
                    && attackerFleets.Count == 0
                    && defenderFleets.Count > 0
                )
                {
                    (attackerOwnerInstanceId, defenderOwnerInstanceId) = (
                        defenderOwnerInstanceId,
                        attackerOwnerInstanceId
                    );
                    (attackerFleets, defenderFleets) = (defenderFleets, attackerFleets);
                }

                contestedPlanet = planet;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Reports whether a battle is underway or opposing forces still need to fight at this planet.
        /// </summary>
        /// <param name="planet">The system whose orbit must settle before personnel depart.</param>
        /// <returns>True while the battle is active or at least two sides have combat units present.</returns>
        internal static bool HasContestedOrbit(Planet planet)
        {
            IReadOnlyList<Fleet> fleets = planet.GetChildren<Fleet>();
            return fleets.Any(fleet => fleet.IsInCombat)
                || GetSpaceForceOwners(
                        planet,
                        fleets.Where(fleet => fleet.Movement == null && HasActiveSpaceUnits(fleet))
                    )
                    .Skip(1)
                    .Any();
        }

        /// <summary>
        /// Finds the distinct sides represented by eligible fleets and stationed squadrons.
        /// </summary>
        /// <param name="planet">The system supplying surface-based fighters.</param>
        /// <param name="fleets">The fleets eligible for this check.</param>
        /// <returns>Nonempty faction identifiers in encounter order.</returns>
        private static IEnumerable<string> GetSpaceForceOwners(
            Planet planet,
            IEnumerable<Fleet> fleets
        ) =>
            fleets
                .Select(fleet => fleet.GetOwnerInstanceID())
                .Concat(
                    GetActivePlanetStarfighters(planet, null)
                        .Select(fighter => fighter.GetOwnerInstanceID())
                )
                .Where(owner => !string.IsNullOrEmpty(owner))
                .Distinct();

        /// <summary>
        /// Reports whether at least one force on one side can withdraw from its opponent.
        /// </summary>
        /// <param name="fleets">The fleets requesting withdrawal.</param>
        /// <param name="opponents">The opposing fleets.</param>
        /// <param name="planet">The combat planet.</param>
        /// <param name="ownerInstanceId">The withdrawing faction identifier.</param>
        /// <returns>True when at least one capital ship or fighter can evacuate.</returns>
        public bool CanRetreatForces(
            IReadOnlyList<Fleet> fleets,
            IReadOnlyList<Fleet> opponents,
            Planet planet,
            string ownerInstanceId
        )
        {
            return !IsRetreatBlockedByGravityWell(planet, opponents)
                && GetWithdrawalPlan(fleets, planet, ownerInstanceId).CanWithdraw;
        }

        /// <summary>
        /// Builds a capacity-aware withdrawal plan without mutating combat or movement state.
        /// </summary>
        /// <param name="fleets">The side's participating fleets.</param>
        /// <param name="planet">The combat planet.</param>
        /// <param name="ownerInstanceId">The withdrawing faction identifier.</param>
        /// <param name="eligibleUnits">
        /// The units that completed tactical withdrawal, or null to consider every participant.
        /// </param>
        /// <param name="participatingFighters">The captured combat squadrons when their campaign hosts no longer describe the roster.</param>
        /// <returns>The reserved withdrawal plan.</returns>
        internal SpaceCombatWithdrawalPlan GetWithdrawalPlan(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId,
            ISet<ISceneNode> eligibleUnits = null,
            IReadOnlyList<Starfighter> participatingFighters = null
        )
        {
            return _withdrawalPlanner.CreatePlan(
                fleets,
                planet,
                ownerInstanceId,
                eligibleUnits,
                participatingFighters
            );
        }

        /// <summary>
        /// Reserves destinations for actual departures without replacing tactical recovery assignments.
        /// </summary>
        /// <param name="fleets">The participating fleets.</param>
        /// <param name="planet">The encounter's planet.</param>
        /// <param name="ownerInstanceId">The departing faction.</param>
        /// <param name="departures">The units that escaped.</param>
        /// <param name="recoveries">The completed battle's fighter assignments.</param>
        /// <returns>The reserved departure plan.</returns>
        internal SpaceCombatWithdrawalPlan GetTacticalWithdrawalPlan(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId,
            ISet<ISceneNode> departures,
            IReadOnlyList<FighterRecoveryResult> recoveries
        )
        {
            return _withdrawalPlanner.CreateTacticalPlan(
                fleets,
                planet,
                ownerInstanceId,
                departures,
                recoveries
            );
        }

        /// <summary>
        /// Determines whether any opposing fleet projects a gravity well at the combat planet.
        /// </summary>
        /// <param name="fleets">The fleets attempting to retreat.</param>
        /// <param name="opponents">The opposing fleets.</param>
        /// <returns>True when an active opposing ship blocks withdrawal.</returns>
        internal static bool IsRetreatBlockedByGravityWell(
            IReadOnlyList<Fleet> fleets,
            IReadOnlyList<Fleet> opponents
        )
        {
            Planet fleetPlanet = fleets
                ?.Select(fleet => fleet?.GetParentOfType<Planet>())
                .FirstOrDefault(planet => planet != null);
            return IsRetreatBlockedByGravityWell(fleetPlanet, opponents);
        }

        /// <summary>
        /// Determines whether an opposing fleet projects a gravity well at a specified planet.
        /// </summary>
        /// <param name="planet">The planet where withdrawal would begin.</param>
        /// <param name="opponents">The opposing fleets.</param>
        /// <returns>True when an active opposing ship blocks withdrawal.</returns>
        internal static bool IsRetreatBlockedByGravityWell(
            Planet planet,
            IReadOnlyList<Fleet> opponents
        )
        {
            return planet != null
                && opponents?.Any(opponent =>
                    opponent?.GetParentOfType<Planet>() == planet
                    && GetActiveCapitalShips(opponent).Any(ship => ship.HasGravityWell)
                ) == true;
        }

        /// <summary>
        /// Resolves the planet associated with a pending combat decision.
        /// </summary>
        /// <param name="decision">The pending combat decision.</param>
        /// <returns>The recorded or fleet-hosting planet, or null.</returns>
        internal Planet ResolveCombatPlanet(SpaceCombatDecision decision)
        {
            Planet planet = _game.GetSceneNodeByInstanceID<Planet>(decision.PlanetInstanceID);
            if (planet != null)
                return planet;

            Fleet attacker = GetRepresentativeFleet(GetFleets(decision.AttackerFleetInstanceIDs));
            planet = attacker?.GetParentOfType<Planet>();
            if (planet != null)
                return planet;

            Fleet defender = GetRepresentativeFleet(GetFleets(decision.DefenderFleetInstanceIDs));
            return defender?.GetParentOfType<Planet>();
        }

        /// <summary>
        /// Resolves the participating fleets that still exist in the scene graph.
        /// </summary>
        /// <param name="fleetInstanceIds">The participating fleet identifiers.</param>
        /// <returns>The live fleets in encounter order.</returns>
        internal List<Fleet> GetFleets(IEnumerable<string> fleetInstanceIds)
        {
            return (fleetInstanceIds ?? Enumerable.Empty<string>())
                .Select(fleetInstanceId => _game.GetSceneNodeByInstanceID<Fleet>(fleetInstanceId))
                .Where(fleet => fleet != null)
                .ToList();
        }

        /// <summary>
        /// Returns the fleet used to identify a multi-fleet combat side.
        /// </summary>
        /// <param name="fleets">The participating fleets.</param>
        /// <returns>The first fleet in encounter order, or null.</returns>
        internal static Fleet GetRepresentativeFleet(IReadOnlyList<Fleet> fleets)
        {
            return fleets == null || fleets.Count == 0 ? null : fleets[0];
        }

        /// <summary>
        /// Returns whether both recorded sides retain active space forces at the encounter planet.
        /// </summary>
        /// <param name="decision">The encounter to evaluate.</param>
        /// <param name="airborneFighters">The squadrons carried forward from an interactive battle.</param>
        /// <returns>True when hostile active forces still contest the planet.</returns>
        internal bool AreForcesContestingPlanet(
            SpaceCombatDecision decision,
            ISet<Starfighter> airborneFighters = null
        )
        {
            Planet planet = ResolveCombatPlanet(decision);
            if (planet == null)
                return false;

            List<Fleet> attackerFleets = GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenderFleets = GetFleets(decision.DefenderFleetInstanceIDs);

            return decision.AttackerOwnerInstanceID != decision.DefenderOwnerInstanceID
                && (
                    HasActiveSpaceUnits(attackerFleets, planet, decision.AttackerOwnerInstanceID)
                    || airborneFighters?.Any(fighter =>
                        fighter.OwnerInstanceID == decision.AttackerOwnerInstanceID
                    ) == true
                )
                && (
                    HasActiveSpaceUnits(defenderFleets, planet, decision.DefenderOwnerInstanceID)
                    || airborneFighters?.Any(fighter =>
                        fighter.OwnerInstanceID == decision.DefenderOwnerInstanceID
                    ) == true
                );
        }

        /// <summary>
        /// Determines whether a fleet has any active capital ships or starfighters.
        /// </summary>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <returns>True when at least one active space unit remains.</returns>
        internal static bool HasActiveSpaceUnits(Fleet fleet)
        {
            if (fleet == null)
                return false;

            return GetActiveCapitalShips(fleet).Any() || GetActiveStarfighters(fleet).Any();
        }

        /// <summary>
        /// Returns whether an owner has active units across any participating fleet or the planet.
        /// </summary>
        /// <param name="fleets">The owner's participating fleets.</param>
        /// <param name="planet">The encounter planet.</param>
        /// <param name="ownerInstanceId">The owner whose forces are being inspected.</param>
        /// <returns>True when at least one active space unit remains.</returns>
        internal static bool HasActiveSpaceUnits(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId
        )
        {
            return fleets?.Any(fleet =>
                    fleet != null
                    && fleet.Movement == null
                    && fleet.GetParentOfType<Planet>() == planet
                    && HasActiveSpaceUnits(fleet)
                ) == true
                || GetActivePlanetStarfighters(planet, ownerInstanceId).Any();
        }

        /// <summary>
        /// Returns active capital ships in a fleet.
        /// </summary>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <returns>The active capital ships.</returns>
        internal static IEnumerable<CapitalShip> GetActiveCapitalShips(Fleet fleet)
        {
            if (fleet == null)
                return Enumerable.Empty<CapitalShip>();

            return fleet.GetOperationalCapitalShips().Where(ship => ship.CurrentHullStrength > 0);
        }

        /// <summary>
        /// Returns active starfighters carried by active capital ships.
        /// </summary>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <returns>The active starfighter groups.</returns>
        private static IEnumerable<Starfighter> GetActiveStarfighters(Fleet fleet)
        {
            if (fleet == null)
                return Enumerable.Empty<Starfighter>();

            return GetActiveCapitalShips(fleet)
                .SelectMany(ship => ship.GetEmbarkedUnits<Starfighter>())
                .Where(fighter => fighter.CurrentSquadronSize > 0);
        }

        /// <summary>
        /// Returns active starfighters deployed directly to a planet for one owner.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <param name="ownerInstanceId">The owner to filter by, or null for every owner.</param>
        /// <returns>The matching active planetary starfighters.</returns>
        internal static IEnumerable<Starfighter> GetActivePlanetStarfighters(
            Planet planet,
            string ownerInstanceId
        )
        {
            if (planet == null)
                return Enumerable.Empty<Starfighter>();

            return planet
                .GetStationedUnits<Starfighter>()
                .Where(fighter =>
                    (
                        string.IsNullOrEmpty(ownerInstanceId)
                        || fighter.GetOwnerInstanceID() == ownerInstanceId
                    )
                    && fighter.CurrentSquadronSize > 0
                );
        }

        /// <summary>
        /// Determines whether a completed shield generator on a planet protects a planet
        /// destroyer there from fighter attack.
        /// </summary>
        /// <param name="planetDestroyer">The planet destroyer to inspect.</param>
        /// <param name="planet">The planet the planet destroyer is at.</param>
        /// <returns>
        /// True when one of the planet destroyer's owner's generators on the planet lists its
        /// type.
        /// </returns>
        internal static bool IsPlanetDestroyerShielded(CapitalShip planetDestroyer, Planet planet)
        {
            if (
                planetDestroyer?.CanDestroyPlanets != true
                || planet == null
                || string.IsNullOrEmpty(planetDestroyer.TypeID)
            )
                return false;

            string ownerInstanceId = planetDestroyer.GetOwnerInstanceID();
            return planet
                .GetStationedUnits<Building>()
                .Any(building =>
                    building.GetOwnerInstanceID() == ownerInstanceId
                    && building.ProtectedUnitTypeIDs?.Contains(planetDestroyer.TypeID) == true
                );
        }

        /// <summary>
        /// Determines whether a capital ship can participate in space combat.
        /// </summary>
        /// <param name="ship">Capital ship to inspect.</param>
        /// <returns>True when the ship is complete, stationary, and has remaining hull.</returns>
        internal static bool IsActiveCapitalShip(CapitalShip ship)
        {
            return ship.IsAtAssignedContainer() && ship.CurrentHullStrength > 0;
        }

        /// <summary>
        /// Determines whether a starfighter group can participate in space combat.
        /// </summary>
        /// <param name="starfighter">Starfighter group to inspect.</param>
        /// <returns>True when the group is complete, stationary, and has remaining fighters.</returns>
        internal static bool IsActiveStarfighter(Starfighter starfighter)
        {
            return starfighter.IsAtAssignedContainer() && starfighter.CurrentSquadronSize > 0;
        }
    }
}
