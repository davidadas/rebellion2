using System;
using System.Collections.Generic;
using System.Linq;

namespace Rebellion.Modding
{
    /// <summary>
    /// Reports all combatants. The campaign derives the winner and losses.
    /// </summary>
    public sealed class SpaceCombatOutcome
    {
        public IReadOnlyList<SpaceCombatUnitOutcome> Units { get; }

        /// <summary>
        /// Reports all combatants. The campaign derives the winner and losses.
        /// </summary>
        /// <param name="units">Exactly one final state for each ship and squadron.</param>
        public SpaceCombatOutcome(IEnumerable<SpaceCombatUnitOutcome> units)
        {
            Units = Array.AsReadOnly(
                (units ?? throw new ArgumentNullException(nameof(units))).ToArray()
            );
        }
    }
}
