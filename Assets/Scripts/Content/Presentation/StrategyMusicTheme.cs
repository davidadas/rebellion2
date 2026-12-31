using System.Collections.Generic;
using Rebellion.Util.Serialization;

[PersistableObject]
public sealed class StrategyMusicTheme
{
    public List<string> NeutralTrackPaths { get; set; } = new List<string>();

    [PersistableReadAlias(nameof(StrongAdvantageTrackPath), Deprecated = true, SingleItem = true)]
    [PersistableCollectionItem(Name = "Path")]
    public List<string> StrongAdvantageTrackPaths { get; set; } = new();

    [PersistableIgnore(OnRead = true)]
    public string StrongAdvantageTrackPath
    {
        get => StrongAdvantageTrackPaths is { Count: > 0 } ? StrongAdvantageTrackPaths[0] : null;
        set => StrongAdvantageTrackPaths = value == null ? new() : new() { value };
    }

    [PersistableReadAlias(nameof(AdvantageTrackPath), Deprecated = true, SingleItem = true)]
    [PersistableCollectionItem(Name = "Path")]
    public List<string> AdvantageTrackPaths { get; set; } = new();

    [PersistableIgnore(OnRead = true)]
    public string AdvantageTrackPath
    {
        get => AdvantageTrackPaths is { Count: > 0 } ? AdvantageTrackPaths[0] : null;
        set => AdvantageTrackPaths = value == null ? new() : new() { value };
    }

    [PersistableReadAlias(nameof(DisadvantageTrackPath), Deprecated = true, SingleItem = true)]
    [PersistableCollectionItem(Name = "Path")]
    public List<string> DisadvantageTrackPaths { get; set; } = new();

    [PersistableIgnore(OnRead = true)]
    public string DisadvantageTrackPath
    {
        get => DisadvantageTrackPaths is { Count: > 0 } ? DisadvantageTrackPaths[0] : null;
        set => DisadvantageTrackPaths = value == null ? new() : new() { value };
    }

    public int NeutralTracksBetweenStrategicTracks { get; set; }

    public int PlanetRatioScale { get; set; }

    public int NoOpponentPlanetMultiplier { get; set; }

    public int StrongAdvantageMinimumRatio { get; set; }

    public int AdvantageMinimumRatio { get; set; }

    public int DisadvantageMaximumRatio { get; set; }

    /// <summary>
    /// Checks the settings required before selecting a player's next strategy track.
    /// </summary>
    /// <param name="theme">The player faction's resolved music theme.</param>
    /// <returns>The first playback error, or null when selection can proceed.</returns>
    public static string GetPlaybackError(StrategyMusicTheme theme)
    {
        if (theme == null)
            return "The player faction has no strategy music theme.";
        if (theme.NeutralTrackPaths == null || theme.NeutralTrackPaths.Count == 0)
            return "Strategy music requires neutral tracks.";
        if (theme.NeutralTracksBetweenStrategicTracks < 0)
            return "Strategy music cadence cannot be negative.";
        if (theme.PlanetRatioScale <= 0)
            return "Strategy music planet ratio scale must be positive.";
        if (theme.NoOpponentPlanetMultiplier <= 0)
            return "Strategy music no-opponent multiplier must be positive.";
        if (
            theme.StrongAdvantageMinimumRatio <= theme.AdvantageMinimumRatio
            || theme.AdvantageMinimumRatio <= theme.DisadvantageMaximumRatio
        )
            return "Strategy music planet ratio thresholds are invalid.";
        return null;
    }
}
