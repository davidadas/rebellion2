using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

/// <summary>
/// Captures the winning faction's final campaign information before the session ends.
/// </summary>
internal sealed class VictorySummary
{
    public string Faction { get; private set; }
    public string FactionID { get; private set; }
    public string GamePack { get; private set; }
    public GameSize GalaxySize { get; private set; }
    public GameDifficulty Difficulty { get; private set; }
    public bool IsCustomGame { get; private set; }
    public int Day { get; private set; }
    public int Seed { get; private set; }
    public int Planets { get; private set; }
    public int ConstructionYards { get; private set; }
    public int TrainingFacilities { get; private set; }
    public int Shipyards { get; private set; }
    public int FriendlyCaptives { get; private set; }
    public int OpposingCaptives { get; private set; }
    public string HistoryStatus { get; private set; }
    public IReadOnlyList<FactionHistory> Factions { get; private set; }

    /// <summary>
    /// Captures the campaign state needed by the victory screen.
    /// </summary>
    /// <param name="game">The finished campaign.</param>
    /// <param name="result">The victory result.</param>
    /// <param name="pack">The selected base content pack.</param>
    /// <returns>The captured victory summary.</returns>
    public static VictorySummary Capture(
        GameRoot game,
        VictoryResult result,
        ContentPackDefinition pack
    )
    {
        if (game == null)
            throw new ArgumentNullException(nameof(game));
        if (result?.Winner == null)
            throw new ArgumentException("A victory must have a winner.", nameof(result));
        if (pack == null)
            throw new ArgumentNullException(nameof(pack));

        Faction winner = result.Winner;
        Planet[] planets = winner
            .GetOwnedUnitsByType<Planet>()
            .Where(planet =>
                !planet.IsDestroyed
                && string.Equals(
                    planet.OwnerInstanceID,
                    winner.InstanceID,
                    StringComparison.Ordinal
                )
            )
            .ToArray();
        Building[] facilities = planets
            .SelectMany(planet => planet.GetChildren<Building>())
            .Where(building =>
                building.ManufacturingStatus == ManufacturingStatus.Complete
                && string.Equals(
                    building.OwnerInstanceID,
                    winner.InstanceID,
                    StringComparison.Ordinal
                )
            )
            .ToArray();
        GameSummary settings = game.Summary;

        VictorySummary summary = new VictorySummary
        {
            Faction = winner.GetDisplayName(),
            FactionID = winner.InstanceID,
            GamePack = string.IsNullOrWhiteSpace(pack.DisplayName) ? pack.ID : pack.DisplayName,
            GalaxySize = settings.GalaxySize,
            Difficulty = settings.Difficulty,
            IsCustomGame = settings.IsCustomGame,
            Day = result.Tick,
            Seed = settings.Seed,
            Planets = planets.Length,
            ConstructionYards = facilities.Count(building =>
                building.BuildingType == BuildingType.ConstructionFacility
            ),
            TrainingFacilities = facilities.Count(building =>
                building.BuildingType == BuildingType.TrainingFacility
            ),
            Shipyards = facilities.Count(building =>
                building.BuildingType == BuildingType.Shipyard
            ),
            FriendlyCaptives = CountCaptives(winner),
            OpposingCaptives = game.GetFactions()
                .Where(faction => faction != null && faction.InstanceID != winner.InstanceID)
                .Sum(CountCaptives),
        };
        summary.CaptureHistory(game, winner);
        return summary;
    }

