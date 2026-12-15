using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        return Directory.Exists(root)
            ? Directory.EnumerateDirectories(root)
            : Enumerable.Empty<string>();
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
