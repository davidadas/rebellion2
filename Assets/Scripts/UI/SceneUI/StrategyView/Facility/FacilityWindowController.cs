using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Units;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Performs window-level actions requested by the facility feature.
/// </summary>
public interface IFacilityWindowActions
{
    /// <summary>
    /// Rebuilds shared strategy state after an accepted facility request changes its destination.
    /// </summary>
    void RefreshFacilityState();

    /// <summary>
    /// Plays the standard invalid-order response for a rejected destination.
    /// </summary>
    void RejectFacilityOrder();

    /// <summary>
    /// Opens the item currently under construction at its destination.
    /// </summary>
    /// <param name="destinationPlanetId">The containing destination planet identifier.</param>
    /// <param name="manufacturedItemId">The manufactured item identifier.</param>
    /// <param name="sourceX">The source window's horizontal coordinate.</param>
    /// <param name="sourceY">The source window's vertical coordinate.</param>
    void OpenFacilityManufacturedItem(
        string destinationPlanetId,
        string manufacturedItemId,
        int sourceX,
        int sourceY
    );

    /// <summary>
    /// Opens status information for the active facility selection.
    /// </summary>
    /// <param name="target">The resolved facility status target.</param>
    void OpenFacilityStatus(StrategyStatusTarget target);

    /// <summary>
    /// Opens Encyclopedia information for the active facility selection.
    /// </summary>
    /// <param name="target">The resolved facility information target.</param>
    void OpenFacilityInfo(StrategyStatusTarget target);
}

