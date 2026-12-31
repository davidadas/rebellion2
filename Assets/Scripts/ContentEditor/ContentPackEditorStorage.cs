using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Rebellion.Util.IO;
using Rebellion.Util.Serialization;

/// <summary>
/// Persists authored pack documents and imported files without owning editing or presentation state.
/// </summary>
public static class ContentPackEditorStorage
{
    private const string _defaultGameConfigAddress = "Pack/Shared/Data/game-config.xml";
    internal const string InitialScenarioFile = "initial-scenario.xml";
    private const string _packDefinitionAddress = "Pack/pack.xml";

    /// <summary>
    /// Deletes a confirmed working project after verifying the folder and its ownership.
    /// </summary>
    /// <param name="contentRoot">The editor's installed content root.</param>
    /// <param name="selected">The project shown when the user requested deletion.</param>
    /// <param name="store">The inventory of files owned by downloaded packages.</param>
    /// <param name="openProject">The project still open in the editor, if any.</param>
    /// <returns>The native content definition removed with the project.</returns>
    internal static InstalledModContent DeleteLocalProject(
        string contentRoot,
        ContentEditorLocalProject selected,
        ModPackageStore store,
        ContentPackEditorProject openProject
    )
    {
        var (target, removed) = ValidateLocalProjectRemoval(
            contentRoot,
            selected.Folder,
            store,
            openProject
        );
        selected.VerifyDeletionTarget();
        Directory.Delete(target, recursive: true);
        return removed;
    }

    /// <summary>
    /// Checks the same deletion constraints before closing a project and immediately before removal.
    /// </summary>
    /// <param name="contentRoot">The installed content directory.</param>
    /// <param name="folder">The exact folder selected for deletion.</param>
    /// <param name="store">The installed content inventory.</param>
    /// <param name="openProject">The project that will remain open after deletion.</param>
    /// <returns>The verified directory and the content it owns.</returns>
    internal static (string Target, InstalledModContent Removed) ValidateLocalProjectRemoval(
        string contentRoot,
        string folder,
        ModPackageStore store,
        ContentPackEditorProject openProject
    )
    {
        string fullPath = Path.GetFullPath(folder);
        string target = ContentEditorPaths.Resolve(fullPath);
        string modsRoot = ContentFileResolver.ResolveModsRootPath(contentRoot);
        StringComparison comparison =
            Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
        ContentEditorPaths.VerifyWritableLocation(contentRoot, target);
        if (
            !string.Equals(
                fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                comparison
            )
            || ContentEditorPaths.Contains(target, contentRoot)
            || ContentEditorPaths.Contains(target, modsRoot)
            || ContentEditorPaths.Contains(
                target,
                ContentFileResolver.ResolveProjectsRootPath(contentRoot)
            )
        )
            throw new IOException("Choose a local project folder without a filesystem link.");

        _ = ContentPackageManifest.Find(target, ContentPackageType.GamePack);
        if (
            store
                .GetManagedDirectories()
                .Any(directory =>
                    ContentEditorPaths.Contains(directory, target)
                    || ContentEditorPaths.Contains(target, directory)
                )
        )
            throw new IOException(
                "This folder is owned by an installed package. Remove it from the package manager."
            );

        if (
            openProject != null
            && (
                ContentEditorPaths.Contains(target, openProject.ProjectRootPath)
                || openProject.UsesDependencyFolder(target)
            )
        )
            throw new IOException($"Close {openProject.DisplayName} before deleting this folder.");
        InstalledModContent removed = store.ValidateLocalProjectRemoval(
            target,
            openProject?.GetProtectedContentIDs() ?? Array.Empty<string>(),
            UserSettingsManager.CreateModRemovalCheck(contentRoot)
        );

        ContentEditorPaths.VisitProjectFiles(target, !removed.IsPack);
        return (target, removed);
    }

    /// <summary>
    /// Updates one mod rule and prepares the reloaded project against its proposed dependencies.
    /// </summary>
    /// <param name="project">The current working mod.</param>
    /// <param name="rule">The rule being changed.</param>
    /// <param name="ids">The selected mod IDs.</param>
    /// <returns>A replacement project loaded with the verified dependency configuration.</returns>
    internal static ContentPackEditorProject SaveModRule(
        ContentPackEditorProject project,
        ContentEditorModRule rule,
        IEnumerable<string> ids
    )
    {
        return UpdateModManifest(
            project,
            project.Definition,
            root =>
            {
                XElement existing = root.Element(rule.ToString());
                XElement updated = new(
                    rule.ToString(),
                    ids.Select(id =>
                        rule == ContentEditorModRule.Requires
                            ? existing
                                ?.Elements("Mod")
                                .FirstOrDefault(item => (string)item.Element("ID") == id)
                                ?? new XElement("Mod", new XElement("ID", id))
                            : new XElement("ModID", id)
                    )
                );
                existing?.Remove();
                if (updated.HasElements)
                    root.Add(updated);
            }
        );
    }

    /// <summary>
    /// Reopens a different preview without changing a universal mod's published requirements.
    /// Changes to compatibility use the same locked manifest update as dependency edits.
    /// </summary>
    /// <param name="project">The mod being edited.</param>
    /// <param name="preview">The game pack to display in the editor.</param>
    /// <param name="clientOnly">Whether the mod affects only local visuals and audio.</param>
    /// <param name="allPacks">Whether the preview leaves the mod compatible with every pack.</param>
    /// <returns>The project opened against the selected preview.</returns>
    internal static ContentPackEditorProject SaveModCompatibility(
        ContentPackEditorProject project,
        ContentPackDefinition preview,
        bool clientOnly,
        bool allPacks
    )
    {
        if (allPacks && !clientOnly)
            throw new InvalidOperationException("Gameplay mods require a game pack.");
        if (
            project.Mod.ClientOnly == clientOnly
            && (
                allPacks
                    ? project.Mod.SupportsAllPacks
                    : project.Mod.BasePackID == preview.ID
                        && project.Mod.BasePackVersion == preview.Version
            )
        )
            return OpenFolder(
                project.ContentRootPath,
                project.ProjectRootPath,
                preview,
                project.GetDependencies(preview)
            );

        return UpdateModManifest(
            project,
            preview,
            root =>
            {
                if (clientOnly && !project.Mod.ClientOnly)
                    new ContentEditorCodeProject(project).ValidateVisualConversion();

                root.SetElementValue("BasePackID", allPacks ? null : preview.ID);
                root.SetElementValue("BasePackVersion", allPacks ? null : preview.Version);
                root.SetElementValue("ClientOnly", clientOnly ? true : null);
                root.SetElementValue("ExtendsPack", clientOnly ? null : true);
            }
        );
    }

