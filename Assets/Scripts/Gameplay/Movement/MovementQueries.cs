using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Evaluates movement eligibility, routes, destinations, and travel times without moving units.
    /// </summary>
    public partial class MovementQueries
    {
        private readonly GameRoot _game;
        private readonly PersonnelMovementEncounterCalculator _encounters;
        private Func<Building, bool> _completedBuildingMovementPolicy;

        /// <summary>
        /// Creates movement queries for the authoritative game state.
        /// </summary>
        /// <param name="game">The game containing the units and destinations.</param>
        public MovementQueries(GameRoot game)
        {
            _game = game;
            _encounters = new PersonnelMovementEncounterCalculator(game);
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
                CanUseSafeRelocationDestination(
                    participant,
                    returnParent,
                    missionPlanet,
                    allowOriginPlanet: true
                )
            )
                return returnParent;

            if (
                CanUseSafeRelocationDestination(
                    participant,
                    returnLocation,
                    missionPlanet,
                    allowOriginPlanet: true
                )
            )
                return returnLocation;

            return FindSafeRelocationDestinations(participant, missionPlanet).FirstOrDefault();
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
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool TryGetSelectionTransitTicks(
            IReadOnlyList<ISceneNode> items,
            ContainerNode destination,
            string ownerInstanceId,
            out int transitTicks
        )
        {
            transitTicks = 0;
            ContainerNode liveDestination = ResolveRegisteredContainer(destination);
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
                if (!CanReceiveMoveOrder(liveUnit, out _))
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

                if (!CanStartTravel(liveUnit, destinationPlanet))
                    return false;

                int unitTransitTicks =
                    IsManufacturingDestinationChange(liveUnit)
                    || ReferenceEquals(destinationPlanet, origin)
                        ? 0
                        : CalculateTransitTicks(liveUnit, origin, destinationPlanet, liveUnits);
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
                destinationPlanet = RequireDestinationPlanet(destination);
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
                        ? CanEnterHostileOrbit(unit, destination)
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
                    ownerInstanceId ?? GetMovementControlOwner(unit)
                )
            )
            {
                return false;
            }

            if (destinationPlanet == origin)
                return true;

            transitTicks = CalculateTransitTicks(unit, origin, destinationPlanet);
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

            transitTicks = CalculateRetargetedGroupTransitTicks(liveUnits, liveDestination);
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
                return CanStartTravel(unit, planet);
            }

            if (TryResolveAcceptedDestination(unit, destination, out ContainerNode accepted, out _))
            {
                destinationPlanet = RequireDestinationPlanet(accepted);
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
                    !TryResolveAcceptedDestination(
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

                if (!CanStartTravel(unit, RequireDestinationPlanet(resolvedDestination)))
                {
                    rejectionReason =
                        $"{unit.GetDisplayName()} requires working hyperdrives to travel between planets.";
                    return false;
                }

                destinationChildren.Add(unit);
                resolvedDestinations.Add(resolvedDestination);
            }

            if (!HasRequiredCapturedOfficerEscorts(units, out Officer unescortedCapturedOfficer))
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
        /// <returns>True when every unit has an accepted destination.</returns>
        internal bool TryResolvePlacementGroupDestinations(
            IReadOnlyList<IMovable> units,
            ContainerNode destination,
            out List<ContainerNode> resolvedDestinations,
            out string rejectionReason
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
                    !TryResolveAcceptedDestination(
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
                        GetMovementControlOwner(movable),
                        ownerInstanceId,
                        StringComparison.Ordinal
                    )
                    || !CanReceiveMoveOrder(movable, out rejectionReason)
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
                        GetMovementControlOwner(fleet),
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
                    || !fleetsAreMoving && !CanStartTravel(fleet, firstDestination)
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
                if (!CanStartTravel(ship, destinations[0]))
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
        /// Returns whether a unit can receive a movement order.
        /// </summary>
        /// <param name="unit">The unit to check.</param>
        /// <param name="rejectionReason">The reason the order is rejected, or null when accepted.</param>
        /// <returns>True if the unit can receive the order.</returns>
        internal bool CanReceiveMoveOrder(IMovable unit, out string rejectionReason)
        {
            rejectionReason = null;
            bool changesManufacturingDestination = IsManufacturingDestinationChange(unit);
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
        /// Returns whether a movable unit is still being manufactured.
        /// </summary>
        /// <param name="unit">The unit to inspect.</param>
        /// <returns>True if the unit is still under construction.</returns>
        private static bool IsUnderConstruction(IMovable unit)
        {
            return unit is IManufacturable manufacturable
                && manufacturable.ManufacturingStatus == ManufacturingStatus.Building;
        }

        /// <summary>
        /// Returns whether an order changes a manufacturing destination instead of initiating
        /// physical travel. A fleet containing only unfinished ships represents their shared
        /// delivery destination and therefore follows the same rule as one unfinished item.
        /// </summary>
        /// <param name="unit">The unit or fleet receiving the order.</param>
        /// <returns>True when the order only retargets manufacturing delivery.</returns>
        internal static bool IsManufacturingDestinationChange(IMovable unit)
        {
            if (IsUnderConstruction(unit))
                return true;

            if (unit is not Fleet fleet)
                return false;

            IReadOnlyList<CapitalShip> ships = fleet.GetChildren<CapitalShip>();
            return ships.Count > 0 && ships.All(IsUnderConstruction);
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
        /// Returns whether a captured officer has a valid escort in the movement group.
        /// </summary>
        /// <param name="capturedOfficer">The captured officer to check.</param>
        /// <param name="units">The units being moved together.</param>
        /// <returns>True if the group includes an escort from the captor faction.</returns>
        private static bool HasEscortForCapturedOfficer(
            Officer capturedOfficer,
            IReadOnlyCollection<IMovable> units
        )
        {
            string captorId = capturedOfficer.CaptorInstanceID;
            return !string.IsNullOrEmpty(captorId)
                && units.Any(escort => CanEscortCapturedOfficer(escort, capturedOfficer));
        }

        /// <summary>
        /// Returns whether every captured officer in a group has an escort from the captor faction.
        /// </summary>
        /// <param name="units">The units being kept or moved together.</param>
        /// <param name="unescortedCapturedOfficer">Receives the first captured officer without an escort.</param>
        /// <returns>True when every captured officer has a valid escort.</returns>
        internal static bool HasRequiredCapturedOfficerEscorts(
            IReadOnlyCollection<IMovable> units,
            out Officer unescortedCapturedOfficer
        )
        {
            foreach (Officer capturedOfficer in units.OfType<Officer>().Where(o => o.IsCaptured))
            {
                if (HasEscortForCapturedOfficer(capturedOfficer, units))
                    continue;

                unescortedCapturedOfficer = capturedOfficer;
                return false;
            }

            unescortedCapturedOfficer = null;
            return true;
        }

        /// <summary>
        /// Returns whether a unit can escort a specific captured officer during group movement.
        /// </summary>
        /// <param name="escort">The possible escort.</param>
        /// <param name="capturedOfficer">The captured officer that needs an escort.</param>
        /// <returns>True if the unit can escort the captured officer.</returns>
        private static bool CanEscortCapturedOfficer(IMovable escort, Officer capturedOfficer)
        {
            return !ReferenceEquals(escort, capturedOfficer)
                && escort.GetOwnerInstanceID() == capturedOfficer.CaptorInstanceID
                && (escort is SpecialForces || escort is Officer officer && !officer.IsCaptured);
        }

        /// <summary>
        /// Returns the faction that controls movement and arrival visibility for a unit.
        /// </summary>
        /// <param name="movable">The unit whose controlling owner should be resolved.</param>
        /// <returns>The controlling owner instance id, or null when none is available.</returns>
        internal static string GetMovementControlOwner(IMovable movable)
        {
            if (
                movable is Officer { IsCaptured: true } capturedOfficer
                && !string.IsNullOrEmpty(capturedOfficer.CaptorInstanceID)
            )
                return capturedOfficer.CaptorInstanceID;

            return movable.GetOwnerInstanceID();
        }

        /// <summary>
        /// Returns whether a unit type requires an unobstructed destination.
        /// </summary>
        /// <param name="unit">The unit requesting access.</param>
        /// <param name="destinationPlanet">The planet receiving the unit.</param>
        /// <param name="game">The campaign evaluating the blockade.</param>
        /// <returns>True when an opposing blockade prevents the unit from entering.</returns>
        internal static bool IsBlockedFromDestinationByBlockade(
            IMovable unit,
            Planet destinationPlanet,
            GameRoot game
        )
        {
            return unit is Starfighter or Regiment or Building
                && BlockadeQueries.IsBlockadedFor(
                    game,
                    destinationPlanet,
                    GetMovementControlOwner(unit)
                );
        }

        /// <summary>
        /// Returns true when the unit type is allowed to finish movement at a hostile planet.
        /// </summary>
        /// <param name="movable">The unit completing movement.</param>
        /// <param name="destination">The destination container receiving the unit.</param>
        /// <returns>True if hostile arrival is a valid end state for this unit.</returns>
        internal static bool CanEnterHostileOrbit(IMovable movable, ContainerNode destination)
        {
            if (movable is Fleet)
                return true;

            string movableOwner = GetMovementControlOwner(movable);
            if (string.IsNullOrEmpty(movableOwner))
                return false;

            return (destination as Fleet)?.GetOwnerInstanceID() == movableOwner
                || (destination as CapitalShip)?.GetOwnerInstanceID() == movableOwner;
        }

        /// <summary>
        /// Returns whether a populated destination's ownership prevents a starfighter's orbital
        /// entry.
        /// </summary>
        /// <param name="starfighter">The starfighter entering orbit.</param>
        /// <param name="destination">The destination container receiving the unit.</param>
        /// <param name="destinationPlanet">The planet containing the destination.</param>
        /// <returns>True when the destination is hostile and cannot receive the unit in orbit.</returns>
        internal static bool HasStarfighterOwnerConflict(
            Starfighter starfighter,
            ContainerNode destination,
            Planet destinationPlanet
        )
        {
            string destinationOwner = destinationPlanet.GetOwnerInstanceID();
            return destinationOwner != GetMovementControlOwner(starfighter)
                && !string.IsNullOrEmpty(destinationOwner)
                && !CanEnterHostileOrbit(starfighter, destination);
        }

        /// <summary>
        /// Returns whether a unit can cross interplanetary space under its own power.
        /// A fleet needs a working hyperdrive on every completed ship accompanying it.
        /// </summary>
        /// <param name="unit">The unit attempting to travel.</param>
        /// <returns>True when the unit has a valid interplanetary movement source.</returns>
        internal static bool CanTravelBetweenPlanets(IMovable unit)
        {
            return unit switch
            {
                Starfighter fighter => fighter.GetOperationalHyperdrive() > 0,
                CapitalShip capitalShip => capitalShip.GetOperationalHyperdrive() > 0,
                Fleet fleet => CanFleetTravel(fleet, requireWorkingHyperdrive: true),
                _ => unit != null,
            };
        }

        /// <summary>
        /// Checks whether a ship or fleet can start a new journey under its own power.
        /// </summary>
        /// <param name="unit">The unit receiving the move.</param>
        /// <param name="destination">The requested destination planet.</param>
        /// <returns>True when the move can start.</returns>
        internal static bool CanStartTravel(IMovable unit, Planet destination)
        {
            Planet origin = unit?.GetParentOfType<Planet>();
            if (
                unit is not (CapitalShip or Fleet or Starfighter)
                || origin == destination
                || (
                    destination?.InstanceID is { Length: > 0 }
                    && origin?.InstanceID == destination.InstanceID
                )
                || IsManufacturingDestinationChange(unit)
                || unit.GetTransitMovement() != null
            )
                return true;

            return unit switch
            {
                CapitalShip ship => ship.GetOperationalHyperdrive() > 0,
                Fleet fleet => CanFleetTravel(fleet, requireWorkingHyperdrive: false),
                _ => !HasDisabledHyperdrives(unit),
            };
        }

        /// <summary>
        /// Determines whether loss of every rated drive strands a ship or one of a fleet's ready ships.
        /// </summary>
        /// <param name="unit">The ship or fleet to check.</param>
        /// <returns>True when disabled hyperdrives prevent departure.</returns>
        public static bool HasDisabledHyperdrives(IMovable unit)
        {
            return unit switch
            {
                CapitalShip ship => HasDisabledHyperdrives(ship.Components),
                Starfighter fighter => HasDisabledHyperdrives(fighter.Components),
                Fleet fleet => fleet
                    .GetOperationalCapitalShips()
                    .Any(ship => HasDisabledHyperdrives(ship.Components)),
                _ => false,
            };
        }

        /// <summary>
        /// Checks that every completed ship accompanying the fleet has a working drive.
        /// </summary>
        /// <param name="fleet">The fleet attempting to travel.</param>
        /// <param name="requireWorkingHyperdrive">Whether the fleet needs a rated drive of its own.</param>
        /// <returns>Whether the fleet meets the drive requirements for travel.</returns>
        internal static bool CanFleetTravel(Fleet fleet, bool requireWorkingHyperdrive)
        {
            bool hasWorkingHyperdrive = false;
            foreach (CapitalShip ship in fleet.GetChildren<CapitalShip>())
            {
                if (
                    ship.ManufacturingStatus != ManufacturingStatus.Complete
                    || ship.Movement != null
                )
                    continue;

                int hyperdrive = ship.GetOperationalHyperdrive();
                if (hyperdrive <= 0)
                    return false;

                if (hyperdrive > 0 && ship.CurrentHullStrength > 0)
                    hasWorkingHyperdrive = true;
            }
            return !requireWorkingHyperdrive || hasWorkingHyperdrive;
        }

        /// <summary>
        /// Checks whether the ship has rated hyperdrives and all are disabled.
        /// </summary>
        /// <param name="components">The ship's equipment.</param>
        /// <returns>Whether disabling the drives has stranded the ship.</returns>
        private static bool HasDisabledHyperdrives(ShipComponentCollection components) =>
            components.GetHyperdriveRating(operationalOnly: true) == 0
            && components.GetHyperdriveRating(operationalOnly: false) > 0;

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
        /// <returns>The complete encounter odds in scene traversal order.</returns>
        internal PersonnelMovementEncounterOdds GetPersonnelEncounterOdds(
            IReadOnlyList<IMissionParticipant> participants,
            Planet planet,
            PersonnelMovementEncounterLocation location
        ) => _encounters.Calculate(participants, planet, location);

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
        internal ContainerNode ResolveRegisteredContainer(ContainerNode node)
        {
            return string.IsNullOrEmpty(node?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<ContainerNode>(node.InstanceID);
        }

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
        /// Returns the planet that contains a movement destination.
        /// </summary>
        /// <param name="destination">The destination to resolve.</param>
        /// <returns>The planet containing the destination.</returns>
        internal static Planet RequireDestinationPlanet(ContainerNode destination)
        {
            Planet destinationPlanet =
                destination as Planet ?? destination.GetParentOfType<Planet>();
            if (destinationPlanet != null)
                return destinationPlanet;

            throw new InvalidOperationException(
                $"Destination {destination.GetDisplayName()} is not at a planet location. "
                    + "All movement must resolve to a planet."
            );
        }
    }
}
