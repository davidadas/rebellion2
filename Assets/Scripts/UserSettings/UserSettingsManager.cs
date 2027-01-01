using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Rebellion.Multiplayer;
using Rebellion.Util.IO;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Loads, applies, captures, and saves user settings.
/// </summary>
public sealed class UserSettingsManager
{
    private const string _settingsFileName = "user-settings.json";

    private readonly AudioManager _audioManager;
    private readonly DisplayManager _displayManager;
    private readonly GraphicsManager _graphicsManager;
    private readonly InputManager _inputManager;
    private readonly IAnalyticsConsentRuntime _analyticsConsentRuntime;
    private readonly string _settingsFilePathOverride;
    private UserContentSettings _savedContent = new();
    private JObject _fallbackPreferences;

    /// <summary>
    /// Gets the active user settings.
    /// </summary>
    public UserSettings Settings { get; private set; }

    /// <summary>
    /// Creates a user settings manager for the supplied runtime systems.
    /// </summary>
    /// <param name="audioManager">The audio manager that receives audio settings.</param>
    /// <param name="displayManager">The display manager that receives video settings.</param>
    /// <param name="inputManager">The input manager that receives binding overrides.</param>
    public UserSettingsManager(
        AudioManager audioManager,
        DisplayManager displayManager,
        InputManager inputManager
    )
        : this(audioManager, displayManager, null, inputManager, null, null) { }

    /// <summary>
    /// Creates a user settings manager for the supplied runtime systems.
    /// </summary>
    /// <param name="audioManager">The audio manager that receives audio settings.</param>
    /// <param name="displayManager">The display manager that receives display settings.</param>
    /// <param name="graphicsManager">The graphics manager that receives URP settings.</param>
    /// <param name="inputManager">The input manager that receives binding overrides.</param>
    public UserSettingsManager(
        AudioManager audioManager,
        DisplayManager displayManager,
        GraphicsManager graphicsManager,
        InputManager inputManager
    )
        : this(audioManager, displayManager, graphicsManager, inputManager, null, null) { }

    /// <summary>
    /// Creates a user settings manager for every supplied runtime system.
    /// </summary>
    /// <param name="audioManager">The audio manager that receives audio settings.</param>
    /// <param name="displayManager">The display manager that receives display settings.</param>
    /// <param name="graphicsManager">The graphics manager that receives URP settings.</param>
    /// <param name="inputManager">The input manager that receives binding overrides.</param>
    /// <param name="analyticsConsentRuntime">The analytics consent runtime.</param>
    internal UserSettingsManager(
        AudioManager audioManager,
        DisplayManager displayManager,
        GraphicsManager graphicsManager,
        InputManager inputManager,
        IAnalyticsConsentRuntime analyticsConsentRuntime
    )
        : this(
            audioManager,
            displayManager,
            graphicsManager,
            inputManager,
            analyticsConsentRuntime,
            null
        ) { }

    /// <summary>
    /// Creates a user settings manager that uses the given file path.
    /// </summary>
    /// <param name="audioManager">The audio manager that receives audio settings.</param>
    /// <param name="displayManager">The display manager that receives video settings.</param>
    /// <param name="inputManager">The input manager that receives binding overrides.</param>
    /// <param name="settingsFilePath">The exact settings file path.</param>
    internal UserSettingsManager(
        AudioManager audioManager,
        DisplayManager displayManager,
        InputManager inputManager,
        string settingsFilePath
    )
        : this(audioManager, displayManager, null, inputManager, null, settingsFilePath) { }

    /// <summary>
    /// Creates a user settings manager that uses the given file path and graphics owner.
    /// </summary>
    /// <param name="audioManager">The audio manager that receives audio settings.</param>
    /// <param name="displayManager">The display manager that receives display settings.</param>
    /// <param name="graphicsManager">The graphics manager that receives URP settings.</param>
    /// <param name="inputManager">The input manager that receives binding overrides.</param>
    /// <param name="settingsFilePath">The exact settings file path.</param>
    internal UserSettingsManager(
        AudioManager audioManager,
        DisplayManager displayManager,
        GraphicsManager graphicsManager,
        InputManager inputManager,
        string settingsFilePath
    )
        : this(audioManager, displayManager, graphicsManager, inputManager, null, settingsFilePath)
    { }

    /// <summary>
    /// Creates a user settings manager with explicit runtime systems and persistence path.
    /// </summary>
    /// <param name="audioManager">The audio manager that receives audio settings.</param>
    /// <param name="displayManager">The display manager that receives display settings.</param>
    /// <param name="graphicsManager">The graphics manager that receives URP settings.</param>
    /// <param name="inputManager">The input manager that receives binding overrides.</param>
    /// <param name="analyticsConsentRuntime">The analytics consent runtime.</param>
    /// <param name="settingsFilePath">The exact settings file path.</param>
    internal UserSettingsManager(
        AudioManager audioManager,
        DisplayManager displayManager,
        GraphicsManager graphicsManager,
        InputManager inputManager,
        IAnalyticsConsentRuntime analyticsConsentRuntime,
        string settingsFilePath
    )
    {
        _audioManager = audioManager;
        _displayManager = displayManager ?? throw new ArgumentNullException(nameof(displayManager));
        _graphicsManager = graphicsManager;
        _inputManager = inputManager;
        _analyticsConsentRuntime = analyticsConsentRuntime;
        _settingsFilePathOverride = settingsFilePath;
    }

    /// <summary>
    /// Reads the saved content selection from the settings file before the settings
    /// system is initialized.
    /// </summary>
    /// <returns>The persisted preferences, or new-installation defaults.</returns>
    public static UserContentSettings ReadContentSelection()
    {
        ReadStartupSettings(out UserContentSettings content);
        return content;
    }

    /// <summary>
    /// Reads one snapshot for both pack resolution and the running game's settings baseline.
    /// </summary>
    /// <param name="content">The selection to load now, with all mods off if the read failed.</param>
    /// <returns>The settings snapshot, or null so the settings manager retries a failed read.</returns>
    internal static UserSettings ReadStartupSettings(out UserContentSettings content)
    {
        var settings = ReadStartupFile(out var error);
        content = settings.Content;
        if (error == null)
            return settings;

        GameLogger.Warning($"Failed to read content settings: {error.Message}");
        return null;
    }

    /// <summary>
    /// Reads content preferences while preserving the failure needed by corrective UI actions.
    /// </summary>
    /// <param name="selection">The normalized selection when reading succeeds.</param>
    /// <param name="error">The read or parse failure, or null on success.</param>
    /// <returns>Whether the saved preferences could be read, including a missing settings file.</returns>
    public static bool TryReadContentSelection(
        out UserContentSettings selection,
        out Exception error
    )
    {
        var settings = ReadStartupFile(out error);
        selection = error == null ? settings.Content : null;
        return error == null;
    }

    /// <summary>
    /// Reads the settings before runtime services exist, preserving errors for the editor.
    /// </summary>
    /// <param name="error">The read or parse failure, or null if the file is readable or absent.</param>
    /// <returns>The startup settings, defaulting to no mods for a missing or unreadable selection.</returns>
    private static UserSettings ReadStartupFile(out Exception error)
    {
        error = null;
        try
        {
            string path = Path.Combine(UserDataPaths.GameRoot, _settingsFileName);
            if (File.Exists(path))
            {
                var settings =
                    DeserializeSettings(AtomicTextFile.ReadAllText(path))
                    ?? throw new InvalidDataException("The user settings could not be read.");
                settings.Content ??= new UserContentSettings { HasModLoadOrderPreferences = true };
                settings.Content.Normalize();
                return settings;
            }
        }
        catch (Exception exception)
        {
            error = exception;
        }
        return CreateSafeDefaults();
    }

    /// <summary>
    /// Updates only content selection from the companion toolkit without capturing runtime settings.
    /// </summary>
    /// <param name="contentRoot">The installed content used to resolve compatible add-ons.</param>
    /// <param name="packID">The selected pack, or null to retain the saved selection.</param>
    /// <param name="scenarioID">The selected scenario when changing packs.</param>
    /// <param name="mods">The add-ons whose enabled state is being changed.</param>
    /// <param name="enabled">Whether those add-ons should be enabled.</param>
    /// <param name="packVersion">The selected pack release, or null to retain its remembered release.</param>
    /// <param name="removedPacks">Pack releases removed from the installed inventory.</param>
    /// <param name="removedMods">Add-on releases already removed from disk, whose saved membership must be cleared without loading their content.</param>
    /// <returns>The required code approval, or null when the selection was saved.</returns>
    public static CodeModApproval UpdateContentSelection(
        string contentRoot,
        string packID,
        string scenarioID,
        IReadOnlyList<InstalledModContent> mods,
        bool enabled,
        string packVersion = null,
        IReadOnlyList<InstalledModContent> removedPacks = null,
        IReadOnlyList<InstalledModContent> removedMods = null
    ) =>
        UpdateContentSelectionAtPath(
            Path.Combine(UserDataPaths.GameRoot, _settingsFileName),
            contentRoot,
            packID,
            scenarioID,
            mods,
            enabled,
            packVersion,
            removedPacks,
            removedMods
        );

