using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Calculates planetary control and support resistance without changing game state.
    /// </summary>
    public sealed class PlanetaryControlQueries
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Creates control queries for the active game.
        /// </summary>
        /// <param name="game">The game whose factions and control configuration are consulted.</param>
        public PlanetaryControlQueries(GameRoot game)
        {
            _game = game;
        }

        /// <summary>
        /// Resolves control from active regiments before falling back to popular support.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <returns>The controlling faction, or null when control is contested or unsupported.</returns>
        public Faction GetPlanetController(Planet planet)
        {
            return GetPlanetController(planet, GetActiveRegimentOwners(planet));
        }

        /// <summary>
        /// Returns the faction currently recorded as a planet's owner.
        /// </summary>
        /// <param name="planet">The planet whose owner is requested.</param>
        /// <returns>The recorded owner, or null when the planet is neutral.</returns>
        internal Faction GetPlanetOwner(Planet planet)
        {
            string ownerInstanceId = planet?.GetOwnerInstanceID();
            return string.IsNullOrEmpty(ownerInstanceId)
                ? null
                : _game.GetFactionByOwnerInstanceID(ownerInstanceId);
        }

        /// <summary>
        /// Finds an unguarded neutral planet's existing claim for its next control check.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <returns>The first qualifying faction in campaign order, or null if no claim is due.</returns>
        internal Faction GetPendingSupportClaim(Planet planet)
        {
            if (
                !planet.IsPopulated()
                || !string.IsNullOrEmpty(planet.GetOwnerInstanceID())
                || planet.GetRegimentCount() != 0
            )
                return null;

            int threshold = _game.Config.SupportShift.OwnershipTransferThreshold;
            foreach (Faction faction in _game.GetFactions())
                if (planet.GetPopularSupport(faction.InstanceID) >= threshold)
                    return faction;

            return null;
        }

        /// <summary>
        /// Gets the distinct owners of completed, stationary regiments on a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The active regiment owner identifiers.</returns>
        internal List<string> GetActiveRegimentOwners(Planet planet)
        {
            return planet
                .GetAllRegiments()
                .Where(regiment => regiment.IsAtAssignedContainer())
                .Select(regiment => regiment.GetOwnerInstanceID())
                .Where(ownerId => !string.IsNullOrEmpty(ownerId))
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// Resolves planetary control from active regiment owners and popular support.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <param name="regimentOwners">The distinct active regiment owner identifiers.</param>
        /// <returns>The controlling faction, or null when control is contested or unsupported.</returns>
        internal Faction GetPlanetController(Planet planet, List<string> regimentOwners)
        {
            return planet.ResolveController(
                _game.GetFactions(),
                _game.Config?.SupportShift,
                regimentOwners
            );
        }
    }
}
