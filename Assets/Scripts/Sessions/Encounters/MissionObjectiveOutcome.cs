namespace Rebellion.Modding
{
    /// <summary>
    /// Replaces the participant roll. Campaign rules still determine the consequences.
    /// </summary>
    public sealed class MissionObjectiveOutcome
    {
        public string SuccessfulParticipantID { get; }

        /// <summary>
        /// Replaces the participant roll. Campaign rules still determine the consequences.
        /// </summary>
        /// <param name="successfulParticipantID">ID of the successful main participant, or null for failure.</param>
        public MissionObjectiveOutcome(string successfulParticipantID)
        {
            SuccessfulParticipantID = successfulParticipantID;
        }
    }
}