    /// <summary>
    /// Validates and opens the proposed mod before committing its manifest.
    /// </summary>
    /// <param name="project">The open mod project.</param>
    /// <param name="preview">The pack used to resolve inherited content.</param>
    /// <param name="edit">The change to apply to the current manifest.</param>
    /// <returns>The replacement project after validating the edit.</returns>
    private static ContentPackEditorProject UpdateModManifest(
        ContentPackEditorProject project,
        ContentPackDefinition preview,
        Action<XElement> edit
    )
    {
        string path = ContentPackageManifest.Find(project.ProjectRootPath, ContentPackageType.Mod);
        ContentEditorPaths.VerifyWritableLocation(project.ContentRootPath, path);
        if (!ContentEditorPaths.Contains(project.ProjectRootPath, path))
            throw new IOException("The package manifest resolves outside its project folder.");

        ContentPackEditorProject replacement = null;
        try
        {
            AtomicTextFile.UpdateIfReady(
                path,
                () =>
                {
                    byte[] original = File.ReadAllBytes(path);
                    using var reader = new StreamReader(new MemoryStream(original));
                    XElement root = XElement.Parse(reader.ReadToEnd());
                    if (!XNode.DeepEquals(root, XElement.Parse(project.ModManifest.SavedText)))
                        throw new IOException(
                            "The mod manifest changed on disk. Reopen the project before editing its settings."
                        );
                    edit(root);
                    string proposed = root.ToString();
                    var source = new XmlDocument();
                    source.LoadXml(proposed);
                    ContentModDefinition mod = ContentFileResolver.ReadValidatedMod(source);
                    string contradictory = mod.LoadBefore.FirstOrDefault(id =>
                        mod.LoadAfter.Contains(id)
                        || mod.Requires.Any(requirement => requirement.ID == id)
                    );
                    if (contradictory != null)
                        throw new InvalidDataException(
                            $"This mod cannot load both before and after {contradictory}."
                        );
                    ContentFileResolver resolver = ContentPackLoader.CreateModFolderResolver(
                        project.ContentRootPath,
                        project.ProjectRootPath,
                        mod,
                        preview.ID,
                        preview.Version,
                        selectProjects: UserSettingsManager
                            .ReadContentSelection()
                            .GetSelectedProjects,
                        dependencies: project.GetDependencies(preview)
                    );
                    if (mod.ClientOnly)
                        resolver.ValidateClientOnlyContent(
                            ContentPackLoader.ReadThemePaths(resolver, preview)
                        );
                    ContentPackDefinition definition = ContentPackLoader.ReadModPackDefinition(
                        resolver
                    );
                    replacement = new ContentPackEditorProject(
                        resolver,
                        definition,
                        CreateDocuments(resolver, definition, project.PackRootPath),
                        project.ProjectRootPath,
                        mod,
                        new ContentPackEditorDocument(
                            ContentPackageManifest.FileName,
                            path,
                            path,
                            proposed
                        )
                    );
                    if (
                        mod.SupportsAllPacks
                        || (
                            project.Mod.BasePackID == mod.BasePackID
                            && project.Mod.BasePackVersion == mod.BasePackVersion
                        )
                    )
                        return proposed;
                    PublishCompatibility(project, mod, path, original, proposed);
                    return null;
                }
            );
            return replacement;
        }
        catch
        {
            replacement?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Updates Library selections only for a directly playable copy. The manifest lock remains
    /// held until settings are published so a failed settings write can restore the prior manifest.
    /// </summary>
    /// <param name="project">The open mod before changing its supported game packs.</param>
    /// <param name="revised">The validated replacement definition.</param>
    /// <param name="path">The locked manifest path.</param>
    /// <param name="original">The previous manifest bytes, including any encoding marker.</param>
    /// <param name="proposed">The verified manifest text.</param>
    private static void PublishCompatibility(
        ContentPackEditorProject project,
        ContentModDefinition revised,
        string path,
        byte[] original,
        string proposed
    )
    {
        string root = project.ContentRootPath;
        string folder = ContentEditorPaths.Resolve(project.ProjectRootPath);
        string parent = Path.GetDirectoryName(folder);
        bool development =
            parent == ContentEditorPaths.Resolve(ContentFileResolver.ResolveProjectsRootPath(root));
        if (
            !development
            && parent != ContentEditorPaths.Resolve(ContentFileResolver.ResolveModsRootPath(root))
        )
        {
            AtomicTextFile.WriteAllText(path, proposed);
            return;
        }
        var source = new InstalledModContent
        {
            ID = project.Mod.ID,
            DisplayName = project.Mod.DisplayName,
            Version = project.Mod.Version,
            ProjectRoot = development ? folder : null,
            BasePackID = project.Mod.BasePackID,
            BasePackVersion = project.Mod.BasePackVersion,
        };
        bool published = false;
        try
        {
            UserSettingsManager.UpdateModCompatibility(
                root,
                source,
                revised,
                () =>
                {
                    AtomicTextFile.WriteAllText(path, proposed);
                    published = true;
                }
            );
        }
        catch
        {
            if (published)
                WriteBytesAtomically(path, original);
            throw;
        }
    }

    /// <summary>
    /// Opens one installed pack through its inheritance chain.
    /// </summary>
    /// <param name="contentRootPath">The external Content directory.</param>
    /// <param name="packID">The pack identifier to open.</param>
    /// <returns>The editable project.</returns>
    public static ContentPackEditorProject Open(string contentRootPath, string packID)
    {
        ContentFileResolver resolver = ContentPackLoader.CreatePackResolver(
            contentRootPath,
            packID
        );
        ContentPackDefinition definition =
            ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                Path.Combine(resolver.PackRootPath, "pack.xml")
            );
        return new ContentPackEditorProject(
            resolver,
            definition,
            CreateDocuments(resolver, definition)
        );
    }

    /// <summary>
    /// Opens an authored pack folder while resolving inherited assets from installed content.
    /// </summary>
    /// <param name="contentRootPath">The installed application Content directory.</param>
    /// <param name="packRootPath">The authored directory containing pack.xml.</param>
    /// <param name="preview">The working game pack for an all-packs mod.</param>
    /// <returns>The editable project.</returns>
    public static ContentPackEditorProject OpenFolder(
        string contentRootPath,
        string packRootPath,
        ContentPackDefinition preview = null
    ) => OpenFolder(contentRootPath, packRootPath, preview, null);

    /// <summary>
    /// Reopens staged files with the working copies used by the open editor, even if the Library changed.
    /// </summary>
    /// <param name="project">Source of the preview pack and resolved dependency folders.</param>
    /// <param name="staging">The staged project directory.</param>
    /// <returns>The isolated snapshot for validation, publishing or play.</returns>
    internal static ContentPackEditorProject OpenSnapshot(
        ContentPackEditorProject project,
        string staging
    ) => OpenFolder(project.ContentRootPath, staging, project.Definition, project.Dependencies);

    /// <summary>
    /// Resolves dependencies from the Library on first open or from a captured selection for a snapshot.
    /// </summary>
    /// <param name="contentRootPath">Installed content directory.</param>
    /// <param name="packRootPath">Authored or staged project directory.</param>
    /// <param name="preview">Preview pack for a universal mod.</param>
    /// <param name="dependencies">Captured versions and sources, or null when opening a new session.</param>
    /// <returns>The editable project.</returns>
    private static ContentPackEditorProject OpenFolder(
        string contentRootPath,
        string packRootPath,
        ContentPackDefinition preview,
        ContentModBindings dependencies
    )
    {
        ContentEditorPaths.VerifyWritableLocation(contentRootPath, packRootPath);
        string manifest = ContentPackageManifest.Find(packRootPath, ContentPackageType.GamePack);
        if (ContentPackageManifest.ReadType(manifest) == ContentPackageType.Mod)
        {
            string path = ContentPackageManifest.Find(packRootPath, ContentPackageType.Mod);
            if (!ContentEditorPaths.Contains(packRootPath, path))
                throw new IOException("The package manifest resolves outside its project folder.");
            var modManifest = new ContentPackEditorDocument(
                ContentPackageManifest.FileName,
                path,
                path,
                File.ReadAllText(path)
            );
            ContentModDefinition mod = modManifest.ReadModDefinition();
            ContentFileResolver modResolver = ContentPackLoader.CreateModFolderResolver(
                contentRootPath,
                packRootPath,
                mod,
                preview?.ID,
                preview?.Version,
                selectProjects: dependencies == null
                    ? (id, version) =>
                        UserSettingsManager.ReadContentSelection().GetSelectedProjects(id, version)
                    : null,
                dependencies: dependencies
            );
            ContentPackDefinition effective = ContentPackLoader.ReadModPackDefinition(modResolver);
            string writablePack = Path.Combine(packRootPath, "Content", "Pack");
            ContentEditorPaths.VerifyWritableLocation(contentRootPath, writablePack);
            if (!ContentEditorPaths.Contains(packRootPath, writablePack))
                throw new IOException("The mod's content resolves outside its project folder.");
            return new ContentPackEditorProject(
                modResolver,
                effective,
                CreateDocuments(modResolver, effective, writablePack),
                packRootPath,
                mod,
                modManifest
            );
        }
        ContentPackDefinition definition =
            ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(manifest);
        ContentFileResolver resolver = ContentPackLoader.CreateFolderResolver(
            contentRootPath,
            packRootPath,
            definition
        );
        return new ContentPackEditorProject(
            resolver,
            definition,
            CreateDocuments(resolver, definition)
        );
    }

    /// <summary>
    /// Records the author's classification without changing the rest of the manifest.
    /// </summary>
    /// <param name="contentRootPath">The installed content used to guard writable paths.</param>
    /// <param name="folder">The working project folder.</param>
    /// <param name="type">The role chosen by the author.</param>
    internal static void SetPackageType(
        string contentRootPath,
        string folder,
        ContentPackageType type
    )
    {
        string path = ContentPackageManifest.Find(folder);
        ContentEditorPaths.VerifyWritableLocation(contentRootPath, folder);
        ContentEditorPaths.VerifyWritableLocation(contentRootPath, path);
        if (!ContentEditorPaths.Contains(folder, path))
            throw new IOException("The package manifest resolves outside its project folder.");
        AtomicTextFile.UpdateAllText(
            path,
            () =>
            {
                if (ContentPackageManifest.ReadType(path) != ContentPackageType.Unknown)
                    throw new InvalidOperationException(
                        "The project type has already been set. Reopen the project."
                    );
                XDocument manifest = XDocument.Parse(
                    AtomicTextFile.ReadAllText(path),
                    LoadOptions.PreserveWhitespace
                );
                ContentPackageManifest.SetType(manifest.Root, type);
                return manifest.ToString(SaveOptions.DisableFormatting);
            }
        );
    }

    /// <summary>
    /// Creates a game pack in its default working directory.
    /// </summary>
    /// <param name="contentRootPath">The external Content directory.</param>
    /// <param name="basePackID">The installed base-pack identifier, or null for an independent draft.</param>
    /// <param name="packID">The new stable pack identifier.</param>
    /// <param name="displayName">The new user-facing name.</param>
    /// <param name="version">The initial pack version.</param>
    /// <returns>The newly created editable project.</returns>
    public static ContentPackEditorProject Create(
        string contentRootPath,
        string basePackID,
        string packID,
        string displayName,
        string version
    )
    {
        ValidateIdentity(packID, displayName, version);
        return CreateInFolder(
            contentRootPath,
            basePackID,
            Path.Combine(
                basePackID == null
                    ? ContentFileResolver.ResolveProjectsRootPath(contentRootPath)
                    : ContentFileResolver.ResolveModsRootPath(contentRootPath),
                packID
            ),
            packID,
            displayName,
            version
        );
    }

    /// <summary>
    /// Creates an independent or inherited project without modifying installed content.
    /// </summary>
    /// <param name="contentRootPath">The installed Content directory.</param>
    /// <param name="basePackID">The installed pack to inherit, or null for an independent game pack.</param>
    /// <param name="packRootPath">The new working folder.</param>
    /// <param name="packID">The new stable identifier.</param>
    /// <param name="displayName">The new display name.</param>
    /// <param name="version">The initial version.</param>
    /// <param name="asMod">Whether to create a stackable mod.</param>
    /// <param name="basePackVersion">The exact installed base release, or null to select the newest.</param>
    /// <param name="clientOnly">Creates a visuals and audio mod.</param>
    /// <param name="allPacks">Uses the selected pack only for previewing the mod.</param>
    /// <returns>The newly opened project.</returns>
    public static ContentPackEditorProject CreateInFolder(
        string contentRootPath,
        string basePackID,
        string packRootPath,
        string packID,
        string displayName,
        string version,
        bool asMod = false,
        string basePackVersion = null,
        bool clientOnly = false,
        bool allPacks = false
    )
    {
        if (allPacks && !clientOnly || clientOnly && !asMod)
            throw new ArgumentException("Only visuals and audio mods can support all packs.");
        ValidateIdentity(packID, displayName, version);
        if (basePackID == null && (asMod || basePackVersion != null))
            throw new ArgumentException("Select a game pack for this project.", nameof(basePackID));

        ContentEditorPaths.VerifyProjectLocation(contentRootPath, packRootPath);
        string packRoot = Path.GetFullPath(packRootPath);
        bool directoryExisted = Directory.Exists(packRoot);
        if (
            File.Exists(packRoot)
            || directoryExisted && Directory.EnumerateFileSystemEntries(packRoot).Any()
        )
            throw new IOException("Choose a new or empty project folder.");
        if (
            ContentPackLoader
                .DiscoverPacks(contentRootPath)
                .Any(pack => string.Equals(pack.ID, packID, StringComparison.Ordinal))
        )
            throw new InvalidDataException($"A game pack already declares ID '{packID}'.");

        ContentPackDefinition baseDefinition = null;
        string[] themePaths = null;
        List<ContentPackDependency> parents = null;
        if (basePackID != null)
        {
            ContentFileResolver baseResolver = ContentPackLoader.CreatePackResolver(
                contentRootPath,
                basePackID,
                basePackVersion
            );
            foreach (string inheritedRoot in baseResolver.PackRootPaths)
            {
                if (ContentEditorPaths.Contains(inheritedRoot, packRoot))
                    throw new IOException("Choose a working folder outside the base game pack.");
            }
            baseDefinition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                Path.Combine(baseResolver.PackRootPath, "pack.xml")
            );
            if (!asMod && basePackVersion != null)
                parents = ContentPackLoader.DescribePackRoots(baseResolver.PackRootPaths).ToList();
            themePaths = ContentPackLoader.ReadThemePaths(baseResolver, baseDefinition).ToArray();
            ValidateNeutralTheme(
                themePaths.Select(path => ContentXmlOverrides.Load(baseResolver, "Pack/" + path))
            );
        }

        var createdFiles = new List<string>();
        string draftDirectory = null;
        string manifestPath = Path.Combine(packRoot, ContentPackageManifest.FileName);
        try
        {
            Directory.CreateDirectory(packRoot);
            if (asMod)
            {
                using FileStream output = new FileStream(manifestPath, FileMode.CreateNew);
                createdFiles.Add(manifestPath);
                using StringWriter xml = new StringWriter();
                new GameSerializer(typeof(ContentModDefinition)).Serialize(
                    xml,
                    ContentModDefinition.Create(
                        packID.Trim(),
                        version.Trim(),
                        displayName.Trim(),
                        allPacks ? null : baseDefinition,
                        clientOnly
                    )
                );
                XElement manifest = XElement.Parse(xml.ToString());
                ContentPackageManifest.SetType(manifest, ContentPackageType.Mod);
                manifest.Save(output);
            }
            else
            {
                ContentDefinitionSerializer.Serialize(
                    manifestPath,
                    baseDefinition == null
                        ? CreateIndependentPack(
                            packRoot,
                            packID.Trim(),
                            displayName.Trim(),
                            version.Trim(),
                            createdFiles
                        )
                        : CloneDefinition(
                            baseDefinition,
                            packID.Trim(),
                            displayName.Trim(),
                            version.Trim(),
                            parents,
                            themePaths
                        ),
                    usePackageManifest: true
                );
                createdFiles.Add(manifestPath);
            }
            if (baseDefinition == null)
            {
                draftDirectory = Path.Combine(packRoot, ContentEditorAssetChange.EditorDirectory);
                Directory.CreateDirectory(draftDirectory);
                string initial = Path.Combine(draftDirectory, InitialScenarioFile);
                using var output = new FileStream(initial, FileMode.CreateNew);
                createdFiles.Add(initial);
                new XElement("InitialScenario", packID.Trim()).Save(output);
            }
            return OpenFolder(contentRootPath, packRoot, baseDefinition);
        }
        catch
        {
            foreach (string path in createdFiles)
                File.Delete(path);
            if (
                draftDirectory != null
                && Directory.Exists(draftDirectory)
                && !Directory.EnumerateFileSystemEntries(draftDirectory).Any()
            )
                Directory.Delete(draftDirectory);
            if (
                !directoryExisted
                && Directory.Exists(packRoot)
                && !Directory.EnumerateFileSystemEntries(packRoot).Any()
            )
                Directory.Delete(packRoot);
            throw;
        }
    }

