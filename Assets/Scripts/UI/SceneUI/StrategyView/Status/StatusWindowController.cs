using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;

/// <summary>
/// Performs window-level actions requested by the status feature.
/// </summary>
public interface IStatusWindowActions
{
    /// <summary>
    /// Opens Encyclopedia information for a status target.
    /// </summary>
    /// <param name="target">The status target whose information should open.</param>
    void OpenStatusInfo(StrategyStatusTarget target);

    /// <summary>
    /// Opens the manufacturing source represented by an in-progress status target.
    /// </summary>
    /// <param name="producerPlanetId">The producing planet identifier.</param>
    /// <param name="sourceX">The source window's horizontal coordinate.</param>
    /// <param name="sourceY">The source window's vertical coordinate.</param>
    void OpenStatusManufacturingSource(string producerPlanetId, int sourceX, int sourceY);
}

/// <summary>
/// Owns status sessions, domain projection, themed assets, and semantic action routing.
/// </summary>
public sealed class StatusWindowController
{
    private readonly HashSet<StatusWindowView> boundViews = new HashSet<StatusWindowView>();
    private readonly Action<UIWindow> closeWindow;
    private readonly Func<Vector2Int> getWindowPosition;
    private readonly Func<IReadOnlyList<GalaxyMapSector>> getSectors;
    private readonly Func<UIContext> getUIContext;
    private readonly Func<string, ISceneNode> findVisibleNode;
    private readonly Action markDirty;
    private readonly Action<string> playSfx;
    private readonly Dictionary<StatusWindowView, StatusWindowSession> sessions =
        new Dictionary<StatusWindowView, StatusWindowSession>();
    private readonly StrategyWindowLayerView windowLayer;
    private readonly UIWindowManager windowManager;
    private IStatusWindowActions actions;

    /// <summary>
    /// Creates a status-window controller with its presentation dependency.
    /// </summary>
    /// <param name="getUIContext">Returns the current strategy presentation context.</param>
    /// <param name="windowLayer">Provides the authored status prefab and modal layer.</param>
    /// <param name="windowManager">Owns strategy-window creation and registration.</param>
    /// <param name="getSectors">Returns the visible sectors in presentation order.</param>
    /// <param name="findVisibleNode">Resolves a node from the visible galaxy snapshot.</param>
    /// <param name="playSfx">Plays a strategy UI sound effect.</param>
    /// <param name="getWindowPosition">Returns the authored status-window placement.</param>
    /// <param name="closeWindow">Closes a registered strategy window.</param>
    /// <param name="markDirty">Invalidates strategy presentation after window changes.</param>
    public StatusWindowController(
        Func<UIContext> getUIContext,
        StrategyWindowLayerView windowLayer,
        UIWindowManager windowManager,
        Func<IReadOnlyList<GalaxyMapSector>> getSectors,
        Func<string, ISceneNode> findVisibleNode,
        Action<string> playSfx,
        Func<Vector2Int> getWindowPosition,
        Action<UIWindow> closeWindow,
        Action markDirty
    )
    {
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
        this.windowLayer = windowLayer ?? throw new ArgumentNullException(nameof(windowLayer));
        this.windowManager =
            windowManager ?? throw new ArgumentNullException(nameof(windowManager));
        this.getSectors = getSectors ?? throw new ArgumentNullException(nameof(getSectors));
        this.findVisibleNode =
            findVisibleNode ?? throw new ArgumentNullException(nameof(findVisibleNode));
        this.playSfx = playSfx ?? throw new ArgumentNullException(nameof(playSfx));
        this.getWindowPosition =
            getWindowPosition ?? throw new ArgumentNullException(nameof(getWindowPosition));
        this.closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        this.markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
    }

    /// <summary>
    /// Supplies owning window actions after the strategy controller graph is constructed.
    /// </summary>
    /// <param name="windowActions">The feature-specific status actions.</param>
    public void Initialize(IStatusWindowActions windowActions)
    {
        actions = windowActions ?? throw new ArgumentNullException(nameof(windowActions));
    }

