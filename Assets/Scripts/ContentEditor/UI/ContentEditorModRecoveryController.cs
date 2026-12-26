using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Owns mod-operation cancellation, dependency recovery, and corrective actions independently of library rendering.
/// </summary>
internal sealed class ContentEditorModRecoveryController : IDisposable
{
    private readonly ContentEditorModManagerView view;
    private readonly ModPackageStore store;
    private readonly Action<string, string, Action, Action, string> recoveryDialog;
    private readonly Action<ContentEditorPage> navigate;
    private readonly Action<Action> releaseProject;
    private readonly Action refresh;
    private readonly ContentEditorOperation operation = new(Application.Quit);
    private readonly CancellationTokenSource lifetime = new();
    private ThunderstorePackage[] catalog = Array.Empty<ThunderstorePackage>();
    private ContentPackDependency recoveryPack;
    private Action recoveryCompleted;
    private string requiredPackageReference;
    private string sourcePackageID;
    private int recoveryGeneration;
    private bool disposed;

    internal bool IsBusy => operation.IsRunning;
    internal ContentPackDependency Requirement => recoveryPack;
    internal Action Continuation => recoveryCompleted;
    internal string PackageRequirement => requiredPackageReference;
    internal bool HasRequirement => recoveryPack != null || requiredPackageReference != null;
    internal event Action<string, float, bool> OperationChanged;
    internal event Action<
        ThunderstorePackage,
        ThunderstorePackageVersion,
        ContentPackDependency,
        Action,
        string
    > InstallRequested;
    internal event Action<ContentPackDependency, Action, string> ImportRequested;
    internal event Action<
        IReadOnlyList<ContentPackDependency>,
        ThunderstorePackage[],
        Action
    > ReviewRequested;
    internal event Action<
        IReadOnlyList<string>,
        ThunderstorePackage[],
        Action
    > PackageReviewRequested;
    internal event Action<ModPackageStore.InstallationConflict, Action> ConflictRemovalRequested;
    internal event Action<ModPackageStore.DependencyConflict> DependencyConflictRequested;

    /// <summary>
    /// Connects recovery to the existing presentation, transaction store, and library refresh boundary.
    /// </summary>
    /// <param name="view">The manager's authored page.</param>
    /// <param name="store">The shared transactional installer.</param>
    /// <param name="dialog">The existing corrective-action dialog.</param>
    /// <param name="navigate">Opens the library or community browser.</param>
    /// <param name="releaseProject">Closes an editing project through its save guard.</param>
    /// <param name="refresh">Refreshes the page after an operation releases its transaction.</param>
    internal ContentEditorModRecoveryController(
        ContentEditorModManagerView view,
        ModPackageStore store,
        Action<string, string, Action, Action, string> dialog,
        Action<ContentEditorPage> navigate,
        Action<Action> releaseProject,
        Action refresh
    )
    {
        this.view = view;
        this.store = store;
        recoveryDialog = dialog;
        this.navigate = navigate;
        this.releaseProject = releaseProject;
        this.refresh = refresh;
    }

    /// <summary>
    /// Replaces an operation's recovery context before starting an immutable release request.
    /// </summary>
    /// <param name="required">The native content required by this request.</param>
    /// <param name="continued">The action to resume after installation.</param>
    /// <param name="packageID">The selected source for a corrective release choice.</param>
    /// <param name="packageReference">The exact distribution dependency being repaired.</param>
    internal void Begin(
        ContentPackDependency required,
        Action continued,
        string packageID = null,
        string packageReference = null
    )
    {
        Clear();
        recoveryPack = required;
        requiredPackageReference = packageReference;
        recoveryCompleted = HasRequirement ? continued : null;
        sourcePackageID = packageID;
    }

    /// <summary>
    /// Projects the current step through the manager and the application's operation presentation.
    /// </summary>
    /// <param name="message">The current installation step.</param>
    /// <param name="value">The completed fraction.</param>
    internal void ReportProgress(string message, float value)
    {
        if (disposed)
            return;
        view.SetStatus(message + " · " + Mathf.RoundToInt(value * 100) + "%");
        OperationChanged?.Invoke(message, value, true);
    }

