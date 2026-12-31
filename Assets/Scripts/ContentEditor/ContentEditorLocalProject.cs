using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;

/// <summary>
/// Describes what the editor could read from a working folder during discovery.
/// </summary>
internal enum ContentEditorProjectState
{
    Ready,
    NeedsType,
    Missing,
    Unreadable,
}

/// <summary>
/// Describes one known local working folder without loading its inherited game content.
/// </summary>
internal sealed class ContentEditorLocalProject
{
    private readonly DateTime folderCreated;

    internal string Folder { get; }
    internal string ContentID { get; }
    internal string BackupFolder { get; }
    internal string Name { get; }
    internal string Version { get; }
    internal string PackageID { get; }
    internal string DraftID { get; }
    internal bool IsGamePack { get; }
    internal ContentEditorProjectState State { get; }
    internal bool CanOpen =>
        State is ContentEditorProjectState.Ready or ContentEditorProjectState.NeedsType;
    internal string Error =>
        State switch
        {
            ContentEditorProjectState.NeedsType => "Project type required",
            ContentEditorProjectState.Unreadable => "Couldn’t read this project",
            ContentEditorProjectState.Missing when BackupFolder != null =>
                "Project folder not found.",
            ContentEditorProjectState.Missing => "Project folder is unavailable",
            _ => null,
        };

    /// <summary>
    /// Captures display metadata for an available or missing project folder.
    /// </summary>
    /// <param name="folder">The local working folder.</param>
    /// <param name="name">The project name.</param>
    /// <param name="version">The authored version.</param>
    /// <param name="listing">The verified listing or an unverified legacy draft.</param>
    /// <param name="isGamePack">Whether the project defines a selectable game pack.</param>
    /// <param name="state">The outcome of reading the project manifest.</param>
    /// <param name="contentID">The native ID, when available.</param>
    /// <param name="backupFolder">The unique recovery copy for a missing project.</param>
    private ContentEditorLocalProject(
        string folder,
        string name,
        string version,
        (string PackageID, string DraftID) listing,
        bool isGamePack = false,
        ContentEditorProjectState state = ContentEditorProjectState.Ready,
        string contentID = null,
        string backupFolder = null
    )
    {
        Folder = folder;
        ContentID = contentID;
        BackupFolder = backupFolder;
        Name = name;
        Version = version;
        (PackageID, DraftID) = listing;
        IsGamePack = isGamePack;
        State = state;
        if (state == ContentEditorProjectState.Ready)
            folderCreated = Directory.GetCreationTimeUtc(folder);
    }

    /// <summary>
    /// Rejects a stale confirmation if the directory or its project identity has changed.
    /// </summary>
    internal void VerifyDeletionTarget()
    {
        ContentEditorLocalProject current = Read(Folder);
        if (
            State != ContentEditorProjectState.Ready
            || current.State != ContentEditorProjectState.Ready
            || current.folderCreated != folderCreated
            || current.ContentID != ContentID
            || current.IsGamePack != IsGamePack
            || current.Version != Version
            || current.Name != Name
        )
            throw new IOException("This project changed. Refresh Projects before deleting it.");
    }

