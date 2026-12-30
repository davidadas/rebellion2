namespace Rebellion.Modding
{
    /// <summary>
    /// Captures one capital ship or fighter squadron.
    /// </summary>
    public sealed class SpaceCombatUnit
    {
        public string InstanceID { get; }
        public string TypeID { get; }
        public bool IsFighter { get; }
        public int Strength { get; }
        public string CarrierID { get; }

        /// <summary>
        /// Captures one capital ship or fighter squadron.
        /// </summary>
        /// <param name="instanceID">Campaign instance ID.</param>
        /// <param name="typeID">Content type ID.</param>
        /// <param name="isFighter">True for fighter squadrons.</param>
        /// <param name="strength">Current hull points or surviving fighters.</param>
        /// <param name="carrierID">Starting carrier, if any.</param>
        internal SpaceCombatUnit(
            string instanceID,
            string typeID,
            bool isFighter,
            int strength,
            string carrierID
        )
        {
            InstanceID = instanceID;
            TypeID = typeID;
            IsFighter = isFighter;
            Strength = strength;
            CarrierID = carrierID;
        }
    }
}
