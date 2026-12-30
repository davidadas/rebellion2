using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using UnityEngine;

/// <summary>
/// Performs strategy-window actions requested by the battle-alert feature.
/// </summary>
public interface IBattleAlertWindowActions
{
    /// <summary>
    /// Opens the fleet pane for a completed battle's planet.
    /// </summary>
    /// <param name="planet">The battle planet.</param>
    /// <param name="sourceX">The source window's horizontal coordinate.</param>
    /// <param name="sourceY">The source window's vertical coordinate.</param>
    void OpenBattleResultFleet(Planet planet, int sourceX, int sourceY);

    /// <summary>
    /// Opens the sector window for a completed battle.
    /// </summary>
    /// <param name="sector">The battle's planetary sector.</param>
    /// <param name="sourceX">The source window's horizontal coordinate.</param>
    /// <param name="sourceY">The source window's vertical coordinate.</param>
    void OpenBattleResultSector(PlanetSector sector, int sourceX, int sourceY);

    /// <summary>
    /// Rebuilds the visible strategy snapshot after combat changes game state.
    /// </summary>
    void RebuildBattleSnapshot();
}

/// <summary>
/// Owns battle-alert lifecycle, per-window state, combat commands, audio sequencing, and navigation.
/// </summary>
public sealed class BattleAlertWindowController
{
    private readonly Action<UIWindow> closeWindow;
    private readonly Func<bool> hasPendingCombat;
    private readonly Func<PendingCombatResult> getPendingCombat;
    private readonly Func<string, Planet> findVisiblePlanet;
    private readonly Func<Task<SpaceCombatCompletedResult>> resolveRetreat;
    private readonly Func<Task<SpaceCombatCompletedResult>> autoResolve;
    private readonly Dictionary<BattleAlertWindowView, BattleAlertChoice> pendingChoices = new();
    private readonly Queue<SpaceCombatCompletedResult> completedCombats =
        new Queue<SpaceCombatCompletedResult>();
    private readonly ConditionalWeakTable<SpaceCombatCompletedResult, object> observedCombats =
        new ConditionalWeakTable<SpaceCombatCompletedResult, object>();
    private readonly Func<UIContext> getUIContext;
    private readonly Func<Vector2Int> getWindowPosition;
    private readonly Action markDirty;
    private readonly Func<(bool Enabled, string UnavailableReason)> getTakeCommandAvailability;
    private readonly Func<bool> canSubmitResponse;
    private readonly Func<BattleAlertWindowView, Task> takeCommand;
    private readonly Action<string> playSfx;
    private readonly Action<string> playTrack;
    private readonly Action stopMusic;
    private readonly BattleAlertWindowProjector projector = new BattleAlertWindowProjector();
    private readonly Dictionary<BattleAlertWindowView, BattleAlertWindowSession> sessions =
        new Dictionary<BattleAlertWindowView, BattleAlertWindowSession>();
    private readonly StrategyWindowLayerView windowLayer;
    private readonly UIWindowManager windowManager;
    private IBattleAlertWindowActions actions;
    private bool responseAvailable;

