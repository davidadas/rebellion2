using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Performs game-level window actions requested by the planet-sector feature.
/// </summary>
public interface IPlanetSectorWindowActions
{
    /// <summary>
    /// Opens the completed planetary combat result.
    /// </summary>
    /// <param name="report">The faction-visible combat report.</param>
    void OpenPlanetSectorBattleResult(CombatReport report);

    /// <summary>
    /// Opens one planet icon window at a source-space position.
    /// </summary>
    /// <param name="planet">The represented strategy planet.</param>
    /// <param name="icon">The requested planet icon.</param>
    /// <param name="sourceX">The source-space horizontal position.</param>
    /// <param name="sourceY">The source-space vertical position.</param>
    void OpenPlanetSectorPlanetWindow(
        GalaxyMapPlanet planet,
        PlanetIcon icon,
        int sourceX,
        int sourceY
    );

    /// <summary>
    /// Opens Encyclopedia information for the active planet-sector target.
    /// </summary>
    /// <param name="target">The resolved information target.</param>
    void OpenPlanetSectorInfo(StrategyStatusTarget target);

    /// <summary>
    /// Opens status information for the active planet-sector target.
    /// </summary>
    /// <param name="target">The resolved status target.</param>
    void OpenPlanetSectorStatus(StrategyStatusTarget target);
}