    /// <summary>
    /// Creates editable catalogs and an unconfigured scenario without importing gameplay or assets.
    /// </summary>
    /// <param name="folder">The verified empty project directory.</param>
    /// <param name="id">The independent pack identifier.</param>
    /// <param name="name">The pack and initial scenario display name.</param>
    /// <param name="version">The initial release version.</param>
    /// <param name="createdFiles">Files owned by this creation attempt for rollback.</param>
    /// <returns>The manifest referencing the new local documents.</returns>
    private static ContentPackDefinition CreateIndependentPack(
        string folder,
        string id,
        string name,
        string version,
        ICollection<string> createdFiles
    )
    {
        // Track each new file for rollback as soon as the exclusive create succeeds.
        string Write(string path, XElement root)
        {
            string file = Path.Combine(folder, path);
            using var output = new FileStream(file, FileMode.CreateNew);
            createdFiles.Add(file);
            root.Save(output);
            return path;
        }

        string theme = Write(
            "neutral.xml",
            new XElement(
                "FactionThemes",
                new XElement("FactionTheme", new XElement("FactionInstanceID", "DEFAULT"))
            )
        );
        string generation = Write(
            "generation.xml",
            new XElement(
                "GameGenerationConfig",
                new XElement("Officers"),
                new XElement("GalaxyClassification"),
                new XElement("PlanetResources"),
                new XElement("PlanetSupport"),
                new XElement("FacilityGeneration"),
                new XElement("UnitDeployment")
            )
        );
        string scenario = Write(
            "scenario.xml",
            new XElement(
                "Scenario",
                new XElement("ID", id),
                new XElement("DisplayName", name),
                new XElement("GenerationConfigPath", generation),
                new XElement("PlayableFactionIDs")
            )
        );
        return new ContentPackDefinition
        {
            ID = id,
            DisplayName = name,
            Version = version,
            DefaultScenarioID = id,
            ScenarioPaths = new() { scenario },
            ThemePaths = new() { theme },
            PlanetSectorsPath = Write("planet-sectors.xml", new XElement("PlanetSectors")),
            BuildingsPath = Write("buildings.xml", new XElement("Buildings")),
            OfficerTraitsPath = Write("officer-traits.xml", new XElement("OfficerTraits")),
            GameEventsPath = Write("game-events.xml", new XElement("GameEvents")),
            MessageDefinitionsPath = Write(
                "message-definitions.xml",
                new XElement("MessageDefinitions")
            ),
            EncyclopediaEntriesPath = Write(
                "encyclopedia-entries.xml",
                new XElement("EncyclopediaEntries")
            ),
        };
    }

    /// <summary>
    /// Creates the editable XML document collection in stable path order.
    /// </summary>
    /// <param name="resolver">The selected pack's layered resolver.</param>
    /// <param name="definition">The selected pack manifest.</param>
    /// <param name="modPackRoot">The mod's writable pack scope, when editing a mod.</param>
    /// <param name="openDocuments">Documents to reuse when their source layers are unchanged.</param>
    /// <returns>The editable documents.</returns>
    internal static List<ContentPackEditorDocument> CreateDocuments(
        ContentFileResolver resolver,
        ContentPackDefinition definition,
        string modPackRoot = null,
        IReadOnlyDictionary<string, ContentPackEditorDocument> openDocuments = null
    )
    {
        IEnumerable<string> addresses = GetReferencedDocumentAddresses(
                resolver,
                definition,
                address =>
                    openDocuments?.GetValueOrDefault(address)?.LastValidText
                    ?? ContentXmlOverrides.Load(resolver, address)
            )
            .OrderBy(address => address, StringComparer.Ordinal);

        List<ContentPackEditorDocument> result = addresses
            .Select(address =>
                openDocuments?.GetValueOrDefault(address)
                ?? OpenDocument(resolver, address, modPackRoot)
            )
            .ToList();
        if (
            string.IsNullOrWhiteSpace(definition.GameConfigPath)
            && !result.Any(document => document.Address == _defaultGameConfigAddress)
        )
        {
            string defaultRules = resolver.ResolveFile("Application/Rules/game.xml");
            if (defaultRules != null)
            {
                string defaults = ContentXmlOverrides.Load(resolver, "Application/Rules/game.xml");
                result.Add(
                    openDocuments?.GetValueOrDefault(_defaultGameConfigAddress)
                        ?? new ContentPackEditorDocument(
                            _defaultGameConfigAddress,
                            defaultRules,
                            Path.Combine(
                                modPackRoot ?? resolver.PackRootPath,
                                "Shared",
                                "Data",
                                "game-config.xml"
                            ),
                            File.ReadAllText(defaultRules),
                            defaults,
                            resolver
                                .ResolveFileLayers("Application/Rules/game.xml")
                                .ToDictionary(path => path, File.ReadAllText),
                            true,
                            defaults
                        )
                );
            }
        }
        return result;
    }

