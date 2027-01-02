using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;
using Rebellion.Util.DependencyInjection;
using UnityEngine;

/// <summary>
/// Performs window-level actions requested by the construction feature.
/// </summary>
public interface IConstructionWindowActions
{
    /// <summary>
    /// Opens Encyclopedia information for a manufacturable template.
    /// </summary>
    /// <param name="item">The selected manufacturable template.</param>
    void OpenConstructionInfo(ISceneNode item);

    /// <summary>
    /// Opens status information for the selected manufacturable template.
    /// </summary>
    /// <param name="target">The selected construction status target.</param>
    void OpenConstructionStatus(StrategyStatusTarget target);
}

/// <summary>
/// Owns construction window sessions, domain orchestration, and semantic UI commands.
/// </summary>
public sealed class ConstructionWindowController
    : IStrategyContextMenuProvider,
        IContextMenuReceiver
{
    private readonly HashSet<ConstructionWindowView> boundViews =
        new HashSet<ConstructionWindowView>();
    private readonly HashSet<ConstructionWindowView> pendingOrders =
        new HashSet<ConstructionWindowView>();
    private readonly Action<UIWindow> closeWindow;
    private readonly IServiceLocator services;
    private readonly Func<int, int, Vector2Int> getConstructionWindowPosition;
    private readonly Func<Vector2Int> getUtilityWindowPosition;
    private readonly Func<UIContext> getUIContext;
    private readonly Func<string, ISceneNode> findVisibleNode;
    private readonly Dictionary<
        (string FactionId, FacilityWindowTab Tab),
        string
    > lastOrderedItemTypeIds = new Dictionary<(string FactionId, FacilityWindowTab Tab), string>();
    private readonly Action markDirty;
    private readonly ConstructionOrderController orderController;
    private readonly ConstructionWindowProjector projector;
    private readonly Dictionary<ConstructionWindowView, ConstructionWindowSession> sessions =
        new Dictionary<ConstructionWindowView, ConstructionWindowSession>();
    private readonly StrategyWindowLayerView windowLayer;
    private readonly UIWindowManager windowManager;

    private IConstructionWindowActions actions;

    /// <summary>
    /// Gets whether this controller will consume Enter, including an incomplete order.
    /// </summary>
    internal bool OwnsSubmit => TryGetActiveWindow(out _, out _);

    /// <summary>
    /// Creates a construction feature controller.
    /// </summary>
    /// <param name="services">Resolves the active game's commands and queries.</param>
    /// <param name="playerRequests">Completes production requests through the session action boundary.</param>
    /// <param name="getUIContext">Returns the current strategy presentation context.</param>
    /// <param name="windowLayer">Provides the authored construction prefab and modal layer.</param>
    /// <param name="windowManager">Owns strategy-window creation, focus, and registration.</param>
    /// <param name="getConstructionWindowPosition">Positions construction beside a facility window.</param>
    /// <param name="getUtilityWindowPosition">Returns the authored advisor utility placement.</param>
    /// <param name="closeWindow">Closes a registered strategy window.</param>
    /// <param name="markDirty">Invalidates strategy presentation after window changes.</param>
    /// <param name="findVisibleNode">Finds a node in the faction-filtered galaxy view.</param>
    public ConstructionWindowController(
        IServiceLocator services,
        IPlayerRequestDispatcher playerRequests,
        Func<UIContext> getUIContext,
        StrategyWindowLayerView windowLayer,
        UIWindowManager windowManager,
        Func<int, int, Vector2Int> getConstructionWindowPosition,
        Func<Vector2Int> getUtilityWindowPosition,
        Action<UIWindow> closeWindow,
        Action markDirty,
        Func<string, ISceneNode> findVisibleNode
    )
    {
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
        this.findVisibleNode =
            findVisibleNode ?? throw new ArgumentNullException(nameof(findVisibleNode));
        this.windowLayer = windowLayer ?? throw new ArgumentNullException(nameof(windowLayer));
        this.windowManager =
            windowManager ?? throw new ArgumentNullException(nameof(windowManager));
        this.getConstructionWindowPosition =
            getConstructionWindowPosition
            ?? throw new ArgumentNullException(nameof(getConstructionWindowPosition));
        this.getUtilityWindowPosition =
            getUtilityWindowPosition
            ?? throw new ArgumentNullException(nameof(getUtilityWindowPosition));
        this.closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        this.markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
        orderController = new ConstructionOrderController(services, playerRequests);
        projector = new ConstructionWindowProjector(getUIContext);
    }

    /// <summary>
    /// Supplies owning window actions after the strategy controller graph is constructed.
    /// </summary>
    /// <param name="windowActions">The feature-specific construction actions.</param>
    public void Initialize(IConstructionWindowActions windowActions)
    {
        actions = windowActions ?? throw new ArgumentNullException(nameof(windowActions));
    }

    /// <summary>
    /// Starts or refreshes one construction session while preserving local state for the same panel.
    /// </summary>
    /// <param name="view">The destination construction view.</param>
    /// <param name="window">The owning construction window.</param>
    /// <param name="planet">The producing strategy planet.</param>
    /// <param name="sourceWindow">The facility window that opened this construction window.</param>
    /// <param name="initialManufacturingTab">The initial manufacturing facility tab.</param>
    /// <param name="destinationPlanetId">The selected destination planet identifier.</param>
    /// <param name="destinationItemId">The selected destination entity identifier.</param>
    /// <returns>True when a valid construction session was created.</returns>
    public bool TryInitializeWindow(
        ConstructionWindowView view,
        UIWindow window,
        GalaxyMapPlanet planet,
        UIWindow sourceWindow,
        FacilityWindowTab initialManufacturingTab,
        string destinationPlanetId,
        string destinationItemId
    )
    {
        if (
            view == null
            || window == null
            || planet?.Planet == null
            || !FacilityManufacturingLaneCatalog
                .GetManufacturingType(initialManufacturingTab)
                .HasValue
        )
            return false;

        BindWindow(view);
        if (!sessions.TryGetValue(view, out ConstructionWindowSession session))
        {
            session = new ConstructionWindowSession(
                window,
                planet,
                sourceWindow,
                initialManufacturingTab,
                destinationPlanetId,
                destinationItemId
            );
            sessions.Add(view, session);
        }
        else
        {
            session.Reinitialize(
                planet,
                sourceWindow,
                initialManufacturingTab,
                destinationPlanetId,
                destinationItemId
            );
        }

        RefreshSessionItems(session);
        return true;
    }

    /// <summary>
    /// Opens construction beside the facility window that supplied its destination.
    /// </summary>
    /// <param name="producer">The manufacturing planet.</param>
    /// <param name="sourceWindow">The originating facility window.</param>
    /// <param name="manufacturingTab">The selected manufacturing category.</param>
    /// <param name="destinationPlanetId">The delivery planet identifier.</param>
    /// <param name="destinationItemId">The delivery entity identifier.</param>
    public void OpenFromFacility(
        GalaxyMapPlanet producer,
        UIWindow sourceWindow,
        FacilityWindowTab manufacturingTab,
        string destinationPlanetId,
        string destinationItemId
    )
    {
        if (sourceWindow == null)
            return;

        Open(
            producer,
            sourceWindow,
            manufacturingTab,
            destinationPlanetId,
            destinationItemId,
            getConstructionWindowPosition(sourceWindow.X, sourceWindow.Y)
        );
    }

    /// <summary>
    /// Opens advisor-directed construction for a resolved producer and destination.
    /// </summary>
    /// <param name="producer">The manufacturing planet.</param>
    /// <param name="destination">The delivery planet.</param>
    /// <param name="manufacturingTab">The selected manufacturing category.</param>
    /// <param name="destinationItem">The fleet or capital ship receiving completed units.</param>
    public void OpenFromAdvisor(
        GalaxyMapPlanet producer,
        GalaxyMapPlanet destination,
        FacilityWindowTab manufacturingTab,
        ISceneNode destinationItem = null
    )
    {
        if (producer?.Planet == null || destination?.Planet == null)
            return;

        Open(
            producer,
            null,
            manufacturingTab,
            destination.Planet.InstanceID,
            destinationItem is Fleet or CapitalShip ? destinationItem.InstanceID : null,
            getUtilityWindowPosition()
        );
    }

    /// <summary>
    /// Renders every registered construction window.
    /// </summary>
    public void RenderWindows()
    {
        windowManager.ForEachWindow<ConstructionWindowView>(
            (window, view) => RenderWindow(view, window, window.ActiveWindow)
        );
    }

    /// <summary>
    /// Starts the active construction window's order as if its OK button was pressed.
    /// </summary>
    /// <returns>True when the active window is a construction window and the key was consumed.</returns>
    public bool TrySubmitActiveWindow()
    {
        if (
            !TryGetActiveWindow(
                out ConstructionWindowView view,
                out ConstructionWindowSession session
            )
        )
            return false;

        if (
            session.SelectedItem != null
            && orderController
                .GetCanStartSelections(
                    session.Planet?.Planet,
                    GetConstructionDestination(session),
                    session.Items,
                    session.BuildCount,
                    GetPlayerFactionID()
                )
                .Contains(session.SelectedItemIndex)
        )
            HandleStartRequested(view);
        return true;
    }

    /// <summary>
    /// Subscribes the controller to one construction view exactly once.
    /// </summary>
    /// <param name="view">The view to bind.</param>
    public void BindWindow(ConstructionWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));

        EnsureInitialized();
        if (!boundViews.Add(view))
            return;

        view.BuildCountSubmitted += HandleBuildCountSubmitted;
        view.CancelRequested += HandleCancelRequested;
        view.DecrementRequested += HandleDecrementRequested;
        view.Destroyed += HandleViewDestroyed;
        view.DismissDropdownRequested += HandleDismissDropdownRequested;
        view.IncrementRequested += HandleIncrementRequested;
        view.InfoRequested += HandleInfoRequested;
        view.ItemSelected += HandleItemSelected;
        view.StartRequested += HandleStartRequested;
        view.ToggleDropdownRequested += HandleToggleDropdownRequested;
    }

    /// <summary>
    /// Builds the context commands available for the current construction selection.
    /// </summary>
    /// <param name="context">The active context-menu invocation.</param>
    /// <param name="request">Receives the completed command request.</param>
    /// <param name="width">Receives the authored menu width.</param>
    /// <returns>True when the construction view supplied a context menu.</returns>
    public bool TryCreateContextMenu(
        StrategyContextMenuProviderContext context,
        out ContextMenuRequest request,
        out int width
    )
    {
        request = null;
        width = 0;
        if (
            context?.Window == null
            || !windowManager.TryGetWindowView(context.Window, out ConstructionWindowView view)
            || !sessions.TryGetValue(view, out ConstructionWindowSession session)
        )
            return false;

        bool hasSelection = session.SelectedItem != null;
        List<StrategyMenuCommand> commands = new List<StrategyMenuCommand>
        {
            new StrategyMenuCommand(
                StrategyMenuAction.Encyclopedia,
                GameText.Label("Encyclopedia"),
                hasSelection
            ),
            new StrategyMenuCommand(
                StrategyMenuAction.Status,
                GameText.Label("Status"),
                hasSelection
            ),
        };
        request = new ContextMenuRequest(
            context,
            commands.Cast<IContextMenuCommand>().ToList(),
            this
        );
        width = context.Layout.FallbackMenuWidth;
        return true;
    }

    /// <summary>
    /// Routes one selected construction context command.
    /// </summary>
    /// <param name="request">The completed context-menu request.</param>
    /// <param name="command">The selected context-menu command.</param>
    public void OnContextMenuCommandSelected(
        ContextMenuRequest request,
        IContextMenuCommand command
    )
    {
        if (
            request?.Source is not StrategyContextMenuProviderContext context
            || command is not StrategyMenuCommand strategyCommand
            || !windowManager.TryGetWindowView(context.Window, out ConstructionWindowView view)
            || !sessions.TryGetValue(view, out ConstructionWindowSession session)
        )
            return;

        ISceneNode item = session.SelectedItem;
        switch (strategyCommand.Action)
        {
            case StrategyMenuAction.Encyclopedia when item != null:
                actions.OpenConstructionInfo(item);
                break;
            case StrategyMenuAction.Status when item != null:
                actions.OpenConstructionStatus(new StrategyStatusTarget(session.Planet, item));
                break;
        }
    }

    /// <summary>
    /// Handles context-menu cancellation without changing construction state.
    /// </summary>
    /// <param name="request">The canceled context-menu request.</param>
    public void OnContextMenuCancelled(ContextMenuRequest request) { }

    /// <summary>
    /// Projects and renders the active session for one construction window.
    /// </summary>
    /// <param name="view">The destination construction view.</param>
    /// <param name="window">The window shell supplying source-space position.</param>
    /// <param name="active">Whether the window is currently active.</param>
    public void RenderWindow(ConstructionWindowView view, UIWindow window, bool active)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (window == null)
            throw new ArgumentNullException(nameof(window));

        ConstructionWindowSession session = GetSession(view);

        string playerFactionId = GetPlayerFactionID();
        IReadOnlyList<IManufacturable> items = session.Items;
        Planet producer = session.Planet?.Planet;
        ISceneNode destination = GetConstructionDestination(session);
        HashSet<int> canStartSelections = orderController.GetCanStartSelections(
            producer,
            destination,
            items,
            session.BuildCount,
            playerFactionId
        );
        IReadOnlyList<ConstructionBuildEstimate> estimates = orderController.GetBuildEstimates(
            producer,
            destination,
            items,
            session.BuildCount,
            canStartSelections
        );
        FactionTheme factionTheme = getUIContext()?.GetTheme(session.Planet?.OwnerFactionId);
        view.ApplyLayout(factionTheme?.StrategyWindows?.Facility?.ConstructionLayout);
        view.Render(
            projector.CreateRenderData(
                window.X,
                window.Y,
                session.Planet?.OwnerFactionId,
                active,
                items,
                session.SelectedItemIndex,
                session.BuildCount,
                canStartSelections,
                estimates,
                session.DropdownOpen
            )
        );
        windowManager.ApplyInterfaceLayers(view.gameObject, factionTheme?.InterfaceLayers);
    }

    /// <summary>
    /// Replaces a construction session's strategy-planet projection without resetting local state.
    /// </summary>
    /// <param name="view">The construction view whose session changed.</param>
    /// <param name="planet">The refreshed strategy planet.</param>
    public void ReconcileWindow(ConstructionWindowView view, GalaxyMapPlanet planet)
    {
        if (
            view != null
            && planet != null
            && sessions.TryGetValue(view, out ConstructionWindowSession session)
        )
        {
            session.RebindPlanet(planet, findVisibleNode);
            RefreshSessionItems(session);
        }
    }

    /// <summary>
    /// Gets the strategy planet owned by one construction session.
    /// </summary>
    /// <param name="view">The construction view.</param>
    /// <returns>The session's strategy planet, or null.</returns>
    public GalaxyMapPlanet GetPlanet(ConstructionWindowView view)
    {
        return view != null && sessions.TryGetValue(view, out ConstructionWindowSession session)
            ? session.Planet
            : null;
    }

    /// <summary>
    /// Gets the selected build template as a status target.
    /// </summary>
    /// <param name="view">The construction view.</param>
    /// <returns>The selected status target, or null.</returns>
    public StrategyStatusTarget GetStatusTarget(ConstructionWindowView view)
    {
        if (view == null || !sessions.TryGetValue(view, out ConstructionWindowSession session))
            return null;

        IManufacturable item = session.SelectedItem;
        return item is ISceneNode node ? new StrategyStatusTarget(session.Planet, node) : null;
    }

    /// <summary>
    /// Finds the interactive window and live session that own the submit key.
    /// </summary>
    /// <param name="view">The active window view.</param>
    /// <param name="session">Its current session.</param>
    /// <returns>Whether this window can receive submit input.</returns>
    private bool TryGetActiveWindow(
        out ConstructionWindowView view,
        out ConstructionWindowSession session
    )
    {
        view = null;
        session = null;
        UIWindow window = windowManager.ActiveWindow;
        return window != null
            && windowManager.CanInteractWithWindow(window)
            && windowManager.TryGetWindowView(window, out view)
            && sessions.TryGetValue(view, out session);
    }

    /// <summary>
    /// Routes a semantic close request for one construction session.
    /// </summary>
    /// <param name="view">The requesting construction view.</param>
    private void HandleCancelRequested(ConstructionWindowView view)
    {
        if (!sessions.TryGetValue(view, out ConstructionWindowSession session))
            return;

        session.Window.RequestFocus();
        closeWindow(session.Window);
    }

    /// <summary>
    /// Applies a submitted build count to the requesting construction session.
    /// </summary>
    /// <param name="view">The requesting construction view.</param>
    /// <param name="value">The submitted build-count text.</param>
    private void HandleBuildCountSubmitted(ConstructionWindowView view, string value)
    {
        if (!sessions.TryGetValue(view, out ConstructionWindowSession session))
            return;

        session.Window.RequestFocus();
        if (int.TryParse(value, out int buildCount))
            session.SetBuildCount(buildCount);
        markDirty();
    }

    /// <summary>
    /// Decrements a construction session's build count within the supported byte range.
    /// </summary>
    /// <param name="view">The requesting construction view.</param>
    private void HandleDecrementRequested(ConstructionWindowView view)
    {
        if (!sessions.TryGetValue(view, out ConstructionWindowSession session))
            return;

        session.Window.RequestFocus();
        session.DecrementBuildCount();
        markDirty();
    }

    /// <summary>
    /// Closes an open construction dropdown after a background click.
    /// </summary>
    /// <param name="view">The requesting construction view.</param>
    private void HandleDismissDropdownRequested(ConstructionWindowView view)
    {
        if (
            !sessions.TryGetValue(view, out ConstructionWindowSession session)
            || !session.DismissDropdown()
        )
            return;

        session.Window.RequestFocus();
        markDirty();
    }

    /// <summary>
    /// Applies the same quantity change as the active build dialog's plus or minus button.
    /// </summary>
    /// <param name="view">The active construction dialog.</param>
    /// <param name="increase">Whether to add one item.</param>
    internal void StepQuantity(ConstructionWindowView view, bool increase)
    {
        if (increase)
            HandleIncrementRequested(view);
        else
            HandleDecrementRequested(view);
    }

    /// <summary>
    /// Increments a construction session's build count within the supported byte range.
    /// </summary>
    /// <param name="view">The requesting construction view.</param>
    private void HandleIncrementRequested(ConstructionWindowView view)
    {
        if (!sessions.TryGetValue(view, out ConstructionWindowSession session))
            return;

        session.Window.RequestFocus();
        session.IncrementBuildCount();
        markDirty();
    }

    /// <summary>
    /// Opens Encyclopedia information for the selected construction template.
    /// </summary>
    /// <param name="view">The requesting construction view.</param>
    private void HandleInfoRequested(ConstructionWindowView view)
    {
        if (!sessions.TryGetValue(view, out ConstructionWindowSession session))
            return;

        session.Window.RequestFocus();
        if (session.SelectedItem is ISceneNode item)
            actions.OpenConstructionInfo(item);
    }

    /// <summary>
    /// Selects a build template and closes the construction dropdown.
    /// </summary>
    /// <param name="view">The requesting construction view.</param>
    /// <param name="index">The selected dropdown index.</param>
    private void HandleItemSelected(ConstructionWindowView view, int index)
    {
        if (!sessions.TryGetValue(view, out ConstructionWindowSession session))
            return;

        if (!session.SelectItem(index))
            return;

        session.Window.RequestFocus();
        markDirty();
    }

    /// <summary>
    /// Starts the selected construction order and routes successful completion.
    /// </summary>
    /// <param name="view">The requesting construction view.</param>
    private async void HandleStartRequested(ConstructionWindowView view)
    {
        if (
            !sessions.TryGetValue(view, out ConstructionWindowSession session)
            || !pendingOrders.Add(view)
        )
            return;
        try
        {
            session.Window.RequestFocus();
            GameRoot requestGame = getUIContext()?.Game;
            string playerFactionId = GetPlayerFactionID();
            IManufacturable selected = session.SelectedItem;
            FacilityWindowTab manufacturingTab = session.ManufacturingTab;
            ISceneNode destination = GetConstructionDestination(session);
            if (destination == null)
            {
                markDirty();
                return;
            }
            bool started = await orderController.TrySetConstructionOrderAsync(
                session.Planet?.Planet,
                destination,
                selected,
                session.BuildCount
            );
            if (
                view == null
                || !sessions.TryGetValue(view, out ConstructionWindowSession currentSession)
                || !ReferenceEquals(session, currentSession)
                || !ReferenceEquals(requestGame, getUIContext()?.Game)
            )
                return;

            if (started)
            {
                lastOrderedItemTypeIds[(playerFactionId, manufacturingTab)] = selected.GetTypeID();
                closeWindow(session.Window);
            }
            else
                markDirty();
        }
        finally
        {
            pendingOrders.Remove(view);
        }
    }

    /// <summary>
    /// Toggles the construction dropdown for one session.
    /// </summary>
    /// <param name="view">The requesting construction view.</param>
    private void HandleToggleDropdownRequested(ConstructionWindowView view)
    {
        if (!sessions.TryGetValue(view, out ConstructionWindowSession session))
            return;

        session.Window.RequestFocus();
        session.ToggleDropdown();
        markDirty();
    }

    /// <summary>
    /// Releases subscriptions and session state for a destroyed construction view.
    /// </summary>
    /// <param name="view">The destroyed construction view.</param>
    private void HandleViewDestroyed(ConstructionWindowView view)
    {
        if (ReferenceEquals(view, null) || !boundViews.Remove(view))
            return;

        view.BuildCountSubmitted -= HandleBuildCountSubmitted;
        view.CancelRequested -= HandleCancelRequested;
        view.DecrementRequested -= HandleDecrementRequested;
        view.Destroyed -= HandleViewDestroyed;
        view.DismissDropdownRequested -= HandleDismissDropdownRequested;
        view.IncrementRequested -= HandleIncrementRequested;
        view.InfoRequested -= HandleInfoRequested;
        view.ItemSelected -= HandleItemSelected;
        view.StartRequested -= HandleStartRequested;
        view.ToggleDropdownRequested -= HandleToggleDropdownRequested;
        sessions.Remove(view);
    }

    /// <summary>
    /// Gets the current player faction identifier.
    /// </summary>
    /// <returns>The player faction identifier, or null.</returns>
    private string GetPlayerFactionID()
    {
        return getUIContext()?.GetPlayerFactionInstanceID();
    }

    /// <summary>
    /// Gets the controller-owned session for an initialized construction view.
    /// </summary>
    /// <param name="view">The initialized construction view.</param>
    /// <returns>The controller-owned session.</returns>
    private ConstructionWindowSession GetSession(ConstructionWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (!sessions.TryGetValue(view, out ConstructionWindowSession session))
        {
            throw new InvalidOperationException(
                "The construction view has not been initialized by this controller."
            );
        }

        return session;
    }

    /// <summary>
    /// Verifies that action routing is available before a view is bound.
    /// </summary>
    private void EnsureInitialized()
    {
        if (actions == null)
            throw new InvalidOperationException(
                $"{nameof(ConstructionWindowController)} must be initialized before use."
            );
    }

    /// <summary>
    /// Updates open construction sessions that originated from a changed facility destination.
    /// </summary>
    /// <param name="facilityWindow">The facility window that owns the destination.</param>
    /// <param name="manufacturingType">The changed manufacturing category.</param>
    /// <param name="destinationPlanetId">The destination planet identifier.</param>
    /// <param name="destinationItemId">The destination entity identifier.</param>
    public void UpdateOpenConstructionDestination(
        UIWindow facilityWindow,
        ManufacturingType manufacturingType,
        string destinationPlanetId,
        string destinationItemId
    )
    {
        foreach (ConstructionWindowSession session in sessions.Values)
            session.TryUpdateDestination(
                facilityWindow,
                manufacturingType,
                destinationPlanetId,
                destinationItemId
            );
    }

    /// <summary>
    /// Opens or refreshes construction for one producer and delivery target.
    /// </summary>
    /// <param name="producer">The manufacturing planet.</param>
    /// <param name="sourceWindow">The originating facility window, or null for advisor requests.</param>
    /// <param name="manufacturingTab">The selected manufacturing category.</param>
    /// <param name="destinationPlanetId">The delivery planet identifier.</param>
    /// <param name="destinationItemId">The delivery entity identifier.</param>
    /// <param name="position">The requested source-space window position.</param>
    private void Open(
        GalaxyMapPlanet producer,
        UIWindow sourceWindow,
        FacilityWindowTab manufacturingTab,
        string destinationPlanetId,
        string destinationItemId,
        Vector2Int position
    )
    {
        if (producer?.Planet == null)
            return;

        UIWindow window = windowManager.ToggleExclusiveWindow(
            windowLayer.ConstructionWindowPrefab,
            windowLayer.GetWindowParent(true),
            $"ConstructionWindow-{producer.Planet.GetDisplayName()}",
            position.x,
            position.y,
            windowLayer.GetWindowSize(windowLayer.ConstructionWindowPrefab),
            true,
            existingView =>
                sessions.TryGetValue(existingView, out ConstructionWindowSession session)
                && HaveSameProducer(session.Planet, producer)
                && session.ManufacturingTab == manufacturingTab
                && string.Equals(
                    session.DestinationPlanetId,
                    destinationPlanetId,
                    StringComparison.Ordinal
                )
                && string.Equals(
                    session.DestinationItemId,
                    destinationItemId,
                    StringComparison.Ordinal
                ),
            out ConstructionWindowView view
        );
        if (window == null)
            return;

        if (
            !TryInitializeWindow(
                view,
                window,
                producer,
                sourceWindow,
                manufacturingTab,
                destinationPlanetId,
                destinationItemId
            )
        )
        {
            windowManager.DestroyWindow(window);
            return;
        }

        markDirty();
    }

    /// <summary>
    /// Compares construction producers by stable identity and then object identity when unsaved.
    /// </summary>
    /// <param name="left">The current construction producer.</param>
    /// <param name="right">The requested construction producer.</param>
    /// <returns>True when both values identify the same producer.</returns>
    private static bool HaveSameProducer(GalaxyMapPlanet left, GalaxyMapPlanet right)
    {
        if (left == null || right == null)
            return left == null && right == null;

        string leftId = left.Planet?.InstanceID;
        string rightId = right.Planet?.InstanceID;
        return string.IsNullOrEmpty(leftId) || string.IsNullOrEmpty(rightId)
            ? ReferenceEquals(left, right)
            : string.Equals(leftId, rightId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Resolves the destination planet for a construction session.
    /// </summary>
    /// <param name="session">The construction session.</param>
    /// <returns>The visible destination planet, or null.</returns>
    private Planet GetConstructionDestinationPlanet(ConstructionWindowSession session)
    {
        return findVisibleNode(session?.GetDestinationPlanetID()) as Planet;
    }

    /// <summary>
    /// Resolves the destination node for a construction session.
    /// </summary>
    /// <param name="session">The construction session.</param>
    /// <returns>The configured target, or null if that target is no longer visible.</returns>
    private ISceneNode GetConstructionDestination(ConstructionWindowSession session)
    {
        return string.IsNullOrEmpty(session?.DestinationItemId)
            ? GetConstructionDestinationPlanet(session)
            : findVisibleNode(session.DestinationItemId);
    }

    /// <summary>
    /// Refreshes one session's ordered build templates from current research state.
    /// </summary>
    /// <param name="session">The construction session to refresh.</param>
    private void RefreshSessionItems(ConstructionWindowSession session)
    {
        if (session == null)
            return;

        session.SetItems(
            orderController.GetBuildSelection(session.ManufacturingTab, GetPlayerFactionID())
        );
        ManufacturingType? type = FacilityManufacturingLaneCatalog.GetManufacturingType(
            session.ManufacturingTab
        );
        Planet producer = session.Planet?.Planet;
        ManufacturingOrder activeOrder = type.HasValue
            ? ManufacturingQueries.GetManufacturingOrder(producer, type.Value)
            : null;
        if (activeOrder != null)
        {
            session.InitializeOrder(activeOrder.ProductTypeID, activeOrder.Quantity);
            return;
        }

        lastOrderedItemTypeIds.TryGetValue(
            (GetPlayerFactionID(), session.ManufacturingTab),
            out string lastOrderedItemTypeId
        );
        session.InitializeOrder(lastOrderedItemTypeId, 1);
    }
}
