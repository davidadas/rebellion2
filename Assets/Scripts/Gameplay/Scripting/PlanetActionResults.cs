using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Creates one standard result describing a changed planet value.
    /// </summary>
    internal static class PlanetActionResults
    {
        /// <summary>
        /// Creates one result when the supplied planet value changed.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="planet">The changed planet.</param>
        /// <param name="category">The category of planet value that changed.</param>
        /// <param name="oldValue">The value before the change.</param>
        /// <param name="newValue">The value after the change.</param>
        /// <param name="faction">The affected faction when the value is faction-specific.</param>
        /// <returns>A change result, or null when the value did not change.</returns>
        internal static PlanetStatChangedResult Create(
            GameRoot game,
            Planet planet,
            PlanetChangeCategory category,
            int oldValue,
            int newValue,
            Faction faction = null
        )
        {
            if (oldValue == newValue)
                return null;
            return new PlanetStatChangedResult
            {
                Planet = planet,
                Faction =
                    faction
                    ?? game.GetFactions()
                        .FirstOrDefault(candidate =>
                            candidate.InstanceID == planet.OwnerInstanceID
                        ),
                Category = category,
                OldValue = oldValue,
                NewValue = newValue,
                Tick = game.CurrentTick,
            };
        }
    }
}
