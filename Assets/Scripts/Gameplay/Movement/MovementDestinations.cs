using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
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
        private readonly IReadOnlyList<FactionSetup> _factionSetups;

        /// <summary>
        /// Uses the movement rules for the current campaign.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="generation">The starting systems to consider for returning officers.</param>
        internal MovementDestinations(GameRoot game, GameGenerationConfig generation)
        {
            _game = game;
            _factionSetups = generation?.GalaxyClassification?.FactionSetups;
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
            if (unit is Starfighter or Regiment && fleet.Movement != null)
                return null;
            if (unit is not (Starfighter or Regiment or Officer or SpecialForces))
                return null;

            return fleet
                .GetOperationalCapitalShips()
                .FirstOrDefault(ship => CanAcceptReservedChild(ship, unit, reservedChildren));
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
            return MovementRules.CanLandDivertedRegiment(unit, planet);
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
            string owner = MovementRules.GetMovementControlOwner(unit);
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
        /// Searches for an open friendly world, then a fleet, then a blockaded friendly world.
        /// Distance orders the candidates within each group.
        /// </summary>
        /// <param name="ownerID">The survivors' faction.</param>
        /// <param name="origin">The wreck system, or null for a return from prison.</param>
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
                        : MovementTravelTime.GetPersonnelDistance(
                            planet.GetRawDistanceTo(reference)
                        );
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
    }
}
