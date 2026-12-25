using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Units;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Performs game-level and shared-window actions requested by the fleet feature.
/// </summary>
public interface IFleetWindowActions : IOfficerCommandActions
{
    /// <summary>
    /// Opens Encyclopedia information for one selected fleet item.
    /// </summary>
    /// <param name="items">The selected items.</param>
    void OpenFleetEncyclopediaWindow(IReadOnlyList<ISceneNode> items);

    /// <summary>
    /// Opens status information for one selected fleet item.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    void OpenFleetStatusWindow(StrategyStatusTarget target);

    /// <summary>
    /// Opens the completed planetary combat result.
    /// </summary>
    /// <param name="report">The faction-visible combat report.</param>
    void OpenFleetBattleResult(CombatReport report);
}

/// <summary>
/// Owns fleet-window sessions, selection, targeting, and semantic command routing.
/// </summary>
public sealed class FleetWindowController
    : IStrategyShortcutProvider,
        IContextMenuReceiver,
        ITargetingReceiver,
        ITargetingSubmissionReceiver,
        ITargetingUndoReceiver
{
    private readonly HashSet<FleetWindowView> boundViews = new HashSet<FleetWindowView>();
    private readonly StrategyFleetCommandController fleetCommandController;
    private readonly IPlayerRequestDispatcher playerRequests;
    private readonly Func<SelectionModifierState> getSelectionModifiers;
    private readonly Func<UIContext> getUIContext;
    private readonly Func<int, int, Vector2Int> getWindowPosition;
    private readonly Action markDirty;
    private readonly FleetWindowProjector projector;
    private readonly Action renderSelectionRoutes;
    private readonly Dictionary<FleetWindowView, FleetWindowSession> sessions =
        new Dictionary<FleetWindowView, FleetWindowSession>();
    private readonly TargetingController targetingController;
    private readonly StrategyWindowLayerView windowLayer;
    private readonly UIWindowManager windowManager;
    private Action<PointerEventData> endItemDrag;
    private IFleetWindowActions actions;
    private IStrategyWindowCommandActions commandActions;
    private IStrategyConfirmationActions confirmationActions;
    private IIdleBarTrackingActions idleBarTrackingActions;
    private Action<PointerEventData> moveItemDrag;
    private Action<UIWindow, PointerEventData> startItemDrag;

    /// <summary>
    /// Creates the fleet feature controller with its shared interaction dependencies.
    /// </summary>
    /// <param name="fleetCommandController">Executes shared fleet mutations.</param>
    /// <param name="playerRequests">Completes player orders through the session action boundary.</param>
    /// <param name="getUIContext">Returns the current strategy presentation context.</param>
    /// <param name="targetingController">Owns the active strategy targeting request.</param>
    /// <param name="windowLayer">Provides the authored fleet prefab and normal window layer.</param>
    /// <param name="windowManager">Owns strategy-window creation, focus, and registration.</param>
    /// <param name="getWindowPosition">Clamps a requested fleet-window placement.</param>
    /// <param name="markDirty">Invalidates strategy presentation after window changes.</param>
    /// <param name="getSelectionModifiers">Returns the configured modifiers currently held.</param>
    /// <param name="renderSelectionRoutes">Refreshes waypoint overlays after fleet selection changes.</param>
    public FleetWindowController(
        StrategyFleetCommandController fleetCommandController,
        IPlayerRequestDispatcher playerRequests,
        Func<UIContext> getUIContext,
        TargetingController targetingController,
        StrategyWindowLayerView windowLayer,
        UIWindowManager windowManager,
        Func<int, int, Vector2Int> getWindowPosition,
        Action markDirty,
        Func<SelectionModifierState> getSelectionModifiers = null,
        Action renderSelectionRoutes = null
    )
    {
        this.fleetCommandController =
            fleetCommandController
            ?? throw new ArgumentNullException(nameof(fleetCommandController));
        this.playerRequests =
            playerRequests ?? throw new ArgumentNullException(nameof(playerRequests));
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
        projector = new FleetWindowProjector(
            getUIContext,
            () =>
                AppBootstrap
                    .Instance?.GetUserSettingsManager()
                    ?.Settings?.UserInterface?.ShowUnitCardStats
                ?? false
        );
        this.targetingController =
            targetingController ?? throw new ArgumentNullException(nameof(targetingController));
        this.windowLayer = windowLayer ?? throw new ArgumentNullException(nameof(windowLayer));
        this.windowManager =
            windowManager ?? throw new ArgumentNullException(nameof(windowManager));
        this.getWindowPosition =
            getWindowPosition ?? throw new ArgumentNullException(nameof(getWindowPosition));
        this.markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
        this.getSelectionModifiers = getSelectionModifiers ?? (() => default);
        this.renderSelectionRoutes = renderSelectionRoutes ?? (() => { });
    }

    /// <summary>
    /// Supplies fleet command and interaction actions after the strategy controller graph is constructed.
    /// </summary>
    /// <param name="windowActions">The feature-specific fleet actions.</param>
    /// <param name="windowCommandActions">The shared mission and movement actions.</param>
    /// <param name="windowConfirmationActions">The shared confirmation actions.</param>
    /// <param name="trackingActions">Reads and changes idle-bar tracking state.</param>
    /// <param name="beginItemDrag">Begins a strategy item-drag candidate.</param>
    /// <param name="continueItemDrag">Advances the active strategy item drag.</param>
    /// <param name="completeItemDrag">Completes the active strategy item drag.</param>
    public void Initialize(
        IFleetWindowActions windowActions,
        IStrategyWindowCommandActions windowCommandActions,
        IStrategyConfirmationActions windowConfirmationActions,
        IIdleBarTrackingActions trackingActions,
        Action<UIWindow, PointerEventData> beginItemDrag,
        Action<PointerEventData> continueItemDrag,
        Action<PointerEventData> completeItemDrag
    )
    {
        actions = windowActions ?? throw new ArgumentNullException(nameof(windowActions));
        commandActions =
            windowCommandActions ?? throw new ArgumentNullException(nameof(windowCommandActions));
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
    /// Starts a fleet-window session for one authored view and planet projection.
    /// </summary>
    /// <param name="view">The destination fleet view.</param>
    /// <param name="window">The owning window shell.</param>
    /// <param name="planet">The represented strategy planet.</param>
    /// <returns>True when a valid session was created.</returns>
    public bool TryInitializeWindow(FleetWindowView view, UIWindow window, GalaxyMapPlanet planet)
    {
        if (view == null || window == null || planet?.Planet == null)
            return false;

        BindWindow(view);
        sessions[view] = new FleetWindowSession(
            planet,
            window,
            getSelectionModifiers,
            () => getUIContext()?.GetPlayerFactionInstanceID()
        );
        return true;
    }

    /// <summary>
    /// Opens or focuses the fleet window for a planet.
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

        FleetWindowView existing = windowManager.FindWindowView<FleetWindowView>(view =>
            sessions.TryGetValue(view, out FleetWindowSession session)
            && session.Planet?.Planet?.InstanceID == planet.Planet.InstanceID
        );
        if (existing != null && sessions.TryGetValue(existing, out FleetWindowSession session))
        {
            windowManager.Focus(session.Window);
            return session.Window;
        }

        Vector2Int position = getWindowPosition(sourceX, sourceY);
        UIWindow window = windowLayer.CreatePlanetWindow(
            windowManager,
            windowLayer.FleetWindowPrefab,
            $"FleetWindow-{planet.Planet.GetDisplayName()}",
            position,
            out FleetWindowView view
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
    /// Renders every registered fleet window.
    /// </summary>
    public void RenderWindows()
    {
        windowManager.ForEachWindow<FleetWindowView>(
            (window, view) => RenderWindow(view, window, window.ActiveWindow)
        );
    }

    /// <summary>
    /// Projects current domain state and renders one fleet window.
    /// </summary>
    /// <param name="view">The destination fleet view.</param>
    /// <param name="window">The owning window shell.</param>
    /// <param name="active">Whether the window currently has focus.</param>
    public void RenderWindow(FleetWindowView view, UIWindow window, bool active)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (window == null)
            throw new ArgumentNullException(nameof(window));

        FleetWindowSession session = GetSession(view);
        session.Reconcile();
        FactionTheme factionTheme = getUIContext()
            ?.GetTheme(session.SelectedFleet?.OwnerInstanceID ?? session.Planet.OwnerFactionId);
        view.ApplyLayout(factionTheme?.StrategyWindows?.Fleet?.Layout);
        view.Render(projector.Build(session, window, active));
        session.AwaitingRender = false;
        windowManager.ApplyInterfaceLayers(view.gameObject, factionTheme?.InterfaceLayers);
    }

    /// <summary>
    /// Gets the planet represented by one fleet view.
    /// </summary>
    /// <param name="view">The fleet view.</param>
    /// <returns>The represented planet, or null.</returns>
    public GalaxyMapPlanet GetPlanet(FleetWindowView view)
    {
        return view != null && sessions.TryGetValue(view, out FleetWindowSession session)
            ? session.Planet
            : null;
    }

    /// <summary>
    /// Replaces one stale planet projection while preserving local UI state.
    /// </summary>
    /// <param name="view">The fleet view.</param>
    /// <param name="planet">The fresh strategy planet projection.</param>
    public void ReconcileWindow(FleetWindowView view, GalaxyMapPlanet planet)
    {
        if (
            view != null
            && planet?.Planet != null
            && sessions.TryGetValue(view, out FleetWindowSession session)
        )
        {
            session.RebindPlanet(planet);
        }
    }

    /// <summary>
    /// Selects the fleet and detail tab containing a Finder result.
    /// </summary>
    /// <param name="view">The destination fleet view.</param>
    /// <param name="row">The Finder row to select.</param>
    /// <returns>True when the result belongs to this fleet session.</returns>
    public bool SelectFinderTarget(FleetWindowView view, FinderWindowRow row)
    {
        return row != null && SelectTarget(view, row.Node ?? row.Fleet);
    }

    /// <summary>
    /// Selects the fleet and detail tab containing one scene node.
    /// </summary>
    /// <param name="view">The destination fleet view.</param>
    /// <param name="target">The target scene node.</param>
    /// <returns>True when the target belongs to this fleet session.</returns>
    public bool SelectTarget(FleetWindowView view, ISceneNode target)
    {
        if (
            view == null
            || target == null
            || !sessions.TryGetValue(view, out FleetWindowSession session)
        )
            return false;

        if (!session.SelectTarget(target, GetTargetTab(target)))
            return false;

        return true;
    }

    /// <summary>
    /// Gets the selected detail tab for a fleet view.
    /// </summary>
    /// <param name="view">The fleet view.</param>
    /// <returns>The selected tab, or the capital-ships tab when no session exists.</returns>
    internal FleetWindowTab GetActiveTab(FleetWindowView view)
    {
        return view != null && sessions.TryGetValue(view, out FleetWindowSession session)
            ? session.ActiveTab
            : FleetWindowTab.CapitalShips;
    }

    /// <summary>
    /// Gets the selected fleet-row index for a fleet view.
    /// </summary>
    /// <param name="view">The fleet view.</param>
    /// <returns>The selected fleet-row index, or -1 when no session exists.</returns>
    internal int GetSelectedFleetIndex(FleetWindowView view)
    {
        return view != null && sessions.TryGetValue(view, out FleetWindowSession session)
            ? session.SelectedFleetIndex
            : -1;
    }

    /// <summary>
    /// Gets the fleet identities selected across the open fleet windows.
    /// </summary>
    /// <returns>The selected fleet instance identifiers.</returns>
    public IReadOnlyCollection<string> GetSelectedFleetInstanceIds()
    {
        HashSet<string> fleetInstanceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (FleetWindowSession session in sessions.Values)
        {
            foreach (int index in session.SelectedFleetItems)
            {
                if (index >= 0 && index < session.Fleets.Count)
                    fleetInstanceIds.Add(session.Fleets[index].InstanceID);
            }

            if (session.SelectedFleet != null)
                fleetInstanceIds.Add(session.SelectedFleet.InstanceID);
        }

        return fleetInstanceIds;
    }

    /// <summary>
    /// Gets the scene nodes targeted by the current context or drag selection.
    /// </summary>
    /// <param name="window">The source fleet window.</param>
    /// <returns>The selected scene nodes in visual order.</returns>
    public List<ISceneNode> GetContextItems(UIWindow window)
    {
        return TryGetSession(window, out _, out FleetWindowSession session)
            ? session.GetContextItems()
            : new List<ISceneNode>();
    }

    /// <summary>
    /// Creates the drag preview for the selected fleet rows or detail cards under one press.
    /// </summary>
    /// <param name="window">The source fleet window.</param>
    /// <param name="sourceX">The pointer's source-space horizontal coordinate.</param>
    /// <param name="sourceY">The pointer's source-space vertical coordinate.</param>
    /// <param name="preview">Receives the drag preview.</param>
    /// <returns>True when the pressed item belongs to a drawable selection.</returns>
    public bool TryGetDragPreview(
        UIWindow window,
        int sourceX,
        int sourceY,
        out DragPreview preview
    )
    {
        preview = null;
        if (!TryGetSession(window, out FleetWindowView view, out FleetWindowSession session))
            return false;

        if (
            session.ContextFleetIndex >= 0
            && session.SelectedFleetItems.Contains(session.ContextFleetIndex)
        )
        {
            return view.TryCreateFleetDragPreview(
                session.SelectedFleetItems,
                sourceX,
                sourceY,
                out preview
            );
        }

        return session.ContextDetailItemIndex >= 0
            && session.SelectedDetailItems.Contains(session.ContextDetailItemIndex)
            && view.TryCreateDetailDragPreview(
                session.SelectedDetailItems,
                sourceX,
                sourceY,
                out preview
            );
    }

    /// <summary>
    /// Resolves the single current status target for one fleet window.
    /// </summary>
    /// <param name="window">The source fleet window.</param>
    /// <returns>The status target, or null when selection is not singular.</returns>
    public StrategyStatusTarget GetStatusTarget(UIWindow window)
    {
        if (!TryGetSession(window, out _, out FleetWindowSession session))
            return null;

        List<ISceneNode> items = session.GetContextItems();
        return items.Count == 1 ? new StrategyStatusTarget(session.Planet, items[0]) : null;
    }

    /// <summary>
    /// Clears selection and transient pointer state owned by one fleet window.
    /// </summary>
    /// <param name="window">The source fleet window.</param>
    public void ClearSelection(UIWindow window)
    {
        if (!TryGetSession(window, out _, out FleetWindowSession session))
            return;

        session.ClearItemSelection();
    }

    /// <summary>
    /// Builds and opens the fleet context menu for one provider request.
    /// </summary>
    /// <param name="context">The shared context-menu provider state.</param>
    /// <param name="request">Receives the command request.</param>
    /// <param name="width">Receives the authored menu width.</param>
    /// <returns>True when the request belongs to a fleet window.</returns>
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
            || !windowManager.TryGetWindowView(context.Window, out FleetWindowView view)
            || !sessions.TryGetValue(view, out FleetWindowSession session)
        )
            return false;

        ISceneNode hit = GetPointerItem(view, session, context.EventData, out bool fleetRow);
        if (hit == null)
            session.ClearContext();
        else if (fleetRow)
            session.CaptureFleetListContext(hit);
        else
            session.CaptureContext(hit);

        request = CreateContextMenuRequest(
            context.Window,
            context.X,
            context.Y,
            session.GetContextItems(),
            session.Planet
        );
        width = GetContextMenuWidth(request.Commands, context.Layout);
        return true;
    }

    /// <summary>
    /// Checks for a deliberate selection or a pending redraw of the fleet lists.
    /// </summary>
    /// <param name="window">The window receiving the shortcut.</param>
    /// <returns>True when a pointer index must not be used.</returns>
    bool IStrategyShortcutProvider.RequiresShortcutSelection(UIWindow window) =>
        TryGetSession(window, out _, out FleetWindowSession session)
        && (session.AwaitingRender || session.HasExplicitSelection);

    /// <summary>
    /// Builds commands for selected or hovered fleet rows and detail cards.
    /// </summary>
    /// <param name="window">The window receiving the shortcut.</param>
    /// <param name="pointer">The hovered item, or null for the selection.</param>
    /// <param name="x">The horizontal targeting position.</param>
    /// <param name="y">The vertical targeting position.</param>
    /// <returns>The command request, or null when no row or card was found.</returns>
    ContextMenuRequest IStrategyShortcutProvider.CreateShortcutRequest(
        UIWindow window,
        PointerEventData pointer,
        int x,
        int y
    )
    {
        if (!TryGetSession(window, out FleetWindowView view, out FleetWindowSession session))
            return null;

        List<ISceneNode> items;
        if (pointer == null)
            items = session.GetSelectedItems();
        else
        {
            if (session.AwaitingRender)
                return null;
            ISceneNode hovered = GetPointerItem(view, session, pointer, out bool fleetRow);
            if (hovered == null)
                return null;
            items = session.ResolveCurrentItems(new[] { hovered }, fleetRow);
        }
        return items.Count == 0
            ? null
            : CreateContextMenuRequest(window, x, y, items, session.Planet);
    }

    /// <summary>
    /// Builds the normal fleet context menu for a directly supplied fleet.
    /// </summary>
    /// <param name="planet">The strategy planet containing the fleet.</param>
    /// <param name="fleet">The fleet represented by the menu.</param>
    /// <param name="hotspotX">The source-space horizontal menu position.</param>
    /// <param name="hotspotY">The source-space vertical menu position.</param>
    /// <returns>The normal fleet context-menu request.</returns>
    internal ContextMenuRequest CreateContextMenuForFleet(
        GalaxyMapPlanet planet,
        Fleet fleet,
        int hotspotX,
        int hotspotY
    )
    {
        if (planet?.Planet == null)
            throw new ArgumentNullException(nameof(planet));
        if (fleet == null)
            throw new ArgumentNullException(nameof(fleet));

        return CreateContextMenuRequest(null, hotspotX, hotspotY, new[] { fleet }, planet);
    }

    /// <summary>
    /// Builds the shared fleet command set and captures its immutable selection.
    /// </summary>
    /// <param name="window">The originating fleet window, when one exists.</param>
    /// <param name="hotspotX">The source-space horizontal menu position.</param>
    /// <param name="hotspotY">The source-space vertical menu position.</param>
    /// <param name="items">The selected fleet-window entities.</param>
    /// <param name="planet">The planet containing the requested units.</param>
    /// <returns>The normal fleet context-menu request.</returns>
    private ContextMenuRequest CreateContextMenuRequest(
        UIWindow window,
        int hotspotX,
        int hotspotY,
        IReadOnlyList<ISceneNode> items,
        GalaxyMapPlanet planet
    )
    {
        StrategyStatusTarget statusTarget =
            items.Count == 1 ? new StrategyStatusTarget(planet, items[0]) : null;
        string playerFactionId = getUIContext()?.GetPlayerFactionInstanceID();
        Planet targetPlanet = GetFleetCommandTargetPlanet(window, items.OfType<Fleet>().ToList());
        List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
            items,
            StrategyContextMenuAvailability.PlayerControlsItems(items, playerFactionId),
            StrategyContextMenuAvailability.CanMoveItems(items, playerFactionId),
            StrategyContextMenuAvailability.CanCreateMission(items, playerFactionId),
            confirmationActions.CanRetire(items),
            fleetCommandController.CanExecutePlanetaryCombat(
                items,
                targetPlanet,
                StrategyMenuAction.BombardMilitaryFacilities
            ),
            fleetCommandController.CanExecutePlanetaryCombat(
                items,
                targetPlanet,
                StrategyMenuAction.DestroyPlanet
            ),
            fleetCommandController.CanExecutePlanetaryCombat(
                items,
                targetPlanet,
                StrategyMenuAction.PlanetaryAssault
            )
        );
        ISceneNode trackingItem = items.Count == 1 ? items[0] : null;
        if (
            StrategyContextMenuAvailability.CanToggleIdleBarTracking(
                trackingItem,
                playerFactionId,
                idleBarTrackingActions?.IsIdleBarEnabled == true
            )
        )
        {
            commands.Add(
                new StrategyMenuCommand(
                    StrategyMenuAction.ToggleIdleBarTracking,
                    "Tracked",
                    true,
                    idleBarTrackingActions.IsIdleBarTracked(trackingItem)
                        ? StrategyContextMenuIconKeys.CheckMark
                        : StrategyContextMenuIconKeys.None
                )
            );
        }
        FleetContextMenuSource source = new FleetContextMenuSource(
            window,
            hotspotX,
            hotspotY,
            items,
            statusTarget
        );
        return new ContextMenuRequest(source, commands.Cast<IContextMenuCommand>().ToList(), this);
    }

    /// <summary>
    /// Selects the authored fleet menu width for one command set.
    /// </summary>
    /// <param name="commands">The projected menu commands.</param>
    /// <param name="layout">The authored strategy context-menu layout.</param>
    /// <returns>The source-space menu width.</returns>
    internal static int GetContextMenuWidth(
        IReadOnlyList<IContextMenuCommand> commands,
        StrategyContextMenuLayout layout
    )
    {
        bool hasBombardment =
            commands
                ?.OfType<StrategyMenuCommand>()
                .Any(command => command.Action == StrategyMenuAction.PlanetaryBombardment) == true;
        return hasBombardment ? layout.FleetBombardmentMenuWidth : layout.FleetMenuWidth;
    }

    /// <summary>
    /// Routes one selected fleet context-menu command.
    /// </summary>
    /// <param name="request">The completed shared context-menu request.</param>
    /// <param name="command">The selected command.</param>
    public async void OnContextMenuCommandSelected(
        ContextMenuRequest request,
        IContextMenuCommand command
    )
    {
        if (
            request?.Source is not FleetContextMenuSource source
            || command is not StrategyMenuCommand menuCommand
        )
            return;

        switch (menuCommand.Action)
        {
            case StrategyMenuAction.CommandNone:
            case StrategyMenuAction.CommandCommander:
            case StrategyMenuAction.CommandAdmiral:
            case StrategyMenuAction.CommandGeneral:
                if (menuCommand.Action.TryGetOfficerRank(out OfficerRank rank))
                    await actions.TrySetOfficerCommandAsync(source.Items, rank);
                break;
            case StrategyMenuAction.ToggleIdleBarTracking:
                if (source.Items.Count == 1)
                    idleBarTrackingActions.ToggleIdleBarTracking(source.Items[0]);
                break;
            case StrategyMenuAction.BombardMilitaryFacilities:
            case StrategyMenuAction.BombardCivilianFacilities:
            case StrategyMenuAction.GeneralBombardment:
            case StrategyMenuAction.DestroyPlanet:
            case StrategyMenuAction.PlanetaryAssault:
                await TryExecutePlanetaryCombatAsync(
                    source.Window,
                    source.Items,
                    menuCommand.Action
                );
                break;
            case StrategyMenuAction.Encyclopedia:
                actions.OpenFleetEncyclopediaWindow(source.Items);
                break;
            case StrategyMenuAction.Status:
                actions.OpenFleetStatusWindow(source.StatusTarget);
                break;
            case StrategyMenuAction.Rename:
                BeginRename(source);
                break;
            case StrategyMenuAction.Scrap:
                confirmationActions.OpenScrapConfirmWindow(source.Window, source.Items);
                break;
            case StrategyMenuAction.Stop:
                confirmationActions.OpenStopConstructionConfirmWindow(source.Window, source.Items);
                break;
            case StrategyMenuAction.Retire:
                confirmationActions.OpenRetireConfirmWindow(source.Window, source.Items);
                break;
            case StrategyMenuAction.CreateFleet:
                await TryCreateFleetFromCapitalShipsAsync(source.Window, source.Items);
                break;
            case StrategyMenuAction.WaypointMove
                when source.Items?.OfType<Fleet>().Any(fleet => fleet.HasWaypoints()) == true:
                targetingController.Cancel();
                await commandActions.ClearFleetWaypointsAsync(source.Items);
                break;
            case StrategyMenuAction.CreateMission:
            case StrategyMenuAction.Move:
            case StrategyMenuAction.MoveConfirm:
            case StrategyMenuAction.WaypointMove:
                targetingController.Begin(
                    new TargetingRequest(
                        StrategyWindowTargetingSource.GetPrompt(menuCommand.Action),
                        new StrategyWindowTargetingSource(
                            source.Window,
                            menuCommand.Action,
                            source.HotspotX,
                            source.HotspotY,
                            source.Items
                        ),
                        this,
                        remainsActiveAfterSelection: menuCommand.Action
                            == StrategyMenuAction.WaypointMove
                    ),
                    source.HotspotX,
                    source.HotspotY
                );
                break;
        }
    }

    /// <summary>
    /// Creates a new fleet from a controlled capital-ship selection.
    /// </summary>
    /// <param name="sourceWindow">The requesting fleet window.</param>
    /// <param name="items">The selected capital ships.</param>
    /// <returns>True when a fleet was created.</returns>
    private async Task<bool> TryCreateFleetFromCapitalShipsAsync(
        UIWindow sourceWindow,
        IReadOnlyList<ISceneNode> items
    )
    {
        GameRoot requestGame = getUIContext()?.Game;
        if (!await fleetCommandController.TryCreateFleetFromCapitalShipsAsync(items))
            return false;

        if (
            windowLayer != null
            && ReferenceEquals(requestGame, getUIContext()?.Game)
            && new HashSet<string>(
                items.Select(item => item?.InstanceID),
                StringComparer.Ordinal
            ).SetEquals(GetContextItems(sourceWindow).Select(item => item?.InstanceID))
        )
        {
            ClearSelection(sourceWindow);
        }
        return true;
    }

    /// <summary>
    /// Executes planetary combat for the selected fleets.
    /// </summary>
    /// <param name="sourceWindow">The requesting fleet window.</param>
    /// <param name="items">The selected fleets.</param>
    /// <param name="action">The selected planetary combat action.</param>
    /// <returns>True when planetary combat was executed.</returns>
    private async Task<bool> TryExecutePlanetaryCombatAsync(
        UIWindow sourceWindow,
        IReadOnlyList<ISceneNode> items,
        StrategyMenuAction action
    )
    {
        List<Fleet> fleets = items?.OfType<Fleet>().ToList() ?? new List<Fleet>();
        if (fleets.Count == 0)
            return false;

        Planet targetPlanet = GetFleetCommandTargetPlanet(sourceWindow, fleets);
        if (targetPlanet == null)
            return false;

        GameRoot requestGame = getUIContext()?.Game;
        CombatReport report = await fleetCommandController.ExecutePlanetaryCombatAsync(
            items,
            targetPlanet,
            action
        );
        if (report == null)
            return false;

        if (windowLayer != null && ReferenceEquals(requestGame, getUIContext()?.Game))
        {
            actions.OpenFleetBattleResult(report);
        }
        return true;
    }

    /// <summary>
    /// Resolves the authoritative planet targeted by a fleet combat command.
    /// </summary>
    /// <param name="sourceWindow">The requesting fleet window.</param>
    /// <param name="fleets">The selected fleets.</param>
    /// <returns>The authoritative target planet, or null.</returns>
    private Planet GetFleetCommandTargetPlanet(UIWindow sourceWindow, IReadOnlyList<Fleet> fleets)
    {
        Planet fleetPlanet = fleets
            ?.Select(fleet => fleet?.GetParentOfType<Planet>())
            .FirstOrDefault(planet => planet != null);
        if (fleetPlanet != null)
            return fleetPlanet;

        if (!TryGetSession(sourceWindow, out _, out FleetWindowSession session))
            return null;

        return session.Planet?.Planet;
    }

    /// <summary>
    /// Handles context-menu cancellation without changing fleet selection.
    /// </summary>
    /// <param name="request">The canceled context-menu request.</param>
    public void OnContextMenuCancelled(ContextMenuRequest request) { }

    /// <summary>
    /// Routes a completed fleet targeting request to its game-level action.
    /// </summary>
    /// <param name="request">The completed targeting request.</param>
    /// <param name="target">The selected target.</param>
    public void OnTargetSelected(TargetingRequest request, object target)
    {
        if (
            request?.Source is not StrategyWindowTargetingSource source
            || target is not StrategyMissionTarget missionTarget
        )
            return;

        commandActions.ExecuteTargetedCommand(source, missionTarget);
    }

    /// <summary>
    /// Handles targeting cancellation without changing fleet selection.
    /// </summary>
    /// <param name="request">The canceled targeting request.</param>
    public void OnTargetingCancelled(TargetingRequest request) { }

    /// <summary>
    /// Commits the active fleet waypoint plan when Enter is pressed.
    /// </summary>
    /// <param name="request">The active targeting request.</param>
    /// <returns>True when the complete route was committed.</returns>
    public async Task<bool> TrySubmitTargetingAsync(TargetingRequest request)
    {
        return request?.Source is StrategyWindowTargetingSource source
            && await commandActions.TryCommitFleetWaypointPlanAsync(source);
    }

    /// <summary>
    /// Removes the newest planned fleet waypoint when Escape is pressed.
    /// </summary>
    /// <param name="request">The active targeting request.</param>
    /// <returns>True when targeting should remain active after the undo.</returns>
    public bool TryUndoTargeting(TargetingRequest request)
    {
        return request?.Source is StrategyWindowTargetingSource source
            && commandActions.TryUndoFleetWaypointPlan(source);
    }

    /// <summary>
    /// Subscribes to one authored fleet view exactly once.
    /// </summary>
    /// <param name="view">The fleet view to bind.</param>
    private void BindWindow(FleetWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        EnsureInitialized();
        if (!boundViews.Add(view))
            return;

        view.Destroyed += HandleViewDestroyed;
        view.DetailItemDoubleClicked += HandleItemDoubleClicked;
        view.DetailItemDropped += HandleDetailItemDropped;
        view.DetailItemPressed += HandleDetailItemPressed;
        view.DetailItemReleased += HandleDetailItemReleased;
        view.FleetDestinationDropped += HandleFleetDestinationDropped;
        view.FleetListDropped += HandleFleetListDropped;
        view.FleetRowDoubleClicked += HandleFleetRowDoubleClicked;
        view.FleetRowDropped += HandleFleetRowDropped;
        view.FleetRowPressed += HandleFleetRowPressed;
        view.FleetRowReleased += HandleFleetRowReleased;
        view.RenameCancelled += HandleRenameCancelled;
        view.RenameSubmitted += HandleRenameSubmitted;
        view.ScrollDragged += HandleScrollDragged;
        view.ScrollDragEnded += HandleScrollDragEnded;
        view.SurfaceClicked += HandleSurfaceClicked;
        view.TabRequested += HandleTabRequested;
    }

    /// <summary>
    /// Begins rename presentation for one selected fleet or capital ship.
    /// </summary>
    /// <param name="window">The source fleet window.</param>
    /// <param name="items">The selected items.</param>
    private void BeginRename(UIWindow window, IReadOnlyList<ISceneNode> items)
    {
        if (
            !TryGetSession(window, out _, out FleetWindowSession session)
            || items == null
            || items.Count != 1
            || items[0] is not Fleet and not CapitalShip
        )
            return;

        if (session.BeginRename(items[0]))
            markDirty();
    }

    /// <summary>
    /// Begins rename presentation from either a fleet window or a direct entity request.
    /// </summary>
    /// <param name="source">The immutable fleet context-menu source.</param>
    private void BeginRename(FleetContextMenuSource source)
    {
        if (source == null)
            return;

        UIWindow window = source.Window;
        if (window == null && source.StatusTarget?.Planet?.Planet != null)
        {
            window = Open(source.StatusTarget.Planet, source.HotspotX, source.HotspotY, out _);
            if (
                windowManager.TryGetWindowView(window, out FleetWindowView view)
                && source.StatusTarget.Item != null
            )
                SelectTarget(view, source.StatusTarget.Item);
        }

        BeginRename(window, source.Items);
    }

    /// <summary>
    /// Finds the row or detail card under the pointer without changing selection.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="eventData">The pointer event.</param>
    /// <param name="fleetRow">Whether the hit is in the fleet list.</param>
    /// <returns>The hit item, or null for empty space.</returns>
    private static ISceneNode GetPointerItem(
        FleetWindowView view,
        FleetWindowSession session,
        PointerEventData eventData,
        out bool fleetRow
    )
    {
        fleetRow = view.TryGetFleetRowIndex(eventData, out int rowIndex);
        if (fleetRow)
            return session.TryGetFleetListItem(rowIndex, out ISceneNode row) ? row : null;

        return
            view.TryGetDetailItemIndex(eventData, out int itemIndex)
            && session.TryGetDetailItem(itemIndex, out ISceneNode item)
            ? item
            : null;
    }

    /// <summary>
    /// Completes active targeting with the fleet-window destination under a pointer.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="eventData">The pointer event used to resolve the target.</param>
    /// <returns>True when an active targeting request accepted the resolved target.</returns>
    internal bool TrySelectTarget(FleetWindowView view, PointerEventData eventData)
    {
        if (!TryGetSession(view, out FleetWindowSession session))
            return false;

        ISceneNode item = GetPointerItem(view, session, eventData, out _);
        if (item != null)
            return TrySelectTarget(
                session,
                item is Fleet fleet ? ResolveFleetContainerTarget(fleet) : item
            );

        if (view.IsFleetDetailClick(eventData))
            return TrySelectTarget(session, ResolveFleetContainerTarget(session.SelectedFleet));

        return TrySelectTarget(session, null);
    }

    /// <summary>
    /// Resolves whether the active request targets a fleet container or its planet.
    /// </summary>
    /// <param name="fleet">The fleet container under the pointer.</param>
    /// <returns>The fleet for container targeting, or null for mission targeting.</returns>
    private ISceneNode ResolveFleetContainerTarget(Fleet fleet)
    {
        return
            targetingController.ActiveRequest?.Source
                is IStrategyTargetingSource { Action: StrategyMenuAction.CreateMission }
            ? null
            : fleet;
    }

    /// <summary>
    /// Handles a fleet-row press and starts selection, context, or drag flow.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="fleetListItemIndex">The pressed fleet-list row index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleFleetRowPressed(
        FleetWindowView view,
        int fleetListItemIndex,
        PointerEventData eventData
    )
    {
        if (
            !TryGetSession(view, out FleetWindowSession session)
            || !session.TryGetFleetListItem(fleetListItemIndex, out ISceneNode item)
        )
            return;

        if (item is Fleet fleet)
            HandleItemPressed(view, session, fleet, fleetListItemIndex, eventData);
        else
            HandleFleetListChildPressed(session, item, eventData);
    }

    /// <summary>
    /// Handles a fleet-row release and resolves targeting or final selection.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="fleetListItemIndex">The released fleet-list row index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleFleetRowReleased(
        FleetWindowView view,
        int fleetListItemIndex,
        PointerEventData eventData
    )
    {
        if (
            !TryGetSession(view, out FleetWindowSession session)
            || !session.TryGetFleetListItem(fleetListItemIndex, out ISceneNode item)
        )
            return;

        if (item is Fleet fleet)
        {
            HandleItemReleased(view, session, fleet, eventData);
            return;
        }

        if (eventData?.button == PointerEventData.InputButton.Left)
        {
            SelectionModifierState modifiers =
                session.SelectionClick.Complete(item.InstanceID, eventData.pointerId)
                ?? getSelectionModifiers();
            bool targetSelected = TrySelectTarget(session, item);
            endItemDrag(eventData);
            if (targetSelected || modifiers.HasAnyModifier)
                return;

            session.SelectFleetListItem(item, modifiers);
            RenderWindow(view, session.Window, session.Window.ActiveWindow);
            renderSelectionRoutes();
        }
    }

    /// <summary>
    /// Toggles the capital-ship rows beneath a double-clicked fleet.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="fleetListItemIndex">The double-clicked fleet-list row index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleFleetRowDoubleClicked(
        FleetWindowView view,
        int fleetListItemIndex,
        PointerEventData eventData
    )
    {
        if (
            eventData?.button != PointerEventData.InputButton.Left
            || targetingController.IsTargeting
            || !TryGetSession(view, out FleetWindowSession session)
            || !session.ToggleFleetExpanded(fleetListItemIndex)
        )
            return;

        markDirty();
    }

    /// <summary>
    /// Handles a drop over one fleet row as a targeting selection.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="fleetListItemIndex">The drop fleet-list row index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleFleetRowDropped(
        FleetWindowView view,
        int fleetListItemIndex,
        PointerEventData eventData
    )
    {
        if (
            TryGetSession(view, out FleetWindowSession session)
            && session.TryGetFleetListItem(fleetListItemIndex, out ISceneNode item)
        )
            HandleItemDropped(session, item);
    }

    /// <summary>
    /// Handles context and focus behavior for an expanded capital-ship row.
    /// </summary>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="item">The expanded fleet-list item.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleFleetListChildPressed(
        FleetWindowSession session,
        ISceneNode item,
        PointerEventData eventData
    )
    {
        if (eventData == null)
            return;

        SelectionModifierState modifiers = getSelectionModifiers();
        if (eventData.button == PointerEventData.InputButton.Left)
        {
            session.Window.RequestFocus();
            session.SelectionClick.Capture(item.InstanceID, eventData.pointerId, modifiers);
        }
        if (
            targetingController.IsTargeting
            && eventData.button == PointerEventData.InputButton.Left
        )
            return;
        if (eventData.button != PointerEventData.InputButton.Right)
        {
            if (eventData.button == PointerEventData.InputButton.Left && modifiers.HasAnyModifier)
            {
                session.SelectFleetListItem(item, modifiers);
                markDirty();
            }
            return;
        }

        session.CaptureFleetListContext(item);
        markDirty();
        session.Window.RequestContext(eventData);
    }

    /// <summary>
    /// Handles a detail-card press and starts selection, context, or drag flow.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="itemIndex">The pressed detail-card index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleDetailItemPressed(
        FleetWindowView view,
        int itemIndex,
        PointerEventData eventData
    )
    {
        if (
            !TryGetSession(view, out FleetWindowSession session)
            || !session.TryGetDetailItem(itemIndex, out ISceneNode item)
        )
            return;

        HandleItemPressed(view, session, item, itemIndex, eventData);
    }

    /// <summary>
    /// Handles a detail-card release and resolves targeting or final selection.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="itemIndex">The released detail-card index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleDetailItemReleased(
        FleetWindowView view,
        int itemIndex,
        PointerEventData eventData
    )
    {
        if (
            !TryGetSession(view, out FleetWindowSession session)
            || !session.TryGetDetailItem(itemIndex, out ISceneNode item)
        )
            return;

        HandleItemReleased(view, session, item, eventData);
    }

    /// <summary>
    /// Handles a drop over one detail card as a targeting selection.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="itemIndex">The drop detail-card index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleDetailItemDropped(
        FleetWindowView view,
        int itemIndex,
        PointerEventData eventData
    )
    {
        if (
            TryGetSession(view, out FleetWindowSession session)
            && session.TryGetDetailItem(itemIndex, out ISceneNode item)
        )
            HandleItemDropped(session, item);
    }

    /// <summary>
    /// Handles a fleet or detail item press and starts selection, context, or drag flow.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="item">The pressed fleet or detail item.</param>
    /// <param name="itemIndex">The item's visual index in its collection.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleItemPressed(
        FleetWindowView view,
        FleetWindowSession session,
        ISceneNode item,
        int itemIndex,
        PointerEventData eventData
    )
    {
        if (eventData == null)
            return;

        SelectionModifierState modifiers = getSelectionModifiers();
        if (eventData.button == PointerEventData.InputButton.Left)
        {
            session.Window.RequestFocus();
            session.SelectionClick.Capture(item.InstanceID, eventData.pointerId, modifiers);
        }
        if (
            targetingController.IsTargeting
            && eventData.button == PointerEventData.InputButton.Left
        )
            return;

        if (eventData.button == PointerEventData.InputButton.Right)
        {
            session.CaptureContext(item);
            markDirty();
            session.Window.RequestContext(eventData);
            return;
        }
        if (eventData.button != PointerEventData.InputButton.Left)
            return;

        bool canStartDrag = session.PrepareDragSelection(item, modifiers);
        bool hasSelectionModifier = modifiers.HasAnyModifier;
        if (hasSelectionModifier || item is not Fleet)
            RenderSelection(view, session, item);
        bool containsDragSource =
            item is Fleet
                ? view.FleetRowContainsDragSource(itemIndex, eventData)
                : view.DetailItemContainsDragSource(itemIndex, eventData);
        bool itemSelected = item is Fleet fleet
            ? session.IsFleetSelected(fleet)
            : session.SelectedDetailItems.Contains(itemIndex);
        if (canStartDrag && itemSelected && containsDragSource)
        {
            startItemDrag(session.Window, eventData);
            return;
        }
    }

    /// <summary>
    /// Handles a fleet or detail item release and resolves targeting or final selection.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="item">The released fleet or detail item.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleItemReleased(
        FleetWindowView view,
        FleetWindowSession session,
        ISceneNode item,
        PointerEventData eventData
    )
    {
        if (eventData?.button != PointerEventData.InputButton.Left)
            return;

        SelectionModifierState modifiers =
            session.SelectionClick.Complete(item.InstanceID, eventData.pointerId)
            ?? getSelectionModifiers();
        bool targetSelected = TrySelectTarget(session, item);
        endItemDrag(eventData);
        if (targetSelected || modifiers.HasAnyModifier)
            return;

        session.SelectItem(item, modifiers);
        RenderSelection(view, session, item);
    }

    /// <summary>
    /// Renders only the presentation affected by one changed fleet-window selection.
    /// </summary>
    /// <param name="view">The changed fleet view.</param>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="item">The fleet row or detail item whose selection changed.</param>
    private void RenderSelection(FleetWindowView view, FleetWindowSession session, ISceneNode item)
    {
        if (item is Fleet)
        {
            RenderWindow(view, session.Window, session.Window.ActiveWindow);
            renderSelectionRoutes();
            return;
        }

        view.RenderDetailSelection(
            session.SelectedDetailItems,
            projector.GetDetailSelectionTexture(session),
            projector.GetDetailNameColor(session, true),
            projector.GetDetailNameColor(session, false)
        );
    }

    /// <summary>
    /// Handles a drop over one fleet or detail item as a targeting selection.
    /// </summary>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="item">The drop target.</param>
    private void HandleItemDropped(FleetWindowSession session, ISceneNode item)
    {
        TrySelectTarget(session, item);
    }

    /// <summary>
    /// Handles a generic drop using the selected fleet or represented planet.
    /// </summary>
    /// <param name="view">The destination fleet view.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleFleetDestinationDropped(FleetWindowView view, PointerEventData eventData)
    {
        if (TryGetSession(view, out FleetWindowSession session))
            TrySelectTarget(session, session.SelectedFleet);
    }

    /// <summary>
    /// Handles a fleet-list surface drop as a planet-level targeting selection.
    /// </summary>
    /// <param name="view">The destination fleet view.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleFleetListDropped(FleetWindowView view, PointerEventData eventData)
    {
        if (TryGetSession(view, out FleetWindowSession session))
            TrySelectTarget(session, null);
    }

    /// <summary>
    /// Handles a detail-item double click as a status request.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="itemIndex">The double-clicked item's visual index.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleItemDoubleClicked(
        FleetWindowView view,
        int itemIndex,
        PointerEventData eventData
    )
    {
        OpenStatusWindow(view, eventData);
    }

    /// <summary>
    /// Handles a fleet-window surface click as targeting or transient-state clearing.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleSurfaceClicked(FleetWindowView view, PointerEventData eventData)
    {
        if (!TryGetSession(view, out FleetWindowSession session))
            return;
        if (view.IsSelectionItemClick(eventData) || TrySelectTarget(view, eventData))
            return;

        session.ClearContext();
        markDirty();
    }

    /// <summary>
    /// Handles one authored tab request and clears detail selection.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="tab">The requested fleet tab.</param>
    private void HandleTabRequested(FleetWindowView view, FleetWindowTab tab)
    {
        if (!TryGetSession(view, out FleetWindowSession session) || !session.SelectTab(tab))
            return;

        markDirty();
    }

    /// <summary>
    /// Applies a submitted fleet or capital-ship name and invalidates presentation.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="value">The submitted name.</param>
    private async void HandleRenameSubmitted(FleetWindowView view, string value)
    {
        if (!TryGetSession(view, out FleetWindowSession session))
            return;

        GameRoot requestGame = getUIContext()?.Game;
        ISceneNode renameTarget = session.RenameTarget;
        session.EndRename();
        if (renameTarget != null && !string.IsNullOrEmpty(value))
        {
            PlayerRequestOutcome result = await playerRequests.ExecuteAsync(
                new RenameRequest { EntityID = renameTarget.InstanceID, Name = value }
            );
            if (!result.Accepted)
                return;
        }
        if (
            view == null
            || !TryGetSession(view, out FleetWindowSession currentSession)
            || !ReferenceEquals(session, currentSession)
            || !ReferenceEquals(requestGame, getUIContext()?.Game)
            || windowManager.GetWindowByID(session.Window.Id) != session.Window
        )
            return;

        markDirty();
    }

    /// <summary>
    /// Clears controller-owned rename state after local cancellation.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    private void HandleRenameCancelled(FleetWindowView view)
    {
        if (!TryGetSession(view, out FleetWindowSession session))
            return;

        session.EndRename();
        markDirty();
    }

    /// <summary>
    /// Routes a scroll-surface drag to the shared item-drag flow.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleScrollDragged(FleetWindowView view, PointerEventData eventData)
    {
        if (eventData != null)
            moveItemDrag(eventData);
    }

    /// <summary>
    /// Routes the end of a scroll-surface drag to the shared item-drag flow.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleScrollDragEnded(FleetWindowView view, PointerEventData eventData)
    {
        if (eventData != null)
            endItemDrag(eventData);
    }

    /// <summary>
    /// Opens status for the current singular fleet-window selection.
    /// </summary>
    /// <param name="view">The source fleet view.</param>
    /// <param name="eventData">The double-click pointer event.</param>
    private void OpenStatusWindow(FleetWindowView view, PointerEventData eventData)
    {
        if (
            eventData?.button != PointerEventData.InputButton.Left
            || targetingController.IsTargeting
            || !TryGetSession(view, out FleetWindowSession session)
        )
            return;

        List<ISceneNode> items = session.GetContextItems();
        StrategyStatusTarget target =
            items.Count == 1 ? new StrategyStatusTarget(session.Planet, items[0]) : null;
        actions.OpenFleetStatusWindow(target);
    }

    /// <summary>
    /// Completes the active targeting request with one fleet-window target.
    /// </summary>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="item">The selected item, or null for the represented planet.</param>
    /// <returns>True when an active targeting request completed.</returns>
    private bool TrySelectTarget(FleetWindowSession session, ISceneNode item)
    {
        return targetingController.IsTargeting
            && session?.Planet?.Planet != null
            && targetingController.TrySelectTarget(
                new StrategyMissionTarget(session.Planet, item ?? session.Planet.Planet)
            );
    }

    /// <summary>
    /// Maps one target type to its fleet detail tab.
    /// </summary>
    /// <param name="target">The target node.</param>
    /// <returns>The matching detail tab.</returns>
    private static FleetWindowTab GetTargetTab(ISceneNode target)
    {
        return target switch
        {
            Starfighter => FleetWindowTab.Starfighters,
            Regiment => FleetWindowTab.Regiments,
            Officer or SpecialForces => FleetWindowTab.Personnel,
            _ => FleetWindowTab.CapitalShips,
        };
    }

    /// <summary>
    /// Finds a controller-owned fleet session by its authored view.
    /// </summary>
    /// <param name="view">The fleet view.</param>
    /// <param name="session">Receives the session.</param>
    /// <returns>True when the view has a session.</returns>
    private bool TryGetSession(FleetWindowView view, out FleetWindowSession session)
    {
        if (view != null)
            return sessions.TryGetValue(view, out session);

        session = null;
        return false;
    }

    /// <summary>
    /// Returns the controller-owned session for an initialized fleet view.
    /// </summary>
    /// <param name="view">The initialized fleet view.</param>
    /// <returns>The session owned by the view.</returns>
    private FleetWindowSession GetSession(FleetWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (sessions.TryGetValue(view, out FleetWindowSession session))
            return session;

        throw new InvalidOperationException($"{view.name} has not been initialized.");
    }

    /// <summary>
    /// Finds a controller-owned fleet session by its window shell.
    /// </summary>
    /// <param name="window">The fleet window shell.</param>
    /// <param name="view">Receives the authored fleet view.</param>
    /// <param name="session">Receives the session.</param>
    /// <returns>True when the window owns a fleet session.</returns>
    private bool TryGetSession(
        UIWindow window,
        out FleetWindowView view,
        out FleetWindowSession session
    )
    {
        if (window != null)
        {
            foreach (KeyValuePair<FleetWindowView, FleetWindowSession> entry in sessions)
            {
                if (ReferenceEquals(entry.Value.Window, window))
                {
                    view = entry.Key;
                    session = entry.Value;
                    return true;
                }
            }
        }

        view = null;
        session = null;
        return false;
    }

    /// <summary>
    /// Verifies game-level action routing before a fleet view is bound.
    /// </summary>
    private void EnsureInitialized()
    {
        if (
            actions == null
            || commandActions == null
            || confirmationActions == null
            || startItemDrag == null
            || moveItemDrag == null
            || endItemDrag == null
        )
            throw new InvalidOperationException(
                $"{nameof(FleetWindowController)} must be initialized before use."
            );
    }

    /// <summary>
    /// Releases subscriptions and state for a destroyed fleet view.
    /// </summary>
    /// <param name="view">The destroyed fleet view.</param>
    private void HandleViewDestroyed(FleetWindowView view)
    {
        if (ReferenceEquals(view, null) || !boundViews.Remove(view))
            return;

        view.Destroyed -= HandleViewDestroyed;
        view.DetailItemDoubleClicked -= HandleItemDoubleClicked;
        view.DetailItemDropped -= HandleDetailItemDropped;
        view.DetailItemPressed -= HandleDetailItemPressed;
        view.DetailItemReleased -= HandleDetailItemReleased;
        view.FleetDestinationDropped -= HandleFleetDestinationDropped;
        view.FleetListDropped -= HandleFleetListDropped;
        view.FleetRowDoubleClicked -= HandleFleetRowDoubleClicked;
        view.FleetRowDropped -= HandleFleetRowDropped;
        view.FleetRowPressed -= HandleFleetRowPressed;
        view.FleetRowReleased -= HandleFleetRowReleased;
        view.RenameCancelled -= HandleRenameCancelled;
        view.RenameSubmitted -= HandleRenameSubmitted;
        view.ScrollDragged -= HandleScrollDragged;
        view.ScrollDragEnded -= HandleScrollDragEnded;
        view.SurfaceClicked -= HandleSurfaceClicked;
        view.TabRequested -= HandleTabRequested;
        sessions.Remove(view);
    }

    /// <summary>
    /// Captures immutable command state for one open fleet context menu.
    /// </summary>
    private sealed class FleetContextMenuSource : IStrategyContextMenuSource
    {
        public int HotspotX { get; }

        public int HotspotY { get; }

        public IReadOnlyList<ISceneNode> Items { get; }

        public StrategyStatusTarget StatusTarget { get; }

        public UIWindow Window { get; }

        /// <summary>
        /// Creates one fleet context-menu source snapshot.
        /// </summary>
        /// <param name="window">The source fleet window.</param>
        /// <param name="hotspotX">The menu hotspot horizontal coordinate.</param>
        /// <param name="hotspotY">The menu hotspot vertical coordinate.</param>
        /// <param name="items">The selected scene nodes.</param>
        /// <param name="statusTarget">The singular status target represented by the request.</param>
        public FleetContextMenuSource(
            UIWindow window,
            int hotspotX,
            int hotspotY,
            IReadOnlyList<ISceneNode> items,
            StrategyStatusTarget statusTarget
        )
        {
            Window = window;
            HotspotX = hotspotX;
            HotspotY = hotspotY;
            Items = new List<ISceneNode>(items ?? Array.Empty<ISceneNode>()).AsReadOnly();
            StatusTarget = statusTarget;
        }
    }
}
