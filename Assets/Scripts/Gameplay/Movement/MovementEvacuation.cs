using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Evacuates and relocates units after loss of their current location.
    /// </summary>
    internal sealed class MovementEvacuation
    {
        private readonly GameRoot _game;
        private readonly MovementQueries _queries;
        private readonly MovementTransit _transit;
        private readonly PersonnelMovementEncounterResolver _personnelEncounters;
        private readonly PersonnelCommands _personnelCommands;
        private readonly IRandomNumberProvider _movementRandom;
        private readonly List<GameResult> _pendingResults;

        /// <summary>
        /// Creates the service for this campaign.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="queries">The movement eligibility and route queries.</param>
        /// <param name="transit">The operations that commit transit and relocation.</param>
        /// <param name="personnelEncounters">Resolves encounters at personnel checkpoints.</param>
        /// <param name="personnelCommands">Handles capture of stranded personnel.</param>
        /// <param name="movementRandom">The campaign movement random stream.</param>
        /// <param name="pendingResults">The movement results awaiting delivery.</param>
        internal MovementEvacuation(
            GameRoot game,
            MovementQueries queries,
            MovementTransit transit,
            PersonnelMovementEncounterResolver personnelEncounters,
            PersonnelCommands personnelCommands,
            IRandomNumberProvider movementRandom,
            List<GameResult> pendingResults
        )
        {
            _game = game;
            _queries = queries;
            _transit = transit;
            _personnelEncounters = personnelEncounters;
            _personnelCommands = personnelCommands;
            _movementRandom = movementRandom;
            _pendingResults = pendingResults;
        }

        /// <summary>
        /// Moves a unit to the nearest planet owned by its faction that accepts it.
        /// </summary>
        /// <param name="unit">The unit to evacuate.</param>
        /// <param name="leaveOriginPlanet">Whether destinations at the current planet are excluded.</param>
        private void EvacuateToNearestFriendlyPlanet(IMovable unit, bool leaveOriginPlanet = false)
        {
            TryEvacuateToNearestFriendlyPlanet(
                unit,
                _pendingResults,
                leaveOriginPlanet: leaveOriginPlanet
            );
        }

        /// <summary>
        /// Relocates active squadrons restored at planets that cannot station them.
        /// </summary>
        /// <returns>The relocation and loss results for the restored squadrons.</returns>
        internal IReadOnlyList<GameResult> ReconcileStarfighterStationing()
        {
            IReadOnlyList<Planet> planets = _game.GetSceneNodesByType<Planet>().ToList();
            List<(Planet Planet, Starfighter Fighter)> displaced = planets
                .SelectMany(planet =>
                    planet
                        .DirectOrbitalStarfighters.Where(fighter =>
                            fighter.IsEnabled
                            && SpaceCombatQueries.IsActiveStarfighter(fighter)
                            && !string.IsNullOrEmpty(fighter.OwnerInstanceID)
                            && !planet.CanAcceptChild(fighter)
                        )
                        .Select(fighter => (planet, fighter))
                )
                .OrderBy(entry => entry.fighter.GetOperationalHyperdrive() > 0)
                .ToList();
            if (displaced.Count == 0)
                return Array.Empty<GameResult>();

            List<ContainerNode> destinations = planets
                .Cast<ContainerNode>()
                .Concat(
                    _game
                        .GetSceneNodesByType<CapitalShip>()
                        .Where(ship => ship.CurrentHullStrength > 0)
                )
                .ToList();
            List<GameResult> results = new();
            foreach ((Planet planet, Starfighter fighter) in displaced)
            {
                if (
                    TryEvacuateToNearestFriendlyPlanet(
                        fighter,
                        results,
                        preferFriendlyPlanets: true,
                        noDestinationLogLevel: GameLogger.LogLevel.Debug,
                        receivingContainers: destinations
                    )
                )
                    continue;

                _game.DeleteNode(fighter);
                results.Add(new StrandedStarfighterLostResult(fighter, planet, _game.CurrentTick));
            }
            return results;
        }

        /// <summary>
        /// Attempts to move a unit to the nearest friendly destination.
        /// </summary>
        /// <param name="unit">The unit to evacuate.</param>
        /// <param name="results">The collection receiving movement facts.</param>
        /// <param name="force">Whether the relocation may cross planets without its own mobility.</param>
        /// <param name="opposingBlockadeAtDeparture">
        /// Whether the unit faced an opposing blockade before a preceding state transition, or
        /// null to inspect the current planet state.
        /// </param>
        /// <param name="leaveOriginPlanet">Whether destinations at the current planet are excluded.</param>
        /// <param name="preferFriendlyPlanets">
        /// Whether local carriers take precedence, followed by friendly planets and then remote carriers.
        /// </param>
        /// <param name="noDestinationLogLevel">The severity when no destination accepts the unit.</param>
        /// <param name="receivingContainers">The registered destinations already collected for this operation, when available.</param>
        /// <returns>True when a safe destination accepts the unit.</returns>
        internal bool TryEvacuateToNearestFriendlyPlanet(
            IMovable unit,
            ICollection<GameResult> results,
            bool force = false,
            bool? opposingBlockadeAtDeparture = null,
            bool leaveOriginPlanet = false,
            bool preferFriendlyPlanets = false,
            GameLogger.LogLevel noDestinationLogLevel = GameLogger.LogLevel.Warning,
            IEnumerable<ContainerNode> receivingContainers = null
        )
        {
            if (unit == null)
                throw new ArgumentNullException(nameof(unit));
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            string ownerID = MovementRules.GetMovementControlOwner(unit);
            if (string.IsNullOrEmpty(ownerID))
            {
                unit.Movement = null;
                GameLogger.Warning($"{unit.GetDisplayName()} has no owner; cannot evacuate.");
                return false;
            }

            Planet currentPlanet = unit.GetParentOfType<Planet>();
            if (unit is Fleet inactiveFleet && !inactiveFleet.HasOperationalCapitalShips())
            {
                Planet rebasePlanet = _queries
                    .FindSafeRelocationDestinations(
                        unit,
                        currentPlanet,
                        forceInterplanetaryTravel: true
                    )
                    .OfType<Planet>()
                    .FirstOrDefault();
                if (rebasePlanet != null)
                {
                    _transit.MoveNode(inactiveFleet, rebasePlanet, results);
                    results.Add(
                        new UnitPlacedResult
                        {
                            Unit = inactiveFleet,
                            PreviousPlanet = currentPlanet,
                            Tick = _game.CurrentTick,
                        }
                    );
                    _transit.RetargetInTransitJoiners(inactiveFleet, currentPlanet, rebasePlanet);
                    GameLogger.Log(
                        $"{inactiveFleet.GetDisplayName()} rebased to {rebasePlanet.GetDisplayName()} because it has no operational capital ships."
                    );
                    return true;
                }
            }

            foreach (
                ContainerNode fallback in _queries.FindSafeRelocationDestinations(
                    unit,
                    currentPlanet,
                    forceInterplanetaryTravel: force,
                    leaveOriginPlanet: leaveOriginPlanet,
                    preferFriendlyPlanets: preferFriendlyPlanets,
                    receivingContainers: receivingContainers
                )
            )
            {
                if (
                    preferFriendlyPlanets
                    && fallback is CapitalShip
                    && fallback.GetParentOfType<Planet>() == currentPlanet
                )
                    return _transit.ExecuteAcceptedMove(
                        unit,
                        fallback,
                        results,
                        out _,
                        _game.GenerateRuntimeIdentifier(),
                        opposingBlockadeAtDeparture: opposingBlockadeAtDeparture
                    );

                if (
                    _transit.ExecuteMove(
                        unit,
                        fallback,
                        results,
                        out _,
                        opposingBlockadeAtDeparture: opposingBlockadeAtDeparture,
                        forceInterplanetaryTravel: force
                    )
                )
                    return true;
            }

            unit.Movement = null;
            GameLogger.Log(
                $"{unit.GetDisplayName()} has no reachable evacuation destination.",
                noDestinationLogLevel
            );
            return false;
        }

        /// <summary>
        /// Evacuates free officers from an occupied planet or resolves capture when they are stranded.
        /// </summary>
        /// <param name="officers">The displaced officers stationed together at the origin.</param>
        /// <param name="origin">The planet under hostile control.</param>
        /// <param name="occupier">The faction holding the planet.</param>
        /// <param name="results">The collection receiving movement, injury, and custody results.</param>
        internal void EvacuateOfficers(
            IReadOnlyList<Officer> officers,
            Planet origin,
            Faction occupier,
            List<GameResult> results
        )
        {
            foreach (
                IGrouping<string, Officer> party in officers.GroupBy(officer =>
                    officer.GetOwnerInstanceID()
                )
            )
            {
                List<Officer> evacuees = party.ToList();
                // Officers from the same faction at the same origin have the same available destinations.
                Officer first = evacuees[0];
                ContainerNode destination = _queries
                    .FindSafeRelocationDestinations(first, origin, forceInterplanetaryTravel: true)
                    .FirstOrDefault(candidate =>
                        _queries.TryResolveAcceptedDestination(first, candidate, out _, out _)
                    );
                if (destination == null)
                {
                    foreach (Officer officer in evacuees)
                        CaptureStrandedOfficer(officer, origin, occupier, results);
                    continue;
                }

                _personnelEncounters.ResolveGroup(
                    evacuees,
                    origin,
                    results,
                    PersonnelMovementEncounterLocation.Surface
                );
                evacuees.RemoveAll(officer => officer.IsCaptured || officer.IsKilled);
                _personnelEncounters.ResolveGroup(evacuees, origin, results);
                evacuees.RemoveAll(officer => officer.IsCaptured || officer.IsKilled);
                if (evacuees.Count == 0)
                    continue;

                int transitTicks = _transit.CalculateGroupTransitTicks(
                    evacuees,
                    Enumerable.Repeat(destination, evacuees.Count).ToArray()
                );
                string groupID = _game.GenerateRuntimeIdentifier();
                foreach (Officer officer in evacuees)
                    _transit.ExecuteReturnMove(
                        officer,
                        destination,
                        results,
                        groupID,
                        transitTicks
                    );
            }
        }

        /// <summary>
        /// Resolves the injury risk of a stranded officer before placing the survivor in custody.
        /// </summary>
        /// <param name="officer">The officer with no friendly retreat destination.</param>
        /// <param name="planet">The planet where the officer was stranded.</param>
        /// <param name="occupier">The faction taking custody.</param>
        /// <param name="results">The collection receiving injury and custody results.</param>
        /// <param name="applyInjury">Whether the officer faces an injury roll before capture.</param>
        internal void CaptureStrandedOfficer(
            Officer officer,
            Planet planet,
            Faction occupier,
            ICollection<GameResult> results,
            bool applyInjury = true
        )
        {
            if (applyInjury)
                ApplyRecoveryInjury(officer, planet, results);
            if (officer.IsKilled)
                return;

            OfficerCaptureStateResult capture = CaptiveStateTransition.Capture(
                officer,
                occupier,
                capturingUnit: null,
                planet,
                _game,
                _movementRandom,
                _game.CurrentTick
            );
            if (capture != null)
                results.Add(capture);
        }

        /// <summary>
        /// Evacuates an existing free-personnel travel party with one shared transit duration.
        /// </summary>
        /// <param name="participants">The travelling personnel with one owner, position, and group ID.</param>
        /// <param name="results">The collection receiving the evacuation results.</param>
        /// <param name="opposingBlockadeAtDeparture">The blockade state before the ownership change.</param>
        /// <returns>The personnel successfully assigned to a common evacuation destination.</returns>
        internal IReadOnlyList<IMovable> EvacuatePersonnelGroup(
            IReadOnlyList<IMovable> participants,
            ICollection<GameResult> results,
            bool? opposingBlockadeAtDeparture
        )
        {
            if (participants == null)
                throw new ArgumentNullException(nameof(participants));
            if (results == null)
                throw new ArgumentNullException(nameof(results));
            if (participants.Count < 2)
                return Array.Empty<IMovable>();

            IMovable first = participants[0];
            Planet origin = first?.GetParentOfType<Planet>();
            if (
                origin == null
                || string.IsNullOrEmpty(first.Movement?.MovementGroupID)
                || participants.Any(unit =>
                    unit is not IMissionParticipant
                    || unit is Officer { IsCaptured: true } or Officer { IsKilled: true }
                    || unit.GetOwnerInstanceID() != first.GetOwnerInstanceID()
                    || unit.GetParentOfType<Planet>() != origin
                    || unit.Movement?.MovementGroupID != first.Movement.MovementGroupID
                    || unit.Movement.CurrentPosition != first.Movement.CurrentPosition
                )
            )
                return Array.Empty<IMovable>();

            List<IMovable> units = participants.ToList();
            Dictionary<IMovable, MovementState> movements = units.ToDictionary(
                unit => unit,
                unit => unit.Movement
            );
            foreach (
                ContainerNode fallback in _queries.FindSafeRelocationDestinations(
                    first,
                    origin,
                    forceInterplanetaryTravel: true
                )
            )
            {
                if (!_queries.CanUseSafeRelocationDestination(units, fallback))
                    continue;

                List<ContainerNode> destinations;
                bool accepted;
                foreach (IMovable unit in units)
                    unit.Movement = null;
                try
                {
                    accepted = _queries.TryResolveMoveGroupDestinations(
                        units,
                        fallback,
                        out destinations,
                        out _
                    );
                }
                finally
                {
                    MovementTransit.RestoreMovement(movements);
                }
                if (!accepted)
                    continue;

                int transitTicks = _transit.CalculateGroupTransitTicks(units, destinations);
                string groupID = _game.GenerateRuntimeIdentifier();
                List<IMovable> evacuated = new();
                for (int index = 0; index < units.Count; index++)
                {
                    if (
                        _transit.ExecuteAcceptedMove(
                            units[index],
                            destinations[index],
                            results,
                            out _,
                            groupID,
                            transitTicksOverride: transitTicks,
                            opposingBlockadeAtDeparture: opposingBlockadeAtDeparture
                        )
                    )
                        evacuated.Add(units[index]);
                }
                return evacuated;
            }

            return Array.Empty<IMovable>();
        }

        /// <summary>
        /// Relocates units to a compatible ship in their current fleet or, when none can accept
        /// them, sends them toward the nearest eligible planet owned by their movement controller.
        /// </summary>
        /// <param name="units">The units to relocate from their current containers.</param>
        internal void RelocateUnits(IEnumerable<IMovable> units)
        {
            if (units == null)
                throw new ArgumentNullException(nameof(units));

            foreach (
                IMovable unit in units
                    .Where(unit => unit != null)
                    .OrderBy(unit =>
                        unit is Starfighter fighter && fighter.GetOperationalHyperdrive() <= 0
                            ? 0
                            : 1
                    )
                    .ToList()
            )
            {
                ISceneNode node = unit;
                CapitalShip currentShip = node?.GetParentOfType<CapitalShip>();
                Fleet fleet = node?.GetParentOfType<Fleet>();
                List<CapitalShip> availableShips = (
                    fleet?.GetOperationalCapitalShips() ?? Array.Empty<CapitalShip>()
                )
                    .Where(ship => ship != currentShip && ship.CurrentHullStrength > 0)
                    .ToList();
                CapitalShip destination = availableShips.FirstOrDefault(ship =>
                    ship.CanAcceptChild(node)
                );
                Starfighter independentlyMobileOccupant = null;
                if (
                    destination == null
                    && unit is Starfighter starfighter
                    && starfighter.GetOperationalHyperdrive() <= 0
                )
                {
                    foreach (CapitalShip availableShip in availableShips)
                    {
                        independentlyMobileOccupant = availableShip
                            .GetEmbarkedUnits<Starfighter>()
                            .FirstOrDefault(fighter =>
                                fighter.GetOperationalHyperdrive() > 0
                                && _queries.CanEvacuateToNearestFriendlyPlanet(fighter)
                            );
                        if (independentlyMobileOccupant == null)
                            continue;

                        destination = availableShip;
                        break;
                    }
                }

                if (independentlyMobileOccupant != null)
                    EvacuateToNearestFriendlyPlanet(independentlyMobileOccupant);

                if (destination?.CanAcceptChild(node) == true)
                    _transit.MoveNode(node, destination, _pendingResults);
                else if (MovementRules.CanTravelBetweenPlanets(unit))
                    EvacuateToNearestFriendlyPlanet(unit);
            }
        }

        /// <summary>
        /// Rolls separately for injury from ship destruction and from capture without an escape route.
        /// </summary>
        /// <param name="officer">The officer aboard the lost ship.</param>
        /// <param name="origin">The system where the ship was lost.</param>
        /// <param name="results">The collection receiving injuries and deaths.</param>
        internal void ApplyRecoveryInjury(
            Officer officer,
            Planet origin,
            ICollection<GameResult> results
        )
        {
            if (Mission.ApplyEvasionInjury(officer, null, origin, _game, _movementRandom, results))
                _personnelCommands.MarkOfficerKilled(officer);
        }
    }
}
