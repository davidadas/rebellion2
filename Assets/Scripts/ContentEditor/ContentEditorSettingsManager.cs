using System;
using System.IO;
using System.Linq;
using Rebellion.Util.IO;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Stores application preferences independently of content packs and editor build locations.
/// </summary>
public sealed class ContentEditorSettingsManager
{
    private readonly string path;
    private readonly ContentEditorSettings defaults;

    /// <summary>
    /// Selects the user-profile settings file and optional preferences from an earlier installation.
    /// </summary>
    /// <param name="filePath">The profile's settings file.</param>
    /// <param name="initialSettings">Preferences used when no file has been saved.</param>
    public ContentEditorSettingsManager(
        string filePath,
        ContentEditorSettings initialSettings = null
    )
    {
        path = Path.GetFullPath(filePath ?? throw new ArgumentNullException(nameof(filePath)));
        defaults = initialSettings ?? new ContentEditorSettings();
    }

    /// <summary>
    /// Reads normalized application settings without changing any authored content.
    /// </summary>
    /// <returns>The current settings, or defaults when no usable file exists.</returns>
    public ContentEditorSettings Load()
    {
        ContentEditorSettings settings = new ContentEditorSettings();
        try
        {
            if (File.Exists(path))
            {
                JsonUtility.FromJsonOverwrite(AtomicTextFile.ReadAllText(path), settings);
            }
            else
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(defaults), settings);
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            GameLogger.Warning("Editor settings could not be read: " + exception.Message);
            settings = new ContentEditorSettings();
        }
        settings ??= new ContentEditorSettings();
        settings.Normalize();
        return settings;
    }

    /// <summary>
    /// Updates only the selected theme, preserving changes made by another editor window.
    /// </summary>
    /// <param name="mode">The requested presentation.</param>
    public void SaveColorMode(ContentEditorColorMode mode) =>
        Update(settings => settings.ColorMode = mode);

    /// <summary>
    /// Remembers which project editing tools the author chose to show.
    /// </summary>
    /// <param name="advanced">Whether to show the full editor.</param>
    public void SaveEditingMode(bool advanced) =>
        Update(settings => settings.AdvancedEditing = advanced);

    /// <summary>
    /// Remembers content zoom and pane width for the application profile.
    /// </summary>
    /// <param name="zoom">The content scale.</param>
    /// <param name="split">The navigation-pane width as a window fraction.</param>
    public void SaveLayout(float zoom, float split) =>
        Update(settings =>
        {
            settings.Zoom = zoom;
            settings.Split = split;
        });

    /// <summary>
    /// Remembers the source folder shared by the image and layer file pickers.
    /// </summary>
    /// <param name="directory">The folder of the last imported image.</param>
    internal void SaveImageImportDirectory(string directory) =>
        Update(settings => settings.ImageImportDirectory = directory);

    /// <summary>
    /// Records acknowledgement without affecting another window's presentation preferences.
    /// </summary>
    public void AcknowledgeAlphaNotice() =>
        Update(settings => settings.AlphaNoticeAcknowledged = true);

    /// <summary>
    /// Remembers the C# compatibility notice for this editor profile.
    /// </summary>
    internal void AcknowledgeCodeNotice() =>
        Update(settings => settings.CodeNoticeAcknowledged = true);

    /// <summary>
    /// Reads the latest preferences and atomically replaces their file after one change.
    /// </summary>
    /// <param name="change">The preference update.</param>
    private void Update(Action<ContentEditorSettings> change)
    {
        AtomicTextFile.UpdateAllText(
            path,
            () =>
            {
                ContentEditorSettings settings = Load();
                change(settings);
                settings.Normalize();
                return JsonUtility.ToJson(settings, true);
            }
        );
    }

    /// <summary>
    /// Remembers a successfully opened working folder without storing its project contents.
    /// </summary>
    /// <param name="folder">The local folder containing pack.xml.</param>
    public void RememberProject(string folder)
    {
        string path = Path.GetFullPath(folder);
        Update(settings =>
            settings.ProjectFolders = new[] { path }
                .Concat(settings.ProjectFolders)
                .Distinct(ContentEditorSettings.ProjectPaths)
                .ToArray()
        );
    }

    /// <summary>
    /// Keeps receipt-verified associations for older drafts without writing to projects or backups.
    /// </summary>
    /// <param name="links">Newly verified working folders.</param>
    internal void RememberReleases(ContentEditorLegacyRelease[] links) =>
        Update(settings =>
            settings.LegacyReleases = links
                .Concat(settings.LegacyReleases)
                .GroupBy(link => link.Folder, ContentEditorSettings.ProjectPaths)
                .Select(group => group.First())
                .ToArray()
        );

    /// <summary>
    /// Keeps the existing recent-project order when a project changes location.
    /// </summary>
    /// <param name="original">The old project path.</param>
    /// <param name="destination">The new working path.</param>
    internal void RelocateProject(string original, string destination) =>
        Update(settings =>
        {
            var comparer = ContentEditorSettings.ProjectPaths;
            settings.ProjectFolders = settings
                .ProjectFolders.Select(path => comparer.Equals(path, original) ? destination : path)
                .ToArray();
            foreach (var link in settings.LegacyReleases)
                if (comparer.Equals(link.Folder, original))
                    link.Folder = destination;
        });

    /// <summary>
    /// Removes a deleted working folder from the remembered projects.
    /// </summary>
    /// <param name="folder">The former local project folder.</param>
    internal void ForgetProject(string folder)
    {
        string path = Path.GetFullPath(folder);
        Update(settings =>
        {
            var comparer = ContentEditorSettings.ProjectPaths;
            settings.ProjectFolders = settings
                .ProjectFolders.Where(candidate => !comparer.Equals(candidate, path))
                .ToArray();
            settings.LegacyReleases = settings
                .LegacyReleases.Where(link => !comparer.Equals(link.Folder, path))
                .ToArray();
        });
    }
}

