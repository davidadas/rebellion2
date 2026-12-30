using System;
using System.Collections.Generic;
using System.Drawing;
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
    public partial class MovementCommands
    {
        private const int _offMapTransitTicks = 1;

        private readonly GameRoot _game;
        private readonly FogOfWarCommands _fogOfWar;
        private readonly FogOfWarQueries _fogOfWarQueries;
        private readonly EvacuationLossResolver _evacuationLosses;
        private readonly FleetCommands _fleetSystem;
        private readonly MaintenanceCommands _maintenance;
        private readonly PersonnelCommands _personnelCommands;
        private readonly MovementQueries _queries;
        private readonly IRandomNumberProvider _movementRandom;
        private readonly BlockadeTransitionResolver _blockadeTransitionResolver;
        private readonly JediCommands _jediCommands;
        private readonly DuelCommands _duelCommands;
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
        /// <param name="duelCommands">Resolves Force encounters and their triggered events.</param>
        /// <param name="maintenance">Resolves pending maintenance losses at the end of travel.</param>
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
            DuelCommands duelCommands = null,
            MaintenanceCommands maintenance = null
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
            _maintenance =
                maintenance
                ?? new MaintenanceCommands(
                    game,
                    _movementRandom,
                    _blockadeTransitionResolver,
                    fleetSystem
                );
            _jediCommands = jediCommands ?? new JediCommands(game, _movementRandom);
            _duelCommands = duelCommands;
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
        ) => RecoverStarfighters(PlanStarfighterRecovery(battlePlanet, recoveries));

        /// <summary>
        /// Validates final hangar assignments against the campaign and the pending combat losses.
        /// </summary>
        /// <param name="battlePlanet">The landing site for squadrons without a carrier.</param>
        /// <param name="recoveries">The landing decisions from the battle result.</param>
        /// <param name="losses">Squadron changes that will be applied before landing.</param>
        /// <param name="shipDamage">Ship damage that will be committed with these landings.</param>
        /// <returns>The ordered parent changes for surviving squadrons.</returns>
        internal IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> PlanStarfighterRecovery(
            Planet battlePlanet,
            IReadOnlyList<FighterRecoveryResult> recoveries,
            IReadOnlyList<FighterLossResult> losses = null,
            IReadOnlyList<ShipDamageResult> shipDamage = null
        )
        {
            if (recoveries == null)
                throw new ArgumentNullException(nameof(recoveries));
            if (recoveries.Count == 0)
                return Array.Empty<(ISceneNode, ContainerNode)>();

            Dictionary<Starfighter, int> remainingSquads =
                losses
                    ?.Where(loss => loss.Fighter != null)
                    .ToDictionary(loss => loss.Fighter, loss => loss.SquadsAfter)
                ?? new();
            HashSet<CapitalShip> lostCarriers =
                shipDamage
                    ?.Where(damage => damage.HullAfter <= 0)
                    .Select(damage => damage.Ship)
                    .ToHashSet()
                ?? new();
            List<(ISceneNode Node, ContainerNode Parent)> moves = new(recoveries.Count);
            HashSet<Starfighter> fighters = new();
            Dictionary<CapitalShip, (int Arrivals, int Departures)> berthChanges = new();
            foreach (var loss in remainingSquads)
                if (loss.Value <= 0 && loss.Key.GetParent() is CapitalShip carrier)
                {
                    berthChanges.TryGetValue(carrier, out var counts);
                    berthChanges[carrier] = (counts.Arrivals, counts.Departures + 1);
                }

            foreach (FighterRecoveryResult recovery in recoveries)
            {
                Starfighter fighter =
                    recovery?.Fighter
                    ?? throw new ArgumentException(
                        "A recovery requires a squadron.",
                        nameof(recoveries)
                    );
                if (remainingSquads.GetValueOrDefault(fighter, fighter.CurrentSquadronSize) <= 0)
                    continue;

                if (recovery.Carrier != null && lostCarriers.Contains(recovery.Carrier))
                    throw new InvalidOperationException(
                        "A destroyed ship cannot receive a squadron."
                    );

                ContainerNode destination = recovery.Carrier ?? (ContainerNode)battlePlanet;
                if (destination == null || !fighters.Add(fighter))
                    throw new ArgumentException(
                        "Each surviving squadron requires one landing destination.",
                        nameof(recoveries)
                    );

                ISceneNode origin = fighter.GetParent();
                if (ReferenceEquals(origin, destination))
                    continue;
                if (
                    origin is not (Planet or CapitalShip)
                    || !origin.GetChildren<Starfighter>(includeDisabled: true).Contains(fighter)
                )
                    throw new InvalidOperationException(
                        "The squadron must belong to its current host."
                    );

                if (origin is CapitalShip source)
                {
                    berthChanges.TryGetValue(source, out var counts);
                    berthChanges[source] = (counts.Arrivals, counts.Departures + 1);
                }

                if (destination is CapitalShip carrier)
                {
                    berthChanges.TryGetValue(carrier, out var counts);
                    berthChanges[carrier] = (counts.Arrivals + 1, counts.Departures);
                }
                else if (!destination.CanAcceptChild(fighter))
                    throw new InvalidOperationException(
                        "The landing planet cannot accept the squadron."
                    );

                moves.Add((fighter, destination));
            }

            foreach (var (carrier, counts) in berthChanges)
                if (
                    counts.Arrivals > 0
                    && !carrier.CanAcceptStarfighters(counts.Arrivals, counts.Departures)
                )
                    throw new InvalidOperationException(
                        "The carrier cannot accept the arriving squadrons."
                    );

            return moves;
        }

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
            foreach (ContainerNode candidate in destinations)
            {
                ContainerNode destination = _queries.ResolveRegisteredContainer(candidate);
                if (destination == null)
                    continue;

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
                MoveNode(unit, receiver, _pendingResults);
                _pendingResults.Add(new UnitPlacedResult { Unit = unit, Tick = _game.CurrentTick });
            }

            new FleetCommands(_game).CreateFleet(leavingBehind, ownerInstanceId, _pendingResults);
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
                        MovementQueries.GetMovementControlOwner(unit) != ownerInstanceId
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
                    var command = SpaceCombatCommands.GetDepartingCommandModifiers(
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
                            || !MovementQueries.HasEscortForCapturedOfficer(captive, passengers)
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
                && !MovementQueries.CanLandDivertedRegiment(unit, destination)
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
        /// <param name="movementGroupID">The shared movement group, or null to create one.</param>
        /// <param name="recoveryLeader">The leader of a party escaping a destroyed ship.</param>
        /// <param name="transitTicks">The travel time shared by that party.</param>
        internal void StartTransit(
            IMovable unit,
            Planet origin,
            ContainerNode destination,
            ICollection<GameResult> results,
            string movementGroupID = null,
            Officer recoveryLeader = null,
            int? transitTicks = null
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
                    transitTicks ?? _queries.CalculateTransitTicks(unit, origin, destinationPlanet),
                    origin.GetPosition(),
                    destinationPlanet.InstanceID
                ),
                previousLocationID,
                movementGroupID ?? _game.GenerateRuntimeIdentifier()
            )
            {
                RecoveryLeaderInstanceID = recoveryLeader?.InstanceID,
            };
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
        /// Records return locations and sends participants departing the same planet as a group.
        /// </summary>
        /// <param name="participants">The participants departing for the mission.</param>
        /// <param name="mission">The mission that will contain the participants.</param>
        internal void SendToMission(
            IReadOnlyList<IMissionParticipant> participants,
            Mission mission
        )
        {
            if (participants == null)
                throw new ArgumentNullException(nameof(participants));
            if (mission == null)
                throw new ArgumentNullException(nameof(mission));

            foreach (IMissionParticipant participant in participants)
            {
                participant.MissionReturnParentInstanceID = participant.GetParent()?.InstanceID;
                participant.MissionReturnLocationInstanceID = participant
                    .GetParentOfType<Planet>()
                    ?.InstanceID;
            }

            foreach (
                var group in participants.GroupBy(participant =>
                    participant.GetParentOfType<Planet>()
                )
            )
                RequestMove(group.Cast<IMovable>().ToList(), mission);
        }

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
        )
        {
            if (participants == null)
                throw new ArgumentNullException(nameof(participants));
            if (additionalPassengers == null)
                throw new ArgumentNullException(nameof(additionalPassengers));
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            returnLocation = null;

            Dictionary<ContainerNode, List<IMovable>> returnGroups =
                new Dictionary<ContainerNode, List<IMovable>>();
            Dictionary<string, ContainerNode> participantDestinations = new Dictionary<
                string,
                ContainerNode
            >(StringComparer.Ordinal);
            HashSet<IMovable> returningUnits = new HashSet<IMovable>();
            List<IMovable> strandedUnits = new List<IMovable>();

            foreach (IMissionParticipant participant in participants)
            {
                if (participant == null)
                    continue;

                if (!returningUnits.Add(participant))
                    continue;

                ContainerNode destination = _queries.ResolveMissionReturnDestination(participant);
                if (destination == null)
                {
                    strandedUnits.Add(participant);
                    continue;
                }

                AddToReturnGroup(returnGroups, destination, participant);
                if (!string.IsNullOrEmpty(participant.InstanceID))
                    participantDestinations[participant.InstanceID] = destination;
            }

            Dictionary<IMovable, MovementState> interruptedMovements = returningUnits
                .Where(unit => unit.Movement != null)
                .ToDictionary(unit => unit, unit => unit.Movement);
            foreach (IMovable unit in interruptedMovements.Keys)
                unit.Movement = null;

            foreach (
                KeyValuePair<ContainerNode, List<IMovable>> returnGroup in returnGroups.ToList()
            )
            {
                if (!_queries.CanMoveGroup(returnGroup.Value, returnGroup.Key))
                {
                    strandedUnits.AddRange(returnGroup.Value);
                    returnGroups.Remove(returnGroup.Key);
                }
            }

            ContainerNode passengerDestination;
            if (string.IsNullOrEmpty(passengerEscortInstanceID))
                passengerDestination = returnGroups.Keys.FirstOrDefault();
            else
            {
                participantDestinations.TryGetValue(
                    passengerEscortInstanceID,
                    out passengerDestination
                );
                if (passengerDestination != null && !returnGroups.ContainsKey(passengerDestination))
                    passengerDestination = null;
            }
            List<IMovable> passengers = additionalPassengers
                .Where(passenger => passenger != null && returningUnits.Add(passenger))
                .ToList();
            if (passengerDestination == null)
            {
                strandedUnits.AddRange(passengers);
            }
            else if (passengers.Count > 0)
            {
                List<IMovable> passengerGroup = returnGroups[passengerDestination]
                    .Concat(passengers)
                    .ToList();
                if (
                    _queries.CanMoveMissionReturnGroup(
                        passengerGroup,
                        passengerDestination,
                        passengers
                    )
                )
                    returnGroups[passengerDestination] = passengerGroup;
                else
                    strandedUnits.AddRange(passengers);
            }

            RestoreMovement(interruptedMovements);
            ContainerNode firstReturnDestination = returnGroups.Keys.FirstOrDefault();
            if (firstReturnDestination != null)
                returnLocation = MovementQueries.RequireDestinationPlanet(firstReturnDestination);

            // Different ships in the same orbit have separate travel bonuses and detection rolls.
            var travelGroups = returnGroups
                .SelectMany(group =>
                    group.Value.Select(unit => (Unit: unit, Destination: group.Key))
                )
                .GroupBy(move =>
                    (
                        Origin: move.Unit.GetParentOfType<Planet>(),
                        Position: move.Unit.Movement?.CurrentPosition
                            ?? move.Unit.GetParentOfType<Planet>().GetPosition(),
                        move.Destination
                    )
                );
            foreach (var travelGroup in travelGroups)
            {
                Planet destinationPlanet = MovementQueries.RequireDestinationPlanet(
                    travelGroup.Key.Destination
                );
                List<IMovable> returningGroup = travelGroup.Select(move => move.Unit).ToList();
                List<ContainerNode> destinations = travelGroup
                    .Select(move => move.Destination)
                    .ToList();
                string movementGroupID = _game.GenerateRuntimeIdentifier();
                int groupTransitTicks = CalculateGroupTransitTicks(returningGroup, destinations);
                List<IMovable> immediatePersonnel = new List<IMovable>();
                foreach (var move in travelGroup)
                {
                    IMovable unit = move.Unit;
                    bool accepted = ExecuteReturnMove(
                        unit,
                        move.Destination,
                        results,
                        movementGroupID,
                        groupTransitTicks
                    );
                    if (
                        accepted
                        && unit.Movement == null
                        && IsFreePersonnel(unit)
                        && unit.GetParentOfType<Planet>() == destinationPlanet
                    )
                        immediatePersonnel.Add(unit);
                }

                if (immediatePersonnel.Count > 0)
                    ResolvePersonnelEncounters(immediatePersonnel, destinationPlanet, results);
            }

            return strandedUnits.Distinct().ToList();
        }

        /// <summary>
        /// Resolves the location that can receive a participant after a scripted withdrawal.
        /// </summary>
        /// <param name="participant">The participant ending the assignment.</param>
        /// <param name="missionPlanet">The planet where the assignment takes place.</param>
        /// <returns>The local planet or an eligible return destination.</returns>
        internal ContainerNode ResolveScriptedWithdrawalDestination(
            IMissionParticipant participant,
            Planet missionPlanet
        ) =>
            participant is Officer { IsCaptured: true } || missionPlanet.CanAcceptChild(participant)
                ? missionPlanet
                : _queries.ResolveMissionReturnDestination(participant);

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
        )
        {
            if (participants == null)
                throw new ArgumentNullException(nameof(participants));
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            Planet destinationPlanet =
                destination as Planet ?? destination?.GetParentOfType<Planet>();
            List<IMovable> strandedUnits = new List<IMovable>();
            foreach (IMovable participant in participants)
            {
                if (
                    participant == null
                    || destinationPlanet?.IsDestroyed != false
                    || !destination.CanAcceptChild(participant)
                )
                {
                    if (participant != null)
                        strandedUnits.Add(participant);
                    continue;
                }

                MoveNode(participant, destination, results);
                participant.Movement = null;
            }

            return strandedUnits;
        }

        /// <summary>
        /// Restores movement states temporarily cleared during return-group validation.
        /// </summary>
        /// <param name="interruptedMovements">The units and movement states to restore.</param>
        private void RestoreMovement(
            IReadOnlyDictionary<IMovable, MovementState> interruptedMovements
        )
        {
            foreach (KeyValuePair<IMovable, MovementState> movement in interruptedMovements)
                movement.Key.Movement = movement.Value;
        }

        /// <summary>
        /// Adds a unit to the movement group for a return destination.
        /// </summary>
        /// <param name="returnGroups">The return groups keyed by destination.</param>
        /// <param name="destination">The destination that identifies the group.</param>
        /// <param name="unit">The unit to add.</param>
        private static void AddToReturnGroup(
            IDictionary<ContainerNode, List<IMovable>> returnGroups,
            ContainerNode destination,
            IMovable unit
        )
        {
            if (!returnGroups.TryGetValue(destination, out List<IMovable> group))
            {
                group = new List<IMovable>();
                returnGroups.Add(destination, group);
            }

            group.Add(unit);
        }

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

            destination = _queries.ResolveRegisteredContainer(destination);
            if (destination == null)
                return false;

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

                // An earlier deferred order can scrap a selected unit. Only fresh spawns
                // may enter the scene without an existing registration.
                if (node.GetParent() != null || node.GetLastParent() != null)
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

            List<(UnitPlacedResult Placement, ContainerNode Destination)> placements = new();
            for (int index = 0; index < liveUnits.Count; index++)
            {
                IMovable unit = liveUnits[index];
                if (
                    unit.GetParent() == null
                    && _game.NodesByInstanceID.ContainsKey(unit.InstanceID)
                )
                    return false;
                if (unit.GetParent() == destinations[index] && unit.Movement == null)
                    continue;

                UnitPlacedResult placement = new()
                {
                    Unit = unit,
                    PreviousPlanet = unit.GetParentOfType<Planet>(),
                    Tick = _game.CurrentTick,
                };
                placements.Add((placement, destinations[index]));
            }

            // Move every selected passenger before a pending scrap can delete its transport.
            foreach (var (placement, target) in placements)
            {
                if (placement.Unit.GetParent() == null)
                    _game.AttachNode(placement.Unit, target);
                else
                    MoveNode(placement.Unit, target, results);
            }

            foreach (var (placement, _) in placements)
                if (FinishTransit(placement.Unit, results))
                    results.Add(placement);

            return true;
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
            List<IMovable> waitingForTransport = null;
            arrivals.RemoveAll(movable =>
            {
                // A saved journey may have lost its destination before observers were connected.
                if (movable is Officer && movable.GetParent() is Planet { IsDestroyed: true } lost)
                {
                    DivertInboundOfficers(lost, results);
                    if (movable.GetParent() == lost || movable.Movement?.IsComplete() != true)
                        return true;
                }

                if (GetReceivingTransportMovement(movable, movable.GetParent()) == null)
                    return false;
                (waitingForTransport ??= new()).Add(movable);
                return true;
            });
            ResolveArrivals(arrivals, results);

            if (waitingForTransport != null)
                ResolveWaitingArrivals(waitingForTransport, results);
        }

        /// <summary>
        /// Finishes journeys interrupted by a transport arriving or being removed this tick.
        /// </summary>
        /// <param name="waiting">The local batch to filter in place before resolving encounters.</param>
        /// <param name="results">Receives the arrival and encounter results.</param>
        internal void ResolveWaitingArrivals(
            List<IMovable> waiting,
            ICollection<GameResult> results
        )
        {
            waiting.RemoveAll(unit =>
                unit.Movement?.IsComplete() != true
                || !_game.NodesByInstanceID.ContainsKey(unit.InstanceID)
                || GetReceivingTransportMovement(unit, unit.GetParent()) != null
            );
            if (waiting.Count > 0)
                ResolveArrivals(waiting, results);
        }

        /// <summary>
        /// Resolves encounters and completes arrivals whose receiving transport has settled.
        /// </summary>
        /// <param name="arrivals">The settled arrivals.</param>
        /// <param name="results">The results generated by the movement phase.</param>
        private void ResolveArrivals(
            IReadOnlyList<IMovable> arrivals,
            ICollection<GameResult> results
        )
        {
            ResolvePersonnelArrivalGroups(arrivals, results);
            // A diversion can depend on a fleet arriving at a different planet this tick.
            // Settle those fleets and their arriving ships before choosing any fallback.
            foreach (IMovable movable in arrivals)
                if (movable is Fleet or CapitalShip)
                    ResolveArrival(movable, results);
            foreach (IMovable movable in arrivals)
                if (movable is not (Fleet or CapitalShip))
                    ResolveArrival(movable, results);
        }

        /// <summary>
        /// Completes a journey that remains valid after personnel encounters.
        /// </summary>
        /// <param name="movable">The unit that reached the end of its journey.</param>
        /// <param name="results">The results generated by the movement phase.</param>
        private void ResolveArrival(IMovable movable, ICollection<GameResult> results)
        {
            // A carrier scrapped earlier in this batch takes its children out of the registry.
            if (
                movable.Movement?.IsComplete() != true
                || movable.GetParent() == null
                || !_game.NodesByInstanceID.ContainsKey(movable.InstanceID)
            )
                return;

            if (movable.GetParent() is OffMapLocation offMapLocation)
            {
                MovementState movement = movable.Movement;
                movable.Movement = null;
                AddArrivalResults(
                    movable,
                    null,
                    movement.MovementGroupID,
                    results,
                    movement.SourceEventInstanceID,
                    offMapDestination: offMapLocation
                );
                return;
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
            CheckArrival(movable, destination, destinationPlanet, results);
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
        /// Returns active travel of a ship or fleet that personnel are trying to reach.
        /// </summary>
        /// <param name="unit">The unit arriving at the destination.</param>
        /// <param name="destination">The receiving scene node.</param>
        /// <returns>The transport's own or inherited movement, if applicable.</returns>
        private static MovementState GetReceivingTransportMovement(
            IMovable unit,
            ISceneNode destination
        ) =>
            unit is IMissionParticipant && destination is (Fleet or CapitalShip)
                ? ((IMovable)destination).GetTransitMovement()
                : null;

        /// <summary>
        /// Resolves one arrival encounter for each completed personnel movement group.
        /// </summary>
        /// <param name="arrivals">The units that completed transit this tick.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        private void ResolvePersonnelArrivalGroups(
            IReadOnlyList<IMovable> arrivals,
            ICollection<GameResult> results
        )
        {
            // A duel can replace or cancel another traveler's trip during this pass.
            var personnel = arrivals
                .Where(movable =>
                    IsFreePersonnel(movable)
                    && movable.GetParent() is not Mission
                    && movable.Movement?.ResolveEncounterOnArrival == true
                    && movable.Movement.IsComplete()
                )
                .Select(unit => (Unit: unit, Leg: unit.Movement))
                .ToList();
            foreach (
                var group in personnel
                    .Where(member => !string.IsNullOrEmpty(member.Leg.MovementGroupID))
                    .GroupBy(member =>
                        (
                            member.Leg.MovementGroupID,
                            Destination: member.Unit.GetParentOfType<Planet>()
                        )
                    )
            )
            {
                ResolvePersonnelEncounters(
                    group
                        .Where(member => member.Unit.Movement == member.Leg)
                        .Select(member => member.Unit)
                        .ToList(),
                    group.Key.Destination,
                    results
                );
            }

            foreach (var (movable, leg) in personnel)
            {
                if (!string.IsNullOrEmpty(leg.MovementGroupID) || movable.Movement != leg)
                    continue;
                ResolvePersonnelEncounters(
                    new[] { movable },
                    movable.GetParentOfType<Planet>(),
                    results
                );
            }
        }

        /// <summary>
        /// Resolves hostile detection against personnel crossing one planetary system.
        /// </summary>
        /// <param name="movables">The personnel crossing together.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        private void ResolvePersonnelEncounters(
            IReadOnlyList<IMovable> movables,
            Planet planet,
            ICollection<GameResult> results
        )
        {
            if (movables == null || planet == null || results == null)
                return;

            foreach (
                IGrouping<string, IMissionParticipant> group in movables
                    .OfType<IMissionParticipant>()
                    .Where(IsEligibleEncounterParticipant)
                    .GroupBy(participant => participant.GetOwnerInstanceID())
            )
            {
                if (group.First().Movement?.RecoveryLeaderInstanceID is string leaderID)
                    ResolveRecoveryArrival(group.OfType<Officer>(), leaderID, planet, results);
                else
                    ResolvePersonnelEncounterGroup(group.ToList(), planet, results);
            }
        }

        /// <summary>
        /// Returns whether personnel remain eligible for a movement encounter.
        /// </summary>
        /// <param name="participant">The participant to inspect.</param>
        /// <returns>True when the participant remains active and free.</returns>
        private static bool IsEligibleEncounterParticipant(IMissionParticipant participant)
        {
            return participant switch
            {
                Officer officer => !officer.IsKilled && !officer.IsCaptured,
                SpecialForces specialForces => specialForces.IsActive(),
                _ => false,
            };
        }

        /// <summary>
        /// Resolves detection and confrontation for one faction's personnel.
        /// </summary>
        /// <param name="participants">The personnel crossing together.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        /// <param name="location">The local area the personnel are crossing.</param>
        private void ResolvePersonnelEncounterGroup(
            IReadOnlyList<IMissionParticipant> participants,
            Planet planet,
            ICollection<GameResult> results,
            PersonnelMovementEncounterLocation location = PersonnelMovementEncounterLocation.Orbit
        )
        {
            PersonnelMovementEncounterOdds encounter = _queries.GetPersonnelEncounterOdds(
                participants,
                planet,
                location
            );
            bool detected = encounter.Detectors.Any(detector =>
                RollMovementPercent(detector.DetectionProbability)
            );
            if (!detected)
                return;

            foreach (
                IMissionParticipant participant in participants
                    .OrderBy(participant =>
                        participant is Officer { IsMain: true } ? 0
                        : participant is Officer ? 1
                        : 2
                    )
                    .ToList()
            )
            {
                if (!IsEligibleEncounterParticipant(participant))
                    continue;
                PersonnelMovementDetectorOdds detector = encounter.Detectors[
                    _movementRandom.NextInt(0, encounter.Detectors.Count)
                ];
                ResolveDetectedPersonnel(participant, detector, planet, results);
            }
        }

        /// <summary>
        /// Resolves one detected participant's confrontation.
        /// </summary>
        /// <param name="participant">The detected participant.</param>
        /// <param name="encounter">The hostile detector and calculated probabilities.</param>
        /// <param name="planet">The planetary system where the encounter occurs.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        /// <param name="recoveryLeader">The selected leader of a forced return, if any.</param>
        private void ResolveDetectedPersonnel(
            IMissionParticipant participant,
            PersonnelMovementDetectorOdds encounter,
            Planet planet,
            ICollection<GameResult> results,
            Officer recoveryLeader = null
        )
        {
            // An earlier failed diversion can wound a decoy before the next check.
            bool evaded = RollMovementPercent(
                recoveryLeader != null && participant != recoveryLeader
                    ? _queries.GetPersonnelEvasionProbability(participant, encounter.Commander)
                    : encounter.GetEvasionProbability(participant)
            );
            if (participant is SpecialForces specialForces)
            {
                if (!evaded)
                    DestroySpecialForces(specialForces, planet, results);
                return;
            }

            if (participant is not Officer officer)
                return;

            bool killed = Mission.ApplyEvasionInjury(
                officer,
                encounter.Commander ?? encounter.Detector as IGameEntity,
                planet,
                _game,
                _movementRandom,
                results
            );

            if (evaded)
            {
                ForceExperienceResult growth = _jediCommands.ApplyCaptureEvasionGrowth(officer);
                if (growth != null)
                    results.Add(growth);
            }
            if (killed)
            {
                _personnelCommands.KillOfficer(officer);
                return;
            }
            if (evaded)
            {
                return;
            }

            ISceneNode capturingUnit = encounter.Commander ?? encounter.Detector;
            MovementState interruptedMovement = officer.Movement;
            officer.Movement = null;
            if (
                !officer.TryCapture(
                    capturingUnit.GetOwnerInstanceID(),
                    _game.Config?.Captive?.EscapeAttemptInterval,
                    _game.CurrentTick,
                    _movementRandom
                )
            )
            {
                officer.Movement = interruptedMovement;
                return;
            }

            results.Add(
                new OfficerCaptureStateResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    CaptorInstanceID = capturingUnit.GetOwnerInstanceID(),
                    ParentAtCapture = officer.GetParent(),
                    CapturingUnit = capturingUnit,
                    InterceptingShip =
                        recoveryLeader == null
                            ? null
                            : capturingUnit as CapitalShip
                                ?? capturingUnit.GetParentOfType<CapitalShip>(),
                    Context = planet,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Removes special forces that failed to evade or have no return route.
        /// </summary>
        /// <param name="specialForces">The unit to remove.</param>
        /// <param name="planet">The planetary system where the unit was destroyed.</param>
        /// <param name="results">The collection receiving the destruction result.</param>
        private void DestroySpecialForces(
            SpecialForces specialForces,
            Planet planet,
            ICollection<GameResult> results
        )
        {
            string sourceEventInstanceID = specialForces.Movement?.SourceEventInstanceID;
            specialForces.Movement = null;
            _game.DeleteNode(specialForces);
            results.Add(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = specialForces,
                    Context = planet,
                    SourceEventInstanceID = sourceEventInstanceID,
                    Reason = UnitDestructionReason.Detection,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Rolls against a movement encounter percentage.
        /// </summary>
        /// <param name="probability">The percentage chance of success.</param>
        /// <returns>True when the roll succeeds.</returns>
        private bool RollMovementPercent(double probability)
        {
            return probability > 0 && _movementRandom.NextDouble() * 100 < probability;
        }

        /// <summary>
        /// Handles unit arrival at its destination.
        /// </summary>
        /// <param name="movable">The moving unit.</param>
        /// <param name="destination">The destination container.</param>
        /// <param name="destinationPlanet">The destination planet.</param>
        /// <param name="results">The results generated this tick.</param>
        private void CheckArrival(
            IMovable movable,
            ContainerNode destination,
            Planet destinationPlanet,
            ICollection<GameResult> results
        )
        {
            bool? wasBlockaded = CaptureBlockadeState(movable, destinationPlanet);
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
                if (!FinishTransit(movable, results, sourceEventInstanceID))
                    return;
                AddArrivalResults(
                    movable,
                    destinationPlanet,
                    movementGroupID,
                    results,
                    sourceEventInstanceID
                );
                return;
            }

            if (TryRejectBlockadedArrival(movable, ref destination, destinationPlanet, results))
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
                // A blockade can divert the unit from a moving carrier to a stationary one.
                MoveNode(movable, destination, results);
                if (!FinishTransit(movable, results, sourceEventInstanceID))
                    return;

                CompleteArrival(movable, destination, destinationPlanet, results);
                TransferArrivingBuildingOwnership(
                    movable,
                    destinationPlanet,
                    results,
                    sourceEventInstanceID
                );
                if (completesManufacturingDelivery)
                    CompleteManufacturingDelivery(movable);
                CaptureArrivalSnapshot(movable, destinationPlanet);
                AddArrivalResults(
                    movable,
                    destinationPlanet,
                    movementGroupID,
                    results,
                    sourceEventInstanceID,
                    completesManufacturingDelivery
                );
                AddBlockadeChangedResult(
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
        /// Returns whether a unit is free personnel eligible for a transit encounter.
        /// </summary>
        /// <param name="movable">The unit to inspect.</param>
        /// <returns>True for an active, uncaptured officer or special-forces unit.</returns>
        private static bool IsFreePersonnel(IMovable movable)
        {
            return movable switch
            {
                Officer officer => !officer.IsKilled && !officer.IsCaptured,
                SpecialForces specialForces => specialForces.IsActive(),
                _ => false,
            };
        }

        /// <summary>
        /// Resolves pending losses before the arrival can change orbital control or deploy units.
        /// </summary>
        /// <param name="unit">The unit finishing its own journey or being placed locally.</param>
        /// <param name="results">Receives maintenance losses and location changes.</param>
        /// <param name="sourceEventInstanceID">The scripted order responsible for this arrival.</param>
        /// <returns>True if the unit or fleet remains in play.</returns>
        private bool FinishTransit(
            IMovable unit,
            ICollection<GameResult> results,
            string sourceEventInstanceID = null
        )
        {
            if (
                unit.GetParent() is not IMovable transport
                || transport.GetTransitMovement() == null
            )
                _maintenance.CompletePendingAutoscraps(unit, results, sourceEventInstanceID);
            unit.Movement = null;
            return unit.GetParent() != null;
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
            string movableOwner = MovementQueries.GetMovementControlOwner(movable);
            bool ownershipChanged = destinationOwner != movableOwner;
            if (movable is Starfighter starfighter)
            {
                return MovementQueries.HasStarfighterOwnerConflict(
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
                && !MovementQueries.CanEnterHostileOrbit(movable, destination);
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
        /// Diverts or destroys an arriving unit when an opposing fleet blockades its destination.
        /// </summary>
        /// <param name="movable">The unit completing transit.</param>
        /// <param name="destination">The destination container, updated to a friendly local carrier when available.</param>
        /// <param name="destinationPlanet">The planet receiving the unit.</param>
        /// <param name="results">The collection receiving the diversion or destruction result.</param>
        /// <returns>True when the unit was diverted or destroyed; otherwise false.</returns>
        private bool TryRejectBlockadedArrival(
            IMovable movable,
            ref ContainerNode destination,
            Planet destinationPlanet,
            ICollection<GameResult> results
        )
        {
            if (
                movable
                is not (
                    Building
                    or Starfighter
                    or Regiment
                    or SpecialForces { ManufacturingStatus: ManufacturingStatus.Delivering }
                )
            )
                return false;

            string movableOwner = MovementQueries.GetMovementControlOwner(movable);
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

            ContainerNode fallback = movable switch
            {
                Building
                {
                    BuildingType: BuildingType.Headquarters,
                    ManufacturingStatus: ManufacturingStatus.Complete,
                } headquarters => _queries.FindHeadquartersDiversion(
                    headquarters,
                    destinationPlanet
                ),
                Building => null,
                Starfighter or Regiment => _queries.FindInboundDiversion(
                    movable,
                    destinationPlanet
                ),
                _ => _queries
                    .FindSafeRelocationDestinations(movable, destinationPlanet)
                    .FirstOrDefault(),
            };
            Planet fallbackPlanet = fallback as Planet ?? fallback?.GetParentOfType<Planet>();
            if (fallback != null && fallbackPlanet != null)
            {
                if (ReferenceEquals(fallback, destination))
                    return false;
                if (ReferenceEquals(fallbackPlanet, destinationPlanet))
                {
                    destination = fallback;
                    return false;
                }

                RedirectMovement(movable, fallback, results);
                GameLogger.Log(
                    $"{movable.GetDisplayName()} diverted from blockaded {destinationPlanet.GetDisplayName()} to {fallback.GetDisplayName()}."
                );
                return true;
            }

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
            ICollection<GameResult> results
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
            // A diverted regiment may have had no friendly base left when it was rerouted.
            ClaimUncolonizedDestinationFromRegiment(movable, destination, results);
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

            string arrivingOwner = MovementQueries.GetMovementControlOwner(movable);
            if (!string.IsNullOrEmpty(arrivingOwner))
                destinationPlanet.AddVisitor(arrivingOwner);

            AddPlanetGarrisonChangedResults(results, movable, destinationPlanet);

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
        private void AdvanceFleetWaypointRoute(Fleet fleet, List<GameResult> results)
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

                bool accepted = TryExecuteMoveGroup(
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
        private static bool HasPendingCapitalShipsAtCurrentWaypoint(Fleet fleet)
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
                _fogOfWar.ObservePlanet(faction, destinationPlanet);
        }

        /// <summary>
        /// Adds the standard arrival results for a unit.
        /// </summary>
        /// <param name="movable">The arriving unit.</param>
        /// <param name="destinationPlanet">The destination planet.</param>
        /// <param name="movementGroupID">The movement order id that produced the arrival.</param>
        /// <param name="results">The results generated this tick.</param>
        /// <param name="sourceEventInstanceID">The event that requested the movement, if any.</param>
        /// <param name="completedManufacturingDelivery">Whether the arrival completed a manufactured delivery.</param>
        /// <param name="offMapDestination">The off-map endpoint of the trip, when applicable.</param>
        private void AddArrivalResults(
            IMovable movable,
            Planet destinationPlanet,
            string movementGroupID,
            ICollection<GameResult> results,
            string sourceEventInstanceID = null,
            bool completedManufacturingDelivery = false,
            OffMapLocation offMapDestination = null
        )
        {
            results.Add(
                new GameObjectEnrouteActiveResult
                {
                    GameObject = movable,
                    IsActive = false,
                    Tick = _game.CurrentTick,
                }
            );
            results.Add(
                new UnitArrivedResult
                {
                    Unit = movable,
                    Destination = destinationPlanet,
                    OffMapDestination = offMapDestination,
                    MovementGroupID = movementGroupID,
                    SourceEventInstanceID = sourceEventInstanceID,
                    Tick = _game.CurrentTick,
                }
            );
            if (completedManufacturingDelivery)
            {
                results.Add(
                    new GameObjectDeployedResult { GameObject = movable, Tick = _game.CurrentTick }
                );
            }
        }

        /// <summary>
        /// Marks a manufactured item as complete after its initial delivery finishes.
        /// </summary>
        /// <param name="movable">The delivered unit.</param>
        /// <param name="results">
        /// The collection receiving deployment when the enclosing manufacturing or arrival operation
        /// does not publish it separately.
        /// </param>
        private void CompleteManufacturingDelivery(
            IMovable movable,
            ICollection<GameResult> results = null
        )
        {
            if (
                movable is IManufacturable
                {
                    ManufacturingStatus: ManufacturingStatus.Delivering
                } manufacturable
            )
            {
                manufacturable.ManufacturingStatus = ManufacturingStatus.Complete;
                results?.Add(
                    new GameObjectDeployedResult { GameObject = movable, Tick = _game.CurrentTick }
                );
            }
        }

        /// <summary>
        /// Moves a unit to the nearest planet owned by its faction that accepts it.
        /// </summary>
        /// <param name="unit">The unit to evacuate.</param>
        /// <param name="leaveOriginPlanet">Whether destinations at the current planet are excluded.</param>
        internal void EvacuateToNearestFriendlyPlanet(IMovable unit, bool leaveOriginPlanet = false)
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

            string ownerID = MovementQueries.GetMovementControlOwner(unit);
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
                    MoveNode(inactiveFleet, rebasePlanet, results);
                    results.Add(
                        new UnitPlacedResult
                        {
                            Unit = inactiveFleet,
                            PreviousPlanet = currentPlanet,
                            Tick = _game.CurrentTick,
                        }
                    );
                    RetargetInTransitJoiners(inactiveFleet, currentPlanet, rebasePlanet);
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
                    return ExecuteAcceptedMove(
                        unit,
                        fallback,
                        results,
                        out _,
                        _game.GenerateRuntimeIdentifier(),
                        opposingBlockadeAtDeparture: opposingBlockadeAtDeparture
                    );

                if (
                    ExecuteMove(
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
        )
        {
            Lazy<List<Planet>> planets = new(_game.GetSceneNodesByType<Planet>);
            foreach (
                IGrouping<string, Officer> group in officers.GroupBy(officer =>
                    officer.OwnerInstanceID
                )
            )
            {
                // Free officers on the same surface have identical routes and no berth limit.
                List<Officer> party = group.ToList();
                Officer leader = SelectRecoveryLeader(party);
                ContainerNode destination = FindRefuge();
                foreach (Officer officer in party)
                    ResignRelocatedOfficer(officer, origin, results);

                if (destination != null && occupier != null)
                    ResolveCheckpoint(PersonnelMovementEncounterLocation.Surface);
                if (
                    destination != null
                    && MovementQueries.RequireDestinationPlanet(destination) != origin
                )
                    ResolveCheckpoint(PersonnelMovementEncounterLocation.Orbit);
                if (party.Count == 0)
                    continue;

                if (destination == null)
                {
                    Faction captor = _queries.FindStrandedCaptor(occupier?.InstanceID, party[0]);
                    if (captor == null)
                        continue;

                    ContainerNode custody = null;
                    foreach (Officer officer in party)
                    {
                        CaptureStrandedOfficer(officer, origin, captor, results, captureTick: tick);
                        if (!officer.IsCaptured || occupier != null)
                            continue;
                        custody ??= FindCustodyDestination(officer, captor, origin, planets.Value);
                        TransferStrandedPrisoner(officer, origin, custody, results);
                    }
                    continue;
                }

                int transitTicks = CalculateGroupTransitTicks(
                    party,
                    Enumerable.Repeat(destination, party.Count).ToArray()
                );
                string groupID = _game.GenerateRuntimeIdentifier();
                foreach (Officer officer in party)
                {
                    ExecuteReturnMove(officer, destination, results, groupID, transitTicks);
                    if (officer.Movement != null)
                        officer.Movement.RecoveryLeaderInstanceID = leader.InstanceID;
                }

                ContainerNode FindRefuge() =>
                    MovementQueries.FindRecoveryShip(origin, group.Key)
                    ?? _queries.FindRemoteOfficerRecovery(
                        group.Key,
                        origin,
                        planets.Value,
                        party[0]
                    );

                void ResolveCheckpoint(PersonnelMovementEncounterLocation location)
                {
                    ResolveRecoveryEncounter(party, leader, origin, location, results);
                    party.RemoveAll(officer =>
                        !CanFaceRecoveryEncounter(officer)
                        || officer.OwnerInstanceID != group.Key
                        || officer.GetParent() != origin
                        || officer.Movement != null
                    );
                    if (party.Count == 0)
                    {
                        destination = null;
                        return;
                    }

                    if (!party.Contains(leader))
                        leader = SelectRecoveryLeader(party);
                    // Duel actions can transfer or destroy the selected refuge.
                    destination =
                        _queries.ResolvePersonnelGroupDestination(party, destination)
                        ?? FindRefuge();
                }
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
        /// <param name="captureTick">The tick of a previously reported loss of control, if applicable.</param>
        private void CaptureStrandedOfficer(
            Officer officer,
            Planet planet,
            Faction occupier,
            ICollection<GameResult> results,
            bool applyInjury = true,
            int? captureTick = null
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
                captureTick ?? _game.CurrentTick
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
                    RestoreMovement(movements);
                }
                if (!accepted)
                    continue;

                int transitTicks = CalculateGroupTransitTicks(units, destinations);
                string groupID = _game.GenerateRuntimeIdentifier();
                List<IMovable> evacuated = new();
                for (int index = 0; index < units.Count; index++)
                {
                    if (
                        ExecuteAcceptedMove(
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
                    MoveNode(node, destination, _pendingResults);
                else if (MovementQueries.CanTravelBetweenPlanets(unit))
                    EvacuateToNearestFriendlyPlanet(unit);
            }
        }

        /// <summary>
        /// Redirects a unit when its destination is unavailable.
        /// </summary>
        /// <param name="movable">The unit whose arrival was rejected.</param>
        /// <param name="rejectedDestination">The planet that refused the unit.</param>
        private void HandleArrivalRejection(IMovable movable, Planet rejectedDestination)
        {
            string ownerID = MovementQueries.GetMovementControlOwner(movable);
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
                ExecuteMove(movable, fallback, _pendingResults, out _);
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

        /// <summary>
        /// Reparents the unit to the destination and starts visual transit.
        /// </summary>
        /// <param name="unit">The unit to move.</param>
        /// <param name="destination">The target container to reparent into.</param>
        /// <param name="results">The collection receiving movement results.</param>
        /// <param name="rejectionReason">The reason the destination was rejected, or null when accepted.</param>
        /// <param name="movementGroupID">The shared movement order id for grouped moves.</param>
        /// <param name="sourceEventInstanceID">The event that requested the movement, if any.</param>
        /// <param name="transitTicksOverride">The common group duration, when applicable.</param>
        /// <param name="opposingBlockadeAtDeparture">
        /// Whether the unit faced an opposing blockade before a preceding state transition, or
        /// null to inspect the current planet state.
        /// </param>
        /// <param name="forceInterplanetaryTravel">Whether this mechanic supplies transportation.</param>
        /// <returns>True when the movement order was accepted; otherwise false.</returns>
        private bool ExecuteMove(
            IMovable unit,
            ContainerNode destination,
            ICollection<GameResult> results,
            out string rejectionReason,
            string movementGroupID = null,
            string sourceEventInstanceID = null,
            int? transitTicksOverride = null,
            bool? opposingBlockadeAtDeparture = null,
            bool forceInterplanetaryTravel = false
        )
        {
            movementGroupID ??= _game.GenerateRuntimeIdentifier();
            destination = _queries.ResolveLiveContainer(destination);

            if (
                !_queries.TryResolveAcceptedDestination(
                    unit,
                    destination,
                    out ContainerNode resolvedDestination,
                    out rejectionReason,
                    forceInterplanetaryTravel
                )
            )
                return false;

            return ExecuteAcceptedMove(
                unit,
                resolvedDestination,
                results,
                out rejectionReason,
                movementGroupID,
                sourceEventInstanceID,
                transitTicksOverride,
                opposingBlockadeAtDeparture: opposingBlockadeAtDeparture
            );
        }

        /// <summary>
        /// Starts return travel that resolves its personnel encounter on arrival.
        /// </summary>
        /// <param name="unit">The unit to move.</param>
        /// <param name="destination">The requested destination.</param>
        /// <param name="results">The collection receiving movement results.</param>
        /// <param name="movementGroupID">The shared movement group identifier.</param>
        /// <param name="transitTicks">The common movement-group duration.</param>
        /// <returns>True when the validated movement starts.</returns>
        private bool ExecuteReturnMove(
            IMovable unit,
            ContainerNode destination,
            ICollection<GameResult> results,
            string movementGroupID,
            int transitTicks
        )
        {
            destination = _queries.ResolveLiveContainer(destination);
            if (
                !_queries.TryResolveAcceptedDestination(
                    unit,
                    destination,
                    out ContainerNode resolvedDestination,
                    out _
                )
            )
                return false;

            bool accepted = ExecuteAcceptedMove(
                unit,
                resolvedDestination,
                results,
                out string rejectionReason,
                movementGroupID,
                transitTicksOverride: transitTicks,
                resolveEncounterOnArrival: true
            );
            if (!accepted && rejectionReason != null)
                GameLogger.Warning($"RequestMove rejected: {rejectionReason}");
            return accepted;
        }

        /// <summary>
        /// Executes a move whose destination and capacity have already been validated.
        /// </summary>
        /// <param name="unit">The unit receiving the movement order.</param>
        /// <param name="destination">The accepted destination.</param>
        /// <param name="results">The collection receiving movement results.</param>
        /// <param name="rejectionReason">The reason execution cannot start, or null when accepted.</param>
        /// <param name="movementGroupID">The shared movement order identifier.</param>
        /// <param name="sourceEventInstanceID">The event that requested the movement, if any.</param>
        /// <param name="transitTicksOverride">The common group duration, when applicable.</param>
        /// <param name="opposingBlockadeAtDeparture">
        /// Whether the unit faced an opposing blockade before a preceding state transition, or
        /// null to inspect the current planet state.
        /// </param>
        /// <param name="resolveEncounterOnArrival">Whether personnel resolve a hostile encounter at arrival.</param>
        /// <param name="scriptedDeparture">The officers' shared departure planet, when supplied by a script.</param>
        /// <returns>True when the movement order was accepted; otherwise false.</returns>
        private bool ExecuteAcceptedMove(
            IMovable unit,
            ContainerNode destination,
            ICollection<GameResult> results,
            out string rejectionReason,
            string movementGroupID,
            string sourceEventInstanceID = null,
            int? transitTicksOverride = null,
            bool? opposingBlockadeAtDeparture = null,
            bool resolveEncounterOnArrival = false,
            Planet scriptedDeparture = null
        )
        {
            rejectionReason = null;
            Planet destinationPlanet = MovementQueries.RequireDestinationPlanet(destination);

            Planet originPlanet = unit.GetParentOfType<Planet>();
            if (originPlanet == null)
            {
                rejectionReason =
                    $"{unit.GetDisplayName()} is not at a planet location and cannot move.";
                return false;
            }

            bool? wasBlockaded = CaptureBlockadeState(unit, originPlanet);

            EvacuationLossesResult evacuationLoss = _evacuationLosses.Resolve(
                unit,
                originPlanet,
                opposingBlockadeAtDeparture
            );
            if (evacuationLoss != null)
            {
                results.Add(evacuationLoss);
                AddPlanetGarrisonChangedResults(results, unit, originPlanet);
                AddBlockadeChangedResult(originPlanet, wasBlockaded, results);
                return true;
            }

            Planet departurePlanet = scriptedDeparture ?? originPlanet;
            Point originPosition =
                scriptedDeparture?.GetPosition()
                ?? unit.Movement?.CurrentPosition
                ?? originPlanet.GetPosition();
            int transitTicks =
                transitTicksOverride
                ?? _queries.CalculateTransitTicks(
                    unit,
                    originPosition,
                    departurePlanet,
                    destinationPlanet
                );
            MovementState receivingMovement = GetReceivingTransportMovement(unit, destination);
            if (receivingMovement != null)
                transitTicks = Math.Max(transitTicks, receivingMovement.TicksRemaining());

            if (
                unit.GetParent() == destination
                && (scriptedDeparture == null || scriptedDeparture == destinationPlanet)
            )
            {
                bool endedTransit = unit.Movement != null;
                if (!FinishTransit(unit, results, sourceEventInstanceID))
                    return true;
                CompleteManufacturingDelivery(unit, results);
                if (!string.IsNullOrWhiteSpace(sourceEventInstanceID))
                    AddArrivalResults(
                        unit,
                        destinationPlanet,
                        movementGroupID,
                        results,
                        sourceEventInstanceID
                    );
                else if (endedTransit)
                    results.Add(new UnitPlacedResult { Unit = unit, Tick = _game.CurrentTick });
                AddBlockadeChangedResult(originPlanet, wasBlockaded, results);
                return true;
            }

            if (destinationPlanet == departurePlanet && receivingMovement == null)
            {
                MoveNode(unit, destination, results);
                if (!FinishTransit(unit, results, sourceEventInstanceID))
                    return true;
                ClaimUncolonizedDestinationFromRegiment(unit, destination, results);
                CompleteManufacturingDelivery(unit, results);
                AddPlanetGarrisonChangedResults(results, unit, originPlanet);
                if (!string.IsNullOrWhiteSpace(sourceEventInstanceID))
                    AddArrivalResults(
                        unit,
                        destinationPlanet,
                        movementGroupID,
                        results,
                        sourceEventInstanceID
                    );
                else
                    results.Add(new UnitPlacedResult { Unit = unit, Tick = _game.CurrentTick });
                AddBlockadeChangedResult(originPlanet, wasBlockaded, results);
                return true;
            }

            string previousLocationID =
                scriptedDeparture?.InstanceID
                ?? unit.Movement?.PreviousLocationInstanceID
                ?? unit.ParentInstanceID;
            MoveNode(unit, destination, results);
            ClaimUncolonizedDestinationFromRegiment(unit, destination, results);

            unit.Movement = new MovementState(
                new MovementLeg(transitTicks, originPosition, destinationPlanet.InstanceID),
                previousLocationID,
                movementGroupID,
                sourceEventInstanceID,
                resolveEncounterOnArrival
            );

            AddPlanetGarrisonChangedResults(results, unit, originPlanet);

            if (unit is Fleet or CapitalShip)
                RetargetInTransitJoiners(unit, originPlanet, destinationPlanet);

            results.Add(
                new GameObjectEnrouteResult
                {
                    GameObject = unit,
                    PreviousPlanet = departurePlanet,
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

            GameLogger.Log(
                $"{unit.GetDisplayName()} ordered to move to {destination.GetDisplayName()} (ETA: {transitTicks} ticks)"
            );
            AddBlockadeChangedResult(originPlanet, wasBlockaded, results);
            return true;
        }

        /// <summary>
        /// Captures blockade state only for units whose orbital readiness can change it.
        /// </summary>
        /// <param name="unit">The unit about to change movement or containment.</param>
        /// <param name="planet">The affected planet.</param>
        /// <returns>The current blockade state, or null when the unit cannot affect it.</returns>
        private bool? CaptureBlockadeState(IMovable unit, Planet planet)
        {
            return unit is Fleet or CapitalShip or Starfighter
                ? (planet == null ? (bool?)null : BlockadeQueries.IsBlockaded(_game, planet))
                : null;
        }

        /// <summary>
        /// Records a blockade transition after a relevant movement mutation.
        /// </summary>
        /// <param name="planet">The affected planet.</param>
        /// <param name="wasBlockaded">The blockade state captured before the mutation.</param>
        /// <param name="results">The result collection receiving the transition.</param>
        /// <param name="sourceEventInstanceID">The event that sent the arriving unit, if any.</param>
        private void AddBlockadeChangedResult(
            Planet planet,
            bool? wasBlockaded,
            ICollection<GameResult> results,
            string sourceEventInstanceID = null
        )
        {
            if (!wasBlockaded.HasValue)
                return;

            BlockadeChangedResult result = _blockadeTransitionResolver.Resolve(
                planet,
                wasBlockaded.Value
            );
            if (result != null)
            {
                result.SourceEventInstanceID = sourceEventInstanceID;
                results.Add(result);
            }
        }

        /// <summary>
        /// Retargets inbound journeys when their receiving ship or fleet relocates, keeping personnel with the transport.
        /// </summary>
        /// <param name="transport">The relocating ship or fleet receiving the inbound units.</param>
        /// <param name="previousDestination">The transport's planet before relocation.</param>
        /// <param name="destinationPlanet">The transport's new destination planet.</param>
        internal void RetargetInTransitJoiners(
            IMovable transport,
            Planet previousDestination,
            Planet destinationPlanet
        )
        {
            int earliestArrivalTicks = transport.Movement?.TicksRemaining() ?? 0;
            foreach (
                IReadOnlyList<IMovable> group in _queries.GetInTransitJoinerGroups(
                    (ContainerNode)transport
                )
            )
                RetargetMovementGroup(
                    group,
                    previousDestination,
                    destinationPlanet,
                    earliestArrivalTicks
                );
        }

        /// <summary>
        /// Updates a movement group's routes while preserving unfinished travel and one common arrival time.
        /// </summary>
        /// <param name="movables">The moving units to retarget together.</param>
        /// <param name="previousDestination">The receiving transport's planet before relocation.</param>
        /// <param name="destinationPlanet">The new destination planet.</param>
        /// <param name="earliestArrivalTicks">The remaining transport journey that personnel must wait for.</param>
        private void RetargetMovementGroup(
            IReadOnlyList<IMovable> movables,
            Planet previousDestination,
            Planet destinationPlanet,
            int earliestArrivalTicks
        )
        {
            int transitTicks = _queries.CalculateRetargetedGroupTransitTicks(
                movables,
                destinationPlanet,
                previousDestination
            );
            if (movables.Any(movable => movable is IMissionParticipant))
                transitTicks = Math.Max(earliestArrivalTicks, transitTicks);
            foreach (IMovable movable in movables)
                RedirectTransit(movable, previousDestination, destinationPlanet, transitTicks);
        }

        /// <summary>
        /// Replaces only the onward leg of an active journey, retaining its current clock and context.
        /// </summary>
        /// <param name="unit">The traveling unit.</param>
        /// <param name="previousDestination">The assigned planet before its receiving container changed.</param>
        /// <param name="destination">The final destination planet.</param>
        /// <param name="totalTransitTicks">The coordinated remaining duration, when traveling in a group.</param>
        private void RedirectTransit(
            IMovable unit,
            Planet previousDestination,
            Planet destination,
            int? totalTransitTicks = null
        )
        {
            MovementState movement = unit.Movement;
            Planet legDestination = _queries.GetTransitLegDestination(
                movement,
                previousDestination
            );
            Point endpoint = movement.NextLeg?.OriginPosition ?? legDestination.GetPosition();
            int onwardTicks =
                totalTransitTicks.HasValue
                    ? totalTransitTicks.Value
                        - Math.Max(0, movement.TransitTicks - movement.TicksElapsed)
                : endpoint == destination.GetPosition() ? 0
                : _queries.CalculateTransitTicks(unit, endpoint, legDestination, destination);
            movement.Redirect(
                new MovementLeg(onwardTicks, endpoint, destination.InstanceID),
                legDestination.InstanceID,
                movement.PreviousLocationInstanceID
            );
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
                ApplyManufacturingDestination(product, destination, resolved[index]);
            }

            foreach (IManufacturable item in retained)
                item.RecordManufacturingDestination(destination);

            foreach (Fleet source in sourceFleets)
                if (!source.GetChildren<CapitalShip>(includeDisabled: true).Any())
                    _fleetSystem.RemoveEmptyFleet(source);
            return true;
        }

        /// <summary>
        /// Changes the destination of an item that is still under construction.
        /// </summary>
        /// <param name="unit">The item being manufactured.</param>
        /// <param name="destination">The requested destination.</param>
        /// <param name="rejectionReason">The reason the delivery destination is rejected, or null when accepted.</param>
        /// <returns>True when the destination change was accepted.</returns>
        private bool TryRetargetManufacturingDestination(
            IMovable unit,
            ContainerNode destination,
            out string rejectionReason
        )
        {
            if (
                !_queries.TryResolveAcceptedDestination(
                    unit,
                    destination,
                    out ContainerNode resolvedDestination,
                    out rejectionReason
                )
            )
                return false;

            ApplyManufacturingDestination(unit, destination, resolvedDestination);
            return true;
        }

        /// <summary>
        /// Reparents an under-construction unit to its accepted delivery destination.
        /// </summary>
        /// <param name="unit">The unit being manufactured.</param>
        /// <param name="destination">The selected delivery destination.</param>
        /// <param name="resolvedDestination">The accepted delivery destination.</param>
        private void ApplyManufacturingDestination(
            IMovable unit,
            ContainerNode destination,
            ContainerNode resolvedDestination
        )
        {
            MoveNode(unit, resolvedDestination, _pendingResults);
            if (unit is IManufacturable item)
                item.RecordManufacturingDestination(destination);
        }

        /// <summary>
        /// Reparents a node and resigns officers whose command target changed.
        /// </summary>
        /// <param name="node">The node to reparent.</param>
        /// <param name="destination">The new parent.</param>
        /// <param name="results">The result collection receiving command changes.</param>
        private void MoveNode(
            ISceneNode node,
            ContainerNode destination,
            ICollection<GameResult> results
        )
        {
            IReadOnlyDictionary<Officer, ISceneNode> previousCommandTargets =
                CaptureRelocatedCommandTargets(node);
            _game.MoveNode(node, destination);
            ReconcileRelocatedCommandRanks(previousCommandTargets, results);
        }

        /// <summary>
        /// Captures the command target of every ranked officer relocated with a scene node.
        /// </summary>
        /// <param name="movedNode">The officer or container about to be relocated.</param>
        /// <returns>The ranked officers and their command targets before relocation.</returns>
        private static IReadOnlyDictionary<Officer, ISceneNode> CaptureRelocatedCommandTargets(
            ISceneNode movedNode
        )
        {
            if (movedNode == null)
                return new Dictionary<Officer, ISceneNode>();

            IEnumerable<Officer> officers =
                movedNode is Officer officer ? new[] { officer }
                : movedNode is ContainerNode container
                    ? container.GetChildren<Officer>(recursive: true)
                : Enumerable.Empty<Officer>();

            return officers
                .Where(candidate => candidate.CurrentRank != OfficerRank.None)
                .ToDictionary(candidate => candidate, GetCommandTargetFromHierarchy);
        }

        /// <summary>
        /// Resigns relocated officers whose fleet or planetary command changed.
        /// </summary>
        /// <param name="previousCommandTargets">The command targets captured before relocation.</param>
        /// <param name="results">The movement results receiving command changes.</param>
        private void ReconcileRelocatedCommandRanks(
            IReadOnlyDictionary<Officer, ISceneNode> previousCommandTargets,
            ICollection<GameResult> results
        )
        {
            foreach (KeyValuePair<Officer, ISceneNode> command in previousCommandTargets)
            {
                Officer officer = command.Key;
                if (
                    officer.CurrentRank == OfficerRank.None
                    || ReferenceEquals(command.Value, GetCommandTargetFromHierarchy(officer))
                )
                    continue;

                ResignRelocatedOfficer(
                    officer,
                    command.Value ?? GetCommandTargetFromHierarchy(officer),
                    results
                );
            }
        }

        /// <summary>
        /// Finds the fleet or planetary system represented by an officer's hierarchy.
        /// </summary>
        /// <param name="officer">The officer to inspect.</param>
        /// <returns>The containing fleet or planet, or null while assigned to a mission.</returns>
        private static ISceneNode GetCommandTargetFromHierarchy(Officer officer)
        {
            if (officer?.IsOnMission() != false)
                return null;

            return officer.GetParentOfType<Fleet>()
                ?? (ISceneNode)officer.GetParentOfType<Planet>();
        }

        /// <summary>
        /// Clears a relocated officer's post and records both command notifications.
        /// </summary>
        /// <param name="officer">The relocated officer.</param>
        /// <param name="previousCommandTarget">The command associated with the resignation.</param>
        /// <param name="results">The movement results receiving the resignation.</param>
        internal void ResignRelocatedOfficer(
            Officer officer,
            ISceneNode previousCommandTarget,
            ICollection<GameResult> results
        )
        {
            PersonnelCommands.RelieveCommand(
                officer,
                _game.CurrentTick,
                results,
                previousCommandTarget
            );
        }

        /// <summary>
        /// Claims an uncolonized destination when a regiment becomes its only owner presence.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="destination">The unit's direct destination.</param>
        /// <param name="results">The collection receiving ownership results.</param>
        private void ClaimUncolonizedDestinationFromRegiment(
            IMovable unit,
            ContainerNode destination,
            ICollection<GameResult> results
        )
        {
            if (unit is not Regiment regiment || destination is not Planet destinationPlanet)
                return;

            if (destinationPlanet.IsColonized)
                return;

            if (!string.IsNullOrEmpty(destinationPlanet.GetOwnerInstanceID()))
                return;

            string ownerInstanceId = regiment.GetOwnerInstanceID();
            if (string.IsNullOrEmpty(ownerInstanceId))
                return;

            Faction faction = _game.GetFactionByOwnerInstanceID(ownerInstanceId);
            if (faction == null)
                return;

            List<string> blockadedFactionInstanceIDs = _game
                .GetFactions()
                .Where(candidate =>
                    BlockadeQueries.IsBlockadedFor(_game, destinationPlanet, candidate.InstanceID)
                )
                .Select(candidate => candidate.InstanceID)
                .ToList();
            _game.ChangeOwnership(destinationPlanet, ownerInstanceId);
            destinationPlanet.PopularSupport.Clear();

            results.Add(
                new PlanetOwnershipChangedResult
                {
                    Planet = destinationPlanet,
                    PreviousOwner = null,
                    NewOwner = faction,
                    Tick = _game.CurrentTick,
                    BlockadedFactionInstanceIDs = blockadedFactionInstanceIDs,
                    HeadquartersAtChange = HeadquartersQueries.GetHeadquartersAtChange(
                        destinationPlanet
                    ),
                }
            );
        }

        /// <summary>
        /// Records each planet where the active regiment garrison changed.
        /// </summary>
        /// <param name="results">The collection receiving garrison results.</param>
        /// <param name="unit">The moved unit.</param>
        /// <param name="planets">The planets whose regiment presence may have changed.</param>
        private void AddPlanetGarrisonChangedResults(
            ICollection<GameResult> results,
            IMovable unit,
            params Planet[] planets
        )
        {
            if (results == null || unit is not Regiment)
                return;

            foreach (Planet planet in planets.Where(planet => planet != null).Distinct())
            {
                results.Add(
                    new PlanetGarrisonChangedResult { Planet = planet, Tick = _game.CurrentTick }
                );
            }
        }
    }
}
