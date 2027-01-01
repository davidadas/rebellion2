using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Modding;

/// <summary>
/// Owns preparation, commitment, and recovery for one game or content-selection load.
/// The operation survives reconstruction of the application services that consume its content.
/// </summary>
internal sealed class ContentLoadOperation
{
    private const string _codeChangedMessage =
        "The selected code changed. Review your mods and apply again.";

    private enum LoadState
    {
        Created,
        Preparing,
        Loading,
        Restoring,
        Ready,
        Restored,
        Failed,
    }

    private readonly ContentPack _previousPack;
    private readonly ContentPack _previousMenuPack;
    private readonly UserContentSettings _previousSettings;
    private readonly UserContentSettings _savedSelection;
    private readonly string[] _applicationPreloadIDs;
    private readonly object _stateLock = new object();
    private ContentPack _candidate;
    private string[] _disabledModIDs;
    private string _saveFileName;
    private GameSummary _customGameSummary;
    private bool _isContentReload;
    private bool _rememberModOrder;
    private string[] _preferredModOrder;
    private string _restartCodeIdentity;
    private (string Path, string Digest)[] _validatedModDocuments;
    private LoadState _state;

    /// <summary>
    /// Gets the content that the current loading or recovery attempt must initialize.
    /// </summary>
    internal ContentPack Pack =>
        IsRecovering ? _previousMenuPack ?? _previousPack : _candidate ?? _previousPack;

    /// <summary>
    /// Gets the menu content to keep available while a saved campaign is active.
    /// </summary>
    internal ContentPack MenuPack =>
        SaveFileName == null ? null : _previousMenuPack ?? _previousPack;

    /// <summary>
    /// Whether the selection replaces application services.
    /// </summary>
    internal bool RequiresContentRestart =>
        _candidate != null || (IsRecovering && _previousMenuPack != null);

    /// <summary>
    /// Gets whether replacement content and its preferences have already committed successfully.
    /// </summary>
    internal bool HasCommittedContent => _state == LoadState.Ready && _candidate != null;

    /// <summary>
    /// Indicates that a newer selection on disk superseded the pending edit.
    /// </summary>
    internal bool HasModConflict { get; private set; }

    /// <summary>
    /// Gets whether this operation is recovering, has recovered, or cannot recover further.
    /// </summary>
    internal bool IsRecovering =>
        _state is LoadState.Restoring or LoadState.Restored or LoadState.Failed;

    /// <summary>
    /// Gets the destination for the current attempt, including recovery navigation.
    /// </summary>
    internal string DestinationScene =>
        IsRecovering || _isContentReload ? "MainMenu" : "StrategyView";

    /// <summary>
    /// Gets the requested save, or null for a content selection or recovery to the main menu.
    /// </summary>
    internal string SaveFileName => IsRecovering ? null : _saveFileName;

    /// <summary>
    /// Gets an independent custom-game configuration, or null during other loads and recovery.
    /// </summary>
    internal GameSummary CustomGameSummary =>
        IsRecovering ? null : _customGameSummary?.CreateCopy();

    /// <summary>
    /// Captures the active content and committed preferences before any preparation starts.
    /// </summary>
    /// <param name="previousPack">The content to retain if loading fails.</param>
    /// <param name="settings">The current preferences and the last selection read from disk.</param>
    /// <param name="applicationPreloadIDs">The application manifests required by replacement content.</param>
    /// <param name="previousMenuPack">The new-game content retained while playing a saved campaign.</param>
    internal ContentLoadOperation(
        ContentPack previousPack,
        UserSettingsManager settings,
        IEnumerable<string> applicationPreloadIDs,
        ContentPack previousMenuPack = null
    )
    {
        _previousPack = previousPack ?? throw new ArgumentNullException(nameof(previousPack));
        if (settings == null)
            throw new ArgumentNullException(nameof(settings));
        _previousSettings = CopySettings(settings.Settings.Content);
        _savedSelection = settings.CaptureSavedContent();
        _previousMenuPack = previousMenuPack;
        _applicationPreloadIDs = (
            applicationPreloadIDs ?? throw new ArgumentNullException(nameof(applicationPreloadIDs))
        ).ToArray();
    }