    /// <summary>
    /// Validates and saves a mod selection without blocking the calling Unity interface.
    /// </summary>
    /// <param name="contentRoot">The installed content root.</param>
    /// <param name="requestedMods">The selected package entries before dependency expansion.</param>
    /// <param name="mods">The exact mod releases to enable or disable.</param>
    /// <param name="enabled">Whether to enable the releases.</param>
    /// <param name="cancellationToken">Cancels validation before the selection is published.</param>
    /// <returns>The required code approval, or null when the selection was saved.</returns>
    public static Task<CodeModApproval> UpdateModSelectionAsync(
        string contentRoot,
        IReadOnlyList<InstalledModContent> requestedMods,
        IReadOnlyList<InstalledModContent> mods,
        bool enabled,
        CancellationToken cancellationToken
    )
    {
        string path = Path.Combine(UserDataPaths.GameRoot, _settingsFileName);
        return Task.Run(
            () =>
                UpdateContentSelectionAtPath(
                    path,
                    contentRoot,
                    null,
                    null,
                    mods,
                    enabled,
                    requestedMods: requestedMods,
                    cancellationToken: cancellationToken
                ),
            cancellationToken
        );
    }

    /// <summary>
    /// Applies the requested content changes while holding the settings publication lock.
    /// </summary>
    /// <param name="path">The absolute settings path resolved by the caller.</param>
    /// <param name="contentRoot">The installed content root.</param>
    /// <param name="packID">The requested default game pack, or null to retain it.</param>
    /// <param name="scenarioID">The requested default scenario, if applicable.</param>
    /// <param name="mods">The exact mod releases to enable or disable.</param>
    /// <param name="enabled">Whether to enable the releases.</param>
    /// <param name="packVersion">The requested game pack release.</param>
    /// <param name="removedPacks">The removed pack releases to clear from settings.</param>
    /// <param name="removedMods">The removed mod releases to clear from settings.</param>
    /// <param name="requestedMods">The package entries that determine the target releases for their dependencies.</param>
    /// <param name="cancellationToken">Cancels validation before publication.</param>
    /// <returns>The first outstanding decision, or null after publication.</returns>
    private static CodeModApproval UpdateContentSelectionAtPath(
        string path,
        string contentRoot,
        string packID,
        string scenarioID,
        IReadOnlyList<InstalledModContent> mods,
        bool enabled,
        string packVersion = null,
        IReadOnlyList<InstalledModContent> removedPacks = null,
        IReadOnlyList<InstalledModContent> removedMods = null,
        IReadOnlyList<InstalledModContent> requestedMods = null,
        CancellationToken cancellationToken = default
    )
    {
        CodeModApproval pending = null;
        var approvals = new CodeModApprovals(Path.GetDirectoryName(path));
        AtomicTextFile.UpdateIfReady(
            path,
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                UserSettings settings = ReadSettingsForUpdate(path);
                if (!File.Exists(path))
                    settings.Content.HasModLoadOrderPreferences = true;
                if (!settings.Content.HasModLoadOrderPreferences && mods.Count > 0)
                    PreserveModSelections(contentRoot, settings.Content, allowUnresolved: false);
                InstalledModContent[] removedSelections = (
                    removedPacks ?? Array.Empty<InstalledModContent>()
                )
                    .Where(pack => pack.Version == settings.Content.GetPackVersion(pack.ID))
                    .ToArray();
                IReadOnlyList<ContentPackDefinition> available =
                    packID == string.Empty || removedSelections.Length > 0
                        ? ContentPackLoader.DiscoverPacks(
                            contentRoot,
                            includeInstalledReleases: true
                        )
                        : Array.Empty<ContentPackDefinition>();
                if (
                    packID == null
                    && removedSelections.Any(pack => pack.ID == settings.Content.ActivePackID)
                )
                    packID = string.Empty;
                if (packID == string.Empty)
                {
                    string defaultID = ContentPackLoader.GetDefaultPackID(contentRoot);
                    ContentPackDefinition fallback =
                        available.FirstOrDefault(pack => pack.ID == defaultID)
                        ?? available.FirstOrDefault();
                    packID = fallback?.ID ?? string.Empty;
                    packVersion = fallback?.Version ?? string.Empty;
                }
                if (packID != null)
                {
                    string selectedVersion =
                        packVersion
                        ?? settings.Content.GetPackVersion(packID)
                        ?? ContentPackLoader
                            .DiscoverPacks(contentRoot)
                            .FirstOrDefault(pack => pack.ID == packID)
                            ?.Version
                        ?? string.Empty;
                    settings.Content.SetActivePack(packID, selectedVersion, scenarioID);
                }
                foreach (InstalledModContent removed in removedSelections)
                    settings.Content.SetPackVersion(
                        removed.ID,
                        available.FirstOrDefault(pack => pack.ID == removed.ID)?.Version
                    );
                var removedAddOns = removedMods ?? Array.Empty<InstalledModContent>();
                if (removedAddOns.Any(mod => mod.SupportsAllPacks))
                {
                    var universal = removedAddOns.Where(mod => mod.SupportsAllPacks).ToArray();
                    foreach (var order in settings.Content.ModLoadOrders.ToArray())
                        if (order != null)
                            RemoveModSelection(
                                contentRoot,
                                settings.Content,
                                order.PackID,
                                order.PackVersion,
                                universal
                            );
                }
                foreach (
                    var group in removedAddOns
                        .Where(mod => !mod.SupportsAllPacks)
                        .GroupBy(mod => (mod.BasePackID, mod.BasePackVersion))
                )
                    RemoveModSelection(
                        contentRoot,
                        settings.Content,
                        group.Key.BasePackID,
                        group.Key.BasePackVersion,
                        group
                    );
                // A dependency follows the release of the add-on the player selected.
                // Only a directly selected all-packs mod needs the active release.
                requestedMods ??= mods;
                string active = settings.Content.ActivePackID;
                string activeVersion = null;
                if (requestedMods.Any(mod => mod.SupportsAllPacks))
                {
                    if (string.IsNullOrWhiteSpace(active))
                        active = ContentPackLoader.GetDefaultPackID(contentRoot);
                    activeVersion =
                        settings.Content.GetPackVersion(active)
                        ?? ContentPackLoader
                            .DiscoverPacks(contentRoot, includeInstalledReleases: true)
                            .First(pack => pack.ID == active)
                            .Version;
                }
                var targets = requestedMods
                    .Select(mod =>
                        mod.SupportsAllPacks
                            ? (ID: active, Version: activeVersion)
                            : (ID: mod.BasePackID, Version: mod.BasePackVersion)
                    )
                    .Distinct()
                    .ToArray();
                if (enabled && targets.GroupBy(target => target.ID).Any(group => group.Count() > 1))
                    throw new InvalidOperationException(
                        "These mods require different versions of the same game pack. Choose a compatible set for this campaign."
                    );
                foreach (var target in targets)
                {
                    ContentPack candidate = UpdateModSelection(
                        contentRoot,
                        settings.Content,
                        target.ID,
                        mods.Where(mod => mod.SupportsPack(target.ID, target.Version)).ToArray(),
                        enabled,
                        target.Version,
                        cancellationToken
                    );
                    if (enabled && candidate != null)
                    {
                        pending = approvals.Pending(
                            candidate.CodeMods,
                            candidate.FileResolver.Mods
                        );
                        if (pending != null)
                            return null;
                    }
                }
                string document = JsonUtility.ToJson(settings, true);
                cancellationToken.ThrowIfCancellationRequested();
                return document;
            }
        );
        return pending;
    }

    /// <summary>
    /// Pins an older implicit selection before an installation adds other releases to the inventory.
    /// </summary>
    /// <param name="contentRoot">The installation whose existing selection must be preserved.</param>
    public static void PreserveContentSelection(string contentRoot)
    {
        string path = Path.Combine(UserDataPaths.GameRoot, _settingsFileName);
        AtomicTextFile.UpdateAllText(
            path,
            () =>
            {
                UserSettings settings = ReadSettingsForUpdate(path);
                if (!File.Exists(path))
                    settings.Content.HasModLoadOrderPreferences = true;
                PreserveModSelections(contentRoot, settings.Content, allowUnresolved: true);
                return JsonUtility.ToJson(settings, true);
            }
        );
    }

    /// <summary>
    /// Resolves every affected selection before making legacy preferences explicit, retaining unavailable selections during repair.
    /// </summary>
    /// <param name="contentRoot">The installation containing the native releases.</param>
    /// <param name="selected">The preferences held under the settings publication lock.</param>
    /// <param name="allowUnresolved">Whether installation may proceed while an existing selection needs repair.</param>
    private static void PreserveModSelections(
        string contentRoot,
        UserContentSettings selected,
        bool allowUnresolved
    )
    {
        bool legacy = !selected.HasModLoadOrderPreferences;
        string active = string.IsNullOrWhiteSpace(selected.ActivePackID)
            ? ContentPackLoader.GetDefaultPackID(contentRoot)
            : selected.ActivePackID;
        var resolved =
            new List<(string ID, string Version, IReadOnlyList<ContentModDefinition> Mods)>();
        var selectedReleases = selected
            .ModLoadOrders.Where(order => order != null)
            .Select(order => new ContentPackDependency
            {
                ID = order.PackID,
                Version = order.PackVersion,
            })
            .Append(
                new ContentPackDependency { ID = active, Version = selected.GetPackVersion(active) }
            );
        var definitions = ContentPackLoader
            .DiscoverPackReleases(contentRoot, selectedReleases)
            .GroupBy(pack => pack.ID, StringComparer.Ordinal)
            .Select(group =>
                group
                    .OrderByDescending(pack => pack.Version, ContentPackageManifest.VersionComparer)
                    .First()
            );
        foreach (ContentPackDefinition definition in definitions)
        {
            string rememberedVersion = selected.GetPackVersion(definition.ID);
            string version = string.IsNullOrEmpty(rememberedVersion)
                ? definition.Version
                : rememberedVersion;
            string preferenceVersion = rememberedVersion ?? version;
            IReadOnlyList<string> order = legacy
                ? null
                : selected.GetModLoadOrder(definition.ID, preferenceVersion);
            IReadOnlyList<string> versions = legacy
                ? null
                : selected.GetModVersions(definition.ID, preferenceVersion);
            if (
                !legacy
                && !string.IsNullOrEmpty(rememberedVersion)
                && order != null
                && versions?.Count == order.Count
                && versions.All(value => !string.IsNullOrEmpty(value))
            )
                continue;
            if (
                !legacy
                && definition.ID != active
                && !selected.ModLoadOrders.Any(order => order?.PackID == definition.ID)
            )
                continue;
            if (!legacy && rememberedVersion == null)
                selected.SetPackVersion(definition.ID, version);
            try
            {
                ContentFileResolver resolver = ContentPackLoader.DiscoverModResolver(
                    contentRoot,
                    definition.ID,
                    order == null ? selected.DisabledModIDs : Array.Empty<string>(),
                    preferredModOrder: order,
                    appliedModIDs: order,
                    packVersion: version,
                    preferredModVersions: versions,
                    modProjectFolders: selected.GetModProjectFolders(
                        definition.ID,
                        preferenceVersion
                    )
                );
                string missing = order?.FirstOrDefault(id =>
                    !resolver.Mods.Any(mod => mod.ID == id)
                );
                if (missing != null)
                    throw new ContentModNotFoundException(
                        missing,
                        versions?.ElementAtOrDefault(order.ToList().IndexOf(missing))
                    );
                resolved.Add((definition.ID, version, resolver.Mods));
            }
            catch (Exception exception)
                when (allowUnresolved
                    && exception is ContentPackNotFoundException or ContentModNotFoundException
                )
            {
                if (legacy)
                    return;
            }
        }
        foreach (var selection in resolved)
        {
            if (selection.ID == active)
            {
                selected.SetActivePack(active, selection.Version, selected.ActiveScenarioID);
            }
            selected.SetModLoadOrder(
                selection.ID,
                selection.Mods.Select(mod => mod.ID),
                selection.Mods.Select(mod => mod.Version),
                selection.Version,
                modProjectFolders: ContentModDefinition.GetProjectFolders(selection.Mods)
            );
        }
    }

    /// <summary>
    /// Gets the enabled mod releases in the order used by the selected game pack.
    /// </summary>
    /// <param name="contentRoot">The installation containing the game pack and mods.</param>
    /// <param name="packID">The game pack whose order will be shown.</param>
    /// <param name="packVersion">The release shown by the order editor.</param>
    /// <returns>The saved stack or the resolved legacy selection.</returns>
    public static IReadOnlyList<ContentModDefinition> ReadModLoadOrder(
        string contentRoot,
        string packID,
        string packVersion
    ) => ResolveSavedModOrder(contentRoot, packID, ReadContentSelection(), packVersion);

    /// <summary>
    /// Captures the saved choices before package work moves off the main thread. The store
    /// supplies only the copies losing their last owner while it holds the installation lease.
    /// </summary>
    /// <param name="contentRoot">The installed content directory.</param>
    /// <returns>A check for dependencies in applied orders that include working copies.</returns>
    public static Action<IReadOnlyList<InstalledModContent>> CreateModRemovalCheck(
        string contentRoot
    )
    {
        if (!TryReadContentSelection(out var selection, out var error))
            throw new InvalidOperationException("Cannot verify the selected mods.", error);
        return removed =>
            ValidateModRemoval(
                contentRoot,
                selection.ModLoadOrders.Where(order =>
                    order?.ModProjectFolders?.Any(folder => !string.IsNullOrEmpty(folder)) == true
                ),
                removed
            );
    }

    /// <summary>
    /// Publishes a change of supported packs while keeping enabled copies in compatible load orders.
    /// </summary>
    /// <param name="contentRoot">The installation containing the project.</param>
    /// <param name="source">The editable copy before the change.</param>
    /// <param name="revised">The validated mod with its new compatibility.</param>
    /// <param name="publish">Writes the validated manifest under the caller's project lock.</param>
    public static void UpdateModCompatibility(
        string contentRoot,
        InstalledModContent source,
        ContentModDefinition revised,
        Action publish
    )
    {
        string path = Path.Combine(UserDataPaths.GameRoot, _settingsFileName);
        AtomicTextFile.UpdateIfReady(
            path,
            () =>
            {
                UserSettings settings = ReadSettingsForUpdate(path);
                var affected = settings
                    .Content.ModLoadOrders.Where(order =>
                        order?.ModIDs != null
                        && source.SupportsPack(order.PackID, order.PackVersion)
                        && !revised.SupportsPack(order.PackID, order.PackVersion)
                        && MatchesSelection(
                            source,
                            order.ModIDs,
                            order.ModVersions,
                            order.ModProjectFolders
                        )
                    )
                    .ToArray();
                string updated = null;
                if (affected.Length > 0)
                {
                    ValidateModRemoval(contentRoot, affected, new[] { source });
                    foreach (var order in affected)
                    {
                        // Leave the user's priority and global disabled list alone. Other packs
                        // can still select a different copy with the same ID.
                        int index = Array.IndexOf(order.ModIDs, source.ID);
                        order.ModIDs = order.ModIDs.Where((_, i) => i != index).ToArray();
                        order.ModVersions = order
                            .ModVersions?.Where((_, i) => i != index)
                            .ToArray();
                        order.ModProjectFolders = order
                            .ModProjectFolders?.Where((_, i) => i != index)
                            .ToArray();
                        ReconcileActiveScenario(
                            contentRoot,
                            settings.Content,
                            order.PackID,
                            order.PackVersion
                        );
                    }
                    updated = JsonUtility.ToJson(settings, true);
                }
                publish();
                return updated;
            }
        );
    }

    /// <summary>
    /// Keeps the chosen campaign if the updated mod selection still supplies it.
    /// </summary>
    /// <param name="contentRoot">The installation containing the game packs and mods.</param>
    /// <param name="selection">The saved selection being updated.</param>
    /// <param name="packID">The game pack whose mod selection changed.</param>
    /// <param name="packVersion">The affected release.</param>
    /// <param name="remaining">The validated pack when changing enabled mods.</param>
    private static void ReconcileActiveScenario(
        string contentRoot,
        UserContentSettings selection,
        string packID,
        string packVersion,
        ContentPack remaining = null
    )
    {
        if (
            packID != selection.ActivePackID
            || packVersion != selection.GetPackVersion(packID)
            || string.IsNullOrWhiteSpace(selection.ActiveScenarioID)
        )
            return;

        var ids = selection.GetModLoadOrder(packID, packVersion);
        remaining ??= ContentPackLoader.OpenDefaultScenario(
            contentRoot,
            packID,
            selection.DisabledModIDs,
            ids,
            appliedModVersions: selection.GetModVersions(packID, packVersion),
            packVersion: packVersion,
            modProjectFolders: selection.GetModProjectFolders(packID, packVersion)
        );
        if (ids?.Except(remaining.FileResolver.Mods.Select(mod => mod.ID)).Any() == true)
            return;
        if (!remaining.Scenarios.Any(scenario => scenario.ID == selection.ActiveScenarioID))
            selection.ActiveScenarioID = remaining.Scenario.ID;
    }

    /// <summary>
    /// Prevents removing a selected copy while another enabled mod still requires it.
    /// </summary>
    /// <param name="contentRoot">The installation to inspect for dependent mods.</param>
    /// <param name="orders">The load orders affected by the operation.</param>
    /// <param name="removed">The copies being removed from those orders.</param>
    private static void ValidateModRemoval(
        string contentRoot,
        IEnumerable<ContentModOrderPreference> orders,
        IReadOnlyList<InstalledModContent> removed
    )
    {
        ILookup<string, ContentModDefinition> inventory = null;
        foreach (var order in orders)
        {
            var affected = removed
                .Where(item =>
                    item.SupportsPack(order.PackID, order.PackVersion)
                    && MatchesSelection(
                        item,
                        order.ModIDs,
                        order.ModVersions,
                        order.ModProjectFolders
                    )
                )
                .ToArray();
            if (affected.Length == 0)
                continue;
            inventory ??= ContentFileResolver
                .GetModInventory(contentRoot)
                .ToLookup(mod => mod.ID, StringComparer.Ordinal);
            for (int index = 0; index < order.ModIDs.Length; index++)
            {
                string id = order.ModIDs[index];
                if (affected.Any(item => item.ID == id))
                    continue;
                string folder = order.ModProjectFolders?.ElementAtOrDefault(index);
                string version = order.ModVersions?.ElementAtOrDefault(index);
                var mod = inventory[id]
                    .FirstOrDefault(candidate =>
                        candidate.SupportsPack(order.PackID, order.PackVersion)
                        && (
                            string.IsNullOrEmpty(folder)
                                ? candidate.ProjectFolder == null
                                    && (
                                        string.IsNullOrEmpty(version)
                                        || candidate.Version == version
                                    )
                                : candidate.ProjectFolder == folder
                        )
                    );
                if (mod == null)
                    continue;
                var required = affected.FirstOrDefault(item =>
                    mod.Requires.Any(requirement => requirement.ID == item.ID)
                );
                if (required != null)
                    throw new ModPackageStore.DependencyConflict(
                        mod.ID,
                        mod.DisplayName,
                        $"{mod.DisplayName} requires {required.DisplayName}. Disable {mod.DisplayName} first.",
                        mod.Version
                    );
            }
        }
    }

    /// <summary>
    /// Applies a new order to the same enabled mod releases and validates their combined campaign.
    /// </summary>
    /// <param name="contentRoot">The installation containing the game pack and mods.</param>
    /// <param name="packID">The game pack whose order will be changed.</param>
    /// <param name="packVersion">The selected release when editing began.</param>
    /// <param name="original">The applied releases when editing began.</param>
    /// <param name="requested">The same mod IDs in the player's proposed order.</param>
    public static void UpdateModLoadOrder(
        string contentRoot,
        string packID,
        string packVersion,
        IReadOnlyList<ContentModDefinition> original,
        IReadOnlyList<string> requested
    )
    {
        string path = Path.Combine(UserDataPaths.GameRoot, _settingsFileName);
        AtomicTextFile.UpdateAllText(
            path,
            () =>
            {
                UserSettings settings = ReadSettingsForUpdate(path);
                string currentPackVersion =
                    settings.Content.GetPackVersion(packID)
                    ?? ContentPackLoader
                        .DiscoverPacks(contentRoot)
                        .FirstOrDefault(pack => pack.ID == packID)
                        ?.Version;
                if (currentPackVersion != packVersion)
                    throw new InvalidOperationException(
                        "The selected game pack version changed. Reopen load order to see the current selection."
                    );
                IReadOnlyList<ContentModDefinition> current = ResolveSavedModOrder(
                    contentRoot,
                    packID,
                    settings.Content,
                    packVersion
                );
                if (!ContentModDefinition.SameSelection(current, original))
                    throw new InvalidOperationException(
                        "The enabled mods changed. Reopen Load order to see the current list."
                    );
                if (
                    requested.Count != current.Count
                    || !requested
                        .ToHashSet(StringComparer.Ordinal)
                        .SetEquals(current.Select(mod => mod.ID))
                )
                    throw new ArgumentException(
                        "The new order must contain the same enabled mods.",
                        nameof(requested)
                    );

                var issues = new List<ContentModIssue>();
                IReadOnlyList<ContentModDefinition> ordered = ContentModLoadOrder.Resolve(
                    current,
                    issues,
                    requested
                );
                if (!ordered.Select(mod => mod.ID).SequenceEqual(requested))
                    throw new InvalidOperationException(
                        issues.FirstOrDefault()?.Message
                            ?? "The requested order conflicts with a mod's load rules."
                    );

                string[] versions = ordered.Select(mod => mod.Version).ToArray();
                ContentPack candidate = ContentPackLoader.OpenDefaultScenario(
                    contentRoot,
                    packID,
                    settings.Content.DisabledModIDs,
                    requested,
                    appliedModVersions: versions,
                    modProjectFolders: ContentModDefinition.GetProjectFolders(ordered),
                    packVersion: packVersion
                );
                CampaignContentValidator.ValidateCampaigns(candidate);
                string[] preferredOrder = ContentModLoadOrder.MergePriority(
                    requested,
                    settings.Content.GetPreferredModOrder(packID, packVersion)
                );
                ApplyValidatedModOrder(settings.Content, candidate, preferredOrder);
                return JsonUtility.ToJson(settings, true);
            }
        );
    }

    /// <summary>
    /// Resolves the applied membership and release versions using the active game's discovery rules.
    /// </summary>
    /// <param name="contentRoot">The installation containing the game pack and mods.</param>
    /// <param name="packID">The game pack whose stack is requested.</param>
    /// <param name="preferences">The player settings currently being read or modified.</param>
    /// <param name="packVersion">The exact release whose order is requested.</param>
    /// <returns>The resolved mods in application order.</returns>
    private static IReadOnlyList<ContentModDefinition> ResolveSavedModOrder(
        string contentRoot,
        string packID,
        UserContentSettings preferences,
        string packVersion
    )
    {
        IReadOnlyList<string> order = preferences.GetModLoadOrder(packID, packVersion);
        IReadOnlyList<string> versions = preferences.GetModVersions(packID, packVersion);
        ContentFileResolver resolver = ContentPackLoader.DiscoverModResolver(
            contentRoot,
            packID,
            order == null ? preferences.DisabledModIDs : Array.Empty<string>(),
            preferredModOrder: order,
            appliedModIDs: order,
            packVersion: packVersion,
            preferredModVersions: versions,
            modProjectFolders: preferences.GetModProjectFolders(packID, packVersion)
        );
        string missing = order?.FirstOrDefault(id => !resolver.Mods.Any(mod => mod.ID == id));
        if (missing != null)
            throw new ContentModNotFoundException(
                missing,
                versions?.ElementAtOrDefault(order.ToList().IndexOf(missing))
            );
        return resolver.Mods;
    }

    /// <summary>
    /// Matches the selected release or development folder using the aligned saved order.
    /// </summary>
    /// <param name="mod">The copy being removed.</param>
    /// <param name="ids">The applied add-on IDs.</param>
    /// <param name="versions">The pinned versions, if any.</param>
    /// <param name="folders">The selected project folders, if any.</param>
    /// <returns>Whether the applied stack uses this copy.</returns>
    private static bool MatchesSelection(
        InstalledModContent mod,
        IList<string> ids,
        IReadOnlyList<string> versions,
        IReadOnlyList<string> folders
    )
    {
        if (ids == null)
            return mod.ProjectRoot == null;
        int index = ids.IndexOf(mod.ID);
        return index >= 0
            && mod.MatchesSelection(
                versions?.ElementAtOrDefault(index),
                folders?.ElementAtOrDefault(index)
            );
    }

    /// <summary>
    /// Clears removed releases from their own saved stacks even when content is unavailable.
    /// </summary>
    /// <param name="contentRoot">The installation containing the remaining content.</param>
    /// <param name="selection">The preferences held under the settings publication lock.</param>
    /// <param name="packID">The affected game pack.</param>
    /// <param name="packVersion">The affected game-pack release.</param>
    /// <param name="removed">The native add-on releases removed from the installation.</param>
    private static void RemoveModSelection(
        string contentRoot,
        UserContentSettings selection,
        string packID,
        string packVersion,
        IEnumerable<InstalledModContent> removed
    )
    {
        var previous = selection.GetModLoadOrder(packID, packVersion)?.ToList();
        IReadOnlyList<string> versions = selection.GetModVersions(packID, packVersion);
        var projectFolders = selection.GetModProjectFolders(packID, packVersion);
        var removedIDs = removed
            .Where(mod => MatchesSelection(mod, previous, versions, projectFolders))
            .Select(mod => mod.ID)
            .ToHashSet(StringComparer.Ordinal);
        selection.SetDisabledModsForPack(
            removedIDs,
            removed
                .Where(mod => !mod.SupportsAllPacks && removedIDs.Contains(mod.ID))
                .Select(mod => mod.ID)
        );
        if (previous == null || removedIDs.Count == 0)
            return;
        var remaining = previous
            .Select((id, index) => (ID: id, Version: versions?.ElementAtOrDefault(index)))
            .Where(mod => !removedIDs.Contains(mod.ID))
            .ToArray();
        selection.SetModLoadOrder(
            packID,
            remaining.Select(mod => mod.ID),
            versions == null ? null : remaining.Select(mod => mod.Version),
            packVersion,
            modProjectFolders: selection.GetModProjectFolders(
                packID,
                packVersion,
                remaining.Select(mod => mod.ID).ToArray()
            )
        );
        try
        {
            ReconcileActiveScenario(contentRoot, selection, packID, packVersion);
        }
        catch (Exception error) when (ContentPackLoader.IsContentDiscoveryException(error))
        {
            // Removal has already finished. Keep the campaign choice until the pack can be repaired.
        }
    }

    /// <summary>
    /// Applies a package selection to the matching game pack using the same native load rules as the game.
    /// </summary>
    /// <param name="contentRoot">The installation containing the game pack and add-ons.</param>
    /// <param name="selection">The preferences read under the publication lock.</param>
    /// <param name="packID">The game pack targeted by the selected add-ons.</param>
    /// <param name="mods">The selected add-ons for this game pack.</param>
    /// <param name="enabled">Whether the selected add-ons should load.</param>
    /// <param name="packVersion">The pack release required by these add-ons.</param>
    /// <param name="cancellationToken">Cancels validation before saving the selection.</param>
    /// <returns>The resolved release set, or null if disabling made no change.</returns>
    private static ContentPack UpdateModSelection(
        string contentRoot,
        UserContentSettings selection,
        string packID,
        IEnumerable<InstalledModContent> mods,
        bool enabled,
        string packVersion,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (
            enabled
            && mods.GroupBy(mod => mod.ID)
                .Any(group =>
                    group.Select(mod => (mod.Version, mod.ProjectFolder)).Distinct().Count() > 1
                )
        )
            throw new InvalidOperationException(
                "These mods require different versions of the same dependency. Choose a compatible set for this campaign."
            );
        packVersion ??= selection.GetPackVersion(packID);
        IReadOnlyList<string> previous = selection.GetModLoadOrder(packID, packVersion);
        IReadOnlyList<string> priorVersions = selection.GetModVersions(packID, packVersion);
        if (previous == null)
        {
            ContentFileResolver legacy = ContentPackLoader.DiscoverModResolver(
                contentRoot,
                packID,
                selection.DisabledModIDs,
                packVersion: packVersion
            );
            previous = legacy.Mods.Select(mod => mod.ID).ToArray();
            priorVersions = legacy.Mods.Select(mod => mod.Version).ToArray();
        }
        var priorFolders = selection.GetModProjectFolders(packID, packVersion);
        if (!enabled && previous != null && priorVersions?.Count == previous.Count)
            mods = mods.Where(mod =>
            {
                int index = previous.ToList().IndexOf(mod.ID);
                return index < 0
                    || mod.MatchesSelection(
                        priorVersions[index],
                        priorFolders.ElementAtOrDefault(index)
                    );
            });
        string[] ids = mods.Select(mod => mod.ID).Distinct(StringComparer.Ordinal).ToArray();
        if (enabled && selection.ActivePackID == packID)
        {
            string nextVersion = packVersion ?? string.Empty;
            if ((selection.GetPackVersion(packID) ?? string.Empty) != nextVersion)
                selection.ActiveScenarioID = string.Empty;
            selection.SetActivePack(packID, nextVersion, selection.ActiveScenarioID);
        }
        string[] scopedIDs = mods.Where(mod => !mod.SupportsAllPacks)
            .Select(mod => mod.ID)
            .ToArray();
        selection.SetDisabledModsForPack(ids, enabled ? Array.Empty<string>() : scopedIDs);
        string[] requested = enabled
            ? previous.Union(ids, StringComparer.Ordinal).ToArray()
            : previous.Except(ids, StringComparer.Ordinal).ToArray();
        if (!enabled && requested.Length == previous.Count)
            return null;

        string[] preferredOrder = (selection.GetPreferredModOrder(packID, packVersion) ?? previous)
            .Union(requested, StringComparer.Ordinal)
            .ToArray();
        requested = preferredOrder.Intersect(requested, StringComparer.Ordinal).ToArray();
        ContentFileResolver installed = ContentPackLoader.DiscoverModResolver(
            contentRoot,
            packID,
            selection.DisabledModIDs,
            packVersion: packVersion
        );
        Dictionary<string, string> versions = new(StringComparer.Ordinal);
        var folders = previous
            .Zip(priorFolders, (id, folder) => (id, folder))
            .ToDictionary(pair => pair.id, pair => pair.folder, StringComparer.Ordinal);
        if (priorVersions?.Count == previous.Count)
            for (int index = 0; index < previous.Count; index++)
                versions[previous[index]] = priorVersions[index];
        if (enabled)
            foreach (InstalledModContent mod in mods)
            {
                versions[mod.ID] = mod.Version;
                folders[mod.ID] = mod.ProjectFolder;
            }
        string[] requestedVersions = requested
            .Select(id =>
                versions.TryGetValue(id, out string version) && !string.IsNullOrEmpty(version)
                    ? version
                    : installed.AvailableMods.FirstOrDefault(mod => mod.ID == id)?.Version
            )
            .ToArray();
        var requestedIDs = requested.ToHashSet(StringComparer.Ordinal);
        string[] excluded = selection
            .DisabledModIDs.Concat(
                installed
                    .AvailableMods.Select(mod => mod.ID)
                    .Concat(
                        installed
                            .ModIssues.Where(issue => issue.IsDuplicate)
                            .Select(issue => issue.ID)
                    )
                    .Where(id => !requestedIDs.Contains(id))
            )
            .ToArray();
        ContentPack candidate = ContentPackLoader.OpenDefaultScenario(
            contentRoot,
            packID,
            excluded,
            requested,
            requireValidSelection: true,
            appliedModVersions: requestedVersions,
            modProjectFolders: requested
                .Select(id => folders.GetValueOrDefault(id) ?? string.Empty)
                .ToArray(),
            packVersion: packVersion
        );
        string unavailable = requested.FirstOrDefault(id =>
            !candidate.FileResolver.Mods.Any(mod => mod.ID == id)
        );
        if (unavailable != null)
            throw new InvalidOperationException(
                $"Mod '{unavailable}' is unavailable for the selected game pack."
            );
        CampaignContentValidator.ValidateCampaigns(candidate, cancellationToken);
        ApplyValidatedModOrder(selection, candidate, preferredOrder);
        return candidate;
    }

    /// <summary>
    /// Records the validated mod selection and a campaign available with that selection.
    /// </summary>
    /// <param name="selection">The settings being saved.</param>
    /// <param name="candidate">The game pack resolved with the new mod order.</param>
    /// <param name="preferredOrder">The user's priorities, including disabled mods.</param>
    private static void ApplyValidatedModOrder(
        UserContentSettings selection,
        ContentPack candidate,
        IReadOnlyList<string> preferredOrder
    )
    {
        var mods = candidate.FileResolver.Mods;
        selection.SetModLoadOrder(
            candidate.Definition.ID,
            mods.Select(mod => mod.ID),
            mods.Select(mod => mod.Version),
            candidate.Definition.Version,
            preferredOrder,
            ContentModDefinition.GetProjectFolders(mods)
        );
        ReconcileActiveScenario(
            candidate.ContentRootPath,
            selection,
            candidate.Definition.ID,
            candidate.Definition.Version,
            candidate
        );
    }

    /// <summary>
    /// Returns the path used for user settings persistence.
    /// </summary>
    /// <returns>The absolute user settings file path.</returns>
    public string GetSettingsFilePath()
    {
        return _settingsFilePathOverride ?? Path.Combine(UserDataPaths.GameRoot, _settingsFileName);
    }

    /// <summary>
    /// Loads user settings from disk and applies them to runtime systems.
    /// </summary>
    /// <returns>The loaded user settings.</returns>
    public UserSettings Load() => Load(null, null);

    /// <summary>
    /// Applies the snapshot used to open the pack, or reads the file for a runtime reload.
    /// </summary>
    /// <param name="startupSettings">The settings used during initial pack discovery, if available.</param>
    /// <param name="startupContent">The selection used to open the pack, including a safe fallback.</param>
    /// <returns>The applied settings.</returns>
    internal UserSettings Load(UserSettings startupSettings, UserContentSettings startupContent)
    {
        bool unavailable = false;
        Settings = startupSettings ?? LoadFromDisk(out unavailable);
        // A retry can restore preferences but cannot change the pack that was opened.
        if (startupContent != null)
            Settings.Content = startupContent;
        RememberContentSelection(Settings.Content);
        Apply();
        _fallbackPreferences = null;
        if (unavailable)
        {
            // Display and input initialization can populate defaults. They are not user edits.
            CaptureRuntimeSettings(Settings);
            _fallbackPreferences = JObject.Parse(JsonUtility.ToJson(Settings));
        }
        return Settings;
    }

    /// <summary>
    /// Applies the active user settings to runtime systems.
    /// </summary>
    public void Apply()
    {
        Settings ??= CreateDefaults();
        Settings.Normalize();

        MultiplayerCoordinator.ApplyBackgroundPreference(Settings.Gameplay.RunInBackground);
        _audioManager?.ApplySettings(Settings.Audio);
        _inputManager?.LoadBindingOverrides(Settings.Input.BindingOverridesJson);
        _displayManager.Apply(Settings.Video);
        _graphicsManager?.Apply(Settings.Video);
        _analyticsConsentRuntime?.ApplyConsent(Settings.Analytics);
    }

    /// <summary>
    /// Captures current runtime settings and writes them to disk.
    /// </summary>
    public void Save()
    {
        Settings ??= CreateDefaults();
        CaptureRuntimeSettings(Settings);
        SaveToDisk(Settings);
    }

    /// <summary>
    /// Captures the disk selection before a reload replaces this settings manager.
    /// </summary>
    /// <returns>The last saved preferences, independent of startup and menu edits.</returns>
    internal UserContentSettings CaptureSavedContent() => CopyContentSelection(_savedContent);

    /// <summary>
    /// Compares all persisted preferences, including inactive packs and disabled mod priorities.
    /// </summary>
    /// <param name="before">The selection held before loading or saving settings.</param>
    /// <returns>True when the saved preferences still match the snapshot.</returns>
    internal bool MatchesSavedContent(UserContentSettings before) =>
        JsonUtility.ToJson(_savedContent) == JsonUtility.ToJson(before);

    /// <summary>
    /// Saves the reviewed selection or refreshes it if another window changed it first.
    /// </summary>
    /// <param name="previousMods">The saved selection before the reload.</param>
    /// <param name="restarting">Whether the next launch must use the reviewed code.</param>
    /// <returns>False when the selection needs another review.</returns>
    internal bool TrySaveModSelection(UserContentSettings previousMods, bool restarting) =>
        SaveToDisk(Settings, previousMods: previousMods, restarting: restarting);

    /// <summary>
    /// Publishes the Options draft before changing the settings used by gameplay and shutdown.
    /// </summary>
    /// <param name="draft">The pending options, including live audio and shortcut previews.</param>
    internal void SaveOptions(UserSettings draft)
    {
        // The content selection and agreement can change while Options is open.
        draft.Content = CopyContentSelection(Settings.Content);
        draft.AcceptedAgreementVersion = Settings.AcceptedAgreementVersion;
        CaptureRuntimeSettings(draft);
        SaveToDisk(draft);

        Settings.Gameplay = draft.Gameplay;
        Settings.UserInterface = draft.UserInterface;
        Settings.Audio = draft.Audio;
        Settings.Video = draft.Video;
        Settings.Analytics = draft.Analytics;
        Settings.Content = draft.Content;
        Settings.AcceptedAgreementVersion = draft.AcceptedAgreementVersion;
        // A running battle keeps its reference to the camera settings.
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(draft.Input), Settings.Input);
    }

    /// <summary>
    /// Writes the active settings without sampling temporary runtime previews.
    /// </summary>
    internal void SaveActiveSettings()
    {
        // A profile locked through initialization may be readable again at shutdown.
        if (_fallbackPreferences != null)
            return;
        Settings ??= CreateDefaults();
        SaveToDisk(Settings);
    }

    /// <summary>
    /// Saves an explicit acceptance without retaining it in memory if persistence fails.
    /// </summary>
    /// <param name="agreement">The agreement the player explicitly accepted.</param>
    public void AcceptAgreement(PlayerAgreement agreement)
    {
        if (agreement == null)
            throw new ArgumentNullException(nameof(agreement));
        Settings ??= CreateDefaults();
        string previousVersion = Settings.AcceptedAgreementVersion;
        try
        {
            Settings.AcceptedAgreementVersion = agreement.Version;
            CaptureRuntimeSettings(Settings);
            SaveToDisk(Settings, agreement.Version);
        }
        catch
        {
            Settings.AcceptedAgreementVersion = previousVersion;
            throw;
        }
    }

    /// <summary>
    /// Loads user settings from the settings file.
    /// </summary>
    /// <param name="unavailable">True when the saved profile could not be accessed.</param>
    /// <returns>The loaded settings, or default settings when no usable file exists.</returns>
    private UserSettings LoadFromDisk(out bool unavailable)
    {
        unavailable = false;
        string path = GetSettingsFilePath();
        if (!File.Exists(path))
            return CreateDefaults();

        try
        {
            UserSettings settings = DeserializeSettings(AtomicTextFile.ReadAllText(path));
            if (settings == null)
                return CreateSafeDefaults();

            settings.Normalize();
            return settings;
        }
        catch (Exception ex)
        {
            unavailable = ex is IOException or UnauthorizedAccessException;
            GameLogger.Warning($"Failed to load user settings: {ex.Message}");
            return CreateSafeDefaults();
        }
    }

    /// <summary>
    /// Deserializes current settings and migrates the former interface-owned launch speed.
    /// </summary>
    /// <param name="json">The persisted settings document.</param>
    /// <returns>The deserialized settings, or null when the document has no settings object.</returns>
    private static UserSettings DeserializeSettings(string json)
    {
        UserSettings settings = JsonUtility.FromJson<UserSettings>(json);
        if (settings == null)
            return null;

        settings.Gameplay ??= new UserGameplaySettings();
        LegacyUserSettings legacy = JsonUtility.FromJson<LegacyUserSettings>(json);
        GameLaunchSpeed legacySpeed =
            legacy?.UserInterface?.GameLaunchSpeed ?? GameLaunchSpeed.Unchanged;
        if (
            settings.Gameplay.GameLaunchSpeed == GameLaunchSpeed.Unchanged
            && legacySpeed != GameLaunchSpeed.Unchanged
            && Enum.IsDefined(typeof(GameLaunchSpeed), legacySpeed)
        )
        {
            settings.Gameplay.GameLaunchSpeed = legacySpeed;
        }

        return settings;
    }

    /// <summary>
    /// Saves runtime settings without reverting another application's content selection.
    /// </summary>
    /// <param name="settings">The runtime settings.</param>
    /// <param name="acceptedAgreementVersion">An explicitly accepted agreement, if any.</param>
    /// <param name="previousMods">The mod selection when the player started editing.</param>
    /// <param name="restarting">Whether the next launch must use the reviewed code.</param>
    /// <returns>Whether the settings were published.</returns>
    private bool SaveToDisk(
        UserSettings settings,
        string acceptedAgreementVersion = null,
        UserContentSettings previousMods = null,
        bool restarting = false
    )
    {
        settings ??= CreateDefaults();
        settings.Normalize();
        string path = GetSettingsFilePath();
        UserSettings persisted = null;
        bool saved = false;
        AtomicTextFile.UpdateIfReady(
            path,
            () =>
            {
                UserSettings latest = ReadSettingsForUpdate(path, settings);
                if (
                    previousMods != null
                    && (
                        HasModConflict(previousMods, settings.Content, latest.Content, restarting)
                        || !TryMergeModPriority(previousMods, settings.Content, latest.Content)
                    )
                )
                {
                    persisted = latest;
                    return null;
                }
                persisted = GetPreferencesForSave(settings, latest);
                persisted.AcceptedAgreementVersion =
                    acceptedAgreementVersion ?? latest.AcceptedAgreementVersion;
                persisted.Content = MergeContentSelection(
                    settings.Content,
                    latest.Content,
                    previousMods ?? _savedContent
                );
                saved = true;
                return JsonUtility.ToJson(persisted, true);
            }
        );
        settings.AcceptedAgreementVersion = persisted.AcceptedAgreementVersion;
        settings.Content = persisted.Content;
        RememberContentSelection(settings.Content);
        if (saved && _fallbackPreferences != null)
            _fallbackPreferences = JObject.Parse(JsonUtility.ToJson(settings));
        return saved;
    }

    /// <summary>
    /// After an inaccessible startup profile becomes readable, write only individual preferences
    /// edited since the fallback was applied or last saved. Content and agreement merge separately.
    /// </summary>
    /// <param name="settings">The current session preferences.</param>
    /// <param name="latest">The profile read under the file lock.</param>
    /// <returns>A copy of the preferences to publish.</returns>
    private UserSettings GetPreferencesForSave(UserSettings settings, UserSettings latest)
    {
        string json = JsonUtility.ToJson(settings);
        if (_fallbackPreferences == null || ReferenceEquals(settings, latest))
            return JsonUtility.FromJson<UserSettings>(json);

        JObject recovered = JObject.Parse(JsonUtility.ToJson(latest));
        foreach (JProperty group in JObject.Parse(json).Properties())
        {
            if (group.Name == nameof(UserSettings.Content) || group.Value is not JObject fields)
                continue;

            foreach (JProperty field in fields.Properties())
            {
                if (!JToken.DeepEquals(field.Value, _fallbackPreferences[group.Name][field.Name]))
                    recovered[group.Name][field.Name] = field.Value;
            }
        }
        return JsonUtility.FromJson<UserSettings>(
            recovered.ToString(Newtonsoft.Json.Formatting.None)
        );
    }

    /// <summary>
    /// Keeps an editor reorder if it leaves the reviewed enabled mods in order.
    /// Adding or dropping rows alone does not count as moving a shared row.
    /// </summary>
    /// <param name="before">The saved selection when editing began.</param>
    /// <param name="current">The selection whose priority will be saved.</param>
    /// <param name="latest">The selection read under the settings file lock.</param>
    /// <returns>False when the two priorities require another review.</returns>
    private static bool TryMergeModPriority(
        UserContentSettings before,
        UserContentSettings current,
        UserContentSettings latest
    )
    {
        string id = current.ActivePackID;
        string version = current.ActivePackVersion;
        IReadOnlyList<string> original =
            before.GetPreferredModOrder(id, version) ?? Array.Empty<string>();
        IReadOnlyList<string> saved =
            latest.GetPreferredModOrder(id, version) ?? Array.Empty<string>();
        if (!Reordered(original, saved))
            return true;

        IReadOnlyList<string> priority =
            current.GetPreferredModOrder(id, version) ?? Array.Empty<string>();
        if (Reordered(original, priority) && Reordered(priority, saved))
            return false;

        ContentModOrderPreference selected = GetReleaseOrder(current, id, version);
        string[] merged = ContentModLoadOrder.MergePriority(saved, priority);
        if (Reordered(selected.ModIDs, merged))
            return false;

        selected.PreferredModIDs = merged;
        return true;
    }

    /// <summary>
    /// Compares relative positions only for IDs present in both orders.
    /// </summary>
    /// <param name="first">One mod order.</param>
    /// <param name="second">The other mod order.</param>
    /// <returns>True when shared mods appear in different orders.</returns>
    private static bool Reordered(IReadOnlyList<string> first, IReadOnlyList<string> second) =>
        !first
            .Intersect(second, StringComparer.Ordinal)
            .SequenceEqual(second.Intersect(first, StringComparer.Ordinal));

    /// <summary>
    /// Checks the selected release while holding the settings file lock. Only a priority
    /// edit that leaves the enabled stack unchanged can follow a different editor selection.
    /// </summary>
    /// <param name="before">The saved selection when editing began.</param>
    /// <param name="current">The validated selection.</param>
    /// <param name="latest">The current selection on disk.</param>
    /// <param name="restarting">Whether this save commits a code change.</param>
    /// <returns>Whether the player must review the other window's changes.</returns>
    private static bool HasModConflict(
        UserContentSettings before,
        UserContentSettings current,
        UserContentSettings latest,
        bool restarting
    )
    {
        if (!SameActivePack(before, latest) && !SameActivePack(current, latest))
            return true;

        var packID = current.ActivePackID;
        var version = current.ActivePackVersion;
        var savedVersion = latest.GetPackVersion(packID);
        if (savedVersion != before.GetPackVersion(packID) && savedVersion != version)
            return true;

        var original = GetReleaseOrder(before, packID, version);
        var selected = GetReleaseOrder(current, packID, version);
        var saved = GetReleaseOrder(latest, packID, version);
        if (SameEnabledMods(original, saved) || SameEnabledMods(selected, saved))
            return false;
        if (restarting || !SameEnabledMods(original, selected))
            return true;

        // A disabled-row move can follow independent editor toggles. A reorder or
        // replacement of any retained release changes what the player reviewed.
        var retained = (original?.ModIDs ?? Array.Empty<string>()).ToHashSet(
            StringComparer.Ordinal
        );
        retained.IntersectWith(saved?.ModIDs ?? Array.Empty<string>());
        return !RetainedReleases(original, retained)
            .SequenceEqual(RetainedReleases(saved, retained));
    }

    /// <summary>
    /// Reads the common releases in their saved order, including any selected working copies.
    /// </summary>
    /// <param name="order">The preferences for one pack release.</param>
    /// <param name="retained">The IDs enabled in both selections.</param>
    /// <returns>Each retained ID with its version and project folder.</returns>
    private static IEnumerable<(string ID, string Version, string Folder)> RetainedReleases(
        ContentModOrderPreference order,
        HashSet<string> retained
    )
    {
        for (int i = 0; i < (order?.ModIDs?.Length ?? 0); i++)
        {
            string id = order.ModIDs[i];
            if (retained.Contains(id))
                yield return (
                    id,
                    order.ModVersions?.ElementAtOrDefault(i),
                    order.ModProjectFolders?.ElementAtOrDefault(i) ?? string.Empty
                );
        }
    }

    /// <summary>
    /// Compares the pack and scenario selected for the next launch.
    /// </summary>
    /// <param name="left">The first selection.</param>
    /// <param name="right">The second selection.</param>
    /// <returns>Whether both launch the same scenario and pack release.</returns>
    private static bool SameActivePack(UserContentSettings left, UserContentSettings right) =>
        left.ActivePackID == right.ActivePackID
        && left.ActivePackVersion == right.ActivePackVersion
        && left.ActiveScenarioID == right.ActiveScenarioID;

    /// <summary>
    /// Finds the saved mod order for a particular release.
    /// </summary>
    /// <param name="content">The preferences to inspect.</param>
    /// <param name="packID">The selected pack.</param>
    /// <param name="version">The selected pack version.</param>
    /// <returns>The saved or implicitly empty order, or null for legacy preferences.</returns>
    private static ContentModOrderPreference GetReleaseOrder(
        UserContentSettings content,
        string packID,
        string version
    ) =>
        content.ModLoadOrders.FirstOrDefault(order =>
            order != null && order.PackID == packID && order.PackVersion == version
        )
        ?? (
            content.GetModLoadOrder(packID, version) is { Count: 0 }
                ? new ContentModOrderPreference
                {
                    PackID = packID,
                    PackVersion = version,
                    ModIDs = Array.Empty<string>(),
                }
                : null
        );

    /// <summary>
    /// Reads authoritative settings under the publication lock, preserving invalid files before runtime recovery.
    /// </summary>
    /// <param name="path">The shared settings file.</param>
    /// <param name="fallback">The runtime snapshot for a missing or invalid file, or null to reject invalid updates.</param>
    /// <returns>The normalized settings.</returns>
    private static UserSettings ReadSettingsForUpdate(string path, UserSettings fallback = null)
    {
        if (!File.Exists(path))
            return fallback ?? CreateDefaults();
        UserSettings settings;
        try
        {
            settings =
                DeserializeSettings(AtomicTextFile.ReadAllText(path))
                ?? throw new InvalidDataException("The user settings could not be read.");
        }
        catch (Exception exception)
            when (fallback != null && exception is ArgumentException or InvalidDataException)
        {
            string backup = path + ".corrupt-" + Guid.NewGuid().ToString("N");
            File.Copy(path, backup);
            GameLogger.Warning("Invalid user settings were backed up to " + backup + ".");
            return fallback;
        }
        settings.Normalize();
        return settings;
    }

    /// <summary>
    /// Applies local selection changes over the latest saved content preferences.
    /// </summary>
    /// <param name="current">This instance's pending selection.</param>
    /// <param name="latest">The selection currently on disk.</param>
    /// <param name="previousMods">The mod selection before the pending changes.</param>
    /// <returns>The merged next-startup selection.</returns>
    private UserContentSettings MergeContentSelection(
        UserContentSettings current,
        UserContentSettings latest,
        UserContentSettings previousMods
    )
    {
        // Normalization can infer missing releases from the startup load orders.
        // Only publish those changes while the corresponding disk choices are unchanged.
        bool changedPack =
            !SameActivePack(current, _savedContent) && SameActivePack(latest, _savedContent);
        HashSet<string> disabled = new(latest.DisabledModIDs, StringComparer.Ordinal);
        disabled.ExceptWith(
            previousMods.DisabledModIDs.Except(current.DisabledModIDs, StringComparer.Ordinal)
        );
        disabled.UnionWith(
            current.DisabledModIDs.Except(previousMods.DisabledModIDs, StringComparer.Ordinal)
        );
        var currentOrders = current
            .ModLoadOrders.Where(order => order != null)
            .ToLookup(order => (order.PackID, Version: order.PackVersion ?? string.Empty));
        // Only the selected release was edited before the reload. Keep the saved
        // baseline for other releases and treat an unsaved first order as new.
        var original = GetReleaseOrder(
            previousMods,
            current.ActivePackID,
            current.ActivePackVersion
        );
        var savedOrders = _savedContent
            .ModLoadOrders.Where(order => order != null)
            .Select(order =>
                original != null
                && order.PackID == original.PackID
                && order.PackVersion == original.PackVersion
                    ? original
                    : order
            )
            .ToLookup(order => (order.PackID, Version: order.PackVersion ?? string.Empty));
        // A startup order is recorded even when the saved selection was implicitly empty.
        // Do not let that write replace a newer selection for the same release.
        var latestOrders = latest
            .ModLoadOrders.Where(order => order != null)
            .ToLookup(order => (order.PackID, Version: order.PackVersion ?? string.Empty));
        (string PackID, string Version) activeKey = (
            current.ActivePackID,
            current.ActivePackVersion
        );
        ContentModOrderPreference active = GetReleaseOrder(
            latest,
            activeKey.PackID,
            activeKey.Version
        );
        HashSet<(string PackID, string Version)> changedOrderIDs = new();
        foreach (
            (string PackID, string Version) key in currentOrders
                .Select(row => row.Key)
                .Union(savedOrders.Select(row => row.Key))
        )
        {
            if (string.IsNullOrEmpty(key.PackID))
                continue;
            ContentModOrderPreference requested = currentOrders[key].FirstOrDefault();
            ContentModOrderPreference previous = savedOrders[key].FirstOrDefault();
            ContentModOrderPreference stored = latestOrders[key].FirstOrDefault();
            string[] priority = requested?.PreferredModIDs;
            bool moved =
                priority?.SequenceEqual(previous?.PreferredModIDs ?? Array.Empty<string>())
                == false;
            if (!moved && SameEnabledMods(requested, previous))
                continue;

            // A missing row can mean no mods are enabled. Compare the effective selection
            // for conflicts, but keep the first explicit row that records disabled priority.
            bool unchanged =
                key == activeKey
                    ? SameEnabledMods(original, active)
                    : SameEnabledMods(previous, stored);
            if (unchanged && !SameEnabledMods(requested, stored))
                changedOrderIDs.Add(key);
            else if (moved && stored != null)
                stored.PreferredModIDs = unchanged
                    ? priority
                    : ContentModLoadOrder.MergePriority(
                        stored.ModIDs ?? Array.Empty<string>(),
                        priority
                    );
        }
        ContentModOrderPreference applied = changedOrderIDs.Contains(activeKey)
            ? currentOrders[activeKey].FirstOrDefault()
            : active;
        if (applied?.ModIDs != null && !SameEnabledMods(original, applied))
            disabled.ExceptWith(applied.ModIDs);
        var currentVersions = current.PackVersions.ToDictionary(
            selection => selection.PackID,
            StringComparer.Ordinal
        );
        var savedVersions = _savedContent.PackVersions.ToDictionary(
            selection => selection.PackID,
            StringComparer.Ordinal
        );
        Dictionary<string, ContentPackVersionPreference> latestVersions =
            latest.PackVersions.ToDictionary(selection => selection.PackID, StringComparer.Ordinal);
        var changedVersionIDs = currentVersions
            .Keys.Union(savedVersions.Keys, StringComparer.Ordinal)
            .Where(id =>
                currentVersions.GetValueOrDefault(id)?.PackVersion
                    != savedVersions.GetValueOrDefault(id)?.PackVersion
                && latestVersions.GetValueOrDefault(id)?.PackVersion
                    == savedVersions.GetValueOrDefault(id)?.PackVersion
            )
            .ToHashSet(StringComparer.Ordinal);
        UserContentSettings merged = new()
        {
            ActivePackID = changedPack ? current.ActivePackID : latest.ActivePackID,
            ActivePackVersion = changedPack ? current.ActivePackVersion : latest.ActivePackVersion,
            ActiveScenarioID = changedPack ? current.ActiveScenarioID : latest.ActiveScenarioID,
            DisabledModIDs = disabled.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
            HasModLoadOrderPreferences =
                current.HasModLoadOrderPreferences != _savedContent.HasModLoadOrderPreferences
                    ? current.HasModLoadOrderPreferences
                    : latest.HasModLoadOrderPreferences,
            PackVersions = latest
                .PackVersions.Where(selection => !changedVersionIDs.Contains(selection.PackID))
                .Concat(
                    current.PackVersions.Where(selection =>
                        changedVersionIDs.Contains(selection.PackID)
                    )
                )
                .ToArray(),
            ModLoadOrders = latest
                .ModLoadOrders.Where(order =>
                    order != null
                    && !changedOrderIDs.Contains((order.PackID, order.PackVersion ?? string.Empty))
                )
                .Concat(
                    current.ModLoadOrders.Where(order =>
                        order != null
                        && changedOrderIDs.Contains(
                            (order.PackID, order.PackVersion ?? string.Empty)
                        )
                    )
                )
                .ToArray(),
        };
        merged.Normalize();
        return merged;
    }

    /// <summary>
    /// Records the last observed selection independently of subsequent UI edits.
    /// </summary>
    /// <param name="content">The successfully loaded or saved selection.</param>
    private void RememberContentSelection(UserContentSettings content) =>
        _savedContent = CopyContentSelection(content);

    /// <summary>
    /// Copies the selected pack and its mod preferences so normalization cannot edit live settings.
    /// </summary>
    /// <param name="content">The current selection.</param>
    /// <returns>An independent copy of the selection.</returns>
    private static UserContentSettings CopyContentSelection(UserContentSettings content) =>
        JsonUtility.FromJson<UserContentSettings>(JsonUtility.ToJson(content));

    /// <summary>
    /// Compares the ordered IDs, versions and project folders of enabled mods.
    /// </summary>
    /// <param name="left">The order to compare.</param>
    /// <param name="right">The prior order.</param>
    /// <returns>Whether both describe the same enabled releases.</returns>
    private static bool SameEnabledMods(
        ContentModOrderPreference left,
        ContentModOrderPreference right
    ) =>
        ReferenceEquals(left, right)
        || left != null
            && right != null
            && (left.ModIDs ?? Array.Empty<string>()).SequenceEqual(
                right.ModIDs ?? Array.Empty<string>()
            )
            && (left.ModVersions ?? Array.Empty<string>()).SequenceEqual(
                right.ModVersions ?? Array.Empty<string>()
            )
            && (left.ModProjectFolders ?? Array.Empty<string>()).SequenceEqual(
                right.ModProjectFolders ?? Array.Empty<string>()
            );

    /// <summary>
    /// Captures the current volumes and binding overrides for a settings write.
    /// </summary>
    /// <param name="settings">The settings being saved.</param>
    private void CaptureRuntimeSettings(UserSettings settings)
    {
        if (_audioManager != null)
        {
            UserAudioSettings audio = _audioManager.CreateSettingsSnapshot();
            audio.ChatSoundsEnabled = settings.Audio?.ChatSoundsEnabled ?? true;
            settings.Audio = audio;
        }
        if (_inputManager != null)
            settings.Input.BindingOverridesJson = _inputManager.TrySaveBindingOverrides(
                out string bindingOverrides
            )
                ? bindingOverrides
                : Settings.Input.BindingOverridesJson;

        settings.Normalize();
    }

    /// <summary>
    /// Keeps installed mods off when no usable startup profile is available.
    /// </summary>
    /// <returns>Default preferences with an explicitly empty mod selection.</returns>
    private static UserSettings CreateSafeDefaults() =>
        new() { Content = new UserContentSettings { HasModLoadOrderPreferences = true } };

    /// <summary>
    /// Creates normalized default user settings.
    /// </summary>
    /// <returns>The normalized default user settings.</returns>
    private static UserSettings CreateDefaults()
    {
        UserSettings settings = new UserSettings();
        settings.Normalize();
        return settings;
    }

    /// <summary>
    /// Describes the portion of the former settings shape needed during migration.
    /// </summary>
    [Serializable]
    private sealed class LegacyUserSettings
    {
        public LegacyUserInterfaceSettings UserInterface;
    }

    /// <summary>
    /// Describes the former interface-owned launch-speed setting.
    /// </summary>
    [Serializable]
    private sealed class LegacyUserInterfaceSettings
    {
        public GameLaunchSpeed GameLaunchSpeed = GameLaunchSpeed.Unchanged;
    }
}