    /// <summary>
    /// Follows the selected pack manifest to every XML document used by the pack.
    /// </summary>
    /// <param name="resolver">The selected pack's layered resolver.</param>
    /// <param name="definition">The selected pack manifest.</param>
    /// <param name="readDocument">Reads the effective XML of a referenced declaration.</param>
    /// <returns>The referenced document addresses, including the root manifest.</returns>
    private static IReadOnlyCollection<string> GetReferencedDocumentAddresses(
        ContentFileResolver resolver,
        ContentPackDefinition definition,
        Func<string, string> readDocument
    )
    {
        HashSet<string> addresses = new HashSet<string>(StringComparer.Ordinal)
        {
            _packDefinitionAddress,
        };
        AddDocumentAddress(addresses, definition.GameConfigPath);
        AddDocumentAddress(addresses, definition.PlanetSectorsPath);
        AddDocumentAddress(addresses, definition.BuildingsPath);
        AddDocumentAddress(addresses, definition.OfficerTraitsPath);
        AddDocumentAddress(addresses, definition.GameEventsPath);
        AddDocumentAddress(addresses, definition.MessageDefinitionsPath);
        AddDocumentAddress(addresses, definition.EncyclopediaEntriesPath);
        if (
            string.IsNullOrWhiteSpace(definition.GameConfigPath)
            && resolver.ResolveFile(_defaultGameConfigAddress) != null
        )
            addresses.Add(_defaultGameConfigAddress);

        var factions = new List<ContentFactionDefinition>();
        foreach (string path in definition.FactionPaths)
        {
            string address = AddDocumentAddress(addresses, path);
            var faction = ContentDefinitionSerializer.DeserializeText<ContentFactionDefinition>(
                readDocument(address)
            );
            AddDocumentAddress(addresses, faction.FactionDataPath);
            AddDocumentAddress(addresses, faction.CapitalShipsPath);
            AddDocumentAddress(addresses, faction.StarfightersPath);
            AddDocumentAddress(addresses, faction.RegimentsPath);
            AddDocumentAddress(addresses, faction.SpecialForcesPath);
            AddDocumentAddress(addresses, faction.OfficersPath);
            AddDocumentAddress(addresses, faction.EncyclopediaEntriesPath);
            factions.Add(faction);
        }
        foreach (
            string path in ContentPackLoader.ResolveThemePaths(
                definition,
                factions,
                path => readDocument("Pack/" + path)
            )
        )
            AddDocumentAddress(addresses, path);

        foreach (string path in definition.ScenarioPaths)
        {
            string address = AddDocumentAddress(addresses, path);
            var scenario = ContentDefinitionSerializer.DeserializeText<ContentScenarioDefinition>(
                readDocument(address)
            );
            AddDocumentAddress(addresses, scenario.GenerationConfigPath);
        }

        foreach (ContentPreloadDefinition preload in definition.Preloads)
            AddDocumentAddress(addresses, preload?.Path);

        return addresses;
    }

    /// <summary>
    /// Adds a pack-relative document path to the discovered address set.
    /// </summary>
    /// <param name="addresses">The discovered logical addresses.</param>
    /// <param name="relativePath">The path declared by a pack manifest.</param>
    /// <returns>The logical address, or null when the path is empty.</returns>
    private static string AddDocumentAddress(ISet<string> addresses, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return null;
        string address = "Pack/" + relativePath.Replace('\\', '/');
        addresses.Add(address);
        return address;
    }

    /// <summary>
    /// Locates the highest source and local destination for an editable document.
    /// </summary>
    /// <param name="resolver">The current content layers.</param>
    /// <param name="address">The logical address of the document.</param>
    /// <param name="modPackRoot">The writable pack scope of a mod, if applicable.</param>
    /// <returns>The document loaded from its current sources.</returns>
    private static ContentPackEditorDocument OpenDocument(
        ContentFileResolver resolver,
        string address,
        string modPackRoot
    )
    {
        string target = Path.GetFullPath(address[5..], modPackRoot ?? resolver.PackRootPath);
        string source =
            address == _packDefinitionAddress
                ? modPackRoot != null
                && (resolver.Mods.Last().ExtendsPack || resolver.Mods.Last().ClientOnly)
                && File.Exists(target)
                    ? target
                    : Path.Combine(resolver.PackRootPath, "pack.xml")
                : resolver.ResolveFile(address)
                    ?? throw new FileNotFoundException("Content document not found: " + address);
        return OpenDocument(resolver, address, source, target, modPackRoot != null);
    }

    /// <summary>
    /// Reloads one open document from its sources after a file conflict.
    /// </summary>
    /// <param name="project">The project whose content layers are open.</param>
    /// <param name="document">The document to reload.</param>
    internal static void ReloadDocument(
        ContentPackEditorProject project,
        ContentPackEditorDocument document
    )
    {
        ContentEditorPaths.VerifyWritableLocation(project.ContentRootPath, project.PackRootPath);
        project.RestoreDocumentSave();

        if (document.IsModManifest)
        {
            string path = document.TargetPath;
            ContentEditorPaths.VerifyWritePath(project, path, projectFolder: true);
            var replacement = new ContentPackEditorDocument(
                document.Address,
                path,
                path,
                File.ReadAllText(path)
            );
            ContentModDefinition mod = replacement.ReadModDefinition();
            XElement before = XElement.Parse(document.SavedText);
            XElement after = XElement.Parse(replacement.Text);
            foreach (XElement root in new[] { before, after })
            {
                root.Elements("DisplayName").Remove();
                root.Elements("Version").Remove();
            }
            if (XNode.DeepEquals(before, after))
            {
                project.ReloadDocument(document, new[] { replacement });
                return;
            }

            // Compatibility and dependency changes can select a different inherited catalog.
            // Resolve it completely before replacing the current manifest or any drafts.
            ContentFileResolver updated = ContentPackLoader.CreateModFolderResolver(
                project.ContentRootPath,
                project.ProjectRootPath,
                mod,
                project.Definition.ID,
                project.Definition.Version,
                selectProjects: (id, version) =>
                    UserSettingsManager.ReadContentSelection().GetSelectedProjects(id, version),
                dependencies: mod.SupportsPack(project.Definition.ID, project.Definition.Version)
                    ? project.Dependencies
                    : null
            );
            ContentPackDefinition effective = ContentPackLoader.ReadModPackDefinition(updated);
            List<ContentPackEditorDocument> refreshed = CreateDocuments(
                updated,
                effective,
                project.PackRootPath
            );
            refreshed.Add(replacement);
            project.ReloadDocument(document, refreshed, (effective, updated));
            return;
        }

        string modPackRoot = project.Mod == null ? null : project.PackRootPath;
        ContentFileResolver resolver = project.CreateResolver();
        if (document.IsApplicationRulesOverride && resolver.ResolveFile(document.Address) == null)
        {
            var defaults = CreateDocuments(resolver, project.Definition, modPackRoot)
                .Where(candidate => candidate.Address == document.Address)
                .ToArray();
            project.ReloadDocument(document, defaults);
            return;
        }

        ContentPackEditorDocument disk = OpenDocument(resolver, document.Address, modPackRoot);
        disk.Validate();
        ContentPackDefinition definition = project.Definition;
        bool isManifest = document.Address == _packDefinitionAddress;
        bool hasReferences = definition
            .FactionPaths.Concat(definition.ScenarioPaths)
            .Concat(definition.ThemePaths)
            .Any(path => "Pack/" + path?.Replace('\\', '/') == document.Address);
        if (!isManifest && !hasReferences)
        {
            project.ReloadDocument(document, new[] { disk });
            return;
        }

        if (isManifest)
        {
            definition = ContentDefinitionSerializer.DeserializeText<ContentPackDefinition>(
                disk.Text
            );
            ValidateIdentity(definition.ID, definition.DisplayName, definition.Version);
        }

        ContentFileResolver nextResolver = project.CreateResolver(definition);
        Dictionary<string, ContentPackEditorDocument> openDocuments = null;
        if (project.PackRoots.SequenceEqual(nextResolver.PackRootPaths, StringComparer.Ordinal))
        {
            openDocuments = project.AllDocuments.ToDictionary(item => item.Address);
            openDocuments[document.Address] = disk;
        }
        project.ReloadDocument(
            document,
            CreateDocuments(nextResolver, definition, modPackRoot, openDocuments),
            (definition, nextResolver)
        );
    }

