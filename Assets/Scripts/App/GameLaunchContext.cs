using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Multiplayer;

/// <summary>
/// Carries new-game and load-game selections between menu and strategy scenes.
/// </summary>
public static class GameLaunchContext
{
    /// <summary>
    /// Gets the launch settings for a new game.
    /// </summary>
    public static GameSummary Summary { get; private set; } = new GameSummary();

    public static string SaveFileName { get; set; }

    public static bool IsLoadGame { get; set; }

    public static bool PlayIntroCutscene { get; set; }

    /// <summary>
    /// Gets whether the pending strategy launch belongs to a negotiated multiplayer session.
    /// </summary>
    public static bool IsMultiplayer { get; private set; }

    /// <summary>
    /// Gets the faction presented and controlled on this machine.
    /// </summary>
    public static string LocalPlayerFactionID { get; private set; }

    /// <summary>
    /// Configures the next strategy-scene launch to restore a save.
    /// </summary>
    /// <param name="fileName">The save identifier to restore.</param>
    public static void PrepareSaveLoad(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("A save file name is required.", nameof(fileName));

        SaveFileName = fileName;
        IsLoadGame = true;
        PlayIntroCutscene = false;
        IsMultiplayer = false;
        LocalPlayerFactionID = null;
    }

    /// <summary>
    /// Restores the launch context to the authored new-game defaults.
    /// </summary>
    /// <param name="contentPack">The active content pack.</param>
    public static void Reset(ContentPack contentPack)
    {
        Summary = CreateDefaultSummary(contentPack);
        SaveFileName = null;
        IsLoadGame = false;
        PlayIntroCutscene = false;
        IsMultiplayer = false;
        LocalPlayerFactionID = null;
    }

    /// <summary>
    /// Replaces the pending launch configuration with a detached custom-game summary.
    /// </summary>
    /// <param name="summary">The complete custom-game configuration.</param>
    internal static void ApplyCustomGameSummary(GameSummary summary)
    {
        Summary = (summary ?? throw new ArgumentNullException(nameof(summary))).CreateCopy();
        SaveFileName = null;
        IsLoadGame = false;
        PlayIntroCutscene = false;
        IsMultiplayer = false;
        LocalPlayerFactionID = null;
    }

    /// <summary>
    /// Configures the next strategy launch from an agreed multiplayer handshake.
    /// </summary>
    /// <param name="configuration">The negotiated game and local faction settings.</param>
    public static void PrepareMultiplayer(MultiplayerLaunchConfiguration configuration)
    {
        if (configuration == null)
            throw new ArgumentNullException(nameof(configuration));

        Summary = configuration.Summary.CreateCopy();
        SaveFileName = null;
        IsLoadGame = false;
        PlayIntroCutscene = false;
        IsMultiplayer = true;
        LocalPlayerFactionID = configuration.LocalFactionID;
    }

    /// <summary>
    /// Discovers one launchable release per installed pack, retaining an available remembered release.
    /// </summary>
    /// <param name="contentRootPath">The installed content directory.</param>
    /// <param name="preferences">The saved release choices.</param>
    /// <returns>The release presented for each installed pack.</returns>
    internal static IReadOnlyList<ContentPackDefinition> DiscoverDefaultScenarioPacks(
        string contentRootPath,
        UserContentSettings preferences
    )
    {
        if (preferences == null)
            throw new ArgumentNullException(nameof(preferences));

        string[] rememberedPackIDs = (
            preferences.PackVersions ?? Array.Empty<ContentPackVersionPreference>()
        )
            .Select(selection => selection?.PackID)
            .Concat(
                (preferences.ModLoadOrders ?? Array.Empty<ContentModOrderPreference>()).Select(
                    order => order?.PackID
                )
            )
            .Append(preferences.ActivePackID)
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        ContentPackDependency[] rememberedReleases = rememberedPackIDs
            .Select(id => new ContentPackDependency
            {
                ID = id,
                Version = preferences.GetPackVersion(id),
            })
            .Where(selection => !string.IsNullOrEmpty(selection.Version))
            .ToArray();

        return ContentPackLoader
            .DiscoverPackReleases(contentRootPath, rememberedReleases)
            .GroupBy(pack => pack.ID, StringComparer.Ordinal)
            .Select(group =>
            {
                string rememberedVersion = preferences.GetPackVersion(group.Key);
                return group.FirstOrDefault(pack => pack.Version == rememberedVersion)
                    ?? group
                        .OrderByDescending(
                            pack => pack.Version,
                            ContentPackageManifest.VersionComparer
                        )
                        .First();
            })
            .ToArray();
    }

    /// <summary>
    /// Captures the content selection for opening a new game's default scenario.
    /// </summary>
    /// <param name="activePack">The loaded pack and its applied content layers.</param>
    /// <param name="packID">The selected installed pack identity.</param>
    /// <param name="preferences">The saved release and mod choices.</param>
    /// <param name="packVersion">The selected installed release, or null to use the remembered release.</param>
    /// <returns>A load operation that can run on the caller's chosen thread.</returns>
    internal static Func<ContentPack> PrepareDefaultScenarioLoad(
        ContentPack activePack,
        string packID,
        UserContentSettings preferences,
        string packVersion = null
    )
    {
        string rememberedPackVersion = preferences.GetPackVersion(packID);
        string selectedPackVersion = packVersion ?? rememberedPackVersion;
        string modPreferenceVersion =
            packVersion != null && string.IsNullOrEmpty(rememberedPackVersion)
                ? rememberedPackVersion
                : selectedPackVersion;
        if (
            activePack.Definition.ID == packID
            && (
                string.IsNullOrEmpty(selectedPackVersion)
                || activePack.Definition.Version == selectedPackVersion
            )
        )
            return () =>
                ContentPackLoader.LoadPack(activePack.FileResolver, activePack.Definition, null);

        string[] disabledModIDs = preferences.DisabledModIDs;
        IReadOnlyList<string> modOrder = preferences.GetModLoadOrder(packID, modPreferenceVersion);
        IReadOnlyList<string> modVersions = preferences.GetModVersions(
            packID,
            modPreferenceVersion
        );
        IReadOnlyList<string> projectFolders = preferences.GetModProjectFolders(
            packID,
            modPreferenceVersion
        );
        return () =>
            ContentPackLoader.OpenDefaultScenario(
                activePack.ContentRootPath,
                packID,
                disabledModIDs,
                modOrder,
                appliedModVersions: modVersions,
                modProjectFolders: projectFolders,
                packVersion: selectedPackVersion
            );
    }

    /// <summary>
    /// Creates the default launch summary.
    /// </summary>
    /// <param name="contentPack">The active content pack.</param>
    /// <returns>The default launch summary.</returns>
    internal static GameSummary CreateDefaultSummary(ContentPack contentPack) =>
        (
            contentPack ?? throw new ArgumentNullException(nameof(contentPack))
        ).CreateDefaultGameSummary();
}
