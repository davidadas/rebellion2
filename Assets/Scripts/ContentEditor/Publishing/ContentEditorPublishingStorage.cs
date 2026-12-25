using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Rebellion.Util.IO;
using UnityEngine;

/// <summary>
/// Keeps release drafts and their icon inside the editable project, separate from game content.
/// </summary>
internal static class ContentEditorPublishingStorage
{
    internal const string DirectoryName = ".publishing";

    /// <summary>
    /// Reads a saved publishing draft or derives initial listing text from the pack identity.
    /// </summary>
    /// <param name="project">The editable pack.</param>
    /// <returns>The editable publishing draft.</returns>
    internal static ContentEditorPublishingSettings Load(ContentPackEditorProject project)
    {
        string path = Path.Combine(project.ProjectRootPath, DirectoryName, "settings.json");
        ContentEditorPublishingSettings settings = File.Exists(path)
            ? JsonUtility.FromJson<ContentEditorPublishingSettings>(
                AtomicTextFile.ReadAllText(path)
            )
            : new ContentEditorPublishingSettings
            {
                PackageName = Regex.Replace(project.ID, "[^A-Za-z0-9_]", "_"),
                Readme = "# " + project.DisplayName + "\n\n",
            };
        if (settings == null)
            throw new InvalidDataException("The publishing draft could not be read.");
        settings.IconPath = File.Exists(
            Path.Combine(project.ProjectRootPath, DirectoryName, "icon.png")
        )
            ? Path.Combine(project.ProjectRootPath, DirectoryName, "icon.png")
            : string.Empty;
        return settings;
    }

