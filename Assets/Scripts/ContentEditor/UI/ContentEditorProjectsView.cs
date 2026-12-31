using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Combines published releases with the working folders that own them.
/// </summary>
public sealed class ContentEditorProjectsView : MonoBehaviour
{
    private const string _editLabel = "Edit";

    [SerializeField]
    private RectTransform publishedHeader;

    [SerializeField]
    private ScrollAreaLayout localScroll;

    [SerializeField]
    private ContentEditorProjectRowView localTemplate;

    [SerializeField]
    private TMP_Text localStatus;

    [SerializeField]
    private TMP_Text publishedStatus;

    [SerializeField]
    private Button refresh;

    [SerializeField]
    private Button connect;

    [SerializeField]
    private UICheckboxView showDeprecated;

    private ListView<ContentEditorProjectRowView> localRows;
    private (
        string Folder,
        ContentEditorProjectState? State,
        string Backup,
        string ID,
        string Version
    )[] rowTargets;
    private ContentEditorLocalProject[] local = Array.Empty<ContentEditorLocalProject>();
    private ThunderstorePackage[] published = Array.Empty<ThunderstorePackage>();
    private ContentPackEditorProject current;
    private ContentEditorLocalProject currentEntry;
    private bool localError;
    private bool editingEnabled = true;
    private bool connected;
    private bool publishedStatusOverride;
    private bool bound;
    internal event Action<string> OpenRequested;
    internal event Action<string> ForgetRequested;
    internal event Action<string> ShowFolderRequested;
    internal event Action<ThunderstorePackage> ImportRequested;
    internal event Action<ContentEditorLocalProject> RestoreRequested;
    internal event Action<string> PublishRequested;
    internal event Action<string> PackagePageRequested;
    internal event Action<ContentEditorLocalProject> DeleteRequested;
    internal event Action<ThunderstorePackage> ManagePublishedRequested;
    internal event Action ConnectRequested;
    internal event Action RefreshRequested;

    /// <summary>
    /// Connects authored list and account controls once.
    /// </summary>
    private void Awake() => Bind();

    /// <summary>
    /// Connects list sizing and button actions for runtime and authoring previews.
    /// </summary>
    private void Bind()
    {
        if (bound)
            return;
        if (
            localScroll == null
            || localTemplate == null
            || localStatus == null
            || publishedStatus == null
            || refresh == null
            || connect == null
            || showDeprecated == null
        )
            throw new MissingReferenceException(name + " has an incomplete project list.");
        localRows = new ListView<ContentEditorProjectRowView>(
            localScroll.ScrollArea,
            localTemplate,
            "LocalProject"
        );
        localScroll.WidthChanged += Render;
        refresh.onClick.AddListener(RequestRefresh);
        connect.onClick.AddListener(RequestConnection);
        showDeprecated.ValueChanged += HandleDeprecatedChanged;
        bound = true;
    }

    /// <summary>
    /// Reflows the project list to the space remaining at the application content scale.
    /// </summary>
    /// <param name="pageSize">The logical dimensions of the projects page.</param>
    internal void SetViewport(Vector2 pageSize)
    {
        int width = Mathf.FloorToInt(pageSize.x);
        int height = Mathf.Max(1, Mathf.FloorToInt(pageSize.y) - 126);
        UILayout.SetSourceRect((RectTransform)transform, 0, 98, width, height);
        UILayout.SetSourceRect(publishedHeader, 0, 0, width, 36);
        UILayout.SetSourceRect(publishedStatus.rectTransform, 0, 0, Mathf.Max(1, width - 340), 36);
        publishedStatus.alignment = TextAlignmentOptions.MidlineLeft;
        UILayout.SetSourceRect(localStatus.rectTransform, 0, 40, width, 32);
        UILayout.SetSourceRect(
            (RectTransform)localScroll.transform,
            0,
            72,
            width + 16,
            Mathf.Max(1, height - 72)
        );
        Render();
    }

    /// <summary>
    /// Keeps the live editor represented without rebuilding it when returning from the overview.
    /// </summary>
    /// <param name="project">The currently open project, when present.</param>
    /// <param name="receipts">Installed release identities for legacy working folders.</param>
    /// <param name="remembered">A previous receipt match for this folder.</param>
    internal void SetCurrentProject(
        ContentPackEditorProject project,
        IReadOnlyList<InstalledModPackage> receipts = null,
        ContentEditorLegacyRelease remembered = null
    )
    {
        Bind();
        current = project;
        currentEntry =
            project?.IsInstalled == false
                ? ContentEditorLocalProject.FromProject(project, receipts, remembered)
                : null;
        Render();
    }

