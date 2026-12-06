using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Coordinates community downloads and installed content independently of project editing.
/// </summary>
internal sealed class ContentEditorModManagerController : IDisposable
{
    private readonly ContentEditorModManagerView view;
    private readonly ThunderstoreClient client = new();
    private readonly ModPackageStore store;
    private readonly string contentRoot;
    private readonly Func<string[]> protectedIDs;
    private readonly Action<string, string, Action, string> confirm;
    private readonly Action contentChanged;
    private readonly Action<string, string, Action, Action, string> recoveryDialog;
    private readonly Action<ContentEditorPage> navigate;
    private readonly Action<Action> releaseProject;
    private readonly Func<string> selectArchive;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, string> compatibilityIssues = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ContentPackNotFoundException> missingPacks = new(
        StringComparer.Ordinal
    );
    private readonly ContentEditorOperation operation = new(Application.Quit);
    private CancellationTokenSource iconRequest;
    private CancellationTokenSource searchRequest;
    private ThunderstorePackage[] catalog = Array.Empty<ThunderstorePackage>();
    private IReadOnlyList<InstalledModPackage> installed = Array.Empty<InstalledModPackage>();
    private IReadOnlyList<ContentPackDefinition> packs = Array.Empty<ContentPackDefinition>();
    private string catalogDefaultPack;
    private string selection;
    private bool installedTab;
    private int versionIndex;
    private bool disposed;
    private ContentPackDependency recoveryPack;
    private Action recoveryCompleted;
    private int recoveryGeneration;
    internal bool IsBusy => operation.IsRunning;
    internal event Action<string, float, bool> OperationChanged;
    private ThunderstorePackage SelectedListing =>
        catalog.FirstOrDefault(package => package.full_name == selection);
    private InstalledModPackage SelectedInstalled =>
        installed.FirstOrDefault(package =>
            package.PackageID == selection && package.Version == SelectedRelease
        );
    private string[] Releases =>
        (
            SelectedListing?.versions.Select(version => version.version_number)
            ?? Enumerable.Empty<string>()
        )
            .Concat(
                installed
                    .Where(package => package.PackageID == selection)
                    .Select(package => package.Version)
            )
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(version => version, ContentPackageManifest.VersionComparer)
            .ToArray();
    private string SelectedRelease => Releases.ElementAtOrDefault(versionIndex);
    private ThunderstorePackageVersion SelectedVersion =>
        SelectedListing?.versions.FirstOrDefault(version =>
            version.version_number == SelectedRelease
        );

    /// <summary>
    /// Connects the manager to its content root and project ownership guard.
    /// </summary>
    /// <param name="view">The authored manager screen.</param>
    /// <param name="contentRoot">The installed content root shared with the game.</param>
    /// <param name="protectedIDs">Native content currently used by the editor.</param>
    /// <param name="confirm">The host's existing action dialog.</param>
    /// <param name="contentChanged">Refreshes installed inheritance sources after changes.</param>
    /// <param name="packageStore">The application's shared package inventory and catalogue.</param>
    /// <param name="recoveryDialog">Presents installation, import, and cancellation in the existing dialog.</param>
    /// <param name="navigate">Opens the shared library or browser for a corrective action.</param>
    /// <param name="releaseProject">Closes the project through its unsaved-change guard before retrying.</param>
    /// <param name="selectArchive">Selects a local archive through the platform file dialog.</param>
    internal ContentEditorModManagerController(
        ContentEditorModManagerView view,
        string contentRoot,
        Func<string[]> protectedIDs,
        Action<string, string, Action, string> confirm,
        Action contentChanged,
        ModPackageStore packageStore = null,
        Action<string, string, Action, Action, string> recoveryDialog = null,
        Action<ContentEditorPage> navigate = null,
        Action<Action> releaseProject = null,
        Func<string> selectArchive = null
    )
    {
        this.view = view;
        this.contentRoot = contentRoot;
        this.protectedIDs = protectedIDs;
        this.confirm = confirm;
        this.contentChanged = contentChanged;
        this.recoveryDialog =
            recoveryDialog
            ?? ((message, label, action, _, note) => confirm(message, label, action, note));
        this.navigate =
            navigate ?? (page => Show(page == ContentEditorPage.Library, refresh: false));
        this.releaseProject = releaseProject;
        this.selectArchive =
            selectArchive
            ?? (
                () =>
                    ContentEditorFileDialog.OpenFile(
                        ContentFileResolver.ResolveModsRootPath(contentRoot),
                        new[] { ".zip" }
                    )
            );
        store = packageStore ?? new ModPackageStore(contentRoot, client);
        view.ActivePackRequested += SetActivePack;
        view.LoadOrderRequested += ShowLoadOrder;
        view.RefreshRequested += Refresh;
        view.ImportRequested += Import;
        view.CloseRequested += Close;
        view.CancelRequested += Cancel;
        view.InstallRequested += Install;
        view.QuickInstallRequested += InstallLatest;
        view.ActivateRequested += Activate;
        view.UninstallRequested += Uninstall;
        view.ListingRequested += OpenListing;
        view.FolderRequested += OpenFolder;
        view.SearchChanged += Search;
        view.SelectionChanged += Select;
        view.VersionChanged += SelectVersion;
        view.CriteriaChanged += ChangeCriteria;
        view.IconsRequested += LoadIcons;
    }

