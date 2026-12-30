using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.UIState;

internal sealed class StrategyMusicController
{
    private const string _neutralTracksRemainingStateID = "MusicNeutralTracksRemaining";
    private readonly Func<string> getPlayerFactionId;
    private readonly Func<int, int, int> getRandomIndex;
    private readonly Func<StrategyMusicTheme> getTheme;
    private readonly Func<UIStateSection> getUIState;
    private readonly Func<IReadOnlyList<Planet>> getVisiblePlanets;
    private readonly Action<Func<string>> playDynamicPlaylist;
    private readonly Action stopMusic;

    /// <summary>
    /// Initializes a new instance of the StrategyMusicController class.
    /// </summary>
    /// <param name="getVisiblePlanets">Returns planets from the current faction-visible snapshot.</param>
    /// <param name="getPlayerFactionId">Returns the viewing player's faction identifier.</param>
    /// <param name="getTheme">The get theme.</param>
    /// <param name="getUIState">Returns the active player's saved strategy interface state.</param>
    /// <param name="getRandomIndex">The get random index.</param>
    /// <param name="playDynamicPlaylist">The play dynamic playlist.</param>
    /// <param name="stopMusic">The stop music.</param>
    internal StrategyMusicController(
        Func<IReadOnlyList<Planet>> getVisiblePlanets,
        Func<string> getPlayerFactionId,
        Func<StrategyMusicTheme> getTheme,
        Func<UIStateSection> getUIState,
        Func<int, int, int> getRandomIndex,
        Action<Func<string>> playDynamicPlaylist,
        Action stopMusic
    )
    {
        this.getVisiblePlanets =
            getVisiblePlanets ?? throw new ArgumentNullException(nameof(getVisiblePlanets));
        this.getPlayerFactionId =
            getPlayerFactionId ?? throw new ArgumentNullException(nameof(getPlayerFactionId));
        this.getTheme = getTheme ?? throw new ArgumentNullException(nameof(getTheme));
        this.getUIState = getUIState ?? throw new ArgumentNullException(nameof(getUIState));
        this.getRandomIndex =
            getRandomIndex ?? throw new ArgumentNullException(nameof(getRandomIndex));
        this.playDynamicPlaylist =
            playDynamicPlaylist ?? throw new ArgumentNullException(nameof(playDynamicPlaylist));
        this.stopMusic = stopMusic ?? throw new ArgumentNullException(nameof(stopMusic));
    }

    /// <summary>
    /// Resumes dynamic strategy music selection.
    /// </summary>
    internal void Resume()
    {
        playDynamicPlaylist(SelectNextTrack);
    }

    /// <summary>
    /// Stops strategy music while preserving the saved rotation position.
    /// </summary>
    internal void Reset()
    {
        stopMusic();
    }

    /// <summary>
    /// Selects next track.
    /// </summary>
    /// <returns>The selected next track.</returns>
    private string SelectNextTrack()
    {
        StrategyMusicTheme theme = getTheme();
        if (StrategyMusicTheme.GetPlaybackError(theme) is string error)
            throw new InvalidOperationException(error);
        UIStateSection state =
            getUIState()
            ?? throw new InvalidOperationException("Strategy music has no saved interface state.");
        int neutralTracksRemaining =
            state.Values.TryGetValue(_neutralTracksRemainingStateID, out string value)
            && int.TryParse(
                value,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int saved
            )
                ? Math.Clamp(saved, 0, theme.NeutralTracksBetweenStrategicTracks)
                : 0;
        string track =
            neutralTracksRemaining > 0 ? SelectNeutralTrack(theme) : SelectStrategicTrack(theme);
        state.Values[_neutralTracksRemainingStateID] = (
            neutralTracksRemaining > 0
                ? neutralTracksRemaining - 1
                : theme.NeutralTracksBetweenStrategicTracks
        ).ToString(CultureInfo.InvariantCulture);
        return track;
    }

