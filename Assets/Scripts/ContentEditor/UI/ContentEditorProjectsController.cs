using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Remembers working folders and loads published packages for the explicitly connected teams.
/// </summary>
internal sealed class ContentEditorProjectsController : IDisposable
{
    private readonly ContentEditorProjectsView view;
    private readonly ContentEditorSettingsManager settings;
    private readonly ModPackageStore store;
    private readonly Func<ContentPackEditorProject> current;
    private readonly Func<string[]> teams;
    private readonly Action<string> open;
    private readonly Action<string> publish;
    private readonly Action connect;
    private readonly Func<string, CancellationToken, Task<ThunderstorePackage[]>> getTeamPackages;
    private CancellationTokenSource request;
    private string teamKey = string.Empty;
    private ThunderstorePackage[] packages = Array.Empty<ThunderstorePackage>();
    private bool disposed;

    /// <summary>
    /// Connects project navigation without taking ownership of the editor or its credentials.
    /// </summary>
    /// <param name="view">The projects overview.</param>
    /// <param name="settings">The shared local preferences.</param>
    /// <param name="store">The shared inventory identifying managed and local content folders.</param>
    /// <param name="current">The currently edited project.</param>
    /// <param name="teams">The already authenticated team names.</param>
    /// <param name="open">The guarded project-opening action.</param>
    /// <param name="publish">The guarded project-publishing action.</param>
    /// <param name="connect">The explicit connection action.</param>
    /// <param name="getTeamPackages">Reads current releases for a connected team.</param>
    internal ContentEditorProjectsController(
        ContentEditorProjectsView view,
        ContentEditorSettingsManager settings,
        ModPackageStore store,
        Func<ContentPackEditorProject> current,
        Func<string[]> teams,
        Action<string> open,
        Action<string> publish,
        Action connect,
        Func<string, CancellationToken, Task<ThunderstorePackage[]>> getTeamPackages
    )
    {
        this.view = view;
        this.settings = settings;
        this.store = store;
        this.current = current;
        this.teams = teams;
        this.open = open;
        this.publish = publish;
        this.connect = connect;
        this.getTeamPackages = getTeamPackages;
        view.OpenRequested += open;
        view.ForgetRequested += ForgetProject;
        view.ShowFolderRequested += ShowFolder;
        view.PublishRequested += publish;
        view.ConnectRequested += connect;
        view.PackagePageRequested += Application.OpenURL;
        view.RefreshRequested += Show;
        view.RenderPublished(packages, false);
    }