/// <summary>
/// Owns facility window state, projection, context commands, and targeting interaction.
/// </summary>
public sealed class FacilityWindowController
    : IStrategyContextMenuProvider,
        IContextMenuReceiver,
        ITargetingReceiver
{
    private readonly HashSet<FacilityWindowView> boundViews = new HashSet<FacilityWindowView>();
    private readonly ConstructionWindowController constructionWindowController;
    private readonly IPlayerRequestDispatcher playerRequests;
    private readonly Func<SelectionModifierState> getSelectionModifiers;
    private readonly Func<UIContext> getUIContext;
    private readonly Func<string, ISceneNode> findVisibleNode;
    private readonly Func<int, int, Vector2Int> getWindowPosition;
    private readonly Action markDirty;
    private readonly FacilityWindowProjector projector;
    private readonly Dictionary<FacilityWindowView, FacilityWindowSession> sessions =
        new Dictionary<FacilityWindowView, FacilityWindowSession>();
    private readonly TargetingController targetingController;
    private readonly StrategyWindowLayerView windowLayer;
    private readonly UIWindowManager windowManager;

    private IFacilityWindowActions actions;
    private Action<PointerEventData> endItemDrag;
    private IIdleBarManufacturingTrackingActions idleBarTrackingActions;
    private Action<PointerEventData> moveItemDrag;
    private IStrategyConfirmationActions confirmationActions;
    private Action<UIWindow, PointerEventData, TargetingRequest> startItemDrag;

    /// <summary>
    /// Creates a facility feature controller.
    /// </summary>
    /// <param name="playerRequests">Completes production requests through the session action boundary.</param>
    /// <param name="constructionWindowController">The construction sessions affected by destination changes.</param>
    /// <param name="getUIContext">Returns the active strategy presentation context.</param>
    /// <param name="targetingController">The strategy targeting controller.</param>
    /// <param name="windowLayer">Provides the authored facility prefab and normal window layer.</param>
    /// <param name="windowManager">Owns strategy-window creation, focus, and registration.</param>
    /// <param name="getWindowPosition">Clamps a requested facility-window placement.</param>
    /// <param name="markDirty">Invalidates strategy presentation after window changes.</param>
    /// <param name="findVisibleNode">Finds a node in the faction-filtered galaxy view.</param>
    /// <param name="getSelectionModifiers">Returns the configured modifiers currently held.</param>
    public FacilityWindowController(
        IPlayerRequestDispatcher playerRequests,
        ConstructionWindowController constructionWindowController,
        Func<UIContext> getUIContext,
        TargetingController targetingController,
        StrategyWindowLayerView windowLayer,
        UIWindowManager windowManager,
        Func<int, int, Vector2Int> getWindowPosition,
        Action markDirty,
        Func<string, ISceneNode> findVisibleNode,
        Func<SelectionModifierState> getSelectionModifiers = null
    )
    {
        this.playerRequests =
            playerRequests ?? throw new ArgumentNullException(nameof(playerRequests));
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
        this.findVisibleNode =
            findVisibleNode ?? throw new ArgumentNullException(nameof(findVisibleNode));
        this.constructionWindowController =
            constructionWindowController
            ?? throw new ArgumentNullException(nameof(constructionWindowController));
        this.targetingController =
            targetingController ?? throw new ArgumentNullException(nameof(targetingController));
        this.windowLayer = windowLayer ?? throw new ArgumentNullException(nameof(windowLayer));
        this.windowManager =
            windowManager ?? throw new ArgumentNullException(nameof(windowManager));
        this.getWindowPosition =
            getWindowPosition ?? throw new ArgumentNullException(nameof(getWindowPosition));
        this.markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
        this.getSelectionModifiers = getSelectionModifiers ?? (() => default);
        projector = new FacilityWindowProjector(getUIContext);
    }

    /// <summary>
    /// Connects facility feature requests to strategy window actions.
    /// </summary>
    /// <param name="windowActions">The feature-specific facility actions.</param>
    /// <param name="windowConfirmationActions">The shared confirmation actions.</param>
    /// <param name="trackingActions">Reads and changes manufacturing-lane idle-bar tracking.</param>
    /// <param name="beginItemDrag">Begins a strategy item-drag candidate.</param>
    /// <param name="continueItemDrag">Advances the active strategy item drag.</param>
    /// <param name="completeItemDrag">Completes the active strategy item drag.</param>
    public void Initialize(
        IFacilityWindowActions windowActions,
        IStrategyConfirmationActions windowConfirmationActions,
        IIdleBarManufacturingTrackingActions trackingActions,
        Action<UIWindow, PointerEventData, TargetingRequest> beginItemDrag,
        Action<PointerEventData> continueItemDrag,
        Action<PointerEventData> completeItemDrag
    )
    {
        actions = windowActions ?? throw new ArgumentNullException(nameof(windowActions));
        confirmationActions =
            windowConfirmationActions
            ?? throw new ArgumentNullException(nameof(windowConfirmationActions));
        idleBarTrackingActions =
            trackingActions ?? throw new ArgumentNullException(nameof(trackingActions));
        startItemDrag = beginItemDrag ?? throw new ArgumentNullException(nameof(beginItemDrag));
        moveItemDrag =
            continueItemDrag ?? throw new ArgumentNullException(nameof(continueItemDrag));
        endItemDrag = completeItemDrag ?? throw new ArgumentNullException(nameof(completeItemDrag));
    }

    /// <summary>
    /// Subscribes the controller to one facility view exactly once.
    /// </summary>
    /// <param name="view">The facility view to bind.</param>
    public void BindWindow(FacilityWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));

        EnsureInitialized();
        if (!boundViews.Add(view))
            return;

        view.BackgroundClicked += HandleBackgroundClicked;
        view.Destroyed += HandleViewDestroyed;
        view.InventoryItemDoubleClicked += HandleInventoryItemDoubleClicked;
        view.ItemDragged += HandleItemDragged;
        view.ItemDragEnded += HandleItemDragEnded;
        view.InventoryItemPressed += HandleInventoryItemPressed;
        view.InventoryItemReleased += HandleInventoryItemReleased;
        view.ManufacturingCardPressed += HandleManufacturingCardPressed;
        view.ManufacturingCardReleased += HandleManufacturingCardReleased;
        view.ManufacturingItemRequested += HandleManufacturingItemRequested;
        view.TabSelected += HandleTabSelected;
    }

    /// <summary>
    /// Starts a facility-window session for one authored view and planet projection.
    /// </summary>
    /// <param name="view">The destination facility view.</param>
    /// <param name="window">The owning facility window.</param>
    /// <param name="planet">The represented strategy planet.</param>
    /// <returns>True when a valid session was created.</returns>
    public bool TryInitializeWindow(
        FacilityWindowView view,
        UIWindow window,
        GalaxyMapPlanet planet
    )
    {
        if (view == null || window == null || planet?.Planet == null)
            return false;

        BindWindow(view);
        FacilityWindowSession session = new(window, planet, getSelectionModifiers);
        sessions[view] = session;
        RestoreDestinations(session, planet.Planet);
        return true;
    }

    /// <summary>
    /// Opens or focuses the facility window for a planet.
    /// </summary>
    /// <param name="planet">The represented strategy planet.</param>
    /// <param name="sourceX">The requested source-space horizontal position.</param>
    /// <param name="sourceY">The requested source-space vertical position.</param>
    /// <param name="created">Receives whether a new window was created.</param>
    /// <returns>The opened or focused window shell.</returns>
    public UIWindow Open(GalaxyMapPlanet planet, int sourceX, int sourceY, out bool created)
    {
        created = false;
        if (planet?.Planet == null)
            return null;

        FacilityWindowView existing = windowManager.FindWindowView<FacilityWindowView>(view =>
            sessions.TryGetValue(view, out FacilityWindowSession session)
            && session.Planet?.Planet?.InstanceID == planet.Planet.InstanceID
        );
        if (existing != null && TryGetSession(existing, out FacilityWindowSession existingSession))
        {
            existingSession.Window.RequestFocus();
            return existingSession.Window;
        }

        Vector2Int position = getWindowPosition(sourceX, sourceY);
        UIWindow window = windowLayer.CreatePlanetWindow(
            windowManager,
            windowLayer.FacilityWindowPrefab,
            $"FacilityWindow-{planet.Planet.GetDisplayName()}",
            position,
            out FacilityWindowView view
        );
        if (!TryInitializeWindow(view, window, planet))
        {
            windowManager.DestroyWindow(window);
            return null;
        }

        created = true;
        markDirty();
        return window;
    }

    /// <summary>
    /// Renders every registered facility window.
    /// </summary>
    public void RenderWindows()
    {
        windowManager.ForEachWindow<FacilityWindowView>(
            (window, view) => RenderWindow(view, window)
        );
    }

    /// <summary>
    /// Refreshes open manufacturing cards only for the player's producing planet.
    /// </summary>
    /// <param name="producer">The planet whose manufacturing queue advanced.</param>
    public void RenderManufacturingProgress(Planet producer)
    {
        string playerFactionId = GetPlayerFactionID();
        if (
            producer == null
            || string.IsNullOrEmpty(playerFactionId)
            || producer.OwnerInstanceID != playerFactionId
        )
            return;

        windowManager.ForEachWindow<FacilityWindowView>(
            (window, view) =>
            {
                if (
                    TryGetSession(view, out FacilityWindowSession session)
                    && session.ActiveTab == FacilityWindowTab.Manufacturing
                    && session.Planet?.Planet?.InstanceID == producer.InstanceID
                    && session.Planet.OwnerFactionId == playerFactionId
                )
                {
                    session.RefreshManufacturingQueue(producer);
                    RestoreDestinations(session, producer);
                    RenderWindow(view, window);
                }
            }
        );
    }

    /// <summary>
    /// Gets the planet represented by one facility view.
    /// </summary>
    /// <param name="view">The facility view.</param>
    /// <returns>The represented planet, or null.</returns>
    public GalaxyMapPlanet GetPlanet(FacilityWindowView view)
    {
        return TryGetSession(view, out FacilityWindowSession session) ? session.Planet : null;
    }

    /// <summary>
    /// Replaces one facility session's stale planet projection while preserving local UI state.
    /// </summary>
    /// <param name="view">The facility view.</param>
    /// <param name="planet">The fresh strategy planet projection.</param>
    public void ReconcileWindow(FacilityWindowView view, GalaxyMapPlanet planet)
    {
        if (planet?.Planet != null && TryGetSession(view, out FacilityWindowSession session))
        {
            session.RebindPlanet(planet);
            RestoreDestinations(session, planet.Planet);
        }
    }

    /// <summary>
    /// Resolves saved lane targets against the current visible map, including relocated fleets.
    /// </summary>
    /// <param name="session">The window receiving the refreshed destinations.</param>
    /// <param name="producer">The producing system with the latest lane state.</param>
    private void RestoreDestinations(FacilityWindowSession session, Planet producer)
    {
        if (producer.OwnerInstanceID != GetPlayerFactionID())
            return;

        for (int index = 0; index < FacilityManufacturingLaneCatalog.Count; index++)
        {
            FacilityWindowTab tab = FacilityManufacturingLaneCatalog.GetTab(index).Value;
            ManufacturingType type = FacilityManufacturingLaneCatalog
                .GetManufacturingType(tab)
                .Value;
            string id = producer.GetManufacturingDestinationID(type);
            ContainerNode target = id == null ? null : findVisibleNode(id) as ContainerNode;
            Planet system = target as Planet ?? target?.GetParentOfType<Planet>();
            if (system?.IsDestroyed != false)
                session.SetDestination(type, producer.InstanceID, null);
            else
                session.SetDestination(type, system.InstanceID, target is Planet ? null : id);
        }
    }

    /// <summary>
    /// Projects and renders one facility window.
    /// </summary>
    /// <param name="view">The destination facility view.</param>
    /// <param name="window">The owning window shell.</param>
    public void RenderWindow(FacilityWindowView view, UIWindow window)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (window == null)
            throw new ArgumentNullException(nameof(window));

        FacilityWindowSession session = GetSession(view);

        FactionTheme factionTheme = getUIContext()?.GetTheme(session.Planet?.OwnerFactionId);
        view.ApplyLayout(factionTheme?.StrategyWindows?.Facility?.Layout);
        view.Render(
            projector.CreateRenderData(window, session, GetManufacturingDestinationNames(session))
        );
        windowManager.ApplyInterfaceLayers(view.gameObject, factionTheme?.InterfaceLayers);
    }

    /// <summary>
    /// Builds the context commands available for the facility control under the pointer.
    /// </summary>
    /// <param name="context">The active context-menu invocation.</param>
    /// <param name="request">Receives the completed command request.</param>
    /// <param name="width">Receives the authored menu width.</param>
    /// <returns>True when a facility command menu was produced.</returns>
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
            || !windowManager.TryGetWindowView(context.Window, out FacilityWindowView view)
        )
            return false;

        if (!TryGetSession(view, out FacilityWindowSession session))
            return false;

        CaptureContextTarget(view, session, context.EventData);
        List<StrategyMenuCommand> commands = CreateContextCommands(
            session.Planet?.Planet,
            session,
            GetPlayerFactionID()
        );
        if (commands.Count == 0)
            return false;

        request = new ContextMenuRequest(
            context,
            commands.Cast<IContextMenuCommand>().ToList(),
            this
        );
        width = context.Layout.FacilityMenuWidth;
        return true;
    }

    /// <summary>
    /// Routes one selected facility context command.
    /// </summary>
    /// <param name="request">The completed context-menu request.</param>
    /// <param name="command">The selected context-menu command.</param>
    public async void OnContextMenuCommandSelected(
        ContextMenuRequest request,
        IContextMenuCommand command
    )
    {
        if (
            request?.Source is not StrategyContextMenuProviderContext context
            || command is not StrategyMenuCommand strategyCommand
            || !strategyCommand.Enabled
            || !windowManager.TryGetWindowView(context.Window, out FacilityWindowView view)
        )
            return;

        switch (strategyCommand.Action)
        {
            case StrategyMenuAction.Build:
                OpenConstruction(context.Window);
                break;
            case StrategyMenuAction.Stop:
            {
                Action onStopped = TryGetContextManufacturingType(
                    view,
                    out ManufacturingType manufacturingType
                )
                    ? () => ResetManufacturingDestination(view, manufacturingType)
                    : null;
                confirmationActions.OpenStopConstructionConfirmWindow(
                    context.Window,
                    GetStopConstructionItems(view),
                    onStopped
                );
                break;
            }
            case StrategyMenuAction.Destination:
                BeginContextTargeting(context, strategyCommand.Action);
                break;
            case StrategyMenuAction.Reserve:
                await ToggleManufacturingReservationAsync(view);
                break;
            case StrategyMenuAction.ToggleIdleBarTracking:
                ToggleManufacturingTracking(view);
                break;
            case StrategyMenuAction.Encyclopedia:
                actions.OpenFacilityInfo(GetStatusTarget(view));
                break;
            case StrategyMenuAction.Status:
                actions.OpenFacilityStatus(GetStatusTarget(view));
                break;
            case StrategyMenuAction.Scrap:
                confirmationActions.OpenScrapConfirmWindow(context.Window, GetScrapItems(view));
                break;
        }
    }

    /// <summary>
    /// Handles context-menu cancellation without changing facility state.
    /// </summary>
    /// <param name="request">The canceled context-menu request.</param>
    public void OnContextMenuCancelled(ContextMenuRequest request) { }

    /// <summary>
    /// Toggles whether the advisor may use the represented manufacturing lane.
    /// </summary>
    /// <param name="view">The facility view whose manufacturing lane was selected.</param>
    /// <returns>The pending reservation change.</returns>
    private async Task ToggleManufacturingReservationAsync(FacilityWindowView view)
    {
        if (!TryGetSession(view, out FacilityWindowSession session))
            return;

        FacilityWindowTab? manufacturingTab = session.GetContextManufacturingTab();
        ManufacturingType? manufacturingType = manufacturingTab.HasValue
            ? FacilityManufacturingLaneCatalog.GetManufacturingType(manufacturingTab.Value)
            : null;
        if (!manufacturingType.HasValue)
            return;

        Planet planet = session.Planet?.Planet;
        await playerRequests.ExecuteAsync(
            new ToggleManufacturingReservationRequest
            {
                ProducerPlanetID = planet?.InstanceID,
                ManufacturingType = manufacturingType.Value,
            }
        );
    }

    /// <summary>
    /// Toggles idle-bar tracking for the represented planetary manufacturing lane.
    /// </summary>
    /// <param name="view">The facility view whose manufacturing lane was selected.</param>
    private void ToggleManufacturingTracking(FacilityWindowView view)
    {
        if (
            !TryGetSession(view, out FacilityWindowSession session)
            || !TryGetContextManufacturingType(view, out ManufacturingType type)
        )
            return;

        Planet planet = session.Planet?.Planet;
        if (planet == null)
            return;

        idleBarTrackingActions.ToggleIdleBarTracking(planet, type);
    }

    /// <summary>
    /// Begins destination targeting for a facility manufacturing lane.
    /// </summary>
    /// <param name="context">The active context-menu invocation.</param>
    /// <param name="action">The selected context-menu action.</param>
    private void BeginContextTargeting(
        StrategyContextMenuProviderContext context,
        StrategyMenuAction action
    )
    {
        if (
            action != StrategyMenuAction.Destination
            || context?.Window == null
            || !windowManager.TryGetWindowView(context.Window, out FacilityWindowView view)
        )
            return;

        if (
            !TryGetSession(view, out FacilityWindowSession session)
            || session.GetContextManufacturingTab() is not FacilityWindowTab tab
        )
            return;

        targetingController.Begin(
            CreateDestinationRequest(session, view, tab),
            context.X,
            context.Y
        );
    }

    /// <summary>
    /// Snapshots the same ordered group for the context menu and a pointer drag.
    /// </summary>
    /// <param name="session">The facility selection at the start of targeting.</param>
    /// <param name="view">The originating facility view.</param>
    /// <param name="pressedTab">The lane under the pointer.</param>
    /// <returns>A destination command bound to the producer and selected lanes.</returns>
    private TargetingRequest CreateDestinationRequest(
        FacilityWindowSession session,
        FacilityWindowView view,
        FacilityWindowTab pressedTab
    )
    {
        FacilityWindowTab[] tabs = session
            .SelectedCards.OrderBy(index => index)
            .Select(index => FacilityManufacturingLaneCatalog.GetTab(index).Value)
            .ToArray();
        if (!tabs.Contains(pressedTab))
            tabs = new[] { pressedTab };

        return new TargetingRequest(
            StrategyWindowTargetingSource.GetPrompt(StrategyMenuAction.Destination),
            new FacilityDestinationTargetingSource(
                session.Window,
                view,
                session.Planet.Planet.InstanceID,
                tabs
            ),
            this
        );
    }

    /// <summary>
    /// Applies a selected manufacturing destination.
    /// </summary>
    /// <param name="request">The completed targeting request.</param>
    /// <param name="target">The selected strategy target.</param>
    public async void OnTargetSelected(TargetingRequest request, object target)
    {
        if (
            request?.Source is not FacilityDestinationTargetingSource source
            || !source.CanDrop()
            || target is not StrategyMissionTarget missionTarget
        )
            return;

        await SetManufacturingDestinationAsync(source, missionTarget);
    }

    /// <summary>
    /// Handles cancellation without changing facility state.
    /// </summary>
    /// <param name="request">The cancelled targeting request.</param>
    public void OnTargetingCancelled(TargetingRequest request) { }

    /// <summary>
    /// Gets the context manufacturing facility tab for a facility view.
    /// </summary>
    /// <param name="view">The facility view.</param>
    /// <returns>The context or selected manufacturing facility tab, or null.</returns>
    public FacilityWindowTab? GetContextManufacturingTab(FacilityWindowView view)
    {
        return TryGetSession(view, out FacilityWindowSession session)
            ? session.GetContextManufacturingTab()
            : null;
    }

    /// <summary>
    /// Gets the manufacturing category targeted by the active facility context.
    /// </summary>
    /// <param name="view">The facility view.</param>
    /// <param name="type">Receives the manufacturing category.</param>
    /// <returns>True when a manufacturing lane is targeted.</returns>
    public bool TryGetContextManufacturingType(FacilityWindowView view, out ManufacturingType type)
    {
        FacilityWindowTab? manufacturingTab = GetContextManufacturingTab(view);
        ManufacturingType? selected = manufacturingTab.HasValue
            ? FacilityManufacturingLaneCatalog.GetManufacturingType(manufacturingTab.Value)
            : null;
        type = selected ?? ManufacturingType.None;
        return selected.HasValue;
    }

    /// <summary>
    /// Opens construction for the manufacturing lane targeted by a facility window.
    /// </summary>
    /// <param name="window">The source facility window.</param>
    public void OpenConstruction(UIWindow window)
    {
        if (!windowManager.TryGetWindowView(window, out FacilityWindowView view))
            return;

        FacilityWindowTab? manufacturingTab = GetContextManufacturingTab(view);
        if (
            !manufacturingTab.HasValue
            || !TryGetConstructionDestinationIDs(
                view,
                manufacturingTab.Value,
                out string destinationPlanetId,
                out string destinationItemId
            )
        )
        {
            return;
        }

        constructionWindowController.OpenFromFacility(
            GetPlanet(view),
            window,
            manufacturingTab.Value,
            destinationPlanetId,
            destinationItemId
        );
    }

    /// <summary>
    /// Gets construction destination identifiers for one manufacturing facility tab.
    /// </summary>
    /// <param name="view">The facility view.</param>
    /// <param name="manufacturingTab">The manufacturing facility tab.</param>
    /// <param name="destinationPlanetId">Receives the destination planet identifier.</param>
    /// <param name="destinationItemId">Receives the destination entity identifier.</param>
    /// <returns>True when the panel maps to a manufacturing category.</returns>
    public bool TryGetConstructionDestinationIDs(
        FacilityWindowView view,
        FacilityWindowTab manufacturingTab,
        out string destinationPlanetId,
        out string destinationItemId
    )
    {
        destinationPlanetId = null;
        destinationItemId = null;
        if (!TryGetSession(view, out FacilityWindowSession session))
            return false;

        ManufacturingType? type = FacilityManufacturingLaneCatalog.GetManufacturingType(
            manufacturingTab
        );
        if (!type.HasValue)
            return false;

        if (
            TryGetActiveManufacturingDestination(
                session,
                type.Value,
                out destinationPlanetId,
                out destinationItemId
            )
        )
        {
            session.SetDestination(type.Value, destinationPlanetId, destinationItemId);
        }
        else
        {
            session.GetDestination(type.Value, out destinationPlanetId, out destinationItemId);
        }

        return true;
    }

    /// <summary>
    /// Gets the status target represented by the current facility selection.
    /// </summary>
    /// <param name="view">The facility view.</param>
    /// <returns>The current status target, or null.</returns>
    public StrategyStatusTarget GetStatusTarget(FacilityWindowView view)
    {
        if (!TryGetSession(view, out FacilityWindowSession session))
            return null;

        if (session.ActiveTab == FacilityWindowTab.Manufacturing)
            return GetManufacturingStatusTarget(
                session.Planet,
                session.GetContextManufacturingTab()
            );

        Building building = session.GetStatusBuilding();
        return building == null ? null : new StrategyStatusTarget(session.Planet, building);
    }

    /// <summary>
    /// Resolves a status shortcut without using the last card pressed by the pointer.
    /// </summary>
    /// <param name="view">The facility receiving the shortcut.</param>
    /// <returns>The single selected lane or building, or null.</returns>
    internal StrategyStatusTarget GetSelectedStatusTarget(FacilityWindowView view)
    {
        if (!TryGetSession(view, out FacilityWindowSession session))
            return null;

        if (session.ActiveTab == FacilityWindowTab.Manufacturing)
            return GetManufacturingStatusTarget(
                session.Planet,
                session.GetSelectedManufacturingTab()
            );

        List<Building> selected = session.GetSelectedBuildings();
        return selected.Count == 1 ? new StrategyStatusTarget(session.Planet, selected[0]) : null;
    }

    /// <summary>
    /// Gets the current inventory selection owned by one facility window.
    /// </summary>
    /// <param name="window">The source facility window.</param>
    /// <returns>The selected buildings in display order.</returns>
    public IReadOnlyList<ISceneNode> GetContextItems(UIWindow window)
    {
        if (
            window == null
            || !windowManager.TryGetWindowView(window, out FacilityWindowView view)
            || !TryGetSession(view, out FacilityWindowSession session)
        )
            return Array.Empty<ISceneNode>();

        return session.GetSelectedBuildings().Cast<ISceneNode>().ToList();
    }

    /// <summary>
    /// Creates the current facility drag preview from selected lanes or inventory items.
    /// </summary>
    /// <param name="window">The source facility window.</param>
    /// <param name="sourceX">The pointer's source-space horizontal coordinate.</param>
    /// <param name="sourceY">The pointer's source-space vertical coordinate.</param>
    /// <param name="preview">Receives the drag preview.</param>
    /// <returns>True when every selected building supplies a drawable preview.</returns>
    public bool TryGetDragPreview(
        UIWindow window,
        int sourceX,
        int sourceY,
        out DragPreview preview
    )
    {
        preview = null;
        if (
            window == null
            || !windowManager.TryGetWindowView(window, out FacilityWindowView view)
            || !TryGetSession(view, out FacilityWindowSession session)
        )
            return false;

        if (session.ActiveTab == FacilityWindowTab.Manufacturing)
        {
            UIContext context = getUIContext();
            preview = view.CreateManufacturingPreview(
                session.SelectedCards.Count,
                FacilityWindowProjector.GetLaneHeader(context, session.Planet.OwnerFactionId, true)
            );
            return preview != null;
        }

        return view.TryCreateDragPreview(
            session.GetSelectedBuildingIndexes(),
            sourceX,
            sourceY,
            out preview
        );
    }

    /// <summary>
    /// Gets facility items selected for scrapping.
    /// </summary>
    /// <param name="view">The facility view.</param>
    /// <returns>The selected facility nodes in display order.</returns>
    public List<ISceneNode> GetScrapItems(FacilityWindowView view)
    {
        if (
            !TryGetSession(view, out FacilityWindowSession session)
            || session.ActiveTab == FacilityWindowTab.Manufacturing
        )
            return new List<ISceneNode>();

        return session.GetSelectedBuildings().Cast<ISceneNode>().ToList();
    }

    /// <summary>
    /// Gets queued or selected facility items whose construction can be stopped.
    /// </summary>
    /// <param name="view">The facility view.</param>
    /// <returns>The construction items in their current display order.</returns>
    private List<ISceneNode> GetStopConstructionItems(FacilityWindowView view)
    {
        if (!TryGetSession(view, out FacilityWindowSession session))
            return new List<ISceneNode>();

        if (
            session.ActiveTab == FacilityWindowTab.Manufacturing
            && TryGetContextManufacturingType(view, out ManufacturingType type)
            && session
                .Planet?.Planet?.GetManufacturingQueue()
                .TryGetValue(type, out List<IManufacturable> queue) == true
        )
        {
            return queue.OfType<ISceneNode>().ToList();
        }

        return session
            .GetSelectedBuildings()
            .Where(building => building.GetManufacturingStatus() == ManufacturingStatus.Building)
            .Cast<ISceneNode>()
            .ToList();
    }

    /// <summary>
    /// Clears all selection and context state for a facility view.
    /// </summary>
    /// <param name="view">The facility view.</param>
    public void ClearSelection(FacilityWindowView view)
    {
        if (TryGetSession(view, out FacilityWindowSession session))
            session.ClearSelection();
    }

    /// <summary>
    /// Selects and displays a represented facility building.
    /// </summary>
    /// <param name="view">The destination facility view.</param>
    /// <param name="target">The represented building.</param>
    /// <returns>True when the building exists in a facility inventory tab.</returns>
    public bool SelectTarget(FacilityWindowView view, Building target)
    {
        if (target == null || !TryGetSession(view, out FacilityWindowSession session))
            return false;

        FacilityWindowTab? tab = GetFacilityTab(target.GetBuildingType());
        if (!tab.HasValue)
            return false;

        return session.SelectBuilding(tab.Value, target);
    }

    /// <summary>
    /// Creates facility context commands for the current tab and pointer target.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <param name="session">The active facility session.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <returns>The available context commands.</returns>
    private List<StrategyMenuCommand> CreateContextCommands(
        Planet planet,
        FacilityWindowSession session,
        string playerFactionId
    )
    {
        FacilityWindowTab? manufacturingTab = session.GetContextManufacturingTab();
        ManufacturingType? manufacturingType = manufacturingTab.HasValue
            ? FacilityManufacturingLaneCatalog.GetManufacturingType(manufacturingTab.Value)
            : null;
        bool manufacturingTracked =
            manufacturingType.HasValue
            && idleBarTrackingActions.IsIdleBarTracked(planet, manufacturingType.Value);
        return FacilityWindowContextMenuBuilder.Build(
            planet,
            session.ActiveTab,
            session.GetContextManufacturingTab(),
            session.GetContextBuilding(),
            playerFactionId,
            idleBarTrackingActions.IsIdleBarEnabled,
            manufacturingTracked
        );
    }

    /// <summary>
    /// Resolves the production status represented by one manufacturing card.
    /// </summary>
    /// <param name="planet">The facility planet.</param>
    /// <param name="tab">The selected or clicked manufacturing lane.</param>
    /// <returns>The lane status, or null if there is no single lane.</returns>
    private static StrategyStatusTarget GetManufacturingStatusTarget(
        GalaxyMapPlanet planet,
        FacilityWindowTab? tab
    )
    {
        ManufacturingType? type = tab.HasValue
            ? FacilityManufacturingLaneCatalog.GetManufacturingType(tab.Value)
            : null;
        return type.HasValue ? new StrategyStatusTarget(planet, null, type) : null;
    }

    /// <summary>
    /// Captures the card or inventory item under a context pointer event.
    /// </summary>
    /// <param name="view">The facility view.</param>
    /// <param name="session">The active facility session.</param>
    /// <param name="eventData">The pointer event.</param>
    private static void CaptureContextTarget(
        FacilityWindowView view,
        FacilityWindowSession session,
        PointerEventData eventData
    )
    {
        if (
            view.TryGetManufacturingCardIndex(eventData, out int cardIndex)
            && FacilityManufacturingLaneCatalog.GetTab(cardIndex)
                is FacilityWindowTab manufacturingTab
        )
        {
            session.SelectManufacturingCardForContext(manufacturingTab);
            return;
        }

        if (view.TryGetInventoryItemIndex(eventData, out int itemIndex))
        {
            session.SelectBuildingForContext(itemIndex);
            return;
        }

        session.ClearContext();
    }

    /// <summary>
    /// Applies a successful targeted destination and updates related construction sessions.
    /// </summary>
    /// <param name="source">The destination targeting source.</param>
    /// <param name="target">The selected strategy target.</param>
    /// <returns>The pending accepted delivery change.</returns>
    private async Task SetManufacturingDestinationAsync(
        FacilityDestinationTargetingSource source,
        StrategyMissionTarget target
    )
    {
        if (
            target?.Planet?.Planet == null
            || !TryGetSession(source.View, out FacilityWindowSession session)
        )
            return;

        string destinationPlanetId = target.Planet.Planet.InstanceID;
        Planet producer = session.Planet?.Planet;
        if (
            producer == null
            || producer.InstanceID != source.ProducerId
            || producer.OwnerInstanceID != GetPlayerFactionID()
            || string.IsNullOrEmpty(destinationPlanetId)
        )
            return;

        ContainerNode destination =
            findVisibleNode(target.GetMoveDestination()?.GetInstanceID()) as ContainerNode;
        if (destination == null)
        {
            actions.RejectFacilityOrder();
            return;
        }

        ManufacturingType[] types = source
            .ManufacturingTabs.Select(tab =>
                FacilityManufacturingLaneCatalog.GetManufacturingType(tab).Value
            )
            .ToArray();
        GameRoot requestGame = getUIContext()?.Game;
        PlayerRequestOutcome outcome = await playerRequests.ExecuteAsync(
            new RetargetManufacturingRequest
            {
                ProducerPlanetID = producer.InstanceID,
                DestinationID = destination.InstanceID,
                ManufacturingType = types[0],
                AdditionalTypes = types.Skip(1).ToArray(),
            }
        );
        if (!ReferenceEquals(requestGame, getUIContext()?.Game))
            return;
        if (!outcome.Accepted)
        {
            actions.RejectFacilityOrder();
            return;
        }

        if (
            source.View != null
            && TryGetSession(source.View, out FacilityWindowSession currentSession)
            && ReferenceEquals(session, currentSession)
            && currentSession.Planet.Planet.InstanceID == source.ProducerId
            && currentSession.Planet.OwnerFactionId == GetPlayerFactionID()
        )
        {
            string destinationItemId = destination is Planet ? null : destination.InstanceID;
            foreach (ManufacturingType type in types)
            {
                session.SetDestination(type, destinationPlanetId, destinationItemId);
                constructionWindowController.UpdateOpenConstructionDestination(
                    source.Window,
                    type,
                    destinationPlanetId,
                    destinationItemId
                );
            }
        }

        actions.RefreshFacilityState();
    }

    /// <summary>
    /// Resets one manufacturing lane to deliver completed items to its producing planet.
    /// </summary>
    /// <param name="view">The facility view that owns the manufacturing lane.</param>
    /// <param name="type">The manufacturing category whose destination is reset.</param>
    private void ResetManufacturingDestination(FacilityWindowView view, ManufacturingType type)
    {
        if (!TryGetSession(view, out FacilityWindowSession session))
            return;

        string destinationPlanetId = session.Planet?.Planet?.InstanceID;
        if (string.IsNullOrEmpty(destinationPlanetId))
            return;

        session.SetDestination(type, destinationPlanetId, null);
        constructionWindowController.UpdateOpenConstructionDestination(
            session.Window,
            type,
            destinationPlanetId,
            null
        );
    }

    /// <summary>
    /// Gets display names for the current manufacturing destinations.
    /// </summary>
    /// <param name="session">The facility session that owns the destinations.</param>
    /// <returns>The destination label for each configured manufacturing category.</returns>
    private Dictionary<ManufacturingType, string> GetManufacturingDestinationNames(
        FacilityWindowSession session
    )
    {
        Dictionary<ManufacturingType, string> names = new Dictionary<ManufacturingType, string>();
        if (session == null)
            return names;

        foreach (
            ManufacturingType type in new[]
            {
                ManufacturingType.Ship,
                ManufacturingType.Troop,
                ManufacturingType.Building,
            }
        )
        {
            session.GetDestination(type, out string planetId, out string itemId);
            if (!string.IsNullOrEmpty(itemId) && findVisibleNode(itemId) is ISceneNode item)
            {
                names[type] = item.GetDisplayName();
                continue;
            }

            Planet planet = findVisibleNode(planetId) as Planet;
            if (planet != null)
                names[type] = planet.GetDisplayName();
        }

        return names;
    }

    /// <summary>
    /// Gets the selected delivery destination when editing an active production order.
    /// </summary>
    /// <param name="session">The facility session that identifies the producer.</param>
    /// <param name="type">The production lane.</param>
    /// <param name="destinationPlanetId">Receives the containing destination planet.</param>
    /// <param name="destinationItemId">Receives the destination container within that planet.</param>
    /// <returns>True when the active queued item has a live delivery destination.</returns>
    private bool TryGetActiveManufacturingDestination(
        FacilityWindowSession session,
        ManufacturingType type,
        out string destinationPlanetId,
        out string destinationItemId
    )
    {
        destinationPlanetId = null;
        destinationItemId = null;
        if (
            !TryGetActiveManufacturingItemNode(
                session,
                type,
                out IManufacturable current,
                out Planet destinationPlanet
            ) || current.GetManufacturingDestination() is not ContainerNode destination
        )
            return false;

        destinationPlanetId = destinationPlanet.InstanceID;
        destinationItemId = destination is Planet ? null : destination.InstanceID;
        return true;
    }

    /// <summary>
    /// Gets identifiers for the active item in one manufacturing lane and its destination planet.
    /// </summary>
    /// <param name="session">The facility session that identifies the producer.</param>
    /// <param name="type">The production lane.</param>
    /// <param name="destinationPlanetId">Receives the destination planet identifier.</param>
    /// <param name="manufacturedItemId">Receives the item under construction.</param>
    /// <returns>True when the lane contains an active item at a planet destination.</returns>
    private bool TryGetActiveManufacturingItem(
        FacilityWindowSession session,
        ManufacturingType type,
        out string destinationPlanetId,
        out string manufacturedItemId
    )
    {
        destinationPlanetId = null;
        manufacturedItemId = null;
        if (
            !TryGetActiveManufacturingItemNode(
                session,
                type,
                out IManufacturable current,
                out Planet destinationPlanet
            )
        )
        {
            return false;
        }

        destinationPlanetId = destinationPlanet.InstanceID;
        manufacturedItemId = current.InstanceID;
        return true;
    }

    /// <summary>
    /// Resolves the active scene node in one manufacturing lane and its destination planet.
    /// </summary>
    /// <param name="session">The facility session that identifies the producer.</param>
    /// <param name="type">The production lane.</param>
    /// <param name="current">Receives the item under construction.</param>
    /// <param name="destinationPlanet">Receives the planet containing its destination.</param>
    /// <returns>True when the active item and destination planet resolve.</returns>
    private bool TryGetActiveManufacturingItemNode(
        FacilityWindowSession session,
        ManufacturingType type,
        out IManufacturable current,
        out Planet destinationPlanet
    )
    {
        current = null;
        destinationPlanet = null;
        Planet producer = session?.Planet?.Planet;
        if (
            producer?.GetManufacturingQueue().TryGetValue(type, out List<IManufacturable> queue)
            != true
        )
            return false;

        IManufacturable activeItem = queue.FirstOrDefault(item =>
            item.GetManufacturingStatus() == ManufacturingStatus.Building
        );
        if (activeItem?.GetParent() is not ContainerNode destination)
            return false;

        destinationPlanet = destination as Planet ?? destination.GetParentOfType<Planet>();
        if (destinationPlanet == null)
            return false;

        current = activeItem;
        return true;
    }

    /// <summary>
    /// Handles a facility background click during strategy targeting.
    /// </summary>
    /// <param name="view">The clicked facility view.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleBackgroundClicked(FacilityWindowView view, PointerEventData eventData)
    {
        TrySelectTarget(view, null);
    }

    /// <summary>
    /// Handles a manufacturing lane pointer press.
    /// </summary>
    /// <param name="view">The source facility view.</param>
    /// <param name="cardIndex">The manufacturing lane index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleManufacturingCardPressed(
        FacilityWindowView view,
        int cardIndex,
        PointerEventData eventData
    )
    {
        FacilityWindowTab? manufacturingTab = FacilityManufacturingLaneCatalog.GetTab(cardIndex);
        if (
            !manufacturingTab.HasValue
            || eventData == null
            || !TryGetSession(view, out FacilityWindowSession session)
            || session.ActiveTab != FacilityWindowTab.Manufacturing
            || targetingController.IsTargeting
                && eventData.button == PointerEventData.InputButton.Left
        )
            return;

        session.CaptureManufacturingContext(manufacturingTab.Value);
        if (eventData.button == PointerEventData.InputButton.Right)
        {
            session.SelectManufacturingCardForContext(manufacturingTab.Value);
            session.Window.RequestContext(eventData);
        }
        else if (eventData.button == PointerEventData.InputButton.Left)
        {
            session.Window.RequestFocus();
            SelectionModifierState modifiers = getSelectionModifiers();
            // A Ctrl press on an existing selection removes the lane only on click.
            // A drag must still capture that lane and the rest of the selection.
            if (session.SelectedCards.Contains(cardIndex))
                session.ManufacturingClick.Capture(
                    manufacturingTab,
                    eventData.pointerId,
                    modifiers
                );
            else
                session.ManufacturingClick.Cancel();
            session.SelectManufacturingCardForDrag(cardIndex, modifiers);

            string factionId = GetPlayerFactionID();
            if (
                session.SelectedCards.Contains(cardIndex)
                && !string.IsNullOrEmpty(factionId)
                && session.Planet.Planet.IsDestroyed == false
                && session.Planet.Planet.OwnerInstanceID == factionId
            )
            {
                startItemDrag(
                    session.Window,
                    eventData,
                    CreateDestinationRequest(session, view, manufacturingTab.Value)
                );
            }
        }

        markDirty();
    }

    /// <summary>
    /// Handles a manufacturing lane release or targeting drop.
    /// </summary>
    /// <param name="view">The source facility view.</param>
    /// <param name="cardIndex">The manufacturing lane index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleManufacturingCardReleased(
        FacilityWindowView view,
        int cardIndex,
        PointerEventData eventData
    )
    {
        if (eventData.button != PointerEventData.InputButton.Left || TrySelectTarget(view, null))
            return;

        if (eventData.dragging || !TryGetSession(view, out FacilityWindowSession session))
            return;

        endItemDrag(eventData);
        SelectionModifierState? modifiers = session.ManufacturingClick.Complete(
            FacilityManufacturingLaneCatalog.GetTab(cardIndex),
            eventData.pointerId
        );
        if (
            modifiers is { MultiSelect: true }
            || modifiers is { HasAnyModifier: false } && session.SelectedCards.Count > 1
        )
        {
            session.SelectManufacturingCard(cardIndex, modifiers);
            markDirty();
        }
    }

    /// <summary>
    /// Handles an inventory item pointer press.
    /// </summary>
    /// <param name="view">The source facility view.</param>
    /// <param name="itemIndex">The inventory item index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleInventoryItemPressed(
        FacilityWindowView view,
        int itemIndex,
        PointerEventData eventData
    )
    {
        if (
            eventData == null
            || !TryGetSession(view, out FacilityWindowSession session)
            || session.ActiveTab == FacilityWindowTab.Manufacturing
        )
            return;

        SelectionModifierState modifiers = getSelectionModifiers();
        if (eventData.button == PointerEventData.InputButton.Left)
        {
            session.SelectionClick.Capture(
                session.GetInventoryBuilding(itemIndex)?.InstanceID,
                eventData.pointerId,
                modifiers
            );
            if (targetingController.IsTargeting)
                return;
        }
        session.CaptureBuildingContext(itemIndex);
        if (eventData.button == PointerEventData.InputButton.Right)
        {
            session.SelectBuildingForContext(itemIndex);
            session.Window.RequestContext(eventData);
        }
        else if (eventData.button == PointerEventData.InputButton.Left)
        {
            session.Window.RequestFocus();
            session.SelectBuildingForDrag(itemIndex, view.InventoryColumnCount, modifiers);
            if (
                session.IsBuildingSelected(itemIndex)
                && session.CanDragSelectedBuildings()
                && view.InventoryItemContainsDragSource(itemIndex, eventData)
            )
                startItemDrag(session.Window, eventData, null);
        }

        markDirty();
    }

    /// <summary>
    /// Handles an inventory item release or targeting drop.
    /// </summary>
    /// <param name="view">The source facility view.</param>
    /// <param name="itemIndex">The inventory item index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleInventoryItemReleased(
        FacilityWindowView view,
        int itemIndex,
        PointerEventData eventData
    )
    {
        if (
            eventData?.button != PointerEventData.InputButton.Left
            || !TryGetSession(view, out FacilityWindowSession session)
        )
            return;

        Building building = session.GetInventoryBuilding(itemIndex);
        SelectionModifierState modifiers =
            session.SelectionClick.Complete(building?.InstanceID, eventData.pointerId)
            ?? getSelectionModifiers();
        bool targetSelected = TrySelectTarget(view, building);
        endItemDrag(eventData);
        if (targetSelected || modifiers.HasAnyModifier)
            return;

        session.SelectBuilding(itemIndex, modifiers);
        markDirty();
    }

    /// <summary>
    /// Advances an active facility item drag.
    /// </summary>
    /// <param name="view">The source facility view.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleItemDragged(FacilityWindowView view, PointerEventData eventData)
    {
        if (eventData?.button == PointerEventData.InputButton.Left)
            moveItemDrag(eventData);
    }

    /// <summary>
    /// Completes an active facility item drag.
    /// </summary>
    /// <param name="view">The source facility view.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleItemDragEnded(FacilityWindowView view, PointerEventData eventData)
    {
        if (eventData?.button == PointerEventData.InputButton.Left)
            endItemDrag(eventData);
    }

    /// <summary>
    /// Opens status for a double-clicked inventory item.
    /// </summary>
    /// <param name="view">The source facility view.</param>
    /// <param name="itemIndex">The inventory item index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleInventoryItemDoubleClicked(
        FacilityWindowView view,
        int itemIndex,
        PointerEventData eventData
    )
    {
        if (
            eventData.button == PointerEventData.InputButton.Left
            && !targetingController.IsTargeting
        )
            actions.OpenFacilityStatus(GetStatusTarget(view));
    }

    /// <summary>
    /// Changes inventory tabs using their display order.
    /// </summary>
    /// <param name="view">The active facility window.</param>
    /// <param name="forward">Whether to go to the next tab.</param>
    internal void ChangeTab(FacilityWindowView view, bool forward)
    {
        if (!TryGetSession(view, out FacilityWindowSession session))
            return;
        int index = UIWindowManager.GetAdjacentTabIndex(
            (int)session.ActiveTab,
            FacilityWindowRenderData.TabCount,
            forward
        );
        HandleTabSelected(view, FacilityWindowRenderData.OrderedTabs[index]);
    }

    /// <summary>
    /// Checks whether the manufacturing lanes own vertical navigation.
    /// </summary>
    /// <param name="view">The active facility window.</param>
    /// <returns>True on the manufacturing overview.</returns>
    internal bool IsManufacturingOverview(FacilityWindowView view) =>
        TryGetSession(view, out FacilityWindowSession session)
        && session.ActiveTab == FacilityWindowTab.Manufacturing;

    /// <summary>
    /// Starts at the first lane, then moves one lane without wrapping.
    /// </summary>
    /// <param name="view">The active facility window.</param>
    /// <param name="down">Whether to move down.</param>
    internal void NavigateManufacturing(FacilityWindowView view, bool down)
    {
        if (!TryGetSession(view, out FacilityWindowSession session))
            return;
        int index = session.GetSelectedManufacturingTab() is FacilityWindowTab tab
            ? FacilityManufacturingLaneCatalog.GetCardIndex(tab) ?? -1
            : -1;
        int next =
            index < 0
                ? 0
                : SelectableListSelection.GetMovedIndex(
                    index,
                    FacilityManufacturingLaneCatalog.Count,
                    down ? 1 : -1
                );
        session.ClearSelection();
        session.SelectManufacturingCard(next);
        markDirty();
    }

    /// <summary>
    /// Changes the active facility tab and clears selection state.
    /// </summary>
    /// <param name="view">The source facility view.</param>
    /// <param name="tab">The selected facility tab.</param>
    private void HandleTabSelected(FacilityWindowView view, FacilityWindowTab tab)
    {
        if (
            !FacilityWindowRenderData.OrderedTabs.Contains(tab)
            || !TryGetSession(view, out FacilityWindowSession session)
        )
            return;

        session.SetActiveTab(tab);
        markDirty();
    }

    /// <summary>
    /// Opens the item currently under construction in one manufacturing lane.
    /// </summary>
    /// <param name="view">The requesting facility view.</param>
    /// <param name="cardIndex">The zero-based manufacturing lane index.</param>
    private void HandleManufacturingItemRequested(FacilityWindowView view, int cardIndex)
    {
        FacilityWindowTab? manufacturingTab = FacilityManufacturingLaneCatalog.GetTab(cardIndex);
        ManufacturingType? manufacturingType = manufacturingTab.HasValue
            ? FacilityManufacturingLaneCatalog.GetManufacturingType(manufacturingTab.Value)
            : null;
        if (
            !manufacturingType.HasValue
            || !TryGetSession(view, out FacilityWindowSession session)
            || !TryGetActiveManufacturingItem(
                session,
                manufacturingType.Value,
                out string destinationPlanetId,
                out string manufacturedItemId
            )
        )
        {
            return;
        }

        actions.OpenFacilityManufacturedItem(
            destinationPlanetId,
            manufacturedItemId,
            session.Window.X,
            session.Window.Y
        );
    }

    /// <summary>
    /// Releases subscriptions and state for a destroyed facility view.
    /// </summary>
    /// <param name="view">The destroyed facility view.</param>
    private void HandleViewDestroyed(FacilityWindowView view)
    {
        if (ReferenceEquals(view, null) || !boundViews.Remove(view))
            return;

        view.BackgroundClicked -= HandleBackgroundClicked;
        view.Destroyed -= HandleViewDestroyed;
        view.InventoryItemDoubleClicked -= HandleInventoryItemDoubleClicked;
        view.ItemDragged -= HandleItemDragged;
        view.ItemDragEnded -= HandleItemDragEnded;
        view.InventoryItemPressed -= HandleInventoryItemPressed;
        view.InventoryItemReleased -= HandleInventoryItemReleased;
        view.ManufacturingCardPressed -= HandleManufacturingCardPressed;
        view.ManufacturingCardReleased -= HandleManufacturingCardReleased;
        view.ManufacturingItemRequested -= HandleManufacturingItemRequested;
        view.TabSelected -= HandleTabSelected;
        sessions.Remove(view);
    }

    /// <summary>
    /// Attempts to complete strategy targeting from a facility view.
    /// </summary>
    /// <param name="view">The source facility view.</param>
    /// <param name="item">The selected item, or null for the represented planet.</param>
    /// <returns>True when an active targeting request accepted the target.</returns>
    private bool TrySelectTarget(FacilityWindowView view, ISceneNode item)
    {
        return targetingController.IsTargeting
            && TryGetSession(view, out FacilityWindowSession session)
            && session.Planet?.Planet != null
            && targetingController.TrySelectTarget(
                new StrategyMissionTarget(session.Planet, item ?? session.Planet.Planet)
            );
    }

    /// <summary>
    /// Maps a facility building type to its inventory tab.
    /// </summary>
    /// <param name="buildingType">The building type.</param>
    /// <returns>The matching inventory tab, or null.</returns>
    private static FacilityWindowTab? GetFacilityTab(BuildingType buildingType)
    {
        return buildingType switch
        {
            BuildingType.Shipyard => FacilityWindowTab.Shipyards,
            BuildingType.TrainingFacility => FacilityWindowTab.Training,
            BuildingType.ConstructionFacility => FacilityWindowTab.Construction,
            BuildingType.Refinery => FacilityWindowTab.Refineries,
            BuildingType.Mine => FacilityWindowTab.Mines,
            _ => null,
        };
    }

    /// <summary>
    /// Gets a bound facility session.
    /// </summary>
    /// <param name="view">The facility view.</param>
    /// <param name="session">Receives the bound session.</param>
    /// <returns>True when the view has a bound session.</returns>
    private bool TryGetSession(FacilityWindowView view, out FacilityWindowSession session)
    {
        if (view == null)
        {
            session = null;
            return false;
        }

        return sessions.TryGetValue(view, out session);
    }

    /// <summary>
    /// Returns the controller-owned session for an initialized facility view.
    /// </summary>
    /// <param name="view">The initialized facility view.</param>
    /// <returns>The session owned by the view.</returns>
    private FacilityWindowSession GetSession(FacilityWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (sessions.TryGetValue(view, out FacilityWindowSession session))
            return session;

        throw new InvalidOperationException($"{view.name} has not been initialized.");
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
    /// Verifies action routing before a facility view is bound.
    /// </summary>
    private void EnsureInitialized()
    {
        if (
            actions == null
            || confirmationActions == null
            || idleBarTrackingActions == null
            || startItemDrag == null
            || moveItemDrag == null
            || endItemDrag == null
        )
            throw new InvalidOperationException(
                $"{nameof(FacilityWindowController)} must be initialized before use."
            );
    }

    /// <summary>
    /// Identifies the facility window and lane that began destination targeting.
    /// </summary>
    internal sealed class FacilityDestinationTargetingSource : IStrategyTargetingSource
    {
        private const int _dropThreshold = 3;
        private PointerEventData pointer;
        private StrategyPointerPositionResolver resolvePosition;
        private Vector2Int dragOrigin;

        StrategyMenuAction IStrategyTargetingSource.Action => StrategyMenuAction.Destination;

        public UIWindow Window { get; }

        public FacilityWindowView View { get; }

        public string ProducerId { get; }

        public IReadOnlyList<FacilityWindowTab> ManufacturingTabs { get; }

        /// <summary>
        /// Creates a facility destination targeting source.
        /// </summary>
        /// <param name="window">The source facility window.</param>
        /// <param name="view">The source facility view.</param>
        /// <param name="producerId">The planet selected when targeting began.</param>
        /// <param name="manufacturingTabs">The selected manufacturing lanes.</param>
        public FacilityDestinationTargetingSource(
            UIWindow window,
            FacilityWindowView view,
            string producerId,
            IReadOnlyList<FacilityWindowTab> manufacturingTabs
        )
        {
            Window = window;
            View = view;
            ProducerId = producerId;
            ManufacturingTabs = manufacturingTabs;
        }

        /// <summary>
        /// Captures the first movement in strategy coordinates before window drop dispatch.
        /// </summary>
        /// <param name="eventData">The live pointer used for this gesture.</param>
        /// <param name="resolver">Converts the release position to strategy coordinates.</param>
        /// <param name="x">First horizontal coordinate.</param>
        /// <param name="y">First vertical coordinate.</param>
        internal void BeginDrag(
            PointerEventData eventData,
            StrategyPointerPositionResolver resolver,
            int x,
            int y
        )
        {
            pointer = eventData;
            resolvePosition = resolver;
            dragOrigin = new Vector2Int(x, y);
        }

        /// <summary>
        /// Checks the original overview release distance independently on each axis.
        /// </summary>
        /// <returns>True for menu targeting or a release beyond the drag origin.</returns>
        internal bool CanDrop()
        {
            return pointer == null
                || resolvePosition(pointer, pointer.position, out int x, out int y)
                    && (
                        Math.Abs(x - dragOrigin.x) > _dropThreshold
                        || Math.Abs(y - dragOrigin.y) > _dropThreshold
                    );
        }
    }
}