    /// <summary>
    /// Opens and validates a requested content selection without changing the running application.
    /// </summary>
    /// <param name="packID">The installed pack to select.</param>
    /// <param name="disabledModIDs">The complete pending disabled-mod preference list.</param>
    /// <param name="preferredModOrder">The staged load order for the selected pack.</param>
    /// <param name="packVersion">The selected pack release, or null for the remembered release.</param>
    /// <param name="restartCodeIdentity">The exact code approved for the next launch, or null for a live reload.</param>
    /// <param name="reviewedMods">The enabled releases shown in Options, or null to discover a selection.</param>
    /// <param name="cancellationToken">Stops preparation when the player dismisses the check.</param>
    /// <returns>A task that completes when the selection has been validated.</returns>
    internal async Task PrepareContentReloadAsync(
        string packID,
        IEnumerable<string> disabledModIDs,
        IReadOnlyList<string> preferredModOrder = null,
        string packVersion = null,
        string restartCodeIdentity = null,
        IReadOnlyList<ContentModDefinition> reviewedMods = null,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(packID))
            throw new ArgumentException("A game pack identifier is required.", nameof(packID));

        BeginPreparation();
        _isContentReload = true;
        _rememberModOrder = true;
        packVersion ??= _previousSettings.GetPackVersion(packID);
        string[] disabled = (disabledModIDs ?? Array.Empty<string>()).ToArray();
        string[] order = (
            preferredModOrder ?? _previousSettings.GetPreferredModOrder(packID, packVersion)
        )?.ToArray();
        _preferredModOrder = order;
        ContentPack candidate = await Task.Run(
                () =>
                {
                    if (
                        string.IsNullOrEmpty(packVersion)
                        && !ContentPackLoader
                            .DiscoverPackReleases(_previousPack.ContentRootPath)
                            .Any(pack => string.Equals(pack.ID, packID, StringComparison.Ordinal))
                    )
                        throw new InvalidOperationException(
                            $"Game pack '{packID}' is not installed."
                        );

                    return OpenValidatedPack(
                        packID,
                        disabled,
                        order,
                        packVersion,
                        reviewedMods,
                        cancellationToken
                    );
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        AcceptPreparation(candidate, disabled, restartCodeIdentity);
    }

    /// <summary>
    /// Resolves the exact content required by a save while preserving new-game preferences.
    /// </summary>
    /// <param name="saves">The persistence service that owns the requested save.</param>
    /// <param name="fileName">The save identifier to load.</param>
    /// <returns>A task that completes when the save's content has been verified.</returns>
    internal async Task PrepareSavedGameAsync(SaveGameManager saves, string fileName)
    {
        if (saves == null)
            throw new ArgumentNullException(nameof(saves));
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("A save file name is required.", nameof(fileName));

        BeginPreparation();
        _saveFileName = fileName;
        SaveContentSelection selection = await Task.Run(() =>
            {
                GameMetadata metadata = saves.GetSaveMetadataForLoad(fileName);
                if (_previousPack.MatchesContentIdentity(metadata))
                    return null;

                SaveContentSelection required = SaveContentResolver.Resolve(
                    _previousPack,
                    metadata,
                    _previousSettings
                );
                ValidateApplicationPreloads(required.Pack);
                return required;
            })
            .ConfigureAwait(false);
        AcceptPreparation(selection?.Pack, null);
    }

    /// <summary>
    /// Restores the content retained from the main menu before loading a saved campaign.
    /// </summary>
    /// <param name="menuPack">The verified content from the previous main menu.</param>
    internal void PrepareMenuReturn(ContentPack menuPack)
    {
        BeginPreparation();
        _isContentReload = true;
        AcceptPreparation(menuPack, null);
    }

    /// <summary>
    /// Validates a custom-game launch and stages its content without committing preferences.
    /// </summary>
    /// <param name="contentPack">The selected content already opened by the custom-game menu.</param>
    /// <param name="summary">The complete custom-game configuration.</param>
    /// <param name="rememberModOrder">Whether the launch uses the player's new-game order.</param>
    internal void PrepareCustomGame(
        ContentPack contentPack,
        GameSummary summary,
        bool rememberModOrder = true
    )
    {
        if (contentPack == null)
            throw new ArgumentNullException(nameof(contentPack));
        if (summary == null)
            throw new ArgumentNullException(nameof(summary));
        if (!contentPack.MatchesContentIdentity(summary))
            throw new InvalidOperationException(
                "The custom-game configuration does not match its selected game pack."
            );

        BeginPreparation();
        ValidateApplicationPreloads(contentPack);
        _customGameSummary = summary.CreateCopy();
        _rememberModOrder =
            rememberModOrder
            && _previousSettings.GetModLoadOrder(contentPack.Definition.ID) == null
            && !contentPack.FileResolver.ModIssues.Any(issue => issue.BlocksSelection);
        UserContentSettings requested = CopySettings(_previousSettings);
        if (
            rememberModOrder
            && _previousSettings.GetModLoadOrder(contentPack.Definition.ID) == null
        )
            requested.SetDisabledModsForPack(
                contentPack.FileResolver.AvailableMods.Select(mod => mod.ID),
                contentPack
                    .FileResolver.AvailableMods.Select(mod => mod.ID)
                    .Except(
                        contentPack.FileResolver.Mods.Select(mod => mod.ID),
                        StringComparer.Ordinal
                    )
            );
        AcceptPreparation(contentPack, requested.DisabledModIDs);
    }

    /// <summary>
    /// Admits one recovery attempt and selects the previous content without retaining the failed launch.
    /// </summary>
    /// <returns>True when recovery may proceed; false after recovery or successful completion.</returns>
    internal bool BeginRecovery()
    {
        lock (_stateLock)
        {
            bool canRecover =
                _state is LoadState.Created or LoadState.Preparing or LoadState.Loading
                || (_state == LoadState.Ready && _candidate == null);
            if (!canRecover)
                return false;

            _state = LoadState.Restoring;
            return true;
        }
    }

    /// <summary>
    /// Verifies initialization and commits replacement preferences or finishes recovery.
    /// </summary>
    /// <param name="activePack">The exact content whose destination finished initialization.</param>
    /// <param name="settings">The preferences owned by the initialized application services.</param>
    internal void Complete(ContentPack activePack, UserSettingsManager settings)
    {
        lock (_stateLock)
        {
            if (_state is LoadState.Ready or LoadState.Restored)
                return;
            if (_state is not (LoadState.Loading or LoadState.Restoring))
                throw new InvalidOperationException("Content is not ready to finish loading.");
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));
            if (!ReferenceEquals(activePack, Pack))
                throw new InvalidOperationException(
                    "A different content selection finished loading."
                );

            if (IsRecovering)
            {
                // A failed load can rebuild the manager before we reach the save check.
                if (settings.MatchesSavedContent(_savedSelection))
                    RestoreSettings(settings.Settings.Content);
                _state = LoadState.Restored;
                return;
            }

            if (_candidate != null && _disabledModIDs != null)
            {
                if (_isContentReload)
                    VerifyReloadSelection();
                UserContentSettings content = settings.Settings.Content;
                content.SetActivePack(
                    _candidate.Definition.ID,
                    _candidate.Definition.Version,
                    _candidate.Scenario.ID
                );
                // All-pack choices belong only to the selected pack's saved load order.
                content.DisabledModIDs = _disabledModIDs
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Except(
                        _candidate
                            .FileResolver.AvailableMods.Where(mod => mod.SupportsAllPacks)
                            .Select(mod => mod.ID),
                        StringComparer.Ordinal
                    )
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToArray();
                if (_rememberModOrder)
                    content.SetModLoadOrder(
                        _candidate.Definition.ID,
                        _candidate.FileResolver.Mods.Select(mod => mod.ID),
                        _candidate.FileResolver.Mods.Select(mod => mod.Version),
                        _candidate.Definition.Version,
                        _preferredModOrder,
                        ContentModDefinition.GetProjectFolders(_candidate.FileResolver.Mods)
                    );
                try
                {
                    if (_isContentReload)
                        HasModConflict = !settings.TrySaveModSelection(
                            _savedSelection,
                            _restartCodeIdentity != null
                        );
                    else
                        settings.Save();
                }
                catch
                {
                    RestoreSettings(content);
                    throw;
                }
                if (HasModConflict)
                    throw new InvalidOperationException(
                        "Mods changed in another window. Review the list and apply again."
                    );
            }
            _state = LoadState.Ready;
        }
    }

    /// <summary>
    /// Ends recovery after an unrecoverable service or scene initialization failure.
    /// </summary>
    internal void Fail()
    {
        lock (_stateLock)
            _state = LoadState.Failed;
    }

    /// <summary>
    /// Admits preparation exactly once for this operation.
    /// </summary>
    private void BeginPreparation()
    {
        lock (_stateLock)
        {
            if (_state != LoadState.Created)
                throw new InvalidOperationException(
                    "A content load operation can only be prepared once."
                );
            _state = LoadState.Preparing;
        }
    }

    /// <summary>
    /// Publishes completed preparation unless recovery has already superseded the request.
    /// </summary>
    /// <param name="candidate">The verified replacement, or null when existing content is sufficient.</param>
    /// <param name="disabledModIDs">The complete preference selection for a replacement.</param>
    /// <param name="restartCodeIdentity">The reviewed code identity when saving for a restart.</param>
    private void AcceptPreparation(
        ContentPack candidate,
        string[] disabledModIDs,
        string restartCodeIdentity = null
    )
    {
        lock (_stateLock)
        {
            if (_state != LoadState.Preparing)
                return;
            ContentPack selected = candidate ?? _previousPack;
            if (
                CodeMod.Identity(selected.CodeMods)
                != (restartCodeIdentity ?? CodeModRuntime.Identity)
            )
                throw new InvalidOperationException(
                    _isContentReload && disabledModIDs != null
                        ? _codeChangedMessage
                        : "Select the required code mods in Options and restart before loading this campaign."
                );
            _candidate = candidate;
            _disabledModIDs = disabledModIDs;
            _restartCodeIdentity = restartCodeIdentity;
            _state = LoadState.Loading;
        }
    }

    /// <summary>
    /// Rechecks the enabled releases, dependencies, XML and code before saving a validated selection.
    /// </summary>
    private void VerifyReloadSelection()
    {
        ContentFileResolver current = ResolveReviewedMods(
            _candidate.Definition.ID,
            _candidate.Definition.Version,
            _disabledModIDs,
            _candidate.FileResolver.Mods
        );
        if (!current.ReadModDocuments().SequenceEqual(_validatedModDocuments))
            throw new InvalidOperationException(
                "Mod files changed during validation. Review the list and apply again."
            );
        if (
            CodeMod.Identity(CodeMod.Read(current))
            != (_restartCodeIdentity ?? CodeModRuntime.Identity)
        )
            throw new InvalidOperationException(_codeChangedMessage);
    }

    /// <summary>
    /// Resolves only the reviewed releases and working folders against the current installation.
    /// </summary>
    /// <param name="packID">The selected pack.</param>
    /// <param name="packVersion">The selected release.</param>
    /// <param name="disabledModIDs">The excluded mods.</param>
    /// <param name="mods">The enabled mods in reviewed order.</param>
    /// <returns>The current resolver after checking dependencies and release identities.</returns>
    private ContentFileResolver ResolveReviewedMods(
        string packID,
        string packVersion,
        string[] disabledModIDs,
        IReadOnlyList<ContentModDefinition> mods
    )
    {
        ContentFileResolver resolver = ContentPackLoader.DiscoverModResolver(
            _previousPack.ContentRootPath,
            packID,
            disabledModIDs,
            appliedModIDs: mods.Select(mod => mod.ID).ToArray(),
            appliedModVersions: mods.Select(mod => mod.Version).ToArray(),
            packVersion: packVersion,
            modProjectFolders: ContentModDefinition.GetProjectFolders(mods)
        );
        VerifyModSelection(resolver, mods);
        return resolver;
    }

    /// <summary>
    /// Rejects unresolved dependencies and changes to the releases or order reviewed by the player.
    /// </summary>
    /// <param name="current">The freshly resolved mods and any discovery errors.</param>
    /// <param name="reviewed">The expected selection, if one has already been reviewed.</param>
    private static void VerifyModSelection(
        ContentFileResolver current,
        IReadOnlyList<ContentModDefinition> reviewed
    )
    {
        ContentModIssue blocked = current.ModIssues.FirstOrDefault(issue => issue.BlocksSelection);
        if (blocked != null)
            throw new InvalidOperationException(blocked.DisplayName + ": " + blocked.Message);
        if (reviewed != null && !ContentModDefinition.SameSelection(current.Mods, reviewed))
            throw new InvalidOperationException(
                "The selected mods changed. Review the list and apply again."
            );
    }

    /// <summary>
    /// Opens one exact content selection and verifies its application preload manifests.
    /// </summary>
    /// <param name="packID">The required installed pack.</param>
    /// <param name="disabledModIDs">The mods excluded from this selection.</param>
    /// <param name="order">The requested priority of mod IDs.</param>
    /// <param name="packVersion">The exact pack release, if specified.</param>
    /// <param name="reviewedMods">The enabled releases from the menu, including a deliberately empty list.</param>
    /// <param name="cancellationToken">Stops further checks when the selection is dismissed.</param>
    /// <returns>The verified pack.</returns>
    private ContentPack OpenValidatedPack(
        string packID,
        string[] disabledModIDs,
        string[] order,
        string packVersion,
        IReadOnlyList<ContentModDefinition> reviewedMods,
        CancellationToken cancellationToken
    )
    {
        ContentFileResolver selection;
        if (reviewedMods == null)
        {
            selection = ContentPackLoader.DiscoverModResolver(
                _previousPack.ContentRootPath,
                packID,
                disabledModIDs,
                order,
                packVersion: packVersion,
                preferredModVersions: _previousSettings.GetModVersions(packID, packVersion, order),
                modProjectFolders: _previousSettings.GetModProjectFolders(
                    packID,
                    packVersion,
                    order
                )
            );
            VerifyModSelection(selection, null);
            reviewedMods = selection.Mods;
        }
        else
            selection = ResolveReviewedMods(packID, packVersion, disabledModIDs, reviewedMods);
        cancellationToken.ThrowIfCancellationRequested();
        _validatedModDocuments = selection.ReadModDocuments(cancellationToken).ToArray();
        ContentPack pack = ContentPackLoader.OpenDefaultScenario(
            _previousPack.ContentRootPath,
            packID,
            disabledModIDs,
            reviewedMods.Select(mod => mod.ID).ToArray(),
            requireValidSelection: true,
            appliedModVersions: reviewedMods.Select(mod => mod.Version).ToArray(),
            modProjectFolders: ContentModDefinition.GetProjectFolders(reviewedMods),
            packVersion: packVersion
        );
        VerifyModSelection(pack.FileResolver, reviewedMods);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateApplicationPreloads(pack);
        CampaignContentValidator.ValidateCampaigns(pack, cancellationToken);
        return pack;
    }

    /// <summary>
    /// Verifies the application manifests before the outgoing services are released.
    /// </summary>
    /// <param name="pack">The candidate content whose manifests must be valid.</param>
    private void ValidateApplicationPreloads(ContentPack pack)
    {
        foreach (string preloadID in _applicationPreloadIDs)
            ContentPackLoader.LoadApplicationPreloadManifest(pack.FileResolver, preloadID);
    }

    /// <summary>
    /// Restores content fields without changing unrelated application preferences.
    /// </summary>
    /// <param name="content">The preferences to restore.</param>
    private void RestoreSettings(UserContentSettings content)
    {
        content.ActivePackID = _previousSettings.ActivePackID;
        content.ActivePackVersion = _previousSettings.ActivePackVersion;
        content.ActiveScenarioID = _previousSettings.ActiveScenarioID;
        content.PackVersions = _previousSettings.PackVersions.ToArray();
        content.DisabledModIDs = _previousSettings.DisabledModIDs.ToArray();
        content.HasModLoadOrderPreferences = _previousSettings.HasModLoadOrderPreferences;
        content.ModLoadOrders = _previousSettings.ModLoadOrders.ToArray();
    }

    /// <summary>
    /// Copies content preferences for independent staging and recovery.
    /// </summary>
    /// <param name="settings">The preferences to copy.</param>
    /// <returns>An independent preference snapshot.</returns>
    private static UserContentSettings CopySettings(UserContentSettings settings)
    {
        if (settings == null)
            throw new ArgumentNullException(nameof(settings));
        return new UserContentSettings
        {
            ActivePackID = settings.ActivePackID,
            ActivePackVersion = settings.ActivePackVersion,
            ActiveScenarioID = settings.ActiveScenarioID,
            PackVersions = (settings.PackVersions ?? Array.Empty<ContentPackVersionPreference>())
                .Where(selection => selection != null)
                .Select(selection => new ContentPackVersionPreference
                {
                    PackID = selection.PackID,
                    PackVersion = selection.PackVersion,
                })
                .ToArray(),
            DisabledModIDs = (settings.DisabledModIDs ?? Array.Empty<string>()).ToArray(),
            HasModLoadOrderPreferences = settings.HasModLoadOrderPreferences,
            ModLoadOrders = (settings.ModLoadOrders ?? Array.Empty<ContentModOrderPreference>())
                .Where(order => order != null)
                .Select(order => new ContentModOrderPreference
                {
                    PackID = order.PackID,
                    PackVersion = order.PackVersion,
                    ModIDs = order.ModIDs?.ToArray() ?? Array.Empty<string>(),
                    ModVersions = order.ModVersions?.ToArray(),
                    ModProjectFolders = order.ModProjectFolders?.ToArray(),
                    PreferredModIDs = order.PreferredModIDs?.ToArray(),
                })
                .ToArray(),
        };
    }
}
