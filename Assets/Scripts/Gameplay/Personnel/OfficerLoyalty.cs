using System;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Calculates battle loyalty changes and applies them to eligible officers.
    /// </summary>
    internal static class OfficerLoyalty
    {
        /// <summary>
        /// Weighs the opposing losses twice and the favored losses once, retaining the
        /// separate truncated divisions and wrapping the difference and final sum.
        /// </summary>
        /// <param name="favoredLoss">The favored faction's accepted lost unit value.</param>
        /// <param name="opposingLoss">The opposing faction's accepted lost unit value.</param>
        /// <param name="divisor">The favored faction's authored loyalty divisor.</param>
        /// <returns>The signed loyalty change relative to the favored faction.</returns>
        /// <exception cref="OverflowException">A quotient cannot be represented as an integer.</exception>
        internal static int CalculateBattleLossLoyalty(
            int favoredLoss,
            int opposingLoss,
            int divisor
        )
        {
            int difference = unchecked(opposingLoss - favoredLoss);
            if (divisor == -1 && (difference == int.MinValue || opposingLoss == int.MinValue))
                throw new OverflowException(
                    "The loyalty quotient exceeds the signed integer range."
                );

            return unchecked(difference / divisor + opposingLoss / divisor);
        }

        /// <summary>
        /// Applies one signed global loyalty shift relative to the favored faction.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="favoredFaction">The faction for which the shift is positive.</param>
        /// <param name="shift">The signed shift relative to the favored faction.</param>
        /// <param name="opposingFaction">The other combatant when eligibility flags determine battle allegiance, or null for an ownership-relative shift.</param>
        internal static void ApplyShift(
            GameRoot game,
            Faction favoredFaction,
            int shift,
            Faction opposingFaction = null
        )
        {
            if (favoredFaction == null)
                throw new ArgumentNullException(nameof(favoredFaction));
            string favoredFactionID = favoredFaction.InstanceID;
            string opposingFactionID = opposingFaction?.InstanceID;
            if (
                shift == 0
                || opposingFaction != null
                    && (
                        string.IsNullOrEmpty(favoredFactionID)
                        || string.IsNullOrEmpty(opposingFactionID)
                        || favoredFactionID == opposingFactionID
                    )
            )
                return;

            foreach (
                Officer officer in game.GetRegisteredSceneNodesByType<Officer>(
                    includeDisabled: true
                )
            )
            {
                if (!officer.CanBetray)
                    continue;
                if (opposingFaction == null)
                {
                    int officerShift =
                        officer.GetOwnerInstanceID() == favoredFactionID ? shift : -shift;
                    officer.TryAdjustLoyalty(officerShift);
                    continue;
                }

                bool favorsFaction =
                    officer.RecruitingFactionInstanceIDs.Contains(favoredFactionID)
                    && !officer.RecruitingFactionInstanceIDs.Contains(opposingFactionID);
                // The original battle result reads signed 16-bit loyalty and wraps the change
                // and sum as signed 32-bit integers before applying the normal loyalty bounds.
                int adjustment = favorsFaction ? shift : unchecked(-shift);
                officer.TrySetLoyalty(unchecked((short)officer.Loyalty + adjustment));
            }
        }
    }
}
