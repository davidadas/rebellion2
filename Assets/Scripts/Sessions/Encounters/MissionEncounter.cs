using System;
using System.Collections.Generic;
using System.Linq;

namespace Rebellion.Modding
{
    /// <summary>
    /// Captures an objective after detection and foiling have been resolved.
    /// </summary>
    public sealed class MissionEncounter
    {
        public string InstanceID { get; }
        public string TypeID { get; }
        public string FactionID { get; }
        public string LocationID { get; }
        public string TargetID { get; }
        public IReadOnlyList<EncounterUnit> Participants { get; }

        /// <summary>
        /// Captures an objective after detection and foiling have been resolved.
        /// </summary>
        /// <param name="instanceID">Campaign instance ID.</param>
        /// <param name="typeID">Content type ID.</param>
        /// <param name="factionID">Issuing faction.</param>
        /// <param name="locationID">Mission location.</param>
        /// <param name="targetID">Specific entity targeted, if any.</param>
        /// <param name="participants">Active main participants eligible to attempt the objective.</param>
        internal MissionEncounter(
            string instanceID,
            string typeID,
            string factionID,
            string locationID,
            string targetID,
            IEnumerable<EncounterUnit> participants
        )
        {
            InstanceID = instanceID;
            TypeID = typeID;
            FactionID = factionID;
            LocationID = locationID;
            TargetID = targetID;
            Participants = Array.AsReadOnly(
                (participants ?? throw new ArgumentNullException(nameof(participants))).ToArray()
            );
        }
    }
}