    /// <summary>
    /// Persists a publishing draft without changing the authored game definitions.
    /// </summary>
    /// <param name="project">The owning editable pack.</param>
    /// <param name="settings">The current publishing fields.</param>
    internal static void Save(
        ContentPackEditorProject project,
        ContentEditorPublishingSettings settings
    )
    {
        string folder = Path.Combine(project.ProjectRootPath, DirectoryName);
        string path = Path.Combine(folder, "settings.json");
        ContentEditorPaths.VerifyWritePath(project, path, projectFolder: true);
        Directory.CreateDirectory(folder);
        if (!string.IsNullOrWhiteSpace(settings.IconPath))
        {
            byte[] icon = ReadIcon(settings.IconPath);
            string destination = Path.Combine(folder, "icon.png");
            ContentEditorPaths.VerifyWritePath(project, destination, projectFolder: true);
            ContentPackEditorStorage.WriteBytesAtomically(destination, icon);
        }
        ContentEditorPublishingSettings copy =
            JsonUtility.FromJson<ContentEditorPublishingSettings>(JsonUtility.ToJson(settings));
        copy.IconPath = string.Empty;
        ContentPackEditorStorage.WriteBytesAtomically(
            path,
            System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(copy, true))
        );
        settings.IconPath = File.Exists(Path.Combine(folder, "icon.png"))
            ? Path.Combine(folder, "icon.png")
            : string.Empty;
    }

    /// <summary>
    /// Stores a confirmed icon without changing its imported source or the listing fields.
    /// </summary>
    /// <param name="project">The editable project receiving the icon.</param>
    /// <param name="bytes">The confirmed 256 by 256 PNG.</param>
    /// <returns>The project-owned icon path.</returns>
    internal static string SaveIcon(ContentPackEditorProject project, byte[] bytes)
    {
        ValidateIcon(bytes);
        string path = Path.Combine(project.ProjectRootPath, DirectoryName, "icon.png");
        ContentEditorPaths.VerifyWritePath(project, path, projectFolder: true);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        ContentPackEditorStorage.WriteBytesAtomically(path, bytes);
        return path;
    }

    /// <summary>
    /// Reads and checks the exact icon bytes that will be included in a release.
    /// </summary>
    /// <param name="path">The icon selected by the author.</param>
    /// <returns>The validated PNG bytes.</returns>
    internal static byte[] ReadIcon(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        ValidateIcon(bytes);
        return bytes;
    }

    /// <summary>
    /// Checks encoded icon data before writing a draft or creating a release.
    /// </summary>
    /// <param name="bytes">The complete candidate PNG.</param>
    private static void ValidateIcon(byte[] bytes)
    {
        byte[] signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
        if (bytes.Length < signature.Length)
            throw new InvalidDataException("The package icon must be a PNG image.");
        for (int i = 0; i < signature.Length; i++)
            if (bytes[i] != signature[i])
                throw new InvalidDataException("The package icon must be a PNG image.");
        Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (
                !ImageConversion.LoadImage(texture, bytes, true)
                || texture.width != 256
                || texture.height != 256
            )
                throw new InvalidDataException(
                    "The package icon must be exactly 256 × 256 pixels."
                );
        }
        finally
        {
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(texture);
            else
                UnityEngine.Object.DestroyImmediate(texture);
        }
    }

    /// <summary>
    /// Reconstructs the listing from an exported package while its files are still staged.
    /// </summary>
    /// <param name="folder">The newly extracted native project.</param>
    /// <param name="archive">The extracted release containing the listing.</param>
    /// <param name="content">The validated project identity.</param>
    /// <param name="package">The selected team listing.</param>
    internal static void ImportListing(
        string folder,
        string archive,
        InstalledModContent content,
        ThunderstorePackage package
    )
    {
        string target = Path.Combine(folder, DirectoryName);
        if (Directory.Exists(target) || File.Exists(target))
            throw new InvalidDataException("The release contains private publishing data.");
        string manifestPath = Path.Combine(archive, "manifest.json");
        if (!File.Exists(manifestPath))
            throw new InvalidDataException(
                "Import requires a project exported with its Thunderstore listing."
            );
        var manifest = JsonUtility.FromJson<ThunderstorePackageExporter.Manifest>(
            File.ReadAllText(manifestPath)
        );
        string changes = Path.Combine(archive, "CHANGELOG.md");
        var settings = new ContentEditorPublishingSettings
        {
            TeamName = package.owner,
            PackageName = manifest.name,
            WebsiteUrl = manifest.website_url,
            Description = manifest.description,
            Dependencies = string.Join("\n", manifest.dependencies ?? Array.Empty<string>()),
            Readme = File.ReadAllText(Path.Combine(archive, "README.md")),
            Changelog = File.Exists(changes) ? File.ReadAllText(changes) : string.Empty,
        };
        byte[] icon = ReadIcon(Path.Combine(archive, "icon.png"));
        Directory.CreateDirectory(target);
        File.WriteAllBytes(Path.Combine(target, "icon.png"), icon);
        File.WriteAllText(
            Path.Combine(target, "settings.json"),
            JsonUtility.ToJson(settings, true)
        );
        WriteRelease(folder, content.ID, content.IsPack, settings);
    }

    /// <summary>
    /// Records a successful upload independently of later changes to the draft listing.
    /// </summary>
    /// <param name="project">The released native project.</param>
    /// <param name="settings">The listing that was published.</param>
    internal static void RecordRelease(
        ContentPackEditorProject project,
        ContentEditorPublishingSettings settings
    )
    {
        ContentEditorPaths.VerifyWritePath(
            project,
            Path.Combine(project.ProjectRootPath, DirectoryName, "release.json"),
            projectFolder: true
        );
        WriteRelease(project.ProjectRootPath, project.ID, project.Mod == null, settings);
    }

    /// <summary>
    /// Stores the native identity that owns a published listing.
    /// </summary>
    /// <param name="folder">The working folder or import staging directory.</param>
    /// <param name="id">The native content ID.</param>
    /// <param name="isPack">Whether the native content is a game pack.</param>
    /// <param name="settings">The released listing.</param>
    private static void WriteRelease(
        string folder,
        string id,
        bool isPack,
        ContentEditorPublishingSettings settings
    )
    {
        var link = new ReleaseLink
        {
            ContentID = id,
            IsPack = isPack,
            TeamName = settings.TeamName,
            PackageName = settings.PackageName,
        };
        AtomicTextFile.WriteAllText(
            Path.Combine(folder, DirectoryName, "release.json"),
            JsonUtility.ToJson(link, true)
        );
    }

    /// <summary>
    /// Checks whether a project carries its own release record from import or publication.
    /// </summary>
    /// <param name="folder">The folder containing the native manifest.</param>
    /// <returns>Whether this folder has a recorded release.</returns>
    internal static bool HasRecordedRelease(string folder) =>
        File.Exists(Path.Combine(folder, DirectoryName, "release.json"));

    /// <summary>
    /// Resolves a release recorded at import or publication. Older drafts need a matching
    /// installation receipt for the same native content before they can identify a release.
    /// </summary>
    /// <param name="folder">The authored project folder.</param>
    /// <param name="id">The current native ID.</param>
    /// <param name="isPack">Whether this project is a game pack.</param>
    /// <param name="receipts">The installed packages available to verify a legacy draft.</param>
    /// <param name="remembered">A previous receipt match for the same folder.</param>
    /// <returns>The verified listing or the draft identity still requiring a matching release.</returns>
    internal static (string PackageID, string DraftID) ReadListing(
        string folder,
        string id,
        bool isPack,
        IReadOnlyList<InstalledModPackage> receipts,
        ContentEditorLegacyRelease remembered = null
    )
    {
        string path = Path.Combine(folder, DirectoryName, "release.json");
        bool recorded = File.Exists(path);
        if (!recorded)
        {
            path = Path.Combine(folder, DirectoryName, "settings.json");
            if (!File.Exists(path))
                return default;
        }
        try
        {
            var link = JsonUtility.FromJson<ReleaseLink>(AtomicTextFile.ReadAllText(path));
            if (link == null)
                return default;
            ThunderstorePackage.ValidateName(link.TeamName, "publishing team");
            ThunderstorePackage.ValidateName(link.PackageName, "package name");
            string key = link.TeamName + "-" + link.PackageName;
            if (recorded)
                return link.ContentID == id && link.IsPack == isPack ? (key, null) : default;
            if (remembered?.Matches(id, isPack, key) == true)
                return (key, null);
            return
                receipts != null
                && receipts.Any(receipt =>
                    !receipt.Local
                    && receipt.PackageID == key
                    && receipt.Content.Length == 1
                    && receipt.Content[0].ID == id
                    && receipt.Content[0].IsPack == isPack
                )
                ? (key, null)
                : (null, key);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or InvalidDataException
                        or UnauthorizedAccessException
                        or ArgumentException
            )
        {
            return default;
        }
    }

    [Serializable]
    private sealed class ReleaseLink
    {
        public string ContentID;
        public bool IsPack;
        public string TeamName;
        public string PackageName;
    }
}
