using System;
using System.Collections.Generic;
using System.Linq;

namespace Rebellion.Modding
{
    /// <summary>
    /// Captures the regiments ready to fight on both sides.
    /// </summary>
    public sealed class PlanetaryAssaultEncounter
    {
        public string PlanetID { get; }
        public string AttackerFactionID { get; }
        public string DefenderFactionID { get; }
        public IReadOnlyList<EncounterUnit> Attackers { get; }
        public IReadOnlyList<EncounterUnit> Defenders { get; }

        /// <summary>
        /// Captures the regiments ready to fight on both sides.
        /// </summary>
        /// <param name="planetID">Encounter planet.</param>
        /// <param name="attackerFactionID">Attacking faction.</param>
        /// <param name="defenderFactionID">Defending faction.</param>
        /// <param name="attackers">Attackers in deployment order.</param>
        /// <param name="defenders">Defenders in deployment order.</param>
        internal PlanetaryAssaultEncounter(
            string planetID,
            string attackerFactionID,
            string defenderFactionID,
            IEnumerable<EncounterUnit> attackers,
            IEnumerable<EncounterUnit> defenders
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
