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
    /// Gets the selected pack release or the most recently applied release for that pack.
    /// </summary>
    /// <param name="packID">The pack whose remembered release is needed.</param>
    /// <returns>The remembered release, or null when older settings did not record one.</returns>
    public string GetPackVersion(string packID) =>
        packID == ActivePackID && !string.IsNullOrEmpty(ActivePackVersion)
            ? ActivePackVersion
            : ModLoadOrders
                ?.LastOrDefault(order =>
                    order?.PackID == packID && !string.IsNullOrEmpty(order.PackVersion)
                )
                ?.PackVersion;

    /// <summary>
    /// Finds an exact per-release order before accepting an unmigrated per-pack preference.
    /// </summary>
    /// <param name="packID">The base pack identity.</param>
    /// <param name="packVersion">The selected release.</param>
    /// <returns>The applied order, or null if none is recorded.</returns>
    private ContentModOrderPreference FindOrder(string packID, string packVersion) =>
        ModLoadOrders?.FirstOrDefault(order =>
            order?.PackID == packID && order.PackVersion == packVersion
        )
        ?? ModLoadOrders?.FirstOrDefault(order =>
            order?.PackID == packID && string.IsNullOrEmpty(order.PackVersion)
        );

    /// <summary>
    /// Records the successfully applied mod order for one pack.
    /// </summary>
    /// <param name="packID">The base pack identity.</param>
    /// <param name="modIDs">The active mod IDs in application order.</param>
    /// <param name="modVersions">The applied versions in the same order.</param>
    /// <param name="packVersion">The selected base pack release, when known.</param>
    public void SetModLoadOrder(
        string packID,
        IEnumerable<string> modIDs,
        IEnumerable<string> modVersions = null,
        string packVersion = null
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
    }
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
}
