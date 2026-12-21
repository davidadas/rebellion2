using System;
using System.Linq;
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

        return new VictorySummary
        {
            Faction = winner.GetDisplayName(),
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
    }

    private static int CountCaptives(Faction faction) =>
        faction
            .GetOwnedUnitsByType<Officer>(includeDisabled: true)
            .Count(officer => officer.IsCaptured && !officer.IsKilled);
}
