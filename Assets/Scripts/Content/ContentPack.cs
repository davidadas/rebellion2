using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rebellion.Game;
using Rebellion.Modding;

/// <summary>
/// Represents one selected content pack, scenario, and composed game-data catalog.
/// </summary>
public sealed class ContentPack
{
    private readonly Dictionary<string, ContentPreloadManifest> preloadManifests;

    /// <summary>
    /// Gets the absolute root of the external content directory.
    /// </summary>
    public string ContentRootPath { get; }

    /// <summary>
    /// Gets the absolute root of this pack.
    /// </summary>
    public string PackRootPath { get; }

    /// <summary>
    /// Gets the layered file resolver for this pack and its active mods.
    /// </summary>
    public ContentFileResolver FileResolver { get; }

    private readonly Lazy<IReadOnlyList<CodeMod>> _codeMods;

    /// <summary>
    /// Keeps the same inspected bytes for approval, loading, campaign identity and multiplayer.
    /// </summary>
    internal IReadOnlyList<CodeMod> CodeMods => _codeMods.Value;

    /// <summary>
    /// Gets this pack's definition.
    /// </summary>
    public ContentPackDefinition Definition { get; }

    /// <summary>
    /// Gets the selected scenario definition.
    /// </summary>
    public ContentScenarioDefinition Scenario { get; }

    /// <summary>
    /// Gets all campaigns registered by the selected pack and its mods.
    /// </summary>
    public IReadOnlyList<ContentScenarioDefinition> Scenarios { get; }

    /// <summary>
    /// Gets the factions declared by this pack.
    /// </summary>
    public IReadOnlyList<ContentFactionDefinition> Factions { get; }

    /// <summary>
    /// Gets the typed game data composed from this pack and scenario.
    /// </summary>
    public GameDataCatalog GameData { get; }

    /// <summary>
    /// Creates one fully loaded content pack.
    /// </summary>
    /// <param name="contentRootPath">The absolute external content root.</param>
    /// <param name="packRootPath">The absolute pack root.</param>
    /// <param name="fileResolver">The layered resolver for the pack and its mods.</param>
    /// <param name="definition">The pack definition.</param>
    /// <param name="scenario">The selected scenario definition.</param>
    /// <param name="factions">The pack's faction definitions.</param>
    /// <param name="gameData">The composed typed game data.</param>
    /// <param name="preloadManifests">The pack's preload manifests by identifier.</param>
    /// <param name="scenarios">The registered scenarios, including the selected scenario.</param>
    internal ContentPack(
        string contentRootPath,
        string packRootPath,
        ContentFileResolver fileResolver,
        ContentPackDefinition definition,
        ContentScenarioDefinition scenario,
        IReadOnlyList<ContentFactionDefinition> factions,
        GameDataCatalog gameData,
        IReadOnlyDictionary<string, ContentPreloadManifest> preloadManifests,
        IReadOnlyList<ContentScenarioDefinition> scenarios = null
    )
    {
        ContentRootPath =
            contentRootPath ?? throw new ArgumentNullException(nameof(contentRootPath));
        PackRootPath = packRootPath ?? throw new ArgumentNullException(nameof(packRootPath));
        FileResolver = fileResolver ?? throw new ArgumentNullException(nameof(fileResolver));
        _codeMods = new Lazy<IReadOnlyList<CodeMod>>(() => CodeMod.Read(FileResolver));
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        Scenario = scenario ?? throw new ArgumentNullException(nameof(scenario));
        Scenarios = scenarios ?? new[] { Scenario };
        Factions = factions ?? throw new ArgumentNullException(nameof(factions));
        GameData = gameData ?? throw new ArgumentNullException(nameof(gameData));
        this.preloadManifests = new Dictionary<string, ContentPreloadManifest>(
            preloadManifests ?? throw new ArgumentNullException(nameof(preloadManifests)),
            StringComparer.Ordinal
        );
        this.preloadManifests.TryGetValue("strategy", out ContentPreloadManifest strategyExtras);
        this.preloadManifests["strategy"] = ContentPreloadBuilder.CreateStrategy(
            gameData,
            strategyExtras
        );
        if (!this.preloadManifests.ContainsKey("main-menu"))
            this.preloadManifests.Add(
                "main-menu",
                new ContentPreloadManifest { TexturesPerFrame = 36 }
            );
    }

    /// <summary>
    /// Gets the derived startup assets and optional extras for a named loading phase.
    /// </summary>
    /// <param name="preloadID">The preload group identifier.</param>
    /// <returns>The configured preload manifest.</returns>
    internal ContentPreloadManifest GetPreloadManifest(string preloadID)
    {
        if (
            !preloadManifests.TryGetValue(
                preloadID ?? string.Empty,
                out ContentPreloadManifest manifest
            )
        )
            throw new InvalidDataException($"Content preload group '{preloadID}' is missing.");

        return manifest;
    }

    /// <summary>
    /// Gets the faction's icon, with the theme badge as a fallback for older packs.
    /// </summary>
    /// <param name="factionID">The faction instance ID stored in the save or preset.</param>
    /// <returns>The configured image address, or null when there is no icon.</returns>
    public string GetFactionIconImagePath(string factionID)
    {
        if (string.IsNullOrWhiteSpace(factionID))
            return null;

        string icon = Factions
            .FirstOrDefault(faction => faction.ID == factionID)
            ?.EditorIconImagePath;
        return string.IsNullOrWhiteSpace(icon)
            ? GameData
                .FactionThemes.Find(theme => theme.FactionInstanceID == factionID)
                ?.SavedGameSlotIconImagePath
            : icon;
    }