    /// <summary>
    /// Retains authored XML separately from every resolved inherited dependency.
    /// </summary>
    /// <param name="resolver">The pack's content layers.</param>
    /// <param name="address">The logical document address.</param>
    /// <param name="sourcePath">The highest existing source.</param>
    /// <param name="targetPath">The local override destination.</param>
    /// <param name="isMod">Whether the pack manifest inherits from the selected base pack.</param>
    /// <returns>The editor document with its inherited baseline.</returns>
    private static ContentPackEditorDocument OpenDocument(
        ContentFileResolver resolver,
        string address,
        string sourcePath,
        string targetPath,
        bool isMod
    )
    {
        if (isMod && address == _packDefinitionAddress)
        {
            string inherited = ContentPackLoader.ReadModPackManifest(resolver, targetPath);
            return new ContentPackEditorDocument(
                address,
                sourcePath,
                targetPath,
                File.ReadAllText(sourcePath),
                inherited,
                resolver
                    .ResolveFileLayers(address)
                    .ToDictionary(path => path, File.ReadAllText, StringComparer.Ordinal),
                isModPackOverlay: true
            );
        }
        Dictionary<string, string> sources = resolver
            .ResolveFileLayers(address)
            .ToDictionary(path => path, File.ReadAllText, StringComparer.Ordinal);
        string baseline = null;
        string applicationDefaults = null;
        bool hasInheritedPackDocument = sources.Keys.Any(path =>
            !string.Equals(path, targetPath, StringComparison.OrdinalIgnoreCase)
        );
        string rootName = XElement.Parse(sources[sourcePath]).Name.LocalName;
        if (rootName == "GameConfig")
        {
            applicationDefaults = ContentXmlOverrides.Load(resolver, "Application/Rules/game.xml");
            baseline = applicationDefaults;
            foreach (string path in resolver.ResolveFileLayers("Application/Rules/game.xml"))
                sources[path] = File.ReadAllText(path);
        }
        if (address != _packDefinitionAddress)
            foreach (string path in resolver.ResolveFileLayers(address))
                if (!string.Equals(path, targetPath, StringComparison.OrdinalIgnoreCase))
                    baseline =
                        ContentXmlOverrides.IsOverlay(sources[path])
                            ? ContentXmlOverrides.Merge(baseline, sources[path])
                        : applicationDefaults == null ? sources[path]
                        : ContentXmlOverrides.MergeRules(applicationDefaults, sources[path]);
        XElement gameplayThemes = null;
        if (rootName == nameof(FactionThemes) && isMod && resolver.Mods.Last().ClientOnly)
        {
            // Combat schedules variants from gameplay layers. Presentation overlays supply files only.
            ContentFileResolver gameplay = resolver.ForGameplay();
            gameplayThemes =
                gameplay.ResolveFile(address) == null
                    ? new XElement(nameof(FactionThemes))
                    : XElement.Parse(ContentXmlOverrides.Load(gameplay, address));
        }
        return new ContentPackEditorDocument(
            address,
            sourcePath,
            targetPath,
            File.ReadAllText(sourcePath),
            baseline,
            sources,
            applicationDefaults != null && !hasInheritedPackDocument,
            applicationDefaults,
            gameplayThemes: gameplayThemes
        );
    }

    /// <summary>
    /// Copies the base manifest while assigning the new pack identity.
    /// </summary>
    /// <param name="source">The base manifest.</param>
    /// <param name="packID">The new pack identifier.</param>
    /// <param name="displayName">The new display name.</param>
    /// <param name="version">The new version.</param>
    /// <param name="parents">Exact releases selected by the author, or null for unversioned inheritance.</param>
    /// <param name="themePaths">The effective theme paths of the base pack.</param>
    /// <returns>The derived manifest.</returns>
    private static ContentPackDefinition CloneDefinition(
        ContentPackDefinition source,
        string packID,
        string displayName,
        string version,
        List<ContentPackDependency> parents,
        IEnumerable<string> themePaths
    )
    {
        return new ContentPackDefinition
        {
            ID = packID,
            BasePackID = source.ID,
            InheritedPacks = parents,
            Version = version,
            DisplayName = displayName,
            DefaultScenarioID = source.DefaultScenarioID,
            MainMenuMusicPath = source.MainMenuMusicPath,
            StartupIntroVideoPath = source.StartupIntroVideoPath,
            OpeningCrawlVideoPath = source.OpeningCrawlVideoPath,
            MainMenuLayout = source.MainMenuLayout,
            PlanetSectorWindowLayout = source.PlanetSectorWindowLayout,
            PlanetWindowHeaderLayout = source.PlanetWindowHeaderLayout,
            EncyclopediaWindowLayout = source.EncyclopediaWindowLayout,
            WindowBackgrounds = source.WindowBackgrounds,
            ButtonArtwork = source.ButtonArtwork,
            InterfaceLayers = source.InterfaceLayers,
            ConfirmationMessageArea = source.ConfirmationMessageArea,
            ConfirmationWindowArtwork = source.ConfirmationWindowArtwork,
            GameConfigPath = source.GameConfigPath,
            PlanetSectorsPath = source.PlanetSectorsPath,
            BuildingsPath = source.BuildingsPath,
            OfficerTraitsPath = source.OfficerTraitsPath,
            GameEventsPath = source.GameEventsPath,
            MessageDefinitionsPath = source.MessageDefinitionsPath,
            EncyclopediaEntriesPath = source.EncyclopediaEntriesPath,
            ThemePaths = themePaths.ToList(),
            FactionPaths = new List<string>(source.FactionPaths),
            ScenarioPaths = new List<string>(source.ScenarioPaths),
            Preloads = source.Preloads.ConvertAll(preload => new ContentPreloadDefinition
            {
                ID = preload.ID,
                Path = preload.Path,
            }),
        };
    }

    /// <summary>
    /// Rejects incomplete content-pack identity fields before touching disk.
    /// </summary>
    /// <param name="packID">The proposed stable identifier.</param>
    /// <param name="displayName">The proposed display name.</param>
    /// <param name="version">The proposed version.</param>
    private static void ValidateIdentity(string packID, string displayName, string version)
    {
        ContentPackageManifest.ValidateID(packID);
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("A display name is required.", nameof(displayName));
        if (string.IsNullOrWhiteSpace(version))
            throw new ArgumentException("A version is required.", nameof(version));
    }

    /// <summary>
    /// Imports a media file into this pack without replacing another authored asset.
    /// </summary>
    /// <param name="project">The project receiving the imported file.</param>
    /// <param name="sourcePath">The local media file.</param>
    /// <returns>The imported pack-scoped content address.</returns>
    public static string ImportAsset(ContentPackEditorProject project, string sourcePath)
    {
        return ImportAssetToFolder(project, sourcePath, "Pack/Assets");
    }

    /// <summary>
    /// Imports media using the destination and storage convention declared by the field.
    /// </summary>
    /// <param name="project">The project receiving the imported file.</param>
    /// <param name="sourcePath">The selected source file.</param>
    /// <param name="field">The target field.</param>
    /// <returns>The value to store in the field.</returns>
    public static string ImportAsset(
        ContentPackEditorProject project,
        string sourcePath,
        ContentPackEditorField field
    )
    {
        project.RequireOwnedRecord(field.Record);
        if (field.IsMediaDirectory || !field.IsMedia)
            throw new ArgumentException("Choose a media file field.");
        if (
            !field.MediaExtensions.Contains(
                Path.GetExtension(sourcePath),
                StringComparer.OrdinalIgnoreCase
            )
        )
            throw new ArgumentException("Unsupported file type.");
        if (field.IsExitAnimation)
            ContentEditorMediaValidator.ValidateExitAnimation(sourcePath);
        string unitAddress = ContentEditorArtworkPaths.GetAddress(field, preserveCurrent: false);
        if (unitAddress != null)
        {
            byte[] bytes = File.ReadAllBytes(sourcePath);
            UnityEngine.Texture2D texture = new UnityEngine.Texture2D(2, 2);
            try
            {
                if (!UnityEngine.ImageConversion.LoadImage(texture, bytes))
                    throw new InvalidDataException("The selected image could not be read.");
                bytes = UnityEngine.ImageConversion.EncodeToPNG(texture);
            }
            finally
            {
                if (UnityEngine.Application.isPlaying)
                    UnityEngine.Object.Destroy(texture);
                else
                    UnityEngine.Object.DestroyImmediate(texture);
            }
            string candidate = unitAddress;
            int suffix = 2;
            ContentFileResolver resolver = ContentPackLoader.CreateFolderResolver(
                project.ContentRootPath,
                project.PackRootPath,
                project.Definition
            );
            Dictionary<string, string> aliases = ContentArtworkAliases.Load(project.PackRootPath);
            while (
                aliases.ContainsKey(candidate)
                || field.MediaExtensions.Any(extension =>
                    File.Exists(Path.GetFullPath(candidate[5..] + extension, project.PackRootPath))
                )
            )
            {
                string existing = field
                    .MediaExtensions.Select(extension =>
                        Path.GetFullPath(candidate[5..] + extension, project.PackRootPath)
                    )
                    .FirstOrDefault(File.Exists);
                if (existing != null)
                {
                    ContentEditorPaths.VerifyWritePath(project, existing);
                    if (
                        string.Equals(
                            resolver.ResolveFile(candidate, field.MediaExtensions),
                            existing,
                            StringComparison.OrdinalIgnoreCase
                        ) && File.ReadAllBytes(existing).AsSpan().SequenceEqual(bytes)
                    )
                        return candidate;
                }
                candidate = unitAddress + "-" + suffix++;
            }
            return WriteUnitArtwork(project, field, candidate, bytes, null);
        }
        string root = field.MediaRoot;
        if (ContentEditorPlanetArtwork.IsImageField(field))
            return Path.ChangeExtension(
                ImportAssetToFolder(
                    project,
                    sourcePath,
                    ContentEditorPlanetArtwork.PoolAddress,
                    preserveInherited: true
                ),
                null
            );
        string folder =
            ContentEditorContentSections.IsFactionMissionIcon(field)
            && field.Record.Catalog.Faction != "Shared"
                ? "Pack/Factions/" + field.Record.Catalog.Faction + "/Assets"
                : "Pack/Assets";
        string address = ImportAssetToFolder(
            project,
            sourcePath,
            root ?? folder,
            reservedExtensions: field.MediaType == ContentPackEditorMediaType.Audio
                ? field.MediaExtensions
                : null
        );
        return root == null ? address : address[(root.TrimEnd('/').Length + 1)..];
    }