    /// <summary>
    /// Starts a status session for one authored view.
    /// </summary>
    /// <param name="view">The destination status view.</param>
    /// <param name="target">The entity or manufacturing summary to present.</param>
    /// <param name="infoDisabled">Whether Encyclopedia navigation is unavailable.</param>
    /// <returns>True when a valid status session was created.</returns>
    public bool TryInitializeWindow(
        StatusWindowView view,
        StrategyStatusTarget target,
        bool infoDisabled
    )
    {
        UIWindow window = view == null ? null : view.GetComponent<UIWindow>();
        if (view == null || window == null || target == null)
            return false;

        BindWindow(view);
        sessions[view] = new StatusWindowSession(window, target, infoDisabled, findVisibleNode);
        return true;
    }

    /// <summary>
    /// Toggles the exclusive status window for a resolved target.
    /// </summary>
    /// <param name="target">The entity or manufacturing summary to present.</param>
    /// <param name="infoDisabled">Whether Encyclopedia navigation is unavailable.</param>
    /// <returns>True when the target initialized a status window.</returns>
    public bool Open(StrategyStatusTarget target, bool infoDisabled = false)
    {
        if (target == null)
            return false;

        Vector2Int position = getWindowPosition();
        UIWindow window = windowManager.ToggleExclusiveWindow(
            windowLayer.StatusWindowPrefab,
            windowLayer.GetWindowParent(true),
            $"StatusWindow-{target.Item?.GetDisplayName() ?? target.Planet?.Planet?.GetDisplayName() ?? target.ManufacturingType?.ToString() ?? "UnknownTarget"}",
            position.x,
            position.y,
            windowLayer.GetWindowSize(windowLayer.StatusWindowPrefab),
            false,
            existingView => MatchesTarget(existingView, target),
            out StatusWindowView view
        );
        if (window == null)
            return false;

        if (!TryInitializeWindow(view, target, infoDisabled))
        {
            windowManager.DestroyWindow(window);
            return false;
        }

        markDirty();
        return true;
    }

    /// <summary>
    /// Determines whether a status view already represents a requested semantic target.
    /// </summary>
    /// <param name="view">The bound status view to inspect.</param>
    /// <param name="target">The requested status target.</param>
    /// <returns>True when the current and requested targets have the same stable identity.</returns>
    private bool MatchesTarget(StatusWindowView view, StrategyStatusTarget target)
    {
        if (
            view == null
            || target == null
            || !sessions.TryGetValue(view, out StatusWindowSession session)
        )
            return false;

        StrategyStatusTarget current = session.Target;
        return current != null
            && HaveSameItem(current.Item, target.Item)
            && HaveSamePlanet(current.Planet, target.Planet)
            && current.ManufacturingType == target.ManufacturingType;
    }

