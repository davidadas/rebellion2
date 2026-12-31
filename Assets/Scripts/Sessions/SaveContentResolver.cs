using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;

/// <summary>
/// Represents an exact content selection reconstructed from saved-game metadata.
/// </summary>
internal sealed class SaveContentSelection
{
    /// <summary>
    /// Gets the verified content pack.
    /// </summary>
    internal ContentPack Pack { get; }

    /// <summary>
    /// Gets compatible mods excluded by the saved game.
    /// </summary>
    internal IReadOnlyList<string> DisabledModIDs { get; }

    /// <summary>
    /// Creates a verified saved-game content selection.
    /// </summary>
    /// <param name="pack">The verified pack.</param>
    /// <param name="disabledModIDs">Compatible mods excluded by the save.</param>
    internal SaveContentSelection(ContentPack pack, string[] disabledModIDs)
    {
        Pack = pack ?? throw new ArgumentNullException(nameof(pack));
        DisabledModIDs = Array.AsReadOnly((disabledModIDs ?? Array.Empty<string>()).ToArray());
    }
}

/// <summary>
/// Resolves exact installed content from launch summaries and saved-game metadata.
/// </summary>
internal static class SaveContentResolver
{
    /// <summary>
    /// Opens exact launch content, retaining the active pack when its identity already matches.
    /// </summary>
    /// <param name="activePack">The application's current content root.</param>
    /// <param name="summary">The complete launch content identity.</param>
    /// <param name="preferences">The local mod choices for other game pack releases.</param>
    /// <returns>The verified installed content.</returns>
    internal static ContentPack Open(
        ContentPack activePack,
        GameSummary summary,
        UserContentSettings preferences = null
    )
    {
        if (summary == null)
            throw new ArgumentNullException(nameof(summary));
        if (activePack.MatchesContentIdentity(summary))
            return activePack;
        return Resolve(
            activePack,
            new GameMetadata
            {
                PackID = summary.PackID,
                PackVersion = summary.PackVersion,
                ScenarioID = summary.ScenarioID,
                ModIDs = summary.ModIDs,
                ModVersions = summary.ModVersions,
                ModProjectFolders = summary.ModProjectFolders,
                ModCodeHashes = summary.ModCodeHashes,
            },
            preferences
        ).Pack;
    }

    /// <summary>
    /// Opens and verifies the exact pack, scenario, and mods required by a save.
    /// </summary>
    /// <param name="activePack">The active pack that identifies the shared content root.</param>
    /// <param name="metadata">The save metadata declaring the required content.</param>
    /// <param name="preferences">The local mod choices for other game pack releases.</param>
    /// <returns>The verified content selection.</returns>
    internal static SaveContentSelection Resolve(
        ContentPack activePack,
        GameMetadata metadata,
        UserContentSettings preferences = null
    )
    {
        if (activePack == null)
            throw new ArgumentNullException(nameof(activePack));
        if (metadata == null)
            throw new ArgumentNullException(nameof(metadata));

        string[] requiredModIDs = metadata.ModIDs ?? Array.Empty<string>();
        string[] requiredModVersions = metadata.ModVersions ?? Array.Empty<string>();
        if (requiredModIDs.Length != requiredModVersions.Length)
        {
            throw new InvalidOperationException(
                "The save's content-mod identifiers and versions do not match."
            );
        }

        HashSet<string> requiredModIDSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in requiredModIDs)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException("The save contains an empty mod identifier.");
            if (!requiredModIDSet.Add(id))
                throw new InvalidOperationException(
                    $"Save content lists mod '{id}' more than once."
                );
        }

        // A save or host owns the source for each gameplay ID, including installed releases
        // that have no project folder. Only merge local artwork and audio for other IDs.
        ContentPack requiredPack = ContentPackLoader.OpenSaved(
            activePack.ContentRootPath,
            metadata,
            GetLocalMods(activePack, metadata, preferences)
                .Where(mod => !requiredModIDSet.Contains(mod.ID))
                .ToArray()
        );
        string[] disabledModIDs = requiredPack
            .FileResolver.AvailableMods.Where(mod =>
                !requiredPack.FileResolver.Mods.Any(active => active.ID == mod.ID)
            )
            .Select(mod => mod.ID)
            .ToArray();
        if (requiredPack.CodeMismatch(metadata.ModCodeHashes) is string error)
            throw new InvalidOperationException(error);
        if (!requiredPack.MatchesContentIdentity(metadata))
        {
            throw new InvalidOperationException(
                $"Save requires game pack '{metadata.PackID}' version "
                    + $"'{metadata.PackVersion}' and scenario '{metadata.ScenarioID}', but the installed "
                    + $"pack is version '{requiredPack.Definition.Version}' with scenario "
                    + $"'{requiredPack.Scenario.ID}'."
            );
        }

        return new SaveContentSelection(requiredPack, disabledModIDs);
    }

    /// <summary>
    /// Keeps the active visual and audio mods for the current release. Other releases use their own applied
    /// order, with gameplay supplied exclusively by the host or save.
    /// </summary>
    /// <param name="activePack">The currently loaded content.</param>
    /// <param name="metadata">The release requested by the save or lobby.</param>
    /// <param name="preferences">The player's local per-release selections.</param>
    /// <returns>Installed presentation mods in the player's applied order.</returns>
    private static IEnumerable<ContentModDefinition> GetLocalMods(
        ContentPack activePack,
        GameMetadata metadata,
        UserContentSettings preferences
    )
    {
        string id = metadata.PackID;
        string version = metadata.PackVersion;
        if (activePack.Definition.ID == id && activePack.Definition.Version == version)
            return activePack.FileResolver.Mods.Where(mod => mod.ClientOnly);

        IReadOnlyList<string> order = preferences?.GetModLoadOrder(id, version);
        if (order == null || order.Count == 0)
            return Array.Empty<ContentModDefinition>();

        var installed = ContentPackLoader.DiscoverModResolver(
            activePack.ContentRootPath,
            id,
            Array.Empty<string>(),
            preferredModOrder: order,
            appliedModIDs: order,
            packVersion: version,
            preferredModVersions: preferences.GetModVersions(id, version),
            modProjectFolders: preferences.GetModProjectFolders(id, version),
            reportedMissingModIDs: order
        );
        var local = installed
            .AvailableMods.Where(mod => mod.ClientOnly)
            .ToDictionary(mod => mod.ID, StringComparer.Ordinal);
        return order.Where(local.ContainsKey).Select(modID => local[modID]);
    }
}