    /// <summary>
    /// Searches recorded sources and the catalog before offering installation or focused source selection.
    /// </summary>
    /// <param name="missing">The exact native pack unavailable to the attempted operation.</param>
    /// <param name="continued">Resumes the original operation after a verified installation.</param>
    /// <param name="automatic">Whether the user has already requested installation of the dependent package.</param>
    internal void RecoverMissingPack(
        ContentPackNotFoundException missing,
        Action continued = null,
        bool automatic = false
    )
    {
        string bundled = store.BundledPackID;
        var requiredGame = missing.MissingPacks.FirstOrDefault(pack => pack.ID == bundled);
        if (requiredGame != null)
        {
            ShowError(
                new InvalidOperationException(
                    $"This project requires the bundled game pack {bundled} {requiredGame.Version}. Install the matching game files and try again."
                )
            );
            return;
        }
        Run(
            async token =>
            {
                ReportProgress("Finding required packs", 0);
                catalog = store.GetAvailablePackages(out var receipts).ToArray();
                var recorded = ContentEditorModCatalog.IndexPackSources(receipts);
                var recordedIDs = recorded
                    .Select(group => group.Key.ID)
                    .ToHashSet(StringComparer.Ordinal);
                bool includeAdult = view.Filters.Read().ShowNsfw;
                var available = catalog
                    .Where(item => !item.has_nsfw_content || includeAdult)
                    .SelectMany(item =>
                        item.versions.Select(version =>
                            (ContentEditorModCatalog.MatchKey(item.name), version.version_number)
                        )
                    )
                    .ToHashSet();
                if (
                    missing.MissingPacks.Any(pack =>
                        string.IsNullOrEmpty(pack.Version)
                            ? !recordedIDs.Contains(pack.ID)
                                && FindRecoveryCandidates(pack.ID, out _).Count == 0
                            : !recorded.Contains((pack.ID, pack.Version))
                                && !available.Contains(
                                    (ContentEditorModCatalog.MatchKey(pack.ID), pack.Version)
                                )
                    )
                )
                {
                    try
                    {
                        await store.Catalog.RefreshAsync(token);
                        catalog = store.GetAvailablePackages().ToArray();
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        GameLogger.Warning(
                            "Unable to refresh dependency sources: " + exception.Message
                        );
                    }
                }
            },
            succeeded: () =>
            {
                if (missing.MissingPacks.Count > 1)
                    ReviewRequested?.Invoke(missing.MissingPacks, catalog, continued);
                else
                    ShowRecovery(missing, continued, automatic);
            }
        );
    }

    /// <summary>
    /// Searches names and descriptions without hiding old releases behind ordinary browser filters.
    /// </summary>
    /// <param name="id">The pack whose source is being located.</param>
    /// <param name="query">The identifier or distinctive word that matched the listings.</param>
    /// <returns>Ranked candidate listings; a name match alone does not verify native content.</returns>
    private IReadOnlyList<ContentEditorModEntry> FindRecoveryCandidates(string id, out string query)
    {
        query = id;
        var filters = new ContentEditorModFilterOptions { ShowDeprecated = true };
        var results = ContentEditorModCatalog.Find(
            catalog,
            Array.Empty<InstalledModPackage>(),
            false,
            id,
            filters,
            ContentEditorModSort.Relevance
        );
        if (results.Count > 0)
            return results;
        foreach (
            string term in System
                .Text.RegularExpressions.Regex.Split(id, @"[^\p{L}\p{N}]+")
                .Where(term => term.Length >= 3)
                .OrderByDescending(term => term.Length)
        )
        {
            results = ContentEditorModCatalog.Find(
                catalog,
                Array.Empty<InstalledModPackage>(),
                false,
                term,
                filters,
                ContentEditorModSort.Relevance
            );
            if (results.Count > 0)
            {
                query = term;
                return results;
            }
        }
        return results;
    }

