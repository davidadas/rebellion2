using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Mathematics;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Evaluates movement eligibility, routes, destinations, and travel times without moving units.
    /// </summary>
    public class MovementQueries
    {
        private readonly GameRoot _game;
        private readonly IReadOnlyList<FactionSetup> _factionSetups;
        private Func<Building, bool> _completedBuildingMovementPolicy;

        /// <summary>
        /// Creates movement queries for the authoritative game state.
        /// </summary>
        /// <param name="game">The game containing the units and destinations.</param>
        /// <param name="generation">The campaign's starting locations, when available.</param>
        public MovementQueries(GameRoot game, GameGenerationConfig generation = null)
        {
            _game = game;
            _factionSetups = generation?.GalaxyClassification?.FactionSetups;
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
        /// Finds a compatible surviving carrier in the removed ship's fleet.
        /// </summary>
        /// <param name="occupant">The occupant requiring recovery.</param>
        /// <param name="fleet">The surviving fleet.</param>
        /// <returns>The first compatible carrier, or null.</returns>
        internal static CapitalShip FindFleetRecoveryCarrier(IMovable occupant, Fleet fleet)
        {
            return fleet
                ?.GetOperationalCapitalShips()
                .OrderBy(ship => ship.InstanceID, StringComparer.Ordinal)
                .FirstOrDefault(ship => ship.CanAcceptChild(occupant));
        }

        /// <summary>
        /// Finds a return post for a traveler whose receiving ship or surface was lost.
        /// A remaining carrier in the receiving fleet can take over the same journey.
        /// </summary>
        /// <param name="unit">The traveler whose destination was lost.</param>
        /// <param name="planet">The system where the destination was lost.</param>
        /// <param name="systems">The active systems in map order.</param>
        /// <param name="fleet">The remaining receiving fleet, if any.</param>
        /// <returns>The new destination, or null when the controlling faction has no route.</returns>
        internal ContainerNode FindPersonnelReturn(
            IMissionParticipant unit,
            Planet planet,
            IReadOnlyList<Planet> systems,
            Fleet fleet
        )
        {
            string owner = GetMovementControlOwner(unit);
            if (
                fleet?.OwnerInstanceID == owner
                && FindFleetRecoveryCarrier(unit, fleet) is CapitalShip ship
            )
                return ship;

            ContainerNode previous = GetPreviousLocation(unit);
            if (CanUseSafeRelocationDestination(unit, previous, planet))
                return previous;

            if (
                !planet.IsDestroyed
                && planet.OwnerInstanceID == owner
                && planet.CanAcceptChild(unit)
            )
                return planet;

            return FindRecoveryShip(planet, owner)
                ?? FindRemoteOfficerRecovery(owner, planet, systems, unit);
        }

        /// <summary>
        /// Finds a stationary ship that can take on officers of the specified faction.
        /// </summary>
        /// <param name="planet">The system being searched.</param>
        /// <param name="ownerID">The survivors' faction.</param>
        /// <returns>The first available ship, or null if none can receive the officers.</returns>
        internal static CapitalShip FindRecoveryShip(Planet planet, string ownerID)
        {
            foreach (Fleet fleet in planet.DirectOrbitalFleets)
            {
                if (!fleet.IsActive() || fleet.OwnerInstanceID != ownerID || fleet.Movement != null)
                    continue;

                CapitalShip ship = fleet.GetOperationalCapitalShips().FirstOrDefault();
                if (ship != null)
                    return ship;
            }

            return null;
        }

        /// <summary>
        /// Keeps existing custody during a transfer, otherwise identifies the occupier or sole opponent.
        /// </summary>
        /// <param name="ownerID">The system's controller after the loss, or null for a neutral system.</param>
        /// <param name="officer">A member of the stranded party.</param>
        /// <returns>The captor, or null if no single faction can be identified.</returns>
        internal Faction FindStrandedCaptor(string ownerID, Officer officer)
        {
            if (officer.IsCaptured && !string.IsNullOrEmpty(officer.CaptorInstanceID))
                return _game.GetFactionByOwnerInstanceID(officer.CaptorInstanceID);
            if (!string.IsNullOrEmpty(ownerID))
                return _game.GetFactionByOwnerInstanceID(ownerID);

            Faction opponent = null;
            foreach (Faction faction in _game.GetFactions())
            {
                if (faction.InstanceID == officer.OwnerInstanceID)
                    continue;
                if (opponent != null)
                    return null;
                opponent = faction;
            }
            return opponent;
        }

        /// <summary>
        /// Locates the faction's fixed starting world even after a change of control.
        /// A mobile headquarters does not change the origin of off-map returns.
        /// </summary>
        /// <param name="ownerID">The returning officer's faction.</param>
        /// <param name="planets">The active galaxy in map order.</param>
        /// <returns>The configured world, or null for a map with no fixed start.</returns>
        private Planet GetReturnOrigin(string ownerID, IReadOnlyList<Planet> planets)
        {
            string typeID = _factionSetups
                ?.FirstOrDefault(setup => setup.FactionID == ownerID)
                ?.StartingPlanets?.FirstOrDefault(start =>
                    !start.PickFromRim && !string.IsNullOrEmpty(start.PlanetTypeID)
                )
                ?.PlanetTypeID;
            return typeID == null
                ? null
                : planets.FirstOrDefault(planet => planet.TypeID == typeID);
        }

        /// <summary>
        /// Gets the whole distance used to rank personnel destinations and time their journeys.
        /// Exact powers of two above one close the preceding distance band.
        /// </summary>
        /// <param name="distance">The unrounded distance between the endpoints.</param>
        /// <returns>The personnel travel distance before speed modifiers.</returns>
        private static int GetPersonnelDistance(double distance)
        {
            int whole = (int)distance;
            bool isBoundary = whole > 1 && distance == whole && (whole & (whole - 1)) == 0;
            return isBoundary ? whole - 1 : whole;
        }

        /// <summary>
        /// Searches for an open friendly world, then a fleet, then a blockaded friendly world.
        /// Distance orders the candidates within each group.
        /// </summary>
        /// <param name="ownerID">The survivors' faction.</param>
        /// <param name="origin">The departure system, or null for a return from prison.</param>
        /// <param name="planets">The live systems shared by the recovery parties.</param>
        /// <param name="traveler">A traveler who must be accepted by the receiving planet.</param>
        /// <returns>A receiving world or ship, or null when no route exists.</returns>
        internal ContainerNode FindRemoteOfficerRecovery(
            string ownerID,
            Planet origin,
            IReadOnlyList<Planet> planets,
            IMovable traveler = null
        )
        {
            Planet reference = origin ?? GetReturnOrigin(ownerID, planets);
            Planet open = null;
            Planet blockaded = null;
            CapitalShip pickup = null;
            int openDistance = int.MaxValue;
            int blockadedDistance = int.MaxValue;
            int pickupDistance = int.MaxValue;

            // Keep the first world in map order at each equal distance.
            foreach (Planet planet in planets)
            {
                if (planet == origin)
                    continue;

                int distance =
                    reference == null
                        ? 0
                        : GetPersonnelDistance(planet.GetRawDistanceTo(reference));
                if (distance >= openDistance)
                    continue;

                if (
                    !planet.IsDestroyed
                    && planet.OwnerInstanceID == ownerID
                    && (traveler == null || planet.CanAcceptChild(traveler))
                )
                {
                    if (!BlockadeQueries.IsBlockadedFor(_game, planet, ownerID))
                    {
                        open = planet;
                        openDistance = distance;
                        continue;
                    }
                    if (distance < blockadedDistance)
                    {
                        blockaded = planet;
                        blockadedDistance = distance;
                    }
                }

                if (
                    open == null
                    && distance < pickupDistance
                    && FindRecoveryShip(planet, ownerID) is CapitalShip ship
                )
                {
                    pickup = ship;
                    pickupDistance = distance;
                }
            }

            return (ContainerNode)open ?? (ContainerNode)pickup ?? blockaded;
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
                || movables
                    .OfType<Starfighter>()
                    .Any(fighter => !string.IsNullOrEmpty(fighter.RaidOriginPlanetInstanceID))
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
        public bool TryGetTransitTicks(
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
        public bool TryEstimateRetargetedTransitTicks(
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
        public bool TryEstimateRetargetedTransitTicks(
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
            if (
                destination is Planet raidTarget
                && units
                    .OfType<Starfighter>()
                    .Any(fighter => CanStartStarfighterRaid(fighter, raidTarget))
                && units.Any(unit => unit is not Starfighter)
            )
            {
                rejectionReason = "Only unaccompanied starfighter squadrons can form a raid.";
                return false;
            }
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
        internal static bool HasEscortForCapturedOfficer(
            Officer capturedOfficer,
            IEnumerable<ISceneNode> units
        )
        {
            string captorId = capturedOfficer.CaptorInstanceID;
            return !string.IsNullOrEmpty(captorId)
                && units
                    .OfType<IMovable>()
                    .Any(escort => CanEscortCapturedOfficer(escort, capturedOfficer));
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
            if (
                unit is Starfighter fighter
                && (
                    !string.IsNullOrEmpty(fighter.RaidOriginPlanetInstanceID)
                    || CanStartStarfighterRaid(fighter, destinationPlanet)
                )
            )
                return false;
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
            if (
                movable is Starfighter fighter
                && destination is Planet
                && !string.IsNullOrEmpty(fighter.RaidOriginPlanetInstanceID)
            )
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
        /// Tries the previous location first, then friendly planets by proximity to the rejected destination.
        /// </summary>
        /// <param name="headquarters">The headquarters in transit.</param>
        /// <param name="destination">The destination that became unsafe.</param>
        /// <returns>A safe friendly planet with space for the headquarters, or null.</returns>
        internal Planet FindHeadquartersDiversion(Building headquarters, Planet destination)
        {
            if (
                GetPreviousLocation(headquarters) is Planet origin
                && CanUseSafeRelocationDestination(headquarters, origin, destination)
            )
                return origin;

            return _game
                .GetSceneNodesByType<Planet>()
                .Where(planet => CanUseSafeRelocationDestination(headquarters, planet, destination))
                .OrderBy(planet => planet.GetRawDistanceTo(destination.GetPosition()))
                .ThenBy(planet => planet.InstanceID, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        /// <summary>
        /// Checks the assigned ship, fleet and system, then the previous base and nearby systems.
        /// </summary>
        /// <param name="unit">The incoming fighter or regiment.</param>
        /// <param name="destinationPlanet">The system the unit was traveling to.</param>
        /// <param name="fleet">The surviving fleet when the assigned ship has been removed.</param>
        /// <returns>The first valid destination, or null when none exists.</returns>
        internal ContainerNode FindInboundDiversion(
            IMovable unit,
            Planet destinationPlanet,
            Fleet fleet = null
        )
        {
            Fleet departingFleet = fleet?.Movement != null ? fleet : null;
            ContainerNode assigned = unit.GetParent() as ContainerNode;
            if (assigned is CapitalShip ship)
            {
                if (CanReceiveRelocatedUnit(unit, ship))
                    return ship;
                fleet ??= ship.GetParent() as Fleet;
            }

            // The fleet can have started withdrawing before its carrier loss is published.
            // Existing reinforcements can still follow a surviving ship in that fleet.
            ContainerNode local =
                departingFleet != null
                && departingFleet.GetOwnerInstanceID() == unit.GetOwnerInstanceID()
                    ? FindInboundCarrier(
                        unit,
                        departingFleet
                            .GetOperationalCapitalShips()
                            .Where(ship => ship.CanAcceptChild(unit))
                    )
                    : FindInboundDestination(unit, fleet);
            local ??= FindInboundDestination(unit, destinationPlanet);
            if (local != null)
                return local;

            ContainerNode previous = unit
                is IManufacturable { ManufacturingStatus: ManufacturingStatus.Building } order
                ? _game.GetSceneNodeByInstanceID<Planet>(order.ProducerPlanetID)
                : GetPreviousLocation(unit);
            if (previous != assigned)
            {
                for (
                    ContainerNode context = previous;
                    context != null;
                    context = context.GetParent() as ContainerNode
                )
                {
                    ContainerNode destination = FindInboundDestination(unit, context);
                    if (destination != null)
                        return destination;
                    if (context is Planet)
                        break;
                }
            }

            string owner = unit.GetOwnerInstanceID();
            List<Planet> planets = _game
                .GetSceneNodesByType<Planet>()
                .Where(planet => !planet.IsDestroyed)
                .OrderBy(planet => planet.GetRawDistanceTo(destinationPlanet.GetPosition()))
                .ToList();
            Planet friendly = planets.FirstOrDefault(planet =>
                planet.GetOwnerInstanceID() == owner && CanLandInboundUnit(unit, planet)
            );
            if (friendly != null)
                return friendly;

            // A friendly fleet can receive units even in hostile orbit.
            foreach (Planet planet in planets)
            {
                foreach (Fleet candidate in planet.GetChildren<Fleet>())
                {
                    ContainerNode destination = FindInboundDestination(unit, candidate);
                    if (destination != null)
                        return destination;
                }
            }

            return unit is Regiment
                ? planets.FirstOrDefault(planet =>
                    string.IsNullOrEmpty(planet.GetOwnerInstanceID())
                    && CanLandInboundUnit(unit, planet)
                )
                : null;
        }

        /// <summary>
        /// Friendly outposts can receive diversions before colonization. Only troops can
        /// divert to an explored, unpopulated neutral world.
        /// </summary>
        /// <param name="unit">The incoming fighter or regiment.</param>
        /// <param name="planet">The potential landing site.</param>
        /// <returns>Whether the unit can land on the surface.</returns>
        private bool CanLandInboundUnit(IMovable unit, Planet planet)
        {
            string owner = unit.GetOwnerInstanceID();
            if (string.IsNullOrEmpty(owner) || !planet.CanAcceptChild(unit))
                return false;
            if (planet.GetOwnerInstanceID() == owner)
                return !BlockadeQueries.IsBlockadedFor(_game, planet, owner);
            return CanLandDivertedRegiment(unit, planet);
        }

        /// <summary>
        /// Checks the neutral landing exception shared by diversion, production and dispatch.
        /// New manufacturing orders still require an owned surface destination.
        /// </summary>
        /// <param name="unit">The reinforcement being redirected or delivered.</param>
        /// <param name="destination">The assigned landing site.</param>
        /// <returns>True for a regiment landing on a known, empty and unclaimed world.</returns>
        internal static bool CanLandDivertedRegiment(IMovable unit, ContainerNode destination) =>
            unit is Regiment
            && destination is Planet { IsDestroyed: false, IsColonized: false } planet
            && string.IsNullOrEmpty(planet.GetOwnerInstanceID())
            && !string.IsNullOrEmpty(unit.GetOwnerInstanceID())
            && planet.WasVisitedBy(unit.GetOwnerInstanceID());

        /// <summary>
        /// Resolves the last visited container retained by a movement, including older deliveries.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <returns>The previous live container, or null if it was cleared or removed.</returns>
        internal ContainerNode GetPreviousLocation(IMovable unit)
        {
            if (unit == null)
                return null;
            string previousLocationID = unit.Movement?.PreviousLocationInstanceID;
            if (previousLocationID == null)
                previousLocationID =
                    unit
                        is IManufacturable
                        {
                            ManufacturingStatus: ManufacturingStatus.Delivering
                        } delivery
                    && !string.IsNullOrEmpty(delivery.ProducerPlanetID)
                        ? delivery.ProducerPlanetID
                        : unit.LastParentInstanceID;
            return _game.GetSceneNodeByInstanceID<ContainerNode>(previousLocationID);
        }

        /// <summary>
        /// Chooses a valid surface first, then the ship with the most room for this unit.
        /// </summary>
        /// <param name="unit">The incoming fighter or regiment.</param>
        /// <param name="context">The ship, fleet or planetary system to search.</param>
        /// <returns>The accepting container, or null when this location cannot receive the unit.</returns>
        private ContainerNode FindInboundDestination(IMovable unit, ContainerNode context)
        {
            if (context == null || ResolveRegisteredContainer(context) == null)
                return null;
            string owner = unit.GetOwnerInstanceID();
            if (context is CapitalShip carrier)
                return CanReceiveRelocatedUnit(unit, carrier) ? carrier : null;
            if (
                context is Fleet fleet
                && (fleet.Movement != null || fleet.GetOwnerInstanceID() != owner)
            )
                return null;
            if (context is Planet planet && CanLandInboundUnit(unit, planet))
                return planet;
            if (context is not Planet && context is not Fleet)
                return null;
            return FindInboundCarrier(
                unit,
                context
                    .GetChildren<CapitalShip>(recursive: true)
                    .Where(ship => CanReceiveRelocatedUnit(unit, ship))
            );
        }

        /// <summary>
        /// Chooses the eligible ship with the most space for the incoming unit.
        /// </summary>
        /// <param name="unit">The incoming fighter or regiment.</param>
        /// <param name="ships">Eligible ships in fleet order.</param>
        /// <returns>The ship with the most remaining berths, or null when none can receive the unit.</returns>
        private static CapitalShip FindInboundCarrier(IMovable unit, IEnumerable<CapitalShip> ships)
        {
            return ships
                .OrderByDescending(ship =>
                    unit is Regiment
                        ? ship.GetExcessRegimentCapacity()
                        : ship.GetExcessStarfighterCapacity()
                )
                .FirstOrDefault();
        }

        /// <summary>
        /// Determines whether a unit has a valid friendly evacuation destination.
        /// </summary>
        /// <param name="unit">The unit that would evacuate.</param>
        /// <param name="leaveOriginPlanet">Whether destinations at the current planet are excluded.</param>
        /// <returns>True when at least one safe container can receive the unit.</returns>
        internal bool CanEvacuateToNearestFriendlyPlanet(
            IMovable unit,
            bool leaveOriginPlanet = false
        )
        {
            if (unit == null)
                return false;
            if (!CanTravelBetweenPlanets(unit))
                return false;

            Planet currentPlanet = unit.GetParentOfType<Planet>();
            return FindSafeRelocationDestinations(
                    unit,
                    currentPlanet,
                    leaveOriginPlanet: leaveOriginPlanet
                )
                .Any();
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
        /// Checks whether a fighter can raid the destination planet.
        /// </summary>
        /// <param name="fighter">The fighter attempting the raid.</param>
        /// <param name="destination">The proposed target planet.</param>
        /// <returns>True when the fighter and destination meet raid requirements.</returns>
        internal static bool CanStartStarfighterRaid(Starfighter fighter, Planet destination)
        {
            if (
                fighter.GetParent() is not Planet origin
                || destination == null
                || destination == origin
                || destination.IsDestroyed
                || origin.IsDestroyed
                || origin.GetOwnerInstanceID() != fighter.GetOwnerInstanceID()
                || destination.GetOwnerInstanceID() == fighter.GetOwnerInstanceID()
                || fighter.ManufacturingStatus != ManufacturingStatus.Complete
                || fighter.Movement != null
                || fighter.CurrentSquadronSize <= 0
                || !string.IsNullOrEmpty(fighter.RaidOriginPlanetInstanceID)
                || fighter.GetOperationalHyperdrive() <= 0
            )
                return false;
            PlanetSector sector = origin.GetParentOfType<PlanetSector>();
            return sector != null
                && ReferenceEquals(sector, destination.GetParentOfType<PlanetSector>());
        }

        /// <summary>
        /// Finds the raid origin or a safe fallback for a returning fighter.
        /// </summary>
        /// <param name="fighter">The returning fighter.</param>
        /// <returns>The return planet, or null when none is reachable.</returns>
        internal Planet GetStarfighterRaidReturnPlanet(Starfighter fighter)
        {
            if (fighter.GetOperationalHyperdrive() <= 0)
                return null;
            Planet origin = _game.GetSceneNodeByInstanceID<Planet>(
                fighter.RaidOriginPlanetInstanceID
            );
            if (
                origin?.IsDestroyed == false
                && origin.GetOwnerInstanceID() == fighter.GetOwnerInstanceID()
            )
                return origin;
            return FindSafeRelocationDestinations(
                    fighter,
                    fighter.GetParentOfType<Planet>(),
                    leaveOriginPlanet: true
                )
                .OfType<Planet>()
                .FirstOrDefault();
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
                if (!ship.IsAtAssignedContainer())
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
        )
        {
            if (unit == null)
                return Array.Empty<ContainerNode>();

            string ownerInstanceId = GetMovementControlOwner(unit);
            if (string.IsNullOrEmpty(ownerInstanceId))
                return Array.Empty<ContainerNode>();

            Point originPosition =
                unit.GetTransitMovement()?.CurrentPosition
                ?? originPlanet?.GetPosition()
                ?? unit.GetPosition();
            bool canTravelRemotely =
                forceInterplanetaryTravel
                || unit.GetTransitMovement() != null
                || CanTravelBetweenPlanets(unit);

            receivingContainers ??= _game
                .GetSceneNodesByType<Planet>()
                .Cast<ContainerNode>()
                .Concat(_game.GetSceneNodesByType<CapitalShip>());

            return receivingContainers
                .Where(destination =>
                    !leaveOriginPlanet || RequireDestinationPlanet(destination) != originPlanet
                )
                .Where(destination =>
                    CanUseSafeRelocationDestination(
                        unit,
                        destination,
                        originPlanet,
                        canTravelRemotely,
                        allowOriginPlanet
                    )
                )
                .Select(destination => new
                {
                    Destination = destination,
                    Planet = RequireDestinationPlanet(destination),
                })
                .OrderBy(candidate => preferFriendlyPlanets && candidate.Planet != originPlanet)
                .ThenBy(candidate => preferFriendlyPlanets && candidate.Destination is CapitalShip)
                .ThenBy(candidate => candidate.Planet.GetRawDistanceTo(originPosition))
                .ThenBy(candidate => candidate.Destination is CapitalShip ? 0 : 1)
                .ThenBy(candidate => candidate.Destination.InstanceID, StringComparer.Ordinal)
                .Select(candidate => candidate.Destination)
                .ToList();
        }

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
        )
        {
            return CanUseSafeRelocationDestination(
                unit,
                destination,
                originPlanet,
                canTravelRemotely,
                allowOriginPlanet,
                null
            );
        }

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
        )
        {
            if (units == null)
                return false;

            Dictionary<(Planet Planet, string FactionInstanceId), bool> blockades =
                units.Count > 1 ? new() : null;
            foreach (IMovable unit in units)
                if (
                    !CanUseSafeRelocationDestination(
                        unit,
                        destination,
                        unit.GetParentOfType<Planet>(),
                        canTravelRemotely,
                        allowOriginPlanet,
                        blockades
                    )
                )
                    return false;
            return true;
        }

        /// <summary>
        /// Evaluates one relocation destination with optional query-local blockade reuse.
        /// </summary>
        /// <param name="unit">The unit requiring a destination.</param>
        /// <param name="destination">The proposed destination.</param>
        /// <param name="originPlanet">The planet from which the unit would relocate or remain.</param>
        /// <param name="canTravelRemotely">Whether the unit can cross between planets.</param>
        /// <param name="allowOriginPlanet">Whether the origin planet may receive the unit.</param>
        /// <param name="blockades">Optional blockade results shared within one synchronous query.</param>
        /// <returns>True when the destination can safely receive the unit.</returns>
        private bool CanUseSafeRelocationDestination(
            IMovable unit,
            ContainerNode destination,
            Planet originPlanet,
            bool canTravelRemotely,
            bool allowOriginPlanet,
            Dictionary<(Planet Planet, string FactionInstanceId), bool> blockades
        )
        {
            if (unit == null || destination == null)
                return false;

            ContainerNode liveDestination = ResolveRegisteredContainer(destination);
            if (liveDestination == null)
                return false;

            bool isAllowedOrigin =
                allowOriginPlanet && ReferenceEquals(liveDestination, originPlanet);
            if (ReferenceEquals(unit.GetParent(), liveDestination) && !isAllowedOrigin)
                return false;

            string ownerInstanceId = GetMovementControlOwner(unit);
            if (string.IsNullOrEmpty(ownerInstanceId))
                return false;

            Planet destinationPlanet =
                liveDestination as Planet ?? liveDestination.GetParentOfType<Planet>();
            if (
                destinationPlanet?.IsDestroyed != false
                || IsBlockadedFor(destinationPlanet, ownerInstanceId, blockades)
                    && (destinationPlanet != originPlanet || liveDestination is Planet)
                || liveDestination == originPlanet && !allowOriginPlanet
                || destinationPlanet != originPlanet && !canTravelRemotely
            )
                return false;

            return CanReceiveRelocatedUnit(unit, liveDestination);
        }

        /// <summary>
        /// Returns whether a registered friendly container is operational and has room for a unit.
        /// </summary>
        /// <param name="unit">The unit requiring a destination.</param>
        /// <param name="destination">The proposed receiving container.</param>
        /// <returns>True when the container can receive or retain this unit.</returns>
        private bool CanReceiveRelocatedUnit(IMovable unit, ContainerNode destination)
        {
            ContainerNode liveDestination = ResolveRegisteredContainer(destination);
            Planet planet = liveDestination as Planet ?? liveDestination?.GetParentOfType<Planet>();
            if (planet?.IsDestroyed != false)
                return false;
            string ownerInstanceId = GetMovementControlOwner(unit);
            if (string.IsNullOrEmpty(ownerInstanceId))
                return false;
            bool isFriendlyDestination = liveDestination switch
            {
                Planet destinationPlanet => destinationPlanet.GetOwnerInstanceID()
                    == ownerInstanceId
                    && (destinationPlanet.IsColonized || unit is Officer { IsCaptured: false }),
                CapitalShip ship => ship.GetOwnerInstanceID() == ownerInstanceId
                    && ship.ManufacturingStatus == ManufacturingStatus.Complete
                    && ((IMovable)ship).GetTransitMovement() == null,
                _ => false,
            };

            return isFriendlyDestination
                && (
                    ReferenceEquals(unit.GetParent(), liveDestination)
                    || liveDestination.CanAcceptChild(unit)
                );
        }

        /// <summary>
        /// Resolves one friendly container that can receive an entire returning officer group.
        /// </summary>
        /// <param name="units">The officers returning together.</param>
        /// <param name="destination">The requested receiving container.</param>
        /// <returns>The accepted container, or null when any officer cannot enter it.</returns>
        internal ContainerNode ResolvePersonnelGroupDestination(
            IReadOnlyList<IMovable> units,
            ContainerNode destination
        )
        {
            ContainerNode resolved = ResolveMoveDestination(units[0], destination, null);
            return resolved != null && units.All(unit => CanReceiveRelocatedUnit(unit, resolved))
                ? resolved
                : null;
        }

        /// <summary>
        /// Returns a blockade result, optionally reusing the result within one synchronous query.
        /// </summary>
        /// <param name="planet">The destination planet.</param>
        /// <param name="factionInstanceId">The faction whose access is evaluated.</param>
        /// <param name="blockades">Optional query-local blockade results.</param>
        /// <returns>True when another faction blockades the planet.</returns>
        private bool IsBlockadedFor(
            Planet planet,
            string factionInstanceId,
            Dictionary<(Planet Planet, string FactionInstanceId), bool> blockades
        )
        {
            if (blockades == null)
                return BlockadeQueries.IsBlockadedFor(_game, planet, factionInstanceId);

            var key = (planet, factionInstanceId);
            if (!blockades.TryGetValue(key, out bool isBlockaded))
            {
                isBlockaded = BlockadeQueries.IsBlockadedFor(_game, planet, factionInstanceId);
                blockades.Add(key, isBlockaded);
            }
            return isBlockaded;
        }

        /// <summary>
        /// Resolves a requested destination into the node that should receive the unit.
        /// </summary>
        /// <param name="unit">The unit being moved.</param>
        /// <param name="destination">The requested destination.</param>
        /// <param name="reservedChildren">The children already reserved by the movement group.</param>
        /// <returns>The node that should receive the unit, or null if none is available.</returns>
        private ContainerNode ResolveMoveDestination(
            IMovable unit,
            ContainerNode destination,
            IReadOnlyDictionary<ContainerNode, List<ISceneNode>> reservedChildren
        )
        {
            if (destination is Fleet targetFleet && !(unit is Fleet) && !(unit is CapitalShip))
                return ResolveFleetTarget(unit, targetFleet, reservedChildren);

            return destination;
        }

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
        )
        {
            return TryResolveAcceptedDestination(
                unit,
                destination,
                null,
                out resolvedDestination,
                out rejectionReason,
                forceInterplanetaryTravel
            );
        }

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
        )
        {
            rejectionReason = null;
            resolvedDestination = ResolveMoveDestination(unit, destination, reservedChildren);
            if (resolvedDestination == null)
            {
                rejectionReason =
                    $"no capacity in {destination.GetDisplayName()} for {unit.GetDisplayName()}";
                return false;
            }

            if (
                unit is Starfighter raider
                && resolvedDestination is Planet raidTarget
                && raidTarget != unit.GetParentOfType<Planet>()
                && raidTarget.GetOwnerInstanceID() != unit.GetOwnerInstanceID()
            )
            {
                if (CanStartStarfighterRaid(raider, raidTarget))
                    return true;
                rejectionReason = $"{unit.GetDisplayName()} cannot raid that planet.";
                return false;
            }

            if (
                unit is Regiment { ManufacturingStatus: ManufacturingStatus.Complete }
                && resolvedDestination is CapitalShip ship
                && unit.GetParent() != ship
                && ((IMovable)ship).GetTransitMovement() != null
            )
            {
                rejectionReason = $"{ship.GetDisplayName()} is still in transit.";
                return false;
            }

            if (!CanMoveToUncolonizedPlanet(unit, resolvedDestination))
            {
                rejectionReason =
                    $"{unit.GetDisplayName()} cannot land at uncolonized {resolvedDestination.GetDisplayName()}.";
                return false;
            }

            Planet destinationPlanet = RequireDestinationPlanet(resolvedDestination);
            if (!forceInterplanetaryTravel && !CanStartTravel(unit, destinationPlanet))
            {
                rejectionReason =
                    unit is Fleet
                        ? $"A ship in {unit.GetDisplayName()} has no working hyperdrive."
                        : $"{unit.GetDisplayName()} has no working hyperdrive.";
                return false;
            }
            if (IsBlockedFromDestinationByBlockade(unit, destinationPlanet, _game))
            {
                rejectionReason =
                    $"{unit.GetDisplayName()} cannot enter the enemy blockade at {destinationPlanet.GetDisplayName()}.";
                return false;
            }

            if (
                unit is Starfighter starfighter
                && HasStarfighterOwnerConflict(starfighter, resolvedDestination, destinationPlanet)
            )
            {
                rejectionReason =
                    $"{unit.GetDisplayName()} cannot enter hostile orbit at {destinationPlanet.GetDisplayName()}.";
                return false;
            }

            if (CanAcceptReservedChild(resolvedDestination, unit, reservedChildren))
                return true;

            rejectionReason =
                $"{resolvedDestination.GetDisplayName()} cannot accept {unit.GetDisplayName()}";
            return false;
        }

        /// <summary>
        /// Checks whether a move can place the unit on an uncolonized planet.
        /// </summary>
        /// <param name="unit">The unit being moved.</param>
        /// <param name="destination">The requested destination.</param>
        /// <returns>True if the move is allowed for the uncolonized planet rule.</returns>
        private static bool CanMoveToUncolonizedPlanet(IMovable unit, ContainerNode destination)
        {
            if (unit.GetParent() == destination)
                return true;

            if (destination is not Planet destinationPlanet || destinationPlanet.IsColonized)
                return true;

            if (
                unit is Starfighter fighter
                && fighter.RaidOriginPlanetInstanceID == destinationPlanet.InstanceID
                && destinationPlanet.GetOwnerInstanceID() == fighter.GetOwnerInstanceID()
            )
                return true;

            if (unit is Fleet)
                return true;

            string movementOwnerId = GetMovementControlOwner(unit);
            if (
                unit is Officer { IsCaptured: false }
                && destinationPlanet.GetOwnerInstanceID() == movementOwnerId
            )
                return true;

            if (
                destinationPlanet.GetOwnerInstanceID() == movementOwnerId
                && destinationPlanet.HasStationedUnit(movementOwnerId)
            )
                return true;

            if (unit is not Regiment)
                return false;

            Fleet originFleet = unit.GetParentOfType<Fleet>();
            return originFleet?.GetParentOfType<Planet>() == destinationPlanet;
        }

        /// <summary>
        /// Resolves a Fleet destination to the appropriate CapitalShip for non-fleet units.
        /// </summary>
        /// <param name="unit">The non-fleet unit being assigned.</param>
        /// <param name="fleet">The fleet to find a suitable ship within.</param>
        /// <param name="reservedChildren">The children already reserved by the movement group.</param>
        /// <returns>The target ship, or null if no valid ship exists.</returns>
        private ContainerNode ResolveFleetTarget(
            IMovable unit,
            Fleet fleet,
            IReadOnlyDictionary<ContainerNode, List<ISceneNode>> reservedChildren
        )
        {
            if (unit is Starfighter or Regiment && fleet.Movement != null)
                return null;
            if (unit is not (Starfighter or Regiment or Officer or SpecialForces))
                return null;

            return fleet
                .GetOperationalCapitalShips()
                .FirstOrDefault(ship => CanAcceptReservedChild(ship, unit, reservedChildren));
        }

        /// <summary>
        /// Returns whether a destination can accept a child after current group reservations.
        /// </summary>
        /// <param name="destination">The destination being evaluated.</param>
        /// <param name="child">The child proposed for the destination.</param>
        /// <param name="reservedChildren">The children already reserved by the movement group.</param>
        /// <returns>True when the destination has capacity for the proposed child.</returns>
        private static bool CanAcceptReservedChild(
            ContainerNode destination,
            ISceneNode child,
            IReadOnlyDictionary<ContainerNode, List<ISceneNode>> reservedChildren
        )
        {
            IReadOnlyCollection<ISceneNode> destinationChildren =
                reservedChildren != null
                && reservedChildren.TryGetValue(
                    destination,
                    out List<ISceneNode> existingDestinationChildren
                )
                    ? existingDestinationChildren
                    : Array.Empty<ISceneNode>();
            return destination.CanAcceptChild(child, destinationChildren);
        }

        /// <summary>
        /// Calculates movement duration from one planet to another.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="origin">The origin planet.</param>
        /// <param name="destination">The destination planet.</param>
        /// <returns>The movement duration in ticks.</returns>
        internal int CalculateTransitTicks(IMovable unit, Planet origin, Planet destination)
        {
            return CalculateTransitTicks(
                unit,
                origin.GetPosition(),
                destination,
                IsSameSector(origin, destination),
                null
            );
        }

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
        ) =>
            CalculateTransitTicks(
                null,
                origin.GetPosition(),
                destination,
                IsSameSector(origin, destination),
                null,
                hyperdriveRating
            );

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
        )
        {
            return CalculateTransitTicks(
                unit,
                origin.GetPosition(),
                destination,
                IsSameSector(origin, destination),
                personnelGroup
            );
        }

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
        )
        {
            return CalculateTransitTicks(
                unit,
                originPos,
                destination,
                IsSameSector(origin, destination),
                null
            );
        }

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
        )
        {
            return CalculateTransitTicks(
                unit,
                originPos,
                destination,
                IsSameSector(origin, destination),
                personnelGroup
            );
        }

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
        )
        {
            return CalculateTransitTicks(unit, originPos, destination, sameSector, null);
        }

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
        )
        {
            if (units == null || units.Count == 0)
                return 0;

            int groupTransitTicks = 0;
            foreach (IMovable unit in units)
            {
                if (unit?.Movement == null)
                    throw new InvalidOperationException(
                        "Only in-transit units can be included in a retargeted movement group."
                    );
                MovementState movement = unit.Movement;
                Planet legDestination = GetTransitLegDestination(
                    movement,
                    previousDestination
                        ?? RequireDestinationPlanet(unit.GetParent() as ContainerNode)
                );
                Point endpoint = movement.NextLeg?.OriginPosition ?? legDestination.GetPosition();
                int onwardTicks =
                    endpoint == destination.GetPosition()
                        ? 0
                        : CalculateTransitTicks(unit, endpoint, legDestination, destination, units);
                int transitTicks =
                    Math.Max(0, movement.TransitTicks - movement.TicksElapsed) + onwardTicks;
                groupTransitTicks = Math.Max(groupTransitTicks, transitTicks);
            }
            return groupTransitTicks;
        }

        /// <summary>
        /// Resolves a running leg's endpoint through the existing instance index, using its
        /// assigned planet for movement saved without an explicit endpoint.
        /// </summary>
        /// <param name="movement">The active journey.</param>
        /// <param name="assignedDestination">The receiving container's planet before relocation.</param>
        /// <returns>The planet at the end of the running leg.</returns>
        internal Planet GetTransitLegDestination(MovementState movement, Planet assignedDestination)
        {
            return
                movement.DestinationPlanetInstanceID != null
                && _game.NodesByInstanceID.TryGetValue(
                    movement.DestinationPlanetInstanceID,
                    out ISceneNode node
                )
                && node is Planet planet
                ? planet
                : assignedDestination;
        }

        /// <summary>
        /// Calculates movement duration using caller-supplied local and personnel movement rules.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="originPos">The current movement origin position.</param>
        /// <param name="destination">The destination planet.</param>
        /// <param name="sameSector">Whether the movement remains within one planet sector.</param>
        /// <param name="personnelGroup">The movement group, or null for an individual order.</param>
        /// <param name="hyperdriveRating">A precomputed ship rating, or null to read the moving unit.</param>
        /// <returns>The movement duration in ticks.</returns>
        private int CalculateTransitTicks(
            IMovable unit,
            Point originPos,
            Planet destination,
            bool sameSector,
            IReadOnlyList<IMovable> personnelGroup,
            int? hyperdriveRating = null
        )
        {
            double rawDistance = destination.GetRawDistanceTo(originPos);
            int distance =
                unit is IMissionParticipant ? GetPersonnelDistance(rawDistance) : (int)rawDistance;
            double distanceDivisor = _game.GetConfig().Movement.DistanceDivisor;
            if (distanceDivisor <= 0)
            {
                throw new InvalidOperationException(
                    "Movement distance divisor must be greater than zero."
                );
            }

            int slowestHyperdriveRating = Math.Max(
                hyperdriveRating ?? GetMovementHyperdrive(unit),
                1
            );
            int baseTicks = IntegerMath.ScaleByPercent(
                (int)(distance / distanceDivisor),
                slowestHyperdriveRating
            );
            if (unit is Officer officer)
                baseTicks =
                    personnelGroup == null
                        ? officer.GetPersonnelTravelTime(baseTicks)
                        : GetPersonnelGroupTravelTime(personnelGroup, baseTicks);
            if (distance > 0)
                baseTicks = Math.Max(baseTicks, 1);

            int minimumTransitTicks = sameSector
                ? _game.GetConfig().Movement.SameSectorMinTransitTicks
                : _game.GetConfig().Movement.MinTransitTicks;

            return Math.Max(baseTicks, minimumTransitTicks);
        }

        /// <summary>
        /// Applies the fastest shared travel adjustment to an officer-only movement group.
        /// </summary>
        /// <param name="units">The complete group receiving one movement order.</param>
        /// <param name="baseTicks">The journey duration before trait adjustments.</param>
        /// <returns>The adjusted duration, or the unmodified duration for a mixed group.</returns>
        internal static int GetPersonnelGroupTravelTime(
            IReadOnlyList<IMovable> units,
            int baseTicks
        )
        {
            if (units == null || units.Count == 0)
                return baseTicks;
            if (units.Count == 1)
                return units[0] is Officer officer
                    ? officer.GetPersonnelTravelTime(baseTicks)
                    : baseTicks;

            int? sharedTicks = null;
            foreach (IMovable unit in units)
            {
                if (unit is not Officer officer)
                    return baseTicks;
                if (officer.TryGetSharedPersonnelTravelTime(baseTicks, out int travelTicks))
                    sharedTicks = sharedTicks.HasValue
                        ? Math.Min(sharedTicks.Value, travelTicks)
                        : travelTicks;
            }
            return sharedTicks ?? baseTicks;
        }

        /// <summary>
        /// Returns the rating used to time an accepted strategic move.
        /// </summary>
        /// <param name="unit">The unit receiving the order.</param>
        /// <returns>The ship, fleet, or transport rating used to calculate travel time.</returns>
        internal int GetMovementHyperdrive(IMovable unit)
        {
            int transportRating = _game.GetConfig().Movement.DefaultPersonnelHyperdrive;
            if (unit is Fleet fleet)
                return fleet
                    .GetOperationalCapitalShips()
                    .Select(ship => GetTravelHyperdrive(ship.Components))
                    .DefaultIfEmpty(transportRating)
                    .Max();

            if (unit is CapitalShip ship)
                return GetTravelHyperdrive(ship.Components);

            if (unit is Starfighter fighter)
            {
                int hyperdrive = fighter.GetOperationalHyperdrive();
                if (hyperdrive > 0)
                    return hyperdrive;
            }

            return transportRating;
        }

        /// <summary>
        /// Reads the working drive rating or the design rating for an authorized evacuation.
        /// </summary>
        /// <param name="components">The ship's equipment.</param>
        /// <returns>The travel rating, or zero if the ship has no rated drive.</returns>
        private static int GetTravelHyperdrive(ShipComponentCollection components)
        {
            int hyperdrive = components.GetHyperdriveRating(operationalOnly: true);
            return hyperdrive > 0
                ? hyperdrive
                : components.GetHyperdriveRating(operationalOnly: false);
        }

        /// <summary>
        /// Returns whether two planets belong to the same planet sector.
        /// </summary>
        /// <param name="origin">The origin planet.</param>
        /// <param name="destination">The destination planet.</param>
        /// <returns>True if both planets share a parent planet sector; otherwise false.</returns>
        private static bool IsSameSector(Planet origin, Planet destination)
        {
            PlanetSector originSector = origin?.GetParentOfType<PlanetSector>();
            PlanetSector destinationSector = destination?.GetParentOfType<PlanetSector>();
            return originSector != null
                && (
                    ReferenceEquals(originSector, destinationSector)
                    || !string.IsNullOrEmpty(originSector.InstanceID)
                        && originSector.InstanceID == destinationSector?.InstanceID
                );
        }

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
        )
        {
            if (participants == null || participants.Count == 0 || planet == null)
                return new PersonnelMovementEncounterOdds(
                    Array.Empty<PersonnelMovementDetectorOdds>()
                );

            string ownerInstanceId = participants[0]?.GetOwnerInstanceID();
            if (
                string.IsNullOrEmpty(ownerInstanceId)
                || participants.Any(participant =>
                    participant?.GetOwnerInstanceID() != ownerInstanceId
                )
            )
                throw new ArgumentException(
                    "Personnel encounter queries require active participants from one faction.",
                    nameof(participants)
                );

            bool ground = location != PersonnelMovementEncounterLocation.Orbit;
            List<Fleet> fleets =
                location != PersonnelMovementEncounterLocation.Surface
                && !HasPersonnelDetectionBlocker(ownerInstanceId, planet)
                    ? GetHostileStationaryFleets(ownerInstanceId, planet)
                    : null;
            List<ISceneNode> detectors = new();
            if (ground)
            {
                if (fleets?.Count > 0)
                    AddEligiblePersonnelDetectors(
                        ownerInstanceId,
                        planet.GetChildren<Starfighter>(),
                        detectors
                    );
                AddEligiblePersonnelDetectors(
                    ownerInstanceId,
                    planet.GetChildren<Regiment>(),
                    detectors
                );
            }
            if (fleets?.Count > 0)
                AddFleetPersonnelDetectors(ownerInstanceId, fleets, ground, detectors);
            IReadOnlyList<IMissionParticipant> team =
                leader == null ? participants : new[] { leader };
            List<PersonnelMovementDetectorOdds> odds = detectors.ConvertAll(detector =>
            {
                Officer commander = Mission.GetDetectorCommander(detector, planet);
                return new PersonnelMovementDetectorOdds(
                    detector,
                    commander,
                    GetPersonnelDetectionProbability(team, detector, commander),
                    team.ToDictionary(
                        participant => participant,
                        participant => GetPersonnelEvasionProbability(participant, commander)
                    )
                );
            });
            return new PersonnelMovementEncounterOdds(odds);
        }

        /// <summary>
        /// Adds eligible defenders aboard each ship in encounter order.
        /// </summary>
        /// <param name="ownerInstanceId">The faction moving through the system.</param>
        /// <param name="hostileFleets">Stationary enemy fleets above the planet.</param>
        /// <param name="includeRegiments">Whether the search also includes troops.</param>
        /// <param name="detectors">The ordered list of defenders.</param>
        private static void AddFleetPersonnelDetectors(
            string ownerInstanceId,
            IReadOnlyList<Fleet> hostileFleets,
            bool includeRegiments,
            List<ISceneNode> detectors
        )
        {
            foreach (Fleet fleet in hostileFleets)
            {
                foreach (CapitalShip capitalShip in fleet.GetChildren<CapitalShip>())
                {
                    if (Mission.IsEligibleDetectorForOwner(capitalShip, ownerInstanceId))
                        detectors.Add(capitalShip);
                    AddEligiblePersonnelDetectors(
                        ownerInstanceId,
                        capitalShip.GetChildren<Starfighter>(),
                        detectors
                    );
                    if (includeRegiments)
                        AddEligiblePersonnelDetectors(
                            ownerInstanceId,
                            capitalShip.GetChildren<Regiment>(),
                            detectors
                        );
                }
            }
        }

        /// <summary>
        /// Returns stationary hostile fleets in scene traversal order.
        /// </summary>
        /// <param name="ownerInstanceId">The traveling personnel's faction identifier.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <returns>The stationary hostile fleets.</returns>
        private static List<Fleet> GetHostileStationaryFleets(string ownerInstanceId, Planet planet)
        {
            return planet
                .GetChildren<Fleet>()
                .Where(fleet =>
                    fleet.GetOwnerInstanceID() != ownerInstanceId && fleet.Movement == null
                )
                .ToList();
        }

        /// <summary>
        /// Returns whether a completed friendly building suppresses the encounter.
        /// </summary>
        /// <param name="ownerInstanceId">The faction receiving protection.</param>
        /// <param name="planet">The planet containing candidate buildings.</param>
        /// <returns>True when an eligible building is present.</returns>
        private static bool HasPersonnelDetectionBlocker(string ownerInstanceId, Planet planet)
        {
            return planet
                .GetChildren<Building>()
                .Any(building =>
                    building.IsDetectionBlocker
                    && building.OwnerInstanceID == ownerInstanceId
                    && building.IsAtAssignedContainer()
                );
        }

        /// <summary>
        /// Appends eligible hostile detectors without changing scene order.
        /// </summary>
        /// <param name="ownerInstanceId">The faction attempting to avoid detection.</param>
        /// <param name="candidates">The candidate detector units.</param>
        /// <param name="detectors">The collection receiving eligible detectors.</param>
        private static void AddEligiblePersonnelDetectors(
            string ownerInstanceId,
            IEnumerable<ISceneNode> candidates,
            ICollection<ISceneNode> detectors
        )
        {
            foreach (ISceneNode candidate in candidates)
            {
                if (Mission.IsEligibleDetectorForOwner(candidate, ownerInstanceId))
                    detectors.Add(candidate);
            }
        }

        /// <summary>
        /// Finds the opposing Force users present at a ship recovery checkpoint.
        /// </summary>
        /// <param name="ownerInstanceID">The faction of the surviving officers.</param>
        /// <param name="planet">The system being crossed.</param>
        /// <param name="location">The orbital or surface checkpoint.</param>
        /// <returns>Eligible defenders, excluding fleets screened by a detection blocker.</returns>
        internal IReadOnlyList<Officer> GetRecoveryForceDefenders(
            string ownerInstanceID,
            Planet planet,
            PersonnelMovementEncounterLocation location
        )
        {
            List<Officer> defenders =
                location != PersonnelMovementEncounterLocation.Orbit
                    ? MissionForceEncounterScope.GetDefenders(
                        _game.RegisteredOfficers,
                        _game.Config.Jedi,
                        ownerInstanceID,
                        planet,
                        true
                    )
                    : new();
            if (
                location != PersonnelMovementEncounterLocation.Surface
                && !HasPersonnelDetectionBlocker(ownerInstanceID, planet)
                && GetHostileStationaryFleets(ownerInstanceID, planet).Count != 0
            )
                defenders.AddRange(
                    MissionForceEncounterScope.GetDefenders(
                        _game.RegisteredOfficers,
                        _game.Config.Jedi,
                        ownerInstanceID,
                        planet,
                        false
                    )
                );
            return defenders;
        }

        /// <summary>
        /// Looks up a recovery decoy's chance of diverting an orbital or surface detector.
        /// </summary>
        /// <param name="decoy">The officer attempting to divert the detector.</param>
        /// <param name="detector">The opposing unit and its commander.</param>
        /// <returns>The configured diversion percentage.</returns>
        internal int GetRecoveryDecoyProbability(
            Officer decoy,
            PersonnelMovementDetectorOdds detector
        )
        {
            GameConfig.MissionProbabilityTablesConfig config = GetMissionProbabilityTables();
            int score = MissionQueries.GetDecoyScore(
                decoy,
                detector.Commander,
                GetAuthoredDetectionRating(detector.Detector),
                config
            );
            return LookupProbability(
                detector.Detector.GetParent() is Planet ? config.PlanetaryDecoy : config.FleetDecoy,
                score
            );
        }

        /// <summary>
        /// Returns one detector's chance to detect a personnel movement group.
        /// </summary>
        /// <param name="participants">The personnel crossing together.</param>
        /// <param name="detector">The hostile detector making the attempt.</param>
        /// <param name="commander">The eligible officer supporting the detector.</param>
        /// <returns>The detection percentage.</returns>
        private int GetPersonnelDetectionProbability(
            IReadOnlyList<IMissionParticipant> participants,
            ISceneNode detector,
            Officer commander
        )
        {
            GameConfig.MissionProbabilityTablesConfig config = GetMissionProbabilityTables();
            int averageEspionage =
                participants.Sum(participant =>
                    participant.GetEffectiveRating(SkillRating.Espionage)
                ) / participants.Count;
            int commanderEspionage =
                (commander?.GetEffectiveRating(SkillRating.Espionage) ?? 0)
                * config.FoilDefenderScalingPercent
                / 100;
            int score =
                averageEspionage
                - commanderEspionage
                - GetAuthoredDetectionRating(detector)
                - participants.OfType<SpecialForces>().Count()
                - config.FoilFlatScoreAdjustment;
            return Math.Clamp(LookupProbability(config.Foil, score), 0, 100);
        }

        /// <summary>
        /// Returns a detector's authored rating.
        /// </summary>
        /// <param name="detector">The detector whose rating is requested.</param>
        /// <returns>The stored detection rating.</returns>
        private static int GetAuthoredDetectionRating(ISceneNode detector)
        {
            return detector switch
            {
                Regiment regiment => regiment.DetectionRating,
                Starfighter starfighter => starfighter.DetectionRating,
                CapitalShip capitalShip => capitalShip.DetectionRating,
                _ => 0,
            };
        }

        /// <summary>
        /// Returns one participant's chance to evade a detector.
        /// </summary>
        /// <param name="participant">The participant attempting to evade.</param>
        /// <param name="commander">The eligible officer supporting the detector.</param>
        /// <returns>The evasion percentage.</returns>
        internal double GetPersonnelEvasionProbability(
            IMissionParticipant participant,
            Officer commander
        )
        {
            int defenderCombat = commander?.GetEffectiveRating(SkillRating.Combat) ?? 0;
            int score = participant.GetEffectiveRating(SkillRating.Combat) - defenderCombat;
            GameConfig.MissionProbabilityTablesConfig config = GetMissionProbabilityTables();
            int probability = LookupProbability(
                config.Evasion,
                score,
                config.DefaultEvasionProbability
            );
            return participant is Officer officer
                ? officer.GetCaptureEvasionChance(probability)
                : probability;
        }

        /// <summary>
        /// Returns the active mission probability-table configuration.
        /// </summary>
        /// <returns>The configured probability tables.</returns>
        private GameConfig.MissionProbabilityTablesConfig GetMissionProbabilityTables()
        {
            return _game.Config?.ProbabilityTables?.Mission
                ?? new GameConfig.MissionProbabilityTablesConfig();
        }

        /// <summary>
        /// Returns the configured probability for a score.
        /// </summary>
        /// <param name="entries">The configured probability entries.</param>
        /// <param name="score">The score to look up.</param>
        /// <param name="defaultValue">The value returned when no entries exist.</param>
        /// <returns>The configured percentage.</returns>
        private static int LookupProbability(
            Dictionary<int, int> entries,
            int score,
            int defaultValue = 0
        )
        {
            return entries == null || entries.Count == 0
                ? defaultValue
                : new ProbabilityTable(entries).Lookup(score);
        }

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
