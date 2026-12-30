using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
    private readonly Action<string, string> relocateProject;
    private readonly Action<ContentEditorPage> navigate;
    private readonly Func<Task<string>> selectArchive;
    private readonly CancellationTokenSource lifetime = new();
    private Dictionary<InstalledModPackage, Exception> compatibilityIssues = new();
    private readonly ContentEditorModRecoveryController recovery;
    private CancellationTokenSource iconRequest;
    private CancellationTokenSource searchRequest;
    private ThunderstorePackage[] catalog = Array.Empty<ThunderstorePackage>();
    private IReadOnlyList<InstalledModPackage> library = Array.Empty<InstalledModPackage>();
    private IReadOnlyList<InstalledModPackage> packages = Array.Empty<InstalledModPackage>();
    private IReadOnlyList<InstalledModPackage> installed => installedTab ? library : packages;
    private IReadOnlyList<ContentPackDefinition> packs = Array.Empty<ContentPackDefinition>();
    private string catalogDefaultPack;
    private string selection;
    private bool installedTab;
    private (string Version, string ProjectFolder) selectedRelease;
    private bool choosingArchive;
    private bool disposed;
    internal bool IsBusy => choosingArchive || recovery.IsBusy;
    internal event Action<string, float, bool> OperationChanged
    {
        add => recovery.OperationChanged += value;
        remove => recovery.OperationChanged -= value;
    }
    private ThunderstorePackage SelectedListing =>
        catalog.FirstOrDefault(package => package.full_name == selection);

    private InstalledModPackage SelectedInstalled =>
        installed.FirstOrDefault(package =>
            package.LibraryID == selection
            && (package.Version, package.ProjectFolder) == selectedRelease
        );

    private ContentPackDefinition SelectedIncludedPack =>
        SelectedListing != null || installed.Any(package => package.LibraryID == selection)
            ? null
            : ContentEditorModCatalog.SelectPackRelease(packs, selection, selectedRelease.Version);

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
    /// <param name="relocateProject">Retains the recent project after moving a loose mod.</param>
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
        Func<Task<string>> selectArchive = null,
        Action<string, string> relocateProject = null
    )
    {
        this.view = view;
        this.contentRoot = contentRoot;
        this.protectedIDs = protectedIDs;
        this.confirm = confirm;
        this.contentChanged = contentChanged;
        this.relocateProject = relocateProject;
        Action<string, string, Action, Action, string> showRecovery =
            recoveryDialog
            ?? ((message, label, action, _, note) => confirm(message, label, action, note));
        this.navigate =
            navigate ?? (page => Show(page == ContentEditorPage.Library, refresh: false));
        this.selectArchive =
            selectArchive
            ?? (
                () =>
                    ContentEditorFileDialog.OpenFileAsync(
                        ContentFileResolver.ResolveModsRootPath(contentRoot),
                        new[] { ".zip" },
                        lifetime.Token
                    )
            );
        store = packageStore ?? new ModPackageStore(contentRoot, client);
        recovery = new ContentEditorModRecoveryController(
            view,
            store,
            showRecovery,
            this.navigate,
            releaseProject,
            RefreshLibrary
        );
        recovery.InstallRequested += InstallRelease;
        recovery.ReviewRequested += ReviewPacks;
        recovery.PackageReviewRequested += ReviewPackages;
        recovery.ImportRequested += ChooseArchive;
        recovery.ConflictRemovalRequested += ConfirmConflictRemoval;
        recovery.DependencyConflictRequested += ShowDependencyConflict;

        view.ActivePackRequested += SetActivePack;
        view.LoadOrderRequested += ShowLoadOrder;
        view.CleanupRequested += ReviewStorage;
        view.RefreshRequested += Refresh;
        view.ImportRequested += Import;
        view.Hidden += CancelPageRequests;
        view.CancelRequested += Cancel;
        view.InstallRequested += Install;
        view.QuickInstallRequested += InstallLatest;
        view.ActivateRequested += Activate;
        view.CardActivationRequested += ActivateLibraryCard;
        view.UninstallRequested += Uninstall;
        view.ListingRequested += OpenListing;
        view.CardListingRequested += OpenWebsite;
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
        // Navigation must not invalidate the continuation of a removal, install or cleanup.
        if (!IsBusy)
            recovery.Clear();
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
            selectedRelease = default;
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
            recovery.ShowError(exception);
        }
    }

    /// <summary>
    /// Starts recovery without exposing the operation's continuation state to the page controller.
    /// </summary>
    /// <param name="missing">The required native pack.</param>
    /// <param name="continued">The action to resume after verification.</param>
    /// <param name="automatic">Whether its known dependency installation is already authorized.</param>
    internal void RecoverMissingPack(
        ContentPackNotFoundException missing,
        Action continued = null,
        bool automatic = false
    ) => recovery.RecoverMissingPack(missing, continued, automatic);

    /// <summary>
    /// Refreshes the library projection after an installation or recovery operation.
    /// </summary>
    private void RefreshLibrary()
    {
        var project = selectedRelease.ProjectFolder == null ? null : SelectedInstalled;
        ReadInstalled();
        // Editing a version or installing the first release can change both picker and card.
        if (project != null && FindCopy(project) is { } current)
        {
            selection = current.LibraryID;
            selectedRelease = (current.Version, current.ProjectFolder);
        }
        RenderRows();
        RenderDetails();
    }

    /// <summary>
    /// Resolves an installed release or an editable mod in its original project folder.
    /// </summary>
    /// <param name="original">The copy selected before refreshing the inventory.</param>
    /// <returns>The same copy in the current library, or null if it has gone away.</returns>
    private InstalledModPackage FindCopy(InstalledModPackage original) =>
        library.FirstOrDefault(copy =>
            copy.PackageID == original.PackageID
            && (
                original.IsDevelopment
                    ? copy.IsDevelopment && copy.Content[0].ID == original.Content[0].ID
                    : !copy.IsDevelopment && copy.Version == original.Version
            )
        );

    /// <summary>
    /// Refreshes the public catalog while retaining usable offline data after a failure.
    /// </summary>
    private void Refresh() =>
        recovery.Run(
            async token =>
            {
                view.SetStatus("Checking Thunderstore…");
                await store.Catalog.RefreshAsync(token);
                var categories = store
                    .GetAvailablePackages()
                    .SelectMany(package => package.categories ?? Array.Empty<string>())
                    .ToArray();
                view.Filters.SetOptions(store.Catalog.ReadFilters(), categories);
                ThunderstoreCommunityFilters filters = await store.Catalog.RefreshFiltersAsync(
                    token
                );
                view.Filters.SetOptions(filters, categories);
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
        var inventory = store.GetLibrary();
        var listings = store.GetAvailablePackages().ToArray();
        catalogDefaultPack = ContentDefinitionSerializer
            .Deserialize<ContentCatalogDefinition>(Path.Combine(contentRoot, "catalog.xml"))
            .ActivePackID;
        UserContentSettings preferences = UserSettingsManager.ReadContentSelection();
        string active = GetActivePack(preferences);
        string activeVersion = preferences.GetPackVersion(active);
        packs = ContentPackLoader
            .DiscoverPackReleases(
                contentRoot,
                new[]
                {
                    new ContentPackDependency { ID = active, Version = activeVersion },
                },
                includeInstalledReleases: true
            )
            .ToArray();
        compatibilityIssues = inventory.ToDictionary(
            package => package,
            package => store.GetCompatibilityError(package, inventory)
        );
        library = inventory;
        packages = inventory.Where(package => !package.IsDevelopment).ToArray();
        catalog = listings;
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
            selectedRelease = default;
            RenderRows();
        }
        RenderDetails();
    }

    /// <summary>
    /// Builds one ordered set of choices, keeping development copies distinct from installed releases.
    /// </summary>
    /// <param name="listing">The current distribution listing, if available.</param>
    /// <param name="copies">Installed and development copies on this card.</param>
    /// <returns>Picker options ordered by version and then by project folder.</returns>
    private (string Version, string ProjectFolder)[] GetReleases(
        ThunderstorePackage listing,
        InstalledModPackage[] copies
    )
    {
        var choices = copies.Select(copy => (copy.Version, copy.ProjectFolder)).ToHashSet();
        if (listing != null)
        {
            foreach (var release in listing.versions)
                choices.Add((release.version_number, null));
        }
        else if (copies.Length == 0)
        {
            foreach (var pack in packs)
                if (pack.ID == selection)
                    choices.Add((pack.Version, null));
        }
        return choices
            .OrderByDescending(choice => choice.Version, ContentPackageManifest.VersionComparer)
            .ThenBy(choice => choice.ProjectFolder, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Finds the download for the selected version, excluding working copies.
    /// </summary>
    /// <param name="listing">The selected community listing.</param>
    /// <returns>The selected distribution release, or null for an unavailable or local release.</returns>
    private ThunderstorePackageVersion GetDownload(ThunderstorePackage listing) =>
        selectedRelease.ProjectFolder == null
            ? listing?.versions.FirstOrDefault(version =>
                version.version_number == selectedRelease.Version
            )
            : null;

    /// <summary>
    /// Selects the enabled release represented by an installed package in the Library.
    /// </summary>
    /// <param name="releases">The installed releases of one package.</param>
    /// <param name="activePack">The default game pack's identity.</param>
    /// <param name="preferences">The saved content selection.</param>
    /// <returns>The release used by the default pack or an enabled add-on release for another pack.</returns>
    private InstalledModPackage GetEnabledLibraryRelease(
        IEnumerable<InstalledModPackage> releases,
        string activePack,
        UserContentSettings preferences
    )
    {
        var ordered = releases
            .OrderByDescending(package => package.Version, ContentPackageManifest.VersionComparer)
            .ToArray();
        InstalledModPackage active = ordered.FirstOrDefault(package =>
            IsPackageEnabled(package, activePack, preferences)
        );
        if (
            active != null
            && (
                active.Content.Any(content => content.IsPack)
                || AreAddOnsEnabled(active, preferences)
            )
        )
            return active;
        return ordered.FirstOrDefault(package => AreAddOnsEnabled(package, preferences)) ?? active;
    }

    /// <summary>
    /// Selects an exact release for install, update, or rollback.
    /// </summary>
    /// <param name="index">The selected distribution version index.</param>
    private void SelectVersion(int index) => RenderDetails(index);

    /// <summary>
    /// Queries the catalog while preserving stable selection and ordinary scroll position.
    /// </summary>
    /// <param name="resetScroll">Whether changed criteria require showing the first result.</param>
    private void RenderRows(bool resetScroll = false)
    {
        ContentEditorModFilterOptions filters = view.Filters.Read();
        if (recovery.HasRequirement)
            filters.ShowDeprecated = true;
        IEnumerable<ContentEditorModEntry> rows = ContentEditorModCatalog.Find(
            catalog,
            installed,
            installedTab,
            installedTab ? string.Empty : view.Search,
            filters,
            installedTab ? ContentEditorModSort.Name : view.Sort
        );
        UserContentSettings preferences = UserSettingsManager.ReadContentSelection();
        string activePack = GetActivePack(preferences);
        string activeVersion = GetActivePackVersion(activePack, preferences);
        HashSet<string> managedIDs = new(
            installed.SelectMany(item => item.Content).Select(item => item.ID)
        );
        if (installedTab)
            rows = rows.Concat(
                packs
                    .GroupBy(pack => pack.ID, StringComparer.Ordinal)
                    .Select(group =>
                        group
                            .OrderByDescending(pack =>
                                pack.ID == activePack && pack.Version == activeVersion
                            )
                            .ThenByDescending(
                                pack => pack.Version,
                                ContentPackageManifest.VersionComparer
                            )
                            .First()
                    )
                    .Where(pack => !managedIDs.Contains(pack.ID))
                    .Select(pack => new ContentEditorModEntry(null, null, includedPack: pack))
            );
        var installedReleases = installed.ToLookup(
            package => package.LibraryID,
            StringComparer.Ordinal
        );
        rows = rows.Select(entry =>
        {
            IEnumerable<InstalledModPackage> releases = installedReleases[entry.ID];
            InstalledModPackage selected = installedTab
                ? GetEnabledLibraryRelease(releases, activePack, preferences) ?? entry.Installation
                : entry.Installation;
            return new ContentEditorModEntry(
                entry.Listing,
                selected,
                selected == null ? null : compatibilityIssues[selected]?.Message,
                entry.IncludedPack,
                entry.IncludedPack?.ID == activePack && entry.IncludedPack.Version == activeVersion
                    || selected?.Content.Any(content =>
                        content.IsPack
                        && content.ID == activePack
                        && content.Version == activeVersion
                    ) == true,
                entry.Installation?.Version,
                selected is { Content.Length: > 0 }
                && !selected.Content.Any(content => content.IsPack)
                    ? installedTab
                        ? AreAddOnsEnabled(selected, preferences)
                        : releases.Any(release => AreAddOnsEnabled(release, preferences))
                    : null,
                displayRelease: installedTab ? null : entry.Listing?.Latest
            );
        });
        if (installedTab)
            rows = rows.OrderBy(entry => entry.IsGamePack)
                .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase);
        var entries = rows.ToArray();
        view.RenderActivePacks(packs, activePack, activeVersion);
        if (!entries.Any(entry => entry.ID == selection))
        {
            selection = entries.FirstOrDefault()?.ID;
            selectedRelease = default;
        }
        view.RenderRows(
            entries,
            installedTab,
            installedTab
                ? entries.Length
                : catalog
                    .Select(package => package.full_name)
                    .Union(installed.Select(package => package.LibraryID), StringComparer.Ordinal)
                    .Count(),
            resetScroll
        );
    }

    /// <summary>
    /// Displays native pack versions separately from distribution release versions.
    /// </summary>
    /// <param name="pickerIndex">The newly chosen row, or null to retain the selected copy across refreshes.</param>
    private void RenderDetails(int? pickerIndex = null)
    {
        ThunderstorePackage listing = SelectedListing;
        var copies = installed.Where(package => package.LibraryID == selection).ToArray();
        var releases = GetReleases(listing, copies);
        UserContentSettings preferences = UserSettingsManager.ReadContentSelection();
        string activePack = GetActivePack(preferences);
        string activeVersion = GetActivePackVersion(activePack, preferences);
        int versionIndex = pickerIndex ?? Array.IndexOf(releases, selectedRelease);
        if (versionIndex < 0 && installedTab)
        {
            var preferred = GetEnabledLibraryRelease(copies, activePack, preferences);
            if (preferred == null && copies.Any(copy => copy.IsDevelopment))
                preferred = ContentEditorModCatalog.LatestInstallation(copies);
            var version = preferred?.Version ?? (selection == activePack ? activeVersion : null);
            versionIndex = Array.IndexOf(releases, (version, preferred?.ProjectFolder));
        }
        versionIndex = Mathf.Clamp(versionIndex, 0, Math.Max(0, releases.Length - 1));
        selectedRelease = releases.ElementAtOrDefault(versionIndex);
        var release = GetDownload(listing);
        var current = copies.FirstOrDefault(copy =>
            (copy.Version, copy.ProjectFolder) == selectedRelease
        );
        var included =
            listing == null && copies.Length == 0
                ? ContentEditorModCatalog.SelectPackRelease(
                    packs,
                    selection,
                    selectedRelease.Version
                )
                : null;
        if (listing == null && current == null && included != null)
        {
            bool isDefault = included.ID == activePack && included.Version == activeVersion;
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
                releases.Select(choice => choice.Version).ToList(),
                versionIndex,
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
        if (recovery.Requirement != null)
            text +=
                "\n\nRequired game pack: "
                + recovery.Requirement.ID
                + " "
                + recovery.Requirement.Version
                + ". The downloaded content must match before it can be installed.";
        if (recovery.PackageRequirement != null)
            text +=
                "\n\nRequired package: "
                + recovery.PackageRequirement
                + ". Select that exact release to continue.";
        List<string> metadata = new();
        Exception error = current == null ? null : compatibilityIssues[current];
        string issue = error?.Message ?? string.Empty;
        int projectCount = copies.Count(copy => copy.IsDevelopment);
        bool hasProject = projectCount > 0;
        var installedVersions = copies
            .Where(copy => !copy.IsDevelopment)
            .Select(copy => copy.Version)
            .ToHashSet(StringComparer.Ordinal);
        if (installedVersions.Count > 1)
        {
            var ordered = releases
                .Where(choice => choice.ProjectFolder == null)
                .Select(choice => choice.Version)
                .Where(installedVersions.Contains);
            metadata.Add("Installed releases: " + string.Join(", ", ordered));
        }
        if (current != null)
        {
            metadata.Add(
                (current.IsDevelopment ? "Project version: " : "Installed release: ")
                    + current.Version
            );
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
        bool pack = current?.Content.Any(content => content.IsPack) == true;
        if (current != null)
        {
            metadata.Insert(0, pack ? "Game pack" : ContentEditorPackDialogView.ModProjectLabel);
            foreach (
                string scope in current
                    .Content.Where(item => !item.IsPack)
                    .Select(item =>
                        item.SupportsAllPacks
                            ? "All game packs"
                            : (
                                packs
                                    .FirstOrDefault(pack => pack.ID == item.BasePackID)
                                    ?.DisplayName
                                ?? item.BasePackID
                            )
                                + " "
                                + item.BasePackVersion
                    )
                    .Distinct()
            )
                metadata.Add("Compatible with: " + scope);
        }
        bool enabled = AreAddOnsEnabled(current, preferences);
        bool selected =
            pack
            && current.Content.Any(content =>
                content.IsPack && content.ID == activePack && content.Version == activeVersion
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
                : hasProject
                    ? "Use this version"
                    : "Enable add-on";
        bool inUse = current?.Content.Any(content => protectedIDs().Contains(content.ID)) == true;
        if (current?.IsDevelopment == true)
            text =
                $"Uses the files in Projects/{current.ProjectFolder}. Changes to this folder also affect games saved with this copy.";
        else if (inUse)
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
            listing == null && current == null
                ? null
                : new ContentEditorModEntry(listing, current, displayRelease: release),
            stateText,
            issue,
            text,
            string.Join(" · ", metadata),
            releases
                .Select(choice =>
                    choice.ProjectFolder != null
                        ? choice.Version
                            + (
                                projectCount > 1
                                    ? $" (Development · {choice.ProjectFolder})"
                                    : " (Development)"
                            )
                    : hasProject && installedVersions.Contains(choice.Version)
                        ? choice.Version + " (Installed)"
                    : choice.Version
                )
                .ToList(),
            versionIndex,
            recovery.HasRequirement ? "Install and continue"
                : current != null && !string.IsNullOrEmpty(issue) ? "Repair"
                : current == null ? "Install"
                : current.Version == release?.version_number ? "Reinstall"
                : "Install version " + release?.version_number,
            release != null && !inUse || error is ContentPackNotFoundException,
            activateLabel,
            current != null && string.IsNullOrEmpty(issue) && !selected,
            current?.IsDevelopment == false && !inUse,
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
        var (package, version) = ContentEditorModCatalog.FindPackageRelease(catalog, reference);
        if (package == null)
            return reference + " · Checking availability during installation";
        return package.DisplayName
            + " "
            + version.version_number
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
        var original = SelectedInstalled;
        if (
            !recovery.HasRequirement
            && original != null
            && compatibilityIssues[original] is ContentPackNotFoundException missing
        )
        {
            RecoverMissingPack(
                missing,
                () =>
                {
                    var current = FindCopy(original);
                    if (current == null)
                        return;
                    selection = current.LibraryID;
                    selectedRelease = (current.Version, current.ProjectFolder);
                    RenderRows();
                    RenderDetails();
                    if (SelectedInstalled == current && compatibilityIssues[current] != null)
                        Install();
                }
            );
            return;
        }
        ThunderstorePackage listing = SelectedListing;
        var version = GetDownload(listing);
        if (listing == null || version == null)
            return;
        InstallRelease(
            listing,
            version,
            recovery.Requirement,
            recovery.Continuation,
            recovery.PackageRequirement
        );
    }

    /// <summary>
    /// Identifies recorded releases before the review suggests any catalog matches.
    /// </summary>
    /// <param name="missing">Exact missing parent releases.</param>
    /// <param name="continued">The original operation to resume once all gaps are filled.</param>
    private void ReviewPacks(IReadOnlyList<ContentPackDependency> missing, Action continued)
    {
        // Use the inventory and catalog that were just rendered together by RefreshLibrary.
        var recorded = ContentEditorModCatalog.IndexPackSources(
            packages
                .Where(package => !package.Local)
                .OrderByDescending(
                    package => package.Version,
                    ContentPackageManifest.VersionComparer
                )
        );
        var byName = catalog.ToDictionary(item => item.full_name, StringComparer.Ordinal);
        var sources = missing
            .Select(pack =>
            {
                var receipt = recorded[(pack.ID, pack.Version)].FirstOrDefault();
                var listing = receipt == null ? null : byName.GetValueOrDefault(receipt.PackageID);
                return new ContentEditorPackRecoveryView.Source
                {
                    Required = pack,
                    Package = listing,
                    Release = listing?.versions.FirstOrDefault(item =>
                        item.version_number == receipt.Version
                    ),
                };
            })
            .ToArray();
        ReviewSources(sources, continued);
    }

    /// <summary>
    /// Reviews missing distribution references together, preserving their exact release identities.
    /// </summary>
    /// <param name="references">Missing package releases across all dependency branches.</param>
    /// <param name="continued">The operation to resume after repair.</param>
    private void ReviewPackages(IReadOnlyList<string> references, Action continued)
    {
        ReviewSources(
            references
                .Select(reference => new ContentEditorPackRecoveryView.Source
                {
                    PackageReference = reference,
                })
                .ToArray(),
            continued
        );
    }

    /// <summary>
    /// Keeps unresolved sources in the same review until the original request can resume.
    /// </summary>
    /// <param name="sources">The author’s pending source choices.</param>
    /// <param name="continued">The operation awaiting the completed repair.</param>
    private void ReviewSources(ContentEditorPackRecoveryView.Source[] sources, Action continued)
    {
        if (disposed)
            return;
        bool allowAdultListings = view.Filters.Read().ShowNsfw;
        var options = catalog
            .Where(listing =>
                !listing.has_nsfw_content
                || allowAdultListings
                || sources.Any(source => source.Package?.full_name == listing.full_name)
            )
            .ToArray();
        view.PackRecovery.Show(
            sources,
            options,
            selectArchive,
            selected => InstallPacks(sources, selected, continued)
        );
    }

    /// <summary>
    /// Installs the approved sources together and checks for packs supplied transitively.
    /// </summary>
    /// <param name="sources">All outstanding requirements.</param>
    /// <param name="selected">The approved community releases and local files.</param>
    /// <param name="continued">The original request to repeat after verification.</param>
    private void InstallPacks(
        ContentEditorPackRecoveryView.Source[] sources,
        ContentEditorPackRecoveryView.Source[] selected,
        Action continued
    )
    {
        if (disposed || IsBusy)
            return;
        recovery.Clear();
        var requests = selected
            .Select(s =>
                s.Archive != null
                    ? new ModPackageStore.ReleaseRequest(s.Archive, s.Required, s.PackageReference)
                    : new ModPackageStore.ReleaseRequest(s.Package, s.Release, s.Required)
            )
            .ToArray();
        recovery.Run(
            async token =>
            {
                try
                {
                    await InstallWithCatalogRefreshAsync(
                        next =>
                            store.InstallReleasesAsync(
                                requests,
                                catalog,
                                protectedIDs(),
                                Progress,
                                next
                            ),
                        token
                    );
                }
                catch (ModPackageStore.RejectedSources rejection)
                {
                    foreach (var rejected in rejection.Requests)
                        selected[Array.IndexOf(requests, rejected)].Reject();
                    throw;
                }
            },
            succeeded: () =>
            {
                ContentEditorPackRecoveryView.Source[] remaining;
                if (sources[0].PackageReference != null)
                {
                    var available = packages
                        .Select(p => p.ReleaseID)
                        .ToHashSet(StringComparer.Ordinal);
                    remaining = sources
                        .Where(s => !available.Contains(s.PackageReference))
                        .ToArray();
                }
                else
                {
                    var installed = ContentPackLoader
                        .DiscoverPackReleases(contentRoot, sources.Select(s => s.Required))
                        .ToLookup(pack => pack.ID, pack => pack.Version, StringComparer.Ordinal);
                    remaining = sources
                        .Where(s => !installed[s.Required.ID].Any(s.Required.MatchesVersion))
                        .ToArray();
                }
                if (remaining.Length > 0)
                    ReviewSources(remaining, continued);
                else
                    continued?.Invoke();
            },
            retry: () => ReviewSources(sources, continued),
            refreshAfterSuccess: () => RefreshAfterInstallation("Selected dependencies installed.")
        );
    }

    /// <summary>
    /// Installs an immutable release selection so retries cannot act on a newly selected package.
    /// </summary>
    /// <param name="listing">The selected community package.</param>
    /// <param name="version">The exact distribution release.</param>
    /// <param name="required">The optional native pack required by recovery.</param>
    /// <param name="continued">The original action to resume after installation.</param>
    /// <param name="packageReference">The exact distribution requirement, when repairing a dependency.</param>
    private void InstallRelease(
        ThunderstorePackage listing,
        ThunderstorePackageVersion version,
        ContentPackDependency required,
        Action continued,
        string packageReference
    )
    {
        if (IsBusy || disposed)
            return;
        recovery.Begin(required, continued, listing.full_name, packageReference);
        if (!recovery.VerifyPackage(listing.full_name, version.version_number))
            return;
        recovery.Run(
            async token =>
            {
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
            },
            succeeded: () =>
                CompleteInstallation(
                    listing.full_name,
                    version.version_number,
                    required,
                    continued,
                    packageReference
                ),
            retry: () => InstallRelease(listing, version, required, continued, packageReference),
            refreshAfterSuccess: () =>
                RefreshAfterInstallation(
                    listing.DisplayName + " " + version.version_number + " installed."
                )
        );
    }

    /// <summary>
    /// Checks native inheritance as well as distribution dependencies before declaring an installed release ready.
    /// </summary>
    /// <param name="id">The installed distribution identity.</param>
    /// <param name="version">The installed distribution version.</param>
    /// <param name="required">The optional recovery requirement owned by this install.</param>
    /// <param name="continued">The user action to resume once all native parents are available.</param>
    /// <param name="packageReference">The exact distribution requirement, when repairing a dependency.</param>
    private void CompleteInstallation(
        string id,
        string version,
        ContentPackDependency required,
        Action continued,
        string packageReference
    )
    {
        if (required != null && recovery.Requirement != required)
            return;
        if (packageReference != recovery.PackageRequirement || !recovery.VerifyPackage(id, version))
            return;
        if (required != null || packageReference != null)
            recovery.Clear();
        InstalledModPackage current = packages.Single(package =>
            package.PackageID == id && package.Version == version
        );
        Exception error = compatibilityIssues[current];
        if (error is ContentPackNotFoundException missing)
        {
            RecoverMissingPack(
                missing,
                () => CompleteInstallation(id, version, null, continued, null),
                automatic: true
            );
            return;
        }
        if (error is ModPackageStore.DependencyUnavailable unavailable)
        {
            recovery.RecoverMissingPackage(
                unavailable,
                () => CompleteInstallation(id, version, null, continued, null)
            );
            return;
        }
        if (error != null)
        {
            recovery.ShowError(
                error,
                "View package",
                () => ShowPackage(current),
                "Your current game-pack selection was kept."
            );
            return;
        }
        selection = id;
        selectedRelease = (version, null);
        RenderRows();
        RenderDetails();
        view.SetStatus(current.Name + " " + current.Version + " is ready.");
        continued?.Invoke();
    }

    /// <summary>
    /// Preserves selections before installation and refreshes missing distribution references once.
    /// </summary>
    /// <param name="install">The transactional install or import to attempt.</param>
    /// <param name="token">The operation's cancellation lifetime.</param>
    /// <returns>The completion of installation and any necessary catalog refresh.</returns>
    private async Task InstallWithCatalogRefreshAsync(
        Func<CancellationToken, Task> install,
        CancellationToken token
    )
    {
        UserSettingsManager.PreserveContentSelection(contentRoot);
        try
        {
            await install(token);
        }
        catch (ModPackageStore.DependencyUnavailable missing)
        {
            Progress("Checking dependency downloads", 0);
            try
            {
                await store.Catalog.RefreshAsync(token);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Rebellion.Util.Logging.GameLogger.Warning(error.Message);
                throw missing;
            }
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
        if (recovery.HasRequirement)
        {
            view.SelectPackage(id);
            return;
        }
        selection = id;
        selectedRelease = (SelectedListing?.Latest?.version_number, null);
        Install();
    }

    /// <summary>
    /// Imports a ZIP selected through the toolkit's existing native dialog.
    /// </summary>
    private void Import() =>
        ChooseArchive(recovery.Requirement, recovery.Continuation, recovery.PackageRequirement);

    /// <summary>
    /// Retains the requested dependency when the native picker must be retried.
    /// </summary>
    /// <param name="required">The native content being repaired, when applicable.</param>
    /// <param name="continued">The action to resume after the required content is installed.</param>
    /// <param name="packageReference">The exact distribution requirement, when repairing a dependency.</param>
    private async void ChooseArchive(
        ContentPackDependency required,
        Action continued,
        string packageReference
    )
    {
        if (IsBusy || disposed)
            return;
        int generation = recovery.Generation;
        string path;
        try
        {
            choosingArchive = true;
            path = await selectArchive();
        }
        catch (Exception exception)
        {
            if (generation != recovery.Generation)
                return;
            recovery.Clear();
            recovery.ShowError(
                exception,
                "Import from file",
                () => ChooseArchive(required, continued, packageReference)
            );
            return;
        }
        finally
        {
            choosingArchive = false;
        }
        if (generation != recovery.Generation)
            return;
        if (string.IsNullOrEmpty(path))
        {
            recovery.Clear();
            return;
        }
        InstallArchive(path, required, continued, packageReference);
    }

    /// <summary>
    /// Retries one chosen archive without depending on a later browser selection.
    /// </summary>
    /// <param name="path">The archive originally selected by the user.</param>
    /// <param name="required">The native content being repaired, when applicable.</param>
    /// <param name="continued">The action to resume after successful installation.</param>
    /// <param name="packageReference">The exact distribution requirement, when repairing a dependency.</param>
    private void InstallArchive(
        string path,
        ContentPackDependency required,
        Action continued,
        string packageReference
    )
    {
        if (IsBusy || disposed)
            return;
        recovery.Begin(required, continued, packageReference: packageReference);
        InstalledModPackage imported = null;
        recovery.Run(
            async token =>
            {
                await InstallWithCatalogRefreshAsync(
                    async next =>
                    {
                        imported = await store.InstallLocalAsync(
                            path,
                            protectedIDs(),
                            Progress,
                            next,
                            required,
                            packageReference
                        );
                    },
                    token
                );
            },
            succeeded: () =>
                CompleteInstallation(
                    imported.PackageID,
                    imported.Version,
                    required,
                    continued,
                    packageReference
                ),
            retry: () => InstallArchive(path, required, continued, packageReference),
            refreshAfterSuccess: () =>
            {
                installedTab = true;
                RefreshAfterInstallation("Mod installed from file.");
            }
        );
    }

    /// <summary>
    /// Publishes selection updates and refreshes the library after installation, without repeating file changes on retry.
    /// </summary>
    /// <param name="message">The completed installation status.</param>
    private void RefreshAfterInstallation(string message)
    {
        UserSettingsManager.PreserveContentSelection(contentRoot);
        contentChanged();
        RefreshLibrary();
        view.SetStatus(message);
    }

    /// <summary>
    /// Updates the shared operation presentation.
    /// </summary>
    /// <param name="message">The current installation step.</param>
    /// <param name="value">The completed fraction.</param>
    private void Progress(string message, float value) => recovery.ReportProgress(message, value);

    /// <summary>
    /// Selects an exact installed release so its disable, update, and removal controls are available.
    /// </summary>
    /// <param name="package">The installed release that needs attention.</param>
    /// <returns>The requested copy if it is still available after navigation.</returns>
    private InstalledModPackage ShowPackage(InstalledModPackage package)
    {
        navigate(ContentEditorPage.Library);
        var current = FindCopy(package);
        if (current == null)
        {
            view.SetStatus("The selected copy is no longer in the library.");
            return null;
        }
        view.SelectPackage(current.LibraryID);
        selectedRelease = (current.Version, current.ProjectFolder);
        RenderDetails();
        return current;
    }

    /// <summary>
    /// Updates the existing game content-selection settings without opening a game runtime.
    /// </summary>
    private void Activate()
    {
        InstalledModPackage current = SelectedInstalled;
        ContentPackDefinition included = SelectedIncludedPack;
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
        SetModEnabled(current);
    }

    /// <summary>
    /// Changes the installed mod shown on the Library card without opening its details.
    /// </summary>
    /// <param name="entry">The visible card and the exact release it represents.</param>
    private void ActivateLibraryCard(ContentEditorModEntry entry)
    {
        if (
            !installedTab
            || IsBusy
            || entry.IsModEnabled is not bool enabled
            || !installed.Contains(entry.Installation)
            || !string.IsNullOrEmpty(entry.CompatibilityIssue)
        )
            return;
        SetModEnabled(entry.Installation, !enabled);
    }

    /// <summary>
    /// Applies saved mod enablement and enforces the same dependency rules from both entry points.
    /// </summary>
    /// <param name="current">The exact installed mod release.</param>
    /// <param name="enabled">The requested state, or null to toggle the managed release.</param>
    private void SetModEnabled(InstalledModPackage current, bool? enabled = null)
    {
        if (IsBusy || disposed)
            return;
        Action retry = null;
        try
        {
            UserContentSettings preferences = UserSettingsManager.ReadContentSelection();
            bool currentlyEnabled = AreAddOnsEnabled(current, preferences);
            if (enabled == currentlyEnabled)
            {
                RenderRows();
                RenderDetails();
                return;
            }
            bool shouldEnable = enabled ?? !currentlyEnabled;
            retry = () =>
            {
                var copy = enabled.HasValue ? FindCopy(current) : ShowPackage(current);
                if (copy != null)
                    SetModEnabled(copy, shouldEnable);
            };
            InstalledModContent[] mods = current.Content;
            if (shouldEnable)
                mods = GetSelectionAddOns(current, preferences).ToArray();
            else
            {
                string activePack = GetActivePack(preferences);
                InstalledModPackage dependent = installed.FirstOrDefault(candidate =>
                    candidate.ReleaseID != current.ReleaseID
                    && (
                        IsPackageEnabled(candidate, activePack, preferences)
                        || candidate.Content.Any(content =>
                            !content.IsPack
                            && mods.Any(mod =>
                                mod.BasePackID == content.BasePackID
                                && mod.BasePackVersion == content.BasePackVersion
                            )
                            && IsAddOnEnabled(content, preferences)
                        )
                    )
                    && GetSelectionAddOns(candidate, preferences).Any(mods.Contains)
                );
                if (dependent != null)
                {
                    recovery.ShowError(
                        new InvalidOperationException(
                            dependent.Name
                                + " requires this add-on. Disable the dependent add-on first. If it is the default game pack, choose another pack."
                        ),
                        "View " + dependent.Name,
                        () => ShowPackage(dependent)
                    );
                    return;
                }
            }
            view.SetStatus("Validating mod selection…");
            recovery.SaveSelection(
                token =>
                    UserSettingsManager.UpdateModSelectionAsync(
                        contentRoot,
                        current.Content,
                        mods,
                        shouldEnable,
                        token
                    ),
                () =>
                {
                    RenderRows();
                    RenderDetails();
                    view.SetStatus(
                        "Add-on selection saved. The game will use it when content next loads."
                    );
                },
                retry,
                RequestCodeApproval
            );
        }
        catch (Exception exception)
        {
            recovery.ShowSelectionError(exception, retry);
        }
    }

    /// <summary>
    /// Resolves package dependencies against installed receipts, then uses the enabled working
    /// copy of each required add-on for the game selection. The directly chosen copy stays exact.
    /// </summary>
    /// <param name="package">The package being selected or checked for dependencies.</param>
    /// <param name="preferences">The current folder choices by pack release.</param>
    /// <param name="packID">The target pack when changing the default.</param>
    /// <param name="packVersion">The target pack release when changing the default.</param>
    /// <returns>The add-ons supplied by the package and its dependency chain.</returns>
    private IEnumerable<InstalledModContent> GetSelectionAddOns(
        InstalledModPackage package,
        UserContentSettings preferences,
        string packID = null,
        string packVersion = null
    )
    {
        foreach (var required in store.GetRequiredPackages(package, installed))
        foreach (var content in required.Content)
        {
            if (content.IsPack)
                continue;
            if (required == package)
            {
                yield return content;
                continue;
            }
            var scope =
                content.SupportsAllPacks && package.Content.Length == 1
                    ? package.Content[0]
                    : content;
            string id = packID ?? (scope.IsPack ? scope.ID : scope.BasePackID);
            string version = packVersion ?? (scope.IsPack ? scope.Version : scope.BasePackVersion);
            if (string.IsNullOrEmpty(id))
            {
                id = GetActivePack(preferences);
                version = GetActivePackVersion(id, preferences);
            }
            var project = library
                .Where(item => item.IsDevelopment)
                .Select(item => item.Content[0])
                .FirstOrDefault(item =>
                    item.ID == content.ID
                    && content.SupportsPack(id, version)
                    && item.SupportsPack(id, version)
                    && IsAddOnEnabled(item, preferences, id, version)
                );
            yield return project ?? content;
        }
    }

    /// <summary>
    /// Requests approval without committing the selection. Acceptance revalidates all releases.
    /// </summary>
    /// <param name="approval">The release that still needs permission.</param>
    /// <param name="retry">Rebuilds the selection against current files.</param>
    private void RequestCodeApproval(CodeModApproval approval, Action retry)
    {
        confirm(
            CodeModApprovalPrompt.Format(approval, showChoices: false),
            "Enable",
            () =>
            {
                if (disposed)
                    return;
                try
                {
                    approval.Approve();
                    retry();
                }
                catch (Exception exception)
                {
                    recovery.ShowError(exception);
                }
            },
            CodeModApprovalPrompt.Reminder
        );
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
                .Where(item => IsPackageEnabled(item, id, preferences, version))
                .SelectMany(package => GetSelectionAddOns(package, preferences, id, version))
                .Where(content => content.SupportsPack(id, version))
                .ToArray();
            CodeModApproval pending = UserSettingsManager.UpdateContentSelection(
                contentRoot,
                id,
                null,
                mods,
                true,
                version
            );
            if (pending != null)
            {
                RequestCodeApproval(pending, () => SetActivePack(id, version));
                return;
            }
            RenderRows();
            RenderDetails();
            view.SetStatus("Default game pack set to " + pack.DisplayName + ".");
        }
        catch (Exception exception)
        {
            recovery.ShowSelectionError(exception, () => SetActivePack(id, version));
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
                pack.ID,
                pack.Version
            );
            view.ShowLoadOrder(
                pack.DisplayName,
                mods,
                order =>
                {
                    UserSettingsManager.UpdateModLoadOrder(
                        contentRoot,
                        pack.ID,
                        pack.Version,
                        mods,
                        order
                    );
                    view.SetStatus("Load order saved.");
                },
                exception =>
                    recovery.ShowError(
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
            recovery.ShowSelectionError(exception, ShowLoadOrder);
        }
    }

    /// <summary>
    /// Checks whether a package supplies the selected pack or any enabled compatible add-on.
    /// </summary>
    /// <param name="package">The installed package to inspect.</param>
    /// <param name="activePack">The selected pack identity.</param>
    /// <param name="preferences">The recorded enabled state for each game pack.</param>
    /// <param name="selectedVersion">The pack release being activated, if different from the saved choice.</param>
    /// <returns>Whether this package participates in the selected content.</returns>
    private bool IsPackageEnabled(
        InstalledModPackage package,
        string activePack,
        UserContentSettings preferences,
        string selectedVersion = null
    )
    {
        string activeVersion = GetActivePackVersion(activePack, preferences, selectedVersion);
        return package.Content.Any(content =>
            content.IsPack
                ? content.ID == activePack && content.Version == activeVersion
                : content.SupportsPack(activePack, activeVersion)
                    && IsAddOnEnabled(content, preferences, activePack, activeVersion)
        );
    }

    /// <summary>
    /// Checks whether all add-ons in a release are enabled for their game pack.
    /// </summary>
    /// <param name="package">The installed release, if any.</param>
    /// <param name="preferences">The saved content selection.</param>
    /// <returns>Whether the release contains only enabled add-ons.</returns>
    private bool AreAddOnsEnabled(InstalledModPackage package, UserContentSettings preferences) =>
        package is { Content.Length: > 0 }
        && package.Content.All(content => !content.IsPack && IsAddOnEnabled(content, preferences));

    /// <summary>
    /// Checks both the disabled list and the last applied membership of an add-on.
    /// </summary>
    /// <param name="content">The installed add-on to check.</param>
    /// <param name="preferences">The saved content selection.</param>
    /// <param name="activePack">The game pack to check for an all-packs add-on.</param>
    /// <param name="activeVersion">The release of the active game pack.</param>
    /// <returns>Whether the add-on is enabled for its game pack.</returns>
    private bool IsAddOnEnabled(
        InstalledModContent content,
        UserContentSettings preferences,
        string activePack = null,
        string activeVersion = null
    )
    {
        string id = content.BasePackID;
        string release = content.BasePackVersion;
        if (content.SupportsAllPacks)
        {
            id = activePack ?? GetActivePack(preferences);
            release = activeVersion ?? GetActivePackVersion(id, preferences);
        }
        IReadOnlyList<string> order = preferences.GetModLoadOrder(id, release);
        if (order == null)
            return content.ProjectRoot == null && !preferences.DisabledModIDs.Contains(content.ID);
        int index = order.ToList().IndexOf(content.ID);
        IReadOnlyList<string> versions = preferences.GetModVersions(id, release);
        string version = versions?.ElementAtOrDefault(index);
        return index >= 0
            && content.MatchesSelection(
                version,
                preferences.GetModProjectFolders(id, release).ElementAtOrDefault(index)
            );
    }

    /// <summary>
    /// Resolves the default pack release consistently for Library cards, details and activation.
    /// </summary>
    /// <param name="id">The default or newly selected game pack.</param>
    /// <param name="preferences">The remembered releases.</param>
    /// <param name="selectedVersion">An explicit release being activated, if any.</param>
    /// <returns>The selected release, the newest when unpinned, or null if unavailable.</returns>
    private string GetActivePackVersion(
        string id,
        UserContentSettings preferences,
        string selectedVersion = null
    ) =>
        ContentEditorModCatalog
            .SelectPackRelease(packs, id, selectedVersion ?? preferences.GetPackVersion(id))
            ?.Version;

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
    /// Scans the installation away from the UI thread before offering cleanup.
    /// </summary>
    private void ReviewStorage()
    {
        if (disposed || IsBusy || !installedTab)
            return;

        ModPackageStore.StorageCleanup preview = null;
        recovery.Run(
            async token =>
            {
                view.SetStatus("Checking mod storage…");
                preview = await Task.Run(() => store.PreviewStorageCleanup(token), token);
                token.ThrowIfCancellationRequested();
            },
            succeeded: () => ConfirmCleanup(preview),
            retry: ReviewStorage
        );
    }

    /// <summary>
    /// Confirms the exact cleanup selection and reports the space actually reclaimed.
    /// </summary>
    /// <param name="preview">Cached archives and matching backups found during the scan.</param>
    private void ConfirmCleanup(ModPackageStore.StorageCleanup preview)
    {
        if (preview.ArchiveCount + preview.BackupCount == 0)
        {
            view.SetStatus("No cached ZIPs or duplicate backups to clean up.");
            return;
        }

        string archives =
            preview.ArchiveCount == 1 ? "1 cached ZIP" : $"{preview.ArchiveCount} cached ZIPs";
        string backups =
            preview.BackupCount == 1
                ? "1 duplicate backup"
                : $"{preview.BackupCount} duplicate backups";
        string selection =
            preview.ArchiveCount == 0 ? backups
            : preview.BackupCount == 0 ? archives
            : $"{archives} and {backups}";
        view.SetStatus(string.Empty);
        confirm(
            $"Free up {FormatSize(preview.Bytes)}?\n\nDelete {selection}. "
                + "Installed mods, saves and unique recovery copies will stay in place.",
            "Clean up",
            () =>
            {
                recovery.Run(
                    async token =>
                    {
                        view.SetStatus("Cleaning up mod storage…");
                        ModPackageStore.StorageCleanup cleaned = await Task.Run(
                            () => store.CleanStorage(preview, token),
                            token
                        );
                        if (disposed)
                            return;
                        string status = $"Freed {FormatSize(cleaned.Bytes)} of mod storage.";
                        if (
                            cleaned.ArchiveCount < preview.ArchiveCount
                            || cleaned.BackupCount < preview.BackupCount
                        )
                            status += token.IsCancellationRequested
                                ? " Cleanup stopped before finishing."
                                : " Some files changed or could not be removed.";
                        view.SetStatus(status);
                    },
                    retry: ReviewStorage
                );
            },
            preview.ArchiveCount > 0
                ? "You may need to download or import a ZIP again to reinstall a mod."
                : string.Empty
        );
    }

    /// <summary>
    /// Formats storage totals in binary units for the confirmation and completion message.
    /// </summary>
    /// <param name="bytes">Combined file size.</param>
    /// <returns>The size with its unit.</returns>
    private static string FormatSize(long bytes) =>
        bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => $"{bytes / 1024d:0.#} KiB",
            < 1024 * 1024 * 1024 => $"{bytes / 1048576d:0.#} MiB",
            _ => $"{bytes / 1073741824d:0.##} GiB",
        };

    /// <summary>
    /// Confirms removal while keeping the exact selected package stable across the prompt.
    /// </summary>
    private void Uninstall()
    {
        InstalledModPackage current = SelectedInstalled;
        if (current?.IsDevelopment != false)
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
                recovery.Run(
                    async token =>
                    {
                        string[] inUse = protectedIDs();
                        var validateSelection = UserSettingsManager.CreateModRemovalCheck(
                            contentRoot
                        );
                        await Task.Run(
                            () => store.Uninstall(current, inUse, token, validateSelection),
                            token
                        );
                        if (disposed)
                            return;
                        RefreshAfterRemoval(current.Content);
                        view.SetStatus(current.Name + " uninstalled.");
                    },
                    retry: () => ConfirmUninstall(current)
                ),
            "Saves will not be deleted."
        );
    }

    /// <summary>
    /// Opens the exact installed package that blocks the requested operation.
    /// </summary>
    /// <param name="dependencyConflict">The release whose requirement prevented the change.</param>
    private void ShowDependencyConflict(ModPackageStore.DependencyConflict dependencyConflict)
    {
        InstalledModPackage dependent = installed.FirstOrDefault(package =>
            package.PackageID == dependencyConflict.DependentID
                && package.Version == dependencyConflict.DependentVersion
            || package.Content.Any(content =>
                content.ID == dependencyConflict.DependentID
                && content.Version == dependencyConflict.DependentVersion
            )
        );
        string dependentID = dependent?.PackageID ?? dependencyConflict.DependentID;
        recovery.ShowError(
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
        bool move = conflict.CanMoveToProjects;
        confirm(
            conflict.Message
                + (
                    move
                        ? "\n\nMove the local folder to Projects and continue installing? You can keep editing the local copy there."
                        : "\n\nDelete "
                            + (hasVersion ? "version " + conflict.Version : "this copy")
                            + "? Its files will be moved to recovery."
                ),
            move ? "Move to Projects" : "Delete existing copy",
            () =>
                recovery.Run(
                    async token =>
                    {
                        string[] inUse = protectedIDs();
                        var validateSelection = UserSettingsManager.CreateModRemovalCheck(
                            contentRoot
                        );
                        if (move)
                        {
                            var moved = await Task.Run(
                                () =>
                                    store.MoveConflictingProject(
                                        conflict,
                                        inUse,
                                        token,
                                        validateSelection
                                    ),
                                token
                            );
                            if (disposed)
                                return;
                            relocateProject?.Invoke(moved.Source, moved.Destination);
                            RefreshAfterRemoval(new[] { moved.Content });
                            view.SetStatus(
                                $"{copy} moved to Projects/{Path.GetFileName(moved.Destination)}."
                            );
                            return;
                        }
                        var removed = await Task.Run(
                            () =>
                                store.RemoveConflictingInstallation(
                                    conflict,
                                    inUse,
                                    token,
                                    validateSelection
                                ),
                            token
                        );
                        if (disposed)
                            return;
                        RefreshAfterRemoval(removed);
                        view.SetStatus(copy + " moved to recovery.");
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
    internal void RefreshAfterRemoval(InstalledModContent[] removed)
    {
        // Game packs can live directly in Content/Packs, outside the package library.
        var remainingPacks = removed.Any(item => item.IsPack)
            ? ContentPackLoader.DiscoverPackReleases(contentRoot, includeInstalledReleases: true)
            : Array.Empty<ContentPackDefinition>();
        var remainingMods = removed.Any(item => !item.IsPack)
            ? store
                .GetLibrary()
                .SelectMany(package => package.Content)
                .Where(item => !item.IsPack)
                .ToArray()
            : Array.Empty<InstalledModContent>();
        removed = removed
            .Where(content =>
                content.IsPack
                    ? !remainingPacks.Any(pack =>
                        pack.ID == content.ID && pack.Version == content.Version
                    )
                    : !remainingMods.Any(owned =>
                        owned.ID == content.ID
                        && owned.ProjectFolder == content.ProjectFolder
                        && owned.Version == content.Version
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
            Array.Empty<InstalledModContent>(),
            false,
            removedPacks: removed.Where(content => content.IsPack).ToArray(),
            removedMods: removed.Where(content => !content.IsPack).ToArray()
        );
        contentChanged();
    }

    /// <summary>
    /// Opens the selected package's public listing through an HTTPS-only browser link.
    /// </summary>
    private void OpenListing() =>
        OpenWebsite(SelectedListing?.package_url ?? SelectedInstalled?.Website);

    /// <summary>
    /// Opens an HTTPS package link in the user's browser.
    /// </summary>
    /// <param name="url">The public package listing or project website.</param>
    private static void OpenWebsite(string url)
    {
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
                    content.ProjectRoot
                        ?? Path.Combine(
                            ContentFileResolver.ResolveModsRootPath(contentRoot),
                            content.Folder
                        )
                ).AbsoluteUri
            );
    }

    /// <summary>
    /// Abandons page requests while application-owned file operations finish.
    /// </summary>
    /// <param name="keepOperation">Whether an operation with global progress is still running.</param>
    private void CancelPageRequests(bool keepOperation)
    {
        if (!keepOperation)
            recovery.Clear();
        iconRequest?.Cancel();
        searchRequest?.Cancel();
    }

    /// <summary>
    /// Cancels an installation while retaining its visible progress and rollback feedback.
    /// </summary>
    internal void Cancel()
    {
        recovery.Cancel();
    }

    /// <summary>
    /// Defers quitting until a running transaction has canceled or committed.
    /// </summary>
    /// <returns>Whether the host may quit immediately.</returns>
    internal bool CanQuit() => recovery.CanQuit();

    /// <summary>
    /// Disconnects the view and cancels all work owned by this manager.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        recovery.Clear();
        recovery.InstallRequested -= InstallRelease;
        recovery.ReviewRequested -= ReviewPacks;
        recovery.PackageReviewRequested -= ReviewPackages;
        if (view && view.PackRecovery)
            view.PackRecovery.Hide();
        recovery.ImportRequested -= ChooseArchive;
        recovery.ConflictRemovalRequested -= ConfirmConflictRemoval;
        recovery.DependencyConflictRequested -= ShowDependencyConflict;
        recovery.Dispose();
        searchRequest?.Cancel();
        searchRequest?.Dispose();
        lifetime.Cancel();
        lifetime.Dispose();
        iconRequest?.Cancel();
        iconRequest?.Dispose();
        view.ActivePackRequested -= SetActivePack;
        view.LoadOrderRequested -= ShowLoadOrder;
        view.CleanupRequested -= ReviewStorage;
        view.RefreshRequested -= Refresh;
        view.ImportRequested -= Import;
        view.Hidden -= CancelPageRequests;
        view.CancelRequested -= Cancel;
        view.InstallRequested -= Install;
        view.QuickInstallRequested -= InstallLatest;
        view.ActivateRequested -= Activate;
        view.CardActivationRequested -= ActivateLibraryCard;
        view.UninstallRequested -= Uninstall;
        view.ListingRequested -= OpenListing;
        view.CardListingRequested -= OpenWebsite;
        view.FolderRequested -= OpenFolder;
        view.SearchChanged -= Search;
        view.SelectionChanged -= Select;
        view.VersionChanged -= SelectVersion;
        view.CriteriaChanged -= ChangeCriteria;
        view.IconsRequested -= LoadIcons;
    }
}