    /// <summary>
    /// Offers a recorded exact release directly, or shows matching packages for the user to choose.
    /// </summary>
    /// <param name="missing">The unavailable pack identity.</param>
    /// <param name="continued">The original operation to resume after installation.</param>
    /// <param name="automatic">Whether installation of this dependency was already requested.</param>
    private void ShowRecovery(
        ContentPackNotFoundException missing,
        Action continued,
        bool automatic
    )
    {
        InstalledModPackage source = store
            .FindPackSources(missing.PackID, missing.RequiredVersion)
            .FirstOrDefault();
        ThunderstorePackage listing =
            source == null
                ? null
                : catalog.FirstOrDefault(package => package.full_name == source.PackageID);
        IReadOnlyList<ContentEditorModEntry> candidates = FindRecoveryCandidates(
            missing.PackID,
            out string query
        );
        string sourceVersion = source?.Version;
        ThunderstorePackageVersion release = listing?.versions.FirstOrDefault(version =>
            version.version_number == sourceVersion
        );
        bool direct = release != null;
        string requirement =
            missing.PackID
            + (
                string.IsNullOrEmpty(missing.RequiredVersion)
                    ? string.Empty
                    : " " + missing.RequiredVersion
            );
        if (automatic && direct)
        {
            recoveryPack = new ContentPackDependency
            {
                ID = missing.PackID,
                Version = missing.RequiredVersion,
            };
            recoveryCompleted = continued;
            InstallRequested?.Invoke(listing, release, recoveryPack, continued, null);
            return;
        }
        recoveryDialog(
            "This content needs " + requirement + ".",
            direct ? "Install and continue" : "Find required pack",
            () =>
            {
                if (!direct)
                    navigate(ContentEditorPage.Browse);
                recoveryPack = new ContentPackDependency
                {
                    ID = missing.PackID,
                    Version = missing.RequiredVersion,
                };
                recoveryCompleted = continued;
                if (direct)
                {
                    InstallRequested?.Invoke(listing, release, recoveryPack, continued, null);
                }
                else
                {
                    view.SearchForDependency(query);
                    refresh();
                    if (candidates.Count == 1)
                        view.SelectPackage(candidates[0].ID);
                    view.SetStatus(
                        candidates.Count == 0
                            ? "No matching package was found. Try another name or import the required pack from file."
                            : "Choose the required pack and release, then install to continue. Its content will be verified before installation."
                    );
                }
            },
            () =>
            {
                recoveryPack = new ContentPackDependency
                {
                    ID = missing.PackID,
                    Version = missing.RequiredVersion,
                };
                recoveryCompleted = continued;
                ImportRequested?.Invoke(recoveryPack, recoveryCompleted, null);
            },
            direct
                ? "Downloading "
                    + listing.DisplayName
                    + " "
                    + sourceVersion
                    + ". We will verify the required content before installing. Other installed versions will be kept."
                : "We searched the community catalog. You can also import the required pack from a ZIP file."
        );
    }

    /// <summary>
    /// Retains a visible correction link and presents the same action in the existing dialog.
    /// </summary>
    /// <param name="exception">The failure whose details are also written to the application log.</param>
    /// <param name="label">The corrective action's visible label.</param>
    /// <param name="correction">The repair, navigation, or retry action, when available.</param>
    /// <param name="note">Additional context that helps the user choose the correction.</param>
    internal void ShowError(
        Exception exception,
        string label = null,
        Action correction = null,
        string note = null
    )
    {
        GameLogger.Warning(exception.ToString());
        view.ShowFailure(exception.Message, label, correction, note);
    }

