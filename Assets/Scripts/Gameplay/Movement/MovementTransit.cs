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

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Executes validated moves, group transit and changes to unit locations.
    /// </summary>
    internal sealed class MovementTransit
    {
        internal const int OffMapTransitTicks = 1;

        private readonly GameRoot _game;
        private readonly MovementQueries _queries;
        private readonly EvacuationLossResolver _evacuationLosses;
        private readonly BlockadeTransitionResolver _blockadeTransitionResolver;
        private readonly List<GameResult> _pendingResults;

        /// <summary>
        /// Creates the service for this campaign.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="queries">The movement eligibility and route queries.</param>
        /// <param name="evacuationLosses">Resolves losses when units leave a blockade.</param>
        /// <param name="blockadeTransitionResolver">Reports changes to planetary blockades.</param>
        /// <param name="pendingResults">The movement results awaiting delivery.</param>
        internal MovementTransit(
            GameRoot game,
            MovementQueries queries,
            EvacuationLossResolver evacuationLosses,
            BlockadeTransitionResolver blockadeTransitionResolver,
            List<GameResult> pendingResults
        )
        {
            _game = game;
            _queries = queries;
            _evacuationLosses = evacuationLosses;
            _blockadeTransitionResolver = blockadeTransitionResolver;
            _pendingResults = pendingResults;
        }

        /// <summary>
        /// Returns active travel of a ship or fleet that personnel are trying to reach.
        /// </summary>
        /// <param name="unit">The unit arriving at the destination.</param>
        /// <param name="destination">The receiving scene node.</param>
        /// <returns>The transport's own or inherited movement, if applicable.</returns>
        internal static MovementState GetReceivingTransportMovement(
            IMovable unit,
            ISceneNode destination
        ) =>
            unit is IMissionParticipant && destination is (Fleet or CapitalShip)
                ? ((IMovable)destination).GetTransitMovement()
                : null;

        /// <summary>
        /// Adds the standard arrival results for a unit.
        /// </summary>
        /// <param name="movable">The arriving unit.</param>
        /// <param name="destinationPlanet">The destination planet.</param>
        /// <param name="movementGroupID">The movement order id that produced the arrival.</param>
        /// <param name="results">The results generated this tick.</param>
        /// <param name="sourceEventInstanceID">The event that requested the movement, if any.</param>
        /// <param name="completedManufacturingDelivery">Whether the arrival completed a manufactured delivery.</param>
        /// <param name="arrivedFleet">The fleet whose presence is established by the arrival.</param>
        /// <param name="offMapDestination">The off-map endpoint of the trip, when applicable.</param>
        internal void AddArrivalResults(
            IMovable movable,
            Planet destinationPlanet,
            string movementGroupID,
            ICollection<GameResult> results,
            string sourceEventInstanceID = null,
            bool completedManufacturingDelivery = false,
            Fleet arrivedFleet = null,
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
                    ArrivedFleet = arrivedFleet,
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
        internal void CompleteManufacturingDelivery(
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
        /// Executes a movement group and clears any existing fleet waypoint routes.
        /// </summary>
        /// <param name="units">The movable units in execution order.</param>
        /// <param name="destination">The shared destination.</param>
        /// <param name="results">The collection receiving movement results.</param>
        /// <param name="rejectionReason">The reason validation rejected the order, or null when accepted.</param>
        /// <param name="sourceEventInstanceID">The event that requested the movement, if any.</param>
        /// <param name="scriptedDeparture">The officers' shared departure planet, when supplied by a script.</param>
        /// <returns>True when the movement group was accepted.</returns>
        internal bool TryExecuteMoveGroupClearingWaypoints(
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
        internal bool TryExecuteMoveGroup(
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
                if (MovementRules.IsManufacturingDestinationChange(unit))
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
        internal int CalculateGroupTransitTicks(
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
                    MovementRules.IsManufacturingDestinationChange(unit)
                    || (scriptedDeparture == null && ReferenceEquals(unit.GetParent(), destination))
                )
                    continue;

                Planet originPlanet = scriptedDeparture ?? unit.GetParentOfType<Planet>();
                Planet destinationPlanet = MovementRules.RequireDestinationPlanet(destination);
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
        /// Restores movement states temporarily cleared during return-group validation.
        /// </summary>
        /// <param name="interruptedMovements">The units and movement states to restore.</param>
        internal static void RestoreMovement(
            IReadOnlyDictionary<IMovable, MovementState> interruptedMovements
        )
        {
            foreach (KeyValuePair<IMovable, MovementState> movement in interruptedMovements)
                movement.Key.Movement = movement.Value;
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
        internal bool ExecuteMove(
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
        internal bool ExecuteReturnMove(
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
        internal bool ExecuteAcceptedMove(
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
            Planet destinationPlanet = MovementRules.RequireDestinationPlanet(destination);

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
                unit.Movement = null;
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
                ClaimUncolonizedDestinationFromRegiment(unit, destination, results);
                unit.Movement = null;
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
        internal bool? CaptureBlockadeState(IMovable unit, Planet planet)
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
        internal void AddBlockadeChangedResult(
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
        internal void RetargetMovementGroup(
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
        internal void RedirectTransit(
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
        /// Changes the destination of an item that is still under construction.
        /// </summary>
        /// <param name="unit">The item being manufactured.</param>
        /// <param name="destination">The requested destination.</param>
        /// <param name="rejectionReason">The reason the delivery destination is rejected, or null when accepted.</param>
        /// <returns>True when the destination change was accepted.</returns>
        internal bool TryRetargetManufacturingDestination(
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
        internal void MoveNode(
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
            OfficerRank previousRank = officer.CurrentRank;
            if (previousRank == OfficerRank.None)
                return;

            officer.CurrentRank = OfficerRank.None;
            results.Add(
                new CommandKindChangedResult
                {
                    Officer = officer,
                    CommandKind = (int)OfficerRank.None,
                    Detail = (int)previousRank,
                    Tick = _game.CurrentTick,
                }
            );
            results.Add(
                new OfficerCommandingResult
                {
                    Officer = officer,
                    CommandTarget = null,
                    Context = previousCommandTarget,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Claims an uncolonized destination when a regiment becomes its only owner presence.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="destination">The unit's direct destination.</param>
        /// <param name="results">The collection receiving ownership results.</param>
        internal void ClaimUncolonizedDestinationFromRegiment(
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
        internal void AddPlanetGarrisonChangedResults(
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

        /// <summary>
        /// Starts transit after validating the complete party and its destination.
        /// </summary>
        /// <param name="units">The validated officers.</param>
        /// <param name="origin">The departure planet or off-map location.</param>
        /// <param name="destination">The container receiving the officers.</param>
        /// <param name="sourceEventInstanceID">The event ordering the trip.</param>
        /// <param name="results">The collection receiving departure results.</param>
        internal void StartOffMapMove(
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
                    new MovementLeg(OffMapTransitTicks, position, arrival?.InstanceID),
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
            Planet destinationPlanet = MovementRules.RequireDestinationPlanet(destination);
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
    }
}
