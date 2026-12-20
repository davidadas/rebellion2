using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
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
    /// Executes movement orders, custody transfers, arrivals, and evacuation while owning queued movement results.
    /// </summary>
    public partial class MovementCommands
    {
        private const int _offMapTransitTicks = 1;

        private readonly GameRoot _game;
        private readonly FogOfWarCommands _fogOfWar;
        private readonly FogOfWarQueries _fogOfWarQueries;
        private readonly EvacuationLossResolver _evacuationLosses;
        private readonly FleetCommands _fleetSystem;
        private readonly PersonnelCommands _personnelCommands;
        private readonly MovementQueries _queries;
        private readonly IRandomNumberProvider _movementRandom;
        private readonly BlockadeTransitionResolver _blockadeTransitionResolver;
        private readonly PersonnelMovementEncounterResolver _personnelEncounters;
        private readonly PlanetaryControlCommands _planetaryControlCommands;
        private readonly List<GameResult> _pendingResults = new List<GameResult>();

        /// <summary>
        /// Gets whether completed operations still have gameplay reactions awaiting delivery.
        /// </summary>
        internal bool HasPendingResults => _pendingResults.Count > 0;

        /// <summary>
        /// Raised after an immediate movement command produces results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Initializes a new instance of the MovementCommands class.
        /// </summary>
        /// <param name="game">The game instance.</param>
        /// <param name="fogOfWar">The commands for capturing snapshots on arrival.</param>
        /// <param name="fleetSystem">Owns fleet formation and empty-fleet cleanup.</param>
        /// <param name="fogOfWarQueries">The visibility rules for arrival observations.</param>
        /// <param name="queries">The shared movement eligibility and destination rules.</param>
        /// <param name="random">The random source used for movement consequences.</param>
        /// <param name="personnelCommands">The personnel lifecycle operations.</param>
        /// <param name="blockadeTransitionResolver">Resolves blockade changes around movement mutations.</param>
        /// <param name="jediCommands">The Force progression operations.</param>
        /// <param name="planetaryControlCommands">Changes ownership for facilities accepted by a new destination owner.</param>
        public MovementCommands(
            GameRoot game,
            FogOfWarCommands fogOfWar,
            FleetCommands fleetSystem,
            FogOfWarQueries fogOfWarQueries,
            MovementQueries queries,
            IRandomNumberProvider random = null,
            PersonnelCommands personnelCommands = null,
            BlockadeTransitionResolver blockadeTransitionResolver = null,
            JediCommands jediCommands = null,
            PlanetaryControlCommands planetaryControlCommands = null
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _fogOfWar = fogOfWar ?? throw new ArgumentNullException(nameof(fogOfWar));
            _fleetSystem = fleetSystem ?? throw new ArgumentNullException(nameof(fleetSystem));
            _fogOfWarQueries =
                fogOfWarQueries ?? throw new ArgumentNullException(nameof(fogOfWarQueries));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
            _movementRandom = random ?? game.Random;
            _evacuationLosses = new EvacuationLossResolver(game, _movementRandom);
            _personnelCommands =
                personnelCommands ?? new PersonnelCommands(game, new PersonnelQueries(game));
            _blockadeTransitionResolver =
                blockadeTransitionResolver ?? new BlockadeTransitionResolver(game);
            _personnelEncounters = new PersonnelMovementEncounterResolver(
                game,
                _queries,
                _movementRandom,
                _personnelCommands,
                jediCommands ?? new JediCommands(game, _movementRandom)
            );
            _planetaryControlCommands =
                planetaryControlCommands
                ?? new PlanetaryControlCommands(
                    game,
                    new PlanetaryControlQueries(game),
                    fogOfWarQueries
                );
        }

        /// <summary>
        /// Moves surviving squadrons to their recovery destinations after battle losses are applied.
        /// </summary>
        /// <param name="battlePlanet">The landing site for squadrons without a carrier.</param>
        /// <param name="recoveries">The landing decisions from the battle result.</param>
        /// <returns>The completed squadron placements.</returns>
        internal List<GameResult> RecoverStarfighters(
            Planet battlePlanet,
            IReadOnlyList<FighterRecoveryResult> recoveries
        ) => RecoverStarfighters(StarfighterRecoveryPlanner.Plan(battlePlanet, recoveries));

        /// <summary>
        /// Applies the preflighted battle landings after losses have released their berths.
        /// </summary>
        /// <param name="moves">The validated parent changes.</param>
        /// <returns>The placements after every squadron has reached its host.</returns>
        internal List<GameResult> RecoverStarfighters(
            IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> moves
        )
        {
            List<GameResult> placements = new(moves.Count);
            foreach (var (node, _) in moves)
                placements.Add(
                    new UnitPlacedResult
                    {
                        Unit = (IMovable)node,
                        PreviousPlanet = node.GetParentOfType<Planet>(),
                        Tick = _game.CurrentTick,
                    }
                );
            _game.ApplyNodeMoves(moves);
            return placements;
        }

        /// <summary>
        /// Places surviving fighters in reserved bays after releasing their previous berths.
        /// </summary>
        /// <param name="assignments">The reserved fighter-to-carrier assignments.</param>
        internal void ApplyStarfighterCarrierAssignments(
            IReadOnlyDictionary<Starfighter, CapitalShip> assignments
        )
        {
            if (assignments == null)
                return;

            List<KeyValuePair<Starfighter, CapitalShip>> transfers = assignments
                .Where(assignment =>
                    !ReferenceEquals(
                        assignment.Key.GetParentOfType<CapitalShip>(),
                        assignment.Value
                    )
                )
                .ToList();
            foreach (KeyValuePair<Starfighter, CapitalShip> assignment in transfers)
                _game.DetachNode(assignment.Key);
            foreach (KeyValuePair<Starfighter, CapitalShip> assignment in transfers)
                _game.AttachNode(assignment.Key, assignment.Value);
        }

        /// <summary>
        /// Sends a group of officers on a one-day leg to or from an off-map location.
        /// </summary>
        /// <param name="units">The officers traveling together.</param>
        /// <param name="destinations">Candidate containers in preference order.</param>
        /// <param name="sourceEventInstanceID">The event ordering the trip.</param>
        /// <param name="results">The movement results produced by the order.</param>
        /// <returns>True when the entire group has a valid route.</returns>
        internal bool TryRequestOffMapMove(
            IReadOnlyList<IMovable> units,
            IReadOnlyList<ContainerNode> destinations,
            string sourceEventInstanceID,
            ICollection<GameResult> results
        )
        {
            if (
                units.Count == 0
                || units.Any(unit =>
                    unit is not Officer { IsKilled: false, IsCaptured: false } officer
                    || !officer.IsActive()
                    || unit.GetTransitMovement() != null
                )
            )
                return false;

            ContainerNode origin =
                (ContainerNode)(units[0].GetParent() as OffMapLocation)
                ?? units[0].GetParentOfType<Planet>();
            if (
                origin == null
                || units.Any(unit =>
                    !ReferenceEquals(origin, unit.GetParent())
                    && !ReferenceEquals(origin, unit.GetParentOfType<Planet>())
                )
            )
                return false;

            foreach (ContainerNode candidate in destinations)
            {
                ContainerNode destination = _queries.ResolveRegisteredContainer(candidate);
                if (destination == null || origin == destination)
                    continue;

                if (destination is not OffMapLocation)
                {
                    if (origin is not OffMapLocation)
                        continue;
                    destination = _queries.ResolvePersonnelGroupDestination(units, destination);
                    if (destination == null)
                        continue;
                }

                StartOffMapMove(units, origin, destination, sourceEventInstanceID, results);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Releases or transfers the captives at the escort's off-map location and starts their return trip together.
        /// </summary>
        /// <param name="escort">The officer accompanying the captives.</param>
        /// <param name="destinations">Candidate receiving containers in preference order.</param>
        /// <param name="release">Whether to release the captives or transfer them to the escort's faction.</param>
        /// <param name="sourceEventInstanceID">The event ordering the handoff.</param>
        /// <param name="results">The collection receiving custody and departure results.</param>
        /// <returns>True when the destination accepts the escort and every eligible captive.</returns>
        internal bool TryEscortOffMapCaptives(
            Officer escort,
            IReadOnlyList<ContainerNode> destinations,
            bool release,
            string sourceEventInstanceID,
            ICollection<GameResult> results
        )
        {
            if (
                escort?.GetParent() is not OffMapLocation location
                || escort.IsKilled
                || escort.IsCaptured
                || !escort.IsActive()
                || escort.Movement != null
            )
                return false;

            string factionID = escort.GetOwnerInstanceID();
            List<Officer> captives = location
                .GetChildren<Officer>()
                .Where(officer =>
                    officer.IsCaptured && !officer.IsKilled && officer.Movement == null
                )
                .ToList();
            if (
                release
                && (
                    captives.Count == 0
                    || captives.Any(officer => officer.GetOwnerInstanceID() != factionID)
                )
            )
                return false;

            Officer[] escortParty = { escort };
            ContainerNode destination = destinations
                .Where(candidate => candidate != null)
                .Select(candidate =>
                    _queries.ResolvePersonnelGroupDestination(escortParty, candidate)
                )
                .FirstOrDefault(candidate =>
                    candidate != null
                    && (release || captives.All(officer => candidate.CanAcceptChild(officer)))
                );
            if (destination == null)
                return false;

            Faction captor = release ? null : _game.GetFactionByOwnerInstanceID(factionID);
            Planet arrival = destination as Planet ?? destination.GetParentOfType<Planet>();
            foreach (Officer captive in captives)
            {
                if (release)
                {
                    results.Add(
                        CaptiveStateTransition.Release(captive, location, _game.CurrentTick, null)
                    );
                }
                else
                {
                    results.Add(
                        CaptiveStateTransition.Capture(
                            captive,
                            captor,
                            escort,
                            arrival,
                            _game,
                            _movementRandom,
                            _game.CurrentTick
                        )
                    );
                }
            }

            List<IMovable> party = new() { escort };
            party.AddRange(captives);
            StartOffMapMove(party, location, destination, sourceEventInstanceID, results);
            return true;
        }

        /// <summary>
        /// Starts transit after validating the complete party and its destination.
        /// </summary>
        /// <param name="units">The validated officers.</param>
        /// <param name="origin">The departure planet or off-map location.</param>
        /// <param name="destination">The container receiving the officers.</param>
        /// <param name="sourceEventInstanceID">The event ordering the trip.</param>
        /// <param name="results">The collection receiving departure results.</param>
        private void StartOffMapMove(
            IReadOnlyList<IMovable> units,
            ContainerNode origin,
            ContainerNode destination,
            string sourceEventInstanceID,
            ICollection<GameResult> results
        )
        {
            Planet departure = origin as Planet;
            Planet arrival = destination as Planet ?? destination.GetParentOfType<Planet>();
            Point position = departure?.GetPosition() ?? arrival?.GetPosition() ?? Point.Empty;
            string groupID = _game.GenerateRuntimeIdentifier();
            foreach (IMovable unit in units)
            {
                ISceneNode previousLocation = unit.GetParent();
                if (previousLocation is Mission)
                    previousLocation = departure;
                MoveNode(unit, destination, results);
                unit.LastParentInstanceID = previousLocation.InstanceID;
                unit.LastParentNode = previousLocation;
                unit.Movement = new MovementState(
                    new MovementLeg(_offMapTransitTicks, position, arrival?.InstanceID),
                    previousLocation.InstanceID,
                    groupID,
                    sourceEventInstanceID
                );
                results.Add(
                    new GameObjectEnrouteResult
                    {
                        GameObject = unit,
                        PreviousPlanet = departure,
                        Tick = _game.CurrentTick,
                    }
                );
                results.Add(
                    new GameObjectEnrouteActiveResult
                    {
                        GameObject = unit,
                        IsActive = true,
                        Tick = _game.CurrentTick,
                    }
                );
            }
        }

        /// <summary>
        /// Returns and clears results queued by immediate movement operations.
        /// </summary>
        /// <returns>The pending movement results.</returns>
        internal List<GameResult> TakePendingResults()
        {
            List<GameResult> results = new List<GameResult>(_pendingResults);
            _pendingResults.Clear();
            return results;
        }

        /// <summary>
        /// Attempts to move a complete unit group to the first destination that accepts it.
        /// </summary>
        /// <param name="units">The units that must move together.</param>
        /// <param name="destinations">Candidate destinations in preference order.</param>
        /// <param name="sourceEventInstanceID">The event requesting movement, when applicable.</param>
        /// <param name="reactions">The result collection receiving accepted movement outcomes.</param>
        /// <param name="scriptedDeparture">The officers' shared departure planet, when supplied by a script.</param>
        /// <returns>True when a destination accepted and received the movement request.</returns>
        internal bool TryRequestMove(
            IReadOnlyList<IMovable> units,
            IReadOnlyList<ContainerNode> destinations,
            string sourceEventInstanceID,
            List<GameResult> reactions,
            Planet scriptedDeparture = null
        )
        {
            if (units == null || units.Count == 0 || destinations == null)
                return false;

            string rejectionReason = null;
            foreach (
                ContainerNode destination in destinations.Where(candidate => candidate != null)
            )
            {
                if (
                    TryExecuteMoveGroupClearingWaypoints(
                        units.ToList(),
                        destination,
                        reactions,
                        out rejectionReason,
                        sourceEventInstanceID,
                        scriptedDeparture
                    )
                )
                    return true;
            }

            if (rejectionReason != null)
                GameLogger.Warning($"RequestMove rejected: {rejectionReason}");
            return false;
        }

        /// <summary>
        /// Finds the first receiving location that can accept the entire movement group.
        /// </summary>
        /// <param name="units">The units moving together.</param>
        /// <param name="destinations">The authored destination candidates.</param>
        /// <param name="scriptedDeparture">The departure planet supplied by the event, if any.</param>
        /// <returns>The first accepted destination, or null when none accepts the group.</returns>
        internal ContainerNode FindAcceptedGroupDestination(
            List<IMovable> units,
            IEnumerable<ContainerNode> destinations,
            Planet scriptedDeparture = null
        ) =>
            destinations.FirstOrDefault(destination =>
                _queries.TryResolveMoveGroupDestinations(
                    units,
                    destination,
                    out _,
                    out _,
                    scriptedDeparture
                )
            );

        /// <summary>
        /// Places a complete unit group at the first accepting destination without transit.
        /// </summary>
        /// <param name="units">The units that must be placed together.</param>
        /// <param name="destinations">Candidate destinations in preference order.</param>
        /// <param name="results">The batch receiving the completed placements, if provided.</param>
        /// <returns>True when a destination accepts the complete group.</returns>
        internal bool TryPlaceUnits(
            List<IMovable> units,
            IReadOnlyList<ContainerNode> destinations,
            ICollection<GameResult> results = null
        )
        {
            if (units == null || destinations == null)
                return false;

            string rejectionReason = null;
            foreach (ContainerNode candidate in destinations)
            {
                if (
                    TryPlaceGroup(units, candidate, results ?? _pendingResults, out rejectionReason)
                )
                    return true;
            }

            if (rejectionReason != null)
                GameLogger.Warning($"Placement rejected: {rejectionReason}");
            return false;
        }

        /// <summary>
        /// Moves a unit to a destination. Immediately reparents the unit in the scene graph
        /// and marks it in visual transit. The unit is logically at the destination from this
        /// point; its position interpolates over subsequent ticks.
        /// </summary>
        /// <param name="unit">The unit to move.</param>
        /// <param name="destination">The target container to move toward.</param>
        internal void RequestMove(IMovable unit, ContainerNode destination)
        {
            TryRequestMove(unit, destination);
        }

        /// <summary>
        /// Attempts to move one unit through normal movement validation.
        /// </summary>
        /// <param name="unit">The unit to move.</param>
        /// <param name="destination">The requested destination.</param>
        /// <returns>True when the movement request was accepted.</returns>
        internal bool TryRequestMove(IMovable unit, ContainerNode destination)
        {
            bool accepted = TryRequestMove(unit, destination, out string rejectionReason);
            if (!accepted && rejectionReason != null)
                GameLogger.Warning($"RequestMove rejected: {rejectionReason}");
            return accepted;
        }

        /// <summary>
        /// Moves one unit to the first accepting destination and reports only the final rejection.
        /// </summary>
        /// <param name="unit">The unit receiving the move order.</param>
        /// <param name="destinations">Candidate destinations in preference order.</param>
        /// <returns>True when a destination accepts the movement request.</returns>
        internal bool TryRequestMove(IMovable unit, IEnumerable<ContainerNode> destinations)
        {
            if (unit == null)
                throw new ArgumentNullException(nameof(unit));
            if (destinations == null)
                throw new ArgumentNullException(nameof(destinations));

            string rejectionReason = null;
            foreach (ContainerNode destination in destinations)
            {
                if (TryRequestMove(unit, destination, out rejectionReason))
                    return true;
            }
            if (rejectionReason != null)
                GameLogger.Warning($"RequestMove rejected: {rejectionReason}");
            return false;
        }

        /// <summary>
        /// Attempts to move one unit while returning blockade transitions to the enclosing command
        /// and leaving all other movement results queued for normal movement processing.
        /// </summary>
        /// <param name="unit">The unit to move.</param>
        /// <param name="destination">The requested destination.</param>
        /// <param name="blockadeResults">The enclosing result collection receiving blockade transitions.</param>
        /// <returns>True when the movement request was accepted.</returns>
        internal bool TryRequestMoveWithImmediateBlockadeResults(
            IMovable unit,
            ContainerNode destination,
            ICollection<GameResult> blockadeResults
        )
        {
            if (blockadeResults == null)
                throw new ArgumentNullException(nameof(blockadeResults));

            int firstPendingResult = _pendingResults.Count;
            bool moved = TryRequestMove(unit, destination);
            if (!moved)
                return false;

            for (int index = firstPendingResult; index < _pendingResults.Count; index++)
            {
                if (_pendingResults[index] is BlockadeChangedResult transition)
                    blockadeResults.Add(transition);
            }

            for (int index = _pendingResults.Count - 1; index >= firstPendingResult; index--)
            {
                if (_pendingResults[index] is BlockadeChangedResult)
                    _pendingResults.RemoveAt(index);
            }

            return true;
        }

        /// <summary>
        /// Requests move.
        /// </summary>
        /// <param name="unit">The unit to move.</param>
        /// <param name="destination">The movement destination.</param>
        /// <param name="rejectionReason">The validation failure, or null when the request is accepted.</param>
        /// <returns>True when the operation succeeds; otherwise false.</returns>
        private bool TryRequestMove(
            IMovable unit,
            ContainerNode destination,
            out string rejectionReason
        )
        {
            if (unit == null)
                throw new ArgumentNullException(nameof(unit));
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));

            destination = _queries.ResolveLiveContainer(destination);

            if (!_queries.CanReceiveMoveOrder(unit, out rejectionReason))
                return false;

            if (MovementQueries.IsManufacturingDestinationChange(unit))
            {
                return TryRetargetManufacturingDestination(unit, destination, out rejectionReason);
            }

            if (unit is Officer { IsCaptured: true })
            {
                Planet originPlanet = unit.GetParentOfType<Planet>();
                Planet destinationPlanet =
                    destination as Planet ?? destination.GetParentOfType<Planet>();
                if (originPlanet != destinationPlanet)
                {
                    rejectionReason =
                        $"{unit.GetDisplayName()} is captured and cannot be ordered to move.";
                    return false;
                }
            }

            Planet requestedPlanet = MovementQueries.RequireDestinationPlanet(destination);
            if (!MovementQueries.CanStartTravel(unit, requestedPlanet))
            {
                rejectionReason =
                    $"{unit.GetDisplayName()} requires working hyperdrives to travel between planets.";
                return false;
            }

            if (MovementQueries.IsBlockedFromDestinationByBlockade(unit, requestedPlanet, _game))
            {
                rejectionReason =
                    $"{unit.GetDisplayName()} cannot enter the enemy blockade at {requestedPlanet.GetDisplayName()}.";
                return false;
            }

            bool moved = ExecuteMove(unit, destination, _pendingResults, out rejectionReason);
            if (moved && unit is Fleet fleet)
                fleet.Waypoints.Clear();
            return moved;
        }

        /// <summary>
        /// Sets up visual transit for a manufactured unit that is already parented to its
        /// destination in the scene graph.
        /// </summary>
        /// <param name="unit">The unit to set in transit.</param>
        /// <param name="destination">The pre-assigned destination container.</param>
        /// <param name="origin">The production planet the unit departs from visually.</param>
        internal void RequestMove(IMovable unit, ContainerNode destination, Planet origin)
        {
            if (unit == null)
                throw new ArgumentNullException(nameof(unit));
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));
            if (origin == null)
                throw new ArgumentNullException(nameof(origin));

            destination = _queries.ResolveLiveContainer(destination);

            Planet destinationPlanet = MovementQueries.RequireDestinationPlanet(destination);

            if (
                unit is Starfighter
                && destinationPlanet != origin
                && MovementQueries.IsBlockedFromDestinationByBlockade(
                    unit,
                    destinationPlanet,
                    _game
                )
            )
            {
                bool? wasBlockaded = CaptureBlockadeState(unit, origin);
                MoveNode(unit, origin, _pendingResults);
                unit.Movement = null;
                CompleteManufacturingDelivery(unit);
                AddBlockadeChangedResult(origin, wasBlockaded, _pendingResults);
                return;
            }

            if (
                destinationPlanet.GetOwnerInstanceID() != unit.GetOwnerInstanceID()
                && !MovementQueries.CanEnterHostileOrbit(unit, destination)
            )
            {
                ExecuteMove(unit, origin, _pendingResults, out _);
                return;
            }

            if (destinationPlanet == origin)
            {
                bool? wasBlockaded = CaptureBlockadeState(unit, destinationPlanet);
                unit.Movement = null;
                CompleteManufacturingDelivery(unit);
                AddPlanetGarrisonChangedResults(_pendingResults, unit, destinationPlanet);
                AddBlockadeChangedResult(destinationPlanet, wasBlockaded, _pendingResults);
                return;
            }

            int transitTicks = _queries.CalculateTransitTicks(unit, origin, destinationPlanet);
            unit.Movement = new MovementState(
                new MovementLeg(transitTicks, origin.GetPosition(), destinationPlanet.InstanceID),
                origin.InstanceID,
                _game.GenerateRuntimeIdentifier()
            );

            GameLogger.Log(
                $"{unit.GetDisplayName()} departing {origin.GetDisplayName()} for {destination.GetDisplayName()} (ETA: {transitTicks} ticks)"
            );
        }

        /// <summary>
        /// Starts or redirects transit for a unit already attached to its receiving container.
        /// </summary>
        /// <param name="unit">The travelling unit.</param>
        /// <param name="origin">The departure planet.</param>
        /// <param name="destination">The receiving container.</param>
        /// <param name="results">The collection receiving movement facts.</param>
        internal void StartTransit(
            IMovable unit,
            Planet origin,
            ContainerNode destination,
            ICollection<GameResult> results
        )
        {
            Planet destinationPlanet = MovementQueries.RequireDestinationPlanet(destination);
            if (unit.Movement != null)
            {
                RedirectTransit(unit, origin, destinationPlanet);
                results.Add(
                    new GameObjectEnrouteResult { GameObject = unit, Tick = _game.CurrentTick }
                );
                return;
            }
            string previousLocationID = _queries.GetPreviousLocation(unit)?.InstanceID;
            unit.Movement = new MovementState(
                new MovementLeg(
                    _queries.CalculateTransitTicks(unit, origin, destinationPlanet),
                    origin.GetPosition(),
                    destinationPlanet.InstanceID
                ),
                previousLocationID,
                _game.GenerateRuntimeIdentifier()
            );
            results.Add(
                new GameObjectEnrouteResult { GameObject = unit, Tick = _game.CurrentTick }
            );
            results.Add(
                new GameObjectEnrouteActiveResult
                {
                    GameObject = unit,
                    IsActive = true,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Redirects an in-transit unit while retaining its current leg and scheduling an onward leg.
        /// </summary>
        /// <param name="unit">The unit already travelling.</param>
        /// <param name="destination">The live container receiving the unit after transit.</param>
        /// <param name="results">The collection receiving the movement result.</param>
        internal void RedirectMovement(
            IMovable unit,
            ContainerNode destination,
            ICollection<GameResult> results
        )
        {
            if (unit == null)
                throw new ArgumentNullException(nameof(unit));
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));
            if (results == null)
                throw new ArgumentNullException(nameof(results));
            MovementState movement =
                unit.Movement
                ?? throw new InvalidOperationException(
                    "Only an in-transit unit can be redirected."
                );
            Planet currentDestination = MovementQueries.RequireDestinationPlanet(
                unit.GetParent() as ContainerNode
            );
            Planet destinationPlanet = MovementQueries.RequireDestinationPlanet(destination);
            string previousLocationID =
                _queries.GetPreviousLocation(unit)?.InstanceID ?? string.Empty;
            if (previousLocationID == unit.ParentInstanceID)
                previousLocationID = string.Empty;
            if (ReferenceEquals(unit.GetParent(), destination))
            {
                movement.RecordPreviousLocation(previousLocationID);
                return;
            }

            _game.MoveNode(unit, destination);
            movement.RecordPreviousLocation(previousLocationID);
            RedirectTransit(unit, currentDestination, destinationPlanet);
            results.Add(
                new GameObjectEnrouteResult
                {
                    GameObject = unit,
                    PreviousPlanet = currentDestination,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Moves a group of units to the same destination after validating the whole group.
        /// </summary>
        /// <param name="units">The units to move as a group.</param>
        /// <param name="destination">The shared target container.</param>
        internal void RequestMove(List<IMovable> units, ContainerNode destination)
        {
            RequestMove(units, destination, null);
        }

        /// <summary>
        /// Requests move.
        /// </summary>
        /// <param name="units">The units to move.</param>
        /// <param name="destination">The movement destination.</param>
        /// <param name="sourceEventInstanceID">The originating event identifier.</param>
        private void RequestMove(
            List<IMovable> units,
            ContainerNode destination,
            string sourceEventInstanceID
        )
        {
            if (units == null)
                throw new ArgumentNullException(nameof(units));
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));

            if (
                !TryExecuteMoveGroupClearingWaypoints(
                    units,
                    destination,
                    _pendingResults,
                    out string rejectionReason,
                    sourceEventInstanceID
                )
                && rejectionReason != null
            )
                GameLogger.Warning($"RequestMove rejected: {rejectionReason}");
        }

        /// <summary>
        /// Validates and executes an owner-controlled movement selection.
        /// </summary>
        /// <param name="items">The selected scene nodes or their snapshots.</param>
        /// <param name="destination">The requested destination or its snapshot.</param>
        /// <param name="ownerInstanceId">The faction authorized to move the selection.</param>
        /// <returns>True when the complete movement order was accepted.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool TryRequestMove(
            IReadOnlyList<ISceneNode> items,
            ContainerNode destination,
            string ownerInstanceId
        )
        {
            bool accepted = TryExecuteSelectionMove(
                items,
                destination,
                ownerInstanceId,
                out _,
                out List<GameResult> results,
                out string rejectionReason
            );
            if (accepted)
                ResultsProduced?.Invoke(results);
            else if (rejectionReason != null)
                GameLogger.Warning($"RequestMove rejected: {rejectionReason}");
            return accepted;
        }

        /// <summary>
        /// Validates and executes an owner-controlled selection without publishing its results.
        /// </summary>
        /// <param name="items">The selected scene nodes or their snapshots.</param>
        /// <param name="destination">The requested destination or its snapshot.</param>
        /// <param name="ownerInstanceId">The faction authorized to move the selection.</param>
        /// <param name="createdDestinationFleet">Receives a fleet created for capital ships.</param>
        /// <param name="results">Receives the movement results produced by the accepted order.</param>
        /// <param name="rejectionReason">The destination rejection reason, when validation provides one.</param>
        /// <returns>True when the complete movement order was accepted.</returns>
        private bool TryExecuteSelectionMove(
            IReadOnlyList<ISceneNode> items,
            ContainerNode destination,
            string ownerInstanceId,
            out Fleet createdDestinationFleet,
            out List<GameResult> results,
            out string rejectionReason
        )
        {
            rejectionReason = null;
            createdDestinationFleet = null;
            results = new List<GameResult>();
            ContainerNode liveDestination = _queries.ResolveRegisteredContainer(destination);
            if (
                liveDestination == null
                || !_queries.TryResolveControlledSelection(
                    items,
                    ownerInstanceId,
                    out List<ISceneNode> liveItems,
                    out rejectionReason
                )
            )
                return false;

            if (liveDestination is Planet planet && liveItems.Any(item => item is CapitalShip))
            {
                CapitalShip stranded = liveItems
                    .OfType<CapitalShip>()
                    .FirstOrDefault(ship => !MovementQueries.CanStartTravel(ship, planet));
                if (stranded != null)
                {
                    rejectionReason = $"{stranded.GetDisplayName()} has no working hyperdrive.";
                    return false;
                }

                createdDestinationFleet = _fleetSystem.CreateAtPlanet(planet, ownerInstanceId);
                if (createdDestinationFleet == null)
                    return false;

                liveDestination = createdDestinationFleet;
            }

            if (
                !MovementQueries.TryResolveSelectionMoveGroup(
                    liveItems,
                    liveDestination,
                    ownerInstanceId,
                    out List<IMovable> movables,
                    out List<Fleet> sourceFleets
                )
            )
            {
                _fleetSystem.RemoveEmptyFleet(createdDestinationFleet);
                return false;
            }

            bool accepted = TryExecuteMoveGroupClearingWaypoints(
                movables,
                liveDestination,
                results,
                out rejectionReason
            );
            if (accepted)
            {
                foreach (Fleet sourceFleet in sourceFleets.Distinct())
                    _fleetSystem.RemoveEmptyFleet(sourceFleet);
            }

            _fleetSystem.RemoveEmptyFleet(createdDestinationFleet);
            return accepted;
        }

        /// <summary>
        /// Commits one complete waypoint route and starts its first leg.
        /// </summary>
        /// <param name="items">The selected fleets, capital ships, or their visible snapshots.</param>
        /// <param name="waypointPlanetIds">The ordered destination planet identifiers.</param>
        /// <param name="ownerInstanceId">The faction authorized to command the fleets.</param>
        /// <returns>True when the route was committed to every selected fleet.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool TrySetFleetWaypointRoute(
            IReadOnlyList<ISceneNode> items,
            IReadOnlyList<string> waypointPlanetIds,
            string ownerInstanceId
        )
        {
            if (
                _queries.TryResolveCapitalShipWaypointRoute(
                    items,
                    waypointPlanetIds,
                    ownerInstanceId,
                    out List<CapitalShip> capitalShips,
                    out List<Planet> capitalShipDestinations,
                    out string capitalShipRejectionReason
                )
            )
            {
                bool moveAccepted = TryExecuteSelectionMove(
                    capitalShips.Cast<ISceneNode>().ToList(),
                    capitalShipDestinations[0],
                    ownerInstanceId,
                    out Fleet routeFleet,
                    out List<GameResult> capitalShipResults,
                    out string rejectionReason
                );
                if (!moveAccepted)
                {
                    if (rejectionReason != null)
                        GameLogger.Warning($"RequestMove rejected: {rejectionReason}");
                    return false;
                }

                if (routeFleet?.GetParent() != null)
                    routeFleet.Waypoints.AddRange(waypointPlanetIds);
                ResultsProduced?.Invoke(capitalShipResults);
                return true;
            }

            if (
                !_queries.TryResolveFleetWaypointRoute(
                    items,
                    waypointPlanetIds,
                    ownerInstanceId,
                    out List<Fleet> fleets,
                    out List<Planet> destinations
                )
            )
            {
                if (capitalShipRejectionReason != null && items.All(item => item is CapitalShip))
                    GameLogger.Warning($"RequestMove rejected: {capitalShipRejectionReason}");
                return false;
            }

            bool startsFirstLeg = fleets[0].Movement == null;
            foreach (Fleet fleet in fleets)
            {
                if (fleet.Movement != null)
                    fleet.Waypoints.Add(fleet.GetParentOfType<Planet>().InstanceID);

                fleet.Waypoints.AddRange(waypointPlanetIds);
            }

            if (!startsFirstLeg)
                return true;

            List<GameResult> results = new List<GameResult>();
            bool accepted = TryExecuteMoveGroup(
                fleets.Cast<IMovable>().ToList(),
                destinations[0],
                results,
                out string routeRejectionReason
            );
            if (!accepted)
            {
                foreach (Fleet fleet in fleets)
                    fleet.Waypoints.Clear();
                if (routeRejectionReason != null)
                    GameLogger.Warning($"RequestMove rejected: {routeRejectionReason}");
                return false;
            }

            ResultsProduced?.Invoke(results);
            return true;
        }

        /// <summary>
        /// Clears queued waypoint continuation without changing an active movement leg.
        /// </summary>
        /// <param name="items">The selected fleets or their visible snapshots.</param>
        /// <param name="ownerInstanceId">The faction authorized to command the fleets.</param>
        /// <returns>True when at least one waypoint was removed.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool ClearFleetWaypoints(IReadOnlyList<ISceneNode> items, string ownerInstanceId)
        {
            if (
                !_queries.TryResolveControlledFleets(items, ownerInstanceId, out List<Fleet> fleets)
            )
                return false;

            bool cleared = false;
            foreach (Fleet fleet in fleets)
            {
                if (!fleet.HasWaypoints())
                    continue;

                fleet.Waypoints.Clear();
                cleared = true;
            }

            return cleared;
        }

        /// <summary>
        /// Starts the next queued fleet legs after the combat phase has had an opportunity to
        /// interrupt newly arrived fleets.
        /// </summary>
        /// <returns>The movement results produced by accepted waypoint legs.</returns>
        internal List<GameResult> ContinueFleetWaypointRoutes()
        {
            List<GameResult> results = new List<GameResult>();
            List<Fleet> fleets = _game.GetSceneNodesByType<Fleet>().ToList();
            foreach (Fleet fleet in fleets)
            {
                if (fleet == null)
                    continue;

                if (HasPendingCapitalShipsAtCurrentWaypoint(fleet))
                    continue;

                if (!fleet.HasOperationalCapitalShips())
                {
                    fleet.Waypoints.Clear();
                    continue;
                }

                if (fleet.Movement != null || fleet.IsInCombat || !fleet.HasWaypoints())
                    continue;

                AdvanceFleetWaypointRoute(fleet, results);
            }

            return results;
        }

        /// <summary>
        /// Executes a movement group and clears any existing fleet waypoint routes.
        /// </summary>
        /// <param name="units">The movable units in execution order.</param>
        /// <param name="destination">The shared destination.</param>
        /// <param name="results">The collection receiving movement results.</param>
        /// <param name="rejectionReason">The reason validation rejected the order, or null when accepted.</param>
        /// <param name="sourceEventInstanceID">The event that requested the movement, if any.</param>
        /// <param name="scriptedDeparture">The officers' shared departure planet, when supplied by a script.</param>
        /// <returns>True when the movement group was accepted.</returns>
        private bool TryExecuteMoveGroupClearingWaypoints(
            List<IMovable> units,
            ContainerNode destination,
            ICollection<GameResult> results,
            out string rejectionReason,
            string sourceEventInstanceID = null,
            Planet scriptedDeparture = null
        )
        {
            if (
                !TryExecuteMoveGroup(
                    units,
                    destination,
                    results,
                    out rejectionReason,
                    sourceEventInstanceID,
                    scriptedDeparture
                )
            )
                return false;

            foreach (Fleet fleet in units.OfType<Fleet>())
                fleet.Waypoints.Clear();

            return true;
        }

        /// <summary>
        /// Validates and executes a movement group without applying command-specific route policy.
        /// </summary>
        /// <param name="units">The movable units in execution order.</param>
        /// <param name="destination">The shared destination.</param>
        /// <param name="results">The collection receiving movement results.</param>
        /// <param name="rejectionReason">The reason validation rejected the order, or null when accepted.</param>
        /// <param name="sourceEventInstanceID">The event that requested the movement, if any.</param>
        /// <param name="scriptedDeparture">The officers' shared departure planet, when supplied by a script.</param>
        /// <returns>True when the movement group was accepted.</returns>
        private bool TryExecuteMoveGroup(
            List<IMovable> units,
            ContainerNode destination,
            ICollection<GameResult> results,
            out string rejectionReason,
            string sourceEventInstanceID = null,
            Planet scriptedDeparture = null
        )
        {
            rejectionReason = null;
            if (units == null || units.Count == 0 || destination == null || results == null)
                return false;

            destination = _queries.ResolveLiveContainer(destination);
            if (
                !_queries.TryResolveMoveGroupDestinations(
                    units,
                    destination,
                    out List<ContainerNode> destinations,
                    out rejectionReason,
                    scriptedDeparture
                )
            )
                return false;

            int groupTransitTicks = CalculateGroupTransitTicks(
                units,
                destinations,
                scriptedDeparture
            );
            string movementGroupID = _game.GenerateRuntimeIdentifier();
            for (int index = 0; index < units.Count; index++)
            {
                IMovable unit = units[index];
                ContainerNode resolvedDestination = destinations[index];
                if (MovementQueries.IsManufacturingDestinationChange(unit))
                    ApplyManufacturingDestination(unit, destination, resolvedDestination);
                else if (
                    !ExecuteAcceptedMove(
                        unit,
                        resolvedDestination,
                        results,
                        out string moveRejectionReason,
                        movementGroupID,
                        sourceEventInstanceID,
                        groupTransitTicks,
                        scriptedDeparture: scriptedDeparture
                    )
                    && moveRejectionReason != null
                )
                    GameLogger.Warning($"RequestMove rejected: {moveRejectionReason}");
            }

            return true;
        }

        /// <summary>
        /// Calculates the common duration for units issued one movement-group order.
        /// </summary>
        /// <param name="units">The validated movable units.</param>
        /// <param name="destinations">The resolved destination for each unit.</param>
        /// <param name="scriptedDeparture">The officers' shared departure planet, when supplied by a script.</param>
        /// <returns>The longest individual transit duration in the group.</returns>
        private int CalculateGroupTransitTicks(
            IReadOnlyList<IMovable> units,
            IReadOnlyList<ContainerNode> destinations,
            Planet scriptedDeparture = null
        )
        {
            int groupTransitTicks = 0;
            for (int index = 0; index < units.Count; index++)
            {
                IMovable unit = units[index];
                ContainerNode destination = destinations[index];
                if (
                    MovementQueries.IsManufacturingDestinationChange(unit)
                    || (scriptedDeparture == null && ReferenceEquals(unit.GetParent(), destination))
                )
                    continue;

                Planet originPlanet = scriptedDeparture ?? unit.GetParentOfType<Planet>();
                Planet destinationPlanet = MovementQueries.RequireDestinationPlanet(destination);
                groupTransitTicks = Math.Max(
                    groupTransitTicks,
                    GetReceivingTransportMovement(unit, destination)?.TicksRemaining() ?? 0
                );
                if (ReferenceEquals(originPlanet, destinationPlanet))
                    continue;

                Point originPosition =
                    scriptedDeparture?.GetPosition()
                    ?? unit.Movement?.CurrentPosition
                    ?? originPlanet.GetPosition();
                groupTransitTicks = Math.Max(
                    groupTransitTicks,
                    _queries.CalculateTransitTicks(
                        unit,
                        originPosition,
                        originPlanet,
                        destinationPlanet,
                        units
                    )
                );
            }

            return groupTransitTicks;
        }

        /// <summary>
        /// Places a complete group immediately after validating every destination reservation.
        /// </summary>
        /// <param name="units">The units to place together.</param>
        /// <param name="destination">The shared requested destination.</param>
        /// <param name="results">The batch receiving the completed placements.</param>
        /// <param name="rejectionReason">The reason placement was rejected, or null when accepted.</param>
        /// <returns>True when the complete group was placed.</returns>
        private bool TryPlaceGroup(
            List<IMovable> units,
            ContainerNode destination,
            ICollection<GameResult> results,
            out string rejectionReason
        )
        {
            rejectionReason = null;
            if (units == null || units.Count == 0 || destination == null)
                return false;

            destination = _queries.ResolveLiveContainer(destination);
            List<IMovable> liveUnits = new List<IMovable>();
            HashSet<string> instanceIDs = new HashSet<string>(StringComparer.Ordinal);
            foreach (IMovable unit in units)
            {
                if (unit is not ISceneNode node || !instanceIDs.Add(node.InstanceID))
                    return false;

                ISceneNode registered = _queries.ResolveRegisteredNode(node);
                if (registered is IMovable live)
                {
                    if (!node.IsActive())
                        return false;
                    liveUnits.Add(live);
                    continue;
                }

                if (node.GetParent() != null)
                    return false;
                liveUnits.Add(unit);
            }

            if (
                !_queries.TryResolvePlacementGroupDestinations(
                    liveUnits,
                    destination,
                    out List<ContainerNode> destinations,
                    out rejectionReason
                )
            )
                return false;

            for (int index = 0; index < liveUnits.Count; index++)
            {
                IMovable unit = liveUnits[index];
                ContainerNode resolvedDestination = destinations[index];
                Planet previousPlanet = unit.GetParentOfType<Planet>();
                bool changed = unit.GetParent() != resolvedDestination || unit.Movement != null;
                if (unit.GetParent() == null)
                {
                    if (_game.NodesByInstanceID.ContainsKey(unit.InstanceID))
                        return false;
                    _game.AttachNode(unit, resolvedDestination);
                }
                else
                    MoveNode(unit, resolvedDestination, results);
                unit.Movement = null;
                if (changed)
                    results.Add(
                        new UnitPlacedResult
                        {
                            Unit = unit,
                            PreviousPlanet = previousPlanet,
                            Tick = _game.CurrentTick,
                        }
                    );
            }

            return true;
        }
    }
}