    /// <summary>
    /// Replaces local metadata without opening project documents or changing their files.
    /// </summary>
    /// <param name="projects">The remembered folders and their availability.</param>
    internal void RenderLocal(ContentEditorLocalProject[] projects)
    {
        Bind();
        local = projects;
        Render();
    }

    /// <summary>
    /// Shows the current team's published packages or the explicit disconnected state.
    /// </summary>
    /// <param name="packages">The connected team's package metadata.</param>
    /// <param name="isConnected">Whether a publishing connection is active.</param>
    internal void RenderPublished(ThunderstorePackage[] packages, bool isConnected)
    {
        Bind();
        connected = isConnected;
        published = isConnected ? packages : Array.Empty<ThunderstorePackage>();
        connect.gameObject.SetActive(!isConnected);
        refresh.gameObject.SetActive(isConnected);
        showDeprecated.gameObject.SetActive(isConnected);
        publishedStatusOverride = false;
        Render();
    }

    /// <summary>
    /// Reports a local-folder registry problem without discarding the current editor.
    /// </summary>
    /// <param name="message">The registry operation result.</param>
    /// <param name="isError">Whether the operation failed.</param>
    internal void ShowLocalStatus(string message, bool isError = false)
    {
        localError = isError;
        SetStatus(localStatus, message, isError);
    }

    /// <summary>
    /// Reports loading, empty, or failed published-package queries beside their list.
    /// </summary>
    /// <param name="message">The query result.</param>
    /// <param name="isError">Whether the query failed.</param>
    internal void ShowPublishedStatus(string message, bool isError = false)
    {
        publishedStatusOverride = true;
        SetStatus(publishedStatus, message, isError);
    }

    /// <summary>
    /// Keeps one published-package refresh active without disabling local projects.
    /// </summary>
    /// <param name="value">Whether a remote refresh is running.</param>
    internal void SetBusy(bool value)
    {
        refresh.interactable = !value;
        if (value)
            ShowPublishedStatus("Loading published packages…");
    }

    /// <summary>
    /// Protects project opening and publishing while installed content files are changing.
    /// </summary>
    /// <param name="enabled">Whether authoring actions may use the installed content.</param>
    internal void SetEditingEnabled(bool enabled)
    {
        if (editingEnabled == enabled)
            return;
        editingEnabled = enabled;
        Render();
    }

    /// <summary>
    /// Combines remembered folders with the open project's live metadata.
    /// </summary>
    /// <returns>Local mods followed by game packs, with the working copy first within its type.</returns>
    private ContentEditorLocalProject[] GetLocalProjects()
    {
        IEnumerable<ContentEditorLocalProject> projects =
            currentEntry != null
                ? new[] { currentEntry }.Concat(
                    local.Where(item => item.Folder != currentEntry.Folder)
                )
                : local;
        return projects.OrderBy(item => item.IsGamePack).ToArray();
    }

    /// <summary>
    /// Shows a published release alongside its local project, retaining independent working folders.
    /// </summary>
    private void Render()
    {
        if (!bound)
            return;
        var projects = GetLocalProjects();
        var byPackage = published.ToDictionary(item => item.full_name, StringComparer.Ordinal);
        var drafts = projects
            .Where(item => item.DraftID != null)
            .Select(item => item.DraftID)
            .ToHashSet(StringComparer.Ordinal);
        var folderLabels = projects
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group.Select(item => (item, label: DistinctFolder(item, group))))
            .ToDictionary(entry => entry.item, entry => entry.label);
        var rows = new List<(ContentEditorLocalProject local, ThunderstorePackage release)>();
        // Keep local actions in place when the team's listings arrive.
        foreach (var item in projects)
        {
            var release =
                item.PackageID == null ? null : byPackage.GetValueOrDefault(item.PackageID);
            rows.Add((item, release));
        }
        var linked = projects.Select(item => item.PackageID).ToHashSet(StringComparer.Ordinal);
        foreach (var release in published)
            if (
                !linked.Contains(release.full_name)
                && (!release.is_deprecated || showDeprecated.IsChecked)
            )
                rows.Add((null, release));

