using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Xml;
using Rebellion.Game;
using Rebellion.Util.Logging;
using Rebellion.Util.Serialization;

/// <summary>
/// Resolves logical content addresses through enabled mods and the selected base pack.
/// </summary>
public sealed class ContentFileResolver
{
    private const string _applicationScopeName = "Application";
    private const string _packScopeName = "Pack";
    private const string _applicationAddressPrefix = _applicationScopeName + "/";
    private const string _packAddressPrefix = _packScopeName + "/";
    private const string _modContentDirectoryName = "Content";
    private const string _modsDirectoryName = "Mods";
    private const string _versionsDirectoryName = ".versions";
    private static readonly string[] _artworkExtensions = { ".png", ".jpg", ".jpeg" };

    private readonly IReadOnlyList<string> modContentRoots;
    private readonly IReadOnlyList<string> packRoots;
    private readonly Dictionary<string, Dictionary<string, string>> artworkAliases;
    private IReadOnlyDictionary<string, IReadOnlyList<string>> overrideWarnings;

    public string ContentRootPath { get; }

    public string PackRootPath { get; }

    /// <summary>
    /// Gets the selected pack and its inherited layers in resolution order.
    /// </summary>
    public IReadOnlyList<string> PackRootPaths => packRoots;

    public IReadOnlyList<ContentModDefinition> Mods { get; }

    /// <summary>
    /// Gets the ordered mods required to reproduce the shared gameplay content.
    /// </summary>
    public IReadOnlyList<ContentModDefinition> GameplayMods { get; }

    /// <summary>
    /// Gets every compatible discovered mod, including disabled mods.
    /// </summary>
    public IReadOnlyList<ContentModDefinition> AvailableMods { get; }

    /// <summary>
    /// Gets discovered mods whose definitions could not be loaded safely.
    /// </summary>
    public IReadOnlyList<ContentModIssue> ModIssues { get; }

    /// <summary>
    /// Locates the code directory for an active layer in resolved order.
    /// </summary>
    /// <param name="index">The resolved layer index.</param>
    /// <returns>The corresponding code directory, or null for a virtual layer.</returns>
    internal string GetAssemblyDirectory(int index) =>
        index < modContentRoots.Count
            ? Path.Combine(Path.GetDirectoryName(modContentRoots[index]), "Assemblies")
            : null;

