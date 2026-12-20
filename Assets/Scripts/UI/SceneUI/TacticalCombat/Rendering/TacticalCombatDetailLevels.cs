using System.Collections.Generic;
using Rebellion.Game.Units;

namespace Rebellion.Tactical.Rendering
{
    /// <summary>
    /// Chooses an authored representation by the fraction of viewport height occupied by a ship.
    /// </summary>
    public static class TacticalCombatDetailLevels
    {
        /// <summary>
        /// Chooses the least detailed level whose maximum projected height includes the ship.
        /// </summary>
        /// <param name="levels">The ordered ship detail levels.</param>
        /// <param name="height">The projected size as a fraction of the viewport height.</param>
        /// <param name="highDetail">Whether the highest level is available.</param>
        /// <returns>The selected artwork index.</returns>
        public static int Select(IReadOnlyList<LevelOfDetail> levels, float height, bool highDetail)
        {
            if (levels is not { Count: > 1 })
                return 0;
            int first = highDetail ? 0 : 1;
            for (int index = levels.Count - 1; index > first; index--)
                if (height <= levels[index].MaxScreenHeight)
                    return index;
            return first;
        }
    }
}