    /// <summary>
    /// Selects strategic track.
    /// </summary>
    /// <param name="theme">The theme.</param>
    /// <returns>The selected strategic track.</returns>
    private string SelectStrategicTrack(StrategyMusicTheme theme)
    {
        int planetRatio = GetPlanetRatio(theme);
        if (planetRatio >= theme.StrongAdvantageMinimumRatio)
            return SelectTrack(
                theme.StrongAdvantageTrackPaths,
                nameof(theme.StrongAdvantageTrackPaths)
            );
        if (planetRatio >= theme.AdvantageMinimumRatio)
            return SelectTrack(theme.AdvantageTrackPaths, nameof(theme.AdvantageTrackPaths));
        if (planetRatio <= theme.DisadvantageMaximumRatio)
            return SelectTrack(theme.DisadvantageTrackPaths, nameof(theme.DisadvantageTrackPaths));
        return SelectNeutralTrack(theme);
    }

    /// <summary>
    /// Gets planet ratio.
    /// </summary>
    /// <param name="theme">The theme.</param>
    /// <returns>The requested planet ratio.</returns>
    private int GetPlanetRatio(StrategyMusicTheme theme)
    {
        IReadOnlyList<Planet> planets =
            getVisiblePlanets()
            ?? throw new InvalidOperationException(
                "Strategy music has no faction-visible galaxy snapshot."
            );
        string playerFactionId = getPlayerFactionId();
        int playerPlanetCount = planets.Count(planet =>
            planet?.IsColonized == true && planet.OwnerInstanceID == playerFactionId
        );
        int opponentPlanetCount = planets.Count(planet =>
            planet?.IsColonized == true
            && !string.IsNullOrEmpty(planet.OwnerInstanceID)
            && planet.OwnerInstanceID != playerFactionId
        );

        return opponentPlanetCount == 0
            ? playerPlanetCount * theme.NoOpponentPlanetMultiplier
            : playerPlanetCount * theme.PlanetRatioScale / opponentPlanetCount;
    }

    /// <summary>
    /// Chooses a background track at the existing point in the saved rotation.
    /// </summary>
    /// <param name="theme">The player's strategy music settings.</param>
    /// <returns>The selected background track.</returns>
    private string SelectNeutralTrack(StrategyMusicTheme theme) =>
        SelectTrack(theme.NeutralTrackPaths, nameof(theme.NeutralTrackPaths), chooseSingle: true);

    /// <summary>
    /// Selects from a complete situation playlist without advancing the random sequence
    /// for a single fixed strategic track.
    /// </summary>
    /// <param name="paths">The paths for the current situation.</param>
    /// <param name="member">The setting to report if a path is missing.</param>
    /// <param name="chooseSingle">Whether to use the background picker even for one entry.</param>
    /// <returns>The selected resource path.</returns>
    private string SelectTrack(
        IReadOnlyList<string> paths,
        string member,
        bool chooseSingle = false
    )
    {
        if (paths == null || paths.Count == 0)
            throw new InvalidOperationException($"Strategy music theme is missing {member}.");
        int index = paths.Count == 1 && !chooseSingle ? 0 : getRandomIndex(0, paths.Count);
        if (index < 0 || index >= paths.Count)
            throw new InvalidOperationException(
                $"Strategy music selected invalid track index {index} for {member}."
            );
        return RequireTrackPath(paths[index], $"{member}[{index}]");
    }

    /// <summary>
    /// Checks that the selected entry contains a resource path.
    /// </summary>
    /// <param name="resourcePath">The selected path.</param>
    /// <param name="propertyName">The indexed theme setting.</param>
    /// <returns>The configured path.</returns>
    private static string RequireTrackPath(string resourcePath, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(resourcePath))
        {
            throw new InvalidOperationException($"Strategy music theme is missing {propertyName}.");
        }

        return resourcePath;
    }
}
