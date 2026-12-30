using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Determines planetary control and garrison strength for uprisings.
    /// </summary>
    internal sealed class GarrisonRules
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Determines planetary control and garrison strength for uprisings.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        public GarrisonRules(GameRoot game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
        }

        /// <summary>
        /// Returns the controlling faction for a planet, or null if the planet is
        /// unowned, unpopulated, or its faction cannot be resolved.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <returns>The controlling faction, or null if no faction controls the planet.</returns>
        internal Faction GetControllingFaction(Planet planet)
        {
            if (string.IsNullOrEmpty(planet.OwnerInstanceID))
                return null;
            if (!planet.IsPopulated())
                return null;
            return _game.GetFactionByOwnerInstanceID(planet.OwnerInstanceID);
        }

        /// <summary>
        /// Calculates available controlling regiments beyond the planet's requirement.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <returns>The signed garrison surplus.</returns>
        internal int CalculateGarrisonSurplus(Planet planet, Faction faction)
        {
            return CountControllingRegiments(planet, faction)
                - UprisingQueries.CalculateGarrisonRequirement(
                    planet,
                    faction,
                    _game.Config.AI.Garrison
                );
        }

        /// <summary>
        /// Counts completed, stationary regiments belonging to a planet's controller.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <returns>The active controlling regiment count.</returns>
        internal static int CountControllingRegiments(Planet planet, Faction faction)
        {
            return planet
                .GetAllRegiments()
                .Count(regiment =>
                    regiment.GetOwnerInstanceID() == faction.InstanceID
                    && regiment.IsAtAssignedContainer()
                );
        }

        /// <summary>
        /// Returns the opposing faction with the highest popular support on this planet,
        /// or null if no opposing faction has any support.
        /// </summary>
        /// <param name="planet">The planet to check support on.</param>
        /// <param name="ownerInstanceId">The current owner's instance ID to exclude.</param>
        /// <returns>The opposing faction with the most support, or null.</returns>
        internal Faction FindLeadingOpposingFaction(Planet planet, string ownerInstanceId)
        {
            string opposingFactionId = null;
            int maxSupport = 0;
            foreach (KeyValuePair<string, int> kvp in planet.PopularSupport)
            {
                if (kvp.Key != ownerInstanceId && kvp.Value > maxSupport)
                {
                    maxSupport = kvp.Value;
                    opposingFactionId = kvp.Key;
                }
            }
            return opposingFactionId != null
                ? _game.GetFactionByOwnerInstanceID(opposingFactionId)
                : null;
        }
    }
}