    /// <summary>
    /// Reports whether a scalar media field currently points to a writable file in this pack.
    /// </summary>
    /// <param name="project">The project that owns the working pack.</param>
    /// <param name="field">The media field whose current file may be replaced.</param>
    /// <returns>True when the current value resolves to an existing pack-owned file.</returns>
    public static bool CanReplaceAsset(
        ContentPackEditorProject project,
        ContentPackEditorField field
    ) => GetReplaceableAssetPath(project, field) != null;

    /// <summary>
    /// Resolves a media field to its writable file, including an extensionless reference.
    /// </summary>
    /// <param name="project">The working pack.</param>
    /// <param name="field">The media field to resolve.</param>
    /// <returns>The local file, or null for a missing or inherited asset.</returns>
    internal static string GetReplaceableAssetPath(
        ContentPackEditorProject project,
        ContentPackEditorField field
    )
    {
        if (
            project == null
            || field?.IsMedia != true
            || field.IsMediaDirectory
            || field.IsList
            || string.IsNullOrWhiteSpace(field.Value)
        )
            return null;
        string address = field.GetMediaAddress(field.Value);
        if (!address.StartsWith("Pack/", StringComparison.Ordinal))
            return null;
        if (
            ContentEditorContentSections.IsFactionMissionIcon(field)
            && !address.StartsWith(
                "Pack/Factions/" + field.Record.Catalog.Faction + "/",
                StringComparison.Ordinal
            )
        )
            return null;
        try
        {
            string target = Path.GetFullPath(address[5..], project.PackRootPath);
            string resolved = File.Exists(target)
                ? target
                : field
                    .MediaExtensions.Select(extension => target + extension)
                    .FirstOrDefault(File.Exists);
            if (resolved != null)
                ContentEditorPaths.VerifyWritePath(project, resolved);
            return resolved;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Checks whether replacement can keep the original media format and address.
    /// </summary>
    /// <param name="sourcePath">The selected media file.</param>
    /// <param name="targetPath">The current media file.</param>
    /// <returns>True for the same format, including the two JPEG extensions.</returns>
    internal static bool HasMatchingMediaFormat(string sourcePath, string targetPath)
    {
        string source = Path.GetExtension(sourcePath).ToLowerInvariant();
        string target = Path.GetExtension(targetPath).ToLowerInvariant();
        return source == target || (source is ".jpg" or ".jpeg" && target is ".jpg" or ".jpeg");
    }

    /// <summary>
    /// Replaces the current pack-owned media file while preserving its existing content address.
    /// </summary>
    /// <param name="project">The project that owns the working pack.</param>
    /// <param name="sourcePath">The replacement local media file.</param>
    /// <param name="field">The scalar media field whose current file is replaced.</param>
    public static void ReplaceAsset(
        ContentPackEditorProject project,
        string sourcePath,
        ContentPackEditorField field
    )
    {
        project.RequireOwnedRecord(field.Record);
        string target =
            GetReplaceableAssetPath(project, field)
            ?? throw new IOException(
                "The current media file is not writable in this content pack."
            );
        string source = Path.GetFullPath(sourcePath);
        if (!File.Exists(source))
            throw new FileNotFoundException("The selected media file does not exist.", source);
        if (!HasMatchingMediaFormat(source, target))
            throw new ArgumentException(
                "Replacing a media file requires the same file type as the current asset."
            );
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            return;

        if (field.IsExitAnimation || IsSharedExitAnimation(project, field, target))
            ContentEditorMediaValidator.ValidateExitAnimation(source);
        project.CopyAsset(target, source);
    }

    /// <summary>
    /// Checks whether replacing another image would overwrite the exit animation as well.
    /// </summary>
    /// <param name="project">The project being edited.</param>
    /// <param name="field">The field requesting the replacement.</param>
    /// <param name="target">The file to overwrite in the pack.</param>
    /// <returns>Whether the exit animation uses the same file.</returns>
    private static bool IsSharedExitAnimation(
        ContentPackEditorProject project,
        ContentPackEditorField field,
        string target
    )
    {
        if (field.MediaType != ContentPackEditorMediaType.Image)
            return false;

        ContentPackEditorField animation = project
            .GetCatalogs()
            .Single(catalog => catalog.Document.Address == _packDefinitionAddress)
            .DocumentRecord.GetFields()
            .FirstOrDefault(candidate => candidate.IsExitAnimation);
        if (string.IsNullOrWhiteSpace(animation?.Value))
            return false;

        string sheet = project
            .CreateResolver()
            .ResolveFile(animation.GetMediaAddress(animation.Value), animation.MediaExtensions);
        return string.Equals(sheet, target, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Writes a generated PNG to a pack-owned output and returns its stored value.
    /// </summary>
    /// <param name="project">The project receiving the generated image.</param>
    /// <param name="field">The unit image field represented by the output.</param>
    /// <param name="pngBytes">The complete encoded PNG file.</param>
    /// <param name="preservePrevious">Whether to give each distinct image a reusable address for undo.</param>
    /// <returns>The pack-scoped or media-root-relative value to store in the field.</returns>
    /// <param name="layerRecipe">Optional editor layer data that belongs to this exact output.</param>
    public static string WriteGeneratedPng(
        ContentPackEditorProject project,
        ContentPackEditorField field,
        byte[] pngBytes,
        bool preservePrevious = false,
        string layerRecipe = null
    )
    {
        if (project == null)
            throw new ArgumentNullException(nameof(project));
        if (field == null)
            throw new ArgumentNullException(nameof(field));
        if (pngBytes == null || pngBytes.Length == 0)
            throw new ArgumentException("Generated image data is required.", nameof(pngBytes));
        project.RequireOwnedRecord(field.Record);
        if (
            field.MediaType != ContentPackEditorMediaType.Image
            || field.IsMediaDirectory
            || field.IsList
        )
            throw new ArgumentException("Choose one image field.", nameof(field));

        string root = field.MediaRoot?.TrimEnd('/') ?? "Pack/Assets";
        if (!root.StartsWith("Pack/", StringComparison.Ordinal))
            throw new IOException("Generated images require a writable pack media folder.");
        string unitAddress = ContentEditorArtworkPaths.GetAddress(field);
        if (unitAddress != null)
            return WriteUnitArtwork(project, field, unitAddress, pngBytes, layerRecipe);
        string fileName = GetGeneratedPathSegment(GetGeneratedMemberName(field.MemberName));
        if (preservePrevious)
            fileName += "-" + GetArtworkRevision(pngBytes, layerRecipe);
        string address = string.Join(
            "/",
            root,
            "Generated",
            GetGeneratedPathSegment(field.Record.Kind),
            GetGeneratedPathSegment(field.Record.ID),
            fileName + ".png"
        );
        string target = Path.GetFullPath(address[5..], project.PackRootPath);
        ContentEditorPaths.VerifyWritePath(project, target);
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        using (project.BeginEdit("Replace artwork"))
        {
            project.WriteAsset(target, pngBytes);
            if (layerRecipe != null)
                project.WriteAsset(target + ".layers.json", Encoding.UTF8.GetBytes(layerRecipe));
        }
        return field.MediaRoot == null ? address : address[(root.Length + 1)..];
    }

    /// <summary>
    /// Updates generated images, layer sources, and their references in one reversible edit.
    /// </summary>
    /// <param name="project">The project receiving the artwork.</param>
    /// <param name="description">The operation shown in the edit menu.</param>
    /// <param name="images">The generated images and their destination fields.</param>
    /// <param name="layerSources">New source images to keep with the same edit.</param>
    /// <param name="listValues">Ordered definition values changed by the same artwork edit.</param>
    internal static void ApplyGeneratedArtwork(
        ContentPackEditorProject project,
        string description,
        IReadOnlyList<(ContentPackEditorField Field, byte[] Png, string Layers)> images,
        IEnumerable<KeyValuePair<string, byte[]>> layerSources,
        IEnumerable<(ContentPackEditorField Field, IEnumerable<string> Values)> listValues = null
    )
    {
        project.ApplyEdit(
            description,
            () =>
            {
                if (layerSources != null)
                    foreach (var source in layerSources)
                        StoreArtworkLayerSource(project, source.Key, source.Value);
                if (listValues != null)
                    foreach (var update in listValues)
                        project.SetFieldValues(update.Field, update.Values);
                foreach (var image in images)
                {
                    string address = WriteGeneratedPng(
                        project,
                        image.Field,
                        image.Png,
                        preservePrevious: true,
                        layerRecipe: image.Layers
                    );
                    project.SetField(image.Field, address);
                }
            }
        );
    }

    /// <summary>
    /// Publishes one unit image and its editable layers as one reversible file operation.
    /// </summary>
    /// <param name="project">The pack receiving the artwork.</param>
    /// <param name="field">The unit image slot being edited.</param>
    /// <param name="address">The extensionless unit-folder address.</param>
    /// <param name="pngBytes">The complete PNG contents.</param>
    /// <param name="layerRecipe">The optional editable layer data.</param>
    /// <returns>The address stored in the unit definition.</returns>
    private static string WriteUnitArtwork(
        ContentPackEditorProject project,
        ContentPackEditorField field,
        string address,
        byte[] pngBytes,
        string layerRecipe
    )
    {
        string target = Path.GetFullPath(address[5..] + ".png", project.PackRootPath);
        ContentEditorPaths.VerifyWritePath(project, target);
        using (project.BeginEdit("Replace artwork"))
        {
            ContentEditorArtworkConversion.PreserveAddress(project, field, address);
            project.WriteAsset(target, pngBytes);
            if (layerRecipe != null)
            {
                project.WriteAsset(target + ".layers.json", Encoding.UTF8.GetBytes(layerRecipe));
                project.WriteAsset(
                    target + ".layers.hash",
                    Encoding.UTF8.GetBytes(GetArtworkRevision(pngBytes, layerRecipe))
                );
            }
        }
        return address;
    }

    /// <summary>
    /// Captures a draft's source bytes without publishing files or changing project state.
    /// </summary>
    /// <param name="sourcePath">The template or source image, or an absent optional template.</param>
    /// <param name="pending">The source bytes owned by the active artwork draft.</param>
    /// <returns>The portable source address, or null for an absent optional template.</returns>
    internal static string StageArtworkLayerSource(
        string sourcePath,
        IDictionary<string, byte[]> pending
    )
    {
        if (string.IsNullOrEmpty(sourcePath))
            return null;
        byte[] image = File.ReadAllBytes(sourcePath);
        string address = GetArtworkLayerSourceAddress(image, Path.GetExtension(sourcePath));
        pending[address] = image;
        return address;
    }

    /// <summary>
    /// Stores the exact source image needed to reconstruct imported layers after reopening a pack.
    /// </summary>
    /// <param name="project">The pack receiving the layer source.</param>
    /// <param name="sourcePath">The resolved original state image.</param>
    /// <returns>The immutable pack address of the captured source image.</returns>
    internal static string StoreArtworkLayerSource(
        ContentPackEditorProject project,
        string sourcePath
    )
    {
        byte[] image = File.ReadAllBytes(sourcePath);
        string address = GetArtworkLayerSourceAddress(image, Path.GetExtension(sourcePath));
        StoreArtworkLayerSource(project, address, image);
        return address;
    }

    /// <summary>
    /// Derives the pack address for an immutable source image before it is saved.
    /// </summary>
    /// <param name="image">The source image bytes.</param>
    /// <param name="extension">The image format extension.</param>
    /// <returns>The portable pack address for the image.</returns>
    internal static string GetArtworkLayerSourceAddress(byte[] image, string extension)
    {
        using SHA256 hash = SHA256.Create();
        string key = BitConverter
            .ToString(hash.ComputeHash(image))
            .Replace("-", "")
            .ToLowerInvariant();
        return "Pack/Assets/ArtworkSources/" + key + extension.ToLowerInvariant();
    }

    /// <summary>
    /// Writes an image at its derived pack address for use by saved artwork recipes.
    /// </summary>
    /// <param name="project">The pack receiving the layer source.</param>
    /// <param name="address">The derived pack address for the image.</param>
    /// <param name="image">The source image bytes.</param>
    internal static void StoreArtworkLayerSource(
        ContentPackEditorProject project,
        string address,
        byte[] image
    )
    {
        string target = Path.GetFullPath(address[5..], project.PackRootPath);
        ContentEditorPaths.VerifyWritePath(project, target);
        if (!File.Exists(target))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            project.WriteAsset(target, image);
        }
    }

    /// <summary>
    /// Reads editable layers associated with a current generated artwork reference.
    /// </summary>
    /// <param name="project">The writable project being edited.</param>
    /// <param name="field">The field containing the current runtime artwork path.</param>
    /// <returns>The sidecar data, or null for artwork without editable layers.</returns>
    internal static string ReadGeneratedLayers(
        ContentPackEditorProject project,
        ContentPackEditorField field
    )
    {
        if (string.IsNullOrWhiteSpace(field.Value))
            return null;
        string address = field.GetMediaAddress(field.Value);
        if (
            !address.StartsWith("Pack/", StringComparison.Ordinal)
            || (
                !address.Contains("/Generated/", StringComparison.Ordinal)
                && ContentEditorArtworkPaths.GetAddress(field) == null
            )
        )
            return null;
        string imagePath = Path.GetFullPath(address[5..], project.PackRootPath);
        if (!File.Exists(imagePath) && File.Exists(imagePath + ".png"))
            imagePath += ".png";
        string sidecar = imagePath + ".layers.json";
        ContentEditorPaths.VerifyWritePath(project, sidecar);
        if (!File.Exists(sidecar) || !File.Exists(imagePath))
            return null;
        ContentEditorPaths.VerifyWritePath(project, imagePath);
        string recipe = File.ReadAllText(sidecar);
        string revision = GetArtworkRevision(File.ReadAllBytes(imagePath), recipe);
        string revisionFile = imagePath + ".layers.hash";
        if (File.Exists(revisionFile))
        {
            ContentEditorPaths.VerifyWritePath(project, revisionFile);
            return File.ReadAllText(revisionFile) == revision ? recipe : null;
        }
        return Path.GetFileNameWithoutExtension(imagePath)
            .EndsWith("-" + revision, StringComparison.Ordinal)
            ? recipe
            : null;
    }

    /// <summary>
    /// Identifies the exact generated image and its optional editor recipe.
    /// </summary>
    /// <param name="png">The saved PNG data.</param>
    /// <param name="recipe">The optional layers associated with the PNG.</param>
    /// <returns>The revision suffix used in the generated file name.</returns>
    internal static string GetArtworkRevision(byte[] png, string recipe)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(png);
        if (recipe != null)
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(recipe));
        return BitConverter
            .ToString(hash.GetHashAndReset(), 0, 12)
            .Replace("-", "")
            .ToLowerInvariant();
    }

    /// <summary>
    /// Removes the conventional image suffix from a generated output member name.
    /// </summary>
    /// <param name="member">The serialized image member.</param>
    /// <returns>The semantic portion used by the generated filename.</returns>
    internal static string GetGeneratedMemberName(string member)
    {
        const string suffix = "ImagePath";
        return member.EndsWith(suffix, StringComparison.Ordinal)
            ? member[..^suffix.Length]
            : member;
    }

    /// <summary>
    /// Converts an authored identifier into a stable readable directory or filename segment.
    /// </summary>
    /// <param name="value">The authored identifier.</param>
    /// <returns>A lowercase path-safe segment.</returns>
    internal static string GetGeneratedPathSegment(string value)
    {
        StringBuilder result = new StringBuilder();
        bool separator = false;
        char previous = '\0';
        foreach (char character in value ?? string.Empty)
        {
            if (!char.IsLetterOrDigit(character))
            {
                separator = result.Length > 0;
                continue;
            }
            if (
                result.Length > 0
                && (separator || char.IsUpper(character) && char.IsLower(previous))
                && result[^1] != '-'
            )
                result.Append('-');
            result.Append(char.ToLowerInvariant(character));
            separator = false;
            previous = character;
        }
        return result.Length == 0 ? "item" : result.ToString();
    }

    /// <summary>
    /// Replaces or creates one generated file without exposing a partially written image.
    /// </summary>
    /// <param name="target">The verified absolute pack path.</param>
    /// <param name="bytes">The complete encoded file.</param>
    internal static void WriteBytesAtomically(string target, byte[] bytes) =>
        WriteAtomically(target, temporary => File.WriteAllBytes(temporary, bytes));

    /// <summary>
    /// Publishes a complete file copy without allocating a buffer as large as the source file.
    /// </summary>
    /// <param name="target">The verified destination file.</param>
    /// <param name="source">The complete source file.</param>
    internal static void CopyFileAtomically(string target, string source) =>
        WriteAtomically(target, temporary => File.Copy(source, temporary));

    /// <summary>
    /// Replaces a destination only after its temporary file has been written successfully.
    /// </summary>
    /// <param name="target">The verified destination file.</param>
    /// <param name="write">The operation that writes a complete temporary file.</param>
    private static void WriteAtomically(string target, Action<string> write)
    {
        string temporary = Path.Combine(
            Path.GetDirectoryName(target),
            "." + Guid.NewGuid().ToString("N") + ".tmp"
        );
        try
        {
            write(temporary);
            if (File.Exists(target))
                File.Replace(temporary, target, null);
            else
                File.Move(temporary, target);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    /// <summary>
    /// Copies a file to a pack directory without overwriting an existing asset.
    /// </summary>
    /// <param name="project">The project receiving the imported file.</param>
    /// <param name="sourcePath">The selected source file.</param>
    /// <param name="directoryAddress">The pack-scoped destination folder.</param>
    /// <param name="preserveInherited">Whether inherited image names must also remain untouched.</param>
    /// <param name="reservedExtensions">File formats that share extensionless addresses in this folder.</param>
    /// <returns>The imported content address.</returns>
    private static string ImportAssetToFolder(
        ContentPackEditorProject project,
        string sourcePath,
        string directoryAddress,
        bool preserveInherited = false,
        string[] reservedExtensions = null
    )
    {
        ContentEditorPaths.VerifyWritableLocation(project.ContentRootPath, project.PackRootPath);
        string source = Path.GetFullPath(sourcePath);
        if (!File.Exists(source))
            throw new FileNotFoundException("The selected media file does not exist.", source);
        string root =
            directoryAddress.StartsWith("Pack/", StringComparison.Ordinal) ? project.PackRootPath
            : directoryAddress.StartsWith("Application/", StringComparison.Ordinal)
            && reservedExtensions != null
            && ContentFileResolver.IsAudioExtension(Path.GetExtension(source))
                ? ContentEditorPaths.ApplicationRoot(project)
            : throw new ArgumentException("Import requires a folder inside your pack.");
        ContentFileResolver resolver = project.CreateResolver();
        resolver.ResolveFile(directoryAddress);
        string directory = Path.GetFullPath(
            directoryAddress[(directoryAddress.IndexOf('/') + 1)..],
            root
        );
        if (!ContentEditorPaths.Contains(root, directory))
            throw new IOException("The recording resolves outside its content folder.");
        string fileName = Path.GetFileName(source);
        string target = Path.Combine(directory, fileName);
        ContentEditorPaths.VerifyWritePath(project, target);
        int suffix = 2;
        HashSet<string> reserved =
            preserveInherited || reservedExtensions != null
                ? resolver
                    .EnumerateFileAddresses(directoryAddress)
                    .Where(address =>
                        (reservedExtensions ?? new[] { ".png", ".jpg", ".jpeg" }).Contains(
                            Path.GetExtension(address),
                            StringComparer.OrdinalIgnoreCase
                        )
                    )
                    .Concat(
                        preserveInherited
                            ? resolver.PackRootPaths.SelectMany(root =>
                            {
                                Dictionary<string, string> aliases = ContentArtworkAliases.Load(
                                    root
                                );
                                return aliases.Keys.Concat(aliases.Values);
                            })
                            : Enumerable.Empty<string>()
                    )
                    .SelectMany(address => new[] { address, Path.ChangeExtension(address, null) })
                    .ToHashSet(StringComparer.OrdinalIgnoreCase)
                : null;
        while (
            File.Exists(target)
            || reserved?.Contains(
                directoryAddress.TrimEnd('/') + "/" + Path.GetFileNameWithoutExtension(target)
            ) == true
        )
        {
            string existing =
                preserveInherited
                    ? resolver.ResolveFile(
                        directoryAddress.TrimEnd('/')
                            + "/"
                            + Path.GetFileNameWithoutExtension(target),
                        ".png",
                        ".jpg",
                        ".jpeg"
                    )
                : File.Exists(target) ? target
                : null;
            if (existing != null)
            {
                using SHA256 hash = SHA256.Create();
                using FileStream original = File.OpenRead(source);
                using FileStream occupied = File.OpenRead(existing);
                if (hash.ComputeHash(original).SequenceEqual(hash.ComputeHash(occupied)))
                    return directoryAddress.TrimEnd('/') + "/" + Path.GetFileName(target);
            }
            target = Path.Combine(
                directory,
                Path.GetFileNameWithoutExtension(fileName)
                    + "-"
                    + suffix++
                    + Path.GetExtension(fileName)
            );
        }
        ContentEditorPaths.VerifyWritePath(project, target);
        project.CopyAsset(target, source);
        return directoryAddress.TrimEnd('/') + "/" + Path.GetFileName(target);
    }

    /// <summary>
    /// Saves every changed document and refreshes the in-memory pack definition.
    /// </summary>
    /// <param name="project">The working documents to persist.</param>
    public static void Save(ContentPackEditorProject project) => Save(project, null);

    /// <summary>
    /// Saves the working pack after checking each approved replacement against its disk revision.
    /// </summary>
    /// <param name="project">The working documents to persist.</param>
    /// <param name="overwrites">The specific local file revisions approved for replacement.</param>
    /// <param name="allowContentErrors">Whether to save the author's draft without artwork or theme upgrades.</param>
    /// <param name="allowBaseChange">Whether saving can replace the open document set.</param>
    internal static void Save(
        ContentPackEditorProject project,
        IReadOnlyDictionary<ContentPackEditorDocument, ContentPackEditorFileConflict> overwrites,
        bool allowContentErrors = false,
        bool allowBaseChange = true
    )
    {
        ContentEditorPaths.VerifyWritableLocation(project.ContentRootPath, project.PackRootPath);
        project.RestoreDocumentSave();
        project.VerifyAssets();
        foreach (ContentPackEditorDocument document in project.AllDocuments)
        {
            project.ValidateDocument(document);
            document.VerifyUnchangedSources(overwrites?.GetValueOrDefault(document));
        }
        project.ArtworkConversionReport = allowContentErrors
            ? null
            : ContentEditorArtworkConversion.Convert(project);
        ContentPackEditorDocument manifest = project.AllDocuments.Single(document =>
            document.Address == _packDefinitionAddress
        );
        ContentPackDefinition nextDefinition =
            ContentDefinitionSerializer.DeserializeText<ContentPackDefinition>(manifest.Text);
        ValidateIdentity(nextDefinition.ID, nextDefinition.DisplayName, nextDefinition.Version);
        ContentFileResolver nextResolver = project.CreateResolver(nextDefinition);
        bool baseChanged = !project.PackRoots.SequenceEqual(
            nextResolver.PackRootPaths,
            StringComparer.Ordinal
        );
        if (baseChanged && !allowBaseChange)
            throw new InvalidOperationException(
                "Apply or revert the highlighted input before saving a base pack change."
            );
        if (!allowContentErrors)
            nextDefinition = NormalizeThemePaths(
                project,
                manifest,
                nextDefinition,
                nextResolver,
                baseChanged
            );
        project.ValidateDocument(manifest);
        ContentPackEditorDocument[] dirtyDocuments = project
            .AllDocuments.Where(document =>
                document.IsDirty || overwrites?.ContainsKey(document) == true
            )
            .ToArray();
        foreach (ContentPackEditorDocument document in dirtyDocuments)
        {
            project.ValidateDocument(document);
            ContentEditorPaths.VerifyWritePath(
                project,
                document.TargetPath,
                projectFolder: document.IsModManifest
            );
            document.VerifyUnchangedSources(overwrites?.GetValueOrDefault(document));
        }
        ContentPackEditorSaveRecovery recovery = project.BeginDocumentSave(dirtyDocuments);
        List<ContentPackEditorDocument> refreshed = null;
        try
        {
            foreach (ContentPackEditorDocument document in dirtyDocuments)
                recovery.Write(document, overwrites?.GetValueOrDefault(document));
            if (baseChanged)
            {
                refreshed = CreateDocuments(
                    nextResolver,
                    nextDefinition,
                    project.Mod == null ? null : project.PackRootPath
                );
                if (project.ModManifest != null)
                    refreshed.Add(project.ModManifest);
            }
        }
        catch (Exception saveFailure)
        {
            try
            {
                project.RestoreDocumentSave();
            }
            catch (IOException restoreFailure)
            {
                throw new IOException(
                    restoreFailure.Message,
                    new AggregateException(saveFailure, restoreFailure)
                );
            }
            throw;
        }
        foreach (ContentPackEditorDocument document in dirtyDocuments)
            document.AcceptSave();
        project.AcceptSave(nextDefinition, nextResolver.PackRootPaths, refreshed);
        project.CompleteDocumentSave();
    }

    /// <summary>
    /// Requires one Neutral theme and stores upgraded theme registrations with the pack.
    /// </summary>
    /// <param name="project">The working project.</param>
    /// <param name="manifest">Its authored pack manifest or overlay.</param>
    /// <param name="definition">The current effective pack definition.</param>
    /// <param name="resolver">The content layers to use after saving.</param>
    /// <param name="baseChanged">Whether unchanged documents must use new inherited sources.</param>
    /// <returns>The effective pack definition after migration.</returns>
    private static ContentPackDefinition NormalizeThemePaths(
        ContentPackEditorProject project,
        ContentPackEditorDocument manifest,
        ContentPackDefinition definition,
        ContentFileResolver resolver,
        bool baseChanged
    )
    {
        Dictionary<string, ContentPackEditorDocument> documents = project.AllDocuments.ToDictionary(
            document => document.Address,
            StringComparer.Ordinal
        );
        Func<string, string> readDocument = path =>
        {
            string address = "Pack/" + path.Replace('\\', '/');
            if (documents.TryGetValue(address, out ContentPackEditorDocument document))
            {
                if (document.IsRemoved)
                    throw new FileNotFoundException("Content document not found: " + address);
                if (!baseChanged || document.IsDirty)
                    return document.Text;
            }
            return ContentXmlOverrides.Load(resolver, address);
        };
        string[] paths = ContentPackLoader
            .ResolveThemePaths(
                definition,
                definition.FactionPaths.Select(path =>
                    ContentDefinitionSerializer.DeserializeText<ContentFactionDefinition>(
                        readDocument(path)
                    )
                ),
                readDocument
            )
            .ToArray();
        ValidateNeutralTheme(paths.Select(readDocument));

        if (
            project.Mod?.ClientOnly == true
            || project.Mod != null
                && !ContentDefinitionSerializer.HasLegacyThemePath(
                    XElement.Parse(manifest.AuthoredText)
                )
        )
            return definition;
        XElement root = XElement.Parse(manifest.Text);
        if (!ContentDefinitionSerializer.SetThemePaths(root, paths))
            return definition;
        project.SetMigratedManifestText(manifest, root.ToString());
        return ContentDefinitionSerializer.DeserializeText<ContentPackDefinition>(manifest.Text);
    }

    /// <summary>
    /// Requires one Neutral theme across all registered theme documents before writing the pack.
    /// </summary>
    /// <param name="themeDocuments">The effective XML of the registered theme documents.</param>
    private static void ValidateNeutralTheme(IEnumerable<string> themeDocuments)
    {
        if (
            themeDocuments.SelectMany(FactionThemes.ReadFactionIDs).Count(FactionThemes.IsNeutral)
            != 1
        )
            throw new InvalidDataException("A game pack must define exactly one Neutral theme.");
    }

    /// <summary>
    /// Creates an asset store for this pack's current inheritance chain.
    /// </summary>
    /// <param name="project">The workspace whose content layers are requested.</param>
    /// <returns>The owned asset store.</returns>
    public static ContentAssets CreateAssets(ContentPackEditorProject project)
    {
        return new ContentAssets(project.CreateResolver(), project.Definition);
    }
}
