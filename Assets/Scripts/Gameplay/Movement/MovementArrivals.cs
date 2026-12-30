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

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Advances movement and handles arriving units and fleet waypoints.
    /// </summary>
    internal sealed class MovementArrivals
    {
        private readonly GameRoot _game;
        private readonly MovementQueries _queries;
        private readonly MovementTransit _transit;
        private readonly MovementRecovery _recovery;
        private readonly PersonnelMovementEncounterResolver _personnelEncounters;
        private readonly FogOfWarCommands _fogOfWar;
        private readonly FogOfWarQueries _fogOfWarQueries;
        private readonly PlanetaryControlCommands _planetaryControlCommands;
        private readonly List<GameResult> _pendingResults;

        /// <summary>
        /// Creates the service for this campaign.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="queries">The movement eligibility and route queries.</param>
        /// <param name="transit">The operations that commit transit and relocation.</param>
        /// <param name="personnelEncounters">Resolves encounters at personnel checkpoints.</param>
        /// <param name="fogOfWar">Records newly revealed locations.</param>
        /// <param name="fogOfWarQueries">Reads existing location visibility.</param>
        /// <param name="planetaryControlCommands">Updates ownership for delivered facilities.</param>
        /// <param name="pendingResults">The movement results awaiting delivery.</param>
        /// <param name="recovery">Diverts arrivals when their destination was destroyed.</param>
        internal MovementArrivals(
            GameRoot game,
            MovementQueries queries,
            MovementTransit transit,
            PersonnelMovementEncounterResolver personnelEncounters,
            MovementRecovery recovery,
            FogOfWarCommands fogOfWar,
            FogOfWarQueries fogOfWarQueries,
            PlanetaryControlCommands planetaryControlCommands,
            List<GameResult> pendingResults
        )
        {
            _game = game;
            _queries = queries;
            _transit = transit;
            _recovery = recovery;
            _personnelEncounters = personnelEncounters;
            _fogOfWar = fogOfWar;
            _fogOfWarQueries = fogOfWarQueries;
            _planetaryControlCommands = planetaryControlCommands;
            _pendingResults = pendingResults;
        }

        /// <summary>
        /// Advances all active movement by one tick and resolves completed arrival groups.
        /// </summary>
        /// <param name="movables">The movable units present at the start of the movement phase.</param>
        /// <param name="results">The results generated this tick.</param>
        internal void UpdateMovements(IReadOnlyList<IMovable> movables, List<GameResult> results)
        {
            if (movables == null)
                throw new ArgumentNullException(nameof(movables));
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            List<IMovable> arrivals = movables.Where(AdvanceMovement).ToList();
            HashSet<Fleet> arrivingFleets = arrivals
                .OfType<CapitalShip>()
                .Select(ship => ship.GetParentOfType<Fleet>())
                .Distinct()
                .Where(fleet =>
                    fleet != null && fleet.Movement == null && !fleet.HasOperationalCapitalShips()
                )
                .ToHashSet();
            List<IMovable> waitingForTransport = null;
            arrivals.RemoveAll(movable =>
            {
                // A saved journey may have lost its destination before observers were connected.
                if (movable is Officer && movable.GetParent() is Planet { IsDestroyed: true } lost)
                {
                    _recovery.DivertInboundOfficers(lost, results);
                    if (movable.GetParent() == lost || movable.Movement?.IsComplete() != true)
                        return true;
                }

                if (
                    MovementTransit.GetReceivingTransportMovement(movable, movable.GetParent())
                    == null
                )
                    return false;
                (waitingForTransport ??= new()).Add(movable);
                return true;
            });
            ResolveArrivals(arrivals, results, arrivingFleets);

            if (waitingForTransport != null)
            {
                waitingForTransport.RemoveAll(movable =>
                    movable.Movement?.IsComplete() != true
                    || MovementTransit.GetReceivingTransportMovement(movable, movable.GetParent())
                        != null
                );
                ResolveArrivals(waitingForTransport, results, arrivingFleets);
            }
        }

        /// <summary>
        /// Resolves encounters and completes arrivals whose receiving transport has settled.
        /// </summary>
        /// <param name="arrivals">The settled arrivals.</param>
        /// <param name="results">The results generated by the movement phase.</param>
        /// <param name="arrivingFleets">Fleets whose first operational ship is arriving.</param>
        private void ResolveArrivals(
            IReadOnlyList<IMovable> arrivals,
            List<GameResult> results,
            HashSet<Fleet> arrivingFleets
        )
        {
            _personnelEncounters.ResolveArrivals(arrivals, results);
            foreach (IMovable movable in arrivals)
            {
                if (movable.Movement?.IsComplete() != true || movable.GetParent() == null)
                    continue;

                if (movable.GetParent() is OffMapLocation offMapLocation)
                {
                    MovementState movement = movable.Movement;
                    movable.Movement = null;
                    _transit.AddArrivalResults(
                        movable,
                        null,
                        movement.MovementGroupID,
                        results,
                        movement.SourceEventInstanceID,
                        offMapDestination: offMapLocation
                    );
                    continue;
                }

                Planet destinationPlanet = movable.GetParentOfType<Planet>();
                if (destinationPlanet == null)
                    throw new InvalidOperationException(
                        $"Unit {movable.GetDisplayName()} is in transit but has no parent planet."
                    );

                ContainerNode destination =
                    movable.GetParent() as ContainerNode
                    ?? throw new InvalidOperationException(
                        $"Unit {movable.GetDisplayName()} is in transit but has no container destination."
                    );
                Fleet arrivedFleet = movable as Fleet;
                if (movable is CapitalShip ship)
                {
                    Fleet destinationFleet = ship.GetParentOfType<Fleet>();
                    if (arrivingFleets.Contains(destinationFleet))
                        arrivedFleet = destinationFleet;
                }
                CheckArrival(movable, destination, destinationPlanet, results, arrivedFleet);
            }
        }

        /// <summary>
        /// Advances one active unit and reports whether it reached its destination.
        /// </summary>
        /// <param name="movable">The movable unit to advance.</param>
        /// <returns>True when the unit completed transit during this update.</returns>
        private bool AdvanceMovement(IMovable movable)
        {
            if (
                movable?.Movement == null
                || movable is IManufacturable m
                    && m.GetManufacturingStatus() == ManufacturingStatus.Building
            )
                return false;

            if (movable.Movement.IsComplete())
                return true;

            if (movable.GetParent() is OffMapLocation)
            {
                movable.Movement.Advance(1, movable.Movement.CurrentPosition);
                return movable.Movement.IsComplete();
            }

            Planet destinationPlanet = movable.GetParentOfType<Planet>();
            if (destinationPlanet == null)
                throw new InvalidOperationException(
                    $"Unit {movable.GetDisplayName()} is in transit but has no parent planet."
                );

            movable.Movement.Advance(1, destinationPlanet.GetPosition());

            GameLogger.Log(
                $"{movable.GetDisplayName()} in transit ({movable.Movement.TicksElapsed}/{movable.Movement.TransitTicks} ticks)"
            );

            return movable.Movement.IsComplete();
        }

        /// <summary>
        /// Handles unit arrival at its destination.
        /// </summary>
        /// <param name="movable">The moving unit.</param>
        /// <param name="destination">The destination container.</param>
        /// <param name="destinationPlanet">The destination planet.</param>
        /// <param name="results">The results generated this tick.</param>
        /// <param name="arrivedFleet">The fleet whose presence is established by the arrival.</param>
        private void CheckArrival(
            IMovable movable,
            ContainerNode destination,
            Planet destinationPlanet,
            List<GameResult> results,
            Fleet arrivedFleet
        )
        {
            bool? wasBlockaded = _transit.CaptureBlockadeState(movable, destinationPlanet);
            string movementGroupID = movable.Movement?.MovementGroupID;
            string sourceEventInstanceID = movable.Movement?.SourceEventInstanceID;
            bool completesManufacturingDelivery =
                movable is IManufacturable { ManufacturingStatus: ManufacturingStatus.Delivering };

            if (destination is Planet { IsDestroyed: true } && movable is IManufacturable)
            {
                HandleArrivalRejection(movable, destinationPlanet);
                return;
            }

            if (destination is Mission)
            {
                CompleteMissionParticipantArrival(movable);
                _transit.AddArrivalResults(
                    movable,
                    destinationPlanet,
                    movementGroupID,
                    results,
                    sourceEventInstanceID
                );
                return;
            }

            if (TryRejectBlockadedArrival(movable, destinationPlanet, results))
                return;

            if (HasArrivalOwnerConflict(movable, destination, destinationPlanet))
            {
                RejectArrivalAtChangedOwner(movable, destinationPlanet, results);
                return;
            }

            if (TryRejectOverCapacityFacilityArrival(movable, destinationPlanet, results))
                return;

            try
            {
                CompleteArrival(movable, destination, destinationPlanet, results);
                TransferArrivingBuildingOwnership(
                    movable,
                    destinationPlanet,
                    results,
                    sourceEventInstanceID
                );
                if (completesManufacturingDelivery)
                    _transit.CompleteManufacturingDelivery(movable);
                CaptureArrivalSnapshot(movable, destinationPlanet);
                _transit.AddArrivalResults(
                    movable,
                    destinationPlanet,
                    movementGroupID,
                    results,
                    sourceEventInstanceID,
                    completesManufacturingDelivery,
                    arrivedFleet
                );
                _transit.AddBlockadeChangedResult(
                    destinationPlanet,
                    wasBlockaded,
                    results,
                    sourceEventInstanceID
                );
            }
            catch (SceneAccessException ex)
            {
                GameLogger.Warning(
                    $"Arrival rejected for {movable.GetDisplayName()} at {destination.GetDisplayName()}: {ex.Message}. "
                        + "Attempting fallback to nearest friendly planet."
                );
                HandleArrivalRejection(movable, destinationPlanet);
            }
        }

        /// <summary>
        /// Completes arrival into a mission node.
        /// </summary>
        /// <param name="movable">The arriving unit.</param>
        private void CompleteMissionParticipantArrival(IMovable movable)
        {
            movable.Movement = null;
        }

        /// <summary>
        /// Returns true when a destination's ownership now rejects the arriving unit.
        /// </summary>
        /// <param name="movable">The arriving unit.</param>
        /// <param name="destination">The destination container.</param>
        /// <param name="destinationPlanet">The destination planet.</param>
        /// <returns>True if the unit cannot complete arrival.</returns>
        private bool HasArrivalOwnerConflict(
            IMovable movable,
            ContainerNode destination,
            Planet destinationPlanet
        )
        {
            string destinationOwner = destinationPlanet.GetOwnerInstanceID();
            string movableOwner = MovementRules.GetMovementControlOwner(movable);
            bool ownershipChanged = destinationOwner != movableOwner;
            if (movable is Starfighter starfighter)
            {
                return MovementRules.HasStarfighterOwnerConflict(
                    starfighter,
                    destination,
                    destinationPlanet
                );
            }
            if (
                ownershipChanged
                && movable is Building building
                && CanBuildingAdoptDestinationOwner(building, destinationOwner)
            )
                return false;

            return ownershipChanged
                && (movable is Building || !string.IsNullOrEmpty(destinationOwner))
                && !MovementRules.CanEnterHostileOrbit(movable, destination);
        }

        /// <summary>
        /// Records the movement's source event before removing a unit lost on arrival.
        /// </summary>
        /// <param name="movable">The arriving unit.</param>
        /// <param name="destinationPlanet">The planet where the unit was lost.</param>
        /// <param name="cause">The blockading fleet or hostile controller, if any.</param>
        /// <returns>The destruction result for the arrival.</returns>
        private GameObjectDestroyedOnArrivalResult DestroyOnArrival(
            IMovable movable,
            Planet destinationPlanet,
            IGameEntity cause = null
        )
        {
            GameObjectDestroyedOnArrivalResult destroyed = new()
            {
                DestroyedObject = movable,
                DestroyedBy = cause,
                Context = destinationPlanet,
                SourceEventInstanceID = movable.Movement?.SourceEventInstanceID,
                Tick = _game.CurrentTick,
            };
            _game.DeleteNode(movable);
            return destroyed;
        }

        /// <summary>
        /// Destroys a delivered facility when its reserved destination no longer has capacity.
        /// </summary>
        /// <param name="movable">The unit completing arrival.</param>
        /// <param name="destinationPlanet">The planet receiving the unit.</param>
        /// <param name="results">The collection receiving the facility-loss result.</param>
        /// <returns>True when the facility was destroyed; otherwise false.</returns>
        private bool TryRejectOverCapacityFacilityArrival(
            IMovable movable,
            Planet destinationPlanet,
            ICollection<GameResult> results
        )
        {
            if (
                movable
                    is not Building { ManufacturingStatus: ManufacturingStatus.Delivering } building
                || destinationPlanet.GetEnergyUsed() <= destinationPlanet.GetEnergyCapacity()
            )
            {
                return false;
            }

            GameObjectDestroyedOnArrivalResult destroyed = DestroyOnArrival(
                building,
                destinationPlanet
            );
            GameLogger.Log(
                $"{building.GetDisplayName()} destroyed on arrival at full {destinationPlanet.GetDisplayName()}."
            );
            results.Add(destroyed);
            return true;
        }

        /// <summary>
        /// Returns whether an arriving building is available to the destination's current owner.
        /// </summary>
        /// <param name="building">The arriving building.</param>
        /// <param name="destinationOwnerInstanceId">The destination owner's identifier, or null for neutral control.</param>
        /// <returns>True when the building can adopt the destination's ownership.</returns>
        private bool CanBuildingAdoptDestinationOwner(
            Building building,
            string destinationOwnerInstanceId
        )
        {
            if (!string.IsNullOrEmpty(destinationOwnerInstanceId))
                return IManufacturable.CanBeManufacturedBy(building, destinationOwnerInstanceId);

            IReadOnlyList<Faction> factions = _game.GetFactions();
            return factions.Count > 0
                && factions.All(faction =>
                    IManufacturable.CanBeManufacturedBy(building, faction.InstanceID)
                );
        }

        /// <summary>
        /// Transfers an accepted building to the destination's current owner.
        /// </summary>
        /// <param name="movable">The unit completing arrival.</param>
        /// <param name="destinationPlanet">The planet receiving the unit.</param>
        /// <param name="results">The collection receiving the ownership transition.</param>
        /// <param name="sourceEventInstanceID">The event that sent the building, if any.</param>
        private void TransferArrivingBuildingOwnership(
            IMovable movable,
            Planet destinationPlanet,
            ICollection<GameResult> results,
            string sourceEventInstanceID
        )
        {
            if (
                movable is not Building building
                || building.OwnerInstanceID == destinationPlanet.OwnerInstanceID
                || (
                    string.IsNullOrEmpty(destinationPlanet.OwnerInstanceID)
                    && _planetaryControlCommands.ShouldRetainOwnershipOnNeutralPlanet(building)
                )
            )
                return;

            Faction newOwner = string.IsNullOrEmpty(destinationPlanet.OwnerInstanceID)
                ? null
                : _game.GetFactionByOwnerInstanceID(destinationPlanet.OwnerInstanceID);
            UnitOwnershipChangedResult result = _planetaryControlCommands.ChangeUnitOwnership(
                building,
                newOwner
            );
            if (result != null)
            {
                result.SourceEventInstanceID = sourceEventInstanceID;
                results.Add(result);
            }
        }

        /// <summary>
        /// Destroys an arriving building or regiment when an opposing fleet still blockades its destination.
        /// </summary>
        /// <param name="movable">The reinforcement completing transit.</param>
        /// <param name="destinationPlanet">The planet receiving the reinforcement.</param>
        /// <param name="results">The collection receiving the destruction result.</param>
        /// <returns>True when the reinforcement was destroyed; otherwise false.</returns>
        private bool TryRejectBlockadedArrival(
            IMovable movable,
            Planet destinationPlanet,
            ICollection<GameResult> results
        )
        {
            if (movable is not Building && movable is not Regiment)
                return false;

            string movableOwner = MovementRules.GetMovementControlOwner(movable);
            if (!BlockadeQueries.IsBlockadedFor(_game, destinationPlanet, movableOwner))
                return false;
            Fleet blockadingFleet = destinationPlanet
                .GetChildren<Fleet>()
                .FirstOrDefault(fleet =>
                    fleet.Movement == null
                    && fleet.GetOwnerInstanceID() != movableOwner
                    && fleet.HasOperationalCapitalShips()
                );
            if (blockadingFleet == null)
                return false;

            GameObjectDestroyedOnArrivalResult destroyed = DestroyOnArrival(
                movable,
                destinationPlanet,
                blockadingFleet
            );
            GameLogger.Log(
                $"{movable.GetDisplayName()} destroyed on arrival at blockaded {destinationPlanet.GetDisplayName()}."
            );
            results.Add(destroyed);
            return true;
        }

        /// <summary>
        /// Handles arrival rejection after a destination changes owner.
        /// </summary>
        /// <param name="movable">The arriving unit.</param>
        /// <param name="destinationPlanet">The rejecting planet.</param>
        /// <param name="results">The results generated this tick.</param>
        private void RejectArrivalAtChangedOwner(
            IMovable movable,
            Planet destinationPlanet,
            List<GameResult> results
        )
        {
            if (movable is not Building building)
            {
                HandleArrivalRejection(movable, destinationPlanet);
                return;
            }

            Faction controller = string.IsNullOrEmpty(destinationPlanet.OwnerInstanceID)
                ? null
                : _game.GetFactionByOwnerInstanceID(destinationPlanet.OwnerInstanceID);
            GameObjectDestroyedOnArrivalResult destroyed = DestroyOnArrival(
                building,
                destinationPlanet,
                controller
            );
            GameLogger.Log(
                $"Building {movable.GetDisplayName()} destroyed: destination changed sides during transit."
            );
            results.Add(destroyed);
        }

        /// <summary>
        /// Applies the scene-graph and visibility effects of a successful arrival.
        /// </summary>
        /// <param name="movable">The arriving unit.</param>
        /// <param name="destination">The destination container.</param>
        /// <param name="destinationPlanet">The destination planet.</param>
        /// <param name="results">The collection receiving deployment results.</param>
        private void CompleteArrival(
            IMovable movable,
            ContainerNode destination,
            Planet destinationPlanet,
            ICollection<GameResult> results
        )
        {
            _transit.MoveNode(movable, destination, results);
            movable.Movement = null;
            // A diverted regiment may have had no friendly base left when it was rerouted.
            _transit.ClaimUncolonizedDestinationFromRegiment(movable, destination, results);
            GameLogger.Log($"{movable.GetDisplayName()} arrived at {destination.GetDisplayName()}");

            if (
                movable is Building
                && destination is Planet arrivalPlanet
                && !arrivalPlanet.IsColonized
            )
            {
                arrivalPlanet.IsColonized = true;
                arrivalPlanet.PopularSupport.Clear();
                if (!string.IsNullOrEmpty(arrivalPlanet.OwnerInstanceID))
                    arrivalPlanet.SetFullPopularSupport(arrivalPlanet.OwnerInstanceID);
            }

            string arrivingOwner = MovementRules.GetMovementControlOwner(movable);
            if (!string.IsNullOrEmpty(arrivingOwner))
                destinationPlanet.AddVisitor(arrivingOwner);

            _transit.AddPlanetGarrisonChangedResults(results, movable, destinationPlanet);

            if (movable is Fleet fleet)
            {
                if (ConsumeReachedFleetWaypoint(fleet, destinationPlanet))
                {
                    results.Add(
                        new FleetWaypointsCompletedResult
                        {
                            Fleet = fleet,
                            Destination = destinationPlanet,
                            Tick = _game.CurrentTick,
                        }
                    );
                }
            }
        }

        /// <summary>
        /// Removes the active waypoint after its fleet successfully reaches that planet.
        /// </summary>
        /// <param name="fleet">The arriving fleet.</param>
        /// <param name="destinationPlanet">The planet that accepted the arrival.</param>
        /// <returns>True when the consumed waypoint completed the assigned route.</returns>
        private static bool ConsumeReachedFleetWaypoint(Fleet fleet, Planet destinationPlanet)
        {
            if (
                fleet?.HasWaypoints() != true
                || destinationPlanet == null
                || !string.Equals(
                    fleet.Waypoints[0],
                    destinationPlanet.InstanceID,
                    StringComparison.Ordinal
                )
            )
                return false;

            fleet.Waypoints.RemoveAt(0);
            return !fleet.HasWaypoints();
        }

        /// <summary>
        /// Advances one stationary fleet to its next valid waypoint.
        /// </summary>
        /// <param name="fleet">The fleet whose route should continue.</param>
        /// <param name="results">The result collection receiving route advancement results.</param>
        internal void AdvanceFleetWaypointRoute(Fleet fleet, List<GameResult> results)
        {
            int waypointCount = fleet.Waypoints.Count;
            for (int index = 0; index < waypointCount; index++)
            {
                string waypointId = fleet.Waypoints[0];
                Planet destination = _game.GetSceneNodeByInstanceID<Planet>(waypointId);
                if (destination?.IsDestroyed != false)
                {
                    fleet.Waypoints.RemoveAt(0);
                    continue;
                }

                if (ReferenceEquals(fleet.GetParentOfType<Planet>(), destination))
                {
                    fleet.Waypoints.RemoveAt(0);
                    if (!fleet.HasWaypoints())
                    {
                        results.Add(
                            new FleetWaypointsCompletedResult
                            {
                                Fleet = fleet,
                                Destination = destination,
                                Tick = _game.CurrentTick,
                            }
                        );
                        return;
                    }

                    continue;
                }

                bool accepted = _transit.TryExecuteMoveGroup(
                    new List<IMovable> { fleet },
                    destination,
                    results,
                    out string rejectionReason
                );
                if (!accepted)
                {
                    fleet.Waypoints.Clear();
                    if (rejectionReason != null)
                        GameLogger.Warning($"RequestMove rejected: {rejectionReason}");
                }
                return;
            }
        }

        /// <summary>
        /// Returns whether a fleet has capital ships still reaching or completing at its current
        /// waypoint before the fleet may continue.
        /// </summary>
        /// <param name="fleet">The fleet that owns the committed route.</param>
        /// <returns>True when at least one capital ship is still moving or under construction.</returns>
        internal static bool HasPendingCapitalShipsAtCurrentWaypoint(Fleet fleet)
        {
            if (fleet?.HasWaypoints() != true)
                return false;

            Planet currentPlanet = fleet.GetParentOfType<Planet>();
            if (
                currentPlanet == null
                || !string.Equals(
                    fleet.Waypoints[0],
                    currentPlanet.InstanceID,
                    StringComparison.Ordinal
                )
            )
                return false;

            return fleet
                .GetChildren<CapitalShip>()
                .Any(ship =>
                    ship.ManufacturingStatus == ManufacturingStatus.Building
                    || ship.Movement != null
                );
        }

        /// <summary>
        /// Captures fog-of-war state when a fleet or one of its capital ships arrives visibly.
        /// </summary>
        /// <param name="movable">The arriving fleet or capital ship.</param>
        /// <param name="destinationPlanet">The destination planet.</param>
        private void CaptureArrivalSnapshot(IMovable movable, Planet destinationPlanet)
        {
            Fleet fleet = movable as Fleet ?? (movable as CapitalShip)?.GetParentOfType<Fleet>();
            if (fleet == null)
                return;

            Faction faction = _game
                .GetFactions()
                .FirstOrDefault(f => f.InstanceID == fleet.OwnerInstanceID);
            if (faction == null || !_fogOfWarQueries.IsPlanetVisible(destinationPlanet, faction))
                return;

            PlanetSector sector = destinationPlanet.GetParentOfType<PlanetSector>();
            if (sector != null)
                _fogOfWar.TryRecordPlanetSnapshot(faction, destinationPlanet);
        }

        /// <summary>
        /// Redirects a unit when its destination is unavailable.
        /// </summary>
        /// <param name="movable">The unit whose arrival was rejected.</param>
        /// <param name="rejectedDestination">The planet that refused the unit.</param>
        private void HandleArrivalRejection(IMovable movable, Planet rejectedDestination)
        {
            string ownerID = MovementRules.GetMovementControlOwner(movable);
            if (string.IsNullOrEmpty(ownerID))
            {
                movable.Movement = null;
                GameLogger.Warning(
                    $"{movable.GetDisplayName()} has no owner, cannot find fallback."
                );
                return;
            }

            ContainerNode fallback = _queries
                .FindSafeRelocationDestinations(movable, rejectedDestination)
                .FirstOrDefault();

            if (fallback != null)
            {
                movable.Movement = null;
                _transit.ExecuteMove(movable, fallback, _pendingResults, out _);
                GameLogger.Log(
                    $"{movable.GetDisplayName()} redirected to fallback: {fallback.GetDisplayName()}"
                );
            }
            else
            {
                movable.Movement = null;
                GameLogger.Warning(
                    $"{movable.GetDisplayName()} has no valid fallback. Staying at {movable.GetParent()?.GetDisplayName() ?? "current location"}."
                );
            }
        }
    }
}
