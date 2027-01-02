using System;
using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Game
{
    /// <summary>
    /// Accumulates campaign statistics in the same saved state as the simulation.
    /// </summary>
    [PersistableObject]
    public sealed class CampaignStatistics
    {
        public int TrackingStartTick { get; set; } = -1;
        public Dictionary<string, FactionCampaignStatistics> Factions { get; set; } = new();
        public Dictionary<string, bool> CapturedOfficers { get; set; } = new();
        public Dictionary<string, bool> KilledOfficers { get; set; } = new();

        /// <summary>
        /// Returns the counters for a participating faction, creating them on first use.
        /// </summary>
        /// <param name="factionID">The faction's stable instance identifier.</param>
        /// <returns>The faction's campaign counters.</returns>
        public FactionCampaignStatistics ForFaction(string factionID)
        {
            if (string.IsNullOrEmpty(factionID))
                throw new ArgumentException("A faction identifier is required.", nameof(factionID));

            if (!Factions.TryGetValue(factionID, out FactionCampaignStatistics statistics))
            {
                statistics = new FactionCampaignStatistics();
                Factions.Add(factionID, statistics);
            }
            return statistics;
        }
    }

    /// <summary>
    /// Stores lifetime counters and successful missions for one faction.
    /// </summary>
    [PersistableObject]
    public sealed class FactionCampaignStatistics
    {
        public long BattlesWon { get; set; }
        public long BattlesLost { get; set; }
        public long ShipsDestroyed { get; set; }
        public long ShipsLost { get; set; }
        public long OfficersCaptured { get; set; }
        public long OfficersKilled { get; set; }
        public long ResourcesMined { get; set; }
        public long ResourcesRefined { get; set; }
        public long ResourcesUsed { get; set; }
        public Dictionary<string, OfficerCampaignStatistics> Officers { get; set; } = new();
    }

    /// <summary>
    /// Retains an officer's identity and successful mission counts after leaving play.
    /// </summary>
    [PersistableObject]
    public sealed class OfficerCampaignStatistics
    {
        public string Name { get; set; }
        public Dictionary<string, long> SuccessfulMissions { get; set; } = new();
    }
}