    /// <summary>
    /// Compares optional scene nodes by stable identity and then object identity when unsaved.
    /// </summary>
    /// <param name="left">The current scene node.</param>
    /// <param name="right">The requested scene node.</param>
    /// <returns>True when both values identify the same scene node.</returns>
    private static bool HaveSameItem(ISceneNode left, ISceneNode right)
    {
        if (left == null || right == null)
            return left == null && right == null;

        string leftId = left.GetInstanceID();
        string rightId = right.GetInstanceID();
        return string.IsNullOrEmpty(leftId) || string.IsNullOrEmpty(rightId)
            ? ReferenceEquals(left, right)
            : string.Equals(leftId, rightId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Compares optional galaxy-map planets by stable identity and then object identity when unsaved.
    /// </summary>
    /// <param name="left">The current galaxy-map planet.</param>
    /// <param name="right">The requested galaxy-map planet.</param>
    /// <returns>True when both values identify the same planet.</returns>
    private static bool HaveSamePlanet(GalaxyMapPlanet left, GalaxyMapPlanet right)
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
    /// Renders every registered status window.
    /// </summary>
    public void RenderWindows()
    {
        foreach (UIWindow window in windowManager.Windows)
        {
            if (windowManager.TryGetWindowView(window, out StatusWindowView view))
                RenderWindow(view, window);
        }
    }

    /// <summary>
    /// Rebinds status targets to the refreshed visible galaxy snapshot.
    /// </summary>
    /// <param name="sectors">The refreshed visible sectors.</param>
    public void ReconcileWindows(IReadOnlyList<GalaxyMapSector> sectors)
    {
        if (sectors == null)
            return;

        List<UIWindow> invalidWindows = new List<UIWindow>();
        foreach (StatusWindowSession session in sessions.Values)
        {
            if (!session.Reconcile(sectors))
                invalidWindows.Add(session.Window);
        }

        foreach (UIWindow window in invalidWindows)
            closeWindow(window);
    }

    /// <summary>
    /// Subscribes the controller to one status view exactly once.
    /// </summary>
    /// <param name="view">The view to bind.</param>
    public void BindWindow(StatusWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        EnsureInitialized();
        if (!boundViews.Add(view))
            return;

        view.CloseRequested += HandleCloseRequested;
        view.ControlPressed += HandleControlPressed;
        view.Destroyed += HandleViewDestroyed;
        view.InfoRequested += HandleInfoRequested;
        view.ManufacturingSourceRequested += HandleManufacturingSourceRequested;
    }

    /// <summary>
    /// Projects current domain state and renders one status window.
    /// </summary>
    /// <param name="view">The destination status view.</param>
    /// <param name="window">The window shell supplying source-space position.</param>
    public void RenderWindow(StatusWindowView view, UIWindow window)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (window == null)
            throw new ArgumentNullException(nameof(window));

        StatusWindowSession session = GetSession(view);

        UIContext uiContext = GetUIContext();
        GameRoot game = uiContext.Game;
        IReadOnlyList<GalaxyMapSector> sectors =
            getSectors() ?? throw new InvalidOperationException("Status sectors are unavailable.");
        StrategyStatusInfo info = new StrategyStatusInfoBuilder(
            sectors,
            findVisibleNode,
            game.GetPlayerFaction()?.InstanceID,
            game.CurrentTick,
            game.Config?.Jedi,
            typeId =>
                uiContext
                    .EncyclopediaCatalog?.FindEntry(typeId, game.GetPlayerFaction()?.InstanceID)
                    ?.DisplayName
        ).Build(session.Target);
        if (info == null)
            return;

        FactionTheme factionTheme = uiContext.GetTheme(info.OwnerFactionId);
        StatusWindowTheme theme = factionTheme?.StrategyWindows?.Status;
        view.ApplyLayout(
            theme?.Layout,
            theme?.InfoButton?.SourceLayout,
            theme?.CloseButton?.SourceLayout
        );
        (IReadOnlyList<Texture2D> imageTextures, Vector2Int? sharedImagePixelSize) =
            ResolveImageTextures(uiContext, theme, info);
        view.Render(
            new StatusWindowRenderData(
                window.X,
                window.Y,
                uiContext.GetTexture(theme?.BackgroundImagePath),
                info.CenterImage,
                session.InfoDisabled,
                info.Header,
                imageTextures,
                info.Label,
                CreateRows(info.Rows),
                sharedImagePixelSize
            ),
            theme,
            uiContext.GetTexture
        );
        windowManager.ApplyInterfaceLayers(view.gameObject, factionTheme?.InterfaceLayers);
    }

    /// <summary>
    /// Copies projected status values into presentation-only row data.
    /// </summary>
    /// <param name="rows">The projected status values.</param>
    /// <returns>The immutable presentation rows.</returns>
    private static IReadOnlyList<StatusWindowRowRenderData> CreateRows(
        IReadOnlyList<StrategyStatusRow> rows
    )
    {
        List<StatusWindowRowRenderData> result = new List<StatusWindowRowRenderData>();
        foreach (StrategyStatusRow row in rows ?? Array.Empty<StrategyStatusRow>())
            result.Add(
                new StatusWindowRowRenderData(
                    row?.Left,
                    row?.Right,
                    row?.OpensManufacturingSource == true
                )
            );
        return result.AsReadOnly();
    }

    /// <summary>
    /// Resolves the complete status-image stack in its authored draw order.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="theme">The applicable status-window theme.</param>
    /// <param name="info">The projected status information.</param>
    /// <returns>The resolved images and their shared pixel size when they form a ship image.</returns>
    private static (
        IReadOnlyList<Texture2D> Textures,
        Vector2Int? SharedPixelSize
    ) ResolveImageTextures(UIContext uiContext, StatusWindowTheme theme, StrategyStatusInfo info)
    {
        if (
            info.Images.Count == 0
            && info.ImageItems.Count == 1
            && info.ImageItems[0] is IMovable ship
            && ship is CapitalShip or Starfighter
        )
            return ResolveShipArtwork(uiContext, ship);

        if (
            info.Images.Count == 0
            && info.ImageItems.Count == 1
            && info.ImageItems[0] is Planet planet
        )
            return ResolvePlanetArtwork(uiContext, planet);

        List<Texture2D> textures = new List<Texture2D>();
        foreach (StatusWindowImage image in info.Images)
            textures.Add(uiContext.GetTexture(GetImageThemePath(theme, image)));
        foreach (ISceneNode item in info.ImageItems)
            textures.Add(GetPrimaryImageTexture(uiContext, item));
        return (textures.AsReadOnly(), null);
    }

    /// <summary>
    /// Resolves the hull and active status effects for an individual ship.
    /// </summary>
    /// <param name="uiContext">The current strategy presentation context.</param>
    /// <param name="ship">The ship represented by the status window.</param>
    /// <returns>The configured drawing order and the hull dimensions used by all layers.</returns>
    private static (
        IReadOnlyList<Texture2D> Textures,
        Vector2Int? SharedPixelSize
    ) ResolveShipArtwork(UIContext uiContext, IMovable ship)
    {
        Texture2D hull = uiContext.GetEntityTexture(ship, false);
        if (hull == null)
            return (Array.Empty<Texture2D>(), null);
        if (ship is IManufacturable { ManufacturingStatus: ManufacturingStatus.Building })
            return (new[] { hull }, null);

        Texture2D travel =
            ship.GetTransitMovement() != null
                ? uiContext.GetTexture(ship.InTransitImagePath)
                : null;
        bool isDamaged = ship switch
        {
            CapitalShip capitalShip => capitalShip.NeedsRepair,
            Starfighter starfighter => starfighter.HasLosses(),
            _ => false,
        };
        Texture2D damage = isDamaged ? uiContext.GetTexture(ship.DamagedImagePath) : null;
        List<Texture2D> textures = new List<Texture2D>(3);
        foreach (GameplayArtworkLayer layer in GameplayArtworkLayout.GetUnitOrder(ship))
        {
            Texture2D texture = layer switch
            {
                GameplayArtworkLayer.Entity => hull,
                GameplayArtworkLayer.Travel => travel,
                GameplayArtworkLayer.Damage => damage,
                _ => null,
            };
            if (texture != null)
                textures.Add(texture);
        }

        return (textures.AsReadOnly(), new Vector2Int(hull.width, hull.height));
    }

    /// <summary>
    /// Resolves a planet image and its active orbital shipyard overlay.
    /// </summary>
    /// <param name="uiContext">The current strategy presentation context.</param>
    /// <param name="planet">The planet represented by the status window.</param>
    /// <returns>The planet artwork stack and shared pixel size when layered.</returns>
    private static (
        IReadOnlyList<Texture2D> Textures,
        Vector2Int? SharedPixelSize
    ) ResolvePlanetArtwork(UIContext uiContext, Planet planet)
    {
        Texture2D planetTexture = uiContext.GetPlanetTexture(planet);
        if (planetTexture == null)
            return (Array.Empty<Texture2D>(), null);

        Texture2D shipyardTexture = uiContext.GetPlanetShipyardOverlayTexture(planet);
        if (shipyardTexture == null)
            return (new[] { planetTexture }, null);

        return (
            new[] { planetTexture, shipyardTexture },
            new Vector2Int(planetTexture.width, planetTexture.height)
        );
    }

    /// <summary>
    /// Resolves a primary entity image with planet-specific handling.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="item">The represented scene node.</param>
    /// <returns>The resolved entity image, or null.</returns>
    private static Texture2D GetPrimaryImageTexture(UIContext uiContext, ISceneNode item)
    {
        return item is Planet planet
            ? uiContext.GetPlanetTexture(planet)
            : uiContext.GetEntityTexture(item, false);
    }

    /// <summary>
    /// Resolves a themed status-image role to its configured resource path.
    /// </summary>
    /// <param name="theme">The applicable status-window theme.</param>
    /// <param name="image">The requested image role.</param>
    /// <returns>The configured resource path, or null.</returns>
    private static string GetImageThemePath(StatusWindowTheme theme, StatusWindowImage image)
    {
        return image switch
        {
            StatusWindowImage.FleetBanner => theme?.FleetBannerImagePath,
            StatusWindowImage.FleetBannerEnroute => theme?.FleetBannerEnrouteImagePath,
            StatusWindowImage.FleetBannerDamaged => theme?.FleetBannerDamagedImagePath,
            StatusWindowImage.Shipyard => theme?.ShipyardImagePath,
            StatusWindowImage.Construction => theme?.ConstructionImagePath,
            StatusWindowImage.Training => theme?.TrainingImagePath,
            _ => null,
        };
    }

    /// <summary>
    /// Routes a semantic Encyclopedia request for the requesting view's status target.
    /// </summary>
    /// <param name="view">The requesting status view.</param>
    private void HandleInfoRequested(StatusWindowView view)
    {
        if (sessions.TryGetValue(view, out StatusWindowSession session) && !session.InfoDisabled)
            actions.OpenStatusInfo(session.Target);
    }

    /// <summary>
    /// Routes a manufacturing-source request using the current status target and producer state.
    /// </summary>
    /// <param name="view">The requesting status view.</param>
    private void HandleManufacturingSourceRequested(StatusWindowView view)
    {
        string playerFactionId = getUIContext()?.GetPlayerFactionInstanceID();
        if (
            string.IsNullOrWhiteSpace(playerFactionId)
            || !sessions.TryGetValue(view, out StatusWindowSession session)
            || session.Target?.Item is not IManufacturable manufacturable
            || manufacturable.GetManufacturingStatus() != ManufacturingStatus.Building
            || string.IsNullOrWhiteSpace(manufacturable.ProducerPlanetID)
            || findVisibleNode(manufacturable.ProducerPlanetID) is not Planet producer
            || producer.OwnerInstanceID != playerFactionId
        )
        {
            return;
        }

        string producerPlanetId = manufacturable.ProducerPlanetID;
        int sourceX = session.Window.X;
        int sourceY = session.Window.Y;
        closeWindow(session.Window);
        actions.OpenStatusManufacturingSource(producerPlanetId, sourceX, sourceY);
    }

    /// <summary>
    /// Routes a semantic close request to the owning window controller.
    /// </summary>
    /// <param name="view">The requesting status view.</param>
    private void HandleCloseRequested(StatusWindowView view)
    {
        if (sessions.TryGetValue(view, out StatusWindowSession session))
            closeWindow(session.Window);
    }

    /// <summary>
    /// Plays the shared control sound for a bound status view.
    /// </summary>
    /// <param name="view">The status view whose control was pressed.</param>
    private void HandleControlPressed(StatusWindowView view)
    {
        if (sessions.ContainsKey(view))
            playSfx(StrategyUISoundPaths.ControlPress);
    }

    /// <summary>
    /// Releases subscriptions and session state for a destroyed status view.
    /// </summary>
    /// <param name="view">The destroyed status view.</param>
    private void HandleViewDestroyed(StatusWindowView view)
    {
        if (ReferenceEquals(view, null) || !boundViews.Remove(view))
            return;

        view.CloseRequested -= HandleCloseRequested;
        view.ControlPressed -= HandleControlPressed;
        view.Destroyed -= HandleViewDestroyed;
        view.InfoRequested -= HandleInfoRequested;
        view.ManufacturingSourceRequested -= HandleManufacturingSourceRequested;
        sessions.Remove(view);
    }

    /// <summary>
    /// Verifies that action routing is available before a view is bound.
    /// </summary>
    private void EnsureInitialized()
    {
        if (actions == null)
            throw new InvalidOperationException(
                $"{nameof(StatusWindowController)} must be initialized before use."
            );
    }

    /// <summary>
    /// Returns the controller-owned session for an initialized status view.
    /// </summary>
    /// <param name="view">The initialized status view.</param>
    /// <returns>The session owned by the view.</returns>
    private StatusWindowSession GetSession(StatusWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (sessions.TryGetValue(view, out StatusWindowSession session))
            return session;

        throw new InvalidOperationException($"{view.name} has not been initialized.");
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
}
