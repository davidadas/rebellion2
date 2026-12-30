namespace Rebellion.Modding
{
    /// <summary>
    /// Identifies one participant in the campaign.
    /// </summary>
    public sealed class EncounterUnit
    {
        public string InstanceID { get; }
        public string TypeID { get; }

        /// <summary>
        /// Identifies one participant in the campaign.
        /// </summary>
        /// <param name="instanceID">Campaign instance ID.</param>
        /// <param name="typeID">Content type ID.</param>
        internal EncounterUnit(string instanceID, string typeID)
        {
            InstanceID = instanceID;
            TypeID = typeID;
        }
    }
}
