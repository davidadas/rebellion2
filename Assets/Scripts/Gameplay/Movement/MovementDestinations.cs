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
    /// Checks destination capacity, blockade routes and safe relocation options.
    /// </summary>
    internal sealed class MovementDestinations
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Uses the movement rules for the current campaign.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        internal MovementDestinations(GameRoot game)
        {
            _game = game;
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
        /// Selects a safe destination for an inbound unit using its relocation priorities.
        /// </summary>
        /// <param name="unit">The unit requiring a new destination.</param>
        /// <param name="blockadedPlanet">The destination that became blockaded.</param>
        /// <returns>The first valid destination, or null when none exists.</returns>
        internal ContainerNode FindBlockadeAutorouteDestination(
            IMovable unit,
            Planet blockadedPlanet
        )
        {
            if (unit is not Starfighter fighter)
                return FindSafeRelocationDestinations(unit, blockadedPlanet).FirstOrDefault();

            ContainerNode currentDestination = FindFighterDestinationInContext(
                fighter,
                fighter.GetParent() as ContainerNode
            );
            if (currentDestination != null)
                return currentDestination;

            ContainerNode previousLocation = GetPreviousLocation(fighter);
            if (previousLocation != fighter.GetParent())
            {
                for (
                    ContainerNode context = previousLocation;
                    context != null;
                    context = context.GetParent() as ContainerNode
                )
                {
                    ContainerNode destination = FindFighterDestinationInContext(fighter, context);
                    if (destination != null)
                        return destination;
                    if (context is Planet)
                        break;
                }
            }

            List<Planet> planets = _game
                .GetSceneNodesByType<Planet>()
                .Where(planet => !planet.IsDestroyed)
                .OrderBy(planet => planet.GetRawDistanceTo(blockadedPlanet.GetPosition()))
                .ToList();
            string ownerInstanceID = fighter.GetOwnerInstanceID();
            foreach (Planet planet in planets)
            {
                if (
                    planet.GetOwnerInstanceID() != ownerInstanceID
                    || BlockadeQueries.IsBlockadedFor(_game, planet, ownerInstanceID)
                )
                    continue;
                ContainerNode destination = FindFighterDestinationInContext(fighter, planet);
                if (destination != null)
                    return destination;
            }

            foreach (Planet planet in planets)
            {
                foreach (Fleet fleet in planet.GetChildren<Fleet>())
                {
                    if (fleet.GetOwnerInstanceID() != ownerInstanceID || fleet.Movement != null)
                        continue;
                    ContainerNode destination = FindFighterDestinationInContext(fighter, fleet);
                    if (destination != null)
                        return destination;
                }
            }
            return null;
        }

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
        /// Finds an accepting planet or carrier within one destination context.
        /// Planets require an unobstructed surface; carriers require room aboard a friendly stationary ship.
        /// </summary>
        /// <param name="fighter">The fighter requiring a destination.</param>
        /// <param name="context">The container or planetary system to search.</param>
        /// <returns>The accepting container, or null when this context cannot receive the fighter.</returns>
        private ContainerNode FindFighterDestinationInContext(
            Starfighter fighter,
            ContainerNode context
        )
        {
            if (context == null || ResolveRegisteredContainer(context) == null)
                return null;
            if (
                context is Planet planet
                && !BlockadeQueries.IsBlockadedFor(_game, planet, fighter.GetOwnerInstanceID())
                && CanReceiveRelocatedUnit(fighter, planet)
            )
                return planet;
            if (context is CapitalShip carrier)
                return CanReceiveRelocatedUnit(fighter, carrier) ? carrier : null;
            if (context is not Planet && context is not Fleet)
                return null;
            return context
                .GetChildren<CapitalShip>(recursive: true)
                .OrderByDescending(ship => ship.GetExcessStarfighterCapacity())
                .FirstOrDefault(ship => CanReceiveRelocatedUnit(fighter, ship));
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
            if (!MovementRules.CanTravelBetweenPlanets(unit))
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

            string ownerInstanceId = MovementRules.GetMovementControlOwner(unit);
            if (string.IsNullOrEmpty(ownerInstanceId))
                return Array.Empty<ContainerNode>();

            Point originPosition =
                unit.GetTransitMovement()?.CurrentPosition
                ?? originPlanet?.GetPosition()
                ?? unit.GetPosition();
            bool canTravelRemotely =
                forceInterplanetaryTravel
                || unit.GetTransitMovement() != null
                || MovementRules.CanTravelBetweenPlanets(unit);

            receivingContainers ??= _game
                .GetSceneNodesByType<Planet>()
                .Cast<ContainerNode>()
                .Concat(_game.GetSceneNodesByType<CapitalShip>());

            return receivingContainers
                .Where(destination =>
                    !leaveOriginPlanet
                    || MovementRules.RequireDestinationPlanet(destination) != originPlanet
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
                    Planet = MovementRules.RequireDestinationPlanet(destination),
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

            string ownerInstanceId = MovementRules.GetMovementControlOwner(unit);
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
            string ownerInstanceId = MovementRules.GetMovementControlOwner(unit);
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

            Planet destinationPlanet = MovementRules.RequireDestinationPlanet(resolvedDestination);
            if (
                !forceInterplanetaryTravel && !MovementRules.CanStartTravel(unit, destinationPlanet)
            )
            {
                rejectionReason =
                    unit is Fleet
                        ? $"A ship in {unit.GetDisplayName()} has no working hyperdrive."
                        : $"{unit.GetDisplayName()} has no working hyperdrive.";
                return false;
            }
            if (MovementRules.IsBlockedFromDestinationByBlockade(unit, destinationPlanet, _game))
            {
                rejectionReason =
                    $"{unit.GetDisplayName()} cannot enter the enemy blockade at {destinationPlanet.GetDisplayName()}.";
                return false;
            }

            if (
                unit is Starfighter starfighter
                && MovementRules.HasStarfighterOwnerConflict(
                    starfighter,
                    resolvedDestination,
                    destinationPlanet
                )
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

            if (unit is Fleet)
                return true;

            string movementOwnerId = MovementRules.GetMovementControlOwner(unit);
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
            if (unit is Starfighter)
            {
                if (fleet.Movement != null)
                    return null;

                return fleet
                    .GetChildren<CapitalShip>()
                    .FirstOrDefault(ship =>
                        ship.ManufacturingStatus == ManufacturingStatus.Complete
                        && ship.Movement == null
                        && CanAcceptReservedChild(ship, unit, reservedChildren)
                    );
            }

            if (unit is Regiment)
            {
                if (fleet.Movement != null)
                    return null;

                return fleet
                    .GetChildren<CapitalShip>()
                    .FirstOrDefault(ship =>
                        ship.ManufacturingStatus == ManufacturingStatus.Complete
                        && ship.Movement == null
                        && CanAcceptReservedChild(ship, unit, reservedChildren)
                    );
            }

            if (unit is Officer || unit is SpecialForces)
            {
                return fleet
                    .GetChildren<CapitalShip>()
                    .FirstOrDefault(ship =>
                        ship.ManufacturingStatus == ManufacturingStatus.Complete
                        && ship.Movement == null
                        && CanAcceptReservedChild(ship, unit, reservedChildren)
                    );
            }

            return null;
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
    }
}
