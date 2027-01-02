using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;

/// <summary>
/// Owns confirmation sessions, presentation projection, audio, and semantic choice routing.
/// </summary>
public sealed class ConfirmDialogWindowController
{
    private static string MoveTransitLabel => GameText.Label("Transit Time in Days");
    private static string RetirePrompt => GameText.Label("Retire these personnel?");
    private static string ScrappedChildPrefix => GameText.Label("  Also scrapped: ");
    private static string ScrapPrompt => GameText.Label("Scrap these units?");
    private static string MissionAbortPrompt =>
        GameText.Label("Are you sure you want to abort this mission?");
    private static string StopConstructionPrompt =>
        GameText.Get(
            "Strategy.StopConstruction",
            "Are you sure you want to stop construction of the following?"
        );

    private readonly HashSet<ConfirmDialogWindowView> boundViews =
        new HashSet<ConfirmDialogWindowView>();
    private readonly HashSet<ConfirmDialogWindowView> pendingChoices =
        new HashSet<ConfirmDialogWindowView>();
    private readonly Action<UIWindow> closeWindow;
    private readonly Func<Vector2Int> getWindowPosition;
    private readonly Func<UIContext> getUIContext;
    private readonly Action markDirty;
    private readonly Action<string> playSfx;
    private readonly Dictionary<ConfirmDialogWindowView, ConfirmDialogSession> sessions =
        new Dictionary<ConfirmDialogWindowView, ConfirmDialogSession>();
    private readonly StrategyWindowLayerView windowLayer;
    private readonly UIWindowManager windowManager;

    /// <summary>
    /// Creates the confirmation feature controller.
    /// </summary>
    /// <param name="getUIContext">Returns the current strategy presentation context.</param>
    /// <param name="playSfx">Plays a configured strategy sound path.</param>
    /// <param name="windowLayer">Provides the authored confirmation prefab and modal layer.</param>
    /// <param name="windowManager">Owns strategy-window creation and registration.</param>
    /// <param name="getWindowPosition">Returns the authored confirmation placement.</param>
    /// <param name="closeWindow">Closes a registered strategy window.</param>
    /// <param name="markDirty">Invalidates strategy presentation after window changes.</param>
    public ConfirmDialogWindowController(
        Func<UIContext> getUIContext,
        Action<string> playSfx,
        StrategyWindowLayerView windowLayer,
        UIWindowManager windowManager,
        Func<Vector2Int> getWindowPosition,
        Action<UIWindow> closeWindow,
        Action markDirty
    )
    {
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
        this.playSfx = playSfx ?? throw new ArgumentNullException(nameof(playSfx));
        this.windowLayer = windowLayer ?? throw new ArgumentNullException(nameof(windowLayer));
        this.windowManager =
            windowManager ?? throw new ArgumentNullException(nameof(windowManager));
        this.getWindowPosition =
            getWindowPosition ?? throw new ArgumentNullException(nameof(getWindowPosition));
        this.closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        this.markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
    }

    /// <summary>
    /// Subscribes the controller to one confirmation view exactly once.
    /// </summary>
    /// <param name="view">The confirmation view to bind.</param>
    public void BindWindow(ConfirmDialogWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (!boundViews.Add(view))
            return;

        view.ChoiceRequested += HandleChoiceRequested;
        view.Destroyed += HandleViewDestroyed;
    }

    /// <summary>
    /// Opens scrap confirmation for a resolved non-empty selection.
    /// </summary>
    /// <param name="sourceItems">The units selected for scrapping.</param>
    /// <param name="confirmedAction">Completes with true only when the confirmed operation was accepted.</param>
    public void OpenScrap(IReadOnlyList<ISceneNode> sourceItems, Func<Task<bool>> confirmedAction)
    {
        Open(sourceItems, ConfirmDialogKind.Scrap, -1, confirmedAction);
    }

    /// <summary>
    /// Opens stop-construction confirmation for queued items.
    /// </summary>
    /// <param name="sourceItems">The queued items selected for cancellation.</param>
    /// <param name="confirmedAction">Completes with true only when the confirmed operation was accepted.</param>
    public void OpenStopConstruction(
        IReadOnlyList<ISceneNode> sourceItems,
        Func<Task<bool>> confirmedAction
    )
    {
        Open(sourceItems, ConfirmDialogKind.StopConstruction, -1, confirmedAction);
    }

    /// <summary>
    /// Opens retirement confirmation for a personnel selection.
    /// </summary>
    /// <param name="sourceItems">The personnel selected for retirement.</param>
    /// <param name="confirmedAction">Completes with true only when the confirmed operation was accepted.</param>
    public void OpenRetire(IReadOnlyList<ISceneNode> sourceItems, Func<Task<bool>> confirmedAction)
    {
        Open(sourceItems, ConfirmDialogKind.Retire, -1, confirmedAction);
    }

