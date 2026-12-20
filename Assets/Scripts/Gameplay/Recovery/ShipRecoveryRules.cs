using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Resolves capital-ship repair timing and pulse strength.
    /// </summary>
    internal static class ShipRecoveryRules
    {
        private const int _repairPulseDivisor = 10;
        internal const double ComponentRepairFraction = 1d / _repairPulseDivisor;

        /// <summary>
        /// Checks whether a capital ship has hull or component damage left to repair.
        /// </summary>
        /// <param name="ship">The capital ship being assessed.</param>
        /// <returns>Whether the ship has damage that can be repaired.</returns>
        internal static bool HasRepairableDamage(CapitalShip ship) =>
            ship.IsDamaged() || ship.HasDamagedComponents;

        /// <summary>
        /// Returns the repair interval currently available to a capital ship.
        /// </summary>
        /// <param name="game">The active game state and recovery configuration.</param>
        /// <param name="ship">The capital ship whose repair interval is required.</param>
        /// <param name="shipyardLocations">The indexed locations of operational shipyards.</param>
        /// <returns>The positive number of ticks between repair pulses.</returns>
        internal static int GetRepairInterval(
            GameRoot game,
            CapitalShip ship,
            ISet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations
        )
        {
            if (game == null)
                throw new ArgumentNullException(nameof(game));
            if (ship == null)
                throw new ArgumentNullException(nameof(ship));
            if (shipyardLocations == null)
                throw new ArgumentNullException(nameof(shipyardLocations));

            GameConfig.RecoveryConfig config = game.Config.Recovery;
            bool repairsFast = RecoveryLocationRules.HasFriendlyOperationalShipyard(
                ship,
                ship,
                shipyardLocations
            );
            int interval = repairsFast
                ? config.FastRepairIntervalTicks
                : config.NormalRepairIntervalTicks;
            if (interval <= 0)
            {
                interval = repairsFast
                    ? config.FastReplacementIntervalTicks
                    : config.NormalReplacementIntervalTicks;
            }
            return Math.Max(1, interval);
        }

        /// <summary>
        /// Returns the hull restored by one repair pulse.
        /// </summary>
        /// <param name="ship">The capital ship being repaired.</param>
        /// <returns>One tenth of the ship's maximum hull strength, with at least one point restored.</returns>
        internal static int GetRepairAmount(CapitalShip ship)
        {
            if (ship == null)
                throw new ArgumentNullException(nameof(ship));
            return Math.Max(1, ship.MaxHullStrength / _repairPulseDivisor);
        }

        /// <summary>
        /// Estimates the day when a capital ship's active hull-repair schedule will finish.
        /// </summary>
        /// <param name="ship">The capital ship whose repair schedule is inspected.</param>
        /// <param name="currentTick">The current game day.</param>
        /// <returns>The estimated completion day, or null when the ship is not actively repairing.</returns>
        internal static long? EstimateCompletionTick(CapitalShip ship, int currentTick)
        {
            if (ship == null)
                throw new ArgumentNullException(nameof(ship));
            if (
                !ship.IsDamaged()
                || ship.ManufacturingStatus != ManufacturingStatus.Complete
                || ((IMovable)ship).GetTransitMovement() != null
                || ship.NextRepairTick <= 0
                || ship.RepairIntervalTicks <= 0
            )
                return null;

            long damage = Math.Max(0L, (long)ship.MaxHullStrength - ship.CurrentHullStrength);
            long repairAmount = GetRepairAmount(ship);
            long pulses = (damage + repairAmount - 1L) / repairAmount;
            long firstPulse = Math.Max((long)currentTick, ship.NextRepairTick);
            return firstPulse + (pulses - 1L) * ship.RepairIntervalTicks;
        }
    }
}
