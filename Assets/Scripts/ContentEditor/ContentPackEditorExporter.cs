using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

/// <summary>
/// Writes frozen project snapshots and installable archives without changing the working project.
/// </summary>
internal static class ContentPackEditorExporter
{
    /// <summary>
    /// Stages a derived game pack as a separate stackable mod and publishes the validated copy.
    /// </summary>
    /// <param name="project">The source project, including its current draft.</param>
    /// <param name="destination">The new mod's folder.</param>
    /// <param name="progress">Optional status reporting.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>Non-blocking validation warnings for the converted project.</returns>
    internal static async Task<IReadOnlyList<string>> ConvertToModAsync(
        ContentPackEditorProject project,
        string destination,
        Action<string> progress = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (
            project.Mod != null
            || project.IsInstalled
            || string.IsNullOrWhiteSpace(project.Definition.BasePackID)
        )
            throw new InvalidOperationException(
                "Open an editable game pack with a base pack to convert it."
            );
        destination = Path.GetFullPath(destination);
        RejectNestedDestination(project, destination);
        if (File.Exists(destination) || Directory.Exists(destination))
            throw new IOException(
                "Choose a location where the converted mod folder does not exist."
            );

        string staging = CreateStagingDirectory(Path.GetDirectoryName(destination));
        try
        {
            string modRoot = Path.Combine(staging, "project");
            string packSnapshot = Path.Combine(staging, "pack");
            Directory.CreateDirectory(packSnapshot);
            progress?.Invoke("Copying project files");
            await WriteSnapshotAsync(
                project,
                packSnapshot,
                cancellationToken,
                EnumerateConversionFiles(project.ProjectRootPath)
            );
            string campaignPath = Path.Combine(packSnapshot, ContentPackageManifest.FileName);
            ContentPackDefinition campaign =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(campaignPath);
            ContentFileResolver original = project.CreateResolver(campaign);
            ContentFileResolver baseline = original.CreateInheritedResolver();

            ContentPackDefinition baselineDefinition =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                    Path.Combine(baseline.PackRootPath, ContentPackageManifest.FileName)
                );
            ContentFileResolver reopened = ContentPackLoader.CreatePackResolver(
                project.ContentRootPath,
                baselineDefinition.ID,
                baselineDefinition.Version
            );
            if (!baseline.PackRootPaths.SequenceEqual(reopened.PackRootPaths))
                throw new InvalidDataException(
                    "This project's inherited releases differ from the selected base pack. Align the inherited releases before converting it."
                );
            using (
                ContentPackEditorStorage.CreateInFolder(
                    project.ContentRootPath,
                    campaign.BasePackID,
                    modRoot,
                    campaign.ID + "-mod",
                    campaign.DisplayName,
                    campaign.Version,
                    asMod: true,
                    basePackVersion: baselineDefinition.Version
                )
            ) { }

            WriteConvertedCampaign(campaignPath, ContentPackLoader.ReadModPackManifest(baseline));
            string content = Path.Combine(modRoot, "Content");
            Directory.CreateDirectory(content);
            MoveApplicationAudio(project, original, packSnapshot, content);
            Directory.Move(packSnapshot, Path.Combine(content, "Pack"));
            using ContentPackEditorProject converted = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                modRoot
            );
            IReadOnlyList<string> warnings = await ContentEditorPackValidator.ValidateAsync(
                converted,
                progress,
                cancellationToken
            );
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(modRoot, destination);
            return warnings;
        }
        finally
        {
            Directory.Delete(staging, true);
        }
    }

    /// <summary>
    /// Preserves application-scoped sound replacements when a pack becomes a mod.
    /// Keeps the staged pack copy too when a field also uses its Pack/Application address.
    /// </summary>
    /// <param name="project">The source pack and its effective documents.</param>
    /// <param name="resolver">The original pack's media layers.</param>
    /// <param name="snapshot">The staged game pack.</param>
    /// <param name="content">The mod's Content folder.</param>
    private static void MoveApplicationAudio(
        ContentPackEditorProject project,
        ContentFileResolver resolver,
        string snapshot,
        string content
    )
    {
        string folder = Path.Combine(snapshot, "Application");
        if (!Directory.Exists(folder))
            return;
        HashSet<string> packFiles = new(project.FilePathComparer);
        foreach (
            (ContentPackEditorField field, string address) in project.GetMediaReferences(
                resolver,
                ContentPackEditorMediaType.Audio
            )
        )
        {
            if (!address.Trim().Replace('\\', '/').StartsWith("Pack/", StringComparison.Ordinal))
                continue;
            string source = resolver.ResolveFile(address, field.MediaExtensions);
            if (source != null)
                packFiles.Add(Path.GetRelativePath(project.PackRootPath, source));
        }
        foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            if (!ContentFileResolver.IsAudioExtension(Path.GetExtension(file)))
                continue;
            string relative = Path.GetRelativePath(snapshot, file);
            string target = Path.Combine(content, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            if (packFiles.Contains(relative))
                File.Copy(file, target);
            else
                File.Move(file, target);
        }
    }

    /// <summary>
    /// Selects local files without importing source control metadata or following directory links.
    /// </summary>
    /// <param name="directory">The current project directory.</param>
    /// <returns>The files in the authored project tree.</returns>
    private static IEnumerable<string> EnumerateConversionFiles(string directory)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            if (string.Equals(Path.GetFileName(entry), ".git", StringComparison.OrdinalIgnoreCase))
                continue;
            FileAttributes attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException(
                    "Copy linked project files into the project before converting it."
                );
            if ((attributes & FileAttributes.Directory) != 0)
            {
                foreach (string path in EnumerateConversionFiles(entry))
                    yield return path;
            }
            else
                yield return entry;
        }
    }

    /// <summary>
    /// Writes campaign settings as an overlay while keeping the selected base pack's identity.
    /// </summary>
    /// <param name="path">The staged copy of the original campaign manifest.</param>
    /// <param name="baseManifest">The resolved base campaign manifest.</param>
    private static void WriteConvertedCampaign(string path, string baseManifest)
    {
        XElement baseline = XElement.Parse(baseManifest);
        XElement authored = XElement.Load(path);
        authored.Name = baseline.Name;
        authored.Attribute("Type")?.Remove();
        foreach (
            XName name in new XName[]
            {
                "ID",
                "Version",
                "BasePackID",
                "DisplayName",
                "InheritedPacks",
            }
        )
        {
            authored.Elements(name).Remove();
            if (baseline.Element(name) is XElement value)
                authored.Add(new XElement(value));
        }

        string overlay = ContentXmlOverrides.Update(baseManifest, authored.ToString(), null);
        ContentPackLoader.ValidateModPackOverlay(overlay);
        if (ContentXmlOverrides.IsEmpty(overlay))
            File.Delete(path);
        else
            File.WriteAllText(path, overlay);
    }

    /// <summary>
    /// Validates a staged snapshot and writes its archive with cancellation between checks and file copies.
    /// </summary>
    /// <param name="project">The working project to snapshot.</param>
    /// <param name="filePath">The archive destination.</param>
    /// <param name="progress">Optional status reporting for the staged validation.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The staged validation's non-blocking authoring warnings.</returns>
    internal static async Task<IReadOnlyList<string>> WriteArchiveAsync(
        ContentPackEditorProject project,
        string filePath,
        Action<string> progress = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        string destination = Path.GetFullPath(filePath);
        RejectNestedDestination(project, destination);
        string staging = CreateStagingDirectory(Path.GetTempPath());
        string temporaryFile = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            IReadOnlyList<string> warnings = await WriteValidatedSnapshotAsync(
                project,
                staging,
                progress,
                cancellationToken
            );
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            await WriteArchiveContentsAsync(
                staging,
                GetSnapshotPackRoot(project, staging),
                temporaryFile,
                cancellationToken
            );
            cancellationToken.ThrowIfCancellationRequested();
            CommitArchive(temporaryFile, destination);
            return warnings;
        }
        finally
        {
            if (File.Exists(temporaryFile))
                File.Delete(temporaryFile);
            Directory.Delete(staging, true);
        }
    }

    /// <summary>
    /// Validates a snapshot of the authored documents against media in the working project.
    /// </summary>
    /// <param name="project">The working project, including unsaved edits.</param>
    /// <param name="progress">The validation progress callback.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <param name="checkStartupAndMedia">Whether to exercise campaign startup and decode media.</param>
    /// <returns>The non-blocking authoring warnings.</returns>
    internal static async Task<IReadOnlyList<string>> ValidateWorkingCopyAsync(
        ContentPackEditorProject project,
        Action<string> progress,
        CancellationToken cancellationToken,
        bool checkStartupAndMedia = true
    )
    {
        string staging = CreateStagingDirectory(Path.GetTempPath());
        try
        {
            IEnumerable<string> documents = Directory
                .EnumerateFiles(project.ProjectRootPath, "*", SearchOption.AllDirectories)
                .Where(path =>
                    IsValidationDocument(path)
                    || path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                    || ContentEditorCodeProject.IsWorkspaceMarker(path)
                );
            await WriteSnapshotAsync(
                project,
                staging,
                cancellationToken,
                documents,
                requireBuild: checkStartupAndMedia
            );
            using ContentPackEditorProject snapshot = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                staging,
                project.Definition
            );
            ContentFileResolver mediaResolver = project.CreateResolver(snapshot.Definition);
            if (snapshot.Mod?.ClientOnly == true)
                mediaResolver.ValidateClientOnlyContent(
                    ContentPackLoader.ReadThemePaths(
                        snapshot.CreateResolver(),
                        snapshot.Definition
                    ),
                    path =>
                        IsValidationDocument(path)
                        || path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                        || IsEditorFile(project.PackRootPath, path)
                );
            return await ContentEditorPackValidator.ValidateAsync(
                snapshot,
                progress,
                cancellationToken,
                mediaResolver,
                checkStartupAndMedia
            );
        }
        finally
        {
            Directory.Delete(staging, true);
        }
    }

    /// <summary>
    /// Identifies XML and schema files needed to load a validation snapshot.
    /// </summary>
    /// <param name="path">The project file path.</param>
    /// <returns>True for definition and schema files.</returns>
    private static bool IsValidationDocument(string path) =>
        path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".xsd", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Freezes and validates a project for archive formats that share the same content checks.
    /// </summary>
    /// <param name="project">The editable source project.</param>
    /// <param name="staging">The owned, empty staging directory.</param>
    /// <param name="progress">The validation progress callback.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The non-blocking authoring warnings.</returns>
    internal static async Task<IReadOnlyList<string>> WriteValidatedSnapshotAsync(
        ContentPackEditorProject project,
        string staging,
        Action<string> progress,
        CancellationToken cancellationToken
    )
    {
        await WriteSnapshotAsync(project, staging, cancellationToken, forExport: true);
        using ContentPackEditorProject snapshot = ContentPackEditorStorage.OpenFolder(
            project.ContentRootPath,
            staging,
            project.Definition
        );
        ContentPackEditorStorage.Save(snapshot);
        if (snapshot.Mod == null && !string.IsNullOrWhiteSpace(snapshot.Definition.BasePackID))
            PinInheritedPacks(snapshot);
        IReadOnlyList<string> warnings = await ContentEditorPackValidator.ValidateAsync(
            snapshot,
            progress,
            cancellationToken
        );
        return string.IsNullOrEmpty(snapshot.ArtworkConversionReport)
            ? warnings
            : warnings.Append(snapshot.ArtworkConversionReport).ToArray();
    }

    /// <summary>
    /// Records the exact parent releases used by the archive before validating its contents.
    /// </summary>
    /// <param name="snapshot">The staged derived pack whose manifest will be published.</param>
    private static void PinInheritedPacks(ContentPackEditorProject snapshot)
    {
        snapshot.Definition.InheritedPacks = snapshot
            .CreateResolver()
            .PackRootPaths.Skip(1)
            .Select(root =>
            {
                var parent = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                    Path.Combine(root, "pack.xml")
                );
                return new ContentPackDependency { ID = parent.ID, Version = parent.Version };
            })
            .ToList();
        ContentDefinitionSerializer.Serialize(
            Path.Combine(snapshot.ProjectRootPath, "pack.xml"),
            snapshot.Definition
        );
    }

    /// <summary>
    /// Copies staged files into an archive without blocking the UI for whole media files.
    /// </summary>
    /// <param name="staging">The validated staging directory.</param>
    /// <param name="packRoot">The staged pack layer that may contain editor history.</param>
    /// <param name="filePath">The temporary archive path.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The completion of archive creation.</returns>
    private static async Task WriteArchiveContentsAsync(
        string staging,
        string packRoot,
        string filePath,
        CancellationToken cancellationToken
    )
    {
        using FileStream output = new FileStream(
            filePath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            81920,
            true
        );
        using ZipArchive archive = new ZipArchive(output, ZipArchiveMode.Create);
        foreach (
            string source in Directory
                .EnumerateFiles(staging, "*", SearchOption.AllDirectories)
                .Where(source => !IsEditorFile(packRoot, source))
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            ZipArchiveEntry entry = archive.CreateEntry(
                Path.GetRelativePath(staging, source).Replace('\\', '/'),
                CompressionLevel.Fastest
            );
            using FileStream input = new FileStream(
                source,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                true
            );
            using Stream compressed = entry.Open();
            await input.CopyToAsync(compressed, 81920, cancellationToken);
            await Task.Yield();
        }
    }

    /// <summary>
    /// Identifies internal artwork history relative to the writable pack layer.
    /// </summary>
    /// <param name="packRoot">The writable pack layer inside the project or staged archive.</param>
    /// <param name="path">The path being considered for publication.</param>
    /// <returns>True for an editor history or backup file.</returns>
    internal static bool IsEditorFile(string packRoot, string path) =>
        Path.GetRelativePath(packRoot, path)
            .Replace('\\', '/')
            .StartsWith(ContentEditorAssetChange.EditorDirectory + "/", StringComparison.Ordinal);

    /// <summary>
    /// Locates the writable content layer inside the staged project.
    /// </summary>
    /// <param name="project">The source project that determines the package format.</param>
    /// <param name="staging">The staging directory containing its manifest.</param>
    /// <returns>The staging directory's pack-layer path.</returns>
    internal static string GetSnapshotPackRoot(ContentPackEditorProject project, string staging) =>
        project.Mod == null ? staging : Path.Combine(staging, "Content", "Pack");

    /// <summary>
    /// Replaces an archive only after all validation and compression have completed.
    /// </summary>
    /// <param name="temporaryFile">The completed temporary archive.</param>
    /// <param name="destination">The requested archive path.</param>
    private static void CommitArchive(string temporaryFile, string destination)
    {
        if (File.Exists(destination))
            File.Replace(temporaryFile, destination, null);
        else
            File.Move(temporaryFile, destination);
    }

    /// <summary>
    /// Rejects outputs inside the project so copies cannot recursively include themselves.
    /// </summary>
    /// <param name="project">The source project.</param>
    /// <param name="destination">The normalized output path.</param>
    private static void RejectNestedDestination(
        ContentPackEditorProject project,
        string destination
    )
    {
        ContentEditorPaths.VerifyWritableLocation(project.ContentRootPath, destination);
        if (ContentEditorPaths.Contains(project.ProjectRootPath, destination))
            throw new IOException("Choose an output outside the working content-pack folder.");
    }

    /// <summary>
    /// Creates a uniquely owned temporary folder for an output operation.
    /// </summary>
    /// <param name="parent">The staging parent directory.</param>
    /// <returns>The created staging directory.</returns>
    private static string CreateStagingDirectory(string parent)
    {
        string path = Path.Combine(parent, ".rebellion2-editor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Freezes document contents before asynchronously copying local media into an export snapshot.
    /// </summary>
    /// <param name="project">The source authoring project.</param>
    /// <param name="staging">The owned staging directory.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <param name="localFiles">An optional prefiltered set of authored files.</param>
    /// <param name="requireBuild">Whether this snapshot must be ready to run.</param>
    /// <param name="forExport">Require full validation of media shipped in a release archive.</param>
    /// <returns>The completion of the snapshot copy.</returns>
    internal static async Task WriteSnapshotAsync(
        ContentPackEditorProject project,
        string staging,
        CancellationToken cancellationToken,
        IEnumerable<string> localFiles = null,
        bool requireBuild = true,
        bool forExport = false
    )
    {
        foreach (ContentPackEditorDocument document in project.AllDocuments)
            project.ValidateDocument(document);
        string packStaging = GetSnapshotPackRoot(project, staging);
        var documents = project
            .Documents.Where(document =>
                (!document.IsInherited || document.IsDirty) && !document.InheritsAll
            )
            .Select(document =>
                (
                    Path: Path.Combine(packStaging, document.Address[5..]),
                    Text: document.AuthoredText
                )
            )
            .ToList();
        if (project.ModManifest is { } manifest)
        {
            manifest.VerifyUnchangedSources();
            documents.Add(
                (
                    Path.Combine(staging, Path.GetFileName(manifest.TargetPath)),
                    manifest.AuthoredText
                )
            );
        }
        string root = project.ProjectRootPath;
        var removed = project
            .RemovedDocumentPaths.Concat(
                project
                    .Documents.Where(document => document.InheritsAll)
                    .Select(document => document.TargetPath)
            )
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] files = (
            localFiles ?? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        ).ToArray();
        var markers = files
            .Where(ContentEditorCodeProject.IsWorkspaceMarker)
            .ToHashSet(StringComparer.Ordinal);
        string[] workspaces = markers
            .Select(Path.GetDirectoryName)
            .Where(folder =>
                folder != root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            )
            .Distinct(StringComparer.Ordinal)
            .Select(folder => folder + Path.DirectorySeparatorChar)
            .ToArray();
        string[] sources = files
            .Where(source =>
            {
                string relative = Path.GetRelativePath(root, source);
                string entry = relative.Split(Path.DirectorySeparatorChar)[0];
                // A workspace marker must never hide a runtime DLL from snapshot validation.
                bool runtimeDll =
                    relative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(
                        Path.GetDirectoryName(relative),
                        "Assemblies",
                        StringComparison.OrdinalIgnoreCase
                    );
                return !source.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)
                    && !source.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                    && !ModPackageStore.IsUnsupportedBuildFile(source)
                    && !entry.Equals(
                        ContentEditorPublishingStorage.DirectoryName,
                        StringComparison.OrdinalIgnoreCase
                    )
                    && (
                        project.Mod == null
                        || !entry.Equals("Source", StringComparison.OrdinalIgnoreCase)
                    )
                    && !markers.Contains(source)
                    && (
                        runtimeDll
                        || !workspaces.Any(folder =>
                            source.StartsWith(folder, StringComparison.Ordinal)
                        )
                    )
                    && !IsEditorFile(project.PackRootPath, source)
                    && !removed.Contains(source);
            })
            .ToArray();
        if (forExport && LaunchArguments.DisableVideos)
        {
            string video = sources.FirstOrDefault(path =>
                path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)
            );
            if (video != null)
                throw new InvalidDataException(
                    $"Cannot verify the video '{Path.GetRelativePath(root, video)}'. "
                        + "Enable video playback in the launcher and restart the editor before exporting or publishing this package."
                );
        }
        foreach (string source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string target = Path.Combine(staging, Path.GetRelativePath(root, source));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            using FileStream input = new FileStream(
                source,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                true
            );
            using FileStream output = new FileStream(
                target,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                true
            );
            await input.CopyToAsync(output, 81920, cancellationToken);
            await Task.Yield();
        }
        foreach (var document in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(document.Path));
            File.WriteAllText(document.Path, document.Text);
            await Task.Yield();
        }
        ContentEditorCodeProject.ValidateSnapshot(
            project,
            staging,
            cancellationToken,
            requireBuild
        );
    }
}
