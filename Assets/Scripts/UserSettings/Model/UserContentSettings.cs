using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Stores the player's selected content pack and scenario.
/// </summary>
[Serializable]
public sealed class UserContentSettings
{
    public string ActivePackID = "";
    public string ActivePackVersion = "";
    public string ActiveScenarioID = "";
    public string[] DisabledModIDs = Array.Empty<string>();
    public ContentPackVersionPreference[] PackVersions =
        Array.Empty<ContentPackVersionPreference>();
    public bool HasModLoadOrderPreferences;
    public ContentModOrderPreference[] ModLoadOrders = Array.Empty<ContentModOrderPreference>();

    /// <summary>
    /// Gets the last applied order for a pack, or null when the legacy order must be migrated.
    /// </summary>
    /// <param name="packID">The base pack identity.</param>
    /// <returns>The ordered mod IDs. An empty list indicates a pack without a saved order.</returns>
    public IReadOnlyList<string> GetModLoadOrder(string packID) =>
        GetModLoadOrder(packID, GetPackVersion(packID));

    /// <summary>
    /// Gets the applied mod order for a specific pack release, accepting an unmigrated preference.
    /// </summary>
    /// <param name="packID">The base pack identity.</param>
    /// <param name="packVersion">The selected pack release.</param>
    /// <returns>The recorded order, or null when no order has ever been applied.</returns>
    public IReadOnlyList<string> GetModLoadOrder(string packID, string packVersion) =>
        !HasModLoadOrderPreferences
            ? null
            : FindOrder(packID, packVersion)?.ModIDs ?? Array.Empty<string>();

    /// <summary>
    /// Gets the saved priority of compatible choices, including disabled mods.
    /// </summary>
    /// <param name="packID">The base pack identity.</param>
    /// <param name="packVersion">The selected base pack release.</param>
    /// <returns>The saved priority, with the applied order as the fallback for older settings.</returns>
    public IReadOnlyList<string> GetPreferredModOrder(string packID, string packVersion)
    {
        IReadOnlyList<string> applied = GetModLoadOrder(packID, packVersion);
        string[] preferred = FindOrder(packID, packVersion)?.PreferredModIDs;
        return preferred?.Length > 0 && applied != null
            ? preferred.Union(applied, StringComparer.Ordinal).ToArray()
            : applied;
    }

    /// <summary>
    /// Gets the applied mod versions in load order, or null for preferences from older releases.
    /// </summary>
    /// <param name="packID">The selected base pack.</param>
    /// <returns>The recorded versions for the applied stack.</returns>
    public IReadOnlyList<string> GetModVersions(string packID) =>
        GetModVersions(packID, GetPackVersion(packID));

    /// <summary>
    /// Gets the applied mod releases for one exact pack release.
    /// </summary>
    /// <param name="packID">The base pack identity.</param>
    /// <param name="packVersion">The selected pack release.</param>
    /// <returns>The recorded mod releases, or null for an unversioned preference.</returns>
    public IReadOnlyList<string> GetModVersions(string packID, string packVersion) =>
        FindOrder(packID, packVersion)?.ModVersions;

    /// <summary>
    /// Gets the selected working folders for the active release of a pack.
    /// </summary>
    /// <param name="packID">The selected base pack.</param>
    /// <returns>Folder names aligned with enabled mods, or no entries for installed releases.</returns>
    public IReadOnlyList<string> GetModProjectFolders(string packID) =>
        GetModProjectFolders(packID, GetPackVersion(packID));

    /// <summary>
    /// Keeps project selections attached to their IDs when the player reorders mods.
    /// </summary>
    /// <param name="packID">The selected base pack.</param>
    /// <param name="packVersion">The selected pack release.</param>
    /// <param name="modIDs">Optional pending order to align with.</param>
    /// <returns>Relative folder names, with empty entries for installed mods.</returns>
    public IReadOnlyList<string> GetModProjectFolders(
        string packID,
        string packVersion,
        IReadOnlyList<string> modIDs = null
    )
    {
        var order = FindOrder(packID, packVersion);
        if (order?.ModProjectFolders is not { Length: > 0 } folders)
            return Array.Empty<string>();
        if (modIDs == null)
            return folders;
        var savedIDs = order.ModIDs ?? Array.Empty<string>();
        return modIDs
            .Select(id =>
            {
                int index = Array.IndexOf(savedIDs, id);
                return folders.ElementAtOrDefault(index) ?? string.Empty;
            })
            .ToArray();
    }