    /// <summary>
    /// Routes selection failures to missing dependencies or the settings file that needs attention.
    /// </summary>
    /// <param name="exception">The failed selection update.</param>
    /// <param name="retry">Repeats the exact selection after its requirements are available.</param>
    internal void ShowSelectionError(Exception exception, Action retry)
    {
        if (ContentPackNotFoundException.FromException(exception) is { } missing)
            RecoverMissingPack(missing, retry);
        else if (exception is ModPackageStore.DependencyUnavailable unavailable)
            RecoverMissingPackage(unavailable, retry);
        else
        {
            if (!UserSettingsManager.TryReadContentSelection(out _, out Exception settingsError))
            {
                ShowError(
                    settingsError,
                    "Open settings folder",
                    () => OpenDirectory(UserDataPaths.GameRoot)
                );
                return;
            }
            ShowError(
                exception,
                "Review game pack and add-ons",
                () => navigate(ContentEditorPage.Library)
            );
        }
    }

    /// <summary>
    /// Saves content preferences under the manager's existing operation guard.
    /// </summary>
    /// <param name="save">Validates and saves the requested selection.</param>
    /// <param name="updated">Refreshes the settings shown after a successful save.</param>
    /// <param name="retry">Repeats the same selection after a required repair.</param>
    internal async void SaveSelection(
        Func<CancellationToken, Task> save,
        Action updated,
        Action retry
    )
    {
        if (IsBusy || disposed)
            return;
        bool saved = false;
        Exception failure = null;
        await operation.RunAsync(
            async token =>
            {
                await save(token);
                saved = true;
            },
            value => view.SetBusy(value, lockBrowsing: false, showRefresh: false),
            exception => failure = exception,
            () => view.SetStatus("Mod selection canceled."),
            lifetime: lifetime.Token
        );
        if (disposed)
            return;
        if (failure != null)
            ShowSelectionError(failure, retry);
        else if (saved)
        {
            try
            {
                updated();
            }
            catch (Exception exception)
            {
                ShowError(exception);
            }
        }
    }

    /// <summary>
    /// Locates an exact distribution requirement before offering its installation or focused search.
    /// </summary>
    /// <param name="missing">The unavailable distribution release.</param>
    /// <param name="continued">The original action to resume after a verified installation.</param>
    /// <param name="refreshIfMissing">Whether this operation still needs to check the online catalog.</param>
    internal void RecoverMissingPackage(
        ModPackageStore.DependencyUnavailable missing,
        Action continued,
        bool refreshIfMissing = true
    )
    {
        Run(
            async token =>
            {
                catalog = store.GetAvailablePackages().ToArray();
                if (!refreshIfMissing)
                    return;
                var available = catalog
                    .SelectMany(package =>
                        package.versions.Select(version =>
                            package.full_name + "-" + version.version_number
                        )
                    )
                    .ToHashSet(StringComparer.Ordinal);
                if (missing.References.All(available.Contains))
                    return;

                try
                {
                    await store.Catalog.RefreshAsync(token);
                    catalog = store.GetAvailablePackages().ToArray();
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    GameLogger.Warning(exception.ToString());
                    return;
                }
            },
            false,
            succeeded: () =>
            {
                if (missing.References.Count > 1)
                {
                    PackageReviewRequested?.Invoke(missing.References, catalog, continued);
                    return;
                }
                var match = ContentEditorModCatalog.FindPackageRelease(catalog, missing.Reference);
                if (match.Package != null)
                    recoveryDialog(
                        missing.Message,
                        "Install and continue",
                        () =>
                            InstallRequested?.Invoke(
                                match.Package,
                                match.Version,
                                null,
                                continued,
                                missing.Reference
                            ),
                        null,
                        "Other installed versions will be kept."
                    );
                else
                    ShowError(
                        missing,
                        "Find required package",
                        () =>
                        {
                            Begin(null, continued, packageReference: missing.Reference);
                            FindRequiredPackage();
                        }
                    );
            },
            retry: () => RecoverMissingPackage(missing, continued)
        );
    }