    /// <summary>
    /// Opens a library or browsing page without requiring an authoring project.
    /// </summary>
    /// <param name="showInstalled">Whether to show the installed library rather than the catalog.</param>
    /// <param name="refresh">Whether ordinary browsing should refresh community metadata.</param>
    internal void Show(bool showInstalled = true, bool refresh = true)
    {
        ClearRecovery();
        installedTab = showInstalled;
        view.Show();
        try
        {
            if (!IsBusy)
            {
                store.RecoverInterruptedInstallations();
                ReadInstalled();
            }
            if (catalog.Length == 0)
                catalog = store.GetAvailablePackages().ToArray();
            view.Filters.SetOptions(
                store.Catalog.ReadFilters(),
                catalog.SelectMany(package => package.categories ?? Array.Empty<string>())
            );
            RenderRows(true);
            RenderDetails();
            if (!IsBusy && refresh)
                Refresh();
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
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
        Run(
            async token =>
            {
                Progress("Finding required pack", 0);
                catalog = store.GetAvailablePackages().ToArray();
                if (
                    FindRecoveryCandidates(missing.PackID, out _).Count == 0
                    && store.FindPackSources(missing.PackID, missing.RequiredVersion).Count == 0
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
            succeeded: () => ShowRecovery(missing, continued, automatic)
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
        var filters = new ContentEditorModFilterOptions { ShowDeprecated = true, ShowNsfw = true };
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
        listing ??= candidates.Count == 1 ? candidates[0].Listing : null;
        bool direct = listing != null;
        string sourceVersion =
            source?.Version
            ?? listing
                ?.versions.FirstOrDefault(version =>
                    version.version_number == missing.RequiredVersion
                )
                ?.version_number
            ?? listing?.Latest.version_number;
        string requirement =
            missing.PackID
            + (
                string.IsNullOrEmpty(missing.RequiredVersion)
                    ? string.Empty
                    : " " + missing.RequiredVersion
            );
        if (automatic && source != null && listing != null)
        {
            recoveryPack = new ContentPackDependency
            {
                ID = missing.PackID,
                Version = missing.RequiredVersion,
            };
            recoveryCompleted = continued;
            selection = listing.full_name;
            versionIndex = Math.Max(0, Array.IndexOf(Releases, sourceVersion));
            Install();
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
                    selection = listing.full_name;
                    versionIndex = Math.Max(0, Array.IndexOf(Releases, sourceVersion));
                    Install();
                }
                else
                {
                    view.SearchForDependency(query);
                    RenderRows(true);
                    RenderDetails();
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
                Import();
            },
            direct
                ? (source == null ? "Possible source: " : "Downloading ")
                    + listing.name
                    + " "
                    + sourceVersion
                    + ". We will verify the required content before installing. Other installed versions will be kept."
                : "We searched the community catalog. You can also import the required pack from a ZIP file."
        );
    }

    /// <summary>
    /// Refreshes the public catalog while retaining usable offline data after a failure.
    /// </summary>
    private void Refresh() =>
        Run(
            async token =>
            {
                view.SetStatus("Checking Thunderstore…");
                string selectedRelease = SelectedRelease;
                await store.Catalog.RefreshAsync(token);
                catalog = store.GetAvailablePackages().ToArray();
                if (selectedRelease != null && SelectedListing != null)
                    versionIndex = Mathf.Max(0, Array.IndexOf(Releases, selectedRelease));
                view.Filters.SetOptions(
                    store.Catalog.ReadFilters(),
                    catalog.SelectMany(package => package.categories ?? Array.Empty<string>())
                );
                ThunderstoreCommunityFilters filters = await store.Catalog.RefreshFiltersAsync(
                    token
                );
                view.Filters.SetOptions(
                    filters,
                    catalog.SelectMany(package => package.categories ?? Array.Empty<string>())
                );
                view.SetStatus(string.Empty);
            },
            false,
            retry: Refresh
        );

    /// <summary>
    /// Assesses the installed inventory once after refreshes and file operations, keeping search free of disk reads.
    /// </summary>
    private void ReadInstalled()
    {
        installed = store.GetInstalled();
        catalog = store.GetAvailablePackages().ToArray();
        packs = ContentPackLoader.DiscoverPackReleases(contentRoot);
        catalogDefaultPack = ContentDefinitionSerializer
            .Deserialize<ContentCatalogDefinition>(Path.Combine(contentRoot, "catalog.xml"))
            .ActivePackID;
        compatibilityIssues.Clear();
        missingPacks.Clear();
        foreach (InstalledModPackage package in installed)
        {
            Exception error = store.GetCompatibilityError(package, packs, installed);
            compatibilityIssues.Add(package.ReleaseID, error?.Message ?? string.Empty);
            if (error is ContentPackNotFoundException missing)
                missingPacks.Add(package.ReleaseID, missing);
        }
    }

    /// <summary>
    /// Filters package names, authors, and descriptions.
    /// </summary>
    /// <param name="value">The current search text.</param>
    private async void Search(string value)
    {
        searchRequest?.Cancel();
        searchRequest?.Dispose();
        searchRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        CancellationToken token = searchRequest.Token;
        try
        {
            await Task.Delay(150, token);
            if (!disposed && !token.IsCancellationRequested && view.Search == value)
            {
                RenderRows(true);
                RenderDetails();
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Applies filter and ordering choices without delaying deliberate selector changes.
    /// </summary>
    private void ChangeCriteria()
    {
        searchRequest?.Cancel();
        RenderRows(true);
        RenderDetails();
    }

    /// <summary>
    /// Selects one package and its latest release.
    /// </summary>
    /// <param name="id">The stable distribution identity.</param>
    private void Select(string id)
    {
        if (selection != id)
        {
            selection = id;
            versionIndex = 0;
            RenderRows();
        }
        RenderDetails();
    }

    /// <summary>
    /// Selects an exact release for install, update, or rollback.
    /// </summary>
    /// <param name="index">The selected distribution version index.</param>
    private void SelectVersion(int index)
    {
        versionIndex = index;
        RenderDetails();
    }

    /// <summary>
    /// Queries the catalog while preserving stable selection and ordinary scroll position.
    /// </summary>
    /// <param name="resetScroll">Whether changed criteria require showing the first result.</param>
    private void RenderRows(bool resetScroll = false)
    {
        ContentEditorModFilterOptions filters = view.Filters.Read();
        if (recoveryPack != null)
            filters.ShowDeprecated = true;
        IReadOnlyList<ContentEditorModEntry> entries = ContentEditorModCatalog.Find(
            catalog,
            installed,
            installedTab,
            installedTab ? string.Empty : view.Search,
            filters,
            installedTab ? ContentEditorModSort.Name : view.Sort
        );
        UserContentSettings preferences = UserSettingsManager.ReadContentSelection();
        string activePack = GetActivePack(preferences);
        HashSet<string> managedIDs = new(
            installed.SelectMany(item => item.Content).Select(item => item.ID)
        );
        if (installedTab)
            entries = entries
                .Concat(
                    packs
                        .GroupBy(pack => pack.ID, StringComparer.Ordinal)
                        .Select(group =>
                            group
                                .OrderByDescending(
                                    pack => pack.Version,
                                    ContentPackageManifest.VersionComparer
                                )
                                .First()
                        )
                        .Where(pack => !managedIDs.Contains(pack.ID))
                        .Select(pack => new ContentEditorModEntry(null, null, includedPack: pack))
                )
                .OrderBy(entry => entry.IsGamePack)
                .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        view.RenderActivePacks(
            packs,
            activePack,
            UserSettingsManager.ReadContentSelection().GetPackVersion(activePack)
        );
        if (!entries.Any(entry => entry.ID == selection))
        {
            selection = entries.FirstOrDefault()?.ID;
            versionIndex = 0;
        }
        entries = entries
            .Select(entry => new ContentEditorModEntry(
                entry.Listing,
                entry.Installation,
                entry.Installation != null
                && compatibilityIssues.TryGetValue(entry.Installation.ReleaseID, out string issue)
                    ? issue
                    : null,
                entry.IncludedPack,
                entry.IncludedPack?.ID == activePack
                    && (
                        string.IsNullOrEmpty(preferences.GetPackVersion(activePack))
                        || entry.IncludedPack.Version == preferences.GetPackVersion(activePack)
                    )
                    || entry.Installation?.Content.Any(content =>
                        content.IsPack
                        && content.ID == activePack
                        && (
                            string.IsNullOrEmpty(preferences.GetPackVersion(activePack))
                            || content.Version == preferences.GetPackVersion(activePack)
                        )
                    ) == true
            ))
            .ToArray();
        view.RenderRows(
            entries,
            installedTab,
            installedTab
                ? entries.Count
                : catalog
                    .Select(package => package.full_name)
                    .Union(installed.Select(package => package.PackageID), StringComparer.Ordinal)
                    .Count(),
            resetScroll
        );
    }

    /// <summary>
    /// Displays native pack versions separately from distribution release versions.
    /// </summary>
    private void RenderDetails()
    {
        ThunderstorePackage listing = SelectedListing;
        if (listing != null)
            versionIndex = Mathf.Clamp(versionIndex, 0, Releases.Length - 1);
        ThunderstorePackageVersion release = SelectedVersion;
        InstalledModPackage current = SelectedInstalled;
        ContentPackDefinition included = packs.FirstOrDefault(pack => pack.ID == selection);
        if (listing == null && current == null && included != null)
        {
            bool isDefault =
                included.ID == GetActivePack(UserSettingsManager.ReadContentSelection());
            view.RenderDetails(
                new ContentEditorModEntry(
                    null,
                    null,
                    includedPack: included,
                    isActivePack: isDefault
                ),
                isDefault ? "Default game pack" : "Game pack",
                string.Empty,
                string.Empty,
                "Version " + included.Version,
                new List<string>(),
                0,
                string.Empty,
                false,
                isDefault ? "Default game pack" : "Set as default",
                !isDefault,
                false,
                false
            );
            return;
        }
        string text =
            release?.description
            ?? current?.Description
            ?? "Select a package to see its description, available versions, and installation options.";
        if (recoveryPack != null)
            text +=
                "\n\nRequired game pack: "
                + recoveryPack.ID
                + " "
                + recoveryPack.Version
                + ". The downloaded content must match before it can be installed.";
        List<string> metadata = new();
        string issue =
            current != null
            && compatibilityIssues.TryGetValue(current.ReleaseID, out string compatibilityIssue)
                ? compatibilityIssue
                : string.Empty;
        string[] installedVersions = installed
            .Where(package => package.PackageID == selection)
            .Select(package => package.Version)
            .OrderByDescending(version => version, ContentPackageManifest.VersionComparer)
            .ToArray();
        if (installedVersions.Length > 1)
            metadata.Add("Installed releases: " + string.Join(", ", installedVersions));
        if (current != null)
        {
            metadata.Add("Installed release: " + current.Version);
            foreach (
                InstalledModContent content in current.Content.Where(content =>
                    content.Version != current.Version
                )
            )
                metadata.Add("Content version: " + content.Version);
        }
        if (release != null)
        {
            metadata.Add(
                "Download size: " + (release.file_size / 1048576d).ToString("0.0") + " MB"
            );
            if (release.dependencies.Length > 0)
                text +=
                    "\n\nRequired packages:\n"
                    + string.Join("\n", release.dependencies.Select(DescribeDependency));
            if (listing.is_deprecated)
                text += "\n\nThe author has marked this package as deprecated.";
        }
        UserContentSettings preferences = UserSettingsManager.ReadContentSelection();
        string activePack = GetActivePack(preferences);
        bool pack = current?.Content.Any(content => content.IsPack) == true;
        if (current != null)
            metadata.Insert(0, pack ? "Game pack" : ContentEditorPackDialogView.ModProjectLabel);
        bool enabled =
            current
                ?.Content.Where(content => !content.IsPack)
                .All(content => IsAddOnEnabled(content, preferences)) == true;
        bool selected =
            pack
            && current.Content.Any(content =>
                content.IsPack
                && content.ID == activePack
                && content.Version == preferences.GetPackVersion(activePack)
            );
        if (pack)
            text += selected
                ? "\n\nUsed by default when starting the game."
                : "\n\nSet as default to use this game pack when starting the game.";
        string activateLabel = pack
            ? selected
                ? "Default game pack"
                : "Set as default"
            : enabled
                ? "Disable add-on"
                : "Enable add-on";
        bool inUse = current?.Content.Any(content => protectedIDs().Contains(content.ID)) == true;
        if (inUse)
            text +=
                "\n\nUsed by the open project. Close the project before replacing or removing these files.";
        string stateText =
            current == null
                ? listing?.is_deprecated == true
                    ? "Deprecated"
                    : "Available"
                : !string.IsNullOrEmpty(issue)
                    ? "Needs attention"
                    : pack
                        ? selected
                            ? "Default game pack"
                            : "Installed"
                        : enabled
                            ? "Enabled"
                            : "Disabled";
        view.RenderDetails(
            listing == null && current == null ? null : new ContentEditorModEntry(listing, current),
            stateText,
            issue,
            text,
            string.Join(" · ", metadata),
            Releases.ToList(),
            versionIndex,
            recoveryPack != null ? "Install and continue"
                : current != null && !string.IsNullOrEmpty(issue) ? "Repair"
                : current == null ? "Install"
                : current.Version == release?.version_number ? "Reinstall"
                : "Install version " + release?.version_number,
            release != null && !inUse
                || current != null && missingPacks.ContainsKey(current.ReleaseID),
            activateLabel,
            current != null && string.IsNullOrEmpty(issue) && !selected,
            current != null && !inUse,
            !string.IsNullOrEmpty(listing?.package_url ?? current?.Website)
        );
    }

    /// <summary>
    /// Names exact requirements and whether their releases are already installed.
    /// </summary>
    /// <param name="reference">The distribution dependency reference.</param>
    /// <returns>A readable package requirement and installation state.</returns>
    private string DescribeDependency(string reference)
    {
        ThunderstorePackage package = catalog.FirstOrDefault(item =>
            item.versions.Any(version => item.full_name + "-" + version.version_number == reference)
        );
        if (package == null)
            return reference + " · Checking availability during installation";
        string version = reference[(package.full_name.Length + 1)..];
        return package.name
            + " "
            + version
            + (
                installed.Any(item => item.ReleaseID == reference)
                    ? " · Installed"
                    : " · Will install"
            );
    }

    /// <summary>
    /// Loads uncached artwork for visible cards and the detail panel, canceling obsolete requests.
    /// </summary>
    /// <param name="urls">The currently visible public icon URLs.</param>
    private async void LoadIcons(string[] urls)
    {
        iconRequest?.Cancel();
        iconRequest?.Dispose();
        iconRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        CancellationToken token = iconRequest.Token;
        string[] missing = urls.Where(url => !view.HasIcon(url)).ToArray();
        for (int index = 0; index < missing.Length && !token.IsCancellationRequested; index += 4)
            await Task.WhenAll(
                missing.Skip(index).Take(4).Select(url => LoadIconAsync(url, token))
            );
    }

    /// <summary>
    /// Retrieves one card image without allowing canceled or disposed views to receive it.
    /// </summary>
    /// <param name="url">The exact public icon URL.</param>
    /// <param name="token">The visible-image request lifetime.</param>
    /// <returns>The completion of this artwork request.</returns>
    private async Task LoadIconAsync(string url, CancellationToken token)
    {
        try
        {
            byte[] bytes = await client.GetIconAsync(url, token);
            if (!disposed && !token.IsCancellationRequested)
                view.SetIcon(url, bytes);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            Debug.LogWarning("The mod listing icon could not be loaded: " + exception.Message);
        }
    }

    /// <summary>
    /// Installs the exact selected release and its dependencies.
    /// </summary>
    private void Install()
    {
        if (
            recoveryPack == null
            && SelectedInstalled != null
            && missingPacks.TryGetValue(
                SelectedInstalled.ReleaseID,
                out ContentPackNotFoundException missing
            )
        )
        {
            InstalledModPackage original = SelectedInstalled;
            RecoverMissingPack(
                missing,
                () =>
                {
                    selection = original.PackageID;
                    versionIndex = Math.Max(0, Array.IndexOf(Releases, original.Version));
                    ReadInstalled();
                    RenderRows();
                    RenderDetails();
                    if (!string.IsNullOrEmpty(store.GetCompatibilityIssue(original)))
                        Install();
                }
            );
            return;
        }
        ThunderstorePackage listing = SelectedListing;
        ThunderstorePackageVersion version = SelectedVersion;
        if (listing == null || version == null)
            return;
        InstallRelease(listing, version, recoveryPack, recoveryCompleted);
    }

    /// <summary>
    /// Installs an immutable release selection so retries cannot act on a newly selected package.
    /// </summary>
    /// <param name="listing">The selected community package.</param>
    /// <param name="version">The exact distribution release.</param>
    /// <param name="required">The optional native pack required by recovery.</param>
    /// <param name="continued">The original action to resume after installation.</param>
    private void InstallRelease(
        ThunderstorePackage listing,
        ThunderstorePackageVersion version,
        ContentPackDependency required,
        Action continued
    )
    {
        if (IsBusy || disposed)
            return;
        ClearRecovery();
        recoveryPack = required;
        recoveryCompleted = required == null ? null : continued;
        Run(
            async token =>
            {
                UserSettingsManager.PreserveContentSelection(contentRoot);
                await InstallWithCatalogRefreshAsync(
                    next =>
                        store.InstallAsync(
                            listing,
                            version,
                            catalog,
                            protectedIDs(),
                            Progress,
                            next,
                            required
                        ),
                    token
                );
                ReadInstalled();
                contentChanged();
                view.SetStatus(listing.name + " " + version.version_number + " installed.");
            },
            succeeded: () =>
                CompleteInstallation(
                    listing.full_name,
                    version.version_number,
                    required,
                    continued
                ),
            retry: () => InstallRelease(listing, version, required, continued)
        );
    }

    /// <summary>
    /// Checks native inheritance as well as distribution dependencies before declaring an installed release ready.
    /// </summary>
    /// <param name="id">The installed distribution identity.</param>
    /// <param name="version">The installed distribution version.</param>
    /// <param name="required">The optional recovery requirement owned by this install.</param>
    /// <param name="continued">The user action to resume once all native parents are available.</param>
    private void CompleteInstallation(
        string id,
        string version,
        ContentPackDependency required,
        Action continued
    )
    {
        if (required != null && recoveryPack != required)
            return;
        if (required != null)
        {
            ClearRecovery();
        }
        InstalledModPackage current = installed.Single(package =>
            package.PackageID == id && package.Version == version
        );
        Exception error = store.GetCompatibilityError(current, packs, installed);
        if (error is ContentPackNotFoundException missing)
        {
            RecoverMissingPack(
                missing,
                () => CompleteInstallation(id, version, null, continued),
                automatic: true
            );
            return;
        }
        if (error is ModPackageStore.DependencyUnavailable unavailable)
        {
            RecoverMissingPackage(
                unavailable,
                () => CompleteInstallation(id, version, null, continued)
            );
            return;
        }
        if (error != null)
        {
            ShowError(
                error,
                "View package",
                () => ShowPackage(current),
                "Your current game-pack selection was kept."
            );
            return;
        }
        selection = id;
        versionIndex = Math.Max(0, Array.IndexOf(Releases, version));
        RenderRows();
        RenderDetails();
        view.SetStatus(current.Name + " " + current.Version + " is ready.");
        continued?.Invoke();
    }

    /// <summary>
    /// Refreshes missing distribution references once before reporting an actionable installation failure.
    /// </summary>
    /// <param name="install">The transactional install or import to attempt.</param>
    /// <param name="token">The operation's cancellation lifetime.</param>
    /// <returns>The completion of installation and any necessary catalog refresh.</returns>
    private async Task InstallWithCatalogRefreshAsync(
        Func<CancellationToken, Task> install,
        CancellationToken token
    )
    {
        try
        {
            await install(token);
        }
        catch (ModPackageStore.DependencyUnavailable)
        {
            Progress("Checking dependency downloads", 0);
            await store.Catalog.RefreshAsync(token);
            catalog = store.GetAvailablePackages().ToArray();
            await install(token);
        }
    }

    /// <summary>
    /// Installs the latest online version from a browse result without another confirmation step.
    /// </summary>
    /// <param name="id">The chosen package identity.</param>
    private void InstallLatest(string id)
    {
        if (IsBusy || disposed)
            return;
        selection = id;
        versionIndex = Mathf.Max(
            0,
            Array.IndexOf(Releases, SelectedListing?.Latest?.version_number)
        );
        Install();
    }

    /// <summary>
    /// Imports a ZIP selected through the toolkit's existing native dialog.
    /// </summary>
    private void Import() => ChooseArchive(recoveryPack, recoveryCompleted);

    /// <summary>
    /// Retains the requested dependency when the native picker must be retried.
    /// </summary>
    /// <param name="required">The native content being repaired, when applicable.</param>
    /// <param name="continued">The action to resume after the required content is installed.</param>
    private void ChooseArchive(ContentPackDependency required, Action continued)
    {
        if (IsBusy || disposed)
            return;
        string path;
        try
        {
            path = selectArchive();
        }
        catch (Exception exception)
        {
            ClearRecovery();
            ShowError(exception, "Import from file", () => ChooseArchive(required, continued));
            return;
        }
        if (string.IsNullOrEmpty(path))
        {
            ClearRecovery();
            return;
        }
        InstallArchive(path, required, continued);
    }

    /// <summary>
    /// Retries one chosen archive without depending on a later browser selection.
    /// </summary>
    /// <param name="path">The archive originally selected by the user.</param>
    /// <param name="required">The native content being repaired, when applicable.</param>
    /// <param name="continued">The action to resume after successful installation.</param>
    private void InstallArchive(string path, ContentPackDependency required, Action continued)
    {
        if (IsBusy || disposed)
            return;
        ClearRecovery();
        recoveryPack = required;
        recoveryCompleted = required == null ? null : continued;
        InstalledModPackage imported = null;
        Run(
            async token =>
            {
                UserSettingsManager.PreserveContentSelection(contentRoot);
                await InstallWithCatalogRefreshAsync(
                    async next =>
                    {
                        imported = await store.InstallLocalAsync(
                            path,
                            protectedIDs(),
                            Progress,
                            next,
                            required
                        );
                    },
                    token
                );
                installedTab = true;
                contentChanged();
                view.SetStatus("Mod installed from file.");
            },
            succeeded: () =>
                CompleteInstallation(imported.PackageID, imported.Version, required, continued),
            retry: () => InstallArchive(path, required, continued)
        );
    }

    /// <summary>
    /// Reports download and staging progress without blocking rendering.
    /// </summary>
    /// <param name="message">The operation stage.</param>
    /// <param name="value">The completed download fraction.</param>
    private void Progress(string message, float value)
    {
        if (!disposed)
        {
            view.SetStatus(message + " · " + Mathf.RoundToInt(value * 100) + "%");
            OperationChanged?.Invoke(message, value, true);
        }
    }

    /// <summary>
    /// Retains a visible correction link and presents the same action in the existing dialog.
    /// </summary>
    /// <param name="exception">The failure whose details are also written to the application log.</param>
    /// <param name="label">The corrective action's visible label.</param>
    /// <param name="correction">The repair, navigation, or retry action, or null to open diagnostics.</param>
    /// <param name="note">Additional context that helps the user choose the correction.</param>
    private void ShowError(
        Exception exception,
        string label = "Open log",
        Action correction = null,
        string note = null
    )
    {
        GameLogger.Warning(exception.ToString());
        correction ??= view.RequestDiagnostics;
        view.ShowFailure(exception.Message, label, correction, note);
    }

    /// <summary>
    /// Selects an exact installed release so its disable, update, and removal controls are available.
    /// </summary>
    /// <param name="package">The installed release that needs attention.</param>
    private void ShowPackage(InstalledModPackage package)
    {
        navigate(ContentEditorPage.Library);
        view.SelectPackage(package.PackageID);
        SelectVersion(Math.Max(0, Array.IndexOf(Releases, package.Version)));
    }

    /// <summary>
    /// Restores the exact add-on selection before resuming a failed activation.
    /// </summary>
    /// <param name="package">The release originally selected for activation.</param>
    private void ActivatePackage(InstalledModPackage package)
    {
        ShowPackage(package);
        Activate();
    }

    /// <summary>
    /// Routes selection failures to missing dependencies or the settings file that needs attention.
    /// </summary>
    /// <param name="exception">The failed selection update.</param>
    /// <param name="retry">Repeats the exact selection after its requirements are available.</param>
    private void ShowSelectionError(Exception exception, Action retry)
    {
        if (ContentPackNotFoundException.FromException(exception) is { } missing)
            RecoverMissingPack(missing, retry);
        else if (exception is ModPackageStore.DependencyUnavailable unavailable)
            RecoverMissingPackage(unavailable, retry);
        else
        {
            try
            {
                UserSettingsManager.ReadContentSelection();
            }
            catch (Exception settingsError)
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
    /// Locates an exact distribution requirement before offering its installation or focused search.
    /// </summary>
    /// <param name="missing">The unavailable distribution release.</param>
    /// <param name="continued">The original action to resume after a verified installation.</param>
    private void RecoverMissingPackage(
        ModPackageStore.DependencyUnavailable missing,
        Action continued
    )
    {
        Run(
            async token =>
            {
                catalog = store.GetAvailablePackages().ToArray();
                if (
                    !catalog.Any(package =>
                        package.versions.Any(version =>
                            package.full_name + "-" + version.version_number == missing.Reference
                        )
                    )
                )
                {
                    try
                    {
                        await store.Catalog.RefreshAsync(token);
                        catalog = store.GetAvailablePackages().ToArray();
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        GameLogger.Warning(exception.ToString());
                    }
                }
            },
            false,
            succeeded: () =>
            {
                var match = catalog
                    .SelectMany(package =>
                        package.versions.Select(version => (Package: package, Version: version))
                    )
                    .FirstOrDefault(item =>
                        item.Package.full_name + "-" + item.Version.version_number
                        == missing.Reference
                    );
                if (match.Package != null)
                    recoveryDialog(
                        missing.Message,
                        "Install and continue",
                        () => InstallRelease(match.Package, match.Version, null, continued),
                        null,
                        "Other installed versions will be kept."
                    );
                else
                    ShowError(
                        missing,
                        "Find required package",
                        () =>
                        {
                            navigate(ContentEditorPage.Browse);
                            view.SearchForDependency(
                                missing.Reference.LastIndexOf('-') > 0
                                    ? missing.Reference[..missing.Reference.LastIndexOf('-')]
                                    : missing.Reference
                            );
                            RenderRows(true);
                            RenderDetails();
                        }
                    );
            },
            retry: () => RecoverMissingPackage(missing, continued)
        );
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
    /// Updates the existing game content-selection settings without opening a game runtime.
    /// </summary>
    private void Activate()
    {
        InstalledModPackage current = SelectedInstalled;
        ContentPackDefinition included = packs.FirstOrDefault(pack => pack.ID == selection);
        string packID =
            current?.Content.FirstOrDefault(content => content.IsPack)?.ID ?? included?.ID;
        if (packID != null)
        {
            SetActivePack(
                packID,
                current?.Content.First(content => content.IsPack).Version ?? included.Version
            );
            return;
        }
        if (current == null)
            return;
        try
        {
            UserContentSettings preferences = UserSettingsManager.ReadContentSelection();
            InstalledModContent[] mods = current
                .Content.Where(content => !content.IsPack)
                .ToArray();
            if (mods.Any(content => !IsAddOnEnabled(content, preferences)))
                EnableRequiredAddOns(current);
            else
            {
                string activePack = GetActivePack(preferences);
                InstalledModPackage dependent = installed.FirstOrDefault(candidate =>
                    candidate.ReleaseID != current.ReleaseID
                    && IsPackageEnabled(candidate, activePack, preferences)
                    && store
                        .GetRequiredPackages(candidate)
                        .Any(required => required.ReleaseID == current.ReleaseID)
                );
                if (dependent != null)
                {
                    ShowError(
                        new InvalidOperationException(
                            dependent.Name
                                + " requires this add-on. Disable that package or choose another default game pack first."
                        ),
                        "View " + dependent.Name,
                        () => ShowPackage(dependent)
                    );
                    return;
                }
                UserSettingsManager.UpdateContentSelection(contentRoot, null, null, mods, false);
            }
            RenderRows();
            RenderDetails();
            view.SetStatus("Add-on selection saved. The game will use it when content next loads.");
        }
        catch (Exception exception)
        {
            ShowSelectionError(exception, () => ActivatePackage(current));
        }
    }

    /// <summary>
    /// Saves an installed pack as the startup default through the existing game settings.
    /// </summary>
    /// <param name="id">The installed pack selected by the player.</param>
    /// <param name="version">The selected native pack release.</param>
    private void SetActivePack(string id, string version)
    {
        try
        {
            ContentPackDefinition pack = packs.Single(item =>
                item.ID == id && item.Version == version
            );
            ContentPackLoader.CreatePackResolver(contentRoot, id, version);
            UserContentSettings preferences = UserSettingsManager.ReadContentSelection();
            InstalledModContent[] mods = installed
                .Where(item => IsPackageEnabled(item, id, preferences))
                .SelectMany(package => store.GetRequiredPackages(package))
                .SelectMany(item => item.Content)
                .Where(content => !content.IsPack && content.BasePackVersion == version)
                .ToArray();
            UserSettingsManager.UpdateContentSelection(contentRoot, id, null, mods, true, version);
            RenderRows();
            RenderDetails();
            view.SetStatus("Default game pack set to " + pack.DisplayName + ".");
        }
        catch (Exception exception)
        {
            ShowSelectionError(exception, () => SetActivePack(id, version));
            RenderRows();
        }
    }

    /// <summary>
    /// Opens the player order for the selected game pack and saves it through the shared game settings.
    /// </summary>
    private void ShowLoadOrder()
    {
        try
        {
            UserContentSettings preferences = UserSettingsManager.ReadContentSelection();
            string id = GetActivePack(preferences);
            ContentPackDefinition pack =
                packs
                    .Where(item =>
                        item.ID == id
                        && (
                            string.IsNullOrEmpty(preferences.GetPackVersion(id))
                            || item.Version == preferences.GetPackVersion(id)
                        )
                    )
                    .OrderByDescending(item => item.Version, ContentPackageManifest.VersionComparer)
                    .FirstOrDefault()
                ?? packs.FirstOrDefault();
            if (pack == null)
                return;
            IReadOnlyList<ContentModDefinition> mods = UserSettingsManager.ReadModLoadOrder(
                contentRoot,
                pack.ID
            );
            view.ShowLoadOrder(
                pack.DisplayName,
                mods,
                order =>
                {
                    UserSettingsManager.UpdateModLoadOrder(contentRoot, pack.ID, mods, order);
                    view.SetStatus("Load order saved.");
                },
                exception =>
                    ShowError(
                        exception,
                        "Reload load order",
                        () =>
                        {
                            view.CloseLoadOrder();
                            ShowLoadOrder();
                        }
                    )
            );
        }
        catch (Exception exception)
        {
            ShowSelectionError(exception, ShowLoadOrder);
        }
    }

    /// <summary>
    /// Enables a package's complete dependency chain in one settings update.
    /// </summary>
    /// <param name="package">The package whose add-ons are being enabled.</param>
    private void EnableRequiredAddOns(InstalledModPackage package)
    {
        InstalledModContent[] mods = store
            .GetRequiredPackages(package)
            .SelectMany(item => item.Content)
            .Where(content => !content.IsPack)
            .ToArray();
        UserSettingsManager.UpdateContentSelection(contentRoot, null, null, mods, true);
    }

    /// <summary>
    /// Checks whether a package supplies the selected pack or any enabled compatible add-on.
    /// </summary>
    /// <param name="package">The installed package to inspect.</param>
    /// <param name="activePack">The selected pack identity.</param>
    /// <param name="preferences">The recorded enabled state for each game pack.</param>
    /// <returns>Whether this package participates in the selected content.</returns>
    private static bool IsPackageEnabled(
        InstalledModPackage package,
        string activePack,
        UserContentSettings preferences
    ) =>
        package.Content.Any(content =>
            content.IsPack
                ? content.ID == activePack
                    && (
                        string.IsNullOrEmpty(preferences.GetPackVersion(activePack))
                        || content.Version == preferences.GetPackVersion(activePack)
                    )
                : content.BasePackID == activePack
                    && content.BasePackVersion == preferences.GetPackVersion(activePack)
                    && IsAddOnEnabled(content, preferences)
        );

    /// <summary>
    /// Checks both the disabled list and the last applied membership of an add-on.
    /// </summary>
    /// <param name="content">The installed add-on to check.</param>
    /// <param name="preferences">The saved content selection.</param>
    /// <returns>Whether the add-on is enabled for its game pack.</returns>
    private static bool IsAddOnEnabled(InstalledModContent content, UserContentSettings preferences)
    {
        IReadOnlyList<string> order = preferences.GetModLoadOrder(
            content.BasePackID,
            content.BasePackVersion
        );
        if (order == null)
            return !preferences.DisabledModIDs.Contains(content.ID);
        int index = order.ToList().IndexOf(content.ID);
        IReadOnlyList<string> versions = preferences.GetModVersions(
            content.BasePackID,
            content.BasePackVersion
        );
        return index >= 0
            && (versions == null || versions.ElementAtOrDefault(index) == content.Version);
    }

    /// <summary>
    /// Resolves a blank preference to the installation's default game pack.
    /// </summary>
    /// <param name="preferences">The saved content selection.</param>
    /// <returns>The selected game pack's ID.</returns>
    private string GetActivePack(UserContentSettings preferences) =>
        string.IsNullOrWhiteSpace(preferences.ActivePackID)
            ? catalogDefaultPack
            : preferences.ActivePackID;

    /// <summary>
    /// Confirms removal while keeping the exact selected package stable across the prompt.
    /// </summary>
    private void Uninstall()
    {
        InstalledModPackage current = SelectedInstalled;
        if (current == null)
            return;
        ConfirmUninstall(current);
    }

    /// <summary>
    /// Confirms removing the captured release, including when retrying a failed removal.
    /// </summary>
    /// <param name="current">The exact release selected for removal.</param>
    private void ConfirmUninstall(InstalledModPackage current)
    {
        confirm(
            "Uninstall "
                + current.Name
                + "?\n\nIts files will be retained in the mod manager's recovery folder. Existing saves may require this content.",
            "Uninstall",
            () =>
                Run(
                    token =>
                    {
                        token.ThrowIfCancellationRequested();
                        store.Uninstall(current, protectedIDs());
                        RefreshAfterRemoval(current.Content);
                        view.SetStatus(current.Name + " uninstalled.");
                        return Task.CompletedTask;
                    },
                    retry: () => ConfirmUninstall(current)
                ),
            "Saves will not be deleted."
        );
    }

    /// <summary>
    /// Offers removal of the exact conflicting copy after the failed install has released its lease.
    /// </summary>
    /// <param name="conflict">The existing installation reported by the package store.</param>
    /// <param name="retryInstall">Continues the requested install after confirmed removal.</param>
    private void ConfirmConflictRemoval(
        ModPackageStore.InstallationConflict conflict,
        Action retryInstall = null
    )
    {
        bool hasVersion = !string.IsNullOrWhiteSpace(conflict.Version);
        string copy = !hasVersion ? conflict.Name : conflict.Name + " " + conflict.Version;
        confirm(
            conflict.Message
                + "\n\nDelete "
                + (hasVersion ? "version " + conflict.Version : "this copy")
                + "? Its files will be moved to recovery.",
            "Delete existing copy",
            () =>
                Run(
                    token =>
                    {
                        token.ThrowIfCancellationRequested();
                        InstalledModContent[] removed = store.RemoveConflictingInstallation(
                            conflict,
                            protectedIDs()
                        );
                        RefreshAfterRemoval(removed);
                        view.SetStatus(copy + " moved to recovery.");
                        return Task.CompletedTask;
                    },
                    succeeded: retryInstall,
                    retry: () => ConfirmConflictRemoval(conflict, retryInstall)
                ),
            "Saves will not be deleted."
        );
    }

    /// <summary>
    /// Removes stale selections and reloads available project baselines after deleting installed content.
    /// </summary>
    /// <param name="removed">The native definitions removed from the library.</param>
    private void RefreshAfterRemoval(InstalledModContent[] removed)
    {
        var remaining = store.GetInstalled().SelectMany(package => package.Content).ToArray();
        removed = removed
            .Where(content =>
                !remaining.Any(owned =>
                    owned.ID == content.ID
                    && owned.Version == content.Version
                    && owned.IsPack == content.IsPack
                    && owned.BasePackID == content.BasePackID
                    && owned.BasePackVersion == content.BasePackVersion
                )
            )
            .ToArray();
        UserContentSettings preferences = UserSettingsManager.ReadContentSelection();
        string activePack = GetActivePack(preferences);
        string nextPack = removed.Any(content =>
            content.IsPack
            && content.ID == activePack
            && (
                string.IsNullOrEmpty(preferences.GetPackVersion(activePack))
                || content.Version == preferences.GetPackVersion(activePack)
            )
        )
            ? string.Empty
            : null;
        UserSettingsManager.UpdateContentSelection(
            contentRoot,
            nextPack,
            string.Empty,
            removed
                .Where(content =>
                    !content.IsPack
                    && content.BasePackVersion == preferences.GetPackVersion(content.BasePackID)
                    && IsAddOnEnabled(content, preferences)
                )
                .ToArray(),
            false
        );
        contentChanged();
    }

    /// <summary>
    /// Opens the selected package's public listing through an HTTPS-only browser link.
    /// </summary>
    private void OpenListing()
    {
        string url = SelectedListing?.package_url ?? SelectedInstalled?.Website;
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri uri) && uri.Scheme == Uri.UriSchemeHttps)
            Application.OpenURL(uri.AbsoluteUri);
    }

    /// <summary>
    /// Reveals installed content using the toolkit's existing folder command.
    /// </summary>
    private void OpenFolder()
    {
        InstalledModContent content = SelectedInstalled?.Content.FirstOrDefault();
        if (content != null)
            Application.OpenURL(
                new Uri(
                    Path.Combine(
                        ContentFileResolver.ResolveModsRootPath(contentRoot),
                        content.Folder
                    )
                ).AbsoluteUri
            );
    }

    /// <summary>
    /// Runs one cancellable operation and keeps errors in their owning screen.
    /// </summary>
    /// <param name="action">The download or filesystem operation.</param>
    /// <param name="changesFiles">Whether package files are being changed and browsing must pause.</param>
    /// <param name="succeeded">Resumes the caller after a successful operation and UI cleanup.</param>
    /// <param name="retry">Retries the exact original operation after the user requests it.</param>
    private async void Run(
        Func<CancellationToken, Task> action,
        bool changesFiles = true,
        Action succeeded = null,
        Action retry = null
    )
    {
        if (IsBusy || disposed)
            return;
        int generation = recoveryGeneration;
        string operationResult = "No active downloads";
        ModPackageStore.InstallationConflict installConflict = null;
        ModPackageStore.DependencyConflict dependencyConflict = null;
        bool successful = false;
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
                ClearRecovery();
                operationResult = "Content operation canceled";
                view.SetStatus("Operation canceled. Previously installed content was retained.");
            },
            () =>
            {
                if (changesFiles)
                    OperationChanged?.Invoke(operationResult, 1, false);
                try
                {
                    ReadInstalled();
                    RenderRows();
                    RenderDetails();
                }
                catch (Exception exception)
                {
                    successful = false;
                    failure = exception;
                    installConflict = null;
                    dependencyConflict = null;
                    retry = () => Show(installedTab);
                    view.SetStatus(exception.Message);
                }
            },
            lifetime.Token
        );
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
            ClearRecovery();
            ConfirmConflictRemoval(installConflict, retry);
        }
        if (dependencyConflict != null && !disposed)
        {
            ClearRecovery();
            InstalledModPackage dependent = installed.FirstOrDefault(package =>
                package.PackageID == dependencyConflict.DependentID
                    && package.Version == dependencyConflict.DependentVersion
                || package.Content.Any(content =>
                    content.ID == dependencyConflict.DependentID
                    && content.Version == dependencyConflict.DependentVersion
                )
            );
            string dependentID = dependent?.PackageID ?? dependencyConflict.DependentID;
            ShowError(
                dependencyConflict,
                "View " + dependencyConflict.DependentName,
                () =>
                {
                    if (dependent != null)
                        ShowPackage(dependent);
                    else
                    {
                        navigate(ContentEditorPage.Library);
                        view.SelectPackage(dependentID);
                    }
                },
                null
            );
        }
        else if (
            failure is InvalidDataException
            && recoveryPack != null
            && installConflict == null
            && !disposed
        )
        {
            ContentPackDependency required = recoveryPack;
            Action continued = recoveryCompleted;
            string failedSelection = selection;
            ClearRecovery();
            ShowError(
                failure,
                "Choose another release",
                () =>
                {
                    navigate(ContentEditorPage.Browse);
                    recoveryPack = required;
                    recoveryCompleted = continued;
                    FindRecoveryCandidates(required.ID, out string query);
                    view.SearchForDependency(query);
                    RenderRows(true);
                    if (failedSelection != null)
                        view.SelectPackage(failedSelection);
                    RenderDetails();
                },
                "Previously installed content was retained."
            );
        }
        else if (failure != null && !disposed && installConflict == null)
        {
            ClearRecovery();
            if (ContentPackNotFoundException.FromException(failure) is { } missing)
                RecoverMissingPack(missing, retry);
            else if (failure is ModPackageStore.DependencyUnavailable unavailable)
                RecoverMissingPackage(unavailable, retry);
            else if (failure is ModPackageStore.ContentInUse && releaseProject != null)
                ShowError(
                    failure,
                    "Close project and retry",
                    () => releaseProject(retry ?? (() => Show(installedTab))),
                    "You can save or discard pending edits before closing."
                );
            else
                ShowError(
                    failure,
                    retry == null ? "Open log" : "Retry operation",
                    retry,
                    "Review the installed library before retrying if the operation had already finished."
                );
        }
    }

    /// <summary>
    /// Hides the page while application-owned file operations retain visible global progress.
    /// </summary>
    private void Close()
    {
        ClearRecovery();
        iconRequest?.Cancel();
        searchRequest?.Cancel();
        view.Hide();
    }

    /// <summary>
    /// Cancels an installation while retaining its visible progress and rollback feedback.
    /// </summary>
    internal void Cancel()
    {
        ClearRecovery();
        operation.Cancel();
    }

    /// <summary>
    /// Releases the pending retry when recovery is canceled, completed, or left for another workflow.
    /// </summary>
    private void ClearRecovery()
    {
        recoveryGeneration++;
        recoveryPack = null;
        recoveryCompleted = null;
    }

    /// <summary>
    /// Defers quitting until a running transaction has canceled or committed.
    /// </summary>
    /// <returns>Whether the host may quit immediately.</returns>
    internal bool CanQuit() => operation.CanQuit();

    /// <summary>
    /// Disconnects the view and cancels all work owned by this manager.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        ClearRecovery();
        operation.Dispose();
        searchRequest?.Cancel();
        searchRequest?.Dispose();
        lifetime.Cancel();
        lifetime.Dispose();
        iconRequest?.Cancel();
        iconRequest?.Dispose();
        view.ActivePackRequested -= SetActivePack;
        view.LoadOrderRequested -= ShowLoadOrder;
        view.RefreshRequested -= Refresh;
        view.ImportRequested -= Import;
        view.CloseRequested -= Close;
        view.CancelRequested -= Cancel;
        view.InstallRequested -= Install;
        view.QuickInstallRequested -= InstallLatest;
        view.ActivateRequested -= Activate;
        view.UninstallRequested -= Uninstall;
        view.ListingRequested -= OpenListing;
        view.FolderRequested -= OpenFolder;
        view.SearchChanged -= Search;
        view.SelectionChanged -= Select;
        view.VersionChanged -= SelectVersion;
        view.CriteriaChanged -= ChangeCriteria;
        view.IconsRequested -= LoadIcons;
    }
}
