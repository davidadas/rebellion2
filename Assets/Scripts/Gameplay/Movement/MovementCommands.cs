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
    /// Executes movement orders, custody transfers, arrivals, and evacuation while owning queued movement results.
    /// </summary>
    public class MovementCommands
    {
        private readonly GameRoot _game;
        private readonly FleetCommands _fleetSystem;
        private readonly MovementQueries _queries;
        private readonly IRandomNumberProvider _movementRandom;
        private readonly MovementArrivals _arrivals;
        private readonly MissionMovement _missions;
        private readonly MovementEvacuation _evacuation;
        private readonly List<GameResult> _pendingResults = new List<GameResult>();

        /// <summary>
        /// Maintains travel groups when a fleet or carrier is lost.
        /// </summary>
        internal MovementTransit Transit { get; }

        /// <summary>
        /// Gets whether completed operations still have gameplay reactions awaiting delivery.
        /// </summary>
        internal bool HasPendingResults => _pendingResults.Count > 0;

        /// <summary>
        /// Raised after an immediate movement command produces results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Handles survivors and travelers whose assigned carrier or destination was lost.
        /// </summary>
        internal MovementRecovery Recovery { get; }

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
        /// <param name="duelCommands">Resolves Force encounters and their triggered events.</param>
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
            PlanetaryControlCommands planetaryControlCommands = null,
            DuelCommands duelCommands = null
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            if (fogOfWar == null)
                throw new ArgumentNullException(nameof(fogOfWar));
            _fleetSystem = fleetSystem ?? throw new ArgumentNullException(nameof(fleetSystem));
            if (fogOfWarQueries == null)
                throw new ArgumentNullException(nameof(fogOfWarQueries));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
            _movementRandom = random ?? game.Random;
            personnelCommands ??= new PersonnelCommands(game, new PersonnelQueries(game));
            var encounters = new PersonnelMovementEncounterResolver(
                game,
                queries,
                _movementRandom,
                personnelCommands,
                jediCommands ?? new JediCommands(game, _movementRandom),
                duelCommands
            );
            Transit = new MovementTransit(
                game,
                queries,
                new EvacuationLossResolver(game, _movementRandom),
                blockadeTransitionResolver ?? new BlockadeTransitionResolver(game),
                _pendingResults
            );
            _evacuation = new MovementEvacuation(
                game,
                queries,
                Transit,
                encounters,
                _movementRandom,
                _pendingResults
            );
            Recovery = new MovementRecovery(game, queries, Transit, _evacuation, encounters);
            _arrivals = new MovementArrivals(
                game,
                queries,
                Transit,
                encounters,
                Recovery,
                fogOfWar,
                fogOfWarQueries,
                planetaryControlCommands
                    ?? new PlanetaryControlCommands(
                        game,
                        new PlanetaryControlQueries(game),
                        fogOfWarQueries
                    ),
                _pendingResults
            );
            _missions = new MissionMovement(game, queries, Transit, encounters);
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
                if (
                    destination == null
                    || origin == destination
                    || destination is OffMapLocation { IsPrison: true }
                )
                    continue;

                if (destination is not OffMapLocation)
                {
                    if (origin is not OffMapLocation)
                        continue;
                    destination = _queries.ResolvePersonnelGroupDestination(units, destination);
                    if (destination == null)
                        continue;
                }

                Transit.StartOffMapMove(units, origin, destination, sourceEventInstanceID, results);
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
            Transit.StartOffMapMove(party, location, destination, sourceEventInstanceID, results);
            return true;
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
        /// Moves ready passengers onto the departing ships and forms a separate fleet from the ships left behind.
        /// </summary>
        /// <param name="leavingBehind">The ships whose passengers should board the departing ships.</param>
        /// <param name="departing">The ships available to accept passengers.</param>
        /// <param name="planet">The common orbital location.</param>
        /// <param name="ownerInstanceId">The faction controlling the ships and their passengers.</param>
        internal void DetachWithPassengerTransfers(
            IReadOnlyList<CapitalShip> leavingBehind,
            IReadOnlyList<CapitalShip> departing,
            Planet planet,
            string ownerInstanceId
        )
        {
            foreach (
                var (unit, receiver) in PlanDeparturePassengerTransfers(
                    leavingBehind,
                    departing,
                    planet,
                    ownerInstanceId
                )
            )
            {
                Transit.MoveNode(unit, receiver, _pendingResults);
                _pendingResults.Add(new UnitPlacedResult { Unit = unit, Tick = _game.CurrentTick });
            }

            _fleetSystem.CreateFleet(leavingBehind, ownerInstanceId, _pendingResults);
        }

        /// <summary>
        /// Projects passenger transfers onto departing ships in fleet and passenger order.
        /// </summary>
        /// <param name="leavingBehind">The stranded ships whose passengers can transfer.</param>
        /// <param name="departing">The ships that can receive passengers.</param>
        /// <param name="planet">The planet where the transfer takes place.</param>
        /// <param name="ownerInstanceId">The faction commanding the movement.</param>
        /// <returns>The accepted passenger placements.</returns>
        internal List<(IMovable Unit, CapitalShip Receiver)> PlanDeparturePassengerTransfers(
            IReadOnlyList<CapitalShip> leavingBehind,
            IReadOnlyList<CapitalShip> departing,
            Planet planet,
            string ownerInstanceId
        )
        {
            bool blockaded = BlockadeQueries.IsBlockadedFor(_game, planet, ownerInstanceId);
            List<(IMovable Unit, CapitalShip Receiver)> transfers = new();
            Dictionary<CapitalShip, List<ISceneNode>> planned = new();
            List<Officer> captives = null;
            List<Starfighter> fighters = null;
            foreach (CapitalShip ship in leavingBehind)
            {
                foreach (IMovable unit in ship.GetChildren<IMovable>())
                {
                    if (
                        MovementRules.GetMovementControlOwner(unit) != ownerInstanceId
                        || unit.GetTransitMovement() != null
                        || unit
                            is IManufacturable
                            {
                                ManufacturingStatus: not ManufacturingStatus.Complete
                            }
                        || (blockaded && unit is Starfighter or Regiment)
                    )
                        continue;

                    if (unit is Officer { IsCaptured: true } captive)
                        (captives ??= new()).Add(captive);
                    else if (unit is Starfighter fighter)
                        (fighters ??= new()).Add(fighter);
                    else
                        TryAssign(unit);
                }
            }

            if (captives != null)
                foreach (Officer captive in captives)
                    TryAssign(captive);
            if (fighters != null)
            {
                int space = 0;
                foreach (CapitalShip receiver in departing)
                    space += Math.Max(0, receiver.GetExcessStarfighterCapacity());
                if (space > 0 && fighters.Count > space)
                {
                    var officers = departing
                        .Where(SpaceCombatQueries.IsActiveCapitalShip)
                        .SelectMany(ship => ship.GetChildren<Officer>())
                        .Concat(transfers.Select(transfer => transfer.Unit).OfType<Officer>());
                    var command = SpaceCombatLeadership.GetDepartingCommandModifiers(
                        officers.ToList(),
                        ownerInstanceId
                    );
                    foreach (
                        Starfighter fighter in fighters.OrderByDescending(fighter =>
                            SpaceCombatStrengthCalculator.GetProjectedCarriedStarfighterCombatValue(
                                fighter,
                                _game.Config.Combat.SpaceCombat,
                                command
                            )
                        )
                    )
                        TryAssign(fighter);
                }
                else if (space > 0)
                    foreach (Starfighter fighter in fighters)
                        TryAssign(fighter);
            }
            return transfers;

            // Captives can only board a ship that has already accepted their escort.
            void TryAssign(IMovable unit)
            {
                foreach (CapitalShip receiver in departing)
                {
                    planned.TryGetValue(receiver, out List<ISceneNode> passengers);
                    if (
                        unit is Officer { IsCaptured: true } captive
                        && (
                            passengers == null
                            || !MovementRules.HasEscortForCapturedOfficer(captive, passengers)
                        )
                    )
                        continue;

                    if (
                        !receiver.CanAcceptChild(
                            unit,
                            passengers ?? (IReadOnlyCollection<ISceneNode>)Array.Empty<ISceneNode>()
                        )
                    )
                        continue;

                    if (passengers == null)
                        planned.Add(receiver, passengers = new());
                    passengers.Add(unit);
                    transfers.Add((unit, receiver));
                    return;
                }
            }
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
                    Transit.TryExecuteMoveGroupClearingWaypoints(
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

            if (MovementRules.IsManufacturingDestinationChange(unit))
            {
                return Transit.TryRetargetManufacturingDestination(
                    unit,
                    destination,
                    out rejectionReason
                );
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

            Planet requestedPlanet = MovementRules.RequireDestinationPlanet(destination);
            if (!MovementRules.CanStartTravel(unit, requestedPlanet))
            {
                rejectionReason =
                    $"{unit.GetDisplayName()} requires working hyperdrives to travel between planets.";
                return false;
            }

            if (MovementRules.IsBlockedFromDestinationByBlockade(unit, requestedPlanet, _game))
            {
                rejectionReason =
                    $"{unit.GetDisplayName()} cannot enter the enemy blockade at {requestedPlanet.GetDisplayName()}.";
                return false;
            }

            bool moved = Transit.ExecuteMove(
                unit,
                destination,
                _pendingResults,
                out rejectionReason
            );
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

            Planet destinationPlanet = MovementRules.RequireDestinationPlanet(destination);

            if (
                unit is Starfighter
                && destinationPlanet != origin
                && MovementRules.IsBlockedFromDestinationByBlockade(unit, destinationPlanet, _game)
            )
            {
                bool? wasBlockaded = Transit.CaptureBlockadeState(unit, origin);
                Transit.MoveNode(unit, origin, _pendingResults);
                unit.Movement = null;
                Transit.CompleteManufacturingDelivery(unit);
                Transit.AddBlockadeChangedResult(origin, wasBlockaded, _pendingResults);
                return;
            }

            if (
                destinationPlanet.GetOwnerInstanceID() != unit.GetOwnerInstanceID()
                && !MovementRules.CanEnterHostileOrbit(unit, destination)
                && !MovementRules.CanLandDivertedRegiment(unit, destination)
            )
            {
                Transit.ExecuteMove(unit, origin, _pendingResults, out _);
                return;
            }

            if (destinationPlanet == origin)
            {
                bool? wasBlockaded = Transit.CaptureBlockadeState(unit, destinationPlanet);
                unit.Movement = null;
                Transit.CompleteManufacturingDelivery(unit);
                Transit.AddPlanetGarrisonChangedResults(_pendingResults, unit, destinationPlanet);
                Transit.AddBlockadeChangedResult(destinationPlanet, wasBlockaded, _pendingResults);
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
            Planet currentDestination = MovementRules.RequireDestinationPlanet(
                unit.GetParent() as ContainerNode
            );
            Planet destinationPlanet = MovementRules.RequireDestinationPlanet(destination);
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
            Transit.RedirectTransit(unit, currentDestination, destinationPlanet);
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
        internal void RequestMove(List<IMovable> units, ContainerNode destination) =>
            Transit.RequestMove(units, destination);

        /// <summary>
        /// Validates and executes an owner-controlled movement selection.
        /// </summary>
        /// <param name="items">The selected scene nodes or their snapshots.</param>
        /// <param name="destination">The requested destination or its snapshot.</param>
        /// <param name="ownerInstanceId">The faction authorized to move the selection.</param>
        /// <returns>True when the complete movement order was accepted.</returns>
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
        /// Resolves every unfinished product before moving any of them. Products can already
        /// be assigned to different systems, so they do not form a travelling movement group.
        /// </summary>
        /// <param name="items">The unfinished products in all selected lanes.</param>
        /// <param name="destination">The requested delivery system, fleet, or ship.</param>
        /// <param name="ownerInstanceId">The issuing faction.</param>
        /// <returns>True when every product could be assigned.</returns>
        internal bool TryRetargetProduction(
            IReadOnlyList<ISceneNode> items,
            ContainerNode destination,
            string ownerInstanceId
        )
        {
            if (
                !_queries.TryResolveControlledSelection(items, ownerInstanceId, out var live, out _)
                || live.Any(item =>
                    item
                        is not IManufacturable { ManufacturingStatus: ManufacturingStatus.Building }
                )
            )
                return false;

            // Existing assignments already consume capacity. Reserve space only for
            // incoming products, including when a fleet is selected via one of its ships.
            List<IMovable> products = new();
            List<IManufacturable> retained = new();
            foreach (ISceneNode item in live)
            {
                ISceneNode parent = item.GetParent();
                if (
                    ReferenceEquals(parent, destination)
                    || parent is CapitalShip
                        && destination is Fleet
                        && ReferenceEquals(parent.GetParent(), destination)
                    || item is CapitalShip
                        && parent is Fleet
                        && destination is Planet
                        && ReferenceEquals(parent.GetParent(), destination)
                )
                    retained.Add((IManufacturable)item);
                else
                    products.Add((IMovable)item);
            }

            // Fleet creation advances the faction's saved fleet number. Resolve capacity
            // and blockade rules against an unregistered fleet until every lane is valid.
            Fleet previewFleet = null;
            if (destination is Planet planet && products.Any(unit => unit is CapitalShip))
            {
                previewFleet = new Fleet { OwnerInstanceID = ownerInstanceId };
                previewFleet.SetParent(planet);
            }

            if (
                !_queries.TryResolvePlacementGroupDestinations(
                    products,
                    destination,
                    out List<ContainerNode> resolved,
                    out _,
                    previewFleet
                )
            )
                return false;

            if (previewFleet != null)
            {
                Fleet deliveryFleet = _fleetSystem.CreateAtPlanet(
                    (Planet)destination,
                    ownerInstanceId
                );
                if (deliveryFleet == null)
                    return false;
                for (int index = 0; index < resolved.Count; index++)
                    if (ReferenceEquals(resolved[index], previewFleet))
                        resolved[index] = deliveryFleet;
            }

            HashSet<Fleet> sourceFleets = new();
            for (int index = 0; index < products.Count; index++)
            {
                IMovable product = products[index];
                if (product is CapitalShip && product.GetParent() is Fleet source)
                    sourceFleets.Add(source);
                Transit.ApplyManufacturingDestination(product, destination, resolved[index]);
            }

            foreach (IManufacturable item in retained)
                item.RecordManufacturingDestination(destination);

            foreach (Fleet source in sourceFleets)
                if (!source.GetChildren<CapitalShip>(includeDisabled: true).Any())
                    _fleetSystem.RemoveEmptyFleet(source);
            return true;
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
                    .FirstOrDefault(ship => !MovementRules.CanStartTravel(ship, planet));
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

            bool accepted = Transit.TryExecuteMoveGroupClearingWaypoints(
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
            bool accepted = Transit.TryExecuteMoveGroup(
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

                if (MovementArrivals.HasPendingCapitalShipsAtCurrentWaypoint(fleet))
                    continue;

                if (!fleet.HasOperationalCapitalShips())
                {
                    fleet.Waypoints.Clear();
                    continue;
                }

                if (fleet.Movement != null || fleet.IsInCombat || !fleet.HasWaypoints())
                    continue;

                _arrivals.AdvanceFleetWaypointRoute(fleet, results);
            }

            return results;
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
                    Transit.MoveNode(unit, resolvedDestination, results);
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

        /// <summary>
        /// Advances all active movement by one tick and resolves completed arrival groups.
        /// </summary>
        /// <param name="movables">The movable units present at the start of the movement phase.</param>
        /// <param name="results">The results generated this tick.</param>
        internal void UpdateMovements(IReadOnlyList<IMovable> movables, List<GameResult> results) =>
            _arrivals.UpdateMovements(movables, results);

        /// <summary>
        /// Records return locations and sends participants departing the same planet as a group.
        /// </summary>
        /// <param name="participants">The participants departing for the mission.</param>
        /// <param name="mission">The mission that will contain the participants.</param>
        internal void SendToMission(
            IReadOnlyList<IMissionParticipant> participants,
            Mission mission
        ) => _missions.SendToMission(participants, mission);

        /// <summary>
        /// Returns mission participants and passengers together when they share a physical route,
        /// preserving each unit's resolved destination container.
        /// </summary>
        /// <param name="participants">The mission participants that are free to return.</param>
        /// <param name="additionalPassengers">Additional units that must travel with a return group.</param>
        /// <param name="returnLocation">Receives the planet paired with the first accepted return destination.</param>
        /// <param name="results">The owning operation's movement and encounter results.</param>
        /// <param name="passengerEscortInstanceID">The participant whose return group carries additional passengers.</param>
        /// <returns>Units that could not be assigned to a return destination.</returns>
        internal List<IMovable> ReturnFromMission(
            IReadOnlyList<IMissionParticipant> participants,
            IReadOnlyList<IMovable> additionalPassengers,
            out Planet returnLocation,
            ICollection<GameResult> results,
            string passengerEscortInstanceID = null
        ) =>
            _missions.ReturnFromMission(
                participants,
                additionalPassengers,
                out returnLocation,
                results,
                passengerEscortInstanceID
            );

        /// <summary>
        /// Resolves the location that can receive a participant after a scripted withdrawal.
        /// </summary>
        /// <param name="participant">The participant ending the assignment.</param>
        /// <param name="missionPlanet">The planet where the assignment takes place.</param>
        /// <returns>The local planet or an eligible return destination.</returns>
        internal ContainerNode ResolveScriptedWithdrawalDestination(
            IMissionParticipant participant,
            Planet missionPlanet
        ) => _missions.ResolveScriptedWithdrawalDestination(participant, missionPlanet);

        /// <summary>
        /// Places mission participants and passengers at a destination without initiating return travel.
        /// </summary>
        /// <param name="participants">The participants and passengers remaining at the mission location.</param>
        /// <param name="destination">The location receiving the departing participants.</param>
        /// <param name="results">The owning operation's movement results.</param>
        /// <returns>Units that could not be placed at the destination.</returns>
        internal List<IMovable> CompleteMissionAtLocation(
            IReadOnlyList<IMovable> participants,
            ContainerNode destination,
            ICollection<GameResult> results
        ) => _missions.CompleteMissionAtLocation(participants, destination, results);

        /// <summary>
        /// Relocates active squadrons restored at planets that cannot station them.
        /// </summary>
        /// <returns>The relocation and loss results for the restored squadrons.</returns>
        internal IReadOnlyList<GameResult> ReconcileStarfighterStationing() =>
            _evacuation.ReconcileStarfighterStationing();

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
        ) =>
            _evacuation.TryEvacuateToNearestFriendlyPlanet(
                unit,
                results,
                force,
                opposingBlockadeAtDeparture,
                leaveOriginPlanet,
                preferFriendlyPlanets,
                noDestinationLogLevel,
                receivingContainers
            );

        /// <summary>
        /// Routes the officers displaced from one surface after control or combat has settled.
        /// </summary>
        /// <param name="officers">Free officers stationed together at the origin.</param>
        /// <param name="origin">The planet that changed control.</param>
        /// <param name="occupier">The incoming owner, or null for neutral control.</param>
        /// <param name="results">The collection receiving movement, injury, and custody results.</param>
        /// <param name="tick">The control change or battle resolution tick for stranded officers.</param>
        internal void EvacuateOfficers(
            IReadOnlyList<Officer> officers,
            Planet origin,
            Faction occupier,
            ICollection<GameResult> results,
            int tick
        ) => Recovery.EvacuateOfficers(officers, origin, occupier, results, tick);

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
        ) => _evacuation.EvacuatePersonnelGroup(participants, results, opposingBlockadeAtDeparture);

        /// <summary>
        /// Relocates units to a compatible ship in their current fleet or, when none can accept
        /// them, sends them toward the nearest eligible planet owned by their movement controller.
        /// </summary>
        /// <param name="units">The units to relocate from their current containers.</param>
        internal void RelocateUnits(IEnumerable<IMovable> units) =>
            _evacuation.RelocateUnits(units);
    }
}