    /// <summary>
    /// Creates a battle-alert controller from explicit combat operations.
    /// </summary>
    /// <param name="hasPendingCombat">Reports whether an encounter is awaiting resolution.</param>
    /// <param name="getPendingCombat">Builds the current encounter's presentation snapshot.</param>
    /// <param name="resolveRetreat">Resolves a player retreat.</param>
    /// <param name="autoResolve">Automatically resolves the pending encounter.</param>
    /// <param name="getUIContext">Returns the current strategy UI context.</param>
    /// <param name="findVisiblePlanet">Finds a planet in the current faction-visible snapshot.</param>
    /// <param name="playSfx">Plays a strategy sound-effect path.</param>
    /// <param name="playTrack">Plays a music-track path.</param>
    /// <param name="stopMusic">Stops the current music track.</param>
    /// <param name="windowLayer">Provides the authored battle-alert prefab and modal layer.</param>
    /// <param name="windowManager">Owns strategy-window creation and registration.</param>
    /// <param name="getWindowPosition">Returns the authored battle-alert placement.</param>
    /// <param name="closeWindow">Closes a registered strategy window.</param>
    /// <param name="markDirty">Invalidates strategy presentation after window changes.</param>
    /// <param name="getTakeCommandAvailability">Gets whether Take Command accepts input and why artwork may prevent it.</param>
    /// <param name="takeCommand">Opens the interactive encounter.</param>
    /// <param name="canSubmitResponse">Gets whether the current session can submit a battle response.</param>
    internal BattleAlertWindowController(
        Func<bool> hasPendingCombat,
        Func<PendingCombatResult> getPendingCombat,
        Func<Task<SpaceCombatCompletedResult>> resolveRetreat,
        Func<Task<SpaceCombatCompletedResult>> autoResolve,
        Func<UIContext> getUIContext,
        Func<string, Planet> findVisiblePlanet,
        Action<string> playSfx,
        Action<string> playTrack,
        Action stopMusic,
        StrategyWindowLayerView windowLayer,
        UIWindowManager windowManager,
        Func<Vector2Int> getWindowPosition,
        Action<UIWindow> closeWindow,
        Action markDirty,
        Func<(bool Enabled, string UnavailableReason)> getTakeCommandAvailability = null,
        Func<BattleAlertWindowView, Task> takeCommand = null,
        Func<bool> canSubmitResponse = null
    )
    {
        this.hasPendingCombat =
            hasPendingCombat ?? throw new ArgumentNullException(nameof(hasPendingCombat));
        this.getPendingCombat =
            getPendingCombat ?? throw new ArgumentNullException(nameof(getPendingCombat));
        this.resolveRetreat =
            resolveRetreat ?? throw new ArgumentNullException(nameof(resolveRetreat));
        this.autoResolve = autoResolve ?? throw new ArgumentNullException(nameof(autoResolve));
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
        this.findVisiblePlanet =
            findVisiblePlanet ?? throw new ArgumentNullException(nameof(findVisiblePlanet));
        this.playSfx = playSfx ?? throw new ArgumentNullException(nameof(playSfx));
        this.playTrack = playTrack ?? throw new ArgumentNullException(nameof(playTrack));
        this.stopMusic = stopMusic ?? throw new ArgumentNullException(nameof(stopMusic));
        this.windowLayer = windowLayer ?? throw new ArgumentNullException(nameof(windowLayer));
        this.windowManager =
            windowManager ?? throw new ArgumentNullException(nameof(windowManager));
        this.getWindowPosition =
            getWindowPosition ?? throw new ArgumentNullException(nameof(getWindowPosition));
        this.closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        this.markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
        this.getTakeCommandAvailability = getTakeCommandAvailability ?? (() => (false, null));
        this.takeCommand = takeCommand;
        this.canSubmitResponse = canSubmitResponse ?? (() => true);
    }

    /// <summary>
    /// Connects the controller to strategy-window actions.
    /// </summary>
    /// <param name="actions">The feature-specific battle-alert actions.</param>
    public void Initialize(IBattleAlertWindowActions actions)
    {
        this.actions = actions ?? throw new ArgumentNullException(nameof(actions));
    }

    /// <summary>
    /// Discards outcomes queued by the game being replaced.
    /// </summary>
    public void ResetSession()
    {
        completedCombats.Clear();
    }

