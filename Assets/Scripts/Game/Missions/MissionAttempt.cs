using Rebellion.Game.Units;

namespace Rebellion.Game.Missions
{
    /// <summary>
    /// A validated participant roll supplied in place of the ordinary success checks.
    /// </summary>
    internal sealed class MissionAttempt
    {
        internal IMissionParticipant SuccessfulParticipant { get; }

        /// <summary>
        /// Records an externally resolved attempt.
        /// </summary>
        /// <param name="successfulParticipant">The eligible participant who succeeded, or null when none succeeded.</param>
        internal MissionAttempt(IMissionParticipant successfulParticipant)
        {
            SuccessfulParticipant = successfulParticipant;
        }
    }
}