    /// <summary>
    /// Identifies the selected manifests and XML overrides so an in-place edit cannot
    /// replace validated content while keeping the same release and project folder.
    /// </summary>
    /// <param name="cancellationToken">Cancels the check between documents.</param>
    /// <returns>Document paths and content hashes in stable load order.</returns>
    internal IEnumerable<(string Path, string Digest)> ReadModDocuments(
        CancellationToken cancellationToken = default
    )
    {
        if (modContentRoots.Count == 0)
            yield break;

        EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            MatchCasing = MatchCasing.CaseInsensitive,
            IgnoreInaccessible = false,
        };
        using SHA256 sha = SHA256.Create();
        foreach (string root in modContentRoots)
        {
            string manifest = ContentPackageManifest.Find(
                Path.GetDirectoryName(root),
                ContentPackageType.Mod
            );
            IEnumerable<string> documents = Directory.Exists(root)
                ? Directory
                    .EnumerateFiles(root, "*.xml", options)
                    .OrderBy(path => path, StringComparer.Ordinal)
                : Enumerable.Empty<string>();
            foreach (string path in documents.Prepend(manifest))
            {
                cancellationToken.ThrowIfCancellationRequested();
                using FileStream stream = File.OpenRead(path);
                yield return (path, Convert.ToBase64String(sha.ComputeHash(stream)));
            }
        }
    }

    /// <summary>
    /// Reports overlapping writes for the active mod list without scanning files during startup.
    /// </summary>
    /// <returns>Override warnings keyed by the mod whose edits are superseded.</returns>
    internal IReadOnlyDictionary<string, IReadOnlyList<string>> DescribeModOverrides() =>
        overrideWarnings ??= ContentModOverrides.Describe(Mods, modContentRoots);

    /// <summary>
    /// Creates an unmodified resolver over the selected pack's already resolved parent chain.
    /// </summary>
    /// <returns>The immediate parent and its inherited content layers.</returns>
    public ContentFileResolver CreateInheritedResolver()
    {
        if (packRoots.Count < 2)
            throw new InvalidOperationException("The selected pack has no inherited content.");
        return new ContentFileResolver(
            ContentRootPath,
            packRoots[1],
            fallbackPackRootPaths: packRoots.Skip(2)
        );
    }

    /// <summary>
    /// Reads and validates the manifest at the root of a mod project.
    /// </summary>
    /// <param name="modRoot">The directory containing the mod manifest.</param>
    /// <returns>The validated manifest.</returns>
    public static ContentModDefinition ReadValidatedMod(string modRoot)
    {
        ContentModDefinition definition = ReadModDefinition(
            ContentPackageManifest.Find(modRoot, ContentPackageType.Mod)
        );
        ValidateDefinition(definition);
        return definition;
    }

    /// <summary>
    /// Validates a mod definition read from an observed manifest revision.
    /// </summary>
    /// <param name="document">The complete manifest XML.</param>
    /// <returns>The validated mod definition.</returns>
    public static ContentModDefinition ReadValidatedMod(XmlDocument document)
    {
        ContentModDefinition definition = ReadModDefinition(document);
        ValidateDefinition(definition);
        return definition;
    }

    /// <summary>
    /// Gets the user-content directory beside the installed Content directory.
    /// </summary>
    /// <param name="contentRootPath">The installed Content directory.</param>
    /// <returns>The absolute Mods directory.</returns>
    public static string ResolveModsRootPath(string contentRootPath)
    {
        return Path.Combine(
            Directory.GetParent(Path.GetFullPath(contentRootPath))?.FullName
                ?? throw new InvalidOperationException("The content root has no parent directory."),
            _modsDirectoryName
        );
    }

    /// <summary>
    /// Locates editable projects beside the installation and outside package management.
    /// </summary>
    /// <param name="contentRootPath">The installed Content directory.</param>
    /// <returns>The absolute Projects directory.</returns>
    public static string ResolveProjectsRootPath(string contentRootPath) =>
        Path.Combine(Path.GetDirectoryName(ResolveModsRootPath(contentRootPath)), "Projects");

    /// <summary>
    /// Reads development copies for the Library and exact release selection. Unfinished
    /// projects remain editable in Projects without affecting installed content.
    /// </summary>
    /// <param name="contentRootPath">The installed Content directory.</param>
    /// <returns>Valid development manifests and their working folders.</returns>
    internal static IEnumerable<(ContentModDefinition Mod, string Root)> GetDevelopmentMods(
        string contentRootPath
    )
    {
        string projects = ResolveProjectsRootPath(contentRootPath);
        return ReadModFolders(projects)
            .Select(entry => (entry.Mod.AsDevelopment(Path.GetFileName(entry.Root)), entry.Root));
    }

    /// <summary>
    /// Lists readable manifests independently so one missing selection cannot hide another mod's requirements.
    /// </summary>
    /// <param name="contentRootPath">The installed Content directory.</param>
    /// <returns>Installed, retained and development copies with their source identities.</returns>
    internal static IEnumerable<ContentModDefinition> GetModInventory(string contentRootPath)
    {
        var installed = ResolveModsRootPath(contentRootPath);
        return ReadModFolders(installed)
            .Concat(ReadModManifests(GetArchivedPackageFolders(contentRootPath)))
            .Concat(
                ReadModManifests(
                    ContentInstallationRegistry.GetRetainedReleaseFolders(contentRootPath)
                )
            )
            .Concat(GetDevelopmentMods(contentRootPath))
            .Select(entry => entry.Mod);
    }

    /// <summary>
    /// Reads direct children of an optional mod directory.
    /// </summary>
    /// <param name="root">The directory to inspect.</param>
    /// <returns>Readable mod manifests and their folders.</returns>
    private static IEnumerable<(ContentModDefinition Mod, string Root)> ReadModFolders(
        string root
    ) =>
        ReadModManifests(
            Directory.Exists(root)
                ? Directory.EnumerateDirectories(root)
                : Enumerable.Empty<string>()
        );

    /// <summary>
    /// Skips game packs and invalid drafts without requiring the entire installation to load.
    /// </summary>
    /// <param name="folders">Native content folders.</param>
    /// <returns>The validated mods and their owning directories.</returns>
    private static IEnumerable<(ContentModDefinition Mod, string Root)> ReadModManifests(
        IEnumerable<string> folders
    )
    {
        foreach (string folder in folders)
        {
            ContentModDefinition mod;
            try
            {
                if (
                    !ContentPackageManifest.Exists(folder)
                    || ContentPackageManifest.ReadType(ContentPackageManifest.Find(folder))
                        != ContentPackageType.Mod
                )
                    continue;
                mod = ReadValidatedMod(folder);
            }
            catch (Exception exception) when (IsInvalidModDefinitionException(exception))
            {
                continue;
            }
            yield return (mod, folder);
        }
    }

    /// <summary>
    /// Enumerates retained releases without making them active for new games.
    /// </summary>
    /// <param name="contentRootPath">The installed Content directory.</param>
    /// <returns>The folders containing older package versions.</returns>
    internal static IEnumerable<string> GetArchivedPackageFolders(string contentRootPath)
    {
        string root = Path.Combine(ResolveModsRootPath(contentRootPath), _versionsDirectoryName);
        return Directory.Exists(root)
            ? Directory.EnumerateDirectories(root)
            : Enumerable.Empty<string>();
    }

    /// <summary>
    /// Creates a resolver over explicit mod content roots in ascending load order.
    /// </summary>
    /// <param name="contentRootPath">The absolute application content root.</param>
    /// <param name="packRootPath">The absolute selected pack root.</param>
    /// <param name="modContentRootPaths">The mod content roots in ascending load order.</param>
    /// <param name="mods">The definitions corresponding to the mod content roots.</param>
    /// <param name="availableMods">All compatible definitions, including disabled mods.</param>
    /// <param name="modIssues">The discovered mod-definition failures.</param>
    /// <param name="fallbackPackRootPaths">Inherited pack roots in nearest-to-farthest order.</param>
    public ContentFileResolver(
        string contentRootPath,
        string packRootPath,
        IEnumerable<string> modContentRootPaths = null,
        IEnumerable<ContentModDefinition> mods = null,
        IEnumerable<ContentModDefinition> availableMods = null,
        IEnumerable<ContentModIssue> modIssues = null,
        IEnumerable<string> fallbackPackRootPaths = null
    )
    {
        ContentRootPath = Path.GetFullPath(
            contentRootPath ?? throw new ArgumentNullException(nameof(contentRootPath))
        );
        PackRootPath = Path.GetFullPath(
            packRootPath ?? throw new ArgumentNullException(nameof(packRootPath))
        );
        packRoots = new[] { PackRootPath }
            .Concat(fallbackPackRootPaths ?? Enumerable.Empty<string>())
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        modContentRoots = (modContentRootPaths ?? Enumerable.Empty<string>())
            .Select(Path.GetFullPath)
            .ToArray();
        Mods = (mods ?? Enumerable.Empty<ContentModDefinition>()).ToArray();
        GameplayMods = Mods.Where(mod => !mod.ClientOnly).ToArray();
        AvailableMods = (availableMods ?? Mods).ToArray();
        ModIssues = (modIssues ?? Enumerable.Empty<ContentModIssue>()).ToArray();
        artworkAliases = packRoots
            .Concat(modContentRoots.Select(root => Path.Combine(root, _packScopeName)))
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(root => root, ContentArtworkAliases.Load, StringComparer.Ordinal);
    }

    /// <summary>
    /// Creates a view that excludes local presentation layers from gameplay reads.
    /// </summary>
    /// <returns>The shared gameplay resolver, or this resolver when every layer is shared.</returns>
    public ContentFileResolver ForGameplay()
    {
        if (GameplayMods.Count == Mods.Count)
            return this;
        return new ContentFileResolver(
            ContentRootPath,
            PackRootPath,
            modContentRoots.Where((_, index) => !Mods[index].ClientOnly),
            GameplayMods,
            AvailableMods,
            ModIssues,
            packRoots.Skip(1)
        );
    }

    /// <summary>
    /// Rejects local presentation layers that contain files outside the supported asset and theme contract.
    /// </summary>
    /// <param name="themePaths">The pack-relative theme addresses declared by shared content.</param>
    /// <param name="skipFile">Optional local files already covered by a staged validation pass.</param>
    public void ValidateClientOnlyContent(
        IEnumerable<string> themePaths,
        Func<string, bool> skipFile = null
    )
    {
        HashSet<string> themes = themePaths
            .Select(path => _packAddressPrefix + path.Replace('\\', '/'))
            .Append(_packAddressPrefix + ContentArtworkAliases.FileName)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> extensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".png",
            ".jpg",
            ".jpeg",
            ".wav",
            ".ogg",
            ".mp3",
            ".mp4",
            ".webm",
            ".glb",
        };
        for (int index = 0; index < Mods.Count; index++)
        {
            if (!Mods[index].ClientOnly || !Directory.Exists(modContentRoots[index]))
                continue;
            foreach (
                string file in Directory.EnumerateFiles(
                    modContentRoots[index],
                    "*",
                    SearchOption.AllDirectories
                )
            )
            {
                if (skipFile?.Invoke(file) == true)
                    continue;
                string address = Path.GetRelativePath(modContentRoots[index], file)
                    .Replace('\\', '/');
                if (
                    address.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(file) == ".DS_Store"
                )
                    continue;
                if (address == "Pack/pack.xml")
                {
                    ContentPackLoader.ValidateModPackOverlay(
                        File.ReadAllText(file),
                        clientOnly: true
                    );
                    continue;
                }
                // A different pack may not declare this faction's theme. Its loader never
                // requests that address. Do not extend this exception to other XML documents.
                if (
                    Mods[index].SupportsAllPacks
                    && !themes.Contains(address)
                    && address.StartsWith(_packAddressPrefix, StringComparison.Ordinal)
                    && address.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                    && IsThemeDocument(file)
                )
                    continue;
                bool scoped =
                    address.StartsWith(_packAddressPrefix, StringComparison.Ordinal)
                    || address.StartsWith(_applicationAddressPrefix, StringComparison.Ordinal);
                if (
                    !scoped
                    || (
                        !themes.Contains(address)
                        && !extensions.Contains(Path.GetExtension(address))
                    )
                )
                    throw new InvalidDataException(
                        $"Visuals and audio mod '{Mods[index].ID}' cannot override '{address}'. Only media, artwork aliases, interface settings and UI themes are allowed."
                    );
            }
        }
    }

    /// <summary>
    /// Recognizes a presentation document belonging to another pack without parsing its assets.
    /// </summary>
    /// <param name="path">The XML file to check.</param>
    /// <returns>Whether the root declares faction themes.</returns>
    private static bool IsThemeDocument(string path)
    {
        try
        {
            using XmlReader reader = XmlReader.Create(path);
            return reader.MoveToContent() == XmlNodeType.Element
                && reader.Name == nameof(FactionThemes);
        }
        catch (XmlException)
        {
            return false;
        }
    }

    /// <summary>
    /// Discovers mods compatible with a base pack from the directory beside Content.
    /// </summary>
    /// <param name="contentRootPath">The absolute application content root.</param>
    /// <param name="packRootPath">The absolute selected pack root.</param>
    /// <param name="basePackID">The selected base pack identifier.</param>
    /// <param name="basePackVersion">The selected base pack version.</param>
    /// <param name="disabledModIDs">Mod IDs to discover without loading.</param>
    /// <param name="fallbackPackRootPaths">Inherited pack roots in nearest-to-farthest order.</param>
    /// <param name="saved">The exact mod IDs, versions, and order recorded by a save.</param>
    /// <param name="workingModRoot">An explicit project to load with just its requirements.</param>
    /// <param name="preferredModOrder">The ordered mod IDs, or null to use legacy folder order.</param>
    /// <param name="appliedModIDs">The active IDs when opening an already applied selection.</param>
    /// <param name="appliedModVersions">The recorded versions in applied order, if available.</param>
    /// <param name="workingModOverride">A proposed manifest to validate in the working folder.</param>
    /// <param name="clientMods">The local presentation selection to retain when opening saved gameplay.</param>
    /// <param name="preferredModVersions">Remembered releases aligned with the preferred order; null entries select the newest installed release.</param>
    /// <param name="reportedMissingModIDs">Selections to report as inventory issues when missing.</param>
    /// <param name="modProjectFolders">Working directories aligned with the selected IDs, empty for installations.</param>
    /// <param name="workingProjects">Development sources selected for authoring dependencies.</param>
    /// <param name="workingBindings">Exact dependencies already resolved for an open project.</param>
    /// <returns>A resolver containing the compatible discovered mods.</returns>
    internal static ContentFileResolver Discover(
        string contentRootPath,
        string packRootPath,
        string basePackID,
        string basePackVersion,
        IEnumerable<string> disabledModIDs = null,
        IEnumerable<string> fallbackPackRootPaths = null,
        GameMetadata saved = null,
        string workingModRoot = null,
        IReadOnlyList<string> preferredModOrder = null,
        IReadOnlyList<string> appliedModIDs = null,
        IReadOnlyList<string> appliedModVersions = null,
        ContentModDefinition workingModOverride = null,
        IReadOnlyList<ContentModDefinition> clientMods = null,
        IReadOnlyList<string> preferredModVersions = null,
        IReadOnlyCollection<string> reportedMissingModIDs = null,
        IReadOnlyList<string> modProjectFolders = null,
        IReadOnlyDictionary<string, string> workingProjects = null,
        ContentModBindings workingBindings = null
    )
    {
        string modsRoot = ResolveModsRootPath(contentRootPath);
        var installations = new List<(ContentModDefinition Mod, string Root)>();
        List<ContentModIssue> issues = new List<ContentModIssue>();
        HashSet<string> disabledIDs = new HashSet<string>(
            disabledModIDs ?? Enumerable.Empty<string>(),
            StringComparer.Ordinal
        );
        IEnumerable<string> folders = Directory.Exists(modsRoot)
            ? Directory
                .EnumerateDirectories(modsRoot)
                .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
            : Enumerable.Empty<string>();
        ContentModDefinition workingMod = null;
        if (workingModRoot != null)
        {
            workingModRoot = Path.GetFullPath(workingModRoot);
            workingMod = workingModOverride ?? ReadValidatedMod(workingModRoot);
            folders = new[] { workingModRoot }.Concat(
                folders.Where(path =>
                    !string.Equals(Path.GetFullPath(path), workingModRoot, StringComparison.Ordinal)
                )
            );
        }
        var projects = GetProjectSelections(
            saved?.ModIDs
                ?? (
                    appliedModVersions == null ? preferredModOrder ?? appliedModIDs : appliedModIDs
                ),
            saved?.ModProjectFolders ?? modProjectFolders,
            saved == null ? null : clientMods
        );
        if (workingBindings != null)
            workingProjects = workingBindings.WithPreferences(workingProjects);
        if (workingProjects != null)
            foreach (var pair in workingProjects)
                if (pair.Key != workingMod?.ID)
                    projects.Add(pair.Key, pair.Value);
        string projectRoot = ResolveProjectsRootPath(contentRootPath);
        if (projects.Count > 0)
        {
            // Match only enumerated children. Never interpret a saved name as a filesystem path.
            var selectedFolders = projects.Values.ToHashSet(StringComparer.Ordinal);
            if (Directory.Exists(projectRoot))
                folders = folders.Concat(
                    Directory
                        .EnumerateDirectories(projectRoot)
                        .Where(path => selectedFolders.Contains(Path.GetFileName(path)))
                );
        }
        foreach (string modRoot in folders)
        {
            if (!ContentPackageManifest.Exists(modRoot))
            {
                if (Path.GetFileName(modRoot) == _versionsDirectoryName)
                    continue;

                string folderName = Path.GetFileName(modRoot);
                const string message = "Package manifest 'pack.xml' or 'mod.xml' was not found.";
                issues.Add(new ContentModIssue(folderName, folderName, message));
                GameLogger.Warning($"Skipping content mod folder '{modRoot}': {message}");
                continue;
            }

            ContentModDefinition definition = null;
            string definitionPath = null;
            try
            {
                definitionPath = ContentPackageManifest.Find(modRoot, ContentPackageType.Mod);
                if (ContentPackageManifest.ReadType(definitionPath) == ContentPackageType.GamePack)
                    continue;
                definition =
                    modRoot == workingModRoot ? workingMod : ReadModDefinition(definitionPath);
                string projectFolder = null;
                if (projects.Count > 0 && modRoot != workingModRoot)
                {
                    bool project = Path.GetDirectoryName(modRoot) == projectRoot;
                    if (
                        definition.ID != null
                        && projects.TryGetValue(definition.ID, out projectFolder)
                    )
                    {
                        if (project)
                        {
                            if (Path.GetFileName(modRoot) != projectFolder)
                                continue;
                        }
                        else
                        {
                            if (workingMod == null)
                                continue;
                            projectFolder = null;
                        }
                    }
                    else if (project)
                        continue;
                }
                if (!definition.SupportsAllPacks)
                {
                    if (string.IsNullOrWhiteSpace(definition.BasePackID))
                        ValidateDefinition(definition);
                    if (definition.BasePackID != basePackID)
                        continue;
                    if (string.IsNullOrWhiteSpace(definition.BasePackVersion))
                        ValidateDefinition(definition);
                    if (!definition.SupportsPack(basePackID, basePackVersion))
                        continue;
                }
                ValidateDefinition(definition);
                if (projectFolder != null)
                    definition = definition.AsDevelopment(projectFolder);
                string contentRoot = Path.Combine(modRoot, _modContentDirectoryName);
                string packOverlay = ResolveModPath(contentRoot, "Pack/pack.xml");
                if (definition.ExtendsPack && File.Exists(packOverlay))
                    ContentPackLoader.ValidateModPackOverlay(File.ReadAllText(packOverlay));
                if (definition.ID == workingMod?.ID && modRoot != workingModRoot)
                    continue;
                ContentArtworkAliases.Load(Path.Combine(contentRoot, _packScopeName));
                installations.Add((definition, modRoot));
            }
            catch (Exception exception) when (IsInvalidModDefinitionException(exception))
            {
                if (string.Equals(modRoot, workingModRoot, StringComparison.Ordinal))
                    throw;
                string folderName = Path.GetFileName(modRoot);
                string id = string.IsNullOrWhiteSpace(definition?.ID) ? folderName : definition.ID;
                string displayName = string.IsNullOrWhiteSpace(definition?.DisplayName)
                    ? id
                    : definition.DisplayName;
                issues.Add(new ContentModIssue(id, displayName, exception.Message));
                GameLogger.Warning(
                    $"Skipping invalid content mod definition '{definitionPath ?? modRoot}': {exception.Message}"
                );
                continue;
            }
        }

        var appliedIDs = appliedModIDs?.ToHashSet(StringComparer.Ordinal);
        var preferredVersions = new Dictionary<string, string>(StringComparer.Ordinal);
        if (workingMod == null && saved == null && appliedModVersions == null)
            for (int index = 0; index < (preferredModOrder?.Count ?? 0); index++)
            {
                string id = preferredModOrder[index];
                string version = preferredModVersions?.ElementAtOrDefault(index);
                if (!string.IsNullOrEmpty(version))
                    preferredVersions.TryAdd(id, version);
            }
        // The Library follows the chosen working folder across edits. A campaign always
        // requires both its recorded folder and its exact authored version.
        if (saved == null && projects.Count > 0)
        {
            var versions = installations
                .Where(entry => entry.Mod.ProjectFolder != null)
                .ToDictionary(
                    entry => entry.Mod.ID,
                    entry => entry.Mod.Version,
                    StringComparer.Ordinal
                );
            if (appliedModVersions == null)
                foreach (var pair in versions)
                    preferredVersions[pair.Key] = pair.Value;
            else if (appliedModVersions.Count == appliedModIDs?.Count)
                appliedModVersions = appliedModIDs
                    .Select(
                        (id, index) => versions.GetValueOrDefault(id, appliedModVersions[index])
                    )
                    .ToArray();
        }
        // The rule picker has no working manifest. Include retained releases for its bound
        // dependencies while leaving new choices on the Library's current releases.
        if (workingMod == null && workingBindings != null)
            foreach (var pair in workingBindings.Versions)
                preferredVersions[pair.Key] = pair.Value;
        var availableInstallations =
            preferredVersions.Count == 0 && workingMod == null
                ? installations
                : GetCompatibleModReleases(
                        contentRootPath,
                        basePackID,
                        basePackVersion,
                        installations,
                        workingMod == null ? projects : null
                    )
                    .Where(entry =>
                        (
                            workingMod == null
                            || entry.Mod.ID != workingMod.ID
                            || entry.Root == workingModRoot
                        )
                        && (
                            workingMod != null
                            || installations.Contains(entry)
                            || (
                                preferredVersions.TryGetValue(entry.Mod.ID, out string version)
                                && entry.Mod.Version == version
                            )
                        )
                    )
                    .ToList();
        if (workingBindings != null)
            availableInstallations.RemoveAll(entry =>
                entry.Mod.ID != workingMod?.ID && !workingBindings.Allows(entry.Mod)
            );
        if (workingMod != null && projects.Count > 0)
        {
            // The selected draft owns its release. Keep other versions for exact requirements,
            // but never silently substitute an installation for a missing working folder.
            var pins = availableInstallations
                .SelectMany(entry => entry.Mod.Requires)
                .Where(required => !string.IsNullOrEmpty(required.Version))
                .Select(required => (required.ID, required.Version))
                .ToHashSet();
            availableInstallations.RemoveAll(entry =>
                entry.Mod.ProjectFolder == null
                && projects.ContainsKey(entry.Mod.ID)
                && (
                    !preferredVersions.TryGetValue(entry.Mod.ID, out string version)
                    || entry.Mod.Version == version
                    || !pins.Contains((entry.Mod.ID, entry.Mod.Version))
                )
            );
        }
        foreach (
            string id in (preferredModOrder ?? Array.Empty<string>()).Distinct(
                StringComparer.Ordinal
            )
        )
        {
            preferredVersions.TryGetValue(id, out string version);
            if (
                availableInstallations.Any(entry =>
                    entry.Mod.ID == id && (version == null || entry.Mod.Version == version)
                )
            )
                continue;
            bool enabled = !disabledIDs.Contains(id) && appliedIDs?.Contains(id) != false;
            var missing = projects.TryGetValue(id, out string folder)
                ? new ContentModNotFoundException(
                    id,
                    version,
                    $"Could not load mod '{id}' from Projects/{folder}. Check the folder or select another copy in the Library."
                )
                : new ContentModNotFoundException(id, version);
            if (reportedMissingModIDs?.Contains(id) == true)
                issues.Add(
                    new ContentModIssue(
                        id,
                        availableInstallations
                            .FirstOrDefault(entry => entry.Mod.ID == id)
                            .Mod?.DisplayName
                            ?? id,
                        missing.Message,
                        blocksSelection: enabled,
                        isMissing: true,
                        requiredVersion: version
                    )
                );
            else if (reportedMissingModIDs == null && enabled && version != null)
                throw missing;
        }
        var availableDefinitions = new List<ContentModDefinition>();
        var rootsByID = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (
            var group in availableInstallations.GroupBy(
                entry => entry.Mod.ID,
                StringComparer.Ordinal
            )
        )
        {
            if (issues.Any(issue => issue.ID == group.Key && issue.IsMissing))
                continue;
            preferredVersions.TryGetValue(group.Key, out string preferredVersion);
            if (disabledIDs.Contains(group.Key) || appliedIDs?.Contains(group.Key) == false)
                preferredVersion = null;
            var choices = string.IsNullOrEmpty(preferredVersion)
                ? group.ToArray()
                : group.Where(copy => copy.Mod.Version == preferredVersion).ToArray();
            if (choices.Length == 0)
                throw new ContentModNotFoundException(group.Key, preferredVersion);
            var entry = choices
                .OrderByDescending(copy => copy.Mod.Version, ContentPackageManifest.VersionComparer)
                .First();
            string selectedVersion = entry.Mod.Version;
            if (workingMod == null && (saved != null || appliedModVersions != null))
            {
                int index = (saved?.ModIDs ?? appliedModIDs)?.ToList().IndexOf(group.Key) ?? -1;
                selectedVersion =
                    (saved?.ModVersions ?? appliedModVersions)?.ElementAtOrDefault(index)
                    ?? selectedVersion;
            }
            // Working projects choose their release after resolving all transitive requirements.
            // SelectWorkingMods checks duplicates for that release alone.
            var copies = choices.Where(copy => copy.Mod.Version == selectedVersion).ToArray();
            if (workingMod == null && copies.Length > 1)
            {
                string foldersWithVersions = string.Join(
                    ", ",
                    copies.Select(copy => $"{Path.GetFileName(copy.Root)} ({copy.Mod.Version})")
                );
                string message =
                    $"Multiple folders use mod ID '{group.Key}' with the same version: {foldersWithVersions}. Keep one copy of each release.";
                issues.Add(
                    new ContentModIssue(
                        group.Key,
                        group.Key,
                        message,
                        blocksSelection: !disabledIDs.Contains(group.Key)
                            && appliedIDs?.Contains(group.Key) != false,
                        isDuplicate: true
                    )
                );
                GameLogger.Warning(message);
                continue;
            }
            availableDefinitions.Add(entry.Mod);
            rootsByID.Add(entry.Mod.ID, Path.Combine(entry.Root, _modContentDirectoryName));
        }

        IReadOnlyList<ContentModDefinition> active;
        if (saved == null && appliedModVersions == null)
        {
            IReadOnlyList<ContentModDefinition> requested =
                workingMod == null
                    ? availableDefinitions
                        .Where(mod =>
                            !disabledIDs.Contains(mod.ID) && appliedIDs?.Contains(mod.ID) != false
                        )
                        .ToArray()
                    : SelectWorkingMods(workingMod, availableInstallations, rootsByID);
            active = ContentModLoadOrder.Resolve(requested, issues, preferredModOrder);
            if (workingMod != null && !active.Any(mod => mod.ID == workingMod.ID))
                throw new InvalidOperationException(
                    issues.FirstOrDefault(issue => issue.ID == workingMod.ID)?.Message
                        ?? $"Could not load {workingMod.DisplayName}."
                );
        }
        else
        {
            active = SelectExactMods(
                contentRootPath,
                basePackID,
                basePackVersion,
                saved != null ? saved.ModIDs : appliedModIDs,
                saved != null ? saved.ModVersions : appliedModVersions,
                installations,
                projects,
                rootsByID
            );
            if (saved != null)
            {
                if (active.Any(mod => mod.ClientOnly))
                    throw new InvalidDataException(
                        "A saved gameplay requirement cannot be replaced by a client-only mod."
                    );
                ContentModDefinition[] requestedClients = (
                    clientMods ?? Array.Empty<ContentModDefinition>()
                )
                    .Where(mod => mod.ClientOnly && mod.SupportsPack(basePackID, basePackVersion))
                    .ToArray();
                IReadOnlyList<ContentModDefinition> local = SelectExactMods(
                    contentRootPath,
                    basePackID,
                    basePackVersion,
                    requestedClients.Select(mod => mod.ID).ToArray(),
                    requestedClients.Select(mod => mod.Version).ToArray(),
                    installations,
                    projects,
                    rootsByID
                );
                if (local.Any(mod => !mod.ClientOnly))
                    throw new InvalidDataException(
                        "A local presentation selection cannot load a shared gameplay mod."
                    );
                string[] required = active.Select(mod => mod.ID).ToArray();
                active = ContentModLoadOrder.Resolve(
                    active.Concat(local).ToArray(),
                    issues,
                    required.Concat(local.Select(mod => mod.ID)).ToArray()
                );
                if (
                    !active
                        .Where(mod => !mod.ClientOnly)
                        .Select(mod => mod.ID)
                        .SequenceEqual(required)
                    || !active
                        .Where(mod => mod.ClientOnly)
                        .Select(mod => mod.ID)
                        .SequenceEqual(local.Select(mod => mod.ID))
                )
                    throw new InvalidDataException(
                        "Local mods conflict with the required gameplay mods."
                    );
            }
            else
                active = ContentModLoadOrder.Resolve(
                    active,
                    issues,
                    active.Select(mod => mod.ID).ToArray()
                );
        }

        return new ContentFileResolver(
            contentRootPath,
            packRootPath,
            active.Select(mod => rootsByID[mod.ID]),
            active,
            availableDefinitions,
            issues,
            fallbackPackRootPaths
        );
    }

    /// <summary>
    /// Resolves an existing logical content address, preferring the last loaded mod.
    /// </summary>
    /// <param name="address">The application- or pack-scoped logical address.</param>
    /// <param name="extensions">Optional extensions to probe when the address has none.</param>
    /// <returns>The resolved absolute file path, or null when no layer contains the file.</returns>
    public string ResolveFile(string address, params string[] extensions)
    {
        string normalizedAddress = NormalizeAddress(address);
        return ResolveFile(normalizedAddress, extensions, null);
    }

    /// <summary>
    /// Predicts the selected layer and format after a single file change without writing to disk.
    /// </summary>
    /// <param name="address">The content address to resolve.</param>
    /// <param name="path">The physical file the editor plans to write or remove.</param>
    /// <param name="present">Whether the file will exist after the edit.</param>
    /// <param name="extensions">The suffixes used by the consumer, in priority order.</param>
    /// <param name="pathComparer">The working volume's path comparison for proposed aliases.</param>
    /// <returns>The resulting file path, or null if the address would no longer resolve.</returns>
    public string ResolveFileAfterChange(
        string address,
        string path,
        bool present,
        string[] extensions,
        StringComparer pathComparer = null
    )
    {
        string target = Path.GetFullPath(path);
        pathComparer ??= StringComparer.Ordinal;
        return ResolveFile(
            NormalizeAddress(address),
            extensions,
            null,
            candidate => pathComparer.Equals(candidate, target) ? present : File.Exists(candidate)
        );
    }

    /// <summary>
    /// Checks that the active layers do not create a cycle in artwork resolution.
    /// </summary>
    internal void ValidateArtworkAliases()
    {
        foreach (string address in artworkAliases.Values.SelectMany(layer => layer.Keys).Distinct())
            ResolveFile(address, _artworkExtensions, null);
    }

    /// <summary>
    /// Follows image redirects at their owning layer while retaining normal override precedence.
    /// </summary>
    /// <param name="normalizedAddress">The scoped address being resolved.</param>
    /// <param name="extensions">The image extensions to probe.</param>
    /// <param name="visited">The addresses followed during this resolution.</param>
    /// <param name="exists">An optional file probe for a proposed change.</param>
    /// <returns>The selected image or other content file, or null when missing.</returns>
    private string ResolveFile(
        string normalizedAddress,
        string[] extensions,
        HashSet<string> visited,
        Func<string, bool> exists = null
    )
    {
        if (visited?.Add(normalizedAddress) == false)
            throw new InvalidDataException(
                "The artwork address maps contain a cycle between content layers."
            );
        for (int index = modContentRoots.Count - 1; index >= 0; index--)
        {
            if (
                artworkAliases[Path.Combine(modContentRoots[index], _packScopeName)]
                    .TryGetValue(normalizedAddress, out string alias)
                && alias != normalizedAddress
            )
                return ResolveFile(
                    alias,
                    extensions.Length == 0 ? _artworkExtensions : extensions,
                    visited ?? new HashSet<string>(StringComparer.Ordinal) { normalizedAddress },
                    exists
                );
            string resolved = FindFile(
                ResolveModPath(modContentRoots[index], normalizedAddress),
                extensions,
                exists
            );
            if (resolved != null)
                return resolved;
        }

        // Game packs keep application recordings under their own Application folder.
        // Explicit mod files above still win. Other application assets remain installation-owned.
        if (normalizedAddress.StartsWith(_applicationAddressPrefix, StringComparison.Ordinal))
        {
            foreach (string path in ResolveBasePaths(normalizedAddress, extensions))
            {
                string match = FindFile(path, extensions, exists);
                if (match != null)
                    return match;
            }
            return null;
        }

        foreach (string root in packRoots)
        {
            if (
                artworkAliases[root].TryGetValue(normalizedAddress, out string alias)
                && alias != normalizedAddress
            )
                return ResolveFile(
                    alias,
                    extensions.Length == 0 ? _artworkExtensions : extensions,
                    visited ?? new HashSet<string>(StringComparer.Ordinal) { normalizedAddress },
                    exists
                );
            string basePath = ResolveScopedPath(
                Path.Combine(ContentRootPath, _applicationScopeName),
                root,
                normalizedAddress
            );
            string match = FindFile(basePath, extensions, exists);
            if (match != null)
                return match;
        }
        return null;
    }

    /// <summary>
    /// Finds every existing version of one file in base-to-override order.
    /// </summary>
    /// <param name="address">The logical content address.</param>
    /// <param name="extensions">Optional media formats, probed in playback order within each layer.</param>
    /// <returns>The existing files in application order.</returns>
    public IReadOnlyList<string> ResolveFileLayers(string address, params string[] extensions)
    {
        string normalized = NormalizeAddress(address);
        return ResolveBasePaths(normalized, extensions)
            .Reverse()
            .Concat(modContentRoots.Select(root => ResolveModPath(root, normalized)))
            .Select(path => FindFile(path, extensions))
            .Where(path => path != null)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Finds manifest overlays contributed by opted-in mods in application order.
    /// </summary>
    /// <returns>The existing mod-owned pack manifest overlays.</returns>
    internal IEnumerable<(string Path, bool ClientOnly)> ResolveModPackOverlays()
    {
        for (int index = 0; index < Mods.Count; index++)
        {
            if (!Mods[index].ExtendsPack && !Mods[index].ClientOnly)
                continue;
            string path = ResolveModPath(modContentRoots[index], "Pack/pack.xml");
            if (File.Exists(path))
                yield return (path, Mods[index].ClientOnly);
        }
    }

    /// <summary>
    /// Selects a working mod and recursively collects its installed requirements.
    /// </summary>
    /// <param name="workingMod">The explicit project.</param>
    /// <param name="available">Compatible installations, including the project and older releases.</param>
    /// <param name="rootsByID">The selected physical content roots to update.</param>
    /// <returns>The installed requirements and the working mod ordered by ID to break load-order ties.</returns>
    private static IReadOnlyList<ContentModDefinition> SelectWorkingMods(
        ContentModDefinition workingMod,
        IReadOnlyList<(ContentModDefinition Mod, string Root)> available,
        IDictionary<string, string> rootsByID
    )
    {
        var byID = available
            .OrderByDescending(entry => entry.Mod.ProjectFolder != null)
            .ThenByDescending(entry => entry.Mod.Version, ContentPackageManifest.VersionComparer)
            .ToLookup(entry => entry.Mod.ID, entry => entry.Mod, StringComparer.Ordinal);
        var selected = new Dictionary<string, ContentModDefinition>(StringComparer.Ordinal)
        {
            [workingMod.ID] = workingMod,
        };
        if (
            !TrySelectWorkingRequirements(
                workingMod.Requires.ToArray(),
                workingMod.SupportsAllPacks,
                byID,
                selected,
                out string issue
            )
        )
            throw new InvalidOperationException(workingMod.DisplayName + ": " + issue);
        // A pin can select a different release from the Library. Verify uniqueness
        // against the chosen release before assigning any of its files to the editor.
        foreach (var entry in available)
        {
            if (
                !selected.TryGetValue(entry.Mod.ID, out var mod)
                || entry.Mod.Version != mod.Version
            )
                continue;
            if (!ReferenceEquals(mod, entry.Mod))
                throw new InvalidOperationException(
                    $"Multiple folders provide {mod.DisplayName} version {mod.Version}. Keep one copy of this release."
                );
            rootsByID[entry.Mod.ID] = Path.Combine(entry.Root, _modContentDirectoryName);
        }
        return selected.Values.OrderBy(mod => mod.ID, StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Finds one installed release per required mod, trying older alternatives when a newer chain conflicts.
    /// </summary>
    /// <param name="pending">The requirements still to resolve for this project.</param>
    /// <param name="allPacks">Whether every dependency must also support all packs.</param>
    /// <param name="available">Installed releases grouped by ID, newest first.</param>
    /// <param name="selected">The releases selected along the current dependency path.</param>
    /// <param name="issue">The missing or conflicting requirement when no selection is possible.</param>
    /// <returns>Whether all project requirements can be satisfied together.</returns>
    private static bool TrySelectWorkingRequirements(
        IReadOnlyList<ContentModRequirement> pending,
        bool allPacks,
        ILookup<string, ContentModDefinition> available,
        IDictionary<string, ContentModDefinition> selected,
        out string issue
    )
    {
        issue = string.Empty;
        if (pending.Count == 0)
        {
            // A pin can be discovered later in a different branch. Only an exact requirement
            // in the chosen graph may displace a Library draft during backtracking.
            foreach (var mod in selected.Values)
                if (
                    mod.ProjectFolder == null
                    && available[mod.ID].FirstOrDefault()?.ProjectFolder != null
                    && !selected.Values.Any(parent =>
                        parent.Requires.Any(required =>
                            required.ID == mod.ID && required.Version == mod.Version
                        )
                    )
                )
                {
                    issue =
                        $"The selected working copy of '{mod.ID}' cannot load with this project.";
                    return false;
                }
            var conflicts = new List<ContentModIssue>();
            var resolved = ContentModLoadOrder.Resolve(selected.Values.ToArray(), conflicts, null);
            if (resolved.Count == selected.Count)
                return true;
            issue =
                conflicts.FirstOrDefault()?.Message ?? "The selected mods cannot load together.";
            return false;
        }
        ContentModRequirement requirement = pending[0];
        ContentModRequirement[] remaining = pending.Skip(1).ToArray();
        if (selected.TryGetValue(requirement.ID, out ContentModDefinition chosen))
        {
            if (requirement.MatchesRelease(chosen))
                return TrySelectWorkingRequirements(
                    remaining,
                    allPacks,
                    available,
                    selected,
                    out issue
                );
            issue = "Required mod '" + requirement.ID + "' has incompatible version requirements.";
            return false;
        }
        issue =
            "Required mod '"
            + requirement.ID
            + "'"
            + (
                string.IsNullOrEmpty(requirement.Version)
                    ? string.Empty
                    : " version '" + requirement.Version + "'"
            )
            + " is not installed.";
        foreach (
            ContentModDefinition candidate in available[requirement.ID]
                .Where(mod => requirement.MatchesRelease(mod))
        )
        {
            if (allPacks && !candidate.SupportsAllPacks)
            {
                issue =
                    $"Required mod '{candidate.ID}' version '{candidate.Version}' only supports {candidate.BasePackID} {candidate.BasePackVersion}. Choose a release that supports all game packs.";
                continue;
            }
            selected.Add(candidate.ID, candidate);
            if (
                TrySelectWorkingRequirements(
                    candidate.Requires.Concat(remaining).ToArray(),
                    allPacks,
                    available,
                    selected,
                    out issue
                )
            )
                return true;
            selected.Remove(candidate.ID);
        }
        return false;
    }

    /// <summary>
    /// Identifies the selected source of each working mod before resolving release versions.
    /// </summary>
    /// <param name="ids">Applied mod IDs in selection order.</param>
    /// <param name="folders">The corresponding project folder names, if any.</param>
    /// <param name="clients">Local presentation mods retained while loading a save.</param>
    /// <returns>Project directories keyed by native ID. Other IDs use installed releases.</returns>
    private static Dictionary<string, string> GetProjectSelections(
        IReadOnlyList<string> ids,
        IReadOnlyList<string> folders,
        IReadOnlyList<ContentModDefinition> clients
    )
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (folders is { Count: > 0 })
        {
            if (folders.Count != ids?.Count)
                throw new InvalidDataException(
                    "The selected mods and project folders do not match."
                );
            for (int index = 0; index < folders.Count; index++)
                if (!string.IsNullOrEmpty(folders[index]))
                    result.Add(ids[index], folders[index]);
        }
        if (clients != null)
            foreach (var client in clients)
                if (client.ClientOnly && client.ProjectFolder != null)
                    result.Add(client.ID, client.ProjectFolder);
        return result;
    }

    /// <summary>
    /// Selects the exact installed or retained releases in recorded order.
    /// </summary>
    /// <param name="contentRootPath">The installation whose retained versions can be used.</param>
    /// <param name="basePackID">The save's selected pack.</param>
    /// <param name="basePackVersion">The required pack version.</param>
    /// <param name="ids">The recorded mod IDs.</param>
    /// <param name="versions">The recorded mod versions.</param>
    /// <param name="installations">All compatible installations, including duplicate IDs.</param>
    /// <param name="projects">Mod IDs reserved for working folders.</param>
    /// <param name="rootsByID">Receives the roots of the exact releases selected by the save.</param>
    /// <returns>The exact recorded mod stack.</returns>
    private static IReadOnlyList<ContentModDefinition> SelectExactMods(
        string contentRootPath,
        string basePackID,
        string basePackVersion,
        IReadOnlyList<string> ids,
        IReadOnlyList<string> versions,
        IReadOnlyList<(ContentModDefinition Mod, string Root)> installations,
        IReadOnlyDictionary<string, string> projects,
        IDictionary<string, string> rootsByID
    )
    {
        ids ??= Array.Empty<string>();
        versions ??= Array.Empty<string>();
        if (ids.Count != versions.Count)
            throw new InvalidDataException("The selected mod IDs and versions do not match.");
        if (ids.Count == 0)
            return Array.Empty<ContentModDefinition>();

        var releases = GetCompatibleModReleases(
            contentRootPath,
            basePackID,
            basePackVersion,
            installations,
            projects
        );
        var selected = new List<ContentModDefinition>(ids.Count);
        var byID = releases.ToLookup(entry => entry.Mod.ID, StringComparer.Ordinal);
        for (int index = 0; index < ids.Count; index++)
        {
            string id = ids[index];
            string version = versions[index];
            var copies = byID[id].Where(entry => entry.Mod.Version == version).ToArray();
            if (copies.Length > 1)
                throw new InvalidOperationException(
                    $"The selection requires mod '{id}' version '{version}', but more than one copy was found: "
                        + string.Join(
                            ", ",
                            copies
                                .Select(copy => copy.Root)
                                .OrderBy(path => path, StringComparer.Ordinal)
                        )
                        + ". Keep one copy of that version and try again."
                );
            if (copies.Length == 0)
            {
                if (projects.TryGetValue(id, out string folder))
                    throw new ContentModNotFoundException(
                        id,
                        version,
                        $"Could not load mod '{id}' version '{version}' from Projects/{folder}. Check the working copy."
                    );
                string found = byID.Contains(id)
                    ? " Available versions: "
                        + string.Join(
                            ", ",
                            byID[id]
                                .Select(entry => entry.Mod.Version)
                                .Distinct(StringComparer.Ordinal)
                        )
                        + "."
                    : string.Empty;
                throw new ContentModNotFoundException(
                    id,
                    version,
                    $"The selection requires mod '{id}' version '{version}', which is not installed."
                        + found
                );
            }
            var entry = copies[0];
            selected.Add(entry.Mod);
            rootsByID[id] = Path.Combine(entry.Root, _modContentDirectoryName);
        }
        return selected;
    }

    /// <summary>
    /// Finds compatible installed and retained releases without enabling archived mods.
    /// </summary>
    /// <param name="contentRootPath">The installation containing retained packages.</param>
    /// <param name="basePackID">The selected base pack.</param>
    /// <param name="basePackVersion">The selected base pack release.</param>
    /// <param name="installations">The compatible top-level installations.</param>
    /// <param name="projects">Reserved working folders, or null when authoring may require other releases.</param>
    /// <returns>The compatible releases and their package roots.</returns>
    private static IReadOnlyList<(ContentModDefinition Mod, string Root)> GetCompatibleModReleases(
        string contentRootPath,
        string basePackID,
        string basePackVersion,
        IReadOnlyList<(ContentModDefinition Mod, string Root)> installations,
        IReadOnlyDictionary<string, string> projects
    )
    {
        var releases = new List<(ContentModDefinition Mod, string Root)>(installations);
        var knownReleases = installations
            .Select(entry => (entry.Mod.ID, entry.Mod.Version))
            .ToHashSet();
        var archived = GetArchivedPackageFolders(contentRootPath)
            .Select(path => (Path: path, Managed: false))
            .Concat(
                ContentInstallationRegistry
                    .GetRetainedReleaseFolders(contentRootPath)
                    .Select(path => (Path: path, Managed: true))
            );
        foreach (var (folder, managed) in archived)
        {
            if (!ContentPackageManifest.Exists(folder))
                continue;
            try
            {
                string path = ContentPackageManifest.Find(folder, ContentPackageType.Mod);
                if (ContentPackageManifest.ReadType(path) == ContentPackageType.GamePack)
                    continue;
                ContentModDefinition mod = ReadModDefinition(path);
                ValidateDefinition(mod);
                if (
                    projects?.ContainsKey(mod.ID) != true
                    && mod.SupportsPack(basePackID, basePackVersion)
                )
                {
                    bool newRelease = knownReleases.Add((mod.ID, mod.Version));
                    if (!managed || newRelease)
                        releases.Add((mod, folder));
                }
            }
            catch (Exception exception) when (IsInvalidModDefinitionException(exception))
            {
                GameLogger.Warning($"Skipping retained mod at '{folder}': {exception.Message}");
            }
        }
        return releases;
    }

    /// <summary>
    /// Enumerates the union of files beneath an address, with later layers replacing earlier files.
    /// </summary>
    /// <param name="directoryAddress">The application- or pack-scoped directory address.</param>
    /// <returns>The layered logical file addresses beneath the directory.</returns>
    public IEnumerable<string> EnumerateFileAddresses(string directoryAddress)
    {
        string normalizedAddress = NormalizeAddress(directoryAddress).TrimEnd('/');
        return DirectoryLayers(normalizedAddress)
            .SelectMany(layer => LayerFiles(layer.Path, layer.AudioOnly))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(relative => relative, StringComparer.Ordinal)
            .Select(relative => normalizedAddress + "/" + relative)
            .ToArray();
    }

    /// <summary>
    /// Checks whether a logical directory exists in a layer visible to this scope.
    /// </summary>
    /// <param name="directoryAddress">The application- or pack-scoped directory address.</param>
    /// <returns>Whether a directory or a pack-provided application recording exists.</returns>
    public bool DirectoryExists(string directoryAddress) =>
        DirectoryLayers(NormalizeAddress(directoryAddress).TrimEnd('/'))
            .Any(layer =>
                layer.AudioOnly ? LayerFiles(layer.Path, true).Any() : Directory.Exists(layer.Path)
            );

    /// <summary>
    /// Includes mod directories and applies the same scope restrictions as individual file lookup.
    /// </summary>
    /// <param name="address">The normalized directory address.</param>
    /// <returns>Each directory and whether only recordings are visible there.</returns>
    private IEnumerable<(string Path, bool AudioOnly)> DirectoryLayers(string address)
    {
        foreach (string root in modContentRoots)
            yield return (ResolveModPath(root, address), false);
        foreach ((string Path, bool AudioOnly) layer in BaseLayers(address))
            yield return layer;
    }

    /// <summary>
    /// Enumerates files a content layer can supply for the requested directory.
    /// </summary>
    /// <param name="directory">The physical layer directory.</param>
    /// <param name="audioOnly">Whether the layer can only supply recordings.</param>
    /// <returns>Relative addresses under the directory.</returns>
    private static IEnumerable<string> LayerFiles(string directory, bool audioOnly)
    {
        if (!Directory.Exists(directory))
            yield break;
        foreach (
            string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
        )
            if (!audioOnly || IsAudioExtension(Path.GetExtension(file)))
                yield return Path.GetRelativePath(directory, file).Replace('\\', '/');
    }

    /// <summary>
    /// Probes a single content layer, preferring an exact filename.
    /// </summary>
    /// <param name="candidate">The scoped file path in this layer.</param>
    /// <param name="extensions">The allowed suffixes in playback order.</param>
    /// <param name="exists">An optional file probe for a proposed change.</param>
    /// <returns>The first existing file, or null when the layer has no match.</returns>
    private static string FindFile(
        string candidate,
        IEnumerable<string> extensions,
        Func<string, bool> exists = null
    )
    {
        if (exists?.Invoke(candidate) ?? File.Exists(candidate))
            return candidate;
        foreach (string extension in extensions)
        {
            string path = candidate + extension;
            if (exists?.Invoke(path) ?? File.Exists(path))
                return path;
        }
        return null;
    }

    /// <summary>
    /// Identifies recordings that the audio loader can play from a pack or mod layer.
    /// </summary>
    /// <param name="extension">The file extension including its leading dot.</param>
    /// <returns>Whether this is a supported recording format.</returns>
    public static bool IsAudioExtension(string extension) =>
        extension?.ToLowerInvariant() is ".wav" or ".ogg" or ".mp3";

    /// <summary>
    /// Resolves a normalized address through the application root or selected pack inheritance chain.
    /// </summary>
    /// <param name="normalizedAddress">The normalized scoped content address.</param>
    /// <param name="extensions">The optional media suffixes being probed.</param>
    /// <returns>Candidate files in descending layer priority.</returns>
    private IEnumerable<string> ResolveBasePaths(
        string normalizedAddress,
        string[] extensions = null
    )
    {
        bool audio =
            IsAudioExtension(Path.GetExtension(normalizedAddress))
            || !Path.HasExtension(normalizedAddress)
                && extensions is { Length: > 0 }
                && extensions.All(IsAudioExtension);
        foreach ((string Path, bool AudioOnly) layer in BaseLayers(normalizedAddress))
            if (!layer.AudioOnly || audio)
                yield return layer.Path;
    }

    /// <summary>
    /// Maps each base layer to its visible scope. Packs can supply application audio only.
    /// </summary>
    /// <param name="address">The normalized scoped file or directory address.</param>
    /// <returns>Physical paths in descending priority and the media restriction of each layer.</returns>
    private IEnumerable<(string Path, bool AudioOnly)> BaseLayers(string address)
    {
        bool application =
            address == _applicationScopeName
            || address.StartsWith(_applicationAddressPrefix, StringComparison.Ordinal);
        string installed = Path.Combine(ContentRootPath, _applicationScopeName);
        foreach (string root in packRoots)
            yield return (
                application
                    ? ResolveModPath(root, address)
                    : ResolveScopedPath(installed, root, address),
                application
            );
        if (application)
            yield return (ResolveScopedPath(installed, PackRootPath, address), false);
    }

    /// <summary>
    /// Resolves a normalized address beneath one mod content root.
    /// </summary>
    /// <param name="modContentRoot">The absolute mod content root.</param>
    /// <param name="normalizedAddress">The normalized scoped content address.</param>
    /// <returns>The corresponding absolute mod path.</returns>
    private static string ResolveModPath(string modContentRoot, string normalizedAddress)
    {
        return ResolveScopedPath(
            Path.Combine(modContentRoot, _applicationScopeName),
            Path.Combine(modContentRoot, _packScopeName),
            normalizedAddress
        );
    }

    /// <summary>
    /// Maps a logical application- or pack-scoped address to its filesystem root.
    /// </summary>
    /// <param name="applicationRootPath">The absolute application content root.</param>
    /// <param name="packRootPath">The absolute pack content root.</param>
    /// <param name="normalizedAddress">The normalized scoped content address.</param>
    /// <returns>The resolved absolute path within the selected scope.</returns>
    private static string ResolveScopedPath(
        string applicationRootPath,
        string packRootPath,
        string normalizedAddress
    )
    {
        if (string.Equals(normalizedAddress, _applicationScopeName, StringComparison.Ordinal))
            return Path.GetFullPath(applicationRootPath);
        if (string.Equals(normalizedAddress, _packScopeName, StringComparison.Ordinal))
            return Path.GetFullPath(packRootPath);
        if (normalizedAddress.StartsWith(_applicationAddressPrefix, StringComparison.Ordinal))
        {
            return ResolveWithinRoot(
                applicationRootPath,
                normalizedAddress[_applicationAddressPrefix.Length..]
            );
        }
        if (normalizedAddress.StartsWith(_packAddressPrefix, StringComparison.Ordinal))
        {
            return ResolveWithinRoot(packRootPath, normalizedAddress[_packAddressPrefix.Length..]);
        }

        throw new ArgumentException(
            $"Content addresses must begin with '{_applicationAddressPrefix}' or '{_packAddressPrefix}'.",
            nameof(normalizedAddress)
        );
    }

    /// <summary>
    /// Normalizes separators and validates a logical content address.
    /// </summary>
    /// <param name="address">The logical content address.</param>
    /// <returns>The normalized scoped address.</returns>
    private static string NormalizeAddress(string address)
    {
        string normalized = address?.Trim().Replace('\\', '/');
        if (
            string.IsNullOrEmpty(normalized)
            || Path.IsPathRooted(normalized)
            || normalized.StartsWith("/", StringComparison.Ordinal)
        )
            throw new ArgumentException("A relative content address is required.", nameof(address));
        if (
            !normalized.StartsWith(_applicationAddressPrefix, StringComparison.Ordinal)
            && !normalized.StartsWith(_packAddressPrefix, StringComparison.Ordinal)
        )
            throw new ArgumentException("A scoped content address is required.", nameof(address));
        return normalized;
    }

    /// <summary>
    /// Resolves a relative path while preventing traversal outside its content root.
    /// </summary>
    /// <param name="rootPath">The absolute allowed content root.</param>
    /// <param name="relativePath">The relative content path.</param>
    /// <returns>The resolved absolute path within the root.</returns>
    public static string ResolveWithinRoot(string rootPath, string relativePath)
    {
        string absoluteRoot = Path.GetFullPath(rootPath);
        string nativeRelativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathFullyQualified(nativeRelativePath))
            throw new ArgumentException("A relative content path is required.");

        string candidatePath = Path.GetFullPath(nativeRelativePath, absoluteRoot);
        string relativeToRoot = Path.GetRelativePath(absoluteRoot, candidatePath);
        if (
            relativeToRoot == ".."
            || relativeToRoot.StartsWith(
                ".." + Path.DirectorySeparatorChar,
                StringComparison.Ordinal
            )
            || Path.IsPathFullyQualified(relativeToRoot)
        )
            throw new ArgumentException("Content paths cannot leave their content root.");
        return candidatePath;
    }

    /// <summary>
    /// Deserializes one mod definition from disk.
    /// </summary>
    /// <param name="definitionPath">The absolute mod-definition path.</param>
    /// <returns>The deserialized definition.</returns>
    public static ContentModDefinition ReadModDefinition(string definitionPath)
    {
        using XmlReader reader = XmlReader.Create(definitionPath);
        var document = new XmlDocument();
        document.Load(reader);
        return ReadModDefinition(document);
    }

    /// <summary>
    /// Reads and validates an authored or proposed mod manifest.
    /// </summary>
    /// <param name="document">The manifest XML, with either supported root.</param>
    /// <returns>The parsed mod definition.</returns>
    public static ContentModDefinition ReadModDefinition(XmlDocument document)
    {
        XmlElement root = document.DocumentElement;
        if (
            ContentPackageManifest.ReadType(root.Name, root.GetAttribute("Type"))
            != ContentPackageType.Mod
        )
            throw new InvalidDataException("The package manifest must declare Type=\"Mod\".");
        GameSerializer serializer = new(
            typeof(ContentModDefinition),
            new GameSerializerSettings { RootName = root.Name }
        );
        return serializer.Deserialize(document) as ContentModDefinition
            ?? throw new InvalidDataException("Failed to deserialize content mod.");
    }

    /// <summary>
    /// Validates the required identity fields of one compatible mod definition.
    /// </summary>
    /// <param name="definition">The definition to validate.</param>
    private static void ValidateDefinition(ContentModDefinition definition)
    {
        ValidateRequiredDefinitionField(definition.ID, nameof(definition.ID));
        ValidateRequiredDefinitionField(definition.Version, nameof(definition.Version));
        ValidateRequiredDefinitionField(definition.DisplayName, nameof(definition.DisplayName));
        if (!definition.SupportsAllPacks)
        {
            ValidateRequiredDefinitionField(definition.BasePackID, nameof(definition.BasePackID));
            ValidateRequiredDefinitionField(
                definition.BasePackVersion,
                nameof(definition.BasePackVersion)
            );
        }
        if (definition.ClientOnly && definition.ExtendsPack)
            throw new InvalidDataException("Client-only mods cannot enable ExtendsPack.");
        foreach (ContentModRequirement requirement in definition.Requires)
            ValidateRequiredDefinitionField(requirement?.ID, "Requires/Mod/ID");
        foreach (
            string id in definition
                .LoadAfter.Concat(definition.LoadBefore)
                .Concat(definition.IncompatibleWith)
        )
            ValidateRequiredDefinitionField(id, "ModID");
    }

    /// <summary>
    /// Validates one required content-mod definition field.
    /// </summary>
    /// <param name="value">The deserialized field value.</param>
    /// <param name="fieldName">The XML element name.</param>
    private static void ValidateRequiredDefinitionField(string value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException(
                $"Content mod definition is missing required field '{fieldName}'."
            );
    }

    /// <summary>
    /// Determines whether a definition failure is isolated to mod-authored data or its file.
    /// </summary>
    /// <param name="exception">The failure raised while reading one definition.</param>
    /// <returns><see langword="true"/> when discovery can safely skip the definition.</returns>
    internal static bool IsInvalidModDefinitionException(Exception exception)
    {
        return exception
            is InvalidDataException
                or IOException
                or UnauthorizedAccessException
                or InvalidOperationException
                or XmlException
                or FormatException;
    }
}