        // Unity sends the click on release. Retire buttons before a slot changes owners.
        var targets = rows.Select(row =>
                (
                    row.local?.Folder,
                    row.local?.State,
                    row.local?.BackupFolder,
                    row.local == null ? row.release.full_name : row.local.ContentID,
                    row.local == null ? row.release.Latest.version_number : row.local.Version
                )
            )
            .ToArray();
        for (int i = 0; i < (rowTargets?.Length ?? 0); i++)
        {
            if (i < targets.Length && targets[i] == rowTargets[i])
                continue;
            localRows.ClearFrom(i);
            break;
        }
        rowTargets = targets;
        if (!localError)
            ShowLocalStatus(rows.Count == 0 ? "Projects you create or open appear here." : "");
        if (!publishedStatusOverride)
            SetStatus(
                publishedStatus,
                connected ? "Thunderstore" : "Projects on this device",
                false
            );
        int pitch = ContentEditorProjectRowView.Height + ContentEditorProjectRowView.Gap;
        localRows.Render(
            rows,
            Mathf.Max(0, rows.Count * pitch - ContentEditorProjectRowView.Gap),
            38,
            false,
            pitch,
            (row, entry, index) =>
            {
                var (item, release) = entry;
                bool active = item != null && current?.ProjectRootPath == item.Folder;
                bool unavailable = item?.CanOpen == false;
                string state =
                    release != null ? (release.is_deprecated ? "Deprecated" : "Published")
                    : unavailable ? string.Empty
                    : item.PackageID != null ? "Local copy"
                    : "Local only";
                string folderLabel =
                    item != null && folderLabels.TryGetValue(item, out string label) ? label : null;
                bool possibleMatch = item == null && drafts.Contains(release.full_name);
                string subtitle = possibleMatch
                    ? $"{release.owner}  ·  v{release.Latest.version_number}  ·  Import will check your local draft first."
                    : Describe(item, release, folderLabel, active);
                (string Label, Action Run) primary = item?.State switch
                {
                    null => ("Import", () => ImportRequested?.Invoke(release)),
                    ContentEditorProjectState.Missing when item.BackupFolder != null => (
                        "Restore and open",
                        () => RestoreRequested?.Invoke(item)
                    ),
                    ContentEditorProjectState.Missing => (
                        "Locate folder…",
                        () => OpenRequested?.Invoke(item.Folder)
                    ),
                    ContentEditorProjectState.Unreadable => (
                        "Show folder",
                        () => ShowFolderRequested?.Invoke(item.Folder)
                    ),
                    _ => (_editLabel, () => OpenRequested?.Invoke(item.Folder)),
                };
                (string Label, Action Run) secondary = item?.State switch
                {
                    ContentEditorProjectState.Missing => (
                        "Forget",
                        () => ForgetRequested?.Invoke(item.Folder)
                    ),
                    ContentEditorProjectState.Ready => (
                        "Publish…",
                        () => PublishRequested?.Invoke(item.Folder)
                    ),
                    _ => default,
                };
                row.Render(
                    item?.Name ?? release.DisplayName,
                    subtitle,
                    state,
                    primary.Label,
                    editingEnabled ? primary.Run : null,
                    secondary.Label,
                    editingEnabled ? secondary.Run : null,
                    "…",
                    release != null || item?.CanOpen == true
                        ? () => ShowActions(row.More, item, release)
                        : null,
                    showError: unavailable,
                    published: release?.is_deprecated == false
                );
                row.SetLayout(
                    index * pitch,
                    Mathf.Max(1, Mathf.FloorToInt(localScroll.ScrollArea.ViewportWidth))
                );
            }
        );
    }

    /// <summary>
    /// Shows enough of each path to distinguish equally named working folders.
    /// </summary>
    /// <param name="item">The folder being described.</param>
    /// <param name="copies">The projects sharing a display name.</param>
    /// <returns>The shortest distinct path suffix.</returns>
    private static string DistinctFolder(
        ContentEditorLocalProject item,
        IEnumerable<ContentEditorLocalProject> copies
    )
    {
        string suffix = Path.GetFileName(item.Folder);
        string parent = Path.GetDirectoryName(item.Folder);
        while (
            !string.IsNullOrEmpty(parent)
            && copies.Any(other =>
                other != item
                && other.Folder.EndsWith(
                    Path.DirectorySeparatorChar + suffix,
                    StringComparison.Ordinal
                )
            )
        )
        {
            suffix = Path.Combine(Path.GetFileName(parent), suffix);
            parent = Path.GetDirectoryName(parent);
        }
        return suffix;
    }

    /// <summary>
    /// Presents the local folder, recovery state and published version without implying that drafts have been released.
    /// </summary>
    /// <param name="item">The local project, if present.</param>
    /// <param name="release">The team's current listing, if available.</param>
    /// <param name="folderLabel">The part of the path that distinguishes duplicate names.</param>
    /// <param name="active">Whether this is the current working project.</param>
    /// <returns>The secondary line below the project name.</returns>
    private static string Describe(
        ContentEditorLocalProject item,
        ThunderstorePackage release,
        string folderLabel,
        bool active
    )
    {
        if (item == null)
            return $"{release.owner}  ·  v{release.Latest.version_number}  ·  No local copy";
        string info;
        if (item.BackupFolder != null)
            info = $"Project folder not found.  Backup v{item.Version} available.";
        else if (!item.CanOpen)
            return $"{item.Error}  ·  {item.Folder}";
        else if (item.Error != null)
            info = item.Error;
        else if (release != null)
        {
            info = $"{release.owner}  ·  v{release.Latest.version_number}";
            if (item.Version != release.Latest.version_number)
                info += "  ·  Local v" + item.Version;
        }
        else if (item.PackageID != null)
            info = $"Local v{item.Version}  ·  Previously published as {item.PackageID}";
        else
            info = (item.IsGamePack ? "Game pack" : "Mod") + "  ·  v" + item.Version;
        if (folderLabel != null)
            info = folderLabel + "  ·  " + info;
        return active ? info + "  ·  Open now" : info;
    }

    /// <summary>
    /// Offers secondary actions for the selected project and release.
    /// </summary>
    /// <param name="anchor">The selected row's menu button.</param>
    /// <param name="item">The working folder when available.</param>
    /// <param name="release">The team's published listing when available.</param>
    private void ShowActions(
        Button anchor,
        ContentEditorLocalProject item,
        ThunderstorePackage release
    )
    {
        var actions = new List<ContentEditorMenuCommand>();
        if (release != null)
        {
            actions.Add(
                new ContentEditorMenuCommand(
                    "View page",
                    () => PackagePageRequested?.Invoke(release.package_url),
                    isApplicationCommand: true
                )
            );
            actions.Add(
                new ContentEditorMenuCommand(
                    release.is_deprecated ? "Deprecation…" : "Deprecate…",
                    () => ManagePublishedRequested?.Invoke(release),
                    editingEnabled,
                    isApplicationCommand: true
                )
            );
        }
        if (item?.CanOpen == true)
            actions.Add(
                new ContentEditorMenuCommand(
                    "Delete local project…",
                    () => DeleteRequested?.Invoke(item),
                    editingEnabled,
                    isApplicationCommand: true
                )
            );
        GetComponentInParent<ContentPackEditorView>().ShowProjectMenu(anchor, actions.ToArray());
    }

    /// <summary>
    /// Applies readable status text and the shared error palette.
    /// </summary>
    /// <param name="label">The owning status label.</param>
    /// <param name="message">The operation result.</param>
    /// <param name="isError">Whether the operation failed.</param>
    private static void SetStatus(TMP_Text label, string message, bool isError)
    {
        label.text = message;
        label
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(isError ? ContentEditorColorRole.Error : ContentEditorColorRole.Muted);
    }

    /// <summary>
    /// Requests a refresh of the current team's published packages.
    /// </summary>
    private void RequestRefresh() => RefreshRequested?.Invoke();

    /// <summary>
    /// Requests the shared connection workflow without checking credentials implicitly.
    /// </summary>
    private void RequestConnection() => ConnectRequested?.Invoke();

    /// <summary>
    /// Refilters cached published packages without making another account or catalogue request.
    /// </summary>
    /// <param name="_">The checkbox's new selection.</param>
    private void HandleDeprecatedChanged(bool _) => Render();

    /// <summary>
    /// Releases the project's list and button subscriptions.
    /// </summary>
    private void OnDestroy()
    {
        if (!bound)
            return;
        localRows.Clear();
        localScroll.WidthChanged -= Render;
        refresh.onClick.RemoveListener(RequestRefresh);
        connect.onClick.RemoveListener(RequestConnection);
        showDeprecated.ValueChanged -= HandleDeprecatedChanged;
    }
}