    /// <summary>
    /// Checks whether a game summary belongs to this pack, version, and scenario.
    /// </summary>
    /// <param name="summary">The game summary to compare.</param>
    /// <returns>True when every content identity field matches.</returns>
    public bool MatchesContentIdentity(GameSummary summary)
    {
        return summary != null
            && MatchesContentIdentity(
                summary.PackID,
                summary.PackVersion,
                summary.ScenarioID,
                summary.ModIDs,
                summary.ModVersions,
                summary.ModProjectFolders,
                summary.ModCodeHashes
            );
    }

    /// <summary>
    /// Checks whether save metadata belongs to this pack, version, scenario, and mod set.
    /// </summary>
    /// <param name="metadata">The save metadata to compare.</param>
    /// <returns>True when every content identity field matches.</returns>
    public bool MatchesContentIdentity(GameMetadata metadata)
    {
        return metadata != null
            && MatchesContentIdentity(
                metadata.PackID,
                metadata.PackVersion,
                metadata.ScenarioID,
                metadata.ModIDs,
                metadata.ModVersions,
                metadata.ModProjectFolders,
                metadata.ModCodeHashes
            );
    }

    /// <summary>
    /// Captures executable content alongside the ordered gameplay IDs and versions.
    /// </summary>
    /// <returns>One digest per gameplay layer when any layer has code.</returns>
    private string[] GetCodeHashes()
    {
        if (CodeMods.Count == 0)
            return Array.Empty<string>();

        var hashes = CodeMods.ToDictionary(
            mod => mod.Manifest.ID,
            mod => mod.Digest,
            StringComparer.Ordinal
        );
        return FileResolver
            .GameplayMods.Select(mod =>
                hashes.TryGetValue(mod.ID, out string hash) ? hash : string.Empty
            )
            .ToArray();
    }

    /// <summary>
    /// Identifies the first executable difference in an otherwise matching mod selection.
    /// </summary>
    /// <param name="expected">The ordered digests captured by the campaign.</param>
    /// <returns>A repair message for the player or null for a match.</returns>
    internal string CodeMismatch(IReadOnlyList<string> expected)
    {
        var mods = FileResolver.GameplayMods;
        int count = expected?.Count ?? 0;
        if (count != 0 && count != mods.Count)
            return "The save's gameplay DLL list does not match its mod list.";

        string[] actual = GetCodeHashes();
        if (count == 0 && actual.Length == 0)
            return null;

        for (int i = 0; i < mods.Count; i++)
        {
            string required = count == 0 ? string.Empty : expected[i];
            string installed = actual.Length == 0 ? string.Empty : actual[i];
            if (required == installed)
                continue;

            string issue =
                string.IsNullOrEmpty(installed) ? "missing"
                : string.IsNullOrEmpty(required) ? "unexpected"
                : "different";
            return $"The gameplay DLL for '{mods[i].ID}' version {mods[i].Version} is {issue}. Install the matching mod files and restart.";
        }

        return null;
    }

    /// <summary>
    /// Checks serialized identity values against this pack and its active mods.
    /// </summary>
    /// <param name="packID">The serialized pack identifier.</param>
    /// <param name="packVersion">The serialized pack version.</param>
    /// <param name="scenarioID">The serialized scenario identifier.</param>
    /// <param name="modIDs">The serialized mod identifiers in load order.</param>
    /// <param name="modVersions">The serialized mod versions in load order.</param>
    /// <param name="projectFolders">The working folders required by this selection.</param>
    /// <param name="modCodeHashes">DLL digests for the saved gameplay layers.</param>
    /// <returns>True when the serialized identity exactly matches this pack.</returns>
    private bool MatchesContentIdentity(
        string packID,
        string packVersion,
        string scenarioID,
        IReadOnlyList<string> modIDs,
        IReadOnlyList<string> modVersions,
        IReadOnlyList<string> projectFolders,
        IReadOnlyList<string> modCodeHashes
    )
    {
        string[] activeModIDs = FileResolver.GameplayMods.Select(mod => mod.ID).ToArray();
        string[] activeModVersions = FileResolver.GameplayMods.Select(mod => mod.Version).ToArray();
        return string.Equals(packID, Definition.ID, StringComparison.Ordinal)
            && string.Equals(packVersion, Definition.Version, StringComparison.Ordinal)
            && string.Equals(scenarioID, Scenario.ID, StringComparison.Ordinal)
            && (modIDs ?? Array.Empty<string>()).SequenceEqual(activeModIDs)
            && (modVersions ?? Array.Empty<string>()).SequenceEqual(activeModVersions)
            && projectFolders.SequenceEqual(
                ContentModDefinition.GetProjectFolders(FileResolver.GameplayMods)
            )
            && CodeMismatch(modCodeHashes) == null;
    }

    /// <summary>
    /// Creates detached new-game settings using this pack's scenario and active content identity.
    /// </summary>
    /// <returns>The authored default game settings.</returns>
    public GameSummary CreateDefaultGameSummary()
    {
        string[] startingFactionIds = Scenario.PlayableFactionIDs.ToArray();
        return new GameSummary
        {
            Difficulty = GameDifficulty.Easy,
            GalaxySize = GameSize.Large,
            VictoryCondition = GameVictoryCondition.Conquest,
            ResourceAvailability = GameResourceAvailability.Normal,
            PlayerFactionID = Scenario.DefaultPlayerFactionID,
            StartingFactionIDs = startingFactionIds,
            PackID = Definition.ID,
            PackVersion = Definition.Version,
            ScenarioID = Scenario.ID,
            ModIDs = FileResolver.GameplayMods.Select(mod => mod.ID).ToArray(),
            ModVersions = FileResolver.GameplayMods.Select(mod => mod.Version).ToArray(),
            ModProjectFolders = ContentModDefinition.GetProjectFolders(FileResolver.GameplayMods),
            ModCodeHashes = GetCodeHashes(),
        };
    }
}