    /// <summary>
    /// Opens movement confirmation for a unit selection.
    /// </summary>
    /// <param name="sourceItems">The units selected for movement.</param>
    /// <param name="transitTimeInDays">The displayed transit duration.</param>
    /// <param name="confirmedAction">Completes with true only when the confirmed operation was accepted.</param>
    public void OpenMove(
        IReadOnlyList<ISceneNode> sourceItems,
        int transitTimeInDays,
        Func<Task<bool>> confirmedAction
    )
    {
        Open(sourceItems, ConfirmDialogKind.Move, transitTimeInDays, confirmedAction);
    }

    /// <summary>
    /// Opens abort confirmation for an active mission.
    /// </summary>
    /// <param name="mission">The mission being aborted.</param>
    /// <param name="confirmedAction">Completes with true only when the confirmed operation was accepted.</param>
    public void OpenMissionAbort(Mission mission, Func<Task<bool>> confirmedAction)
    {
        OpenMissionAbort(
            mission == null ? Array.Empty<Mission>() : new[] { mission },
            confirmedAction
        );
    }

    /// <summary>
    /// Opens abort confirmation for a complete active mission selection.
    /// </summary>
    /// <param name="missions">The missions being aborted.</param>
    /// <param name="confirmedAction">Completes with true only when the confirmed operation was accepted.</param>
    public void OpenMissionAbort(IReadOnlyList<Mission> missions, Func<Task<bool>> confirmedAction)
    {
        Open(
            missions?.Cast<ISceneNode>().ToArray() ?? Array.Empty<ISceneNode>(),
            ConfirmDialogKind.MissionAbort,
            -1,
            confirmedAction
        );
    }

    /// <summary>
    /// Renders every registered confirmation window.
    /// </summary>
    public void RenderWindows()
    {
        windowManager.ForEachWindow<ConfirmDialogWindowView>(
            (window, view) => RenderWindow(view, window)
        );
    }

    /// <summary>
    /// Creates and initializes one semantic confirmation window.
    /// </summary>
    /// <param name="sourceItems">The selected scene nodes.</param>
    /// <param name="kind">The confirmed action kind.</param>
    /// <param name="transitTimeInDays">The displayed movement duration.</param>
    /// <param name="confirmedAction">Completes with true only when the confirmed operation was accepted.</param>
    private void Open(
        IReadOnlyList<ISceneNode> sourceItems,
        ConfirmDialogKind kind,
        int transitTimeInDays,
        Func<Task<bool>> confirmedAction
    )
    {
        ConfirmDialogWindowView view = CreateWindow(out UIWindow window);
        if (!TryInitializeWindow(view, sourceItems, kind, transitTimeInDays, confirmedAction))
        {
            windowManager.DestroyWindow(window);
            return;
        }

        markDirty();
    }

    /// <summary>
    /// Starts one confirmation session for a non-empty selection.
    /// </summary>
    /// <param name="view">The destination confirmation view.</param>
    /// <param name="sourceItems">The selected scene nodes.</param>
    /// <param name="kind">The confirmed action kind.</param>
    /// <param name="transitTimeInDays">The displayed movement duration.</param>
    /// <param name="confirmedAction">Completes with true only when the confirmed operation was accepted.</param>
    /// <returns>True when a valid session was created.</returns>
    private bool TryInitializeWindow(
        ConfirmDialogWindowView view,
        IReadOnlyList<ISceneNode> sourceItems,
        ConfirmDialogKind kind,
        int transitTimeInDays,
        Func<Task<bool>> confirmedAction
    )
    {
        List<ISceneNode> items = CopyItems(sourceItems);
        UIWindow dialogWindow = view == null ? null : view.GetComponent<UIWindow>();
        if (dialogWindow == null || items.Count == 0 || confirmedAction == null)
            return false;

        SetSession(
            view,
            new ConfirmDialogSession(dialogWindow, kind, items, transitTimeInDays, confirmedAction)
        );
        if (kind != ConfirmDialogKind.Move)
            PlayPromptSound(kind);
        return true;
    }

    /// <summary>
    /// Projects and renders the active session for one confirmation window.
    /// </summary>
    /// <param name="view">The destination confirmation view.</param>
    /// <param name="window">The window shell supplying source-space position.</param>
    public void RenderWindow(ConfirmDialogWindowView view, UIWindow window)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (window == null)
            throw new ArgumentNullException(nameof(window));

        ConfirmDialogSession session = GetSession(view);

