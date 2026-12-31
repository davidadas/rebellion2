using System.Collections.Generic;
using Rebellion.Game.Messages;

/// <summary>
/// Defines shared non-themed sound resource paths used by strategy UI features.
/// </summary>
internal static class StrategyUISoundPaths
{
    public const string ChatReceived = ApplicationSounds.ChatReceived;

    public const string ControlPress = ApplicationSounds.ControlPress;

    public const string SectorWindowOpen = ApplicationSounds.SectorWindowOpen;

    public const string SectorWindowClose = ApplicationSounds.SectorWindowClose;

    public const string GalacticInformationOpen = ApplicationSounds.GalacticInformationOpen;

    public const string GalacticInformationControl = ApplicationSounds.GalacticInformationControl;

    public const string PlanetaryAssault = ApplicationSounds.PlanetaryAssault;

    public const string OrbitalBombardment = ApplicationSounds.OrbitalBombardment;

    /// <summary>
    /// Enumerates shared and themed sound-effect paths used by the strategy interface.
    /// </summary>
    /// <param name="theme">The active faction theme, or null when only shared paths are available.</param>
    /// <returns>The sound-effect resource paths to preload.</returns>
    internal static IEnumerable<string> GetPreloadPaths(FactionTheme theme)
    {
        yield return ChatReceived;
        yield return ControlPress;
        yield return SectorWindowOpen;
        yield return SectorWindowClose;
        yield return GalacticInformationOpen;
        yield return GalacticInformationControl;
        yield return OrbitalBombardment;
        yield return PlanetaryAssault;

        if (theme?.StrategyAdvisor is { } advisor)
        {
            foreach (string path in GetPlanetaryAssaultAdvisorAudioPaths(advisor))
                yield return path;
            foreach (string path in advisor.GetManagementAudioPaths())
                yield return path;
        }

        StrategyWindowSoundTheme windowSounds = theme?.StrategyWindowSounds;
        ConfirmDialogTheme confirmDialog = theme?.ConfirmDialogTheme;
        string[] themedPaths =
        {
            windowSounds?.PlanetWindowOpenSoundPath,
            windowSounds?.PlanetWindowExpandSoundPath,
            windowSounds?.PlanetWindowCollapseSoundPath,
            windowSounds?.PlanetWindowMinimizeSoundPath,
            confirmDialog?.ScrapRetireSoundPath,
            confirmDialog?.StopConstructionSoundPath,
        };
        foreach (string path in themedPaths)
        {
            if (!string.IsNullOrWhiteSpace(path))
                yield return path.Trim();
        }
    }

    /// <summary>
    /// Returns the configured droid and protocol audio paths for the planetary-assault advisor
    /// notification.
    /// </summary>
    /// <param name="advisor">The active faction advisor theme.</param>
    /// <returns>The planetary-assault advisor audio paths.</returns>
    private static IEnumerable<string> GetPlanetaryAssaultAdvisorAudioPaths(
        StrategyAdvisorTheme advisor
    )
    {
        StrategyAdvisorNotificationTheme assault = advisor.GetNotification(
            AdvisorNotificationType.PlanetaryAssault,
            null,
            AdvisorSubjectNotification.None
        );
        string droidPath = advisor.GetAnimationAudioPath(assault?.Droid);
        string protocolPath = advisor.GetAnimationAudioPath(assault?.Protocol);
        if (!string.IsNullOrWhiteSpace(droidPath))
            yield return droidPath;
        if (!string.IsNullOrWhiteSpace(protocolPath))
            yield return protocolPath;
    }
}
