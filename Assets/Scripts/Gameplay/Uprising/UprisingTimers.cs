using System;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Schedules uprising pulses and orders simultaneous deadlines.
    /// </summary>
    internal sealed class UprisingTimers
    {
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _provider;
        private readonly GarrisonRules _rules;

        /// <summary>
        /// Schedules uprising pulses and orders simultaneous deadlines.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="provider">The campaign random number provider.</param>
        /// <param name="rules">Garrison strength and control rules.</param>
        public UprisingTimers(GameRoot game, IRandomNumberProvider provider, GarrisonRules rules)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        }

        /// <summary>
        /// Ensures every timer required by an active uprising is armed.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        internal void SynchronizeActiveUprising(Planet planet, Faction faction)
        {
            GameConfig.UprisingConfig config = _game.Config.Uprising;
            SynchronizeUprisingClearTimer(planet, faction);

            if (planet.NextUprisingSupportDriftTick <= 0)
            {
                planet.NextUprisingSupportDriftTick = ArmTimer(
                    config.ActiveSupportDriftMinTicks,
                    config.ActiveSupportDriftMaxTicks
                );
                planet.UprisingSupportDriftTimerOrder = ClaimTimerOrder(planet);
            }

            if (planet.NextUprisingIncidentTick <= 0)
            {
                planet.NextUprisingIncidentTick = ArmTimer(
                    config.IncidentPulseMinTicks,
                    config.IncidentPulseMaxTicks
                );
                planet.UprisingIncidentTimerOrder = ClaimTimerOrder(planet);
            }
        }

        /// <summary>
        /// Arms or clears the uprising-end timer according to current garrison strength.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        private void SynchronizeUprisingClearTimer(Planet planet, Faction faction)
        {
            int surplus = _rules.CalculateGarrisonSurplus(planet, faction);
            if (surplus < 0)
            {
                planet.NextUprisingClearTick = 0;
                planet.UprisingClearTimerOrder = 0;
                return;
            }

            if (planet.NextUprisingClearTick > 0)
                return;

            GameConfig.UprisingConfig config = _game.Config.Uprising;
            planet.NextUprisingClearTick = ArmTimer(
                config.ClearUprisingMinTicks,
                config.ClearUprisingMaxTicks
            );
            planet.UprisingClearTimerOrder = ClaimTimerOrder(planet);
        }

        /// <summary>
        /// Returns whether the support-drift timer is the next due uprising timer.
        /// </summary>
        /// <param name="planet">The planet whose timers are evaluated.</param>
        /// <returns>True when support drift should resolve next.</returns>
        internal bool IsSupportDriftNext(Planet planet)
        {
            return IsNextDueTimer(
                planet.NextUprisingSupportDriftTick,
                planet.UprisingSupportDriftTimerOrder,
                planet.NextUprisingIncidentTick,
                planet.UprisingIncidentTimerOrder,
                planet.NextUprisingClearTick,
                planet.UprisingClearTimerOrder
            );
        }

        /// <summary>
        /// Returns whether the incident timer is the next due uprising timer.
        /// </summary>
        /// <param name="planet">The planet whose timers are evaluated.</param>
        /// <returns>True when an incident should resolve next.</returns>
        internal bool IsIncidentNext(Planet planet)
        {
            return IsNextDueTimer(
                planet.NextUprisingIncidentTick,
                planet.UprisingIncidentTimerOrder,
                planet.NextUprisingSupportDriftTick,
                planet.UprisingSupportDriftTimerOrder,
                planet.NextUprisingClearTick,
                planet.UprisingClearTimerOrder
            );
        }

        /// <summary>
        /// Returns whether the uprising-clear timer is the next due uprising timer.
        /// </summary>
        /// <param name="planet">The planet whose timers are evaluated.</param>
        /// <returns>True when the uprising should clear next.</returns>
        internal bool IsClearNext(Planet planet)
        {
            return IsNextDueTimer(
                planet.NextUprisingClearTick,
                planet.UprisingClearTimerOrder,
                planet.NextUprisingSupportDriftTick,
                planet.UprisingSupportDriftTimerOrder,
                planet.NextUprisingIncidentTick,
                planet.UprisingIncidentTimerOrder
            );
        }

        /// <summary>
        /// Returns whether a candidate timer is due before two competing timers.
        /// </summary>
        /// <param name="candidateTick">The candidate timer's scheduled tick.</param>
        /// <param name="candidateOrder">The candidate timer's tie-break order.</param>
        /// <param name="firstOtherTick">The first competing timer's scheduled tick.</param>
        /// <param name="firstOtherOrder">The first competing timer's tie-break order.</param>
        /// <param name="secondOtherTick">The second competing timer's scheduled tick.</param>
        /// <param name="secondOtherOrder">The second competing timer's tie-break order.</param>
        /// <returns>True when the candidate is due and no competing timer precedes it.</returns>
        private bool IsNextDueTimer(
            int candidateTick,
            int candidateOrder,
            int firstOtherTick,
            int firstOtherOrder,
            int secondOtherTick,
            int secondOtherOrder
        )
        {
            if (candidateTick <= 0 || candidateTick > _game.CurrentTick)
                return false;

            return !IsScheduledBefore(
                    firstOtherTick,
                    firstOtherOrder,
                    candidateTick,
                    candidateOrder
                )
                && !IsScheduledBefore(
                    secondOtherTick,
                    secondOtherOrder,
                    candidateTick,
                    candidateOrder
                );
        }

        /// <summary>
        /// Returns whether a scheduled timer is due before a candidate timer.
        /// </summary>
        /// <param name="scheduledTick">The competing timer's scheduled tick.</param>
        /// <param name="timerOrder">The competing timer's tie-break order.</param>
        /// <param name="candidateTick">The candidate timer's scheduled tick.</param>
        /// <param name="candidateOrder">The candidate timer's tie-break order.</param>
        /// <returns>True when the competing timer should resolve first.</returns>
        private bool IsScheduledBefore(
            int scheduledTick,
            int timerOrder,
            int candidateTick,
            int candidateOrder
        )
        {
            return scheduledTick > 0
                && scheduledTick <= _game.CurrentTick
                && (
                    scheduledTick < candidateTick
                    || scheduledTick == candidateTick && timerOrder < candidateOrder
                );
        }

        /// <summary>
        /// Schedules a new uprising timer from the current tick.
        /// </summary>
        /// <param name="minimumDelay">The minimum timer delay.</param>
        /// <param name="maximumDelay">The maximum timer delay.</param>
        /// <returns>The scheduled tick.</returns>
        private int ArmTimer(int minimumDelay, int maximumDelay)
        {
            return _game.CurrentTick + RollTimerDelay(minimumDelay, maximumDelay);
        }

        /// <summary>
        /// Advances a recurring uprising timer from its prior scheduled tick.
        /// </summary>
        /// <param name="scheduledTick">The timer's prior scheduled tick.</param>
        /// <param name="minimumDelay">The minimum recurrence delay.</param>
        /// <param name="maximumDelay">The maximum recurrence delay.</param>
        /// <returns>The next scheduled tick.</returns>
        private int AdvanceTimer(int scheduledTick, int minimumDelay, int maximumDelay)
        {
            return scheduledTick + RollTimerDelay(minimumDelay, maximumDelay);
        }

        /// <summary>
        /// Rolls an inclusive uprising timer delay within two configured bounds.
        /// </summary>
        /// <param name="minimumDelay">The first configured delay bound.</param>
        /// <param name="maximumDelay">The second configured delay bound.</param>
        /// <returns>The rolled delay.</returns>
        private int RollTimerDelay(int minimumDelay, int maximumDelay)
        {
            int lowerBound = Math.Min(minimumDelay, maximumDelay);
            int upperBound = Math.Max(minimumDelay, maximumDelay);
            return _provider.NextInt(lowerBound, upperBound + 1);
        }

        /// <summary>
        /// Claims the next deterministic tie-break order for a planet's uprising timers.
        /// </summary>
        /// <param name="planet">The planet owning the timers.</param>
        /// <returns>The claimed timer order.</returns>
        private static int ClaimTimerOrder(Planet planet)
        {
            planet.NextUprisingTimerOrder++;
            return planet.NextUprisingTimerOrder;
        }

        /// <summary>
        /// Reschedules the next pulse from its previous due tick after checking for suppression.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The faction in control.</param>
        /// <param name="scheduledTick">The tick of the pulse just applied.</param>
        internal void RescheduleSupportDrift(Planet planet, Faction faction, int scheduledTick)
        {
            SynchronizeUprisingClearTimer(planet, faction);
            GameConfig.UprisingConfig config = _game.Config.Uprising;
            planet.NextUprisingSupportDriftTick = AdvanceTimer(
                scheduledTick,
                config.ActiveSupportDriftMinTicks,
                config.ActiveSupportDriftMaxTicks
            );
            planet.UprisingSupportDriftTimerOrder = ClaimTimerOrder(planet);
        }

        /// <summary>
        /// Reschedules the next pulse from its previous due tick after checking for suppression.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The faction in control.</param>
        /// <param name="scheduledTick">The tick of the pulse just applied.</param>
        internal void RescheduleIncident(Planet planet, Faction faction, int scheduledTick)
        {
            SynchronizeUprisingClearTimer(planet, faction);
            GameConfig.UprisingConfig config = _game.Config.Uprising;
            planet.NextUprisingIncidentTick = AdvanceTimer(
                scheduledTick,
                config.IncidentPulseMinTicks,
                config.IncidentPulseMaxTicks
            );
            planet.UprisingIncidentTimerOrder = ClaimTimerOrder(planet);
        }
    }
}
