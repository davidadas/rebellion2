using System;
using System.Collections.Generic;
using System.Drawing;
using Rebellion.Game.Galaxy;
using Rebellion.SceneGraph;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// An interface for scene nodes and units that can move within the galaxy map.
    /// </summary>
    public interface IMovable : ISceneNode
    {
        MovementState Movement { get; set; }

        /// <summary>
        /// Returns the movement state physically carrying this unit, including movement inherited
        /// from its capital ship or fleet.
        /// </summary>
        /// <returns>The active movement state, or null when the unit is stationary.</returns>
        MovementState GetTransitMovement()
        {
            if (Movement != null)
                return Movement;

            ISceneNode parent = GetParent();
            if (parent is CapitalShip ship)
                return ship.Movement ?? (ship.GetParent() as Fleet)?.Movement;

            return (parent as Fleet)?.Movement;
        }

        /// <summary>
        /// Returns the planet position while stationary or the current position while in transit.
        /// </summary>
        /// <returns>The unit's current position.</returns>
        Point GetPosition()
        {
            if (Movement != null)
                return Movement.CurrentPosition;

            Planet planet = GetParentOfType<Planet>();
            return planet?.GetPosition() ?? Point.Empty;
        }

        /// <summary>
        /// Updates the unit's current in-transit position.
        /// </summary>
        /// <param name="position">The new in-transit position.</param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the unit has no active movement.
        /// </exception>
        void SetPosition(Point position)
        {
            if (Movement == null)
            {
                throw new InvalidOperationException(
                    $"Cannot set position on {GetDisplayName()} without active movement."
                );
            }

            Movement.SetPosition(position);
        }

        /// <summary>
        /// Gets whether this unit is currently eligible to move.
        /// </summary>
        /// <returns>True when this unit can move; otherwise false.</returns>
        bool IsMovable();

        /// <summary>
        /// Gets whether this unit can impose a blockade.
        /// </summary>
        /// <returns>True when this unit can impose a blockade; otherwise false.</returns>
        bool CanBlockade() => false;

        /// <summary>
        /// Gets whether this unit can move despite a blockade.
        /// </summary>
        /// <returns>True when blockades do not prevent this unit from moving; otherwise false.</returns>
        bool IgnoresBlockade() => false;
    }

    /// <summary>
    /// Checks physical presence for both concrete units and their shared interfaces.
    /// </summary>
    internal static class MovableExtensions
    {
        /// <summary>
        /// Checks whether a reinforcement can be reassigned when its carrier is removed.
        /// A special forces team must have left training and started its own journey.
        /// </summary>
        /// <param name="unit">The unit assigned to the carrier.</param>
        /// <returns>True if the order or journey can be redirected.</returns>
        internal static bool CanDivertFromCarrier(this IManufacturable unit) =>
            unit is SpecialForces ? unit.Movement != null : !unit.IsAtAssignedContainer();

        /// <summary>
        /// Checks whether a unit and its transport have both arrived.
        /// </summary>
        /// <param name="unit">The unit selected for a local action.</param>
        /// <returns>True when the unit is complete and stationary at the destination.</returns>
        internal static bool IsPresentAtDestination(this IMovable unit) =>
            unit.IsAtAssignedContainer() && unit.GetTransitMovement() == null;

        /// <summary>
        /// Reads assignments, including units still being built or traveling to the destination.
        /// Use this for reservations, rosters and projections that account for arrival time.
        /// </summary>
        /// <typeparam name="T">The unit type to include.</typeparam>
        /// <param name="container">The destination holding the assignments.</param>
        /// <param name="recursive">Also include assignments to nested carriers.</param>
        /// <param name="includeDisabled">Include inactive assignments during cleanup.</param>
        /// <returns>The assigned units in scene order.</returns>
        internal static IReadOnlyList<T> GetAssignedUnits<T>(
            this ContainerNode container,
            bool recursive = false,
            bool includeDisabled = false
        )
            where T : class, IMovable => container.GetChildren<T>(recursive, includeDisabled);

        /// <summary>
        /// Checks arrival at the immediate parent. A passenger travels with its carrier
        /// once aboard, so only the passenger's own journey prevents boarding.
        /// </summary>
        /// <param name="unit">The unit assigned to a ship, fleet or planet.</param>
        /// <returns>True when the unit is complete and has no outstanding trip to its parent.</returns>
        internal static bool IsAtAssignedContainer(this IMovable unit)
        {
            if (unit == null || unit.Movement != null)
                return false;

            return unit is not IManufacturable item
                || item.ManufacturingStatus == ManufacturingStatus.Complete;
        }
    }
}
