using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Rebellion.Util.IO;
using UnityEngine;

/// <summary>
/// Stores installation ownership and resolved native parent releases for content loaders and installers.
/// </summary>
[Serializable]
internal sealed class ContentInstallationRegistry
{
    public int FormatVersion = 1;
    public ContentPackBinding[] PackBindings = Array.Empty<ContentPackBinding>();
    public string Revision = string.Empty;
    public InstalledModPackage[] Packages = Array.Empty<InstalledModPackage>();

    /// <summary>
    /// Reads the shared installation metadata without treating damaged parent records as an empty selection.
    /// </summary>
    /// <param name="contentRoot">The installed content directory.</param>
    /// <returns>The recorded installation, or a new empty registry when none exists.</returns>
    internal static ContentInstallationRegistry Read(string contentRoot)
    {
        string path = GetPath(contentRoot);
        if (!File.Exists(path))
            return new ContentInstallationRegistry();
        var registry = JsonUtility.FromJson<ContentInstallationRegistry>(
            AtomicTextFile.ReadAllText(path)
        );
        if (registry == null)
            throw new InvalidDataException(
                "The mod manager's pack dependency records could not be read."
            );
        registry.ValidatePackBindings();
        return registry;
    }

    /// <summary>
    /// Finds the assembly directories that the installer populated, including files now missing.
    /// </summary>
    /// <param name="contentRoot">The installed content directory.</param>
    /// <returns>Absolute assembly folders from the package file receipts.</returns>
    internal static HashSet<string> GetInstalledAssemblyDirectories(string contentRoot)
    {
        string root = ContentFileResolver.ResolveModsRootPath(contentRoot);
        return (Read(contentRoot).Packages ?? Array.Empty<InstalledModPackage>())
            .SelectMany(package => package?.Files ?? Array.Empty<InstalledModFile>())
            .Where(file => file?.Path?.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) == true)
            .Select(file => Path.GetDirectoryName(Path.Combine(root, file.Path)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Publishes a complete installation snapshot atomically under the installer's publication lease.
    /// </summary>
    /// <param name="contentRoot">The installed content directory.</param>
    internal void Write(string contentRoot)
    {
        ValidatePackBindings();
        AtomicTextFile.WriteAllText(GetPath(contentRoot), JsonUtility.ToJson(this, true));
    }

    /// <summary>
    /// Gets the recorded parent releases of one exact native pack release.
    /// </summary>
    /// <param name="id">The installed pack identifier.</param>
    /// <param name="version">The installed pack release.</param>
    /// <returns>The locked parent chain, or null when no chain has been recorded.</returns>
    internal IReadOnlyList<ContentPackDependency> GetPackDependencies(string id, string version) =>
        PackBindings
            ?.SingleOrDefault(binding => binding.ID == id && binding.Version == version)
            ?.Parents;

    /// <summary>
    /// Lists native releases retained by a completed installation transaction.
    /// </summary>
    /// <param name="contentRoot">The installed content directory.</param>
    /// <returns>The folders available for exact-version loading.</returns>
    internal static IEnumerable<string> GetRetainedReleaseFolders(string contentRoot)
    {
        string root = Path.Combine(GetStateRoot(contentRoot), "retained");
        return GetRetainedReleaseCopies(root).Select(copies => copies.First());
    }

    /// <summary>
    /// Groups retained releases with the most recently published copy first. A numbered
    /// sibling supersedes a locked folder without exposing two versions of the same release.
    /// </summary>
    /// <param name="root">The retained release directory.</param>
    /// <param name="release">An exact release key, or null for all retained releases.</param>
    /// <returns>Copies grouped by release key, with unrelated directory names left intact.</returns>
    internal static IEnumerable<IGrouping<string, string>> GetRetainedReleaseCopies(
        string root,
        string release = null
    )
    {
        IEnumerable<string> folders = Directory.Exists(root)
            ? Directory.EnumerateDirectories(root, release + "*")
            : Enumerable.Empty<string>();
        return folders
            .OrderByDescending(path => Path.GetExtension(path), StringComparer.Ordinal)
            .GroupBy(
                path =>
                    Regex.Replace(Path.GetFileName(path), @"\A([A-F0-9]{64})\.[0-9]{8}\z", "$1"),
                StringComparer.Ordinal
            )
            .Where(copies => release == null || copies.Key == release);
    }

    /// <summary>
    /// Names the next verified copy when the current folder is locked. Fixed-width suffixes
    /// preserve publication order independently of filesystem timestamps.
    /// </summary>
    /// <param name="current">The current managed release folder.</param>
    /// <returns>A higher-priority sibling of the locked release.</returns>
    internal static string NextRetainedReleaseFolder(string current)
    {
        string suffix = Path.GetExtension(current);
        int generation =
            suffix.Length == 0 ? 0 : int.Parse(suffix[1..], CultureInfo.InvariantCulture);
        if (generation == 99_999_999)
            throw new IOException("No more retained copies can be published for this release.");
        return Path.ChangeExtension(
            current,
            (generation + 1).ToString("D8", CultureInfo.InvariantCulture)
        );
    }

    /// <summary>
    /// Locates the shared metadata file without depending on a package transport.
    /// </summary>
    /// <param name="contentRoot">The installed content directory.</param>
    /// <returns>The installation registry path.</returns>
    internal static string GetPath(string contentRoot) =>
        Path.Combine(GetStateRoot(contentRoot), "installed.json");

    /// <summary>
    /// Locates installation metadata beside the shared Mods directory.
    /// </summary>
    /// <param name="contentRoot">The installed content directory.</param>
    /// <returns>The shared installation state directory.</returns>
    internal static string GetStateRoot(string contentRoot) =>
        Path.Combine(
            Directory.GetParent(ContentFileResolver.ResolveModsRootPath(contentRoot)).FullName,
            ".mod-manager"
        );

    /// <summary>
    /// Rejects unsupported, incomplete, or duplicate parent locks before consuming or publishing them.
    /// </summary>
    private void ValidatePackBindings()
    {
        if (
            FormatVersion > 1
            || PackBindings?.Any(binding =>
                string.IsNullOrEmpty(binding?.ID)
                || string.IsNullOrEmpty(binding.Version)
                || binding.Parents?.Any(parent =>
                    string.IsNullOrEmpty(parent?.ID) || string.IsNullOrEmpty(parent.Version)
                ) != false
            ) == true
            || PackBindings?.Select(binding => (binding.ID, binding.Version)).Distinct().Count()
                != PackBindings?.Length
        )
            throw new InvalidDataException(
                "The mod manager's pack dependency records could not be read."
            );
    }
}

/// <summary>
/// Locks a native pack's resolved parent releases independently of its authored manifest.
/// </summary>
[Serializable]
internal sealed class ContentPackBinding
{
    public string ID;
    public string Version;
    public ContentPackDependency[] Parents;
}