    /// <summary>
    /// Retains successfully opened working folders independently of installed packages.
    /// </summary>
    /// <param name="project">The successfully opened project.</param>
    internal void Remember(ContentPackEditorProject project)
    {
        if (project.IsInstalled)
            return;
        try
        {
            settings.RememberProject(project.ProjectRootPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            RefreshLocal();
            view.ShowLocalStatus(
                "Couldn’t remember this folder. Your open project is still available.",
                true
            );
            return;
        }
        RefreshLocal();
    }

    /// <summary>
    /// Refreshes lightweight local metadata without loading inherited game documents.
    /// </summary>
    internal void RefreshLocal()
    {
        string[] discovered;
        InstalledModPackage[] receipts;
        try
        {
            discovered = store.GetUnmanagedProjectFolders(out receipts);
            view.ShowLocalStatus(string.Empty);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or InvalidDataException
                        or UnauthorizedAccessException
                        or ArgumentException
            )
        {
            discovered = Array.Empty<string>();
            receipts = Array.Empty<InstalledModPackage>();
            view.ShowLocalStatus(
                "Couldn’t scan local working folders. Remembered projects are still available.",
                true
            );
        }
        ContentEditorSettings profile = settings.Load();
        var projects = ReadProjects(profile, discovered, receipts);
        var active = current();
        view.SetCurrentProject(active, receipts, profile.FindRelease(active?.ProjectRootPath));
        view.RenderLocal(projects);
        var verified = projects
            .Where(item =>
                item.PackageID != null
                && profile
                    .FindRelease(item.Folder)
                    ?.Matches(item.ContentID, item.IsGamePack, item.PackageID) != true
                && !ContentEditorPublishingStorage.HasRecordedRelease(
                    item.BackupFolder ?? item.Folder
                )
            )
            .Select(item => new ContentEditorLegacyRelease
            {
                Folder = item.Folder,
                PackageID = item.PackageID,
                ContentID = item.ContentID,
                IsPack = item.IsGamePack,
            })
            .ToArray();
        if (verified.Length == 0)
            return;
        try
        {
            settings.RememberReleases(verified);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            view.ShowLocalStatus("Couldn’t remember the publishing link for older projects.", true);
        }
    }

    /// <summary>
    /// Reads the same working and recovery folders for display and import checks.
    /// </summary>
    /// <param name="profile">The remembered folders and verified releases.</param>
    /// <param name="discovered">The editable folders found in this installation.</param>
    /// <param name="receipts">The installation records used to match older publishing drafts.</param>
    /// <returns>The available, missing and recoverable projects.</returns>
    private ContentEditorLocalProject[] ReadProjects(
        ContentEditorSettings profile,
        string[] discovered,
        InstalledModPackage[] receipts
    )
    {
        return profile
            .ProjectFolders.Concat(discovered)
            .Distinct(ContentEditorSettings.ProjectPaths)
            .Select(folder =>
                ContentEditorLocalProject.ReadForProjects(
                    folder,
                    store,
                    receipts,
                    profile.FindRelease(folder)
                )
            )
            .ToArray();
    }

    /// <summary>
    /// Removes a missing folder from the recent projects without modifying its files.
    /// </summary>
    /// <param name="folder">The remembered project path.</param>
    private void ForgetProject(string folder)
    {
        try
        {
            if (!ContentPackageManifest.Exists(folder))
                settings.ForgetProject(folder);
            RefreshLocal();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            view.ShowLocalStatus("Couldn’t forget this folder. " + error.Message, true);
        }
    }

    /// <summary>
    /// Reveals an unreadable project's files so the author can repair its manifest.
    /// </summary>
    /// <param name="folder">The folder containing the unreadable project.</param>
    private void ShowFolder(string folder)
    {
        if (Directory.Exists(folder))
            Application.OpenURL(new Uri(Path.GetFullPath(folder)).AbsoluteUri);
        else
            RefreshLocal();
    }

    /// <summary>
    /// Imports the selected release without replacing a working copy or switching editors.
    /// </summary>
    /// <param name="package">The connected team's selected listing.</param>
    /// <param name="progress">The preparation status sink.</param>
    /// <param name="token">Cancels the import before the working folder is created.</param>
    /// <returns>True if a new folder was imported, false if the release matched existing work.</returns>
    internal async Task<bool> ImportAsync(
        ThunderstorePackage package,
        Action<string, float> progress,
        CancellationToken token
    )
    {
        string created = await store.ImportProjectAsync(
            package,
            (folder, archive, content) =>
                ContentEditorPublishingStorage.ImportListing(folder, archive, content, package),
            progress,
            token,
            content => LinkExistingProject(package, content)
        );
        if (!disposed)
            RefreshLocal();
        return created != null;
    }

    /// <summary>
    /// Verifies a draft against the downloaded native manifest without writing to the author's files.
    /// </summary>
    /// <param name="package">The connected team's listing.</param>
    /// <param name="content">The native project validated in the release archive.</param>
    /// <returns>Whether an existing draft now owns this listing.</returns>
    private bool LinkExistingProject(ThunderstorePackage package, InstalledModContent content)
    {
        if (disposed || !teams().Contains(package.owner))
            throw new InvalidOperationException("Reconnect the publishing team before importing.");
        string[] folders = store.GetUnmanagedProjectFolders(out var receipts);
        var projects = ReadProjects(settings.Load(), folders, receipts);
        var matches = projects
            .Where(item => item.ContentID == content.ID && item.IsGamePack == content.IsPack)
            .ToArray();
        var verified = matches
            .Where(item => item.DraftID == package.full_name)
            .Select(item => new ContentEditorLegacyRelease
            {
                Folder = item.Folder,
                PackageID = package.full_name,
                ContentID = content.ID,
                IsPack = content.IsPack,
            })
            .ToArray();
        if (verified.Length > 0)
            settings.RememberReleases(verified);
        if (verified.Length > 0 || matches.Any(item => item.PackageID == package.full_name))
            return true;

        var active = current();
        if (
            matches.Length > 0
            || (
                active?.IsInstalled == false
                && active.ID == content.ID
                && (active.Mod == null) == content.IsPack
            )
            || projects.Any(item =>
                item.BackupFolder != null
                && string.Equals(
                    Path.GetFileName(item.Folder),
                    content.ID,
                    StringComparison.OrdinalIgnoreCase
                )
            )
        )
            throw new IOException(
                "This project already exists. Edit or restore the local copy in Projects."
            );
        return false;
    }

    /// <summary>
    /// Clears the previous team's listings when the explicit account connection changes.
    /// </summary>
    internal void ConnectionChanged()
    {
        string next = string.Join("\n", teams());
        if (teamKey == next)
            return;
        teamKey = next;
        request?.Cancel();
        packages = Array.Empty<ThunderstorePackage>();
        view.SetBusy(false);
        view.RenderPublished(packages, teams().Length > 0);
        if (view.gameObject.activeInHierarchy)
            Show();
    }

    /// <summary>
    /// Invalidates the cached listing after a confirmed upload, even if the refresh fails.
    /// </summary>
    /// <param name="team">The team that published the release.</param>
    /// <param name="name">The published package.</param>
    internal void RefreshAfterPublication(string team, string name)
    {
        if (disposed)
            return;
        packages = packages.Where(item => item.owner != team || item.name != name).ToArray();
        view.RenderPublished(packages, teams().Length > 0);
        Show();
    }

    /// <summary>
    /// Shows local folders immediately and refreshes published metadata without reading stored credentials.
    /// </summary>
    internal async void Show()
    {
        if (disposed)
            return;
        RefreshLocal();
        string[] owners = teams().ToArray();
        if (owners.Length == 0)
        {
            request?.Cancel();
            packages = Array.Empty<ThunderstorePackage>();
            view.RenderPublished(packages, false);
            return;
        }
        request?.Cancel();
        using CancellationTokenSource cancellation = new();
        request = cancellation;
        view.SetBusy(true);
        try
        {
            ThunderstorePackage[][] results = await System.Threading.Tasks.Task.WhenAll(
                owners.Select(team => getTeamPackages(team, cancellation.Token))
            );
            if (disposed || cancellation.IsCancellationRequested || !owners.SequenceEqual(teams()))
                return;
            packages = results
                .SelectMany(items => items)
                .GroupBy(package => package.full_name, StringComparer.Ordinal)
                .Select(group => group.First())
                .OrderBy(package => package.name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            view.RenderPublished(packages, true);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // A replacement query or account change owns the next visible result.
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or InvalidDataException
                        or ArgumentException
                        or InvalidOperationException
            )
        {
            if (!disposed && !cancellation.IsCancellationRequested)
                view.ShowPublishedStatus(
                    "Couldn’t load published packages. Refresh to retry. " + exception.Message,
                    true
                );
        }
        finally
        {
            if (ReferenceEquals(request, cancellation))
            {
                request = null;
                if (!disposed)
                    view.SetBusy(false);
            }
        }
    }

    /// <summary>
    /// Cancels outstanding metadata reads and releases the overview's subscriptions.
    /// </summary>
    public void Dispose()
    {
        disposed = true;
        request?.Cancel();
        view.OpenRequested -= open;
        view.ForgetRequested -= ForgetProject;
        view.ShowFolderRequested -= ShowFolder;
        view.PublishRequested -= publish;
        view.ConnectRequested -= connect;
        view.PackagePageRequested -= Application.OpenURL;
        view.RefreshRequested -= Show;
    }
}
