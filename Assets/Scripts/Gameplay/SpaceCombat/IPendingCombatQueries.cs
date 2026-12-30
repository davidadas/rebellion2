using Rebellion.Game.Results;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Reads the campaign's current battle decision without granting access to combat orders.
    /// </summary>
    public interface IPendingCombatQueries
    {
        /// <summary>
        /// Gets whether a battle is awaiting resolution.
        /// </summary>
        bool HasPendingDecision { get; }

        /// <summary>
        /// Gets whether the waiting forces can deploy into tactical combat.
        /// </summary>
        bool CanTakeCommand { get; }

        /// <summary>
        /// Rebuilds the decision snapshot from the current forces and retreat rules.
        /// </summary>
        /// <param name="result">The current snapshot, or null when no decision is pending.</param>
        /// <returns>Whether a decision is pending.</returns>
        bool TryGetPendingCombat(out PendingCombatResult result);
    }
}