    /// <summary>
    /// Copies and formats the recorded history before the session ends.
    /// </summary>
    /// <param name="game">The finished campaign.</param>
    /// <param name="winner">The winning faction.</param>
    private void CaptureHistory(GameRoot game, Faction winner)
    {
        CampaignStatistics history = game.CampaignStatistics;
        if (history.TrackingStartTick < 0)
        {
            HistoryStatus = "Historical statistics are unavailable: tracking has not begun.";
            Factions = Array.Empty<FactionHistory>();
            return;
        }
        HistoryStatus =
            history.TrackingStartTick > 0
                ? "Partial history — tracking began on day "
                    + FormatCount(history.TrackingStartTick)
                    + "."
                : string.Empty;

        IEnumerable<Faction> factions = new[] { winner }.Concat(
            game.GetFactions()
                .Where(faction => faction != null && faction.InstanceID != winner.InstanceID)
                .OrderBy(faction => faction.GetDisplayName(), StringComparer.Ordinal)
                .ThenBy(faction => faction.InstanceID, StringComparer.Ordinal)
        );
        List<FactionHistory> captured = new List<FactionHistory>();
        foreach (Faction faction in factions)
        {
            string factionName = faction.GetDisplayName();
            if (string.IsNullOrWhiteSpace(factionName))
                factionName = string.IsNullOrWhiteSpace(faction.InstanceID)
                    ? "Unknown faction"
                    : faction.InstanceID;
            FactionCampaignStatistics stats = null;
            if (!string.IsNullOrEmpty(faction.InstanceID))
                history.Factions?.TryGetValue(faction.InstanceID, out stats);
            stats ??= new FactionCampaignStatistics();
            FactionHistory factionHistory = new FactionHistory
            {
                Name = factionName,
                Values = new[]
                {
                    FormatCount(stats.BattlesWon),
                    FormatCount(stats.ShipsDestroyed),
                    FormatCount(stats.OfficersCaptured),
                    FormatCount(stats.OfficersKilled),
                    FormatCount(stats.ResourcesMined),
                    FormatCount(stats.ResourcesRefined),
                    FormatCount(stats.ResourcesUsed),
                },
                Missions = new Dictionary<string, string>(StringComparer.Ordinal),
            };

            IGrouping<string, MissionRecord>[] missions = (
                stats.Officers ?? new Dictionary<string, OfficerCampaignStatistics>()
            )
                .Where(officer => officer.Value?.SuccessfulMissions != null)
                .SelectMany(officer =>
                    officer
                        .Value.SuccessfulMissions.Where(mission =>
                            !string.IsNullOrWhiteSpace(mission.Key) && mission.Value > 0
                        )
                        .Select(mission => new MissionRecord
                        {
                            Mission = mission.Key,
                            Count = mission.Value,
                            ID = officer.Key,
                            Name = string.IsNullOrWhiteSpace(officer.Value.Name)
                                ? officer.Key
                                : officer.Value.Name,
                        })
                )
                .GroupBy(mission => mission.Mission)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .ToArray();
            foreach (IGrouping<string, MissionRecord> mission in missions)
            {
                long highest = mission.Max(entry => entry.Count);
                string names = string.Join(
                    ", ",
                    mission
                        .Where(entry => entry.Count == highest)
                        .OrderBy(entry => entry.Name, StringComparer.Ordinal)
                        .ThenBy(entry => entry.ID, StringComparer.Ordinal)
                        .Select(entry =>
                            string.IsNullOrWhiteSpace(entry.Name) ? "Unknown officer" : entry.Name
                        )
                );
                factionHistory.Missions.Add(mission.Key, names + " (" + FormatCount(highest) + ")");
            }
            captured.Add(factionHistory);
        }
        Factions = captured;
    }

    /// <summary>
    /// Formats a historical count for the current locale.
    /// </summary>
    /// <param name="count">The count to format.</param>
    /// <returns>The formatted count.</returns>
    private static string FormatCount(long count) =>
        count.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>
    /// Makes a mission identifier readable when no display name is available.
    /// </summary>
    /// <param name="id">The mission type identifier.</param>
    /// <returns>A readable label.</returns>
    internal static string MissionLabel(string id) =>
        Regex.Replace(
            Regex.Replace(id.Replace('_', ' ').Replace('-', ' '), @"([a-z0-9])([A-Z])", "$1 $2"),
            @"([A-Z])([A-Z][a-z])",
            "$1 $2"
        );

    private sealed class MissionRecord
    {
        public string Mission { get; set; }
        public long Count { get; set; }
        public string ID { get; set; }
        public string Name { get; set; }
    }

    internal sealed class FactionHistory
    {
        public string Name { get; set; }
        public string[] Values { get; set; }
        public Dictionary<string, string> Missions { get; set; }
    }

    /// <summary>
    /// Counts a faction's officers who are currently alive and captive.
    /// </summary>
    /// <param name="faction">The faction whose officers are counted.</param>
    /// <returns>The number of living captives.</returns>
    private static int CountCaptives(Faction faction) =>
        faction
            .GetOwnedUnitsByType<Officer>(includeDisabled: true)
            .Count(officer => officer.IsCaptured && !officer.IsKilled);
}