        UIContext uiContext = GetUIContext();
        ConfirmDialogTheme theme = uiContext.GetPlayerFactionTheme()?.ConfirmDialogTheme;
        view.Render(
            new ConfirmDialogWindowRenderData(
                window.X,
                window.Y,
                uiContext.GetTexture(theme?.BackgroundImagePath),
                uiContext.GetTexture(GetTitleImagePath(theme, session.Kind)),
                BuildLines(session)
            )
        );
    }

    /// <summary>
    /// Stores one session after binding its destination view.
    /// </summary>
    /// <param name="view">The destination confirmation view.</param>
    /// <param name="session">The session to store.</param>
    private void SetSession(ConfirmDialogWindowView view, ConfirmDialogSession session)
    {
        BindWindow(view);
        sessions[view] = session;
    }

    /// <summary>
    /// Creates one authored confirmation window at its configured placement.
    /// </summary>
    /// <param name="window">Receives the created window shell.</param>
    /// <returns>The created confirmation view.</returns>
    private ConfirmDialogWindowView CreateWindow(out UIWindow window)
    {
        Vector2Int position = getWindowPosition();
        window = windowManager.CreateWindow(
            windowLayer.ConfirmDialogWindowPrefab,
            windowLayer.GetWindowParent(true),
            "ConfirmDialogWindow",
            position.x,
            position.y,
            windowLayer.GetWindowSize(windowLayer.ConfirmDialogWindowPrefab),
            true,
            true,
            false,
            false,
            out ConfirmDialogWindowView view
        );
        return view;
    }

    /// <summary>
    /// Closes a cancellation or an accepted operation while retaining unresolved or rejected choices.
    /// </summary>
    /// <param name="view">The requesting confirmation view.</param>
    /// <param name="confirmed">Whether the user accepted the action.</param>
    private async void HandleChoiceRequested(ConfirmDialogWindowView view, bool confirmed)
    {
        if (
            !sessions.TryGetValue(view, out ConfirmDialogSession session)
            || !pendingChoices.Add(view)
        )
            return;

        bool shouldClose = !confirmed;
        try
        {
            if (confirmed)
                shouldClose = await session.ConfirmedAction();
        }
        finally
        {
            pendingChoices.Remove(view);
            if (
                shouldClose
                && sessions.TryGetValue(view, out ConfirmDialogSession current)
                && ReferenceEquals(current, session)
            )
            {
                sessions.Remove(view);
                closeWindow(session.DialogWindow);
            }
        }
    }

    /// <summary>
    /// Builds the ordered prompt and selection lines for one session.
    /// </summary>
    /// <param name="session">The session to project.</param>
    /// <returns>The ordered dialog lines.</returns>
    private static IReadOnlyList<string> BuildLines(ConfirmDialogSession session)
    {
        List<string> lines = new List<string> { GetPrompt(session) };
        if (session.Kind == ConfirmDialogKind.MissionAbort)
            return lines;

        foreach (ISceneNode item in session.Items)
        {
            lines.Add(item?.LocalizedName() ?? string.Empty);
            if (session.Kind != ConfirmDialogKind.Scrap)
                continue;

            lines.AddRange(
                GetScrappedChildren(item)
                    .Select(child => $"{ScrappedChildPrefix}{child.LocalizedName()}")
            );
        }

        return lines;
    }

    /// <summary>
    /// Returns carried units removed along with a scrapped capital ship.
    /// </summary>
    /// <param name="item">The selected scrap target.</param>
    /// <returns>The carried units that do not survive the scrap operation.</returns>
    private static IEnumerable<ISceneNode> GetScrappedChildren(ISceneNode item)
    {
        if (item is CapitalShip carrier)
        {
            foreach (
                IManufacturable passenger in carrier.GetChildren<IManufacturable>(
                    includeDisabled: true
                )
            )
                if (!passenger.CanDivertFromCarrier())
                    yield return passenger;
        }
        else if (item is Fleet fleet)
        {
            foreach (CapitalShip ship in fleet.GetScrappableShips())
            {
                yield return ship;
                foreach (ISceneNode passenger in GetScrappedChildren(ship))
                    yield return passenger;
            }
        }
    }

    /// <summary>
    /// Gets the first prompt line for one confirmation session.
    /// </summary>
    /// <param name="session">The session to project.</param>
    /// <returns>The prompt line.</returns>
    private static string GetPrompt(ConfirmDialogSession session)
    {
        return session.Kind switch
        {
            ConfirmDialogKind.Scrap => ScrapPrompt,
            ConfirmDialogKind.Retire => RetirePrompt,
            ConfirmDialogKind.StopConstruction => StopConstructionPrompt,
            ConfirmDialogKind.MissionAbort when session.Items.Count > 1 => GameText.Format(
                "Strategy.AbortMissions",
                $"Are you sure you want to abort these {session.Items.Count} missions?"
            ),
            ConfirmDialogKind.MissionAbort => MissionAbortPrompt,
            ConfirmDialogKind.Move when session.TransitTimeInDays >= 0 =>
                $"{MoveTransitLabel} {session.TransitTimeInDays}",
            _ => MoveTransitLabel,
        };
    }

    /// <summary>
    /// Gets the configured title image path for one confirmation kind.
    /// </summary>
    /// <param name="theme">The current confirmation theme.</param>
    /// <param name="kind">The confirmed action kind.</param>
    /// <returns>The configured title image path.</returns>
    private static string GetTitleImagePath(ConfirmDialogTheme theme, ConfirmDialogKind kind)
    {
        return kind switch
        {
            ConfirmDialogKind.Scrap => theme?.ScrapTitleImagePath,
            ConfirmDialogKind.Retire => theme?.RetireTitleImagePath,
            ConfirmDialogKind.StopConstruction => theme?.StopConstructionTitleImagePath,
            ConfirmDialogKind.MissionAbort => theme?.MissionAbortTitleImagePath,
            _ => theme?.MoveTitleImagePath,
        };
    }

    /// <summary>
    /// Plays the configured prompt cue for destructive confirmation sessions.
    /// </summary>
    /// <param name="kind">The confirmation kind whose prompt cue should play.</param>
    private void PlayPromptSound(ConfirmDialogKind kind)
    {
        ConfirmDialogTheme theme = GetUIContext().GetPlayerFactionTheme()?.ConfirmDialogTheme;
        string path = kind switch
        {
            ConfirmDialogKind.StopConstruction => theme?.StopConstructionSoundPath,
            ConfirmDialogKind.MissionAbort => null,
            _ => theme?.ScrapRetireSoundPath,
        };
        if (!string.IsNullOrEmpty(path))
            playSfx(path);
    }

    /// <summary>
    /// Removes subscriptions and session state for a destroyed confirmation view.
    /// </summary>
    /// <param name="view">The destroyed confirmation view.</param>
    private void HandleViewDestroyed(ConfirmDialogWindowView view)
    {
        if (ReferenceEquals(view, null) || !boundViews.Remove(view))
            return;

        view.ChoiceRequested -= HandleChoiceRequested;
        view.Destroyed -= HandleViewDestroyed;
        sessions.Remove(view);
    }

    /// <summary>
    /// Copies the selected scene nodes into stable session storage.
    /// </summary>
    /// <param name="items">The selected scene nodes.</param>
    /// <returns>A stable item list.</returns>
    private static List<ISceneNode> CopyItems(IReadOnlyList<ISceneNode> items)
    {
        return items?.ToList() ?? new List<ISceneNode>();
    }

    /// <summary>
    /// Gets the current presentation context and rejects incomplete composition.
    /// </summary>
    /// <returns>The current strategy presentation context.</returns>
    private UIContext GetUIContext()
    {
        return getUIContext()
            ?? throw new InvalidOperationException("The strategy UI context is unavailable.");
    }

    /// <summary>
    /// Returns the controller-owned session for an initialized confirmation view.
    /// </summary>
    /// <param name="view">The initialized confirmation view.</param>
    /// <returns>The session owned by the view.</returns>
    private ConfirmDialogSession GetSession(ConfirmDialogWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (sessions.TryGetValue(view, out ConfirmDialogSession session))
            return session;

        throw new InvalidOperationException($"{view.name} has not been initialized.");
    }

    /// <summary>
    /// Stores the domain state owned by one live confirmation window.
    /// </summary>
    private sealed class ConfirmDialogSession
    {
        public UIWindow DialogWindow { get; }

        public ConfirmDialogKind Kind { get; }

        public IReadOnlyList<ISceneNode> Items { get; }

        public Func<Task<bool>> ConfirmedAction { get; }

        public int TransitTimeInDays { get; }

        /// <summary>
        /// Creates one immutable confirmation session.
        /// </summary>
        /// <param name="dialogWindow">The owning confirmation window.</param>
        /// <param name="kind">The confirmed action kind.</param>
        /// <param name="items">The selected scene nodes.</param>
        /// <param name="transitTimeInDays">The displayed movement duration.</param>
        /// <param name="confirmedAction">Completes with true only when the confirmed operation was accepted.</param>
        public ConfirmDialogSession(
            UIWindow dialogWindow,
            ConfirmDialogKind kind,
            IReadOnlyList<ISceneNode> items,
            int transitTimeInDays,
            Func<Task<bool>> confirmedAction
        )
        {
            DialogWindow = dialogWindow ?? throw new ArgumentNullException(nameof(dialogWindow));
            Kind = kind;
            Items = new List<ISceneNode>(
                items ?? throw new ArgumentNullException(nameof(items))
            ).AsReadOnly();
            TransitTimeInDays = transitTimeInDays;
            ConfirmedAction =
                confirmedAction ?? throw new ArgumentNullException(nameof(confirmedAction));
        }
    }
}