/// <summary>
/// Owns planet-sector window sessions, selection, targeting, and semantic command routing.
/// </summary>
public sealed class PlanetSectorWindowController
    : IStrategyShortcutProvider,
        IContextMenuReceiver,
        ITargetingReceiver,
        ITargetingSubmissionReceiver,
        ITargetingUndoReceiver
{
    private static readonly int[] _sectorWindowPositionOrder =
    {
        SectorWindowPositions.Left,
        SectorWindowPositions.Middle,
        SectorWindowPositions.Right,
    };

    private readonly HashSet<PlanetSectorWindowView> boundViews =
        new HashSet<PlanetSectorWindowView>();
    private readonly Func<StrategyMissionTarget, IReadOnlyList<ISceneNode>, bool> canCreateMission;
    private readonly Action<UIWindow, bool> closeWindow;
    private readonly Func<IReadOnlyList<GalaxyMapSector>> getSectors;
    private readonly Func<GalacticInformationFilterMode> getFilterMode;
    private readonly Func<IReadOnlyCollection<string>> getSelectedFleetInstanceIds;
    private readonly Func<bool> getQuickOpenMapItems;
    private readonly Func<UIContext> getUIContext;
    private readonly Func<int, Vector2Int> getWindowPosition;
    private readonly StrategyFleetCommandController fleetCommandController;
    private readonly Action markDirty;
    private readonly PlanetSectorWindowProjector projector;
    private IReadOnlyList<MapTransitRenderData> transits;
    private readonly PlanetSectorWindowLayout windowLayout;
    private readonly Dictionary<PlanetSectorWindowView, PlanetSectorWindowSession> sessions =
        new Dictionary<PlanetSectorWindowView, PlanetSectorWindowSession>();
    private readonly TargetingController targetingController;
    private readonly StrategyWindowLayerView windowLayer;
    private readonly UIWindowManager windowManager;

    private IPlanetSectorWindowActions actions;
    private IStrategyWindowCommandActions commandActions;
    private IStrategyConfirmationActions confirmationActions;
    private Action<PointerEventData> endItemDrag;
    private IIdleBarTrackingActions idleBarTrackingActions;
    private Action<UIWindow, PointerEventData> startItemDrag;

    /// <summary>
    /// Creates a planet-sector feature controller.
    /// </summary>
    /// <param name="fleetCommandController">Executes shared fleet mutations.</param>
    /// <param name="getUIContext">Returns the current strategy presentation context.</param>
    /// <param name="targetingController">Owns the active strategy targeting request.</param>
    /// <param name="windowLayer">Provides the authored planet-sector prefab and modeless window layer.</param>
    /// <param name="windowManager">Owns strategy-window creation, focus, and registration.</param>
    /// <param name="getSectors">Returns the current visible galaxy sectors.</param>
    /// <param name="getWindowPosition">Returns the authored position for a sector slot.</param>
    /// <param name="closeWindow">Closes a registered window through the screen lifecycle.</param>
    /// <param name="markDirty">Invalidates strategy presentation after window changes.</param>
    /// <param name="canCreateMission">Returns whether the active selection has a mission available for a target.</param>
    /// <param name="getFilterMode">Returns the active galactic-information filter.</param>
    /// <param name="getSelectedFleetInstanceIds">Returns fleets selected across strategy windows.</param>
    /// <param name="getQuickOpenMapItems">Returns whether map items open on their first click.</param>
    /// <param name="windowLayout">Optional pack-wide sector-window presentation overrides.</param>
    public PlanetSectorWindowController(
        StrategyFleetCommandController fleetCommandController,
        Func<UIContext> getUIContext,
        TargetingController targetingController,
        StrategyWindowLayerView windowLayer,
        UIWindowManager windowManager,
        Func<IReadOnlyList<GalaxyMapSector>> getSectors,
        Func<int, Vector2Int> getWindowPosition,
        Action<UIWindow, bool> closeWindow,
        Action markDirty,
        Func<StrategyMissionTarget, IReadOnlyList<ISceneNode>, bool> canCreateMission,
        Func<GalacticInformationFilterMode> getFilterMode = null,
        Func<IReadOnlyCollection<string>> getSelectedFleetInstanceIds = null,
        Func<bool> getQuickOpenMapItems = null,
        PlanetSectorWindowLayout windowLayout = null
    )
    {
        this.fleetCommandController =
            fleetCommandController
            ?? throw new ArgumentNullException(nameof(fleetCommandController));
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
        this.targetingController =
            targetingController ?? throw new ArgumentNullException(nameof(targetingController));
        this.windowLayer = windowLayer ?? throw new ArgumentNullException(nameof(windowLayer));
        this.windowManager =
            windowManager ?? throw new ArgumentNullException(nameof(windowManager));
        this.getSectors = getSectors ?? throw new ArgumentNullException(nameof(getSectors));
        this.getWindowPosition =
            getWindowPosition ?? throw new ArgumentNullException(nameof(getWindowPosition));
        this.closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        this.markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
        this.canCreateMission =
            canCreateMission ?? throw new ArgumentNullException(nameof(canCreateMission));
        this.getFilterMode = getFilterMode ?? (() => GalacticInformationFilterMode.DisplayOff);
        this.getSelectedFleetInstanceIds =
            getSelectedFleetInstanceIds ?? (() => Array.Empty<string>());
        this.getQuickOpenMapItems = getQuickOpenMapItems ?? (() => false);
        this.windowLayout = windowLayout;
        projector = new PlanetSectorWindowProjector(getUIContext);
    }

    /// <summary>
    /// Supplies planet-sector command and interaction actions.
    /// </summary>
    /// <param name="windowActions">The feature-specific planet-sector actions.</param>
    /// <param name="windowCommandActions">The shared mission and movement actions.</param>
    /// <param name="windowConfirmationActions">The shared confirmation actions.</param>
    /// <param name="trackingActions">Reads and changes idle-bar tracking state.</param>
    /// <param name="beginItemDrag">Begins a strategy item-drag candidate.</param>
    /// <param name="completeItemDrag">Completes or clears a strategy item-drag candidate.</param>
    public void Initialize(
        IPlanetSectorWindowActions windowActions,
        IStrategyWindowCommandActions windowCommandActions,
        IStrategyConfirmationActions windowConfirmationActions,
        IIdleBarTrackingActions trackingActions,
        Action<UIWindow, PointerEventData> beginItemDrag,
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
        endItemDrag = completeItemDrag ?? throw new ArgumentNullException(nameof(completeItemDrag));
    }

    /// <summary>
    /// Binds one planet-sector view to a window session exactly once.
    /// </summary>
    /// <param name="view">The planet-sector view to bind.</param>
    /// <param name="window">The owning window shell.</param>
    public void BindWindow(PlanetSectorWindowView view, UIWindow window)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (window == null)
            throw new ArgumentNullException(nameof(window));

        EnsureInitialized();
        if (sessions.TryGetValue(view, out PlanetSectorWindowSession existing))
        {
            if (!ReferenceEquals(existing.Window, window))
                throw new InvalidOperationException(
                    "A planet-sector view cannot be rebound to a different window."
                );
            return;
        }

        boundViews.Add(view);
        UIContext uiContext = getUIContext();
        view.ApplyLayout(windowLayout, uiContext == null ? null : uiContext.GetTexture);
        sessions.Add(view, new PlanetSectorWindowSession(window));
        view.Clicked += HandlePlanetClicked;
        view.Destroyed += HandleViewDestroyed;
        view.HoverCleared += HandlePlanetHoverCleared;
        view.Hovered += HandlePlanetHovered;
        view.Pressed += HandlePlanetPressed;
        view.Released += HandlePlanetReleased;
    }

    /// <summary>
    /// Starts a controller-owned session for one planet-sector window.
    /// </summary>
    /// <param name="view">The planet-sector view.</param>
    /// <param name="window">The owning window shell.</param>
    /// <param name="sector">The represented strategy sector.</param>
    /// <param name="sectorPosition">The authored sector-window position slot.</param>
    /// <returns>True when the session was initialized.</returns>
    public bool TryInitializeWindow(
        PlanetSectorWindowView view,
        UIWindow window,
        GalaxyMapSector sector,
        int sectorPosition
    )
    {
        if (view == null || window == null || sector == null)
            return false;

        BindWindow(view, window);
        sessions[view].Initialize(sector, sectorPosition);
        return true;
    }

    /// <summary>
    /// Opens the sector window containing a planetary sector.
    /// </summary>
    /// <param name="sector">The planetary sector to display.</param>
    /// <returns>True when a new sector window was opened.</returns>
    public bool Open(PlanetSector sector)
    {
        if (sector == null)
            return false;

        GalaxyMapSector mapSector = getSectors()
            .FirstOrDefault(item => item.PlanetSector == sector);
        return Open(mapSector);
    }

    /// <summary>
    /// Opens a sector in the next authored planet-sector window slot.
    /// </summary>
    /// <param name="sector">The sector to display.</param>
    /// <returns>True when a new sector window was opened.</returns>
    public bool Open(GalaxyMapSector sector)
    {
        if (sector == null || FindWindow(sector) != null)
            return false;

        OpenAt(sector, GetTargetPosition());
        return true;
    }

    /// <summary>
    /// Opens a sector in an unoccupied authored slot without replacing another sector window.
    /// </summary>
    /// <param name="sector">The sector that should accompany a planet feature window.</param>
    /// <returns>True when the sector is already open or was opened in an available slot.</returns>
    public bool TryOpenInAvailableSlot(GalaxyMapSector sector)
    {
        if (sector == null)
            return false;
        if (FindWindow(sector) != null)
            return true;

        int? position = GetAvailablePosition();
        if (!position.HasValue)
            return false;

        OpenAt(sector, position.Value);
        return FindWindow(sector) != null;
    }

    /// <summary>
    /// Restores a sector window in a specific authored slot without replacing another window.
    /// </summary>
    /// <param name="sector">The sector to restore.</param>
    /// <param name="position">The authored sector position.</param>
    /// <returns>True when the sector is already open or was restored.</returns>
    public bool TryOpenAtPosition(GalaxyMapSector sector, int position)
    {
        if (sector == null || !_sectorWindowPositionOrder.Contains(position))
            return false;
        if (FindWindow(sector) != null)
            return true;
        if (FindWindow(position) != null)
            return false;

        OpenAt(sector, position);
        return FindWindow(sector) != null;
    }

    /// <summary>
    /// Renders every registered planet-sector window.
    /// </summary>
    public void RenderWindows()
    {
        foreach (UIWindow window in windowManager.Windows)
        {
            if (windowManager.TryGetWindowView(window, out PlanetSectorWindowView view))
                RenderWindow(view, window);
        }
    }

    /// <summary>
    /// Rebinds planet-sector sessions to a refreshed galaxy snapshot.
    /// </summary>
    /// <param name="sectors">The refreshed visible sectors.</param>
    /// <param name="visibleTransits">The shared journeys from the same faction snapshot.</param>
    public void ReconcileWindows(
        IReadOnlyList<GalaxyMapSector> sectors,
        IReadOnlyList<MapTransitRenderData> visibleTransits = null
    )
    {
        transits = visibleTransits;
        if (sectors == null)
            return;

        foreach (UIWindow window in windowManager.Windows)
        {
            if (
                !windowManager.TryGetWindowView(window, out PlanetSectorWindowView view)
                || !sessions.TryGetValue(view, out PlanetSectorWindowSession session)
            )
                continue;

            GalaxyMapSector sector = FindFreshSector(session.Sector, sectors);
            if (sector != null)
                session.ReconcileSector(sector);
        }
    }

    /// <summary>
    /// Updates the shared journeys when the player changes transit filters.
    /// </summary>
    /// <param name="visibleTransits">The filtered journeys to display in sector windows.</param>
    internal void SetTransits(IReadOnlyList<MapTransitRenderData> visibleTransits)
    {
        transits = visibleTransits;
    }

    /// <summary>
    /// Moves a planet-sector window to the next authored slot.
    /// </summary>
    /// <param name="window">The registered planet-sector window to move.</param>
    public void Swap(UIWindow window)
    {
        if (
            !windowManager.TryGetWindowView(window, out PlanetSectorWindowView view)
            || !sessions.TryGetValue(view, out PlanetSectorWindowSession session)
        )
            return;

        int target = GetNextPosition(session.SectorPosition);
        UIWindow existing = FindWindow(target);
        if (existing != null)
            closeWindow(existing, true);

        Vector2Int position = getWindowPosition(target);
        session.SelectSectorPosition(target);
        window.MoveTo(position.x, position.y);
        window.NotifyMoved();
        markDirty();
    }

    /// <summary>
    /// Finds the registered planet-sector window representing a sector.
    /// </summary>
    /// <param name="sector">The represented sector.</param>
    /// <returns>The matching registered window, or null.</returns>
    public UIWindow FindWindow(GalaxyMapSector sector)
    {
        string sectorId = sector?.PlanetSector?.InstanceID;
        if (string.IsNullOrEmpty(sectorId))
            return null;

        foreach (UIWindow window in windowManager.Windows)
        {
            if (
                windowManager.TryGetWindowView(window, out PlanetSectorWindowView view)
                && sessions.TryGetValue(view, out PlanetSectorWindowSession session)
                && string.Equals(
                    session.Sector?.PlanetSector?.InstanceID,
                    sectorId,
                    StringComparison.Ordinal
                )
            )
                return window;
        }

        return null;
    }

    /// <summary>
    /// Gets the strategy sector owned by one planet-sector session.
    /// </summary>
    /// <param name="view">The planet-sector view.</param>
    /// <returns>The represented sector, or null.</returns>
    public GalaxyMapSector GetSector(PlanetSectorWindowView view)
    {
        return view != null && sessions.TryGetValue(view, out PlanetSectorWindowSession session)
            ? session.Sector
            : null;
    }

    /// <summary>
    /// Gets the authored position slot owned by one planet-sector session.
    /// </summary>
    /// <param name="view">The planet-sector view.</param>
    /// <returns>The position slot, or -1 when no session exists.</returns>
    public int GetSectorPosition(PlanetSectorWindowView view)
    {
        return view != null && sessions.TryGetValue(view, out PlanetSectorWindowSession session)
            ? session.SectorPosition
            : -1;
    }

    /// <summary>
    /// Determines whether an open planet-sector window is displaying a mission drop target.
    /// </summary>
    /// <returns>True when a mission-capable drag is hovering a planet.</returns>
    public bool IsMissionDropTargetVisible()
    {
        foreach (PlanetSectorWindowSession session in sessions.Values)
        {
            if (!string.IsNullOrEmpty(GetMissionDropPlanetInstanceId(session)))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Changes the authored position slot owned by one planet-sector session.
    /// </summary>
    /// <param name="view">The planet-sector view.</param>
    /// <param name="sectorPosition">The replacement position slot.</param>
    public void SetSectorPosition(PlanetSectorWindowView view, int sectorPosition)
    {
        if (view != null && sessions.TryGetValue(view, out PlanetSectorWindowSession session))
            session.SelectSectorPosition(sectorPosition);
    }

    /// <summary>
    /// Projects and renders one planet-sector window.
    /// </summary>
    /// <param name="view">The destination planet-sector view.</param>
    /// <param name="window">The owning window shell.</param>
    public void RenderWindow(PlanetSectorWindowView view, UIWindow window)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (window == null)
            throw new ArgumentNullException(nameof(window));
        PlanetSectorWindowSession session = GetSession(view);
        if (session.Sector == null)
            return;

        GalacticInformationFilterMode filterMode = getFilterMode();
        view.Render(
            projector.CreateRenderData(
                session.Sector,
                session.SelectedPlanetInstanceId,
                session.SelectedIcon,
                session.HoveredPlanetInstanceId,
                session.HoveredIcon,
                GetActiveWaypointPlan(),
                getSelectedFleetInstanceIds(),
                filterMode == GalacticInformationFilterMode.FleetWaypoints,
                filterMode,
                getSectors(),
                GetMissionDropPlanetInstanceId(session),
                transits
            )
        );
        session.AwaitingRender = false;
    }

    /// <summary>
    /// Resolves the hovered planet that should expose its mission drop target.
    /// </summary>
    /// <param name="session">The active planet-sector session.</param>
    /// <returns>The hovered planet identifier, or null when the active drag cannot create missions.</returns>
    private string GetMissionDropPlanetInstanceId(PlanetSectorWindowSession session)
    {
        PlanetSectorWindowHit hit = session?.GetHoveredHit();
        if (
            hit?.Planet == null
            || targetingController.ActiveRequest
                is not {
                    Receiver: StrategyWindowItemDragController,
                    Source: StrategyWindowTargetingSource
                    {
                        Action: StrategyMenuAction.Move,
                    } source,
                }
        )
            return null;

        StrategyMissionTarget target = new StrategyMissionTarget(hit.GalaxyMapPlanet, hit.Planet);
        return canCreateMission(target, source.Items) ? hit.Planet.InstanceID : null;
    }

    /// <summary>
    /// Reprojects only the waypoint layers of open planet-sector windows.
    /// </summary>
    public void RenderWaypointRoutes()
    {
        IReadOnlyCollection<string> selectedFleetInstanceIds = getSelectedFleetInstanceIds();
        StrategyWindowTargetingSource waypointPlan = GetActiveWaypointPlan();
        bool showAllRoutes = getFilterMode() == GalacticInformationFilterMode.FleetWaypoints;
        foreach (KeyValuePair<PlanetSectorWindowView, PlanetSectorWindowSession> entry in sessions)
        {
            PlanetSectorWindowView view = entry.Key;
            GalaxyMapSector sector = entry.Value.Sector;
            if (view == null || sector == null)
                continue;

            projector.ProjectWaypointRoutes(
                sector,
                waypointPlan,
                out List<PlanetSectorWaypointSegmentRenderData> segments,
                out List<PlanetSectorWaypointRenderData> waypoints,
                selectedFleetInstanceIds,
                showAllRoutes,
                getSectors()
            );
            view.RenderWaypointRoutes(segments, waypoints);
        }
    }

    /// <summary>
    /// Gets the fleets represented by selected fleet icons in open sector windows.
    /// </summary>
    /// <returns>The selected fleet instance identifiers.</returns>
    public IReadOnlyCollection<string> GetSelectedFleetInstanceIds()
    {
        HashSet<string> fleetInstanceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (PlanetSectorWindowSession session in sessions.Values)
        {
            PlanetSectorWindowHit hit = session.GetSelectedHit();
            if (hit?.Icon != PlanetIcon.Fleet || hit.Planet == null)
                continue;

            foreach (Fleet fleet in hit.Planet.GetChildren<Fleet>())
                fleetInstanceIds.Add(fleet.InstanceID);
        }

        return fleetInstanceIds;
    }

    /// <summary>
    /// Gets the uncommitted waypoint plan currently owned by strategy targeting.
    /// </summary>
    /// <returns>The active waypoint plan, or null.</returns>
    private StrategyWindowTargetingSource GetActiveWaypointPlan()
    {
        return
            targetingController.ActiveRequest?.Source is StrategyWindowTargetingSource source
            && source.Action == StrategyMenuAction.WaypointMove
            ? source
            : null;
    }

    /// <summary>
    /// Builds the context commands available at a planet-sector pointer target.
    /// </summary>
    /// <param name="context">The active context-menu invocation.</param>
    /// <param name="request">Receives the completed command request.</param>
    /// <param name="width">Receives the authored menu width.</param>
    /// <returns>True when a planet-sector context menu was produced.</returns>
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
            || !windowManager.TryGetWindowView(context.Window, out PlanetSectorWindowView view)
        )
            return false;

        PlanetSectorWindowSession session = GetSession(view);
        PlanetSectorWindowHit hit = GetPointerHit(view, session, context.EventData);
        session.CaptureHit(hit, GetMobileHeadquarters(hit) != null);
        request = CreateContextMenuRequest(view, hit, context.X, context.Y);
        width = context.Layout.PlanetSectorMenuWidth;
        return request != null;
    }

    /// <summary>
    /// Checks whether the selected overlay owns movement shortcuts, even if its units just left.
    /// </summary>
    /// <param name="window">The window receiving the shortcut.</param>
    /// <returns>True for a pending redraw, selected fleet or mobile headquarters.</returns>
    bool IStrategyShortcutProvider.RequiresShortcutSelection(UIWindow window) =>
        windowManager.TryGetWindowView(window, out PlanetSectorWindowView view)
        && sessions.TryGetValue(view, out PlanetSectorWindowSession session)
        && (
            session.AwaitingRender
            || (
                session.SelectedPlanetInstanceId != null
                && session.SelectedIcon is PlanetIcon.Fleet or PlanetIcon.None
            )
        );

    /// <summary>
    /// Builds commands for a selected or hovered fleet overlay or mobile headquarters.
    /// </summary>
    /// <param name="window">The window receiving the shortcut.</param>
    /// <param name="pointer">The hovered element, or null for the selection.</param>
    /// <param name="x">The horizontal targeting position.</param>
    /// <param name="y">The vertical targeting position.</param>
    /// <returns>The command request, or null when no movable overlay was found.</returns>
    ContextMenuRequest IStrategyShortcutProvider.CreateShortcutRequest(
        UIWindow window,
        PointerEventData pointer,
        int x,
        int y
    )
    {
        if (!windowManager.TryGetWindowView(window, out PlanetSectorWindowView view))
            return null;

        PlanetSectorWindowSession session = GetSession(view);
        if (pointer != null && session.AwaitingRender)
            return null;
        PlanetSectorWindowHit hit =
            pointer == null ? session.GetSelectedHit() : GetPointerHit(view, session, pointer);
        return hit?.Icon == PlanetIcon.Fleet || GetMobileHeadquarters(hit) != null
            ? CreateContextMenuRequest(view, hit, x, y)
            : null;
    }

    /// <summary>
    /// Builds commands for a planet or overlay resolved by pointer or selection.
    /// </summary>
    /// <param name="view">The originating sector view.</param>
    /// <param name="hit">The planet or overlay to act on.</param>
    /// <param name="x">The horizontal command position.</param>
    /// <param name="y">The vertical command position.</param>
    /// <returns>The command request, or null if no commands apply.</returns>
    private ContextMenuRequest CreateContextMenuRequest(
        PlanetSectorWindowView view,
        PlanetSectorWindowHit hit,
        int x,
        int y
    )
    {
        Building mobileHeadquarters = GetMobileHeadquarters(hit);
        List<ISceneNode> items =
            mobileHeadquarters != null
                ? new List<ISceneNode> { mobileHeadquarters }
                : GetPlayerOverlayItems(hit);
        List<ISceneNode> assaultItems = GetPlayerAssaultFleetItems(hit?.Planet);
        string playerFactionId = GetUIContext().GetPlayerFactionInstanceID();
        List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
            hit,
            items,
            playerFactionId,
            mobileHeadquarters,
            fleetCommandController.CanExecutePlanetaryCombat(
                items,
                hit?.Planet,
                StrategyMenuAction.BombardMilitaryFacilities
            ),
            fleetCommandController.CanExecutePlanetaryCombat(
                items,
                hit?.Planet,
                StrategyMenuAction.DestroyPlanet
            ),
            fleetCommandController.CanExecutePlanetaryCombat(
                assaultItems,
                hit?.Planet,
                StrategyMenuAction.PlanetaryAssault
            )
        );
        StrategyStatusTarget statusTarget =
            mobileHeadquarters == null
                ? GetStatusTarget(view)
                : new StrategyStatusTarget(hit.GalaxyMapPlanet, mobileHeadquarters);
        ISceneNode trackingItem = hit?.PlanetImage == true ? hit.Planet : null;
        AddTrackingCommand(commands, trackingItem, playerFactionId);
        if (commands.Count == 0)
            return null;

        PlanetSectorContextMenuSource source = new PlanetSectorContextMenuSource(
            GetSession(view).Window,
            x,
            y,
            items,
            statusTarget,
            trackingItem
        );
        return new ContextMenuRequest(source, commands.Cast<IContextMenuCommand>().ToList(), this);
    }

    /// <summary>
    /// Builds the normal planet-image context menu for a directly supplied strategy planet.
    /// </summary>
    /// <param name="strategyPlanet">The planet represented by the menu.</param>
    /// <param name="hotspotX">The source-space horizontal menu position.</param>
    /// <param name="hotspotY">The source-space vertical menu position.</param>
    /// <returns>The normal planet context-menu request.</returns>
    internal ContextMenuRequest CreatePlanetContextMenu(
        GalaxyMapPlanet strategyPlanet,
        int hotspotX,
        int hotspotY
    )
    {
        if (strategyPlanet?.Planet == null)
            throw new ArgumentNullException(nameof(strategyPlanet));

        string playerFactionId = GetUIContext().GetPlayerFactionInstanceID();
        PlanetSectorWindowHit hit = new PlanetSectorWindowHit(
            strategyPlanet,
            PlanetIcon.None,
            true
        );
        List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
            hit,
            new List<ISceneNode>(),
            playerFactionId
        );
        AddTrackingCommand(commands, strategyPlanet.Planet, playerFactionId);
        PlanetSectorContextMenuSource source = new PlanetSectorContextMenuSource(
            null,
            hotspotX,
            hotspotY,
            Array.Empty<ISceneNode>(),
            new StrategyStatusTarget(strategyPlanet, strategyPlanet.Planet),
            strategyPlanet.Planet
        );
        return new ContextMenuRequest(source, commands.Cast<IContextMenuCommand>().ToList(), this);
    }

    /// <summary>
    /// Adds the optional Idle Bar tracking command to a normal context menu.
    /// </summary>
    /// <param name="commands">The menu receiving the command.</param>
    /// <param name="trackingItem">The entity whose tracking state can change.</param>
    /// <param name="playerFactionId">The current player faction identifier.</param>
    private void AddTrackingCommand(
        List<StrategyMenuCommand> commands,
        ISceneNode trackingItem,
        string playerFactionId
    )
    {
        if (
            !StrategyContextMenuAvailability.CanToggleIdleBarTracking(
                trackingItem,
                playerFactionId,
                idleBarTrackingActions?.IsIdleBarEnabled == true
            )
        )
            return;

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

    /// <summary>
    /// Resolves the player's stationary mobile-HQ building for an HQ-planet hit.
    /// </summary>
    /// <param name="hit">The planet-sector hit being inspected.</param>
    /// <returns>The player's stationary mobile headquarters, or null when unavailable.</returns>
    private Building GetMobileHeadquarters(PlanetSectorWindowHit hit)
    {
        if (hit?.PlanetImage != true || hit.Planet?.IsHeadquarters != true)
            return null;

        string playerFactionId = GetUIContext().GetPlayerFactionInstanceID();

        return hit
            .Planet.GetChildren<Building>()
            .SingleOrDefault(building =>
                building.BuildingType == BuildingType.Headquarters
                && building.OwnerInstanceID == playerFactionId
                && building.Movement == null
            );
    }

    /// <summary>
    /// Routes one selected planet-sector context command.
    /// </summary>
    /// <param name="request">The completed context-menu request.</param>
    /// <param name="command">The selected context-menu command.</param>
    public async void OnContextMenuCommandSelected(
        ContextMenuRequest request,
        IContextMenuCommand command
    )
    {
        if (
            request?.Source is not PlanetSectorContextMenuSource source
            || command is not StrategyMenuCommand strategyCommand
        )
            return;

        switch (strategyCommand.Action)
        {
            case StrategyMenuAction.ToggleIdleBarTracking:
                idleBarTrackingActions.ToggleIdleBarTracking(source.TrackingItem);
                break;
            case StrategyMenuAction.BombardMilitaryFacilities:
            case StrategyMenuAction.BombardCivilianFacilities:
            case StrategyMenuAction.GeneralBombardment:
            case StrategyMenuAction.DestroyPlanet:
            case StrategyMenuAction.PlanetaryAssault:
                if (windowManager.TryGetWindowView(source.Window, out PlanetSectorWindowView view))
                    await TryExecutePlanetaryCombatAsync(view, strategyCommand.Action);
                break;
            case StrategyMenuAction.Encyclopedia:
                actions.OpenPlanetSectorInfo(source.Target);
                break;
            case StrategyMenuAction.Status:
                actions.OpenPlanetSectorStatus(source.Target);
                break;
            case StrategyMenuAction.Scrap:
                confirmationActions.OpenScrapConfirmWindow(source.Window, source.Items);
                break;
            case StrategyMenuAction.Abort:
                confirmationActions.OpenMissionAbortConfirmWindow(source.Window, source.Items);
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
                BeginContextTargeting(source, strategyCommand.Action);
                break;
        }
    }

    /// <summary>
    /// Handles context-menu cancellation without changing planet-sector state.
    /// </summary>
    /// <param name="request">The canceled context-menu request.</param>
    public void OnContextMenuCancelled(ContextMenuRequest request) { }

    /// <summary>
    /// Begins targeting for a planet-sector context command.
    /// </summary>
    /// <param name="source">The immutable planet-sector context selection.</param>
    /// <param name="action">The selected context-menu action.</param>
    private void BeginContextTargeting(
        PlanetSectorContextMenuSource source,
        StrategyMenuAction action
    )
    {
        if (source?.Window == null)
            return;

        targetingController.Begin(
            new TargetingRequest(
                StrategyWindowTargetingSource.GetPrompt(action),
                new StrategyWindowTargetingSource(
                    source.Window,
                    action,
                    source.HotspotX,
                    source.HotspotY,
                    source.Items
                ),
                this,
                remainsActiveAfterSelection: action == StrategyMenuAction.WaypointMove
            ),
            source.HotspotX,
            source.HotspotY
        );
    }

    /// <summary>
    /// Routes a completed planet-sector context target.
    /// </summary>
    /// <param name="request">The completed targeting request.</param>
    /// <param name="target">The selected strategy target.</param>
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
    /// Handles cancellation without changing planet-sector state.
    /// </summary>
    /// <param name="request">The cancelled targeting request.</param>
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
    /// Gets the status target represented by a planet-sector selection.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <returns>The selected status target, or null.</returns>
    public StrategyStatusTarget GetStatusTarget(PlanetSectorWindowView view)
    {
        if (!sessions.TryGetValue(view, out PlanetSectorWindowSession session))
            return null;

        PlanetSectorWindowHit hit = session.GetContextHit() ?? session.GetSelectedHit();
        if (hit?.Icon == PlanetIcon.Fleet)
        {
            List<ISceneNode> fleetItems = GetPlayerFleetItems(hit.Planet);
            return fleetItems.Count == 1
                ? new StrategyStatusTarget(hit.GalaxyMapPlanet, fleetItems[0])
                : null;
        }

        return hit?.GalaxyMapPlanet == null
            ? null
            : new StrategyStatusTarget(hit.GalaxyMapPlanet, hit.Planet);
    }

    /// <summary>
    /// Gets the player-controlled items represented by a planet-sector selection.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <returns>The selected fleet, mission, or mobile-headquarters items.</returns>
    public List<ISceneNode> GetContextItems(PlanetSectorWindowView view)
    {
        if (!sessions.TryGetValue(view, out PlanetSectorWindowSession session))
            return new List<ISceneNode>();

        PlanetSectorWindowHit hit = session.GetContextHit() ?? session.GetSelectedHit();
        Building mobileHeadquarters = GetMobileHeadquarters(hit);
        if (mobileHeadquarters != null)
            return new List<ISceneNode> { mobileHeadquarters };

        return GetPlayerOverlayItems(hit);
    }

    /// <summary>
    /// Executes planetary combat for the selected fleet overlay.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <param name="action">The selected planetary combat action.</param>
    /// <returns>True when planetary combat was executed.</returns>
    public async Task<bool> TryExecutePlanetaryCombatAsync(
        PlanetSectorWindowView view,
        StrategyMenuAction action
    )
    {
        if (!sessions.TryGetValue(view, out PlanetSectorWindowSession session))
            return false;

        PlanetSectorWindowHit hit = session.GetContextHit() ?? session.GetSelectedHit();
        List<ISceneNode> items =
            hit?.Icon == PlanetIcon.Fleet
                ? action == StrategyMenuAction.PlanetaryAssault
                    ? GetPlayerAssaultFleetItems(hit.Planet)
                    : GetPlayerFleetItems(hit.Planet)
                : new List<ISceneNode>();
        GameRoot requestGame = getUIContext()?.Game;
        CombatReport report = await fleetCommandController.ExecutePlanetaryCombatAsync(
            items,
            hit?.Planet,
            action
        );
        if (report == null)
            return false;

        if (
            view != null
            && sessions.TryGetValue(view, out PlanetSectorWindowSession currentSession)
            && ReferenceEquals(session, currentSession)
            && ReferenceEquals(requestGame, getUIContext()?.Game)
        )
        {
            actions.OpenPlanetSectorBattleResult(report);
        }
        return true;
    }

    /// <summary>
    /// Clears selection and context state for one planet-sector window.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    public void ClearSelection(PlanetSectorWindowView view)
    {
        if (sessions.TryGetValue(view, out PlanetSectorWindowSession session))
            session.ClearSelection();
    }

    /// <summary>
    /// Tries to create a fleet or mobile-headquarters drag preview for one planet-sector window.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <param name="sourceX">The source-space horizontal pointer coordinate.</param>
    /// <param name="sourceY">The source-space vertical pointer coordinate.</param>
    /// <param name="preview">Receives the drag preview.</param>
    /// <returns>True when the current movable selection produced a preview.</returns>
    public bool TryGetDragPreview(
        PlanetSectorWindowView view,
        int sourceX,
        int sourceY,
        out DragPreview preview
    )
    {
        preview = null;
        if (!sessions.TryGetValue(view, out PlanetSectorWindowSession session))
            return false;

        PlanetSectorWindowHit hit = session.GetContextHit() ?? session.GetSelectedHit();
        if (GetMobileHeadquarters(hit) != null)
        {
            return view.TryGetHeadquartersDragPreview(
                hit.Element,
                session.Window.X,
                session.Window.Y,
                sourceX,
                sourceY,
                out preview
            );
        }

        return hit?.Icon == PlanetIcon.Fleet
            && GetPlayerFleetItems(hit.Planet).Count > 0
            && view.TryGetFleetDragPreview(
                hit.Element,
                session.Window.X,
                session.Window.Y,
                sourceX,
                sourceY,
                out preview
            );
    }

    /// <summary>
    /// Creates a targeting result from one semantic planet-sector hit.
    /// </summary>
    /// <param name="hit">The semantic planet-sector hit.</param>
    /// <param name="request">The active targeting request.</param>
    /// <param name="fleetTarget">The first fleet represented by the fleet overlay.</param>
    /// <returns>The strategy mission target, or null.</returns>
    internal static StrategyMissionTarget CreateTargetForHit(
        PlanetSectorWindowHit hit,
        TargetingRequest request,
        ISceneNode fleetTarget
    )
    {
        if (hit?.GalaxyMapPlanet == null)
            return null;
        if (
            hit.Icon == PlanetIcon.Fleet
            && fleetTarget != null
            && IsManufacturingDestinationRequest(request)
        )
            return new StrategyMissionTarget(hit.GalaxyMapPlanet, fleetTarget);
        if (hit.Icon != PlanetIcon.None || hit.PlanetImage)
        {
            return new StrategyMissionTarget(
                hit.GalaxyMapPlanet,
                hit.GalaxyMapPlanet.Planet,
                hit.Icon == PlanetIcon.Mission
            );
        }
        return null;
    }

    /// <summary>
    /// Resolves the planet or overlay under the pointer without changing selection.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <param name="session">The active planet-sector session.</param>
    /// <param name="eventData">The pointer event.</param>
    /// <returns>The hit in the current sector, or null for empty space.</returns>
    private static PlanetSectorWindowHit GetPointerHit(
        PlanetSectorWindowView view,
        PlanetSectorWindowSession session,
        PointerEventData eventData
    )
    {
        return view.TryCreateElement(eventData, out PlanetSectorWindowElement element)
            ? session.ResolveHit(element)
            : null;
    }

    /// <summary>
    /// Handles an eligible semantic planet click.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <param name="element">The semantic presentation element.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandlePlanetClicked(
        PlanetSectorWindowView view,
        PlanetSectorWindowElement element,
        PointerEventData eventData
    )
    {
        PlanetSectorWindowHit hit = ResolveHit(view, element);
        if (
            (eventData?.clickCount ?? 0) < (getQuickOpenMapItems() ? 1 : 2)
            || targetingController.IsTargeting
            || hit?.Icon == PlanetIcon.None
            || !TryGetDesktopPosition(view, eventData, out int x, out int y)
        )
            return;

        actions.OpenPlanetSectorPlanetWindow(hit.GalaxyMapPlanet, hit.Icon, x, y);
    }

    /// <summary>
    /// Clears planet-sector hover state.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    private void HandlePlanetHoverCleared(PlanetSectorWindowView view)
    {
        if (
            sessions.TryGetValue(view, out PlanetSectorWindowSession session)
            && session.ClearHover()
        )
            markDirty();
    }

    /// <summary>
    /// Updates planet-sector hover state.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <param name="element">The semantic presentation element.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandlePlanetHovered(
        PlanetSectorWindowView view,
        PlanetSectorWindowElement element,
        PointerEventData eventData
    )
    {
        PlanetSectorWindowHit hit = ResolveHit(view, element);
        if (
            sessions.TryGetValue(view, out PlanetSectorWindowSession session)
            && session.SetHover(hit)
        )
            markDirty();
    }

    /// <summary>
    /// Updates selection and begins a fleet or mobile-headquarters drag candidate when appropriate.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <param name="element">The semantic presentation element.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandlePlanetPressed(
        PlanetSectorWindowView view,
        PlanetSectorWindowElement element,
        PointerEventData eventData
    )
    {
        PlanetSectorWindowHit hit = ResolveHit(view, element);
        if (
            !sessions.TryGetValue(view, out PlanetSectorWindowSession session)
            || hit == null
            || eventData == null
        )
            return;

        if (
            eventData.button
            is PointerEventData.InputButton.Left
                or PointerEventData.InputButton.Right
        )
            session.Window.RequestFocus();
        if (
            targetingController.IsTargeting
            && eventData.button == PointerEventData.InputButton.Left
        )
            return;

        Building mobileHeadquarters = GetMobileHeadquarters(hit);
        session.CaptureHit(hit, mobileHeadquarters != null);
        if (eventData.button == PointerEventData.InputButton.Right)
        {
            session.Window.RequestContext(eventData);
            markDirty();
            return;
        }

        if (eventData.button != PointerEventData.InputButton.Left)
            return;

        if (hit.Icon == PlanetIcon.Fleet || mobileHeadquarters != null)
            startItemDrag(session.Window, eventData);

        markDirty();
    }

    /// <summary>
    /// Tries to complete the active targeting request from a planet release or drop.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <param name="element">The semantic presentation element.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandlePlanetReleased(
        PlanetSectorWindowView view,
        PlanetSectorWindowElement element,
        PointerEventData eventData
    )
    {
        PlanetSectorWindowHit hit = ResolveHit(view, element);
        if (targetingController.IsTargeting && hit != null)
        {
            StrategyMissionTarget target = CreateTargetForHit(
                hit,
                targetingController.ActiveRequest,
                GetFirstFleetTarget(hit.Planet)
            );
            if (target != null)
                targetingController.TrySelectTarget(target);
        }

        endItemDrag(eventData);
    }

    /// <summary>
    /// Releases subscriptions and state for a destroyed planet-sector view.
    /// </summary>
    /// <param name="view">The destroyed planet-sector view.</param>
    private void HandleViewDestroyed(PlanetSectorWindowView view)
    {
        if (ReferenceEquals(view, null) || !boundViews.Remove(view))
            return;

        view.Clicked -= HandlePlanetClicked;
        view.Destroyed -= HandleViewDestroyed;
        view.HoverCleared -= HandlePlanetHoverCleared;
        view.Hovered -= HandlePlanetHovered;
        view.Pressed -= HandlePlanetPressed;
        view.Released -= HandlePlanetReleased;
        sessions.Remove(view);
    }

    /// <summary>
    /// Converts a pointer event into source-space desktop coordinates.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <param name="eventData">The pointer event.</param>
    /// <param name="x">Receives the horizontal desktop coordinate.</param>
    /// <param name="y">Receives the vertical desktop coordinate.</param>
    /// <returns>True when the source window resolved the pointer position.</returns>
    private bool TryGetDesktopPosition(
        PlanetSectorWindowView view,
        PointerEventData eventData,
        out int x,
        out int y
    )
    {
        x = 0;
        y = 0;
        return eventData != null
            && sessions.TryGetValue(view, out PlanetSectorWindowSession session)
            && session.Window.TryGetDesktopPosition(eventData, eventData.position, out x, out y);
    }

    /// <summary>
    /// Resolves a presentation element against one view's controller-owned session.
    /// </summary>
    /// <param name="view">The source planet-sector view.</param>
    /// <param name="element">The selected presentation element.</param>
    /// <returns>The resolved strategy hit, or null.</returns>
    private PlanetSectorWindowHit ResolveHit(
        PlanetSectorWindowView view,
        PlanetSectorWindowElement element
    )
    {
        return view != null && sessions.TryGetValue(view, out PlanetSectorWindowSession session)
            ? session.ResolveHit(element)
            : null;
    }

    /// <summary>
    /// Gets the first fleet represented by a planet's fleet window.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <returns>The first fleet in fleet-window order, or null.</returns>
    private static Fleet GetFirstFleetTarget(Planet planet)
    {
        return planet?.GetChildren<Fleet>().FirstOrDefault();
    }

    /// <summary>
    /// Gets the player-controlled scene nodes represented by one planet overlay.
    /// </summary>
    /// <param name="hit">The selected planet-sector hit.</param>
    /// <returns>The represented player-controlled scene nodes.</returns>
    private List<ISceneNode> GetPlayerOverlayItems(PlanetSectorWindowHit hit)
    {
        return hit?.Icon switch
        {
            PlanetIcon.Fleet => GetPlayerFleetItems(hit.Planet),
            PlanetIcon.Mission => GetPlayerMissionItems(hit.Planet),
            _ => new List<ISceneNode>(),
        };
    }

    /// <summary>
    /// Gets all player-controlled fleets at one planet.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <returns>The player-controlled fleet nodes.</returns>
    private List<ISceneNode> GetPlayerFleetItems(Planet planet)
    {
        string playerFactionId = GetUIContext().GetPlayerFactionInstanceID();
        return planet
                ?.GetChildren<Fleet>()
                .Cast<ISceneNode>()
                .Where(fleet =>
                    StrategyContextMenuAvailability.PlayerControlsItem(fleet, playerFactionId)
                )
                .ToList()
            ?? new List<ISceneNode>();
    }

    /// <summary>
    /// Gets the player-controlled fleets at one planet that can join an assault.
    /// </summary>
    /// <param name="planet">The planet being assaulted.</param>
    /// <returns>The fleets independently eligible to join the assault.</returns>
    private List<ISceneNode> GetPlayerAssaultFleetItems(Planet planet)
    {
        return GetPlayerFleetItems(planet)
            .Where(item =>
                fleetCommandController.CanExecutePlanetaryCombat(
                    new[] { item },
                    planet,
                    StrategyMenuAction.PlanetaryAssault
                )
            )
            .ToList();
    }

    /// <summary>
    /// Gets all player-controlled missions represented by one planet mission overlay.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <returns>The player-controlled mission nodes.</returns>
    private List<ISceneNode> GetPlayerMissionItems(Planet planet)
    {
        string playerFactionId = GetUIContext().GetPlayerFactionInstanceID();
        return planet
                ?.GetChildren<Mission>()
                .Cast<ISceneNode>()
                .Where(mission =>
                    StrategyContextMenuAvailability.PlayerControlsItem(mission, playerFactionId)
                )
                .ToList()
            ?? new List<ISceneNode>();
    }

    /// <summary>
    /// Determines whether a request assigns a manufacturing lane to a fleet container.
    /// </summary>
    /// <param name="request">The active targeting request.</param>
    /// <returns>True when the request selects a manufacturing destination.</returns>
    private static bool IsManufacturingDestinationRequest(TargetingRequest request)
    {
        return request?.Source
            is IStrategyTargetingSource { Action: StrategyMenuAction.Destination };
    }

    /// <summary>
    /// Opens a sector window in a specific authored slot.
    /// </summary>
    /// <param name="sector">The sector to display.</param>
    /// <param name="target">The authored sector position.</param>
    private void OpenAt(GalaxyMapSector sector, int target)
    {
        UIWindow existing = FindWindow(target);
        if (existing != null)
            closeWindow(existing, true);

        Vector2Int position = getWindowPosition(target);
        UIWindow window = windowManager.CreateWindow(
            windowLayer.PlanetSectorWindowPrefab,
            windowLayer.GetWindowParent(false),
            $"PlanetSectorWindow-{sector.PlanetSector.GetDisplayName()}",
            position.x,
            position.y,
            windowLayer.GetWindowSize(windowLayer.PlanetSectorWindowPrefab),
            false,
            false,
            false,
            true,
            out PlanetSectorWindowView view
        );
        if (!TryInitializeWindow(view, window, sector, target))
        {
            windowManager.DestroyWindow(window);
            return;
        }

        markDirty();
    }

    /// <summary>
    /// Finds the registered planet-sector window occupying an authored slot.
    /// </summary>
    /// <param name="position">The authored sector position.</param>
    /// <returns>The matching registered window, or null.</returns>
    private UIWindow FindWindow(int position)
    {
        foreach (UIWindow window in windowManager.Windows)
        {
            if (
                windowManager.TryGetWindowView(window, out PlanetSectorWindowView view)
                && sessions.TryGetValue(view, out PlanetSectorWindowSession session)
                && session.SectorPosition == position
            )
                return window;
        }

        return null;
    }

    /// <summary>
    /// Selects the first available authored sector slot, replacing the first slot when full.
    /// </summary>
    /// <returns>The selected authored sector position.</returns>
    private int GetTargetPosition()
    {
        return GetAvailablePosition() ?? _sectorWindowPositionOrder[0];
    }

    /// <summary>
    /// Finds the first unoccupied authored sector slot.
    /// </summary>
    /// <returns>The available slot, or null when all slots are occupied.</returns>
    private int? GetAvailablePosition()
    {
        foreach (int position in _sectorWindowPositionOrder)
        {
            if (FindWindow(position) == null)
                return position;
        }

        return null;
    }

    /// <summary>
    /// Gets the authored sector slot following a current position.
    /// </summary>
    /// <param name="position">The current authored sector position.</param>
    /// <returns>The next authored sector position.</returns>
    private static int GetNextPosition(int position)
    {
        int index = Array.IndexOf(_sectorWindowPositionOrder, position);
        if (index < 0)
            return _sectorWindowPositionOrder[0];

        return _sectorWindowPositionOrder[(index + 1) % _sectorWindowPositionOrder.Length];
    }

    /// <summary>
    /// Resolves a projected sector against a refreshed sector collection.
    /// </summary>
    /// <param name="sector">The previous projected sector.</param>
    /// <param name="sectors">The refreshed visible sectors.</param>
    /// <returns>The refreshed sector, or null when it is no longer represented.</returns>
    private static GalaxyMapSector FindFreshSector(
        GalaxyMapSector sector,
        IReadOnlyList<GalaxyMapSector> sectors
    )
    {
        string sectorId = sector?.PlanetSector?.InstanceID;
        return sectorId == null
            ? null
            : sectors.FirstOrDefault(item => item.PlanetSector?.InstanceID == sectorId);
    }

    /// <summary>
    /// Gets the current strategy presentation context.
    /// </summary>
    /// <returns>The current presentation context.</returns>
    private UIContext GetUIContext()
    {
        return getUIContext()
            ?? throw new InvalidOperationException("The strategy UI context is unavailable.");
    }

    /// <summary>
    /// Gets the controller-owned session for an initialized planet-sector view.
    /// </summary>
    /// <param name="view">The initialized planet-sector view.</param>
    /// <returns>The controller-owned session.</returns>
    private PlanetSectorWindowSession GetSession(PlanetSectorWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (!sessions.TryGetValue(view, out PlanetSectorWindowSession session))
        {
            throw new InvalidOperationException(
                "The planet-sector view has not been initialized by this controller."
            );
        }

        return session;
    }

    /// <summary>
    /// Verifies that command and interaction routing is available.
    /// </summary>
    private void EnsureInitialized()
    {
        if (
            actions == null
            || commandActions == null
            || confirmationActions == null
            || endItemDrag == null
            || startItemDrag == null
        )
        {
            throw new InvalidOperationException(
                $"{nameof(PlanetSectorWindowController)} must be initialized before use."
            );
        }
    }

    /// <summary>
    /// Captures immutable command state for one open planet-sector context menu.
    /// </summary>
    private sealed class PlanetSectorContextMenuSource : IStrategyContextMenuSource
    {
        public int HotspotX { get; }

        public int HotspotY { get; }

        public IReadOnlyList<ISceneNode> Items { get; }

        public StrategyStatusTarget Target { get; }

        public ISceneNode TrackingItem { get; }

        public UIWindow Window { get; }

        /// <summary>
        /// Creates one planet-sector context-menu source snapshot.
        /// </summary>
        /// <param name="window">The source planet-sector window.</param>
        /// <param name="hotspotX">The menu hotspot horizontal coordinate.</param>
        /// <param name="hotspotY">The menu hotspot vertical coordinate.</param>
        /// <param name="items">The selected fleet items.</param>
        /// <param name="target">The selected status target.</param>
        /// <param name="trackingItem">The explicitly selected idle-bar tracking subject.</param>
        public PlanetSectorContextMenuSource(
            UIWindow window,
            int hotspotX,
            int hotspotY,
            IReadOnlyList<ISceneNode> items,
            StrategyStatusTarget target,
            ISceneNode trackingItem
        )
        {
            Window = window;
            HotspotX = hotspotX;
            HotspotY = hotspotY;
            Items = new List<ISceneNode>(items ?? Array.Empty<ISceneNode>()).AsReadOnly();
            Target = target;
            TrackingItem = trackingItem;
        }
    }

    /// <summary>
    /// Contains controller-owned state for one planet-sector window.
    /// </summary>
    private sealed class PlanetSectorWindowSession
    {
        private PlanetIcon contextIcon;
        private bool contextPlanetImage;
        private string contextPlanetInstanceId;

        public PlanetIcon HoveredIcon { get; private set; }

        public string HoveredPlanetInstanceId { get; private set; }

        public GalaxyMapSector Sector { get; private set; }

        public bool AwaitingRender { get; set; }

        public PlanetIcon SelectedIcon { get; private set; }

        public string SelectedPlanetInstanceId { get; private set; }

        public int SectorPosition { get; private set; }

        public UIWindow Window { get; }

        /// <summary>
        /// Creates a planet-sector session for one window shell.
        /// </summary>
        /// <param name="window">The owning window shell.</param>
        public PlanetSectorWindowSession(UIWindow window)
        {
            Window = window ?? throw new ArgumentNullException(nameof(window));
        }

        /// <summary>
        /// Initializes the strategy identity and authored placement owned by the session.
        /// </summary>
        /// <param name="sector">The represented strategy sector.</param>
        /// <param name="sectorPosition">The authored sector-window position slot.</param>
        public void Initialize(GalaxyMapSector sector, int sectorPosition)
        {
            Sector = sector ?? throw new ArgumentNullException(nameof(sector));
            SelectSectorPosition(sectorPosition);
            ReconcileSelection();
        }

        /// <summary>
        /// Replaces the represented sector and removes stale interaction state.
        /// </summary>
        /// <param name="sector">The replacement strategy sector.</param>
        public void ReconcileSector(GalaxyMapSector sector)
        {
            Sector = sector ?? throw new ArgumentNullException(nameof(sector));
            AwaitingRender = true;
            ReconcileSelection();
        }

        /// <summary>
        /// Selects the authored window position owned by this session.
        /// </summary>
        /// <param name="sectorPosition">The requested sector-window position slot.</param>
        public void SelectSectorPosition(int sectorPosition)
        {
            SectorPosition = sectorPosition;
        }

        /// <summary>
        /// Resolves the stored context identity against the current sector projection.
        /// </summary>
        /// <returns>The current context hit, or null.</returns>
        public PlanetSectorWindowHit GetContextHit()
        {
            return GetStoredHit(contextPlanetInstanceId, contextIcon, contextPlanetImage);
        }

        /// <summary>
        /// Resolves the stored selection identity against the current sector projection.
        /// </summary>
        /// <returns>The current selected hit, or null.</returns>
        public PlanetSectorWindowHit GetSelectedHit()
        {
            return GetStoredHit(
                SelectedPlanetInstanceId,
                SelectedIcon,
                SelectedIcon == PlanetIcon.None
            );
        }

        /// <summary>
        /// Resolves the stored hover identity against the current sector projection.
        /// </summary>
        /// <returns>The current hovered hit, or null.</returns>
        public PlanetSectorWindowHit GetHoveredHit()
        {
            return GetStoredHit(
                HoveredPlanetInstanceId,
                HoveredIcon,
                HoveredIcon == PlanetIcon.None
            );
        }

        /// <summary>
        /// Resolves one presentation element against the current sector projection.
        /// </summary>
        /// <param name="element">The selected presentation element.</param>
        /// <returns>The resolved semantic hit, or null.</returns>
        public PlanetSectorWindowHit ResolveHit(PlanetSectorWindowElement element)
        {
            if (
                Sector?.Planets == null
                || element == null
                || element.PlanetIndex < 0
                || element.PlanetIndex >= Sector.Planets.Count
            )
                return null;

            GalaxyMapPlanet planet = Sector.Planets[element.PlanetIndex];
            return planet?.Planet == null
                ? null
                : new PlanetSectorWindowHit(
                    planet,
                    element.PlanetIndex,
                    element.Icon,
                    element.PlanetImage
                );
        }

        /// <summary>
        /// Records a click for context commands. Only an icon or mobile headquarters replaces the selection.
        /// </summary>
        /// <param name="hit">The planet-sector hit.</param>
        /// <param name="mobileHeadquarters">Whether the planet image represents a movable headquarters.</param>
        public void CaptureHit(PlanetSectorWindowHit hit, bool mobileHeadquarters)
        {
            contextPlanetInstanceId = hit?.Planet?.InstanceID;
            contextIcon = hit?.Icon ?? PlanetIcon.None;
            contextPlanetImage = hit?.PlanetImage == true;

            if (hit?.Planet == null || (hit.Icon == PlanetIcon.None && !mobileHeadquarters))
                return;

            SelectedPlanetInstanceId = hit.Planet.InstanceID;
            SelectedIcon = hit.Icon;
        }

        /// <summary>
        /// Updates the hovered semantic planet icon.
        /// </summary>
        /// <param name="hit">The semantic planet hit.</param>
        /// <returns>True when hover state changed.</returns>
        public bool SetHover(PlanetSectorWindowHit hit)
        {
            string planetInstanceId = hit?.Planet?.InstanceID;
            PlanetIcon icon = hit?.Icon ?? PlanetIcon.None;
            if (
                string.Equals(HoveredPlanetInstanceId, planetInstanceId, StringComparison.Ordinal)
                && HoveredIcon == icon
            )
                return false;

            HoveredPlanetInstanceId = planetInstanceId;
            HoveredIcon = icon;
            return true;
        }

        /// <summary>
        /// Clears hovered planet state.
        /// </summary>
        /// <returns>True when hover state changed.</returns>
        public bool ClearHover()
        {
            if (string.IsNullOrEmpty(HoveredPlanetInstanceId) && HoveredIcon == PlanetIcon.None)
                return false;

            HoveredPlanetInstanceId = null;
            HoveredIcon = PlanetIcon.None;
            return true;
        }

        /// <summary>
        /// Clears context hit state.
        /// </summary>
        public void ClearContextHit()
        {
            contextPlanetInstanceId = null;
            contextIcon = PlanetIcon.None;
            contextPlanetImage = false;
        }

        /// <summary>
        /// Clears selected and context hit state.
        /// </summary>
        public void ClearSelection()
        {
            SelectedPlanetInstanceId = null;
            SelectedIcon = PlanetIcon.None;
            ClearContextHit();
        }

        /// <summary>
        /// Removes state that no longer resolves in the represented sector.
        /// </summary>
        public void ReconcileSelection()
        {
            HashSet<string> planetIds = new HashSet<string>(
                Sector
                    ?.Planets?.Select(planet => planet?.Planet?.InstanceID)
                    .Where(instanceId => !string.IsNullOrEmpty(instanceId))
                    ?? Enumerable.Empty<string>(),
                StringComparer.Ordinal
            );
            if (!planetIds.Contains(SelectedPlanetInstanceId))
            {
                SelectedPlanetInstanceId = null;
                SelectedIcon = PlanetIcon.None;
            }
            if (!planetIds.Contains(contextPlanetInstanceId))
                ClearContextHit();
            if (!planetIds.Contains(HoveredPlanetInstanceId))
                ClearHover();
        }

        /// <summary>
        /// Resolves stored hit identity against the current sector projection.
        /// </summary>
        /// <param name="planetInstanceId">The stored planet identifier.</param>
        /// <param name="icon">The stored planet icon.</param>
        /// <param name="planetImage">Whether the planet image was hit.</param>
        /// <returns>The resolved semantic hit, or null.</returns>
        private PlanetSectorWindowHit GetStoredHit(
            string planetInstanceId,
            PlanetIcon icon,
            bool planetImage
        )
        {
            int planetIndex = FindPlanetIndex(planetInstanceId);
            return planetIndex < 0
                ? null
                : new PlanetSectorWindowHit(
                    Sector.Planets[planetIndex],
                    planetIndex,
                    icon,
                    planetImage
                );
        }

        /// <summary>
        /// Finds a planet's stable presentation index in the current sector.
        /// </summary>
        /// <param name="planetInstanceId">The planet identifier to find.</param>
        /// <returns>The matching index, or -1.</returns>
        private int FindPlanetIndex(string planetInstanceId)
        {
            if (Sector?.Planets == null || string.IsNullOrEmpty(planetInstanceId))
                return -1;

            for (int index = 0; index < Sector.Planets.Count; index++)
            {
                if (
                    string.Equals(
                        Sector.Planets[index]?.Planet?.InstanceID,
                        planetInstanceId,
                        StringComparison.Ordinal
                    )
                )
                    return index;
            }

            return -1;
        }
    }
}