    /// <summary>
    /// Verifies the distribution release before resuming its dependent operation.
    /// </summary>
    /// <param name="id">The selected package identity.</param>
    /// <param name="version">The selected release.</param>
    /// <returns>Whether the selected release meets the pending distribution requirement.</returns>
    internal bool VerifyPackage(string id, string version)
    {
        if (requiredPackageReference == null || requiredPackageReference == id + "-" + version)
            return true;
        ShowError(
            new InvalidOperationException(
                "This operation needs "
                    + requiredPackageReference
                    + ". Select that exact package and release."
            ),
            "Find required package",
            FindRequiredPackage
        );
        return false;
    }

    /// <summary>
    /// Opens focused browsing while retaining the pending dependency and continuation.
    /// </summary>
    private void FindRequiredPackage()
    {
        string reference = requiredPackageReference;
        if (reference == null)
            return;
        Action continued = recoveryCompleted;
        navigate(ContentEditorPage.Browse);
        Begin(null, continued, packageReference: reference);
        view.SearchForDependency(
            reference.LastIndexOf('-') > 0 ? reference[..reference.LastIndexOf('-')] : reference
        );
        refresh();
        view.SetStatus("Choose " + reference + " and install to continue.");
    }

    /// <summary>
    /// Opens an existing content or settings directory without losing the current error if opening fails.
    /// </summary>
    /// <param name="directory">The directory relevant to the failed operation.</param>
    private void OpenDirectory(string directory)
    {
        try
        {
            Application.OpenURL(new Uri(Path.GetFullPath(directory)).AbsoluteUri);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    /// <summary>
    /// Runs one cancellable operation and keeps errors in their owning screen.
    /// </summary>
    /// <param name="action">The download or filesystem operation.</param>
    /// <param name="changesFiles">Whether package files are being changed and browsing must pause.</param>
    /// <param name="succeeded">Resumes the caller after a successful operation and UI cleanup.</param>
    /// <param name="retry">Retries the exact original operation after the user requests it.</param>
    /// <param name="refreshAfterSuccess">Refreshes settings and presentation after successful work, before resuming the caller.</param>
    internal async void Run(
        Func<CancellationToken, Task> action,
        bool changesFiles = true,
        Action succeeded = null,
        Action retry = null,
        Action refreshAfterSuccess = null
    )
    {
        if (IsBusy || disposed)
            return;
        int generation = recoveryGeneration;
        string operationResult = "No active downloads";
        ModPackageStore.InstallationConflict installConflict = null;
        ModPackageStore.DependencyConflict dependencyConflict = null;
        bool successful = false;
        bool retryRefresh = false;
        Exception failure = null;
        await operation.RunAsync(
            async token =>
            {
                await action(token);
                successful = !token.IsCancellationRequested;
            },
            value =>
            {
                view.SetBusy(value, changesFiles);
                if (value && changesFiles)
                    OperationChanged?.Invoke("Preparing content", 0, true);
            },
            exception =>
            {
                failure = exception;
                installConflict = exception as ModPackageStore.InstallationConflict;
                dependencyConflict = exception as ModPackageStore.DependencyConflict;
                operationResult = dependencyConflict?.Message ?? "Content operation failed";
                view.SetStatus(exception.Message);
            },
            () =>
            {
                Clear();
                operationResult = "Content operation canceled";
                view.SetStatus("Operation canceled. Previously installed content was retained.");
            },
            () =>
            {
                if (changesFiles)
                    OperationChanged?.Invoke(operationResult, 1, false);
                try
                {
                    if (successful && refreshAfterSuccess != null)
                        refreshAfterSuccess();
                    else
                        refresh();
                }
                catch (Exception exception)
                {
                    retryRefresh = successful;
                    successful = false;
                    failure = exception;
                    installConflict = null;
                    dependencyConflict = null;
                    retry = refresh;
                    view.SetStatus(exception.Message);
                }
            },
            lifetime.Token
        );
        if (retryRefresh)
        {
            if (!disposed && generation == recoveryGeneration)
                ShowError(
                    failure,
                    "Retry operation",
                    () =>
                    {
                        if (disposed || generation != recoveryGeneration)
                            return;
                        Begin(
                            recoveryPack,
                            recoveryCompleted,
                            sourcePackageID,
                            requiredPackageReference
                        );
                        Run(
                            _ => Task.CompletedTask,
                            changesFiles: false,
                            succeeded: succeeded,
                            refreshAfterSuccess: refreshAfterSuccess
                        );
                    },
                    "Retry to update the library and continue."
                );
            return;
        }
        if (successful && !disposed && generation == recoveryGeneration)
        {
            try
            {
                succeeded?.Invoke();
            }
            catch (Exception exception)
            {
                failure = exception;
                retry = null;
            }
        }
        if (installConflict != null && !disposed)
        {
            Clear();
            ConflictRemovalRequested?.Invoke(installConflict, retry);
        }
        if (dependencyConflict != null && !disposed)
        {
            Clear();
            DependencyConflictRequested?.Invoke(dependencyConflict);
        }
        else if (
            failure != null
            && !disposed
            && installConflict == null
            && !UserSettingsManager.TryReadContentSelection(out _, out Exception settingsError)
        )
        {
            Clear();
            ShowSelectionError(settingsError, retry);
        }
        else if (
            failure is InvalidDataException
            && (recoveryPack != null || requiredPackageReference != null)
            && installConflict == null
            && !disposed
        )
        {
            ContentPackDependency required = recoveryPack;
            string reference = requiredPackageReference;
            Action continued = recoveryCompleted;
            string failedSelection = sourcePackageID;
            Clear();
            ShowError(
                failure,
                required == null ? "Find required package" : "Choose another release",
                () =>
                {
                    if (required == null)
                    {
                        Begin(null, continued, packageReference: reference);
                        FindRequiredPackage();
                        return;
                    }
                    navigate(ContentEditorPage.Browse);
                    Begin(required, continued, failedSelection, reference);
                    FindRecoveryCandidates(required.ID, out string query);
                    view.SearchForDependency(query);
                    refresh();
                    if (failedSelection != null)
                        view.SelectPackage(failedSelection);
                },
                "Previously installed content was retained."
            );
        }
        else if (failure != null && !disposed && installConflict == null)
        {
            Clear();
            if (failure is ModPackageStore.RejectedSources && retry != null)
                retry();
            else if (ContentPackNotFoundException.FromException(failure) is { } missing)
                RecoverMissingPack(missing, retry);
            else if (failure is ModPackageStore.DependencyUnavailable unavailable)
                // InstallWithCatalogRefreshAsync already attempted the refresh, even when offline.
                RecoverMissingPackage(unavailable, retry, refreshIfMissing: false);
            else if (failure is ModPackageStore.ContentInUse && releaseProject != null)
                ShowError(
                    failure,
                    "Close project and retry",
                    () => releaseProject(retry ?? refresh),
                    "You can save or discard pending edits before closing."
                );
            else
                ShowError(
                    failure,
                    retry == null ? null : "Retry operation",
                    retry,
                    retry == null
                        ? null
                        : "Review the installed library before retrying if the operation had already finished."
                );
        }
    }

    /// <summary>
    /// Releases the pending retry when recovery is canceled, completed, or left for another workflow.
    /// </summary>
    internal void Clear()
    {
        recoveryGeneration++;
        recoveryPack = null;
        recoveryCompleted = null;
        requiredPackageReference = null;
        sourcePackageID = null;
    }

    /// <summary>
    /// Cancels the current operation and abandons its continuation.
    /// </summary>
    internal void Cancel()
    {
        Clear();
        operation.Cancel();
    }

    /// <summary>
    /// Defers application exit while a transaction cancels or finishes publication.
    /// </summary>
    /// <returns>Whether the host may quit immediately.</returns>
    internal bool CanQuit() => operation.CanQuit();

    /// <summary>
    /// Cancels operations and releases all retained continuation lifetimes.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        Clear();
        operation.Dispose();
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
