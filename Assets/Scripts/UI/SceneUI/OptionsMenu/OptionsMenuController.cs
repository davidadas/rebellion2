using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Modding;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Manages the Options menu.
/// </summary>
public sealed class OptionsMenuController : ICancelable, IOptionsMenuPresenter
{
    private readonly OptionsMenuView _prefab;
    private readonly Transform _windowParent;
    private readonly UIWindowManager _windowManager;
    private readonly Func<Vector2Int> _getWindowPosition;
    private readonly Action<UIWindow> _closeWindow;
    private readonly Action _markDirty;
    private readonly AppBootstrap _bootstrap;
    private readonly Func<string, string, Task<bool>> _saveGame;
    private readonly Func<string, Task<bool>> _loadSave;
    private readonly SaveGameManager _saveGameManager;
    private readonly Func<IReadOnlyList<SaveGameEntry>> _getSavedGames;
    private readonly IContentAssetSource _contentAssets;
    private readonly ContentPack _contentPack;
    private readonly bool _showModsTab;
    private readonly bool _allowSaveLoad;
    private readonly bool _inTacticalCombat;

    private readonly OptionsSettingsSession _settingsSession;
    private readonly OptionsBindingSession _bindingSession;

    private readonly List<OptionsSaveSlot> _saveSlots = new List<OptionsSaveSlot>();
    private int _selectedSlot = -1;
    private bool _saveSlotsLoaded;

    private Action _pendingConfirmAction;
    private Action _pendingDeclineAction;
    private bool _pendingConfirmKeepsVisible;
    private CancellationTokenSource _pendingRestart;
    private OptionsMenuView _view;
    private UIWindow _window;
    private OptionsMenuTab _activeTab = OptionsMenuTab.Gameplay;
    private TickSpeed _speedBeforeOptions;
    private GameRoot _pausedGame;
    private bool _disposed;
    private bool _persistencePending;
    private IReadOnlyList<InstalledContentPack> _availablePacks =
        Array.Empty<InstalledContentPack>();
    private int _selectedPackIndex = -1;
    private ContentFileResolver _selectedModResolver;
    private IReadOnlyList<ContentModDefinition> _orderedModChoices =
        Array.Empty<ContentModDefinition>();
    private string[] _pendingModOrder;
    private IReadOnlyDictionary<string, IReadOnlyList<string>> _selectedModOverrides;
    private string _selectedPackError = string.Empty;
    private string _statusMessage = string.Empty;
    private bool _statusIsError;
    private readonly HashSet<string> _selectedDisabledModIDs = new HashSet<string>(
        StringComparer.Ordinal
    );
    private readonly HashSet<string> _initialDisabledModIDs = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns whether the Options menu is open.
    /// </summary>
    public bool IsOpen => _window != null;

    /// <summary>
    /// Creates an Options menu controller.
    /// </summary>
    /// <param name="prefab">The Options menu prefab.</param>
    /// <param name="windowParent">The parent for the Options menu.</param>
    /// <param name="windowManager">The window manager.</param>
    /// <param name="getWindowPosition">Returns the Options menu position.</param>
    /// <param name="closeWindow">Closes a registered window.</param>
    /// <param name="bootstrap">The application runtime and service owner.</param>
    /// <param name="saveGame">Saves through the active game's runtime policy.</param>
    /// <param name="loadSave">Loads a save through the owning scene's hot- or cold-load flow.</param>
    /// <param name="markDirty">Marks the menu data as changed.</param>
    /// <param name="saveGameManager">The save-game persistence service.</param>
    /// <param name="showModsTab">Whether the owning scene exposes content management.</param>
    /// <param name="getSavedGames">Lists saves through the active persistence owner's role visibility policy.</param>
    /// <param name="allowSaveLoad">Whether the owning interaction permits saved-game operations.</param>
    /// <param name="inTacticalCombat">Whether this menu belongs to a space battle.</param>
    public OptionsMenuController(
        OptionsMenuView prefab,
        Transform windowParent,
        UIWindowManager windowManager,
        Func<Vector2Int> getWindowPosition,
        Action<UIWindow> closeWindow,
        AppBootstrap bootstrap,
        Func<string, string, Task<bool>> saveGame,
        Func<string, Task<bool>> loadSave,
        Action markDirty,
        SaveGameManager saveGameManager,
        bool showModsTab = true,
        Func<IReadOnlyList<SaveGameEntry>> getSavedGames = null,
        bool allowSaveLoad = true,
        bool inTacticalCombat = false
    )
    {
        _prefab = prefab;
        _windowParent = windowParent ?? throw new ArgumentNullException(nameof(windowParent));
        _windowManager = windowManager ?? throw new ArgumentNullException(nameof(windowManager));
        _getWindowPosition =
            getWindowPosition ?? throw new ArgumentNullException(nameof(getWindowPosition));
        _closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        _markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
        _bootstrap = bootstrap ?? throw new ArgumentNullException(nameof(bootstrap));
        _saveGame = saveGame ?? throw new ArgumentNullException(nameof(saveGame));
        _loadSave = loadSave ?? throw new ArgumentNullException(nameof(loadSave));
        _saveGameManager =
            saveGameManager ?? throw new ArgumentNullException(nameof(saveGameManager));
        _showModsTab = showModsTab;
        _allowSaveLoad = allowSaveLoad;
        _inTacticalCombat = inTacticalCombat;
        _getSavedGames = getSavedGames ?? (() => _saveGameManager.GetSavedGames());
        _contentAssets = _bootstrap.GetContentAssets();
        _contentPack = _bootstrap.GetContentPack();
        InputManager bindings = _bootstrap.GetInputManager();
        _settingsSession = new OptionsSettingsSession(
            _bootstrap.GetUserSettingsManager(),
            _bootstrap.GetDisplayManager(),
            _bootstrap.GetAudioManager(),
            bindings,
            _bootstrap.GetGraphicsManager()
        );
        _bindingSession = new OptionsBindingSession(bindings);
        _bindingSession.Changed += _settingsSession.MarkInputChanged;
        _bindingSession.PresentationChanged += MarkDirty;
        _bindingSession.ConflictRequested += HandleBindingConflictRequested;
        _bindingSession.Failed += HandleBindingFailed;
        _bootstrap.GetCancelStack()?.Register(this);
    }

    /// <summary>
    /// Opens or focuses the Options menu.
    /// </summary>
    /// <param name="initialTab">The initial tab.</param>
    public void Open(OptionsMenuTab initialTab = OptionsMenuTab.Gameplay)
    {
        EnsureUsable();
        if (_window != null)
        {
            _windowManager.Focus(_window);
            return;
        }

        if (_prefab == null)
        {
            GameLogger.Warning(
                "OptionsMenu prefab is not assigned; run Build Options Menu UI to generate it."
            );
            return;
        }

        _settingsSession.Begin();
        _statusMessage = string.Empty;
        _statusIsError = false;
        ResetContentSelection();
        _bindingSession.Rebuild(_settingsSession.Input);
        _activeTab = IsTabAvailable(initialTab) ? initialTab : OptionsMenuTab.Gameplay;
        _selectedSlot = -1;
        _saveSlotsLoaded = false;
        if (_activeTab == OptionsMenuTab.SaveLoad)
        {
            RefreshSaveSlots();
            _saveSlotsLoaded = true;
        }

        Vector2Int position = _getWindowPosition();
        _window = _windowManager.CreateWindow(
            _prefab,
            _windowParent,
            "OptionsMenu",
            position.x,
            position.y,
            GetPrefabSize(),
            true,
            true,
            false,
            false,
            out _view
        );
        BindView(_view);
        _windowManager.WindowClosed += HandleWindowClosed;
        _bootstrap.GetCancelStack()?.Register(this);
        PauseGame();
        _markDirty();
    }

    /// <summary>
    /// Closes the Options menu.
    /// </summary>
    public void Close()
    {
        UIWindow closing = _window;
        if (ReferenceEquals(closing, null))
            return;

        ReleaseWindow();
        if (closing != null)
            _closeWindow(closing);
        _markDirty();
    }

    /// <summary>
    /// Releases input immediately when a game replacement unregisters the window.
    /// Unity destroys the view later, after another window may have taken focus.
    /// </summary>
    /// <param name="window">The shell removed by the window manager.</param>
    private void HandleWindowClosed(UIWindow window)
    {
        if (ReferenceEquals(window, _window))
            ReleaseWindow();
    }

    /// <summary>
    /// Rolls back unfinished capture before discarding live previews and resuming the game.
    /// </summary>
    private void ReleaseWindow()
    {
        _windowManager.WindowClosed -= HandleWindowClosed;
        _window = null;
        _view = null;
        _pendingConfirmAction = null;
        _pendingDeclineAction = null;
        _pendingConfirmKeepsVisible = false;
        CancelPendingRestart();
        _bindingSession.CancelRebind();
        if (_bindingSession.HasPendingConflict)
            _bindingSession.ResolveConflict(false);
        _bindingSession.SetTextEntryActive(false);
        if (_settingsSession.IsDirty)
            _settingsSession.Revert();
        ResumeGame();
    }