/// <summary>
/// Identifies a visible planet-sector element selected by pointer geometry.
/// </summary>
public sealed class PlanetSectorWindowHit
{
    public PlanetSectorWindowElement Element =>
        new PlanetSectorWindowElement(PlanetIndex, Icon, PlanetImage);

    public GalaxyMapPlanet GalaxyMapPlanet { get; }

    public PlanetIcon Icon { get; }

    public Planet Planet => GalaxyMapPlanet?.Planet;

    public int PlanetIndex { get; }

    public bool PlanetImage { get; }

    /// <summary>
    /// Creates a semantic planet-sector hit.
    /// </summary>
    /// <param name="galaxyMapPlanet">The represented strategy planet.</param>
    /// <param name="icon">The represented planet icon.</param>
    /// <param name="planetImage">Whether the planet image was hit.</param>
    public PlanetSectorWindowHit(GalaxyMapPlanet galaxyMapPlanet, PlanetIcon icon, bool planetImage)
        : this(galaxyMapPlanet, -1, icon, planetImage) { }

    /// <summary>
    /// Creates a semantic planet-sector hit resolved from a presentation element.
    /// </summary>
    /// <param name="galaxyMapPlanet">The represented strategy planet.</param>
    /// <param name="planetIndex">The planet's position in the represented sector.</param>
    /// <param name="icon">The represented planet icon.</param>
    /// <param name="planetImage">Whether the planet image was hit.</param>
    internal PlanetSectorWindowHit(
        GalaxyMapPlanet galaxyMapPlanet,
        int planetIndex,
        PlanetIcon icon,
        bool planetImage
    )
    {
        GalaxyMapPlanet = galaxyMapPlanet;
        PlanetIndex = planetIndex;
        Icon = icon;
        PlanetImage = planetImage;
    }
}
