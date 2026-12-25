using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>
/// Describes a published community package using Thunderstore's catalog field names.
/// </summary>
[Serializable]
public sealed class ThunderstorePackage
{
    public string name;
    public string full_name;
    public string owner;
    public string package_url;
    public string date_updated;
    public string date_created;
    public string[] categories;
    public bool is_deprecated;
    public bool has_nsfw_content;
    public int rating_score;
    public ThunderstorePackageVersion[] versions;

    public ThunderstorePackageVersion Latest => versions?.FirstOrDefault();

    public string DisplayName => name?.Replace('_', ' ');

    /// <summary>
    /// Validates a public package path segment before accepting catalog data.
    /// </summary>
    /// <param name="value">The author or package segment.</param>
    /// <param name="label">The field being checked.</param>
    public static void ValidateName(string value, string label)
    {
        if (!IsValidName(value))
            throw new InvalidDataException("The listing contains an invalid " + label + ".");
    }

    /// <summary>
    /// Checks a namespace or package-name segment using the catalog's accepted syntax.
    /// </summary>
    /// <param name="value">The segment to check.</param>
    /// <returns>Whether the segment contains only supported name characters.</returns>
    public static bool IsValidName(string value) =>
        !string.IsNullOrWhiteSpace(value) && Regex.IsMatch(value, "^[A-Za-z0-9_-]+$");

    /// <summary>
    /// Checks the numeric distribution version used by Thunderstore.
    /// </summary>
    /// <param name="version">The distribution release version.</param>
    public static void ValidateVersion(string version)
    {
        if (
            !System.Version.TryParse(version, out System.Version parsed)
            || parsed.Build < 0
            || parsed.Revision >= 0
        )
            throw new InvalidDataException("The listing contains an invalid package version.");
    }
}

/// <summary>
/// Describes one downloadable package release independently of its authored content version.
/// </summary>
[Serializable]
public sealed class ThunderstorePackageVersion
{
    public string version_number;
    public string description;
    public string download_url;
    public string icon;
    public long file_size;
    public long downloads;
    public string[] dependencies;
}

/// <summary>
/// Records the files and native content identities owned by one installed package.
/// </summary>
[Serializable]
public sealed class InstalledModPackage
{
    public bool IsDevelopment => Content.Length == 1 && Content[0].ProjectRoot != null;
    public string ReleaseID => PackageID + "-" + Version;

    /// <summary>
    /// Groups a project with its installed releases only in the Library.
    /// </summary>
    public string LibraryID => InstalledPackageID ?? PackageID;

    [NonSerialized]
    internal string InstalledPackageID;

    // Only discovery sets this. A locally imported ZIP still belongs to the installer.
    [NonSerialized]
    internal bool IsLooseProject;

    public string ProjectFolder => IsDevelopment ? Content[0].ProjectFolder : null;

    public string PackageID;
    public string Name;
    public string Author;
    public string Version;
    public string Description;
    public string Website;
    public string[] Dependencies = Array.Empty<string>();
    public InstalledModContent[] Content = Array.Empty<InstalledModContent>();
    public InstalledModFile[] Files = Array.Empty<InstalledModFile>();
    public bool Local;
}

/// <summary>
/// Identifies an installed add-on or selectable pack and its native requirements.
/// </summary>
[Serializable]
public sealed class InstalledModContent
{
    public string ID;
    public string Version;
    public string DisplayName;
    public string Folder;

    [NonSerialized]
    public string ProjectRoot;
    public string ProjectFolder => ProjectRoot == null ? null : Path.GetFileName(ProjectRoot);

    public string BasePackID;
    public string BasePackVersion;
    public bool IsPack;

    /// <summary>
    /// Validated add-ons without a pack requirement are installed once for all packs.
    /// </summary>
    public bool SupportsAllPacks =>
        !IsPack && string.IsNullOrEmpty(BasePackID) && string.IsNullOrEmpty(BasePackVersion);

    /// <summary>
    /// Matches the selected working folder across edits or the selected installed release.
    /// </summary>
    /// <param name="version">The remembered version, if pinned.</param>
    /// <param name="projectFolder">The selected directory name, if using a project.</param>
    /// <returns>Whether this copy owns the selection.</returns>
    public bool MatchesSelection(string version, string projectFolder) =>
        string.IsNullOrEmpty(projectFolder)
            ? ProjectRoot == null && (string.IsNullOrEmpty(version) || version == Version)
            : ProjectFolder == projectFolder;

    /// <summary>
    /// Checks whether the add-on can participate in this pack release.
    /// </summary>
    /// <param name="id">The selected game pack ID.</param>
    /// <param name="version">The selected game pack release.</param>
    /// <returns>Whether this mod supports the selected release.</returns>
    public bool SupportsPack(string id, string version) =>
        !IsPack && (SupportsAllPacks || BasePackID == id && BasePackVersion == version);
}

/// <summary>
/// Stores the checksum used to detect local edits before replacing a managed file.
/// </summary>
[Serializable]
public sealed class InstalledModFile
{
    public string Path;
    public string SHA256;
}
