using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Resolves locations that can accelerate unit recovery.
    /// </summary>
    internal static class RecoveryLocationRules
    {
        /// <summary>
        /// Builds an index of planets and owners that have an operational shipyard.
        /// </summary>
        /// <param name="game">The active game state to index.</param>
        /// <returns>The indexed shipyard locations.</returns>
        internal static HashSet<(
            string PlanetInstanceId,
            string OwnerInstanceId
        )> BuildShipyardIndex(GameRoot game)
        {
            if (game == null)
                throw new ArgumentNullException(nameof(game));

            HashSet<(string PlanetInstanceId, string OwnerInstanceId)> locations =
                new HashSet<(string PlanetInstanceId, string OwnerInstanceId)>();
            foreach (Building building in game.GetSceneNodesByType<Building>())
            {
                if (
                    building.BuildingType != BuildingType.Shipyard
                    || building.ManufacturingStatus != ManufacturingStatus.Complete
                    || building.Movement != null
                )
                    continue;

                Planet planet = building.GetParentOfType<Planet>();
                if (planet != null)
                    locations.Add((planet.InstanceID, building.OwnerInstanceID));
            }

            return locations;
        }

        /// <summary>
        /// Returns whether a stationary unit is hosted at a friendly operational shipyard.
        /// </summary>
        /// <param name="unit">The unit to inspect.</param>
        /// <param name="movable">The unit movement contract.</param>
        /// <param name="shipyardLocations">The indexed locations of operational shipyards.</param>
        /// <returns>True when accelerated recovery is available.</returns>
        internal static bool HasFriendlyOperationalShipyard(
            ISceneNode unit,
            IMovable movable,
            ISet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations
        )
        {
            if (unit == null)
                throw new ArgumentNullException(nameof(unit));
            if (movable == null)
                throw new ArgumentNullException(nameof(movable));
            if (shipyardLocations == null)
                throw new ArgumentNullException(nameof(shipyardLocations));
            if (movable.GetTransitMovement() != null)
                return false;

            Planet planet = unit.GetParentOfType<Planet>();
            return planet != null
                && planet.OwnerInstanceID == unit.OwnerInstanceID
                && shipyardLocations.Contains((planet.InstanceID, unit.OwnerInstanceID));
        }
    }
}