    /// <summary>
    /// Preserves the release association when a working folder has moved to recovery.
    /// </summary>
    /// <param name="folder">The remembered path.</param>
    /// <param name="store">The local package store.</param>
    /// <param name="receipts">The installed packages used to check legacy links.</param>
    /// <param name="remembered">A previous receipt match for this folder.</param>
    /// <returns>Metadata for editing, recovery, or manual location.</returns>
    internal static ContentEditorLocalProject ReadForProjects(
        string folder,
        ModPackageStore store,
        IReadOnlyList<InstalledModPackage> receipts,
        ContentEditorLegacyRelease remembered = null
    )
    {
        if (!Directory.Exists(folder))
        {
            try
            {
                string backup = store.FindProjectBackup(folder, out _);
                if (backup != null)
                {
                    var info = Read(backup, receipts, remembered);
                    if (info.Error == null)
                        return new ContentEditorLocalProject(
                            folder,
                            info.Name,
                            info.Version,
                            (info.PackageID, info.DraftID),
                            state: ContentEditorProjectState.Missing,
                            contentID: info.ContentID,
                            isGamePack: info.IsGamePack,
                            backupFolder: backup
                        );
                }
            }
            catch (Exception error)
                when (error
                        is IOException
                            or InvalidDataException
                            or UnauthorizedAccessException
                            or InvalidOperationException
                            or ArgumentException
                            or XmlException
                            or FormatException
                )
            {
                return Read(folder, receipts, remembered);
            }
        }
        return Read(folder, receipts, remembered);
    }

    /// <summary>
    /// Reads only pack metadata and the optional publishing link for a remembered folder.
    /// </summary>
    /// <param name="folder">The remembered working folder.</param>
    /// <param name="receipts">The installed packages used to check legacy links.</param>
    /// <param name="remembered">A previous receipt match for this folder.</param>
    /// <returns>The project metadata, retaining unavailable folders with a visible explanation.</returns>
    internal static ContentEditorLocalProject Read(
        string folder,
        IReadOnlyList<InstalledModPackage> receipts = null,
        ContentEditorLegacyRelease remembered = null
    )
    {
        try
        {
            string manifest = ContentPackageManifest.Find(folder, ContentPackageType.GamePack);
            ContentPackageType type = ContentPackageManifest.ReadType(manifest);
            if (type == ContentPackageType.Unknown)
                return new ContentEditorLocalProject(
                    folder,
                    Path.GetFileName(folder),
                    string.Empty,
                    default,
                    state: ContentEditorProjectState.NeedsType
                );
            if (type == ContentPackageType.Mod)
            {
                ContentModDefinition mod = ContentFileResolver.ReadValidatedMod(folder);
                return new ContentEditorLocalProject(
                    folder,
                    mod.DisplayName,
                    mod.Version,
                    ContentEditorPublishingStorage.ReadListing(
                        folder,
                        mod.ID,
                        false,
                        receipts,
                        remembered
                    ),
                    contentID: mod.ID
                );
            }
            ContentPackDefinition definition =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(manifest);
            return new ContentEditorLocalProject(
                folder,
                definition.DisplayName,
                definition.Version,
                ContentEditorPublishingStorage.ReadListing(
                    folder,
                    definition.ID,
                    true,
                    receipts,
                    remembered
                ),
                contentID: definition.ID,
                isGamePack: true
            );
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or InvalidDataException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or XmlException
                        or InvalidOperationException
            )
        {
            return new ContentEditorLocalProject(
                folder,
                Path.GetFileName(folder),
                string.Empty,
                default,
                state: ContentPackageManifest.Exists(folder)
                    ? ContentEditorProjectState.Unreadable
                    : ContentEditorProjectState.Missing
            );
        }
    }

    /// <summary>
    /// Uses the open project's live identity so unsaved name and version edits remain visible.
    /// </summary>
    /// <param name="project">The current working project.</param>
    /// <param name="receipts">The installed packages used to check legacy links.</param>
    /// <param name="remembered">A previous receipt match for this folder.</param>
    /// <returns>The current project's metadata.</returns>
    internal static ContentEditorLocalProject FromProject(
        ContentPackEditorProject project,
        IReadOnlyList<InstalledModPackage> receipts = null,
        ContentEditorLegacyRelease remembered = null
    ) =>
        new(
            project.ProjectRootPath,
            project.DisplayName,
            project.Version,
            ContentEditorPublishingStorage.ReadListing(
                project.ProjectRootPath,
                project.ID,
                project.Mod == null,
                receipts,
                remembered
            ),
            contentID: project.ID,
            isGamePack: project.Mod == null
        );
}