    /// <summary>
    /// Closes the Options menu and restores unapplied settings.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        Close();
        _bindingSession.Changed -= _settingsSession.MarkInputChanged;
        _bindingSession.PresentationChanged -= MarkDirty;
        _bindingSession.ConflictRequested -= HandleBindingConflictRequested;
        _bindingSession.Failed -= HandleBindingFailed;
        _bindingSession.Dispose();
        _bootstrap.GetCancelStack()?.Unregister(this);
        _disposed = true;
    }

    /// <summary>
    /// Updates the open Options menu.
    /// </summary>
    public void RenderWindows()
    {
        if (_window == null || _view == null)
            return;

        string recoveryMessage =
            _activeTab == OptionsMenuTab.Mods && string.IsNullOrEmpty(_statusMessage)
                ? _bootstrap.ContentRecoveryMessage
                : null;
        string statusMessage = recoveryMessage ?? _statusMessage;
        OptionsModRow[] mods = BuildModRows().ToArray();
        if (
            _activeTab == OptionsMenuTab.Mods
            && string.IsNullOrEmpty(statusMessage)
            && (
                IsContentSelectionDirty()
                || mods.Any(mod => !mod.HasError && mod.Enabled != mod.Loaded)
                || _selectedModResolver != null
                    && (
                        !IsSelectedPackLoaded()
                        || !ContentModDefinition.SameSelection(
                            _selectedModResolver.Mods,
                            _bootstrap.GetContentPack().FileResolver.Mods
                        )
                    )
            )
        )
            statusMessage = GameText.Label("Pending Apply");
        _view.Render(
            new OptionsMenuRenderData(
                _window.X,
                _window.Y,
                _activeTab,
                _settingsSession.ResolutionLabel,
                _settingsSession.FullScreenLabel,
                _settingsSession.GetTacticalStates(),
                _settingsSession.GetVolumes(),
                _bindingSession.Rows,
                _saveSlots,
                _selectedSlot,
                HasActiveGame(),
                CanSaveGame(),
                _bindingSession.ListeningRow,
                _bindingSession.ListeningSecondary,
                _settingsSession.GetGameplayStates(),
                _settingsSession.Gameplay.AutosaveIntervalTicks,
                _settingsSession.Gameplay.AutosavesToKeep,
                _settingsSession.GetUserInterfaceStates(),
                _settingsSession.UserInterface.IdleBarLocation,
                _settingsSession.Gameplay.GameLaunchSpeed,
                mods,
                GameText.Label(GetSelectedPack()?.DisplayName)
                    ?? _bootstrap.GetContentPack().Definition.ID,
                _showModsTab,
                _settingsSession.GetGraphicsValues(),
                _settingsSession.Analytics.IsEnabled,
                statusMessage,
                _statusIsError || recoveryMessage != null,
                canLoad: _allowSaveLoad,
                inputSettings: _settingsSession.Input,
                inTacticalCombat: _inTacticalCombat,
                chatSoundsEnabled: _settingsSession.Audio.ChatSoundsEnabled,
                language: _settingsSession.UserInterface.Language
            )
        );
    }

    /// <summary>
    /// Checks whether the selected pack release is running, even if it has no mods.
    /// </summary>
    /// <returns>True when both the pack ID and version match.</returns>
    private bool IsSelectedPackLoaded()
    {
        ContentPackDefinition active = _bootstrap.GetContentPack().Definition;
        InstalledContentPack selected = GetSelectedPack();
        return active.ID == selected?.ID && active.Version == selected?.Definition?.Version;
    }

    /// <summary>
    /// Projects compatible mods into their current and pending enablement states.
    /// </summary>
    /// <returns>The ordered mod rows for the selected content pack.</returns>
    private IEnumerable<OptionsModRow> BuildModRows()
    {
        ContentFileResolver resolver = _selectedModResolver;
        if (resolver == null)
            return Array.Empty<OptionsModRow>();

        HashSet<string> disabledIDs = new HashSet<string>(
            _selectedDisabledModIDs,
            StringComparer.Ordinal
        );
        HashSet<(string, string, string)> loadedReleases = IsSelectedPackLoaded()
            ? _bootstrap
                .GetContentPack()
                .FileResolver.Mods.Select(mod => (mod.ID, mod.Version, mod.ProjectFolder))
                .ToHashSet()
            : new HashSet<(string, string, string)>();
        var selectedOrder = _orderedModChoices
            .Select((mod, index) => (mod.ID, Index: index + 1))
            .ToDictionary(entry => entry.ID, entry => entry.Index, StringComparer.Ordinal);
        var issues = resolver.ModIssues.ToLookup(issue => issue.ID, StringComparer.Ordinal);
        var overrides = _selectedModOverrides ??= resolver.DescribeModOverrides();
        var available = resolver
            .AvailableMods.Select(mod => mod.ID)
            .ToHashSet(StringComparer.Ordinal);
        return resolver
            .AvailableMods.Select(mod => new OptionsModRow(
                mod.ID,
                mod.Version,
                mod.DisplayName,
                !disabledIDs.Contains(mod.ID),
                loadedReleases.Contains((mod.ID, mod.Version, mod.ProjectFolder)),
                string.Join("\n", issues[mod.ID].Select(issue => issue.Message)),
                selectedOrder.TryGetValue(mod.ID, out int order) ? order : 0,
                overrides.TryGetValue(mod.ID, out var warnings)
                    ? string.Join("\n", warnings)
                    : string.Empty
            ))
            .Concat(
                resolver
                    .ModIssues.Where(issue => !available.Contains(issue.ID))
                    .Select(issue => new OptionsModRow(
                        issue.ID,
                        issue.RequiredVersion ?? string.Empty,
                        issue.DisplayName,
                        (issue.IsDuplicate || issue.IsMissing) && !disabledIDs.Contains(issue.ID),
                        false,
                        issue.Message,
                        canToggleWithoutVersion: issue.IsDuplicate || issue.IsMissing
                    ))
            );
    }

    /// <summary>
    /// Toggles one compatible mod in the pending content selection.
    /// </summary>
    /// <param name="index">The compatible mod's displayed index.</param>
    private void HandleModToggle(int index)
    {
        OptionsModRow mod = BuildModRows().ElementAtOrDefault(index);
        if (mod?.CanToggle != true)
            return;

        StageModToggle(mod.ID);
    }

    /// <summary>
    /// Stages the change only after all newly active code has been reviewed.
    /// </summary>
    /// <param name="id">The stable ID from the selected row.</param>
    private void StageModToggle(string id)
    {
        bool enabling = _selectedDisabledModIDs.Remove(id);
        if (!enabling)
            _selectedDisabledModIDs.Add(id);
        RefreshSelectedModResolver(keepNewModsDisabled: true);
        if (
            enabling
            && _selectedModResolver != null
            && !CheckCodeApproval(() => StageModToggle(id), out _)
        )
        {
            _selectedDisabledModIDs.Add(id);
            RefreshSelectedModResolver(keepNewModsDisabled: true);
            return;
        }
        MarkDirty();
    }

    /// <summary>
    /// Requests one exact approval before staging or applying a change. Rechecks on acceptance.
    /// </summary>
    /// <param name="retry">The pending selection to validate again on approval.</param>
    /// <param name="codeIdentity">The exact ordered DLLs reviewed for this selection.</param>
    /// <returns>Whether the selection can proceed without a prompt.</returns>
    private bool CheckCodeApproval(Action retry, out string codeIdentity)
    {
        codeIdentity = null;
        try
        {
            var mods = CodeMod.Read(_selectedModResolver);
            CodeModRuntime.RequireCodeSupport(mods);
            CodeModApproval pending = CodeModApprovals.Player.Pending(
                mods,
                _selectedModResolver.Mods
            );
            if (pending == null)
            {
                codeIdentity = CodeMod.Identity(mods);
                return true;
            }
            RequestConfirm(
                CodeModApprovalPrompt.Format(pending),
                () =>
                {
                    try
                    {
                        pending.Approve();
                        retry();
                    }
                    catch (Exception exception)
                    {
                        SetStatus(exception.Message, true);
                    }
                },
                codeApproval: true
            );
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, true);
        }
        return false;
    }

    /// <summary>
    /// Moves a compatible mod while retaining the priority of unresolved entries.
    /// </summary>
    /// <param name="modID">The selected stable mod ID.</param>
    /// <param name="destination">The requested one-based load position after the move.</param>
    private void HandleModMove(string modID, int destination)
    {
        InstalledContentPack pack = GetSelectedPack();
        if (pack == null)
            return;

        IReadOnlyList<string> preferredOrder = GetPendingModOrder(pack.ID);
        string[] ids = _orderedModChoices.Select(mod => mod.ID).ToArray();
        int from = Array.IndexOf(ids, modID);
        int to = destination - 1;
        if (from < 0 || to < 0 || to >= ids.Length || from == to)
            return;

        string restriction = ContentModLoadOrder.GetMoveRestriction(_orderedModChoices, from, to);
        if (restriction.Length != 0)
        {
            SetStatus(restriction, true);
            return;
        }

        string moved = ids[from];
        if (from < to)
            Array.Copy(ids, from + 1, ids, from, to - from);
        else
            Array.Copy(ids, to, ids, to + 1, from - to);
        ids[to] = moved;
        _pendingModOrder = ContentModLoadOrder.MergePriority(ids, preferredOrder);
        RefreshSelectedModResolver(keepNewModsDisabled: true);
        MarkDirty();
    }

    /// <summary>
    /// Reports the rule blocking a proposed drop without changing the installed selection.
    /// </summary>
    /// <param name="origin">The current one-based load position.</param>
    /// <param name="destination">The proposed one-based load position.</param>
    /// <returns>The blocking rule, or an empty string for a permitted move.</returns>
    private string GetModMoveRestriction(int origin, int destination)
    {
        IReadOnlyList<ContentModDefinition> mods = _orderedModChoices;
        if (origin <= 0 || origin > mods.Count || destination <= 0 || destination > mods.Count)
            return string.Empty;
        return ContentModLoadOrder.GetMoveRestriction(mods, origin - 1, destination - 1);
    }

    /// <summary>
    /// Resolves the displayed priority using the same ordering rules for every compatible mod.
    /// </summary>
    /// <param name="preferredOrder">The staged or saved priority.</param>
    /// <returns>The compatible mod choices that can be ordered.</returns>
    private IReadOnlyList<ContentModDefinition> GetModPriority(
        IReadOnlyList<string> preferredOrder
    ) =>
        ContentModLoadOrder.OrderAvailable(
            _selectedModResolver?.AvailableMods ?? Array.Empty<ContentModDefinition>(),
            preferredOrder
        );

    /// <summary>
    /// Gets the order to use when previewing or applying a selected pack.
    /// </summary>
    /// <param name="packID">The selected pack identity.</param>
    /// <returns>The staged order, or the stored order when the player has made no moves.</returns>
    private IReadOnlyList<string> GetPendingModOrder(string packID)
    {
        return _pendingModOrder
            ?? _bootstrap
                .GetUserSettingsManager()
                .Settings.Content.GetPreferredModOrder(
                    packID,
                    GetSelectedPack()?.Definition?.Version
                );
    }

    /// <summary>
    /// Gets the installed pack selected for the next application start.
    /// </summary>
    /// <returns>The selected installed pack, or null when unavailable.</returns>
    private InstalledContentPack GetSelectedPack()
    {
        return _selectedPackIndex >= 0 && _selectedPackIndex < _availablePacks.Count
            ? _availablePacks[_selectedPackIndex]
            : null;
    }

    /// <summary>
    /// Moves the pending content-pack selection by one requested direction.
    /// </summary>
    /// <param name="delta">The requested selection direction.</param>
    private void HandleContentPackStep(int delta)
    {
        if (_availablePacks.Count < 2 || delta == 0)
            return;

        int currentIndex =
            _selectedPackIndex >= 0 && _selectedPackIndex < _availablePacks.Count
                ? _selectedPackIndex
                : 0;
        int nextIndex =
            (currentIndex + Math.Sign(delta) + _availablePacks.Count) % _availablePacks.Count;
        if (
            IsModOrderDirty(_bootstrap.GetUserSettingsManager().Settings.Content)
            || !_selectedDisabledModIDs.SetEquals(_initialDisabledModIDs)
        )
            RequestConfirm(
                GameText.Label("Discard the unapplied mod changes for this pack?"),
                () => SelectPack(nextIndex)
            );
        else
            SelectPack(nextIndex);
    }

    /// <summary>
    /// Selects the content pack shown by the Mods page.
    /// </summary>
    /// <param name="index">The index of the installed pack.</param>
    private void SelectPack(int index)
    {
        _pendingModOrder = null;
        _selectedPackIndex = index;
        _selectedDisabledModIDs.Clear();
        _selectedDisabledModIDs.UnionWith(
            _bootstrap.GetUserSettingsManager().Settings.Content.DisabledModIDs
                ?? Array.Empty<string>()
        );
        RefreshSelectedModResolver();
        RestoreAppliedModSelection();
        _initialDisabledModIDs.Clear();
        _initialDisabledModIDs.UnionWith(_selectedDisabledModIDs);
        MarkDirty();
    }

    /// <summary>
    /// Loads the selected release's pending choices from the shared content preferences.
    /// </summary>
    private void RestoreAppliedModSelection()
    {
        InstalledContentPack selected = GetSelectedPack();
        if (selected?.Definition == null || _selectedModResolver == null)
            return;
        string[] available = GetModChoiceIDs(_selectedModResolver);
        string[] disabled = _bootstrap
            .GetUserSettingsManager()
            .Settings.Content.GetDisabledModsForPack(
                selected.ID,
                selected.Definition.Version,
                available
            );
        _selectedDisabledModIDs.ExceptWith(available);
        _selectedDisabledModIDs.UnionWith(disabled);
        RefreshSelectedModResolver(keepNewModsDisabled: true);
    }

    /// <summary>
    /// Includes missing and duplicate entries whose enabled state is shown in the list.
    /// </summary>
    /// <param name="resolver">The inventory shown for the selected pack.</param>
    /// <returns>The distinct IDs represented in the menu.</returns>
    private static string[] GetModChoiceIDs(ContentFileResolver resolver) =>
        resolver
            .AvailableMods.Select(mod => mod.ID)
            .Union(
                resolver
                    .ModIssues.Where(issue => issue.IsDuplicate || issue.IsMissing)
                    .Select(issue => issue.ID),
                StringComparer.Ordinal
            )
            .ToArray();

    /// <summary>
    /// Discovers installed choices or retains the already resolved content for a loaded folder.
    /// </summary>
    /// <param name="keepNewModsDisabled">Keep newly discovered mods off while editing this pack.</param>
    private void RefreshSelectedModResolver(bool keepNewModsDisabled = false)
    {
        ContentPack contentPack = _bootstrap.GetContentPack();
        _selectedModOverrides = null;
        _orderedModChoices = Array.Empty<ContentModDefinition>();
        if (!_showModsTab)
        {
            _selectedPackError = string.Empty;
            _selectedModResolver = contentPack.FileResolver;
            return;
        }

        InstalledContentPack selectedPack = GetSelectedPack();
        _selectedPackError = selectedPack?.ErrorMessage ?? string.Empty;
        string[] known =
            keepNewModsDisabled && _selectedModResolver != null
                ? GetModChoiceIDs(_selectedModResolver)
                : null;
        _selectedModResolver = null;
        if (selectedPack == null || !string.IsNullOrWhiteSpace(_selectedPackError))
            return;

        UserContentSettings content = _bootstrap.GetUserSettingsManager().Settings.Content;
        string version = selectedPack.Definition?.Version;
        IReadOnlyList<string> preferredOrder = GetPendingModOrder(selectedPack.ID);
        ContentPackLoader.TryDiscoverModResolver(
            contentPack.ContentRootPath,
            selectedPack.ID,
            _selectedDisabledModIDs,
            out _selectedModResolver,
            out _selectedPackError,
            preferredOrder,
            version,
            content.GetModVersions(selectedPack.ID, version, preferredOrder),
            modProjectFolders: content.GetModProjectFolders(
                selectedPack.ID,
                version,
                preferredOrder
            ),
            reportedMissingModIDs: content.GetModLoadOrder(selectedPack.ID, version)
                ?? Array.Empty<string>(),
            appliedModIDs: known
        );
        if (known != null && _selectedModResolver != null)
            foreach (
                string id in GetModChoiceIDs(_selectedModResolver)
                    .Except(known, StringComparer.Ordinal)
            )
            {
                _selectedDisabledModIDs.Add(id);
                _initialDisabledModIDs.Add(id);
            }
        _orderedModChoices = GetModPriority(preferredOrder);
    }

    /// <summary>
    /// Reads the current pack catalog, including retained copies of the saved and running releases.
    /// </summary>
    /// <param name="content">The latest saved pack selection.</param>
    /// <returns>The pack choices available to this menu.</returns>
    private IReadOnlyList<InstalledContentPack> DiscoverAvailablePacks(UserContentSettings content)
    {
        return _showModsTab
            ? ContentPackLoader.DiscoverInstalledPacks(
                _contentPack.ContentRootPath,
                new[]
                {
                    new ContentPackDependency
                    {
                        ID = content.ActivePackID,
                        Version = content.GetPackVersion(content.ActivePackID),
                    },
                    new ContentPackDependency
                    {
                        ID = _contentPack.Definition.ID,
                        Version = _contentPack.Definition.Version,
                    },
                },
                includeInstalledReleases: true
            )
            : new[]
            {
                new InstalledContentPack(
                    _contentPack.Definition.ID,
                    string.IsNullOrWhiteSpace(_contentPack.Definition.DisplayName)
                        ? _contentPack.Definition.ID
                        : _contentPack.Definition.DisplayName,
                    _contentPack.Definition,
                    string.Empty
                ),
            };
    }

    /// <summary>
    /// Restores the pending content selection from persisted settings and the installed packs.
    /// </summary>
    private void ResetContentSelection()
    {
        UserContentSettings content = _bootstrap.GetUserSettingsManager().Settings.Content;
        try
        {
            _availablePacks = DiscoverAvailablePacks(content);
        }
        catch (Exception exception) when (ContentPackLoader.IsContentDiscoveryException(exception))
        {
            _availablePacks = Array.Empty<InstalledContentPack>();
            GameLogger.Warning($"Could not refresh game packs: {exception.Message}");
        }
        _selectedPackIndex = ResolveSavedPackIndex(content);
        _pendingModOrder = null;
        _selectedDisabledModIDs.Clear();
        foreach (string disabledModID in content.DisabledModIDs ?? Array.Empty<string>())
            _selectedDisabledModIDs.Add(disabledModID);
        RefreshSelectedModResolver();
        RestoreAppliedModSelection();
        _initialDisabledModIDs.Clear();
        _initialDisabledModIDs.UnionWith(_selectedDisabledModIDs);
    }

    /// <summary>
    /// Resolves the persisted pack selection to an installed pack.
    /// </summary>
    /// <param name="content">The persisted content settings.</param>
    /// <returns>The selected installed-pack index.</returns>
    private int ResolveSavedPackIndex(UserContentSettings content)
    {
        int savedPackIndex = ResolvePackIndex(
            content.ActivePackID,
            content.GetPackVersion(content.ActivePackID)
        );
        return savedPackIndex >= 0
            ? savedPackIndex
            : ResolvePackIndex(
                _bootstrap.GetContentPack().Definition.ID,
                _bootstrap.GetContentPack().Definition.Version
            );
    }

    /// <summary>
    /// Resolves one pack ID to a specific installed entry, preferring a readable definition over
    /// an error entry that uses its directory name as a fallback ID.
    /// </summary>
    /// <param name="packID">The persisted or catalog-selected pack ID.</param>
    /// <param name="packVersion">The selected release, when recorded.</param>
    /// <returns>The selected installed-pack index, or -1 when no installation matches.</returns>
    private int ResolvePackIndex(string packID, string packVersion = null)
    {
        int firstMatch = -1;
        for (int index = 0; index < _availablePacks.Count; index++)
        {
            InstalledContentPack pack = _availablePacks[index];
            if (!string.Equals(pack.ID, packID, StringComparison.Ordinal))
                continue;
            if (!string.IsNullOrEmpty(packVersion) && pack.Definition?.Version != packVersion)
                continue;

            if (firstMatch < 0)
                firstMatch = index;
            if (pack.Definition != null && string.IsNullOrWhiteSpace(pack.ErrorMessage))
                return index;
        }

        return firstMatch;
    }

    /// <summary>
    /// Checks whether the pending content selection differs from persisted settings.
    /// </summary>
    /// <returns>True when the pack or mod selection has unapplied changes.</returns>
    private bool IsContentSelectionDirty()
    {
        UserContentSettings content = _bootstrap.GetUserSettingsManager().Settings.Content;
        return _selectedPackIndex != ResolveSavedPackIndex(content)
            || !_selectedDisabledModIDs.SetEquals(_initialDisabledModIDs)
            || IsModOrderDirty(content);
    }

    /// <summary>
    /// Checks whether the selected pack has an unapplied order preference.
    /// </summary>
    /// <param name="content">The applied preferences.</param>
    /// <returns>True when the staged mod IDs differ from the applied order.</returns>
    private bool IsModOrderDirty(UserContentSettings content)
    {
        if (_pendingModOrder == null)
            return false;

        InstalledContentPack pack = GetSelectedPack();
        IReadOnlyList<string> savedOrder = content.GetPreferredModOrder(
            pack?.ID,
            pack?.Definition?.Version
        );
        return !_orderedModChoices
            .Select(mod => mod.ID)
            .SequenceEqual(GetModPriority(savedOrder).Select(mod => mod.ID));
    }

    /// <summary>
    /// Reloads data in place or asks to save a different set of code mods for the next launch.
    /// </summary>
    private void ApplyContentSelection()
    {
        if (_pendingRestart != null || _pendingConfirmAction != null)
            return;

        if (_selectedModResolver == null || !string.IsNullOrWhiteSpace(_selectedPackError))
        {
            SetStatus(BuildContentErrorStatus(GameText.Label("Game pack")), true);
            return;
        }

        ContentModIssue blocked = _selectedModResolver.ModIssues.FirstOrDefault(issue =>
            issue.BlocksSelection
        );
        if (blocked != null)
        {
            SetStatus(GameText.Label("Resolve the mod errors before applying."), true);
            return;
        }

        InstalledContentPack selectedPack = GetSelectedPack();
        if (selectedPack == null || !_bootstrap.CanReloadContent)
        {
            SetStatus(GameText.Label("Content settings could not be applied."), true);
            return;
        }
        if (!CheckCodeApproval(ApplyContentSelection, out string codeIdentity))
            return;
        var reviewedMods = _selectedModResolver.Mods;
        var priority = ContentModLoadOrder.MergePriority(
            _orderedModChoices.Select(mod => mod.ID).ToArray(),
            GetPendingModOrder(selectedPack.ID)
        );
        if (codeIdentity != CodeModRuntime.Identity)
        {
            RequestConfirm(
                GameText.Get(
                    "Options.RestartForMods",
                    "Changing code mods requires a restart.\nSave changes and quit?"
                ),
                () => SaveModsAndQuit(selectedPack, codeIdentity, reviewedMods, priority)
            );
            return;
        }
        if (
            _bootstrap.ReloadContent(
                selectedPack.ID,
                _selectedDisabledModIDs.ToArray(),
                priority,
                selectedPack.Definition?.Version,
                reviewedMods
            )
        )
            Close();
        else
            SetStatus(GameText.Label("Content settings could not be applied."), true);
    }

    /// <summary>
    /// Validates the approved selection without replacing the running menu or loading its assets.
    /// </summary>
    /// <param name="pack">The pack selected when the player requested Apply.</param>
    /// <param name="codeIdentity">The code that the player agreed to use after restart.</param>
    /// <param name="reviewedMods">The enabled releases shown when the player requested Apply.</param>
    /// <param name="priority">The reviewed order, including disabled entries.</param>
    private async void SaveModsAndQuit(
        InstalledContentPack pack,
        string codeIdentity,
        IReadOnlyList<ContentModDefinition> reviewedMods,
        IReadOnlyList<string> priority
    )
    {
        ContentLoadOperation operation = _bootstrap.CreateContentLoadOperation();
        using var pending = new CancellationTokenSource();
        _pendingRestart = pending;
        try
        {
            _view.ShowProgress(GameText.Label("Checking mods..."));
            await operation.PrepareContentReloadAsync(
                pack.ID,
                _selectedDisabledModIDs,
                priority,
                pack.Definition?.Version,
                codeIdentity,
                reviewedMods,
                pending.Token
            );
            if (pending.IsCancellationRequested)
                return;
            if (!_bootstrap.CanReloadContent)
            {
                SetStatus(GameText.Label("Content settings could not be applied."), true);
                return;
            }
            operation.Complete(operation.Pack, _bootstrap.GetUserSettingsManager());
            AppBootstrap.Quit();
        }
        catch (Exception exception)
        {
            if (!pending.IsCancellationRequested)
            {
                if (operation.HasModConflict)
                    ResetContentSelection();
                else
                    RefreshSelectedModResolver(keepNewModsDisabled: true);
                SetStatus(exception.Message, true);
            }
        }
        finally
        {
            if (_pendingRestart == pending)
            {
                _pendingRestart = null;
                _view.HideConfirm();
            }
        }
    }

    /// <summary>
    /// Stops checking a dismissed selection and allows an immediate retry.
    /// </summary>
    private void CancelPendingRestart()
    {
        CancellationTokenSource pending = _pendingRestart;
        _pendingRestart = null;
        pending?.Cancel();
    }

    /// <summary>
    /// Builds player-facing content failure guidance using the player log filename.
    /// </summary>
    /// <param name="contentType">The player-facing content type.</param>
    /// <returns>A concise failure message containing the player log filename.</returns>
    private static string BuildContentErrorStatus(string contentType)
    {
        return GameText.Format(
            "Options.LoadError",
            $"{contentType} could not be loaded. See Player.log for details."
        );
    }

    /// <summary>
    /// Closes the Options menu from a cancel request.
    /// </summary>
    /// <returns>True when the overlay was open and closed.</returns>
    public bool TryCancel()
    {
        if (_window == null)
            return false;

        if (_view.TryCancelLegalDocuments())
            return true;

        if (_view.TryCancelModDrag())
            return true;

        if (_bindingSession.ListeningRow >= 0)
        {
            _bindingSession.CancelRebind();
            return true;
        }

        if (
            _pendingConfirmAction != null
            || _pendingRestart != null
            || _bindingSession.HasPendingConflict
        )
        {
            HandleConfirmDeclined();
            return true;
        }

        HandleBackToGame();
        return true;
    }

    /// <summary>
    /// Adds the Options menu listeners.
    /// </summary>
    /// <param name="target">The view to bind.</param>
    private void BindView(OptionsMenuView target)
    {
        target.TabSelected += HandleTabSelected;
        target.ResumeRequested += HandleBackToGame;
        target.SaveRequested += HandleSaveRequested;
        target.LoadRequested += HandleLoadRequested;
        target.SlotSelected += HandleSlotSelected;
        target.SlotRenamed += HandleSlotRenamed;
        target.SlotDeleteRequested += HandleSlotDeleteRequested;
        target.TextEditingChanged += HandleTextEditingChanged;
        target.ApplyRequested += HandleApply;
        target.DefaultsRequested += HandleDefaults;
        target.ConfirmAccepted += HandleConfirmAccepted;
        target.ConfirmDeclined += HandleConfirmDeclined;
        target.Controls.RebindRequested += HandleRebindRequested;
        target.Controls.BindingRestoreRequested += HandleBindingRestoreRequested;
        target.Controls.PresetRequested += HandlePresetRequested;
        target.Controls.SearchEditingChanged += HandleTextEditingChanged;
        target.MainMenuRequested += HandleMainMenuRequested;
        target.QuitRequested += RequestQuit;
        target.TacticalToggleRequested += HandleTacticalToggle;
        target.GameplayToggleRequested += HandleGameplayToggle;
        target.AnalyticsToggleRequested += HandleAnalyticsToggle;
        target.ChatSoundsToggleRequested += HandleChatSoundsToggle;
        target.UserInterfaceToggleRequested += HandleUserInterfaceToggle;
        target.IdleBarLocationRequested += HandleIdleBarLocationRequested;
        target.LanguageRequested += HandleLanguageRequested;
        target.GameLaunchSpeedRequested += HandleGameLaunchSpeedRequested;
        target.ModToggleRequested += HandleModToggle;
        target.ModMoveRequested += HandleModMove;
        target.CheckModMove = GetModMoveRestriction;
        target.ContentPackStepRequested += HandleContentPackStep;
        target.AutosaveIntervalChanged += HandleAutosaveIntervalChanged;
        target.AutosavesToKeepChanged += HandleAutosavesToKeepChanged;
        target.ResolutionStepRequested += HandleResolutionStep;
        target.FullScreenStepRequested += HandleFullScreenStep;
        target.GraphicsStepRequested += HandleGraphicsStep;
        target.VolumeChanged += HandleVolumeChanged;
        target.Controls.CameraSpeedChanged += HandleTacticalCameraSpeedChanged;
        target.Controls.CameraInversionRequested += HandleTacticalCameraInversionRequested;
        target.Destroyed += HandleViewDestroyed;
    }

    /// <summary>
    /// Selects an Options menu page.
    /// </summary>
    /// <param name="tab">The selected page.</param>
    private void HandleTabSelected(OptionsMenuTab tab)
    {
        if (!IsTabAvailable(tab))
            return;

        if (tab == _activeTab)
            return;

        if (_bindingSession.ListeningRow >= 0)
            _bindingSession.CancelRebind();

        if (_settingsSession.IsDirty || IsContentSelectionDirty())
        {
            RequestConfirm(
                GameText.Label("Discard unsaved changes?"),
                () =>
                {
                    _settingsSession.Revert();
                    ResetContentSelection();
                    _bindingSession.Rebuild(_settingsSession.Input);
                    SwitchTab(tab);
                }
            );
            return;
        }

        SwitchTab(tab);
    }

    /// <summary>
    /// Checks whether the owning scene exposes a requested Options page.
    /// </summary>
    /// <param name="tab">The requested page.</param>
    /// <returns>True when the page is available.</returns>
    private bool IsTabAvailable(OptionsMenuTab tab)
    {
        return tab != OptionsMenuTab.Mods || _showModsTab;
    }

    /// <summary>
    /// Activates a page and lazily loads its data.
    /// </summary>
    /// <param name="tab">The page to show.</param>
    private void SwitchTab(OptionsMenuTab tab)
    {
        _activeTab = tab;
        if (tab == OptionsMenuTab.SaveLoad && !_saveSlotsLoaded)
        {
            RefreshSaveSlots();
            _saveSlotsLoaded = true;
        }

        MarkDirty();
    }

    /// <summary>
    /// Selects a save game row.
    /// </summary>
    /// <param name="slot">The clicked row index.</param>
    private void HandleSlotSelected(int slot)
    {
        if (!_allowSaveLoad)
            return;
        if (slot < 0 || slot >= _saveSlots.Count)
            return;

        _selectedSlot = _saveSlots[slot].IsCreateNew ? -1 : slot;
        _markDirty();
    }

    /// <summary>
    /// Saves a change to a save game name.
    /// </summary>
    /// <param name="slot">The edited row index.</param>
    /// <param name="newName">The typed name.</param>
    /// <param name="submitted">Whether Return submitted the edit.</param>
    private async void HandleSlotRenamed(int slot, string newName, bool submitted)
    {
        if (
            !_allowSaveLoad
            || _persistencePending
            || slot < 0
            || slot >= _saveSlots.Count
            || string.IsNullOrWhiteSpace(newName)
        )
            return;

        if (!_saveSlots[slot].IsCreateNew && submitted && HasActiveGame())
        {
            RequestSaveOverwrite(_saveSlots[slot], newName);
            return;
        }

        UIWindow requestedWindow = _window;
        _persistencePending = true;
        try
        {
            string selectedFileName = null;
            if (_saveSlots[slot].IsCreateNew)
            {
                if (!await CreateNamedSaveAsync(newName))
                    return;
            }
            else
            {
                selectedFileName = _saveSlots[slot].FileName;
                _saveGameManager.SetSaveDisplayName(selectedFileName, newName);
            }

            if (_disposed || !ReferenceEquals(_window, requestedWindow))
                return;
            RefreshSaveSlots(selectedFileName);
            _markDirty();
        }
        catch (OperationCanceledException)
        {
            // A closed coordinated session cannot acknowledge a pending save.
        }
        finally
        {
            _persistencePending = false;
        }
    }

    /// <summary>
    /// Confirms and deletes an existing save.
    /// </summary>
    /// <param name="slot">The row index to delete.</param>
    private void HandleSlotDeleteRequested(int slot)
    {
        if (
            !_allowSaveLoad
            || _persistencePending
            || slot < 0
            || slot >= _saveSlots.Count
            || _saveSlots[slot].IsCreateNew
        )
            return;

        string fileName = _saveSlots[slot].FileName;
        string label = _saveSlots[slot].Name;
        RequestConfirm(
            GameText.Format("Options.Delete", $"Delete \"{label}\"?"),
            () =>
            {
                _saveGameManager.DeleteSave(fileName);
                _selectedSlot = -1;
                RefreshSaveSlots();
                _markDirty();
            }
        );
    }

    /// <summary>
    /// Requests confirmation before replacing the selected save with the running game.
    /// </summary>
    private void HandleSaveRequested()
    {
        if (_persistencePending || !CanSaveGame() || !IsSelectedExistingSave())
            return;

        OptionsSaveSlot slot = _saveSlots[_selectedSlot];
        RequestSaveOverwrite(slot, slot.Name);
    }

    /// <summary>
    /// Confirms replacement of a captured save and awaits its persistence owner before refreshing.
    /// </summary>
    /// <param name="slot">The existing save to replace.</param>
    /// <param name="displayName">The display name to persist after confirmation.</param>
    private void RequestSaveOverwrite(OptionsSaveSlot slot, string displayName)
    {
        if (_persistencePending || !CanSaveGame())
            return;

        string fileName = slot.FileName;
        UIWindow requestedWindow = _window;
        RequestConfirm(
            GameText.Format("Options.Overwrite", $"Overwrite \"{slot.Name}\"?"),
            async () =>
            {
                if (_persistencePending)
                    return;
                _persistencePending = true;
                try
                {
                    if (!await OverwriteSaveAsync(fileName, displayName))
                        return;
                    if (_disposed || !ReferenceEquals(_window, requestedWindow))
                        return;
                    RefreshSaveSlots(fileName);
                    _markDirty();
                }
                catch (OperationCanceledException)
                {
                    // A closed coordinated session cannot acknowledge a pending save.
                }
                finally
                {
                    _persistencePending = false;
                }
            }
        );
    }

    /// <summary>
    /// Loads the selected save after protecting any active campaign from accidental replacement.
    /// </summary>
    private void HandleLoadRequested()
    {
        if (!_allowSaveLoad || _persistencePending || !IsSelectedExistingSave())
            return;

        string fileName = _saveSlots[_selectedSlot].FileName;
        if (!HasActiveGame())
        {
            LoadSave(fileName);
            return;
        }

        RequestConfirm(
            GameText.Label("Load game? Any unsaved progress will be lost."),
            () => LoadSave(fileName)
        );
    }

    /// <summary>
    /// Closes the overlay after the selected save's persistence owner acknowledges loading.
    /// </summary>
    /// <param name="fileName">The selected save identifier.</param>
    private async void LoadSave(string fileName)
    {
        UIWindow requestedWindow = _window;
        _persistencePending = true;
        try
        {
            if (await _loadSave(fileName) && ReferenceEquals(_window, requestedWindow))
                Close();
        }
        catch (OperationCanceledException)
        {
            // A canceled coordinated load leaves the current Options view available.
        }
        finally
        {
            _persistencePending = false;
        }
    }

    /// <summary>
    /// Gets whether an existing save game is selected.
    /// </summary>
    /// <returns>True when an existing save is selected.</returns>
    private bool IsSelectedExistingSave()
    {
        return _selectedSlot >= 0
            && _selectedSlot < _saveSlots.Count
            && !_saveSlots[_selectedSlot].IsCreateNew;
    }

    /// <summary>
    /// Disables game shortcuts while an Options text field is being edited.
    /// </summary>
    /// <param name="editing">True while a text field is focused for editing.</param>
    private void HandleTextEditingChanged(bool editing)
    {
        _bindingSession.SetTextEntryActive(editing);
    }

    /// <summary>
    /// Rebuilds the cached save-slot list from the shared save manager.
    /// </summary>
    /// <param name="selectedFileName">The selected file name.</param>
    private void RefreshSaveSlots(string selectedFileName = null)
    {
        _saveSlots.Clear();
        if (HasActiveGame())
            _saveSlots.Add(
                new OptionsSaveSlot(
                    GameText.Label("Create New Save"),
                    string.Empty,
                    null,
                    true,
                    null
                )
            );

        foreach (SaveGameEntry entry in _getSavedGames())
        {
            _saveSlots.Add(
                OptionsSaveSlot.FromSave(
                    entry,
                    ResolveSaveFactionIcon(entry.Metadata?.PlayerFactionID)
                )
            );
        }

        _selectedSlot = -1;
        if (string.IsNullOrEmpty(selectedFileName))
            return;

        for (int index = 0; index < _saveSlots.Count; index++)
        {
            if (
                string.Equals(
                    _saveSlots[index].FileName,
                    selectedFileName,
                    StringComparison.Ordinal
                )
            )
            {
                _selectedSlot = index;
                return;
            }
        }
    }

    /// <summary>
    /// Creates a named save from the active game.
    /// </summary>
    /// <param name="displayName">The requested display name.</param>
    /// <returns>True when the save was written.</returns>
    private Task<bool> CreateNamedSaveAsync(string displayName)
    {
        if (!CanSaveGame())
            return Task.FromResult(false);

        string fileName = "save_" + Guid.NewGuid().ToString("N");
        return _saveGame(fileName, displayName);
    }

    /// <summary>
    /// Replaces an existing save with the active game.
    /// </summary>
    /// <param name="fileName">The save identifier.</param>
    /// <param name="displayName">The display name to persist.</param>
    /// <returns>True when the save was written.</returns>
    private Task<bool> OverwriteSaveAsync(string fileName, string displayName)
    {
        if (!CanSaveGame() || string.IsNullOrEmpty(fileName))
            return Task.FromResult(false);

        return _saveGame(fileName, displayName);
    }

    /// <summary>
    /// Resolves the faction icon displayed beside a saved game.
    /// </summary>
    /// <param name="factionId">The saved player-faction identifier.</param>
    /// <returns>The configured faction icon, or null when none is available.</returns>
    private Texture2D ResolveSaveFactionIcon(string factionId)
    {
        string path = _contentPack.GetFactionIconImagePath(factionId);
        return string.IsNullOrEmpty(path) ? null : _contentAssets.GetTexture(path);
    }

    /// <summary>
    /// Clears stale action feedback and refreshes the menu presentation.
    /// </summary>
    private void MarkDirty()
    {
        _statusMessage = string.Empty;
        _statusIsError = false;
        _markDirty();
    }

    /// <summary>
    /// Displays the result of a settings action and refreshes the menu presentation.
    /// </summary>
    /// <param name="message">The player-facing result.</param>
    /// <param name="isError">Whether the result represents a failure.</param>
    private void SetStatus(string message, bool isError)
    {
        _statusMessage = message ?? string.Empty;
        _statusIsError = isError;
        _markDirty();
    }

    /// <summary>
    /// Persists the currently previewed settings to disk.
    /// </summary>
    private void HandleApply()
    {
        if (_activeTab == OptionsMenuTab.Mods)
        {
            ApplyContentSelection();
            return;
        }

        _bindingSession.CancelRebind();
        UserSettingsManager settings = _bootstrap.GetUserSettingsManager();
        UserContentSettings previousContent = settings.Settings.Content;
        try
        {
            _settingsSession.Commit();
            GameText.Select(_settingsSession.UserInterface.Language);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus(GameText.Label("Could not save settings. Press Apply to retry."), true);
            GameLogger.Warning($"Could not save settings: {exception.Message}");
            return;
        }
        if (_showModsTab && !settings.MatchesSavedContent(previousContent))
            ResetContentSelection();
        SetStatus(GameText.Label("Settings applied."), false);
    }

    /// <summary>
    /// Confirms before restoring the current page to its default settings.
    /// </summary>
    private void HandleDefaults()
    {
        switch (_activeTab)
        {
            case OptionsMenuTab.Gameplay:
                RequestConfirm(
                    GameText.Label("Reset gameplay settings to their defaults?"),
                    ApplyActiveDefaults
                );
                break;
            case OptionsMenuTab.UserInterface:
                RequestConfirm(
                    GameText.Label("Reset interface settings to their defaults?"),
                    ApplyActiveDefaults
                );
                break;
            case OptionsMenuTab.Graphics:
                RequestConfirm(
                    GameText.Label("Reset display settings to their defaults?"),
                    ApplyActiveDefaults
                );
                break;
            case OptionsMenuTab.Audio:
                RequestConfirm(GameText.Label("Reset volume to defaults?"), ApplyActiveDefaults);
                break;
            case OptionsMenuTab.Controls:
                if (!_view.Controls.CanResetTab)
                    return;
                string bindingMap = _view.Controls.ActiveMap;
                bool spaceCombat = bindingMap == "Tactical";
                string tabName =
                    bindingMap == "Global" ? GameText.Label("General") : GameText.Label("Strategy");
                RequestConfirm(
                    spaceCombat
                        ? GameText.Label("Reset space combat camera settings and shortcuts?")
                        : GameText.Format(
                            "Options.ResetPreset",
                            $"Reset the {tabName} shortcuts to the selected preset?"
                        ),
                    () =>
                    {
                        _bindingSession.RestoreMapDefaults(
                            bindingMap,
                            _settingsSession.Input.OriginalControls
                        );
                        if (spaceCombat)
                            _settingsSession.RestoreDefaults(OptionsMenuTab.Controls);
                        if (!_bindingSession.HasPendingConflict)
                            MarkDirty();
                    }
                );
                break;
            case OptionsMenuTab.Mods:
                RequestConfirm(
                    GameText.Label("Reset the game pack and mods to their defaults?"),
                    ApplyActiveDefaults
                );
                break;
        }
    }

    /// <summary>
    /// Restores the default settings for the current page.
    /// </summary>
    private void ApplyActiveDefaults()
    {
        if (_activeTab == OptionsMenuTab.Mods)
        {
            RestoreContentDefaults();
            return;
        }

        _settingsSession.RestoreDefaults(_activeTab);
        MarkDirty();
    }

    /// <summary>
    /// Restores the catalog-selected pack with every compatible mod enabled.
    /// </summary>
    private void RestoreContentDefaults()
    {
        string defaultPackID = ContentPackLoader.GetDefaultPackID(
            _bootstrap.GetContentPack().ContentRootPath
        );
        _selectedPackIndex = ResolvePackIndex(defaultPackID);
        if (_selectedPackIndex < 0)
            _selectedPackIndex = ResolvePackIndex(_bootstrap.GetContentPack().Definition.ID);
        _selectedDisabledModIDs.Clear();
        _pendingModOrder = Array.Empty<string>();
        RefreshSelectedModResolver();
        MarkDirty();
    }

    /// <summary>
    /// Returns to the game after resolving any unsaved settings.
    /// </summary>
    private void HandleBackToGame()
    {
        if (!_settingsSession.IsDirty && !IsContentSelectionDirty())
        {
            Close();
            return;
        }

        string destination = HasActiveGame()
            ? GameText.Label("the game")
            : GameText.Label("the Main Menu");
        RequestConfirm(
            GameText.Format(
                "Options.Discard",
                $"Discard unsaved settings and return to {destination}?"
            ),
            () =>
            {
                ResetContentSelection();
                Close();
            }
        );
    }

    /// <summary>
    /// Returns to the Main Menu, or closes its Options overlay when already there.
    /// </summary>
    private void HandleMainMenuRequested()
    {
        if (!HasActiveGame())
        {
            HandleBackToGame();
            return;
        }

        RequestConfirm(
            GameText.Get(
                "Options.MainMenu",
                "Return to the Main Menu? Any unsaved progress will be lost."
            ),
            () => ExitWithoutSaving(ReturnToMainMenu),
            true
        );
    }

    /// <summary>
    /// Confirms quitting to desktop, warning about progress when a game is active.
    /// </summary>
    internal void RequestQuit()
    {
        bool fromGame = !IsOpen;
        if (fromGame)
        {
            Open();
            if (!IsOpen)
                return;
        }
        string message =
            HasActiveGame()
                ? GameText.Get(
                    "Options.Quit",
                    "Quit to desktop? Any unsaved progress will be lost."
                )
            : _settingsSession.IsDirty
                ? GameText.Label("Quit to desktop? Unsaved settings will be lost.")
            : GameText.Label("Quit to desktop?");

        RequestConfirm(
            message,
            () => ExitWithoutSaving(AppBootstrap.Quit),
            keepVisibleWhileExecuting: true,
            onDeclined: fromGame ? Close : null
        );
    }

    /// <summary>
    /// Reverts pending settings before invoking a scene or application exit.
    /// </summary>
    /// <param name="exit">The exit operation to invoke.</param>
    private void ExitWithoutSaving(Action exit)
    {
        if (_settingsSession.IsDirty)
            _settingsSession.Revert();
        if (IsContentSelectionDirty())
            ResetContentSelection();
        exit?.Invoke();
    }

    /// <summary>
    /// Opens a confirmation dialog for an action.
    /// </summary>
    /// <param name="message">The prompt text.</param>
    /// <param name="onConfirmed">The action to run on acceptance.</param>
    /// <param name="keepVisibleWhileExecuting">Whether the prompt remains during a scene exit.</param>
    /// <param name="codeApproval">Whether to use the installation's trusted artwork.</param>
    /// <param name="onDeclined">Restores the caller's screen when the prompt is declined.</param>
    private void RequestConfirm(
        string message,
        Action onConfirmed,
        bool keepVisibleWhileExecuting = false,
        bool codeApproval = false,
        Action onDeclined = null
    )
    {
        _bindingSession.CancelRebind();
        if (codeApproval)
            _view?.ShowCodeApproval(message, _bootstrap.GetContentPack().ContentRootPath);
        else
            _view?.ShowConfirm(message);

        _pendingConfirmAction = onConfirmed;
        _pendingDeclineAction = onDeclined;
        _pendingConfirmKeepsVisible = keepVisibleWhileExecuting;
    }

    /// <summary>
    /// Runs and clears the pending confirmed action.
    /// </summary>
    private void HandleConfirmAccepted()
    {
        if (_bindingSession.HasPendingConflict)
        {
            _view?.HideConfirm();
            _bindingSession.ResolveConflict(true);
            return;
        }

        Action confirmed = _pendingConfirmAction;
        bool keepVisible = _pendingConfirmKeepsVisible;
        _pendingConfirmAction = null;
        _pendingDeclineAction = null;
        _pendingConfirmKeepsVisible = false;
        if (!keepVisible)
            _view?.HideConfirm();
        confirmed?.Invoke();
    }

    /// <summary>
    /// Dismisses the confirmation prompt without acting.
    /// </summary>
    private void HandleConfirmDeclined()
    {
        CancelPendingRestart();
        _view?.HideConfirm();
        if (_bindingSession.HasPendingConflict)
        {
            _bindingSession.ResolveConflict(false);
            return;
        }

        Action declined = _pendingDeclineAction;
        _pendingConfirmAction = null;
        _pendingDeclineAction = null;
        _pendingConfirmKeepsVisible = false;
        declined?.Invoke();
    }

    /// <summary>
    /// Starts changing a key binding.
    /// </summary>
    /// <param name="row">The binding row index.</param>
    /// <param name="secondary">Whether the secondary column was clicked.</param>
    private void HandleRebindRequested(int row, bool secondary)
    {
        _bindingSession.BeginRebind(row, secondary);
    }

    /// <summary>
    /// Confirms replacement of all three pages before staging the selected defaults.
    /// </summary>
    /// <param name="original">Whether to use original Rebellion shortcuts.</param>
    private void HandlePresetRequested(bool original)
    {
        string name = original ? "Original Rebellion" : "Rebellion 2";
        name = GameText.Label(name);
        RequestConfirm(
            GameText.Format(
                "Options.ReplaceShortcuts",
                $"Replace shortcuts on all three tabs with {name} defaults? Custom keys will be cleared."
            ),
            () => _bindingSession.ApplyPreset(_settingsSession.Input, original)
        );
    }

    /// <summary>
    /// Restores one action's authored binding defaults.
    /// </summary>
    /// <param name="row">The controls row to restore.</param>
    private void HandleBindingRestoreRequested(int row)
    {
        _bindingSession.RestoreDefault(row, _settingsSession.Input.OriginalControls);
    }

    /// <summary>
    /// Displays the confirmation prompt for a conflicting binding assignment.
    /// </summary>
    /// <param name="message">The conflict prompt to display.</param>
    private void HandleBindingConflictRequested(string message)
    {
        _view?.ShowConfirm(message);
    }

    /// <summary>
    /// Dismisses a failed conflict prompt and reports the recovered edit in the settings footer.
    /// </summary>
    /// <param name="message">The shortcut recovery message.</param>
    private void HandleBindingFailed(string message)
    {
        try
        {
            _view?.HideConfirm();
            _settingsSession.MarkInputChanged();
        }
        finally
        {
            SetStatus(message, true);
        }
    }

    /// <summary>
    /// Toggles a detail option and marks settings dirty.
    /// </summary>
    /// <param name="option">The toggled option.</param>
    private void HandleTacticalToggle(UserTacticalOption option)
    {
        _settingsSession.ToggleTactical(option);
        MarkDirty();
    }

    /// <summary>
    /// Toggles a gameplay option and marks settings dirty.
    /// </summary>
    /// <param name="option">The option.</param>
    private void HandleGameplayToggle(UserGameplayOption option)
    {
        _settingsSession.ToggleGameplay(option);
        MarkDirty();
    }

    /// <summary>
    /// Toggles received chat sounds and refreshes their displayed state.
    /// </summary>
    private void HandleChatSoundsToggle()
    {
        _settingsSession.ToggleChatSounds();
        MarkDirty();
    }

    /// <summary>
    /// Toggles analytics collection and marks settings dirty.
    /// </summary>
    private void HandleAnalyticsToggle()
    {
        _settingsSession.ToggleAnalytics();
        _markDirty();
    }

    /// <summary>
    /// Toggles a user-interface option and marks settings dirty.
    /// </summary>
    /// <param name="option">The user-interface option to toggle.</param>
    private void HandleUserInterfaceToggle(UserInterfaceOption option)
    {
        _settingsSession.ToggleUserInterface(option);
        MarkDirty();
    }

    /// <summary>
    /// Stages the selected language until the player applies the draft.
    /// </summary>
    /// <param name="language">The language selected in the interface dropdown.</param>
    private void HandleLanguageRequested(string language)
    {
        _settingsSession.SetLanguage(language);
        MarkDirty();
    }

    /// <summary>
    /// Stages an idle-bar corner selection and refreshes the Options presentation.
    /// </summary>
    /// <param name="location">The selected idle-bar corner.</param>
    private void HandleIdleBarLocationRequested(IdleBarLocation location)
    {
        _settingsSession.SetIdleBarLocation(location);
        MarkDirty();
    }

    /// <summary>
    /// Stages the selected galaxy-view launch speed and refreshes the Options presentation.
    /// </summary>
    /// <param name="speed">The selected launch-speed behavior.</param>
    private void HandleGameLaunchSpeedRequested(GameLaunchSpeed speed)
    {
        _settingsSession.SetGameLaunchSpeed(speed);
        MarkDirty();
    }

    /// <summary>
    /// Applies a directly entered autosave interval.
    /// </summary>
    /// <param name="value">The entered interval text.</param>
    private void HandleAutosaveIntervalChanged(string value)
    {
        if (int.TryParse(value, out int ticks))
            _settingsSession.SetAutosaveInterval(ticks);
        MarkDirty();
    }

    /// <summary>
    /// Applies a directly entered autosave retention count.
    /// </summary>
    /// <param name="value">The entered retention-count text.</param>
    private void HandleAutosavesToKeepChanged(string value)
    {
        if (int.TryParse(value, out int count))
            _settingsSession.SetAutosavesToKeep(count);
        MarkDirty();
    }

    /// <summary>
    /// Steps the staged resolution selection.
    /// </summary>
    /// <param name="delta">The step direction.</param>
    private void HandleResolutionStep(int delta)
    {
        _settingsSession.StepResolution(delta);
        MarkDirty();
    }

    /// <summary>
    /// Steps the staged display-mode selection.
    /// </summary>
    /// <param name="delta">The step direction.</param>
    private void HandleFullScreenStep(int delta)
    {
        _settingsSession.StepFullScreen(delta);
        MarkDirty();
    }

    /// <summary>
    /// Steps one staged URP graphics setting.
    /// </summary>
    /// <param name="setting">The graphics setting to change.</param>
    /// <param name="delta">The step direction.</param>
    private void HandleGraphicsStep(UserGraphicsSetting setting, int delta)
    {
        _settingsSession.StepGraphics(setting, delta);
        MarkDirty();
    }

    /// <summary>
    /// Applies a live volume change for one channel.
    /// </summary>
    /// <param name="channel">The channel index (0..4).</param>
    /// <param name="value">The normalized volume.</param>
    private void HandleVolumeChanged(int channel, float value)
    {
        _settingsSession.SetVolume(channel, value);
        MarkDirty();
    }

    /// <summary>
    /// Applies a staged camera sensitivity change to the shared input settings.
    /// </summary>
    /// <param name="setting">The camera speed control being adjusted.</param>
    /// <param name="value">The normalized slider value.</param>
    private void HandleTacticalCameraSpeedChanged(CameraSpeedSetting setting, float value)
    {
        _settingsSession.SetTacticalCameraSpeed(setting, value);
        MarkDirty();
    }

    /// <summary>
    /// Toggles one battle camera mouse direction.
    /// </summary>
    /// <param name="setting">The mouse axis to invert.</param>
    private void HandleTacticalCameraInversionRequested(CameraInversionSetting setting)
    {
        _settingsSession.ToggleTacticalCameraInversion(setting);
        MarkDirty();
    }

    /// <summary>
    /// Clears the destroyed Options menu view.
    /// </summary>
    /// <param name="destroyed">The destroyed view.</param>
    private void HandleViewDestroyed(OptionsMenuView destroyed)
    {
        if (ReferenceEquals(destroyed, null))
            return;

        destroyed.TabSelected -= HandleTabSelected;
        destroyed.ResumeRequested -= HandleBackToGame;
        destroyed.SaveRequested -= HandleSaveRequested;
        destroyed.LoadRequested -= HandleLoadRequested;
        destroyed.SlotSelected -= HandleSlotSelected;
        destroyed.SlotRenamed -= HandleSlotRenamed;
        destroyed.SlotDeleteRequested -= HandleSlotDeleteRequested;
        destroyed.TextEditingChanged -= HandleTextEditingChanged;
        destroyed.ApplyRequested -= HandleApply;
        destroyed.DefaultsRequested -= HandleDefaults;
        destroyed.ConfirmAccepted -= HandleConfirmAccepted;
        destroyed.ConfirmDeclined -= HandleConfirmDeclined;
        destroyed.Controls.RebindRequested -= HandleRebindRequested;
        destroyed.Controls.BindingRestoreRequested -= HandleBindingRestoreRequested;
        destroyed.Controls.PresetRequested -= HandlePresetRequested;
        destroyed.Controls.SearchEditingChanged -= HandleTextEditingChanged;
        destroyed.MainMenuRequested -= HandleMainMenuRequested;
        destroyed.QuitRequested -= RequestQuit;
        destroyed.TacticalToggleRequested -= HandleTacticalToggle;
        destroyed.GameplayToggleRequested -= HandleGameplayToggle;
        destroyed.AnalyticsToggleRequested -= HandleAnalyticsToggle;
        destroyed.ChatSoundsToggleRequested -= HandleChatSoundsToggle;
        destroyed.UserInterfaceToggleRequested -= HandleUserInterfaceToggle;
        destroyed.IdleBarLocationRequested -= HandleIdleBarLocationRequested;
        destroyed.LanguageRequested -= HandleLanguageRequested;
        destroyed.GameLaunchSpeedRequested -= HandleGameLaunchSpeedRequested;
        destroyed.ModToggleRequested -= HandleModToggle;
        destroyed.ModMoveRequested -= HandleModMove;
        destroyed.CheckModMove = null;
        destroyed.ContentPackStepRequested -= HandleContentPackStep;
        destroyed.AutosaveIntervalChanged -= HandleAutosaveIntervalChanged;
        destroyed.AutosavesToKeepChanged -= HandleAutosavesToKeepChanged;
        destroyed.ResolutionStepRequested -= HandleResolutionStep;
        destroyed.FullScreenStepRequested -= HandleFullScreenStep;
        destroyed.GraphicsStepRequested -= HandleGraphicsStep;
        destroyed.VolumeChanged -= HandleVolumeChanged;
        destroyed.Controls.CameraSpeedChanged -= HandleTacticalCameraSpeedChanged;
        destroyed.Controls.CameraInversionRequested -= HandleTacticalCameraInversionRequested;
        destroyed.Destroyed -= HandleViewDestroyed;
        if (ReferenceEquals(destroyed, _view))
            ReleaseWindow();
    }

    /// <summary>
    /// Gets the game currently owned by the application runtime.
    /// </summary>
    /// <returns>The active game, or null from the Main Menu.</returns>
    private GameRoot GetActiveGame()
    {
        return _bootstrap.GetGameSessionManager()?.GetActiveGame();
    }

    /// <summary>
    /// Checks whether Options is running over an active game.
    /// </summary>
    /// <returns>True when saving and in-game navigation are available.</returns>
    private bool HasActiveGame()
    {
        return GetActiveGame() != null;
    }

    /// <summary>
    /// Checks whether the active game is at a stable save boundary.
    /// </summary>
    /// <returns>True when the runtime can accept a save request.</returns>
    private bool CanSaveGame()
    {
        return _allowSaveLoad && _bootstrap.GetGameSessionManager()?.CanRequestSave == true;
    }

    /// <summary>
    /// Captures the local speed preference, requests a pause, and switches input to the menu context.
    /// </summary>
    private void PauseGame()
    {
        GameManager gameManager = _bootstrap.GetGameSessionManager()?.GetActiveGameManager();
        if (gameManager == null || _pausedGame != null)
            return;

        _bootstrap.GetInputController()?.PushContext(InputContext.Menu);
        _speedBeforeOptions = gameManager.GetPlayerRequestedGameSpeed();
        _pausedGame = GetActiveGame();
        gameManager.SetGameSpeed(TickSpeed.Paused);
    }

    /// <summary>
    /// Restores the local speed preference and input state captured when Options opened.
    /// </summary>
    private void ResumeGame()
    {
        if (_pausedGame == null)
            return;

        _bootstrap.GetInputController()?.PopContext();
        // A coordinated load can replace the game while retaining its GameManager.
        bool sameGame = ReferenceEquals(_pausedGame, GetActiveGame());
        _pausedGame = null;
        if (sameGame)
            _bootstrap
                .GetGameSessionManager()
                .GetActiveGameManager()
                ?.SetGameSpeed(_speedBeforeOptions);
    }

    /// <summary>
    /// Leaves the active game for the Main Menu scene.
    /// </summary>
    private void ReturnToMainMenu()
    {
        _bootstrap.GetGameSessionManager()?.EndGame();
        _bootstrap.LoadScene("MainMenu");
    }

    /// <summary>
    /// Returns the size of the Options menu prefab.
    /// </summary>
    /// <returns>The Options menu size.</returns>
    private Vector2Int GetPrefabSize()
    {
        RectTransform rect = (RectTransform)_prefab.transform;
        return new Vector2Int(
            Mathf.RoundToInt(rect.sizeDelta.x),
            Mathf.RoundToInt(rect.sizeDelta.y)
        );
    }

    /// <summary>
    /// Checks that the Options menu has not been disposed.
    /// </summary>
    private void EnsureUsable()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(OptionsMenuController));
    }
}