    /// <summary>
    /// Subscribes the controller to a battle-alert view exactly once.
    /// </summary>
    /// <param name="view">The battle-alert view to bind.</param>
    public void BindWindow(BattleAlertWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));

        EnsureInitialized();
        if (sessions.ContainsKey(view))
            return;

        UIWindow window = view.GetComponent<UIWindow>();
        if (window == null)
            throw new MissingReferenceException($"{view.name} is missing UIWindow.");

        BattleAlertWindowSession session = new BattleAlertWindowSession(window);
        session.ReconcileMode(GetWindowMode(hasPendingCombat(), null));
        sessions.Add(view, session);
        view.ChoiceRequested += HandleChoiceRequested;
        view.CloseRequested += HandleCloseRequested;
        view.ControlPressed += HandleControlPressed;
        view.Destroyed += HandleViewDestroyed;
        view.OpenFleetRequested += HandleOpenFleetRequested;
        view.OpenSectorRequested += HandleOpenSectorRequested;
        view.PrimaryPanelRequested += HandlePrimaryPanelRequested;
        view.ResultCategoryRequested += HandleResultCategoryRequested;
    }

    /// <summary>
    /// Projects and renders one battle-alert window.
    /// </summary>
    /// <param name="view">The destination battle-alert view.</param>
    /// <param name="window">The window shell supplying position.</param>
    public void RenderWindow(BattleAlertWindowView view, UIWindow window)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (window == null)
            throw new ArgumentNullException(nameof(window));

        view.ApplyLayout(GetBattleTheme()?.Layout);
        view.Render(CreateRenderData(view, GetPlayerFactionID(), window.X, window.Y));
    }

    /// <summary>
    /// Renders every registered battle-alert window.
    /// </summary>
    public void RenderWindows()
    {
        foreach (UIWindow window in windowManager.Windows)
        {
            if (windowManager.TryGetWindowView(window, out BattleAlertWindowView view))
                RenderWindow(view, window);
        }
    }

    /// <summary>
    /// Reconciles battle-alert window lifecycle with the current pending encounter.
    /// </summary>
    /// <returns>True when a battle-alert window opened, closed, or changed to a completed result.</returns>
    public bool SyncPendingCombatWindow()
    {
        EnsureInitialized();
        BattleAlertWindowView existing = FindWindow();

        if (TryPresentCompletedCombat(existing))
            return true;

        bool hasPending = hasPendingCombat();
        if (!hasPending)
        {
            if (existing == null)
                return false;

            BattleAlertWindowSession session = GetSession(existing);
            if (session.Result != null || pendingChoices.ContainsKey(existing))
                return false;

            CloseWindow(existing);
            return true;
        }

        if (existing != null)
        {
            BattleAlertWindowSession session = GetSession(existing);
            session.ReconcileMode(GetWindowMode(hasPending, session.Result));
            bool available = canSubmitResponse();
            if (session.Mode == BattleAlertWindowMode.Pending && responseAvailable != available)
            {
                responseAvailable = available;
                markDirty();
            }
            return false;
        }

        responseAvailable = canSubmitResponse();
        BattleAlertWindowView opened = OpenWindow();
        if (opened == null)
            return false;

        PlayPendingMusic();
        return true;
    }

    /// <summary>
    /// Presents local combat outcomes released by the shared simulation result pipeline.
    /// Repeated delivery of the same result cannot reopen a dismissed result or replay its audio.
    /// </summary>
    /// <param name="results">The settled domain results, without processing any reactions again.</param>
    public void PresentResolvedResults(IReadOnlyList<GameResult> results)
    {
        if (results == null)
            throw new ArgumentNullException(nameof(results));
        EnsureInitialized();
        string playerFactionID = null;
        bool queued = false;
        foreach (GameResult result in results)
        {
            if (result is not SpaceCombatCompletedResult combat)
                continue;
            playerFactionID ??= GetPlayerFactionID();
            if (
                combat.GetSideForOwner(playerFactionID) == null
                || observedCombats.TryGetValue(combat, out _)
            )
                continue;

            observedCombats.Add(combat, new object());
            completedCombats.Enqueue(combat);
            queued = true;
        }

        if (queued)
            TryPresentCompletedCombat(FindWindow());
    }

    /// <summary>
    /// Displays the next completed encounter without replacing an open result or an unresolved decision.
    /// </summary>
    /// <param name="view">The current battle-alert view, when open.</param>
    /// <returns>True when a queued outcome became visible.</returns>
    private bool TryPresentCompletedCombat(BattleAlertWindowView view)
    {
        if (
            completedCombats.Count == 0
            || view != null && GetSession(view).Result != null
            || hasPendingCombat()
        )
            return false;

        view ??= OpenWindow();
        if (view == null)
            return false;

        SpaceCombatCompletedResult result = completedCombats.Dequeue();
        PresentCombatResult(view, result);
        return true;
    }

    /// <summary>
    /// Projects one settled encounter and its participant-specific audio through the shared result window.
    /// </summary>
    /// <param name="view">The result window to update.</param>
    /// <param name="result">The settled encounter.</param>
    private void PresentCombatResult(BattleAlertWindowView view, SpaceCombatCompletedResult result)
    {
        BattleResultPresentation presentation = BattleResultPresentation.Create(result);
        SetCombatResult(view, presentation);
        if (
            result.ManualRetreatingFactionID == GetPlayerFactionID()
            || result.AttackerOutcome == SpaceCombatCompletedResult.SideOutcome.Withdrawn
                && result.DefenderOutcome == SpaceCombatCompletedResult.SideOutcome.Withdrawn
        )
            stopMusic();
        else
            PlayResultAudio(presentation);
        actions.RebuildBattleSnapshot();
        markDirty();
    }

    /// <summary>
    /// Opens a completed combat result in the shared battle-result window.
    /// </summary>
    /// <param name="result">The completed combat result.</param>
    internal void OpenResult(GameResult result)
    {
        BattleResultPresentation presentation = BattleResultPresentation.Create(result);

        EnsureInitialized();
        BattleAlertWindowView view = FindWindow() ?? OpenWindow();
        if (view == null)
            return;

        SetCombatResult(view, presentation);
        PlayResultAudio(presentation);
        markDirty();
    }

    /// <summary>
    /// Opens a durable combat report.
    /// </summary>
    /// <param name="report">The durable report to display.</param>
    /// <param name="closeContinuation">The action to invoke after the report is explicitly closed.</param>
    internal void OpenReport(CombatReport report, Action closeContinuation = null)
    {
        BattleResultPresentation presentation = BattleResultPresentation.Create(report);

        EnsureInitialized();
        BattleAlertWindowView view = FindWindow() ?? OpenWindow();
        if (view == null)
            return;

        SetCombatResult(view, presentation, closeContinuation);
        PlayResultAudio(presentation);
        markDirty();
    }

    /// <summary>
    /// Finds the registered battle-alert view.
    /// </summary>
    /// <returns>The open battle-alert view, or null when none is registered.</returns>
    internal BattleAlertWindowView FindWindow()
    {
        foreach (UIWindow window in windowManager.Windows)
        {
            if (windowManager.TryGetWindowView(window, out BattleAlertWindowView view))
                return view;
        }

        return null;
    }

    /// <summary>
    /// Returns whether a bound view owns a completed combat result.
    /// </summary>
    /// <param name="view">The battle-alert view to inspect.</param>
    /// <returns>True when the view owns a completed result.</returns>
    internal bool HasCombatResult(BattleAlertWindowView view)
    {
        return !ReferenceEquals(view, null)
            && sessions.TryGetValue(view, out BattleAlertWindowSession session)
            && session.Result != null;
    }

    /// <summary>
    /// Routes a window-shell close request through the owning battle-alert session.
    /// </summary>
    /// <param name="window">The window requested for closure.</param>
    /// <returns>True when the window belongs to this controller.</returns>
    internal bool TryCloseWindow(UIWindow window)
    {
        if (
            window == null
            || !windowManager.TryGetWindowView(window, out BattleAlertWindowView view)
        )
            return false;

        HandleCloseRequested(view);
        return true;
    }

    /// <summary>
    /// Creates immutable presentation for one bound battle-alert view.
    /// </summary>
    /// <param name="view">The view whose controller-owned session is projected.</param>
    /// <param name="playerFactionId">The current player faction identifier.</param>
    /// <param name="x">The source-space horizontal window position.</param>
    /// <param name="y">The source-space vertical window position.</param>
    /// <returns>The complete battle-alert presentation.</returns>
    internal BattleAlertWindowRenderData CreateRenderData(
        BattleAlertWindowView view,
        string playerFactionId,
        int x,
        int y
    )
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));

        BattleAlertWindowSession session = GetSession(view);
        if (string.IsNullOrEmpty(playerFactionId))
            playerFactionId = GetPlayerFactionID();

        PendingCombatResult pending = getPendingCombat();
        Planet pendingPlanet = pending == null ? null : findVisiblePlanet(pending.PlanetInstanceID);
        var (takeCommandEnabled, unavailableReason) =
            pending != null && session.Result == null
                ? getTakeCommandAvailability()
                : (false, null);

        return projector.Project(
            session.Mode,
            session.PendingPanel,
            session.ResultPanel,
            session.ResultCategory,
            pending,
            session.Result,
            playerFactionId,
            x,
            y,
            getUIContext(),
            pendingPlanet,
            takeCommandEnabled,
            !pendingChoices.ContainsKey(view) && canSubmitResponse(),
            unavailableReason
        );
    }

    /// <summary>
    /// Handles a semantic battle choice from a bound view.
    /// </summary>
    /// <param name="view">The requesting battle-alert view.</param>
    /// <param name="choice">The requested combat choice.</param>
    private async void HandleChoiceRequested(BattleAlertWindowView view, BattleAlertChoice choice)
    {
        if (
            !sessions.TryGetValue(view, out BattleAlertWindowSession session)
            || session.Mode != BattleAlertWindowMode.Pending
            || !canSubmitResponse()
            || !pendingChoices.TryAdd(view, choice)
        )
            return;

        bool awaitingResponse = false;
        try
        {
            Task response = choice switch
            {
                BattleAlertChoice.TakeCommand when getTakeCommandAvailability().Enabled =>
                    takeCommand?.Invoke(view) ?? Task.CompletedTask,
                BattleAlertChoice.Retreat => resolveRetreat(),
                BattleAlertChoice.AutoResolve => autoResolve(),
                _ => Task.CompletedTask,
            };
            awaitingResponse = !response.IsCompleted;
            if (awaitingResponse)
            {
                RenderWindow(view, session.Window);
                markDirty();
            }
            await response;
        }
        finally
        {
            bool removed = pendingChoices.Remove(view);
            if (awaitingResponse && removed && session.Result == null)
            {
                if (view != null && sessions.ContainsKey(view))
                    RenderWindow(view, session.Window);
                markDirty();
            }
        }
    }

    /// <summary>
    /// Offers a recovery choice while the same battle is pending.
    /// </summary>
    /// <param name="view">The alert that opened the battle.</param>
    /// <param name="message">The player-facing failure reason.</param>
    internal void ShowTacticalLaunchFailure(BattleAlertWindowView view, string message)
    {
        if (
            view == null
            || !sessions.TryGetValue(view, out BattleAlertWindowSession session)
            || session.Mode != BattleAlertWindowMode.Pending
            || session.TacticalLaunchDialog != null
            || !hasPendingCombat()
        )
            return;

        ActionDialogView prefab = windowLayer.TacticalLaunchDialogPrefab;
        Vector2Int size = windowLayer.GetWindowSize(prefab);
        session.TacticalLaunchDialog = windowManager.CreateWindow(
            prefab,
            windowLayer.GetWindowParent(true),
            "TacticalLaunchDialog",
            session.Window.X + (session.Window.Width - size.x) / 2,
            session.Window.Y + (session.Window.Height - size.y) / 2,
            size,
            modal: true,
            canFocus: true,
            canMove: false,
            behind: false,
            out ActionDialogView dialog
        );
        dialog.Dismissed += () => CloseTacticalLaunchDialog(session);
        dialog.Show(
            message + " You can still simulate this battle.",
            "Run Simulation",
            () => HandleChoiceRequested(view, BattleAlertChoice.AutoResolve),
            cancelText: "Back to Battle",
            focusCancel: true,
            plainText: true
        );
        markDirty();
    }

    /// <summary>
    /// Releases the recovery dialog with the battle alert that owns it.
    /// </summary>
    /// <param name="session">The pending battle's view session.</param>
    private void CloseTacticalLaunchDialog(BattleAlertWindowSession session)
    {
        UIWindow dialog = session.TacticalLaunchDialog;
        session.TacticalLaunchDialog = null;
        if (dialog != null)
            closeWindow(dialog);
    }

    /// <summary>
    /// Returns from interactive combat without repeating a result already released by the shared pipeline.
    /// </summary>
    /// <param name="view">The originating battle alert.</param>
    /// <param name="result">The committed battle result.</param>
    internal void ShowTacticalResult(BattleAlertWindowView view, SpaceCombatCompletedResult result)
    {
        if (observedCombats.TryGetValue(result, out _))
            return;
        if (view == null || !sessions.ContainsKey(view))
            view = FindWindow() ?? OpenWindow();
        if (view == null)
            return;
        observedCombats.Add(result, new object());
        PresentCombatResult(view, result);
    }

    /// <summary>
    /// Closes the requesting battle-alert window.
    /// </summary>
    /// <param name="view">The requesting battle-alert view.</param>
    private void HandleCloseRequested(BattleAlertWindowView view)
    {
        if (!sessions.TryGetValue(view, out BattleAlertWindowSession session))
            return;

        if (
            session.Mode == BattleAlertWindowMode.Pending
            && pendingChoices.TryGetValue(view, out BattleAlertChoice pendingChoice)
            && pendingChoice == BattleAlertChoice.TakeCommand
        )
            return;

        Action closeContinuation = session.TakeCloseContinuation();
        CloseWindow(view);
        closeContinuation?.Invoke();
    }

    /// <summary>
    /// Closes one bound battle-alert window through the screen lifecycle.
    /// </summary>
    /// <param name="view">The battle-alert view to close.</param>
    private void CloseWindow(BattleAlertWindowView view)
    {
        if (view != null && sessions.TryGetValue(view, out BattleAlertWindowSession session))
        {
            CloseTacticalLaunchDialog(session);
            closeWindow(session.Window);
        }
    }

    /// <summary>
    /// Plays the shared strategy control sound.
    /// </summary>
    private void HandleControlPressed()
    {
        playSfx(StrategyUISoundPaths.ControlPress);
    }

    /// <summary>
    /// Opens the completed battle's surviving fleet pane before closing the result window.
    /// </summary>
    /// <param name="view">The requesting battle-alert view.</param>
    private void HandleOpenFleetRequested(BattleAlertWindowView view)
    {
        if (TryGetResultSession(view, out BattleAlertWindowSession session))
        {
            string planetInstanceId = session.Result.GetFleetPlanetInstanceID(GetPlayerFactionID());
            Planet planet = string.IsNullOrEmpty(planetInstanceId)
                ? null
                : findVisiblePlanet(planetInstanceId);
            if (planet == null)
            {
                CloseWindow(view);
                return;
            }

            actions.OpenBattleResultFleet(planet, session.Window.X, session.Window.Y);
        }

        CloseWindow(view);
    }

    /// <summary>
    /// Opens the completed battle's sector window before closing the result window.
    /// </summary>
    /// <param name="view">The requesting battle-alert view.</param>
    private void HandleOpenSectorRequested(BattleAlertWindowView view)
    {
        if (TryGetResultSession(view, out BattleAlertWindowSession session))
        {
            Planet planet = findVisiblePlanet(session.Result.PlanetInstanceID);
            if (planet?.GetParent() is not PlanetSector sector)
            {
                CloseWindow(view);
                return;
            }

            actions.OpenBattleResultSector(sector, session.Window.X, session.Window.Y);
        }

        CloseWindow(view);
    }

    /// <summary>
    /// Applies a primary-panel gesture to the mode-specific controller-owned session state.
    /// </summary>
    /// <param name="view">The requesting battle-alert view.</param>
    /// <param name="panel">The requested primary panel.</param>
    private void HandlePrimaryPanelRequested(BattleAlertWindowView view, BattleAlertPanel panel)
    {
        if (!sessions.TryGetValue(view, out BattleAlertWindowSession session))
            return;

        bool selectionChanged = session.Mode switch
        {
            BattleAlertWindowMode.Pending => session.SelectPendingPanel(panel),
            BattleAlertWindowMode.Result => session.SelectResultPanel(
                BattleAlertPanelCatalog.ToResultPanel(panel)
            ),
            _ => false,
        };
        if (selectionChanged)
            markDirty();
    }

    /// <summary>
    /// Applies a result-category gesture to controller-owned session state.
    /// </summary>
    /// <param name="view">The requesting battle-alert view.</param>
    /// <param name="category">The requested completed-result category.</param>
    private void HandleResultCategoryRequested(
        BattleAlertWindowView view,
        BattleResultCategory category
    )
    {
        if (
            sessions.TryGetValue(view, out BattleAlertWindowSession session)
            && session.Mode == BattleAlertWindowMode.Result
            && session.SelectResultCategory(category)
        )
        {
            markDirty();
        }
    }

    /// <summary>
    /// Unsubscribes a destroyed view and releases its feature state.
    /// </summary>
    /// <param name="view">The destroyed battle-alert view.</param>
    private void HandleViewDestroyed(BattleAlertWindowView view)
    {
        if (ReferenceEquals(view, null) || !sessions.ContainsKey(view))
            return;

        view.ChoiceRequested -= HandleChoiceRequested;
        view.CloseRequested -= HandleCloseRequested;
        view.ControlPressed -= HandleControlPressed;
        view.Destroyed -= HandleViewDestroyed;
        view.OpenFleetRequested -= HandleOpenFleetRequested;
        view.OpenSectorRequested -= HandleOpenSectorRequested;
        view.PrimaryPanelRequested -= HandlePrimaryPanelRequested;
        view.ResultCategoryRequested -= HandleResultCategoryRequested;
        sessions.Remove(view);
    }

    /// <summary>
    /// Stores a completed result and resets the controller-owned result selection.
    /// </summary>
    /// <param name="view">The result view.</param>
    /// <param name="result">The completed combat result.</param>
    /// <param name="closeContinuation">The action to invoke after an explicit close.</param>
    private void SetCombatResult(
        BattleAlertWindowView view,
        BattleResultPresentation result,
        Action closeContinuation = null
    )
    {
        BattleAlertWindowSession session = sessions[view];
        CloseTacticalLaunchDialog(session);
        session.Complete(result, closeContinuation);
    }

    /// <summary>
    /// Creates and registers a battle-alert window at its authored placement.
    /// </summary>
    /// <returns>The created battle-alert view.</returns>
    private BattleAlertWindowView OpenWindow()
    {
        Vector2Int position = getWindowPosition();
        windowManager.CreateWindow(
            windowLayer.BattleAlertWindowPrefab,
            windowLayer.GetWindowParent(true),
            "BattleAlertWindow",
            position.x,
            position.y,
            windowLayer.GetWindowSize(windowLayer.BattleAlertWindowPrefab),
            true,
            true,
            false,
            false,
            out BattleAlertWindowView view
        );
        if (view != null)
            BindWindow(view);
        markDirty();
        return view;
    }

    /// <summary>
    /// Returns the controller-owned session for an attached battle-alert view.
    /// </summary>
    /// <param name="view">The attached battle-alert view.</param>
    /// <returns>The session owned by the view.</returns>
    private BattleAlertWindowSession GetSession(BattleAlertWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (sessions.TryGetValue(view, out BattleAlertWindowSession session))
            return session;

        throw new InvalidOperationException($"{view.name} is not bound to this controller.");
    }

    /// <summary>
    /// Returns the session that owns a completed result for a bound view.
    /// </summary>
    /// <param name="view">The battle-alert view to inspect.</param>
    /// <param name="session">The session with a stored completed combat result.</param>
    /// <returns>True when a completed result is stored.</returns>
    private bool TryGetResultSession(
        BattleAlertWindowView view,
        out BattleAlertWindowSession session
    )
    {
        if (
            !ReferenceEquals(view, null)
            && sessions.TryGetValue(view, out session)
            && session.Result != null
        )
            return true;

        session = null;
        return false;
    }

    /// <summary>
    /// Returns the presentation mode represented by the current combat state.
    /// </summary>
    /// <param name="hasPending">Whether an encounter is awaiting resolution.</param>
    /// <param name="result">The completed result owned by the window.</param>
    /// <returns>The mode that should be presented.</returns>
    private static BattleAlertWindowMode GetWindowMode(
        bool hasPending,
        BattleResultPresentation result
    )
    {
        if (result != null)
            return BattleAlertWindowMode.Result;

        return hasPending ? BattleAlertWindowMode.Pending : BattleAlertWindowMode.Hidden;
    }

    /// <summary>
    /// Plays configured pending-battle music without restarting the current track first.
    /// </summary>
    private void PlayPendingMusic()
    {
        PlayMusicTrack(GetBattleTheme()?.BattleMusicPath, false);
    }

    /// <summary>
    /// Plays configured completed-result audio.
    /// </summary>
    /// <param name="result">The completed combat result.</param>
    private void PlayResultAudio(BattleResultPresentation result)
    {
        BattleAlertWindowTheme theme = GetBattleTheme();
        PlayMusicTrack(result.GetMusicPath(theme, GetPlayerFactionID()), true);
        if (!string.IsNullOrWhiteSpace(result.SoundEffectPath))
            playSfx(result.SoundEffectPath);
    }

    /// <summary>
    /// Plays a configured music track with optional restart behavior.
    /// </summary>
    /// <param name="musicPath">The music track path.</param>
    /// <param name="restart">Whether to stop current music before playback.</param>
    private void PlayMusicTrack(string musicPath, bool restart)
    {
        if (string.IsNullOrWhiteSpace(musicPath))
            return;

        if (restart)
            stopMusic();
        playTrack(musicPath);
    }

    /// <summary>
    /// Returns the current battle-alert theme.
    /// </summary>
    /// <returns>The current battle-alert theme, or null when no UI context is active.</returns>
    private BattleAlertWindowTheme GetBattleTheme()
    {
        return getUIContext()?.GetPlayerFactionTheme()?.StrategyWindows?.BattleAlert;
    }

    /// <summary>
    /// Returns the faction controlled by the human participant.
    /// </summary>
    /// <returns>The current player faction identifier.</returns>
    private string GetPlayerFactionID()
    {
        return getUIContext()?.GetPlayerFactionInstanceID();
    }

    /// <summary>
    /// Verifies strategy window actions were connected before controller use.
    /// </summary>
    private void EnsureInitialized()
    {
        if (actions == null)
            throw new InvalidOperationException(
                "BattleAlertWindowController.Initialize must be called first."
            );
    }

    /// <summary>
    /// Owns mutable presentation state for one battle-alert window instance.
    /// </summary>
    private sealed class BattleAlertWindowSession
    {
        private Action closeContinuation;

        internal BattleAlertWindowMode Mode { get; private set; } = BattleAlertWindowMode.Hidden;

        internal BattleAlertPanel PendingPanel { get; private set; } = BattleAlertPanel.Summary;

        internal BattleResultCategory ResultCategory { get; private set; } =
            BattleResultCategoryCatalog.Ordered[0];

        internal BattleResultPanel ResultPanel { get; private set; } = BattleResultPanel.Summary;

        internal BattleResultPresentation Result { get; private set; }

        internal UIWindow TacticalLaunchDialog { get; set; }

        internal UIWindow Window { get; }

        /// <summary>
        /// Creates one battle-alert window session.
        /// </summary>
        /// <param name="window">The owning battle-alert window.</param>
        public BattleAlertWindowSession(UIWindow window)
        {
            Window = window ?? throw new ArgumentNullException(nameof(window));
        }

        /// <summary>
        /// Stores a completed combat result and restores default result selections.
        /// </summary>
        /// <param name="result">The completed combat result.</param>
        /// <param name="closeContinuation">The action to invoke after an explicit close.</param>
        internal void Complete(BattleResultPresentation result, Action closeContinuation = null)
        {
            Result = result ?? throw new ArgumentNullException(nameof(result));
            this.closeContinuation = closeContinuation;
            ReconcileMode(BattleAlertWindowMode.Result);
            ResultCategory = result.DefaultCategory;
        }

        /// <summary>
        /// Takes the explicit-close continuation so it can run at most once.
        /// </summary>
        /// <returns>The stored continuation, or null when none was assigned.</returns>
        internal Action TakeCloseContinuation()
        {
            Action continuation = closeContinuation;
            closeContinuation = null;
            return continuation;
        }

        /// <summary>
        /// Reconciles the mode and restores default selections after a mode transition.
        /// </summary>
        /// <param name="nextMode">The mode that will be presented.</param>
        internal void ReconcileMode(BattleAlertWindowMode nextMode)
        {
            if (Mode == nextMode)
                return;

            Mode = nextMode;
            PendingPanel = BattleAlertPanel.Summary;
            ResultPanel = BattleResultPanel.Summary;
            ResultCategory = BattleResultCategoryCatalog.Ordered[0];
        }

        /// <summary>
        /// Selects a pending-combat panel.
        /// </summary>
        /// <param name="panel">The pending-combat panel to select.</param>
        /// <returns>True when the selection changed.</returns>
        internal bool SelectPendingPanel(BattleAlertPanel panel)
        {
            if (PendingPanel == panel)
                return false;

            PendingPanel = panel;
            return true;
        }

        /// <summary>
        /// Selects a completed-result category.
        /// </summary>
        /// <param name="category">The completed-result category to select.</param>
        /// <returns>True when the selection changed.</returns>
        internal bool SelectResultCategory(BattleResultCategory category)
        {
            if (
                ResultCategory == category
                || !BattleResultCategoryCatalog.GetForResult(Result).Contains(category)
            )
                return false;

            ResultCategory = category;
            return true;
        }

        /// <summary>
        /// Selects a completed-result panel.
        /// </summary>
        /// <param name="panel">The completed-result panel to select.</param>
        /// <returns>True when the selection changed.</returns>
        internal bool SelectResultPanel(BattleResultPanel panel)
        {
            if (ResultPanel == panel)
                return false;

            ResultPanel = panel;
            return true;
        }
    }
}
