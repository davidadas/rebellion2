namespace Rebellion.Modding
{
    /// <summary>
    /// Reports the final state of one combatant.
    /// </summary>
    public sealed class SpaceCombatUnitOutcome
    {
        public string InstanceID { get; }
        public int RemainingStrength { get; }
        public bool Withdrawn { get; }
        public string CarrierID { get; }

        /// <summary>
        /// Reports the final state of one combatant.
        /// </summary>
        /// <param name="instanceID">Campaign instance ID.</param>
        /// <param name="remainingStrength">Remaining hull points or fighters. Zero means destroyed.</param>
        /// <param name="withdrawn">Whether this surviving unit left combat.</param>
        /// <param name="carrierID">Recovery carrier for surviving fighters, if any.</param>
        public SpaceCombatUnitOutcome(
            string instanceID,
            int remainingStrength,
            bool withdrawn = false,
            string carrierID = null
        )
        {
            InstanceID = instanceID;
            RemainingStrength = remainingStrength;
            Withdrawn = withdrawn;
            CarrierID = carrierID;
        }
    }
}