/// <summary>
/// Associates an older draft with the package verified for this folder and native identity.
/// </summary>
[Serializable]
internal sealed class ContentEditorLegacyRelease
{
    public string Folder;
    public string PackageID;
    public string ContentID;
    public bool IsPack;

    /// <summary>
    /// Checks the native identity and exact team listing verified for a working folder.
    /// </summary>
    /// <param name="id">The native content ID.</param>
    /// <param name="isPack">Whether the project is a game pack.</param>
    /// <param name="packageID">The qualified listing name.</param>
    /// <returns>Whether this draft still matches the previous receipt.</returns>
    internal bool Matches(string id, bool isPack, string packageID) =>
        ContentID == id && IsPack == isPack && PackageID == packageID;
}

/// <summary>
/// Defines presentation and acknowledgement preferences for the standalone editor.
/// </summary>
[Serializable]
public sealed class ContentEditorSettings
{
    internal static readonly StringComparer ProjectPaths =
        Path.DirectorySeparatorChar == '\\'
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    public ContentEditorColorMode ColorMode = ContentEditorColorMode.Dark;
    public bool AdvancedEditing = true;
    public float Zoom = 1;
    public float Split = 0.205f;
    public bool AlphaNoticeAcknowledged;
    public bool CodeNoticeAcknowledged;
    public string ImageImportDirectory;
    public string[] ProjectFolders = Array.Empty<string>();

    [SerializeField]
    internal ContentEditorLegacyRelease[] LegacyReleases =
        Array.Empty<ContentEditorLegacyRelease>();

    /// <summary>
    /// Finds a receipt previously verified for this working folder.
    /// </summary>
    /// <param name="folder">The remembered project path.</param>
    /// <returns>The verified link, when present.</returns>
    internal ContentEditorLegacyRelease FindRelease(string folder) =>
        LegacyReleases.FirstOrDefault(link =>
            ContentEditorSettings.ProjectPaths.Equals(link.Folder, folder)
        );

    /// <summary>
    /// Keeps persisted values within the same limits used by the workbench.
    /// </summary>
    public void Normalize()
    {
        LegacyReleases = (LegacyReleases ?? Array.Empty<ContentEditorLegacyRelease>())
            .Where(link =>
                !string.IsNullOrEmpty(link?.Folder) && !string.IsNullOrEmpty(link.PackageID)
            )
            .ToArray();
        ProjectFolders = (ProjectFolders ?? Array.Empty<string>())
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (!Enum.IsDefined(typeof(ContentEditorColorMode), ColorMode))
            ColorMode = ContentEditorColorMode.Dark;
        Zoom = float.IsNaN(Zoom) || float.IsInfinity(Zoom) ? 1 : Mathf.Clamp(Zoom, 0.65f, 1.75f);
        Split =
            float.IsNaN(Split) || float.IsInfinity(Split)
                ? 0.205f
                : Mathf.Clamp(Split, 0.15f, 0.65f);
    }
}
