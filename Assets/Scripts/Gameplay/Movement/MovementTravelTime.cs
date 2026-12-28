using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Mathematics;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Calculates transit duration and travel legs for units and groups.
    /// </summary>
    internal sealed class MovementTravelTime
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Gets the whole distance used to rank personnel destinations and time their journeys.
        /// Exact powers of two above one close the preceding distance band.
        /// </summary>
        /// <param name="distance">The unrounded distance between the endpoints.</param>
        /// <returns>The personnel travel distance before speed modifiers.</returns>
        internal static int GetPersonnelDistance(double distance)
        {
            int whole = (int)distance;
            bool isBoundary = whole > 1 && distance == whole && (whole & (whole - 1)) == 0;
            return isBoundary ? whole - 1 : whole;
        }

        /// <summary>
        /// Uses the movement rules for the current campaign.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        internal MovementTravelTime(GameRoot game)
        {
            _game = game;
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
                        ?? MovementRules.RequireDestinationPlanet(unit.GetParent() as ContainerNode)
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
    }
}
