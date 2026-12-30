using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Evaluates movement eligibility, routes, destinations, and travel times without moving units.
    /// </summary>
    public class MovementQueries
    {
        private readonly GameRoot _game;
        private readonly MovementTravelTime _travelTime;
        private Func<Building, bool> _completedBuildingMovementPolicy;

        /// <summary>
        /// Calculates detection and evasion at movement checkpoints.
        /// </summary>
        internal PersonnelMovementEncounterCalculator Encounters { get; }

        /// <summary>
        /// Resolves movement destinations and recovery routes for this campaign.
        /// </summary>
        internal MovementDestinations Destinations { get; }

        /// <summary>
        /// Creates movement queries for the authoritative game state.
        /// </summary>
        /// <param name="game">The game containing the units and destinations.</param>
        /// <param name="generation">The campaign's starting locations, when available.</param>
        public MovementQueries(GameRoot game, GameGenerationConfig generation = null)
        {
            _game = game;
            Destinations = new MovementDestinations(game, generation);
            _travelTime = new MovementTravelTime(game);
            Encounters = new PersonnelMovementEncounterCalculator(game);
        }

        /// <summary>
        /// Registers the domain policy that may authorize movement for a completed building.
        /// Completed buildings remain immobile when no policy is registered.
        /// </summary>
        /// <param name="policy">The completed-building movement policy.</param>
        internal void SetCompletedBuildingMovementPolicy(Func<Building, bool> policy)
        {
            _completedBuildingMovementPolicy =
                policy ?? throw new ArgumentNullException(nameof(policy));
        }

        /// <summary>
        /// Resolves a participant's recorded container, recorded planet, or nearest safe container.
        /// </summary>
        /// <param name="participant">The participant whose return destination is required.</param>
        /// <returns>The first valid return container, or null when none can receive the participant.</returns>
        internal ContainerNode ResolveMissionReturnDestination(IMissionParticipant participant)
        {
            Planet missionPlanet = participant.GetParentOfType<Planet>();
            Planet returnLocation = _game.GetSceneNodeByInstanceID<Planet>(
                participant.MissionReturnLocationInstanceID
            );
            ContainerNode returnParent = _game.GetSceneNodeByInstanceID<ContainerNode>(
                participant.MissionReturnParentInstanceID
            );

            if (
                Destinations.CanUseSafeRelocationDestination(
                    participant,
                    returnParent,
                    missionPlanet,
                    allowOriginPlanet: true
                )
            )
                return returnParent;

            if (
                Destinations.CanUseSafeRelocationDestination(
                    participant,
                    returnLocation,
                    missionPlanet,
                    allowOriginPlanet: true
                )
            )
                return returnLocation;

            return Destinations
                .FindSafeRelocationDestinations(participant, missionPlanet)
                .FirstOrDefault();
        }

        /// <summary>
        /// Determines whether an owner-controlled fleet or capital-ship selection can accept one
        /// complete waypoint route without changing game state.
        /// </summary>
        /// <param name="items">The selected fleets, capital ships, or their visible snapshots.</param>
        /// <param name="waypointPlanetIds">The ordered destination planet identifiers.</param>
        /// <param name="ownerInstanceId">The faction authorized to command the fleets.</param>
        /// <returns>True when the complete route is valid.</returns>
        public bool CanSetFleetWaypointRoute(
            IReadOnlyList<ISceneNode> items,
            IReadOnlyList<string> waypointPlanetIds,
            string ownerInstanceId
        )
        {
            return TryResolveFleetWaypointRoute(
                    items,
                    waypointPlanetIds,
                    ownerInstanceId,
                    out _,
                    out _
                )
                || TryResolveCapitalShipWaypointRoute(
                    items,
                    waypointPlanetIds,
                    ownerInstanceId,
                    out _,
                    out _,
                    out _
                );
        }

        /// <summary>
        /// Estimates transit time for an owner-controlled selection without mutating it.
        /// </summary>
        /// <param name="items">The selected scene nodes or their snapshots.</param>
        /// <param name="destination">The requested destination or its snapshot.</param>
        /// <param name="ownerInstanceId">The faction authorized to move the selection.</param>
        /// <param name="transitTicks">Receives the maximum transit duration.</param>
        /// <returns>True when the complete movement order can be estimated.</returns>
        public bool TryGetSelectionTransitTicks(
            IReadOnlyList<ISceneNode> items,
            ContainerNode destination,
            string ownerInstanceId,
            out int transitTicks
        )
        {
            transitTicks = 0;
            ContainerNode liveDestination = Destinations.ResolveRegisteredContainer(destination);
            if (
                liveDestination == null
                || !TryResolveControlledSelection(
                    items,
                    ownerInstanceId,
                    out List<ISceneNode> liveItems,
                    out _
                )
                || !TryResolveSelectionMoveGroup(
                    liveItems,
                    liveDestination,
                    ownerInstanceId,
                    out List<IMovable> movables,
                    out _
                )
                || !CanResolveSelectionMoveDestinations(movables, liveDestination)
            )
                return false;

            return TryGetTransitTicks(movables, liveDestination, out transitTicks);
        }

        /// <summary>
        /// Validates every destination that selection movement would use without changing the
        /// scene graph.
        /// </summary>
        /// <param name="movables">The resolved units in the movement group.</param>
        /// <param name="destination">The requested live destination.</param>
        /// <returns>True when movement execution can resolve the complete group.</returns>
        private bool CanResolveSelectionMoveDestinations(
            List<IMovable> movables,
            ContainerNode destination
        )
        {
            if (destination is not Planet || !movables.Any(unit => unit is CapitalShip))
                return TryResolveMoveGroupDestinations(movables, destination, out _, out _);

            if (movables.Any(unit => unit is not CapitalShip))
                return false;

            Planet sharedOrigin = null;
            foreach (IMovable movable in movables)
            {
                Planet origin = movable.GetParentOfType<Planet>();
                if (origin == null)
                    return false;

                if (sharedOrigin == null)
                    sharedOrigin = origin;
                else if (!ReferenceEquals(sharedOrigin, origin))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Estimates the longest transit time for a group movement without changing scene state.
        /// </summary>
        /// <param name="units">The units that would receive the move order.</param>
        /// <param name="destination">The requested destination.</param>
        /// <param name="transitTicks">The estimated movement duration when the estimate succeeds.</param>
        /// <returns>True if every unit can be evaluated for the destination; otherwise false.</returns>
        internal bool TryGetTransitTicks(
            IReadOnlyList<IMovable> units,
            ContainerNode destination,
            out int transitTicks
        )
        {
            transitTicks = 0;
            if (units == null || units.Count == 0 || destination == null)
                return false;

            destination = ResolveLiveContainer(destination);
            List<IMovable> liveUnits = new List<IMovable>(units.Count);
            foreach (IMovable unit in units)
            {
                IMovable liveUnit = ResolveLiveNode(unit) as IMovable;
                if (liveUnit == null)
                    return false;
                liveUnits.Add(liveUnit);
            }

            int maxTransitTicks = 0;
            foreach (IMovable liveUnit in liveUnits)
            {
                if (!CanReceivePlayerMoveOrder(liveUnit, out _))
                    return false;

                Planet origin = liveUnit.GetParentOfType<Planet>();
                if (origin == null)
                    return false;

                if (
                    !TryGetDestinationPlanetForTransit(
                        liveUnit,
                        destination,
                        out Planet destinationPlanet
                    )
                )
                    return false;

                if (!MovementRules.CanStartTravel(liveUnit, destinationPlanet))
                    return false;

                int unitTransitTicks =
                    MovementRules.IsManufacturingDestinationChange(liveUnit)
                    || ReferenceEquals(destinationPlanet, origin)
                        ? 0
                        : _travelTime.CalculateTransitTicks(
                            liveUnit,
                            origin,
                            destinationPlanet,
                            liveUnits
                        );
                maxTransitTicks = Math.Max(maxTransitTicks, unitTransitTicks);
            }

            transitTicks = maxTransitTicks;
            return true;
        }

        /// <summary>
        /// Estimates delivery transit time for a manufactured unit without assigning movement state.
        /// </summary>
        /// <param name="unit">The manufactured unit to evaluate.</param>
        /// <param name="origin">The production planet.</param>
        /// <param name="destination">The requested destination.</param>
        /// <param name="transitTicks">The estimated delivery duration when transit is required.</param>
        /// <param name="ownerInstanceId">The prospective owner for an unowned manufacturing template.</param>
        /// <returns>True if the destination can be evaluated; otherwise false.</returns>
        public bool TryEstimateManufacturedTransitTicks(
            IMovable unit,
            Planet origin,
            ContainerNode destination,
            out int transitTicks,
            string ownerInstanceId = null
        )
        {
            transitTicks = 0;
            if (unit == null || origin == null || destination == null)
                return false;

            origin = ResolveLiveContainer(origin) as Planet;
            destination = ResolveLiveContainer(destination);
            if (origin == null || destination == null)
                return false;

            Planet destinationPlanet;
            try
            {
                destinationPlanet = MovementRules.RequireDestinationPlanet(destination);
            }
            catch (InvalidOperationException)
            {
                return false;
            }

            if (
                destinationPlanet.GetOwnerInstanceID()
                    != (ownerInstanceId ?? unit.GetOwnerInstanceID())
                && !(
                    ownerInstanceId == null
                        ? MovementRules.CanEnterHostileOrbit(unit, destination)
                        : destination is Fleet or CapitalShip
                            && destination.GetOwnerInstanceID() == ownerInstanceId
                )
            )
            {
                return false;
            }

            if (
                unit is Starfighter
                && BlockadeQueries.IsBlockadedFor(
                    _game,
                    destinationPlanet,
                    ownerInstanceId ?? MovementRules.GetMovementControlOwner(unit)
                )
            )
            {
                return false;
            }

            if (destinationPlanet == origin)
                return true;

            transitTicks = _travelTime.CalculateTransitTicks(unit, origin, destinationPlanet);
            return true;
        }

        /// <summary>
        /// Estimates how long an in-transit unit would take after changing its destination,
        /// including an unfinished fighter leg or an existing continuation.
        /// </summary>
        /// <param name="unit">The in-transit unit to evaluate.</param>
        /// <param name="destination">The proposed retarget destination.</param>
        /// <param name="transitTicks">The estimated transit duration after retargeting.</param>
        /// <returns>True when the live route can be estimated.</returns>
        internal bool TryEstimateRetargetedTransitTicks(
            IMovable unit,
            Planet destination,
            out int transitTicks
        )
        {
            return TryEstimateRetargetedTransitTicks(new[] { unit }, destination, out transitTicks);
        }

        /// <summary>
        /// Estimates the shared arrival time after changing a movement group's destination,
        /// including unfinished fighter legs and existing continuations.
        /// </summary>
        /// <param name="units">The complete in-transit movement group.</param>
        /// <param name="destination">The proposed retarget destination.</param>
        /// <param name="transitTicks">The shared estimated duration after retargeting.</param>
        /// <returns>True when every live route can be estimated.</returns>
        internal bool TryEstimateRetargetedTransitTicks(
            IReadOnlyList<IMovable> units,
            Planet destination,
            out int transitTicks
        )
        {
            transitTicks = 0;
            Planet liveDestination = ResolveLiveNode(destination) as Planet;
            if (units == null || units.Count == 0 || liveDestination == null)
                return false;

            List<IMovable> liveUnits = new List<IMovable>(units.Count);
            foreach (IMovable unit in units)
            {
                IMovable liveUnit = ResolveLiveNode(unit) as IMovable;
                if (liveUnit?.Movement == null)
                    return false;
                liveUnits.Add(liveUnit);
            }

            transitTicks = _travelTime.CalculateRetargetedGroupTransitTicks(
                liveUnits,
                liveDestination
            );
            return true;
        }

        /// <summary>
        /// Returns the in-transit units assigned to a ship or fleet, grouped exactly as retarget execution
        /// will move them.
        /// </summary>
        /// <param name="transport">The ship or fleet receiving a new destination.</param>
        /// <returns>Movement groups with each ungrouped unit represented independently.</returns>
        internal IReadOnlyList<IReadOnlyList<IMovable>> GetInTransitJoinerGroups(
            ContainerNode transport
        )
        {
            ContainerNode liveTransport = ResolveLiveNode(transport) as ContainerNode;
            if (liveTransport == null)
                return Array.Empty<IReadOnlyList<IMovable>>();

            List<IMovable> joiners = liveTransport
                .GetChildren<IMovable>(recursive: true)
                .Where(movable => movable.Movement != null)
                .ToList();
            List<IReadOnlyList<IMovable>> groups = joiners
                .Where(joiner => !string.IsNullOrEmpty(joiner.Movement.MovementGroupID))
                .GroupBy(joiner => joiner.Movement.MovementGroupID, StringComparer.Ordinal)
                .Select(group => (IReadOnlyList<IMovable>)group.ToList())
                .ToList();
            groups.AddRange(
                joiners
                    .Where(joiner => string.IsNullOrEmpty(joiner.Movement.MovementGroupID))
                    .Select(joiner => (IReadOnlyList<IMovable>)new[] { joiner })
            );
            return groups;
        }

        /// <summary>
        /// Resolves the planet used for transit calculations for a requested destination.
        /// </summary>
        /// <param name="unit">The unit being evaluated.</param>
        /// <param name="destination">The requested destination.</param>
        /// <param name="destinationPlanet">The resolved destination planet.</param>
        /// <returns>True if a valid transit destination planet was found; otherwise false.</returns>
        private bool TryGetDestinationPlanetForTransit(
            IMovable unit,
            ContainerNode destination,
            out Planet destinationPlanet
        )
        {
            destinationPlanet = null;
            if (unit is CapitalShip && destination is Planet planet)
            {
                destinationPlanet = planet;
                return MovementRules.CanStartTravel(unit, planet);
            }

            if (
                Destinations.TryResolveAcceptedDestination(
                    unit,
                    destination,
                    out ContainerNode accepted,
                    out _
                )
            )
            {
                destinationPlanet = MovementRules.RequireDestinationPlanet(accepted);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Returns whether every unit in a group can receive the move order.
        /// </summary>
        /// <param name="units">The units being moved together.</param>
        /// <param name="destination">The shared destination.</param>
        /// <returns>True if the whole group can move.</returns>
        internal bool CanMoveGroup(List<IMovable> units, ContainerNode destination)
        {
            return TryResolveMoveGroupDestinations(units, destination, out _, out _);
        }

        /// <summary>
        /// Returns whether a completed mission group can depart together, allowing explicit
        /// passengers to leave movement inherited from their current carrier.
        /// </summary>
        /// <param name="units">The mission participants and passengers being moved together.</param>
        /// <param name="destination">The shared destination.</param>
        /// <param name="passengers">Passengers extracted from their current container by the mission.</param>
        /// <returns>True when the complete return group can move.</returns>
        internal bool CanMoveMissionReturnGroup(
            List<IMovable> units,
            ContainerNode destination,
            IReadOnlyCollection<IMovable> passengers
        )
        {
            return TryResolveMoveGroupDestinations(units, destination, passengers, out _, out _);
        }

        /// <summary>
        /// Resolves destinations for a movement group without mutating scene state.
        /// </summary>
        /// <param name="units">The units being validated together.</param>
        /// <param name="destination">The shared requested destination.</param>
        /// <param name="resolvedDestinations">The accepted destination for each unit in order.</param>
        /// <param name="rejectionReason">The reason the group cannot move, or null when accepted.</param>
        /// <param name="scriptedDeparture">The officers' shared departure planet, when supplied by a script.</param>
        /// <returns>True when every unit has an accepted destination.</returns>
        internal bool TryResolveMoveGroupDestinations(
            List<IMovable> units,
            ContainerNode destination,
            out List<ContainerNode> resolvedDestinations,
            out string rejectionReason,
            Planet scriptedDeparture = null
        )
        {
            return TryResolveMoveGroupDestinations(
                units,
                destination,
                null,
                out resolvedDestinations,
                out rejectionReason,
                scriptedDeparture
            );
        }

        /// <summary>
        /// Resolves destinations for a movement group with an optional set of mission passengers
        /// that may leave transit inherited from a carrier.
        /// </summary>
        /// <param name="units">The units being validated together.</param>
        /// <param name="destination">The shared requested destination.</param>
        /// <param name="extractedPassengers">Mission passengers allowed to leave inherited carrier transit.</param>
        /// <param name="resolvedDestinations">The accepted destination for each unit in order.</param>
        /// <param name="rejectionReason">The reason the group cannot move, or null when accepted.</param>
        /// <param name="scriptedDeparture">The officers' shared departure planet, when supplied by a script.</param>
        /// <returns>True when every unit has an accepted destination.</returns>
        private bool TryResolveMoveGroupDestinations(
            List<IMovable> units,
            ContainerNode destination,
            IReadOnlyCollection<IMovable> extractedPassengers,
            out List<ContainerNode> resolvedDestinations,
            out string rejectionReason,
            Planet scriptedDeparture = null
        )
        {
            rejectionReason = null;
            resolvedDestinations = new List<ContainerNode>();
            Dictionary<ContainerNode, List<ISceneNode>> reservedChildren =
                new Dictionary<ContainerNode, List<ISceneNode>>();
            Planet groupOrigin = null;
            foreach (IMovable unit in units)
            {
                if (unit == null)
                {
                    rejectionReason = "group contains a null unit.";
                    return false;
                }

                bool leavesMovingCarrier =
                    unit.Movement == null
                    && unit.GetTransitMovement() != null
                    && extractedPassengers?.Contains(unit) == true;
                if (!leavesMovingCarrier && !CanReceiveMoveOrder(unit, out rejectionReason))
                    return false;

                Planet unitOrigin = unit.GetParentOfType<Planet>();
                if (unitOrigin == null)
                {
                    rejectionReason = $"{unit.GetDisplayName()} is not at a movable location.";
                    return false;
                }

                unitOrigin = scriptedDeparture ?? unitOrigin;
                if (groupOrigin == null)
                    groupOrigin = unitOrigin;
                else if (!ReferenceEquals(groupOrigin, unitOrigin))
                {
                    rejectionReason = "group units are not at the same location.";
                    return false;
                }

                if (
                    !Destinations.TryResolveAcceptedDestination(
                        unit,
                        destination,
                        reservedChildren,
                        out ContainerNode resolvedDestination,
                        out rejectionReason
                    )
                )
                    return false;

                if (
                    !reservedChildren.TryGetValue(
                        resolvedDestination,
                        out List<ISceneNode> destinationChildren
                    )
                )
                {
                    destinationChildren = new List<ISceneNode>();
                    reservedChildren.Add(resolvedDestination, destinationChildren);
                }

                if (
                    !MovementRules.CanStartTravel(
                        unit,
                        MovementRules.RequireDestinationPlanet(resolvedDestination)
                    )
                )
                {
                    rejectionReason =
                        $"{unit.GetDisplayName()} requires working hyperdrives to travel between planets.";
                    return false;
                }

                destinationChildren.Add(unit);
                resolvedDestinations.Add(resolvedDestination);
            }

            if (
                !MovementRules.HasRequiredCapturedOfficerEscorts(
                    units,
                    out Officer unescortedCapturedOfficer
                )
            )
            {
                rejectionReason =
                    $"{unescortedCapturedOfficer.GetDisplayName()} has no captor escort.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Resolves a valid destination for every unit without mutating scene state.
        /// </summary>
        /// <param name="units">The units being placed together.</param>
        /// <param name="destination">The shared requested destination.</param>
        /// <param name="resolvedDestinations">The accepted destination for each unit in order.</param>
        /// <param name="rejectionReason">The reason placement was rejected, or null when accepted.</param>
        /// <param name="deliveryFleet">Optional fleet for capital ships being delivered to a system.</param>
        /// <returns>True when every unit has an accepted destination.</returns>
        internal bool TryResolvePlacementGroupDestinations(
            IReadOnlyList<IMovable> units,
            ContainerNode destination,
            out List<ContainerNode> resolvedDestinations,
            out string rejectionReason,
            Fleet deliveryFleet = null
        )
        {
            rejectionReason = null;
            resolvedDestinations = new List<ContainerNode>();
            Dictionary<ContainerNode, List<ISceneNode>> reservedChildren =
                new Dictionary<ContainerNode, List<ISceneNode>>();
            foreach (IMovable unit in units)
            {
                if (unit == null)
                {
                    rejectionReason = "group contains a null unit.";
                    return false;
                }
                if (
                    !Destinations.TryResolveAcceptedDestination(
                        unit,
                        unit is CapitalShip && deliveryFleet != null ? deliveryFleet : destination,
                        reservedChildren,
                        out ContainerNode resolvedDestination,
                        out rejectionReason
                    )
                )
                    return false;

                if (
                    !reservedChildren.TryGetValue(
                        resolvedDestination,
                        out List<ISceneNode> children
                    )
                )
                {
                    children = new List<ISceneNode>();
                    reservedChildren.Add(resolvedDestination, children);
                }
                children.Add(unit);
                resolvedDestinations.Add(resolvedDestination);
            }
            return true;
        }

        /// <summary>
        /// Resolves and validates an owner-controlled selection before movement execution.
        /// </summary>
        /// <param name="items">The selected scene nodes or their snapshots.</param>
        /// <param name="ownerInstanceId">The faction authorized to move the selection.</param>
        /// <param name="liveItems">Receives registered scene nodes in selection order.</param>
        /// <param name="rejectionReason">The movement eligibility rejection reason, when provided.</param>
        /// <returns>True when the complete selection can receive movement orders.</returns>
        internal bool TryResolveControlledSelection(
            IReadOnlyList<ISceneNode> items,
            string ownerInstanceId,
            out List<ISceneNode> liveItems,
            out string rejectionReason
        )
        {
            rejectionReason = null;
            liveItems = new List<ISceneNode>();
            if (items == null || items.Count == 0 || string.IsNullOrEmpty(ownerInstanceId))
                return false;

            HashSet<string> instanceIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (ISceneNode item in items)
            {
                ISceneNode liveItem = ResolveRegisteredNode(item);
                if (
                    liveItem is not IMovable movable
                    || !instanceIds.Add(liveItem.InstanceID)
                    || !string.Equals(
                        MovementRules.GetMovementControlOwner(movable),
                        ownerInstanceId,
                        StringComparison.Ordinal
                    )
                    || !CanReceivePlayerMoveOrder(movable, out rejectionReason)
                )
                    return false;

                liveItems.Add(liveItem);
            }

            return true;
        }

        /// <summary>
        /// Resolves a selection containing only uniquely identified fleets controlled by one faction.
        /// </summary>
        /// <param name="items">The selected fleets or their snapshots.</param>
        /// <param name="ownerInstanceId">The required controlling faction.</param>
        /// <param name="fleets">Receives the registered fleets in selection order.</param>
        /// <returns>True when the complete selection resolves to controlled fleets.</returns>
        internal bool TryResolveControlledFleets(
            IReadOnlyList<ISceneNode> items,
            string ownerInstanceId,
            out List<Fleet> fleets
        )
        {
            fleets = new List<Fleet>();
            if (items == null || items.Count == 0 || string.IsNullOrEmpty(ownerInstanceId))
                return false;

            HashSet<string> instanceIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (ISceneNode item in items)
            {
                Fleet fleet = ResolveRegisteredNode(item) as Fleet;
                if (
                    fleet == null
                    || !instanceIds.Add(fleet.InstanceID)
                    || !string.Equals(
                        MovementRules.GetMovementControlOwner(fleet),
                        ownerInstanceId,
                        StringComparison.Ordinal
                    )
                )
                    return false;

                fleets.Add(fleet);
            }

            return true;
        }

        /// <summary>
        /// Validates and resolves one complete fleet waypoint route without mutating it.
        /// </summary>
        /// <param name="items">The selected fleets or their snapshots.</param>
        /// <param name="waypointPlanetIds">The ordered destination planet identifiers.</param>
        /// <param name="ownerInstanceId">The faction authorized to command the fleets.</param>
        /// <param name="fleets">Receives the registered controlled fleets.</param>
        /// <param name="destinations">Receives the registered destination planets.</param>
        /// <returns>True when the complete route is valid.</returns>
        internal bool TryResolveFleetWaypointRoute(
            IReadOnlyList<ISceneNode> items,
            IReadOnlyList<string> waypointPlanetIds,
            string ownerInstanceId,
            out List<Fleet> fleets,
            out List<Planet> destinations
        )
        {
            fleets = new List<Fleet>();
            destinations = new List<Planet>();
            if (
                !TryResolveControlledFleets(items, ownerInstanceId, out fleets)
                || !TryResolveWaypointDestinations(waypointPlanetIds, out destinations)
            )
                return false;

            bool fleetsAreMoving = fleets[0].Movement != null;
            Planet firstDestination = destinations[0];
            if (
                fleets.Any(fleet =>
                    fleet.IsInCombat
                    || !fleet.HasOperationalCapitalShips()
                    || !fleetsAreMoving && !MovementRules.CanStartTravel(fleet, firstDestination)
                    || fleet.HasWaypoints()
                    || fleet.Movement != null != fleetsAreMoving
                    || fleet.GetParentOfType<Planet>() == null
                )
            )
                return false;

            if (
                fleetsAreMoving
                && fleets.Any(fleet =>
                    ReferenceEquals(fleet.GetParentOfType<Planet>(), firstDestination)
                )
            )
                return false;
            if (
                !fleetsAreMoving
                && fleets.All(fleet =>
                    ReferenceEquals(fleet.GetParentOfType<Planet>(), firstDestination)
                )
            )
                return false;

            return true;
        }

        /// <summary>
        /// Validates and resolves a capital-ship waypoint route without changing fleet membership.
        /// </summary>
        /// <param name="items">The selected capital ships or their snapshots.</param>
        /// <param name="waypointPlanetIds">The ordered destination planet identifiers.</param>
        /// <param name="ownerInstanceId">The faction authorized to command the ships.</param>
        /// <param name="capitalShips">Receives the registered controlled capital ships.</param>
        /// <param name="destinations">Receives the registered destination planets.</param>
        /// <param name="rejectionReason">The movement eligibility rejection reason, when provided.</param>
        /// <returns>True when the complete route is valid.</returns>
        internal bool TryResolveCapitalShipWaypointRoute(
            IReadOnlyList<ISceneNode> items,
            IReadOnlyList<string> waypointPlanetIds,
            string ownerInstanceId,
            out List<CapitalShip> capitalShips,
            out List<Planet> destinations,
            out string rejectionReason
        )
        {
            rejectionReason = null;
            capitalShips = new List<CapitalShip>();
            destinations = new List<Planet>();
            if (
                !TryResolveControlledSelection(
                    items,
                    ownerInstanceId,
                    out List<ISceneNode> liveItems,
                    out rejectionReason
                )
                || liveItems.Any(item => item is not CapitalShip)
                || !TryResolveWaypointDestinations(waypointPlanetIds, out destinations)
            )
                return false;

            capitalShips = liveItems.Cast<CapitalShip>().ToList();
            Planet origin = capitalShips[0].GetParentOfType<Planet>();
            if (
                origin == null
                || capitalShips.Any(ship =>
                    !ReferenceEquals(ship.GetParentOfType<Planet>(), origin)
                )
                || ReferenceEquals(origin, destinations[0])
            )
                return false;

            foreach (CapitalShip ship in capitalShips)
                if (!MovementRules.CanStartTravel(ship, destinations[0]))
                {
                    rejectionReason =
                        $"{ship.GetDisplayName()} requires working hyperdrives to travel between planets.";
                    return false;
                }

            return TryGetTransitTicks(
                capitalShips.Cast<IMovable>().ToList(),
                destinations[0],
                out _
            );
        }

        /// <summary>
        /// Resolves an ordered waypoint identifier list into live, valid destination planets.
        /// </summary>
        /// <param name="waypointPlanetIds">The ordered destination planet identifiers.</param>
        /// <param name="destinations">Receives the registered destination planets.</param>
        /// <returns>True when every destination is valid and consecutive stops are distinct.</returns>
        private bool TryResolveWaypointDestinations(
            IReadOnlyList<string> waypointPlanetIds,
            out List<Planet> destinations
        )
        {
            destinations = new List<Planet>();
            if (waypointPlanetIds == null || waypointPlanetIds.Count == 0)
                return false;

            string previousDestinationId = null;
            foreach (string waypointPlanetId in waypointPlanetIds)
            {
                Planet destination = _game.GetSceneNodeByInstanceID<Planet>(waypointPlanetId);
                if (
                    destination?.IsDestroyed != false
                    || string.Equals(
                        previousDestinationId,
                        destination.InstanceID,
                        StringComparison.Ordinal
                    )
                )
                    return false;

                destinations.Add(destination);
                previousDestinationId = destination.InstanceID;
            }

            return true;
        }

        /// <summary>
        /// Expands selected fleets and records source fleets for post-move cleanup.
        /// </summary>
        /// <param name="items">The registered selected scene nodes.</param>
        /// <param name="destination">The registered movement destination.</param>
        /// <param name="ownerInstanceId">The faction authorized to move the selection.</param>
        /// <param name="movables">Receives the concrete units to move.</param>
        /// <param name="sourceFleets">Receives fleets that may become empty.</param>
        /// <returns>True when at least one unique movable was produced.</returns>
        internal static bool TryResolveSelectionMoveGroup(
            IReadOnlyList<ISceneNode> items,
            ContainerNode destination,
            string ownerInstanceId,
            out List<IMovable> movables,
            out List<Fleet> sourceFleets
        )
        {
            movables = new List<IMovable>();
            sourceFleets = new List<Fleet>();
            HashSet<ISceneNode> movableNodes = new HashSet<ISceneNode>();
            Fleet destinationFleet = destination as Fleet;

            foreach (ISceneNode item in items)
            {
                if (item is Fleet fleet && destinationFleet != null)
                {
                    if (
                        ReferenceEquals(fleet, destinationFleet)
                        || fleet.GetChildren<CapitalShip>().Count == 0
                    )
                        return false;

                    sourceFleets.Add(fleet);
                    foreach (CapitalShip capitalShip in fleet.GetChildren<CapitalShip>())
                    {
                        if (
                            !string.Equals(
                                capitalShip.GetOwnerInstanceID(),
                                ownerInstanceId,
                                StringComparison.Ordinal
                            ) || !movableNodes.Add(capitalShip)
                        )
                            return false;

                        movables.Add(capitalShip);
                    }

                    continue;
                }

                if (
                    item is not IMovable movable
                    || ReferenceEquals(item, destination)
                    || !movableNodes.Add(item)
                )
                    return false;

                if (
                    item is CapitalShip selectedCapitalShip
                    && selectedCapitalShip.GetParent() is Fleet sourceFleet
                )
                    sourceFleets.Add(sourceFleet);

                movables.Add(movable);
            }

            return movables.Count > 0;
        }

        /// <summary>
        /// Reserves displaced officers for the compulsory departure after the battle.
        /// Scripted transfers and recovery use the underlying movement checks directly.
        /// </summary>
        /// <param name="unit">The live unit selected for a voluntary move.</param>
        /// <param name="rejectionReason">The reason the order was rejected, if any.</param>
        /// <returns>Whether the unit can accept the order.</returns>
        private bool CanReceivePlayerMoveOrder(IMovable unit, out string rejectionReason)
        {
            if (unit is Officer { PendingEvacuationPlanetInstanceID: not null })
            {
                rejectionReason = $"{unit.GetDisplayName()} is awaiting evacuation.";
                return false;
            }

            return CanReceiveMoveOrder(unit, out rejectionReason);
        }

        /// <summary>
        /// Returns whether a unit can receive a movement order.
        /// </summary>
        /// <param name="unit">The unit to check.</param>
        /// <param name="rejectionReason">The reason the order is rejected, or null when accepted.</param>
        /// <returns>True if the unit can receive the order.</returns>
        internal bool CanReceiveMoveOrder(IMovable unit, out string rejectionReason)
        {
            rejectionReason = null;
            bool changesManufacturingDestination = MovementRules.IsManufacturingDestinationChange(
                unit
            );
            if (!changesManufacturingDestination && unit.GetTransitMovement() != null)
            {
                rejectionReason = $"{unit.GetDisplayName()} is already in transit.";
                return false;
            }

            if (
                IsCompletedBuilding(unit)
                && (
                    unit is not Building building
                    || _completedBuildingMovementPolicy?.Invoke(building) != true
                )
            )
            {
                rejectionReason = $"{unit.GetDisplayName()} is a completed building.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Returns whether a movable unit is a completed building.
        /// </summary>
        /// <param name="unit">The unit to inspect.</param>
        /// <returns>True if the unit is a completed building.</returns>
        private static bool IsCompletedBuilding(IMovable unit)
        {
            return unit is Building building
                && building.ManufacturingStatus == ManufacturingStatus.Complete;
        }

        /// <summary>
        /// Determines whether loss of every rated drive strands a ship or one of a fleet's ready ships.
        /// </summary>
        /// <param name="unit">The ship or fleet to check.</param>
        /// <returns>True when disabled hyperdrives prevent departure.</returns>
        public static bool HasDisabledHyperdrives(IMovable unit) =>
            MovementRules.HasDisabledHyperdrives(unit);

        /// <summary>
        /// Calculates every hostile detection and evasion probability facing one personnel
        /// movement group at a planetary system.
        /// </summary>
        /// <param name="participants">The active personnel crossing together for one faction.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <returns>The complete encounter odds in scene traversal order.</returns>
        public PersonnelMovementEncounterOdds GetPersonnelEncounterOdds(
            IReadOnlyList<IMissionParticipant> participants,
            Planet planet
        ) =>
            GetPersonnelEncounterOdds(
                participants,
                planet,
                PersonnelMovementEncounterLocation.Orbit
            );

        /// <summary>
        /// Calculates the encounter odds at one checkpoint in a personnel movement route.
        /// </summary>
        /// <param name="participants">The active personnel crossing together for one faction.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <param name="location">The local area the personnel are crossing.</param>
        /// <param name="leader">The officer facing detection when companions act as decoys.</param>
        /// <returns>The complete encounter odds in scene traversal order.</returns>
        internal PersonnelMovementEncounterOdds GetPersonnelEncounterOdds(
            IReadOnlyList<IMissionParticipant> participants,
            Planet planet,
            PersonnelMovementEncounterLocation location,
            Officer leader = null
        ) => Encounters.Calculate(participants, planet, location, leader);

        /// <summary>
        /// Resolves a possibly copied scene node to the live scene node when available.
        /// </summary>
        /// <param name="node">The scene node to resolve.</param>
        /// <returns>The live scene node with the same instance ID, or the supplied node.</returns>
        private ISceneNode ResolveLiveNode(ISceneNode node)
        {
            if (node == null)
                return null;

            return _game.GetSceneNodeByInstanceID<ISceneNode>(node.InstanceID) ?? node;
        }

        /// <summary>
        /// Resolves a scene-node snapshot only when it is registered in the active game.
        /// </summary>
        /// <param name="node">The scene node to resolve.</param>
        /// <returns>The registered node, or null.</returns>
        internal ISceneNode ResolveRegisteredNode(ISceneNode node)
        {
            return string.IsNullOrEmpty(node?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<ISceneNode>(node.InstanceID);
        }

        /// <summary>
        /// Resolves a container snapshot only when it is registered in the active game.
        /// </summary>
        /// <param name="node">The container to resolve.</param>
        /// <returns>The registered container, or null.</returns>
        internal ContainerNode ResolveRegisteredContainer(ContainerNode node) =>
            Destinations.ResolveRegisteredContainer(node);

        /// <summary>
        /// Resolves a possibly copied container to the live scene container when available.
        /// </summary>
        /// <param name="node">The container to resolve.</param>
        /// <returns>The live container with the same instance ID, or the supplied container.</returns>
        internal ContainerNode ResolveLiveContainer(ContainerNode node)
        {
            if (node == null)
                return null;

            return _game.GetSceneNodeByInstanceID<ContainerNode>(node.InstanceID) ?? node;
        }

        /// <summary>
        /// Tries the previous location first, then friendly planets by proximity to the rejected destination.
        /// </summary>
        /// <param name="headquarters">The headquarters in transit.</param>
        /// <param name="destination">The destination that became unsafe.</param>
        /// <returns>A safe friendly planet with space for the headquarters, or null.</returns>
        internal Planet FindHeadquartersDiversion(Building headquarters, Planet destination) =>
            Destinations.FindHeadquartersDiversion(headquarters, destination);

        /// <summary>
        /// Resolves the last visited container retained by a movement, including older deliveries.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <returns>The previous live container, or null if it was cleared or removed.</returns>
        internal ContainerNode GetPreviousLocation(IMovable unit) =>
            Destinations.GetPreviousLocation(unit);

        /// <summary>
        /// Determines whether a unit has a valid friendly evacuation destination.
        /// </summary>
        /// <param name="unit">The unit that would evacuate.</param>
        /// <param name="leaveOriginPlanet">Whether destinations at the current planet are excluded.</param>
        /// <returns>True when at least one safe container can receive the unit.</returns>
        internal bool CanEvacuateToNearestFriendlyPlanet(
            IMovable unit,
            bool leaveOriginPlanet = false
        ) => Destinations.CanEvacuateToNearestFriendlyPlanet(unit, leaveOriginPlanet);

        /// <summary>
        /// Finds all safe carriers and planets controlled by the unit's movement owner, ordered
        /// nearest first.
        /// </summary>
        /// <param name="unit">The unit requiring a destination.</param>
        /// <param name="originPlanet">
        /// The relocation's origin planet, used for reachability when no live transit position is
        /// available.
        /// </param>
        /// <param name="forceInterplanetaryTravel">
        /// Whether the calling mechanic supplies transportation regardless of the unit's mobility.
        /// </param>
        /// <param name="allowOriginPlanet">
        /// Whether the origin planet itself may receive the unit without interplanetary travel.
        /// </param>
        /// <param name="leaveOriginPlanet">Whether every destination at the origin is excluded.</param>
        /// <param name="preferFriendlyPlanets">
        /// Whether local carriers take precedence, followed by friendly planets and then remote carriers.
        /// </param>
        /// <param name="receivingContainers">The registered destinations already collected for this operation, when available.</param>
        /// <returns>The valid relocation destinations, ordered by preference and proximity.</returns>
        internal IReadOnlyList<ContainerNode> FindSafeRelocationDestinations(
            IMovable unit,
            Planet originPlanet,
            bool forceInterplanetaryTravel = false,
            bool allowOriginPlanet = false,
            bool leaveOriginPlanet = false,
            bool preferFriendlyPlanets = false,
            IEnumerable<ContainerNode> receivingContainers = null
        ) =>
            Destinations.FindSafeRelocationDestinations(
                unit,
                originPlanet,
                forceInterplanetaryTravel,
                allowOriginPlanet,
                leaveOriginPlanet,
                preferFriendlyPlanets,
                receivingContainers
            );

        /// <summary>
        /// Returns whether a live destination is safe, friendly, reachable, and able to receive a
        /// relocated unit.
        /// </summary>
        /// <param name="unit">The unit requiring a destination.</param>
        /// <param name="destination">The proposed destination.</param>
        /// <param name="originPlanet">The planet from which the unit would relocate or remain.</param>
        /// <param name="canTravelRemotely">
        /// Whether the unit or its calling mechanic can cross between planets.
        /// </param>
        /// <param name="allowOriginPlanet">
        /// Whether the origin planet itself may receive the unit without relocation.
        /// </param>
        /// <returns>True when the destination can safely receive the unit.</returns>
        internal bool CanUseSafeRelocationDestination(
            IMovable unit,
            ContainerNode destination,
            Planet originPlanet,
            bool canTravelRemotely = true,
            bool allowOriginPlanet = false
        ) =>
            Destinations.CanUseSafeRelocationDestination(
                unit,
                destination,
                originPlanet,
                canTravelRemotely,
                allowOriginPlanet
            );

        /// <summary>
        /// Returns whether every unit can use one safe destination while sharing immutable blockade
        /// observations only for this synchronous query.
        /// </summary>
        /// <param name="units">The units requiring the common destination.</param>
        /// <param name="destination">The proposed destination.</param>
        /// <param name="canTravelRemotely">
        /// Whether the units or their calling mechanic can cross between planets.
        /// </param>
        /// <param name="allowOriginPlanet">
        /// Whether each unit's origin planet may receive it without relocation.
        /// </param>
        /// <returns>True when every unit can safely use the destination.</returns>
        internal bool CanUseSafeRelocationDestination(
            IReadOnlyList<IMovable> units,
            ContainerNode destination,
            bool canTravelRemotely = true,
            bool allowOriginPlanet = false
        ) =>
            Destinations.CanUseSafeRelocationDestination(
                units,
                destination,
                canTravelRemotely,
                allowOriginPlanet
            );

        /// <summary>
        /// Resolves one friendly container that can receive an entire returning officer group.
        /// </summary>
        /// <param name="units">The officers returning together.</param>
        /// <param name="destination">The requested receiving container.</param>
        /// <returns>The accepted container, or null when any officer cannot enter it.</returns>
        internal ContainerNode ResolvePersonnelGroupDestination(
            IReadOnlyList<IMovable> units,
            ContainerNode destination
        ) => Destinations.ResolvePersonnelGroupDestination(units, destination);

        /// <summary>
        /// Resolves a destination and verifies that it can receive the unit.
        /// </summary>
        /// <param name="unit">The unit being moved.</param>
        /// <param name="destination">The requested destination.</param>
        /// <param name="resolvedDestination">The resolved destination when accepted.</param>
        /// <param name="rejectionReason">The reason the destination is rejected, or null when accepted.</param>
        /// <param name="forceInterplanetaryTravel">Whether the caller supplies transportation.</param>
        /// <returns>True if the destination can receive the unit.</returns>
        internal bool TryResolveAcceptedDestination(
            IMovable unit,
            ContainerNode destination,
            out ContainerNode resolvedDestination,
            out string rejectionReason,
            bool forceInterplanetaryTravel = false
        ) =>
            Destinations.TryResolveAcceptedDestination(
                unit,
                destination,
                out resolvedDestination,
                out rejectionReason,
                forceInterplanetaryTravel
            );

        /// <summary>
        /// Resolves a destination against children already reserved by the movement group.
        /// </summary>
        /// <param name="unit">The unit being moved.</param>
        /// <param name="destination">The requested destination.</param>
        /// <param name="reservedChildren">The children already reserved by the movement group.</param>
        /// <param name="resolvedDestination">The resolved destination when accepted.</param>
        /// <param name="rejectionReason">The reason the destination is rejected, or null when accepted.</param>
        /// <param name="forceInterplanetaryTravel">Whether the caller supplies transportation.</param>
        /// <returns>True when the destination can receive the unit.</returns>
        internal bool TryResolveAcceptedDestination(
            IMovable unit,
            ContainerNode destination,
            IReadOnlyDictionary<ContainerNode, List<ISceneNode>> reservedChildren,
            out ContainerNode resolvedDestination,
            out string rejectionReason,
            bool forceInterplanetaryTravel = false
        ) =>
            Destinations.TryResolveAcceptedDestination(
                unit,
                destination,
                reservedChildren,
                out resolvedDestination,
                out rejectionReason,
                forceInterplanetaryTravel
            );

        /// <summary>
        /// Times a ship group using its precomputed limiting drive rating.
        /// </summary>
        /// <param name="origin">The origin planet.</param>
        /// <param name="destination">The destination planet.</param>
        /// <param name="hyperdriveRating">The slowest departing ship's rating.</param>
        /// <returns>The movement duration in ticks.</returns>
        internal int CalculateShipTransitTicks(
            Planet origin,
            Planet destination,
            int hyperdriveRating
        ) => _travelTime.CalculateShipTransitTicks(origin, destination, hyperdriveRating);

        /// <summary>
        /// Returns the rating used to time an accepted strategic move.
        /// </summary>
        /// <param name="unit">The unit receiving the order.</param>
        /// <returns>The ship, fleet, or transport rating used to calculate travel time.</returns>
        internal int GetMovementHyperdrive(IMovable unit) =>
            _travelTime.GetMovementHyperdrive(unit);

        /// <summary>
        /// Calculates movement duration from one planet to another.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="origin">The origin planet.</param>
        /// <param name="destination">The destination planet.</param>
        /// <returns>The movement duration in ticks.</returns>
        internal int CalculateTransitTicks(IMovable unit, Planet origin, Planet destination) =>
            _travelTime.CalculateTransitTicks(unit, origin, destination);

        /// <summary>
        /// Calculates movement duration with a group-level personnel travel modifier.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="origin">The origin planet.</param>
        /// <param name="destination">The destination planet.</param>
        /// <param name="personnelGroup">The movement group, or null for an individual order.</param>
        /// <returns>The movement duration in ticks.</returns>
        internal int CalculateTransitTicks(
            IMovable unit,
            Planet origin,
            Planet destination,
            IReadOnlyList<IMovable> personnelGroup
        ) => _travelTime.CalculateTransitTicks(unit, origin, destination, personnelGroup);

        /// <summary>
        /// Calculates movement duration from a current position with a known origin planet.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="originPos">The current movement origin position.</param>
        /// <param name="origin">The origin planet used for local movement rules.</param>
        /// <param name="destination">The destination planet.</param>
        /// <returns>The movement duration in ticks.</returns>
        internal int CalculateTransitTicks(
            IMovable unit,
            Point originPos,
            Planet origin,
            Planet destination
        ) => _travelTime.CalculateTransitTicks(unit, originPos, origin, destination);

        /// <summary>
        /// Calculates movement duration from a current position using a group-level personnel modifier.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="originPos">The current movement origin position.</param>
        /// <param name="origin">The origin planet used for local movement rules.</param>
        /// <param name="destination">The destination planet.</param>
        /// <param name="personnelGroup">The movement group, or null for an individual order.</param>
        /// <returns>The movement duration in ticks.</returns>
        internal int CalculateTransitTicks(
            IMovable unit,
            Point originPos,
            Planet origin,
            Planet destination,
            IReadOnlyList<IMovable> personnelGroup
        ) =>
            _travelTime.CalculateTransitTicks(unit, originPos, origin, destination, personnelGroup);

        /// <summary>
        /// Calculates movement duration using a caller-supplied local movement classification.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="originPos">The current movement origin position.</param>
        /// <param name="destination">The destination planet.</param>
        /// <param name="sameSector">Whether the movement remains within one planet sector.</param>
        /// <returns>The movement duration in ticks.</returns>
        internal int CalculateTransitTicks(
            IMovable unit,
            Point originPos,
            Planet destination,
            bool sameSector
        ) => _travelTime.CalculateTransitTicks(unit, originPos, destination, sameSector);

        /// <summary>
        /// Calculates a movement group's common arrival time without discarding unfinished travel.
        /// </summary>
        /// <param name="units">The in-transit members of one movement group.</param>
        /// <param name="destination">The new destination planet.</param>
        /// <param name="previousDestination">The assigned planet before its receiving container moved, when known.</param>
        /// <returns>The longest member duration after applying the group's travel modifier.</returns>
        internal int CalculateRetargetedGroupTransitTicks(
            IReadOnlyList<IMovable> units,
            Planet destination,
            Planet previousDestination = null
        ) =>
            _travelTime.CalculateRetargetedGroupTransitTicks(
                units,
                destination,
                previousDestination
            );

        /// <summary>
        /// Resolves a running leg's endpoint through the existing instance index, using its
        /// assigned planet for movement saved without an explicit endpoint.
        /// </summary>
        /// <param name="movement">The active journey.</param>
        /// <param name="assignedDestination">The receiving container's planet before relocation.</param>
        /// <returns>The planet at the end of the running leg.</returns>
        internal Planet GetTransitLegDestination(
            MovementState movement,
            Planet assignedDestination
        ) => _travelTime.GetTransitLegDestination(movement, assignedDestination);
    }
}
