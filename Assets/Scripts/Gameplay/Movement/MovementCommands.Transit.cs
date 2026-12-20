using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;

namespace Rebellion.Gameplay
{
    public partial class MovementCommands
    {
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
        private void AddBlockadeChangedResult(
            Planet planet,
            bool? wasBlockaded,
            ICollection<GameResult> results
        )
        {
            if (!wasBlockaded.HasValue)
                return;

            BlockadeChangedResult result = _blockadeTransitionResolver.Resolve(
                planet,
                wasBlockaded.Value
            );
            if (result != null)
                results.Add(result);
        }

        /// <summary>
        /// Retargets inbound journeys when their receiving ship or fleet relocates, keeping personnel with the transport.
        /// </summary>
        /// <param name="transport">The relocating ship or fleet receiving the inbound units.</param>
        /// <param name="previousDestination">The transport's planet before relocation.</param>
        /// <param name="destinationPlanet">The transport's new destination planet.</param>
        private void RetargetInTransitJoiners(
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
        private void ResignRelocatedOfficer(
            Officer officer,
            ISceneNode previousCommandTarget,
            ICollection<GameResult> results
        )
        {
            OfficerRank previousRank = officer.CurrentRank;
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
