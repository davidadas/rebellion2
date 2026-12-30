using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Resolves fighter replacement timing from squadron location and available facilities.
    /// </summary>
    internal static class FighterRecoveryRules
    {
        /// <summary>
        /// Returns the replacement interval currently available to a squadron.
        /// </summary>
        /// <param name="game">The active game state and recovery configuration.</param>
        /// <param name="squadron">The squadron whose replacement interval is required.</param>
        /// <param name="shipyardLocations">The indexed locations of operational shipyards.</param>
        /// <returns>The positive number of ticks between replacement pulses.</returns>
        internal static int GetReplacementInterval(
            GameRoot game,
            Starfighter squadron,
            ISet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations
        )
        {
            if (game == null)
                throw new ArgumentNullException(nameof(game));
            if (squadron == null)
                throw new ArgumentNullException(nameof(squadron));
            if (shipyardLocations == null)
                throw new ArgumentNullException(nameof(shipyardLocations));

            GameConfig.RecoveryConfig config = game.Config.Recovery;
            int interval = RecoveryLocationRules.HasFriendlyOperationalShipyard(
                squadron,
                squadron,
                shipyardLocations
            )
                ? config.FastReplacementIntervalTicks
                : config.NormalReplacementIntervalTicks;
            return Math.Max(1, interval);
        }

        /// <summary>
        /// Estimates the day when a squadron's active replacement schedule will finish.
        /// </summary>
        /// <param name="squadron">The squadron whose replacement schedule is inspected.</param>
        /// <param name="currentTick">The current game day.</param>
        /// <returns>The estimated completion day, or null when the squadron is not actively recovering.</returns>
        internal static long? EstimateCompletionTick(Starfighter squadron, int currentTick)
        {
            if (squadron == null)
                throw new ArgumentNullException(nameof(squadron));
            if (
                !squadron.HasLosses()
                || squadron.ManufacturingStatus != ManufacturingStatus.Complete
                || squadron.NextReplacementTick <= 0
                || squadron.ReplacementIntervalTicks <= 0
            )
                return null;

            long missingFighters = Math.Max(
                0L,
                (long)squadron.MaxSquadronSize - squadron.CurrentSquadronSize
            );
            long firstPulse = Math.Max((long)currentTick, squadron.NextReplacementTick);
            return firstPulse + (missingFighters - 1L) * squadron.ReplacementIntervalTicks;
        }
    }
}