    /// <summary>
    /// Maps explicitly selected development copies to their native IDs for the authoring resolver.
    /// </summary>
    /// <param name="packID">The game pack used for editing.</param>
    /// <param name="packVersion">The resolved preview release.</param>
    /// <returns>Only working folders selected for this release.</returns>
    public IReadOnlyDictionary<string, string> GetSelectedProjects(
        string packID,
        string packVersion
    )
    {
        var ids = GetModLoadOrder(packID, packVersion);
        var folders = GetModProjectFolders(packID, packVersion);
        var selected = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < folders.Count && i < (ids?.Count ?? 0); i++)
            if (!string.IsNullOrEmpty(folders[i]))
                selected.Add(ids[i], folders[i]);
        return selected;
    }

    /// <summary>
    /// Aligns remembered releases with a pending order while leaving newly enabled mods unpinned.
    /// </summary>
    /// <param name="packID">The selected base pack.</param>
    /// <param name="packVersion">The selected base release.</param>
    /// <param name="modIDs">The pending priority order.</param>
    /// <returns>The remembered versions in pending order, or null for an unversioned selection.</returns>
    public IReadOnlyList<string> GetModVersions(
        string packID,
        string packVersion,
        IReadOnlyList<string> modIDs
    )
    {
        IReadOnlyList<string> previous = GetModLoadOrder(packID, packVersion);
        IReadOnlyList<string> versions = GetModVersions(packID, packVersion);
        if (previous == null || versions?.Count != previous.Count || modIDs == null)
            return null;
        return modIDs
            .Select(id =>
            {
                int index = previous.ToList().IndexOf(id);
                return index < 0 ? null : versions[index];
            })
            .ToArray();
    }

    /// <summary>
    /// Gets the selected pack release, accepting an unmigrated order from older preferences.
    /// </summary>
    /// <param name="packID">The pack whose remembered release is needed.</param>
    /// <returns>The remembered release, or null when older settings did not record one.</returns>
    public string GetPackVersion(string packID) =>
        packID == ActivePackID && !string.IsNullOrEmpty(ActivePackVersion)
            ? ActivePackVersion
            : PackVersions?.FirstOrDefault(selection => selection?.PackID == packID)?.PackVersion
                ?? ModLoadOrders
                    ?.LastOrDefault(order =>
                        order?.PackID == packID && !string.IsNullOrEmpty(order.PackVersion)
                    )
                    ?.PackVersion;

    /// <summary>
    /// Remembers a pack's selected release independently of edits to its mod orders.
    /// </summary>
    /// <param name="packID">The pack whose preferred release changed.</param>
    /// <param name="packVersion">The selected release, or an empty string to forget an unavailable release.</param>
    public void SetPackVersion(string packID, string packVersion)
    {
        if (string.IsNullOrEmpty(packID))
            return;
        PackVersions = (PackVersions ?? Array.Empty<ContentPackVersionPreference>())
            .Where(selection => selection != null && selection.PackID != packID)
            .Append(
                new ContentPackVersionPreference
                {
                    PackID = packID,
                    PackVersion = packVersion ?? string.Empty,
                }
            )
            .ToArray();
        if (ActivePackID == packID)
            ActivePackVersion = packVersion ?? string.Empty;
    }

    /// <summary>
    /// Selects the startup pack while retaining the previous pack's preferred release.
    /// </summary>
    /// <param name="packID">The next startup pack.</param>
    /// <param name="packVersion">Its selected release.</param>
    /// <param name="scenarioID">Its selected scenario.</param>
    public void SetActivePack(string packID, string packVersion, string scenarioID)
    {
        if (!string.IsNullOrEmpty(ActivePackVersion))
            SetPackVersion(ActivePackID, ActivePackVersion);
        ActivePackID = packID ?? string.Empty;
        ActivePackVersion = packVersion ?? string.Empty;
        ActiveScenarioID = scenarioID ?? string.Empty;
        SetPackVersion(ActivePackID, ActivePackVersion);
    }

    /// <summary>
    /// Finds an exact per-release order before accepting an unmigrated per-pack preference.
    /// </summary>
    /// <param name="packID">The base pack identity.</param>
    /// <param name="packVersion">The selected release.</param>
    /// <returns>The applied order, or null if none is recorded.</returns>
    private ContentModOrderPreference FindOrder(string packID, string packVersion) =>
        ModLoadOrders?.FirstOrDefault(order =>
            order != null && order.PackID == packID && order.PackVersion == packVersion
        )
        ?? ModLoadOrders?.FirstOrDefault(order =>
            order != null && order.PackID == packID && string.IsNullOrEmpty(order.PackVersion)
        );

    /// <summary>
    /// Records the successfully applied mod order for one pack.
    /// </summary>
    /// <param name="packID">The base pack identity.</param>
    /// <param name="modIDs">The active mod IDs in application order.</param>
    /// <param name="modVersions">The applied versions in the same order.</param>
    /// <param name="packVersion">The selected base pack release, when known.</param>
    /// <param name="modProjectFolders">Working folders aligned with the applied order.</param>
    /// <param name="preferredModIDs">The priority of all choices, or null to retain the earlier priority.</param>
    public void SetModLoadOrder(
        string packID,
        IEnumerable<string> modIDs,
        IEnumerable<string> modVersions = null,
        string packVersion = null,
        IEnumerable<string> preferredModIDs = null,
        IEnumerable<string> modProjectFolders = null
    )
    {
        HasModLoadOrderPreferences = true;
        packVersion ??= GetPackVersion(packID);
        var preference = new ContentModOrderPreference
        {
            PackID = packID,
            PackVersion = packVersion,
            ModIDs = modIDs.ToArray(),
            ModVersions = modVersions?.ToArray(),
            ModProjectFolders = modProjectFolders?.ToArray() ?? Array.Empty<string>(),
            PreferredModIDs =
                preferredModIDs?.ToArray() ?? FindOrder(packID, packVersion)?.PreferredModIDs,
        };
        ModLoadOrders = (ModLoadOrders ?? Array.Empty<ContentModOrderPreference>())
            .Where(order =>
                order != null
                && (
                    order.PackID != packID
                    || (
                        !string.IsNullOrEmpty(order.PackVersion) && order.PackVersion != packVersion
                    )
                )
            )
            .Append(preference)
            .ToArray();
    }

    /// <summary>
    /// Gets disabled choices for an available mod set, preferring the saved pack-release selection over legacy global flags.
    /// </summary>
    /// <param name="packID">The selected base pack.</param>
    /// <param name="packVersion">The selected base pack release.</param>
    /// <param name="availableModIDs">The compatible mods shown for this release.</param>
    /// <returns>The compatible mod IDs that are disabled for the selected release.</returns>
    public string[] GetDisabledModsForPack(
        string packID,
        string packVersion,
        IEnumerable<string> availableModIDs
    )
    {
        IReadOnlyList<string> applied = GetModLoadOrder(packID, packVersion);
        var enabled = applied?.ToHashSet(StringComparer.Ordinal);
        var legacyDisabled = new HashSet<string>(
            DisabledModIDs ?? Array.Empty<string>(),
            StringComparer.Ordinal
        );
        return availableModIDs
            .Where(id => enabled == null ? legacyDisabled.Contains(id) : !enabled.Contains(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Replaces disabled-mod settings for one content pack while retaining settings belonging to
    /// other packs.
    /// </summary>
    /// <param name="availableModIDs">Every mod compatible with the selected pack.</param>
    /// <param name="disabledModIDs">The selected pack's disabled mods.</param>
    public void SetDisabledModsForPack(
        IEnumerable<string> availableModIDs,
        IEnumerable<string> disabledModIDs
    )
    {
        HashSet<string> available = new HashSet<string>(
            availableModIDs ?? Array.Empty<string>(),
            StringComparer.Ordinal
        );
        DisabledModIDs = (DisabledModIDs ?? Array.Empty<string>())
            .Where(id => !available.Contains(id))
            .Concat((disabledModIDs ?? Array.Empty<string>()).Where(id => available.Contains(id)))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Ensures selection fields are non-null.
    /// </summary>
    public void Normalize()
    {
        ActivePackID ??= "";
        ActivePackVersion ??= "";
        ActiveScenarioID ??= "";
        DisabledModIDs ??= Array.Empty<string>();
        ModLoadOrders ??= Array.Empty<ContentModOrderPreference>();
        PackVersions = (PackVersions ?? Array.Empty<ContentPackVersionPreference>())
            .Where(selection => !string.IsNullOrEmpty(selection?.PackID))
            .GroupBy(selection => selection.PackID, StringComparer.Ordinal)
            .Select(group => group.Last())
            .ToArray();
        string activeVersion = ActivePackVersion;
        foreach (
            var order in ModLoadOrders
                .Where(order => order != null && !string.IsNullOrEmpty(order.PackVersion))
                .GroupBy(order => order.PackID, StringComparer.Ordinal)
                .Select(group => group.Last())
                .Where(order => !PackVersions.Any(selection => selection?.PackID == order.PackID))
        )
            SetPackVersion(order.PackID, order.PackVersion);
        if (!string.IsNullOrEmpty(activeVersion))
            SetPackVersion(ActivePackID, activeVersion);
    }
}

/// <summary>
/// Stores the last selected release for one game pack.
/// </summary>
[Serializable]
public sealed class ContentPackVersionPreference
{
    public string PackID;
    public string PackVersion;
}

/// <summary>
/// Stores the installed mods in the last applied order for one base pack.
/// </summary>
[Serializable]
public sealed class ContentModOrderPreference
{
    public string PackID;
    public string PackVersion;
    public string[] ModIDs;
    public string[] ModVersions;
    public string[] ModProjectFolders;
    public string[] PreferredModIDs;
}
