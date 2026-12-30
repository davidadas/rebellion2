using System;
using System.Collections.Generic;
using System.Linq;

namespace Rebellion.Modding
{
    /// <summary>
    /// Captures the ships and fighter squadrons on both sides.
    /// </summary>
    public sealed class SpaceCombatEncounter
    {
        public string PlanetID { get; }
        public string AttackerFactionID { get; }
        public string DefenderFactionID { get; }
        public IReadOnlyList<SpaceCombatUnit> Attackers { get; }
        public IReadOnlyList<SpaceCombatUnit> Defenders { get; }

        /// <summary>
        /// Captures the ships and fighter squadrons on both sides.
        /// </summary>
        /// <param name="planetID">Encounter planet.</param>
        /// <param name="attackerFactionID">Attacking faction.</param>
        /// <param name="defenderFactionID">Defending faction.</param>
        /// <param name="attackers">Attackers in deployment order.</param>
        /// <param name="defenders">Defenders in deployment order.</param>
        internal SpaceCombatEncounter(
            string planetID,
            string attackerFactionID,
            string defenderFactionID,
            IEnumerable<SpaceCombatUnit> attackers,
            IEnumerable<SpaceCombatUnit> defenders
        )
        {
            PlanetID = planetID;
            AttackerFactionID = attackerFactionID;
            DefenderFactionID = defenderFactionID;
            Attackers = Array.AsReadOnly(
                (attackers ?? throw new ArgumentNullException(nameof(attackers))).ToArray()
            );
            Defenders = Array.AsReadOnly(
                (defenders ?? throw new ArgumentNullException(nameof(defenders))).ToArray()
            );
        }
    }
}
