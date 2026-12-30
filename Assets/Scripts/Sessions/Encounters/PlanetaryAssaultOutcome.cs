using System;
using System.Collections.Generic;
using System.Linq;

namespace Rebellion.Modding
{
    /// <summary>
    /// Reports casualties. The campaign determines capture and garrison placement.
    /// </summary>
    public sealed class PlanetaryAssaultOutcome
    {
        public IReadOnlyList<string> DestroyedAttackerIDs { get; }
        public IReadOnlyList<string> DestroyedDefenderIDs { get; }

        /// <summary>
        /// Reports casualties. The campaign determines capture and garrison placement.
        /// </summary>
        /// <param name="destroyedAttackerIDs">Lost attacking regiment IDs.</param>
        /// <param name="destroyedDefenderIDs">Lost defending regiment IDs.</param>
        public PlanetaryAssaultOutcome(
            IEnumerable<string> destroyedAttackerIDs,
            IEnumerable<string> destroyedDefenderIDs
        )
        {
            DestroyedAttackerIDs = Array.AsReadOnly(
                (
                    destroyedAttackerIDs
                    ?? throw new ArgumentNullException(nameof(destroyedAttackerIDs))
                ).ToArray()
            );
            DestroyedDefenderIDs = Array.AsReadOnly(
                (
                    destroyedDefenderIDs
                    ?? throw new ArgumentNullException(nameof(destroyedDefenderIDs))
                ).ToArray()
            );
        }
    }
}
