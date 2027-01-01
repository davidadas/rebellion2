using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Results;
using Rebellion.Game.UIState;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Multiplayer;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using Rebellion.Tactical.Rendering;
using Rebellion.UI.SceneUI.TacticalCombat;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

/// <summary>
/// Composes authored strategy views with feature controllers and owns screen-level lifecycle.
/// </summary>
public sealed class StrategyController
    : MonoBehaviour,
        IPointerDownHandler,
        IPointerUpHandler,
        IPointerMoveHandler,
        IDragHandler,
        IEndDragHandler,
        IPointerClickHandler,
        IStrategyHudActions,
        IGalacticInformationDisplayActions,
        IGalaxyMapActions,
        IIdleBarActions,
        IConstructionWindowActions,
        IFacilityWindowActions,
        IFleetWindowActions,
        IDefenseWindowActions,
        IPlanetSectorWindowActions,
        IMissionsWindowActions,
        IMissionCreateWindowActions,
        IMessagesWindowActions,
        IStatusWindowActions,
        IBattleAlertWindowActions
{
    private const string _galacticInformationFilterStateID = "GalacticInformationFilter";
    private const string _defenseWindowTypeID = "Planet.Defense";
    private const string _facilityWindowTypeID = "Planet.Facility";
    private const string _fleetWindowTypeID = "Planet.Fleet";
    private const string _missionsWindowTypeID = "Planet.Missions";
    private const string _sectorWindowTypeID = "PlanetSector";
    private const string _uiStateSectionID = "Strategy";

    [SerializeField]
    private CanvasGroup contentGroup;

    [SerializeField]
    private RectTransform strategySurface;

    [SerializeField]
    private RawImage strategySurfaceImage;

    [SerializeField]
    private StrategyHudView strategyHud;

    [SerializeField]
    private GameChatView gameChat;
    private MultiplayerCoordinator chatCoordinator;

    [SerializeField]
    private StrategyContextMenuPresenter strategyContextMenu;

    [SerializeField]
    private StrategyOverlayView strategyOverlay;

    [SerializeField]
    private StrategyWindowLayerView strategyWindowLayerView;

    [SerializeField]
    private IdleBarView idleBar;

    [SerializeField]
    private UIWindowManager strategyWindowManager;

    [SerializeField]
    private GalaxyMapView galaxyMap;

    [SerializeField]
    private GalacticInformationDisplayView galacticInformationDisplayPrefab;

    [SerializeField]
    private BookmarkBarView bookmarkBar;

    [SerializeField]
    private ConfirmationDialogView briefingSkipConfirmation;

    [SerializeField]
    private TacticalCombatView tacticalCombatPrefab;

    private TacticalCombatController tacticalCombatController;
    private TacticalCombatOptionsHost tacticalOptionsHost;
    private MultiplayerCoordinator tacticalCoordinator;
    private ITacticalCombatPresentationDriver pendingTacticalDriver;
    private ITacticalCombatPresentationDriver presentedTacticalDriver;
    private ITacticalCombatPresentationDriver activeTacticalDriver;
    private bool tacticalCombatStarting;
    private TacticalCombatFactory.EncounterRoster tacticalArtworkRoster;
    private string tacticalUnavailableReason;
    private TacticalCombatSession attemptedRestoredBattle;
    private IDisposable tacticalShortcutSuppression;
    private CancelStack cancelStack;
    private GameManager gameManager;
    private GameSession session;
    private GameSessionManager runtime;
    private StrategyBriefingController briefingController;
    private bool briefingActive;
    private EventSystem briefingEventSystem;
    private bool briefingSkipConfirmationOpen;
    private UIContext uiContext;
    private readonly Dictionary<InputAction, Action> _boundInputActions = new();
    private InputManager _strategyInput;
    private UIWindow pauseWindow;
    private IDisposable pauseShortcutSuppression;
    private bool chatRequested;
    private bool submitRequested;
    private bool dirty = true;
    private bool contentReady;
    private bool initialized;
    private bool cancelHandlersRegistered;
    private bool presentationActive;
    private bool restoringWindows;
    private bool windowStateDirty;
    private SaveGameManager saveGameManager;
    private RectInt windowMovePreviewBounds;
    private bool windowMovePreviewVisible;
    private readonly SaveIndicatorTiming _saveIndicator = new SaveIndicatorTiming();

    private StrategyHudController strategyHudController;
    private StrategyMusicController strategyMusicController;
    private GalaxyMapController galaxyMapController;
    private GalacticInformationDisplayController galacticInformationDisplayController;
    private IdleBarController idleBarController;
    private TargetingController targetingController;
    private ContextMenuController contextMenuController;
    private FleetWindowController fleetWindowController;
    private ConstructionWindowController constructionWindowController;
    private FacilityWindowController facilityWindowController;
    private DefenseWindowController defenseWindowController;
    private PlanetSectorWindowController planetSectorWindowController;
    private MissionsWindowController missionsWindowController;
    private MessagesWindowController messagesWindowController;
    private EncyclopediaWindowController encyclopediaWindowController;
    private FinderWindowController finderWindowController;
    private AdvisorReportWindowController advisorReportWindowController;
    private StatusWindowController statusWindowController;
    private BattleAlertWindowController battleAlertWindowController;
    private MissionCreateWindowController missionCreateWindowController;
    private ConfirmDialogWindowController confirmDialogWindowController;
    private AdvisorCommandController advisorCommandController;
    private StrategyContextMenuRouter strategyContextMenuRouter;
    private BookmarkController bookmarkController;
    private StrategyDragController strategyDragController;
    private StrategyWindowPlacementController windowPlacementController;
    private StrategyWindowCommandController windowCommandController;
    private StrategyWindowStateManager windowStateManager;
    private StrategyScreenInputController inputController;
    private OptionsMenuController _optionsMenuController;
    private AppInputController _appInputController;
    private AppBootstrap _appBootstrap;
    private GalacticInformationDisplayView galacticInformationDisplay;
    private CancellationToken presentationCancellationToken;

    private IReadOnlyList<GalaxyMapSector> Sectors =>
        galaxyMapController?.Sectors ?? Array.Empty<GalaxyMapSector>();

    /// <summary>
    /// Gets whether the visible strategy screen can handle both shortcuts and contextual Enter.
    /// </summary>
    private bool CanUseStrategyShortcuts =>
        contentReady
        && !briefingActive
        && _optionsMenuController?.IsOpen != true
        && !(_appInputController?.ShortcutsSuppressed ?? UIInputFocus.BlocksShortcuts);

    private bool OwnsSubmit =>
        targetingController?.IsTargeting == true
        || missionCreateWindowController?.OwnsSubmit == true
        || constructionWindowController?.OwnsSubmit == true
        || UsesOriginalControls && messagesWindowController?.OwnsSubmit == true;

    private bool UsesOriginalControls =>
        _appBootstrap?.GetUserSettingsManager()?.Settings?.Input?.OriginalControls == true;

    private string PlayerFactionId => galaxyMapController?.PlayerFactionId ?? string.Empty;

    /// <summary>
    /// Gets whether chat is available for the current multiplayer session.
    /// </summary>
    private bool ChatAvailable => runtime?.HasCoordinatedSession == true;

    /// <summary>
    /// Initializes the strategy screen for the active game and UI context.
    /// </summary>
    /// <param name="activeSession">The runtime components used to compose the strategy controllers.</param>
    /// <param name="manager">The active game clock.</param>
    /// <param name="gameRuntime">The application lifetime and replacement notifications.</param>
    /// <param name="context">The active strategy UI context.</param>
    /// <param name="cancellationToken">The presentation lifetime owned by the scene coordinator.</param>
    public void Initialize(
        GameSession activeSession,
        GameManager manager,
        GameSessionManager gameRuntime,
        UIContext context,
        CancellationToken cancellationToken
    )
    {
        if (manager == null)
            throw new InvalidOperationException(
                "StrategyController.Initialize received null GameManager."
            );

        if (context == null)
            throw new InvalidOperationException(
                "StrategyController.Initialize received null UIContext."
            );

        if (gameManager != null)
            throw new InvalidOperationException("StrategyController.Initialize called twice.");

        ValidateAuthoredViews();
        session = activeSession ?? throw new ArgumentNullException(nameof(activeSession));
        runtime = gameRuntime ?? throw new ArgumentNullException(nameof(gameRuntime));
        gameManager = manager;
        uiContext = context;
        _appBootstrap = AppBootstrap.Instance;
        presentationCancellationToken = cancellationToken;
        if (_appBootstrap != null)
            _appBootstrap.LoadStarting += HandleLoadStarting;
        PreloadStrategySfx();
        cancelStack = AppBootstrap.Instance?.GetCancelStack();
        strategyContextMenu.Initialize(uiContext);
        gameManager.GameSpeedChanged += MarkDirty;
        runtime.GameReplaced += HandleGameReplaced;
        runtime.GameStateChanged += RefreshStrategyState;
        runtime.SaveStateChanged += HandleSaveStateChanged;
        if (MultiplayerCoordinator.Instance != null)
        {
            tacticalCoordinator = MultiplayerCoordinator.Instance;
            tacticalCoordinator.StateChanged += HandleMultiplayerStateChanged;
            tacticalCoordinator.TacticalCombatAvailable += HandleNetworkTacticalCombat;
            if (tacticalCoordinator.ActiveTacticalCombatDriver?.CompletionReady == false)
                pendingTacticalDriver = tacticalCoordinator.ActiveTacticalCombatDriver;
        }
        session.Tick.CombatDecisionRequired += HandleCombatDecisionRequired;
        session.Tick.TickCompleted += RefreshStrategyState;
        session.Tick.TickProgressed += HandleManufacturingProgress;
        session.Pipeline.MessageDelivered += HandleMessageDelivered;
        session.Pipeline.ResultsResolved += HandleCombatResultsResolved;
        session.Pipeline.BombardmentCompleted += HandleBombardmentCompleted;
        session.Pipeline.PlanetaryAssaultsResolved += HandlePlanetaryAssaultsResolved;

        InitializeScreenControllers();
        IContentAssetSource contentAssets = AppBootstrap.Instance.GetContentAssets();
        strategyWindowManager.FactionLayers = uiContext.GetPlayerFactionTheme()?.InterfaceLayers;
        ContentBindings.Apply(
            transform.root.gameObject,
            contentAssets,
            strategyWindowManager.FactionLayers
        );
        strategyWindowManager.SetContentSource(contentAssets);
        initialized = true;
    }

    /// <summary>
    /// Loads the faction briefing's opening media through the briefing owner.
    /// </summary>
    /// <returns>A task that completes when opening briefing playback is ready.</returns>
    public Task PrepareBriefingAsync()
    {
        if (!initialized)
            throw new InvalidOperationException("StrategyController has not been initialized.");

        StrategyBriefingTheme briefing = uiContext?.GetPlayerFactionTheme()?.StrategyBriefing;
        return briefing == null || briefing.Segments.Count == 0
            ? Task.CompletedTask
            : briefingController.PrepareAsync(briefing);
    }

    /// <summary>
    /// Loads dynamic HUD and idle-bar artwork incrementally before the first strategy render.
    /// </summary>
    /// <returns>A task that completes when the initial dynamic artwork is resident.</returns>
    public Task PrepareInitialContentAsync()
    {
        if (!initialized)
            throw new InvalidOperationException("StrategyController has not been initialized.");

        presentationCancellationToken.ThrowIfCancellationRequested();
        Faction playerFaction = session.Game.GetPlayerFaction();
        GalaxyMap factionView = session
            .GetService<FogOfWarQueries>()
            .BuildFactionView(playerFaction);
        ContentPreloadManifest strategyPreload = _appBootstrap
            .GetContentPack()
            .GetPreloadManifest("strategy");
        FactionTheme playerFactionTheme = uiContext.GetPlayerFactionTheme();
        ContentPreloadManifest initialContent = new ContentPreloadManifest
        {
            TexturesPerFrame = strategyPreload.TexturesPerFrame,
            Textures = StrategyHudController
                .GetTexturePaths(playerFactionTheme)
                .Concat(
                    IdleBarProjector.GetTexturePaths(
                        factionView,
                        playerFaction.InstanceID,
                        playerFactionTheme
                    )
                )
                .Distinct(StringComparer.Ordinal)
                .ToList(),
        };
        ContentAssets assets = _appBootstrap.GetContentAssets();
        Task hudReady = assets.PreloadAsync(initialContent, presentationCancellationToken);
        Task advisorsReady = strategyHudController.PrepareAdvisorsAsync(
            _appBootstrap.GetContentModelCache(),
            assets,
            presentationCancellationToken
        );
        return Task.WhenAll(hudReady, advisorsReady);
    }

    /// <summary>
    /// Reveals the initialized strategy presentation and starts its ambient behavior.
    /// </summary>
    /// <param name="startMusic">Whether strategy music should begin immediately.</param>
    /// <returns>A task that completes after the strategy presentation is active.</returns>
    public async Task ActivatePresentationAsync(bool startMusic)
    {
        if (!initialized)
            throw new InvalidOperationException("StrategyController has not been initialized.");
        if (presentationActive)
            throw new InvalidOperationException("StrategyController is already active.");

        presentationCancellationToken.ThrowIfCancellationRequested();
        InitializeWindowControllers();
        InitializeInteractionControllers();
        BindWindowControllerActions();
        InitializeWindowState();
        SubscribeViewEvents();
        presentationActive = true;
        AppBootstrap.Instance?.GetInputController()?.SetContext(InputContext.Strategy);
        RegisterCancelHandlers();
        await Task.Yield();
        presentationCancellationToken.ThrowIfCancellationRequested();

        RebuildSnapshot();
        if (startMusic)
            ResumeMusic();
        await Task.Yield();
        presentationCancellationToken.ThrowIfCancellationRequested();

        RestoreWindows();
        await Task.Yield();
        presentationCancellationToken.ThrowIfCancellationRequested();
        await LoadInitialContentAsync();
    }

    /// <summary>
    /// Conceals strategy content before any runtime render can expose unresolved textures.
    /// </summary>
    private void Awake()
    {
        if (contentGroup != null)
            SetContentReady(false);
    }

    /// <summary>
    /// Creates and binds the screen-level HUD and galaxy presentation controllers.
    /// </summary>
    private void InitializeScreenControllers()
    {
        UIStateSection uiState = GetStrategyUIState();
        AudioManager audioManager = AudioManager.EnsureExists();
        ContentAssets contentAssets = AppBootstrap.Instance.GetContentAssets();
        System.Random musicRandom = new System.Random();
        strategyMusicController = new StrategyMusicController(
            () =>
                galaxyMapController?.VisibleGalaxyMap?.GetChildren<Planet>(recursive: true)
                ?? Array.Empty<Planet>(),
            () => uiContext?.GetPlayerFactionInstanceID(),
            () => uiContext?.GetPlayerFactionTheme()?.StrategyMusic,
            GetStrategyUIState,
            musicRandom.Next,
            audioManager.PlayDynamicPlaylist,
            audioManager.StopMusic
        );
        strategyHudController = new StrategyHudController(
            () => session?.Game.GetPlayerFaction(),
            () => uiContext?.GetPlayerFactionTheme(),
            path => uiContext?.GetTexture(path),
            PlaySfx,
            runtime.PlayerRequests,
            PlaySfxInstance,
            audioManager.GetLoadedSfxDuration
        );
        strategyHudController.BindNotificationContext(
            () => session.Game.GetFactionPlayer(session.Game.GetPlayerFaction().InstanceID).UIState,
            () => session.Game.CurrentTick
        );
        strategyHudController.Initialize(this);
        strategyHudController.BindView(strategyHud);

        galaxyMapController = new GalaxyMapController(() => uiContext, GetQuickOpenMapItems);
        galaxyMapController.Initialize(this);
        galaxyMapController.BindView(galaxyMap);
        contextMenuController = new ContextMenuController();
        idleBarController = new IdleBarController(
            () => galaxyMapController?.VisibleGalaxyMap,
            () => uiContext?.GetPlayerFactionInstanceID(),
            uiState.IgnoredItems,
            contextMenuController,
            () => uiContext,
            () =>
                AppBootstrap
                    .Instance?.GetUserSettingsManager()
                    ?.Settings?.UserInterface?.ShowIdleBar
                ?? false,
            galaxyMapController.FindVisibleNode,
            () =>
                AppBootstrap
                    .Instance?.GetUserSettingsManager()
                    ?.Settings?.UserInterface?.KeepIdleBarOpen
                ?? false,
            () =>
                AppBootstrap
                    .Instance?.GetUserSettingsManager()
                    ?.Settings?.UserInterface?.IdleBarLocation
                ?? IdleBarLocation.TopRight
        );
        idleBarController.Initialize(this);
        idleBarController.BindView(idleBar);
        briefingController = new StrategyBriefingController(
            () => uiContext,
            path => uiContext?.GetTexture(path),
            path => contentAssets.GetPreloadedAudio(path).length,
            manifest => contentAssets.PreloadAsync(manifest, presentationCancellationToken),
            audioManager.PreloadSfx,
            strategyHudController,
            galaxyMapController,
            () => PlaySfx(StrategyUISoundPaths.GalacticInformationControl),
            presentationCancellationToken
        );
        galacticInformationDisplayController = new GalacticInformationDisplayController(
            () => uiContext,
            PlaySfx
        );
        galacticInformationDisplayController.RestoreFilter(GetSavedGalacticInformationFilter());
        galacticInformationDisplayController.FilterChanged += SaveGalacticInformationFilter;
        galacticInformationDisplayController.Initialize(this);
    }

    /// <summary>
    /// Gets the durable state owned by the strategy interface.
    /// </summary>
    /// <returns>The strategy UI state section.</returns>
    private UIStateSection GetStrategyUIState()
    {
        return session
            .Game.GetFactionPlayer(session.Game.GetPlayerFaction().InstanceID)
            .UIState.GetOrCreateSection(_uiStateSectionID);
    }

    /// <summary>
    /// Reads the saved galactic-information filter for the active strategy session.
    /// </summary>
    /// <returns>The saved filter, or display-off when no valid filter is stored.</returns>
    private GalacticInformationFilterMode GetSavedGalacticInformationFilter()
    {
        UIStateSection state = GetStrategyUIState();
        return
            state.Values.TryGetValue(_galacticInformationFilterStateID, out string value)
            && Enum.TryParse(value, out GalacticInformationFilterMode mode)
            && Enum.IsDefined(typeof(GalacticInformationFilterMode), mode)
            ? mode
            : GalacticInformationFilterMode.DisplayOff;
    }

    /// <summary>
    /// Stores the selected galactic-information filter in the active strategy session.
    /// </summary>
    /// <param name="mode">The selected filter.</param>
    private void SaveGalacticInformationFilter(GalacticInformationFilterMode mode)
    {
        GetStrategyUIState().Values[_galacticInformationFilterStateID] = mode.ToString();
    }

    /// <summary>
    /// Creates the shared window infrastructure and every feature-window controller.
    /// </summary>
    private void InitializeWindowControllers()
    {
        InitializeWindowInfrastructure();
        StrategyFleetCommandController fleetCommandController = new StrategyFleetCommandController(
            session,
            () => uiContext.GetPlayerFactionInstanceID(),
            runtime.PlayerRequests
        );
        InitializeFeatureWindowControllers(fleetCommandController);
        InitializeSharedCommandControllers();
        InitializeChatDock();
    }

    /// <summary>
    /// Connects the reusable chat dock to the current peer connection.
    /// </summary>
    private void InitializeChatDock()
    {
        GameSession activeSession = session;
        chatCoordinator = MultiplayerCoordinator.Instance;
        MultiplayerCoordinator coordinator = chatCoordinator;
        gameChat.Initialize(
            uiContext.GetPlayerFactionTheme(),
            async text =>
                runtime.GetActiveGameSession() == activeSession
                && runtime.HasCoordinatedSession
                && coordinator != null
                && await coordinator.SendPeerChatAsync(text),
            cancelStack
        );
    }

    /// <summary>
    /// Creates the interaction, bookmark, placement, and authored presentation dependencies shared by windows.
    /// </summary>
    private void InitializeWindowInfrastructure()
    {
        UIStateSection uiState = GetStrategyUIState();
        targetingController = new TargetingController(strategyOverlay);
        bookmarkController = new BookmarkController(uiContext, uiState.BookmarkedItems);
        windowPlacementController = new StrategyWindowPlacementController(
            uiContext,
            strategyWindowLayerView,
            strategyWindowManager
        );
        bool hasModalWindow = strategyWindowManager.HasModalWindow();
        strategyWindowLayerView.RenderModalState(hasModalWindow, hasModalWindow);
    }

    /// <summary>
    /// Registers persistence adapters for restorable strategy windows.
    /// </summary>
    private void InitializeWindowState()
    {
        UIStateSection uiState = GetStrategyUIState();
        windowStateManager = new StrategyWindowStateManager(strategyWindowManager, uiState.Windows);
        RegisterPlanetWindowState<FacilityWindowView>(
            _facilityWindowTypeID,
            facilityWindowController.GetPlanet,
            (planet, x, y) => facilityWindowController.Open(planet, x, y, out _)
        );
        RegisterPlanetWindowState<DefenseWindowView>(
            _defenseWindowTypeID,
            defenseWindowController.GetPlanet,
            (planet, x, y) => defenseWindowController.Open(planet, x, y, out _)
        );
        RegisterPlanetWindowState<FleetWindowView>(
            _fleetWindowTypeID,
            fleetWindowController.GetPlanet,
            (planet, x, y) => fleetWindowController.Open(planet, x, y, out _)
        );
        RegisterPlanetWindowState<MissionsWindowView>(
            _missionsWindowTypeID,
            missionsWindowController.GetPlanet,
            (planet, x, y) => missionsWindowController.Open(planet, x, y, out _)
        );
        windowStateManager.Register(
            new StrategyWindowStateAdapter<PlanetSectorWindowView>(
                _sectorWindowTypeID,
                view => planetSectorWindowController.GetSector(view)?.PlanetSector?.InstanceID,
                RestoreSectorWindow
            )
        );
    }

    /// <summary>
    /// Registers one planet feature window with generic strategy-window persistence.
    /// </summary>
    /// <typeparam name="TView">The authored planet feature view.</typeparam>
    /// <param name="windowTypeID">The stable serialized window type identifier.</param>
    /// <param name="getPlanet">Returns the planet represented by a runtime view.</param>
    /// <param name="open">Opens the feature window for a restored planet and position.</param>
    private void RegisterPlanetWindowState<TView>(
        string windowTypeID,
        Func<TView, GalaxyMapPlanet> getPlanet,
        Func<GalaxyMapPlanet, int, int, UIWindow> open
    )
        where TView : class
    {
        windowStateManager.Register(
            new StrategyWindowStateAdapter<TView>(
                windowTypeID,
                view => getPlanet(view)?.Planet?.InstanceID,
                state =>
                {
                    GalaxyMapPlanet planet = galaxyMapController.FindPlanet(
                        state.GetTargetInstanceID()
                    );
                    return planet == null ? null : open(planet, state.GetX(), state.GetY());
                }
            )
        );
    }

    /// <summary>
    /// Restores one planet-sector window into its saved authored slot.
    /// </summary>
    /// <param name="state">The saved sector window state.</param>
    /// <returns>The restored sector window, or null when restoration failed.</returns>
    private UIWindow RestoreSectorWindow(WindowState state)
    {
        if (
            state == null
            || !windowPlacementController.TryGetSectorWindowSlot(state.GetX(), out int slot)
            || galaxyMapController.FindSector(state.GetTargetInstanceID())
                is not GalaxyMapSector sector
            || !planetSectorWindowController.TryOpenAtPosition(sector, slot)
        )
            return null;

        return planetSectorWindowController.FindWindow(sector);
    }

    /// <summary>
    /// Restores the active player's saved strategy windows without overwriting them mid-restore.
    /// </summary>
    private void RestoreWindows()
    {
        restoringWindows = true;
        try
        {
            windowStateManager?.Restore();
        }
        finally
        {
            restoringWindows = false;
        }
        windowStateManager?.Capture();
        windowStateDirty = false;
    }

    /// <summary>
    /// Creates each feature-window controller with its direct runtime dependencies.
    /// </summary>
    /// <param name="fleetCommandController">Executes fleet and bombardment game commands.</param>
    private void InitializeFeatureWindowControllers(
        StrategyFleetCommandController fleetCommandController
    )
    {
        strategyWindowLayerView.SetPlanetWindowHeader(
            _appBootstrap.GetContentPack().Definition.PlanetWindowHeaderLayout,
            _appBootstrap.GetContentAssets()
        );
        Func<SelectionModifierState> getSelectionModifiers = () =>
            AppBootstrap.Instance?.GetInputManager()?.GetSelectionModifierState() ?? default;
        fleetWindowController = new FleetWindowController(
            fleetCommandController,
            runtime.PlayerRequests,
            () => uiContext,
            targetingController,
            strategyWindowLayerView,
            strategyWindowManager,
            (x, y) => windowPlacementController.ClampPlanetWindowPosition(PlanetIcon.Fleet, x, y),
            MarkDirty,
            getSelectionModifiers,
            RenderFleetSelectionRoutes
        );
        constructionWindowController = new ConstructionWindowController(
            session,
            runtime.PlayerRequests,
            () => uiContext,
            strategyWindowLayerView,
            strategyWindowManager,
            windowPlacementController.GetConstructionWindowPosition,
            windowPlacementController.GetUtilityWindowPosition,
            CloseWindow,
            MarkDirty,
            galaxyMapController.FindVisibleNode
        );
        facilityWindowController = new FacilityWindowController(
            runtime.PlayerRequests,
            constructionWindowController,
            () => uiContext,
            targetingController,
            strategyWindowLayerView,
            strategyWindowManager,
            (x, y) =>
                windowPlacementController.ClampPlanetWindowPosition(PlanetIcon.Facility, x, y),
            MarkDirty,
            galaxyMapController.FindVisibleNode,
            getSelectionModifiers
        );
        defenseWindowController = new DefenseWindowController(
            () => uiContext,
            targetingController,
            strategyWindowLayerView,
            strategyWindowManager,
            (x, y) => windowPlacementController.ClampPlanetWindowPosition(PlanetIcon.Defense, x, y),
            MarkDirty,
            getSelectionModifiers
        );
        missionCreateWindowController = new MissionCreateWindowController(
            session,
            runtime.PlayerRequests,
            () => uiContext,
            PlaySfx,
            strategyWindowLayerView,
            strategyWindowManager,
            windowPlacementController.GetMissionCreateWindowPosition,
            CloseWindow,
            MarkDirty,
            getSelectionModifiers,
            planetInstanceId => galaxyMapController.FindPlanet(planetInstanceId)?.Planet,
            GetShowMissionOdds,
            SetShowMissionOdds
        );
        planetSectorWindowController = new PlanetSectorWindowController(
            fleetCommandController,
            () => uiContext,
            targetingController,
            strategyWindowLayerView,
            strategyWindowManager,
            () => Sectors,
            windowPlacementController.GetSectorWindowPosition,
            CloseWindow,
            MarkDirty,
            (target, items) =>
                missionCreateWindowController.CanOpen(target, items, PlayerFactionId),
            () =>
                galacticInformationDisplayController?.FilterMode
                ?? GalacticInformationFilterMode.DisplayOff,
            GetSelectedFleetInstanceIds,
            GetQuickOpenMapItems,
            _appBootstrap.GetContentPack().Definition.PlanetSectorWindowLayout
        );
        missionsWindowController = new MissionsWindowController(
            () => uiContext,
            galaxyMapController.FindVisibleNode,
            targetingController,
            strategyWindowLayerView,
            strategyWindowManager,
            (x, y) => windowPlacementController.ClampPlanetWindowPosition(PlanetIcon.Mission, x, y),
            MarkDirty
        );
        messagesWindowController = new MessagesWindowController(
            runtime.PlayerRequests,
            PlaySfx,
            resourcePath => AudioManager.EnsureExists().PlaySfxInstance(resourcePath),
            () => uiContext,
            strategyWindowLayerView,
            strategyWindowManager,
            windowPlacementController.GetMessagesWindowPosition,
            CloseWindow,
            MarkDirty,
            getSelectionModifiers,
            () => UsesOriginalControls
        );
        encyclopediaWindowController = new EncyclopediaWindowController(
            () => uiContext,
            PlaySfx,
            strategyWindowLayerView,
            strategyWindowManager,
            windowPlacementController.GetEncyclopediaWindowPosition,
            MarkDirty,
            _appBootstrap.GetContentPack().Definition.EncyclopediaWindowLayout
        );
        finderWindowController = new FinderWindowController(
            () => uiContext,
            PlaySfx,
            strategyWindowLayerView,
            strategyWindowManager,
            () => Sectors,
            windowPlacementController.GetFinderWindowPosition,
            OpenFinderTarget,
            CloseWindow,
            MarkDirty,
            () =>
                session
                    .GetService<FogOfWarQueries>()
                    .BuildKnownOfficerRoster(uiContext.GetPlayerFactionInstanceID())
        );
        advisorReportWindowController = new AdvisorReportWindowController(
            () => uiContext,
            () => galaxyMapController.VisibleGalaxyMap,
            () => session.GetService<VictoryQueries>(),
            strategyWindowLayerView,
            strategyWindowManager,
            windowPlacementController.GetAdvisorReportWindowPosition,
            CloseWindow,
            MarkDirty
        );
        statusWindowController = new StatusWindowController(
            () => uiContext,
            strategyWindowLayerView,
            strategyWindowManager,
            () => Sectors,
            galaxyMapController.FindVisibleNode,
            PlaySfx,
            windowPlacementController.GetStatusWindowPosition,
            CloseWindow,
            MarkDirty
        );
        AppBootstrap bootstrap = AppBootstrap.Instance;
        GameSessionManager settingsRuntime = bootstrap.GetGameSessionManager();
        saveGameManager = SaveGameManager.Instance;
        saveGameManager.Saving += CaptureChangedWindows;
        _optionsMenuController = new OptionsMenuController(
            strategyWindowLayerView.OptionsMenuWindowPrefab,
            strategyWindowLayerView.GetWindowParent(true),
            strategyWindowManager,
            windowPlacementController.GetOptionsWindowPosition,
            CloseWindow,
            bootstrap,
            settingsRuntime.SaveGameAsync,
            bootstrap.LoadSaveAsync,
            MarkDirty,
            saveGameManager,
            showModsTab: false,
            getSavedGames: () =>
                MultiplayerCoordinator.Instance?.GetVisibleSavedGames()
                ?? saveGameManager.GetSavedGames()
        );
        WireStrategyInputActions(bootstrap.GetInputManager(), bootstrap.GetInputController());
        battleAlertWindowController = new BattleAlertWindowController(
            () => session.GetService<SpaceCombatCommands>().HasPendingDecision,
            () =>
                session
                    .GetService<SpaceCombatCommands>()
                    .TryGetPendingCombat(out PendingCombatResult pending)
                    ? pending
                    : null,
            () => ResolvePendingCombatAsync(true),
            () => ResolvePendingCombatAsync(false),
            () => uiContext,
            planetInstanceId => galaxyMapController.FindPlanet(planetInstanceId)?.Planet,
            PlaySfx,
            PlayTrack,
            StopMusic,
            strategyWindowLayerView,
            strategyWindowManager,
            windowPlacementController.GetBattleAlertWindowPosition,
            CloseWindow,
            MarkDirty,
            GetTacticalCommandAvailability,
            BeginTacticalCombatAsync,
            CanSubmitBattleResponse
        );
        confirmDialogWindowController = new ConfirmDialogWindowController(
            () => uiContext,
            PlaySfx,
            strategyWindowLayerView,
            strategyWindowManager,
            windowPlacementController.GetConfirmDialogWindowPosition,
            CloseWindow,
            MarkDirty
        );
    }

    /// <summary>
    /// Creates the advisor and shared strategy-window command handlers.
    /// </summary>
    private void InitializeSharedCommandControllers()
    {
        advisorCommandController = new AdvisorCommandController(
            () => session.Game.GetPlayerFaction(),
            targetingController,
            () => Sectors,
            constructionWindowController.OpenFromAdvisor
        );
        windowCommandController = new StrategyWindowCommandController(
            missionCreateWindowController,
            confirmDialogWindowController,
            session,
            runtime.PlayerRequests,
            () => this != null ? uiContext : null,
            PlaySfx,
            GetContextItems,
            ClearWindowSelection,
            MarkDirty,
            strategyHudController.PlayInvalidOrderRejected,
            strategyHudController.PlayInTransitOrderRejected,
            strategyHudController.PlayUnitUnderConstructionOrderRejected
        );
    }

    /// <summary>
    /// Connects each feature-window controller to its strategy action boundary.
    /// </summary>
    private void BindWindowControllerActions()
    {
        constructionWindowController.Initialize(this);
        facilityWindowController.Initialize(
            this,
            windowCommandController,
            idleBarController,
            inputController.StartItemDrag,
            inputController.OnDrag,
            inputController.CompleteItemDrag
        );
        fleetWindowController.Initialize(
            this,
            windowCommandController,
            windowCommandController,
            idleBarController,
            inputController.StartItemDrag,
            inputController.OnDrag,
            inputController.CompleteItemDrag
        );
        defenseWindowController.Initialize(
            this,
            windowCommandController,
            windowCommandController,
            idleBarController,
            inputController.StartItemDrag,
            inputController.OnDrag,
            inputController.CompleteItemDrag
        );
        planetSectorWindowController.Initialize(
            this,
            windowCommandController,
            windowCommandController,
            idleBarController,
            inputController.StartItemDrag,
            inputController.CompleteItemDrag
        );
        missionsWindowController.Initialize(this);
        missionCreateWindowController.Initialize(this);
        messagesWindowController.Initialize(this);
        statusWindowController.Initialize(this);
        battleAlertWindowController.Initialize(this);
    }

    /// <summary>
    /// Subscribes authored-view events used by the screen composition root.
    /// </summary>
    private void SubscribeViewEvents()
    {
        if (chatCoordinator != null)
            chatCoordinator.PeerChatReceived += HandlePeerChatReceived;
        strategyWindowManager.WindowButtonRequested += HandleWindowShellButtonRequested;
        strategyWindowManager.WindowCloseRequested += HandleWindowCloseRequested;
        strategyWindowManager.WindowContextRequested += HandleWindowContextRequested;
        strategyWindowManager.WindowMovePreviewChanged += HandleWindowMovePreviewChanged;
        strategyWindowManager.WindowMovePreviewEnded += HandleWindowMovePreviewEnded;
        strategyWindowManager.WindowMoved += HandleWindowMoved;
        strategyWindowManager.WindowsChanged += HandleWindowsChanged;
        strategyWindowManager.FocusChanged += HandleWindowFocusChanged;
        strategyWindowManager.ModalOpened += HandleWindowModalOpened;
        strategyWindowManager.WindowClosed += HandleAnyWindowClosed;
        strategyContextMenu.CommandSelected += HandleContextMenuCommandSelected;
        strategyContextMenu.DismissRequested += HandleContextMenuDismissRequested;
        strategyOverlay.TargetingCancelRequested += HandleTargetingCancelRequested;
        bookmarkBar.BookmarkRequested += HandleBookmarkRequested;
        briefingSkipConfirmation.Confirmed += ConfirmBriefingSkip;
        briefingSkipConfirmation.Canceled += CancelBriefingSkip;
    }

    /// <summary>
    /// Releases semantic events subscribed by the screen composition root.
    /// </summary>
    private void UnsubscribeViewEvents()
    {
        if (chatCoordinator != null)
            chatCoordinator.PeerChatReceived -= HandlePeerChatReceived;
        if (strategyWindowManager != null)
        {
            strategyWindowManager.WindowButtonRequested -= HandleWindowShellButtonRequested;
            strategyWindowManager.WindowCloseRequested -= HandleWindowCloseRequested;
            strategyWindowManager.WindowContextRequested -= HandleWindowContextRequested;
            strategyWindowManager.WindowMovePreviewChanged -= HandleWindowMovePreviewChanged;
            strategyWindowManager.WindowMovePreviewEnded -= HandleWindowMovePreviewEnded;
            strategyWindowManager.WindowMoved -= HandleWindowMoved;
            strategyWindowManager.WindowsChanged -= HandleWindowsChanged;
            strategyWindowManager.FocusChanged -= HandleWindowFocusChanged;
            strategyWindowManager.ModalOpened -= HandleWindowModalOpened;
            strategyWindowManager.WindowClosed -= HandleAnyWindowClosed;
        }

        if (strategyContextMenu != null)
        {
            strategyContextMenu.CommandSelected -= HandleContextMenuCommandSelected;
            strategyContextMenu.DismissRequested -= HandleContextMenuDismissRequested;
        }

        if (strategyOverlay != null)
            strategyOverlay.TargetingCancelRequested -= HandleTargetingCancelRequested;
        if (bookmarkBar != null)
            bookmarkBar.BookmarkRequested -= HandleBookmarkRequested;
        if (briefingSkipConfirmation != null)
        {
            briefingSkipConfirmation.Confirmed -= ConfirmBriefingSkip;
            briefingSkipConfirmation.Canceled -= CancelBriefingSkip;
        }
    }

    /// <summary>
    /// Creates shared drag, context-menu, and strategy-surface input routing.
    /// </summary>
    private void InitializeInteractionControllers()
    {
        strategyDragController = new StrategyDragController(
            targetingController,
            GetContextItems,
            TryGetDragPreview,
            TryGetSourcePosition,
            GetGalaxyMapDropTarget,
            windowCommandController,
            strategyWindowLayerView.ItemDragStartDistance
        );
        strategyContextMenuRouter = new StrategyContextMenuRouter(
            strategyContextMenu,
            contextMenuController,
            strategyWindowManager,
            new IStrategyContextMenuProvider[]
            {
                constructionWindowController,
                facilityWindowController,
                defenseWindowController,
                fleetWindowController,
                missionsWindowController,
                planetSectorWindowController,
            }
        );
        inputController = new StrategyScreenInputController(
            galaxyMapController,
            targetingController,
            strategyContextMenuRouter,
            strategyWindowManager,
            TrySelectWindowTarget,
            TryOpenStatusWindow,
            strategyDragController,
            TryGetSourcePosition,
            MarkDirty,
            RenderOverlay
        );
    }

    /// <summary>
    /// Plays a strategy sound effect through the shared audio manager.
    /// </summary>
    /// <param name="resourcePath">The content address of the sound effect.</param>
    private static void PlaySfx(string resourcePath)
    {
        AudioManager.EnsureExists().PlaySfx(resourcePath);
    }

    /// <summary>
    /// Plays an independently stoppable strategy sound effect through the shared audio manager.
    /// </summary>
    /// <param name="resourcePath">The content address of the sound effect.</param>
    /// <returns>The playback handle, or null when the path is blank.</returns>
    private static AudioPlaybackHandle PlaySfxInstance(string resourcePath)
    {
        return AudioManager.EnsureExists().PlaySfxInstance(resourcePath);
    }

    /// <summary>
    /// Plays one strategy music track through the shared audio manager.
    /// </summary>
    /// <param name="resourcePath">The content address of the music track.</param>
    private static void PlayTrack(string resourcePath)
    {
        AudioManager.EnsureExists().PlayTrack(resourcePath);
    }

    /// <summary>
    /// Stops strategy music through the shared audio manager.
    /// </summary>
    private static void StopMusic()
    {
        AudioManager.EnsureExists().StopMusic();
    }

    /// <summary>
    /// Starts strategy music after a deferred presentation transition finishes.
    /// </summary>
    internal void ResumeMusic()
    {
        if (tacticalCombatController == null)
            strategyMusicController.Resume();
    }

    /// <summary>
    /// Renders the initial strategy working set behind the concealed root and then reveals it.
    /// </summary>
    /// <returns>A task that completes after the initial content is ready.</returns>
    private async Task LoadInitialContentAsync()
    {
        await RenderInitialContentAsync();
        presentationCancellationToken.ThrowIfCancellationRequested();
        RequestInitialTextures();
        SetContentReady(true);
        if (!LoadingScreenController.IsLoadInProgress)
            PlayStrategyReadySound();
    }

    /// <summary>
    /// Renders visible strategy content and requests the small fixed art needed by immediate
    /// strategy interactions.
    /// </summary>
    private void RequestInitialTextures()
    {
        galaxyMapController.RequestMarkerTextures();
        bookmarkController.RequestIconTextures();
        galacticInformationDisplayController.RequestTextures();
        strategyContextMenu.RequestIconTextures();
    }

    /// <summary>
    /// Builds the concealed initial strategy presentation over several frames.
    /// </summary>
    /// <returns>A task that completes when the initial presentation is rendered.</returns>
    private async Task RenderInitialContentAsync()
    {
        dirty = false;
        idleBarController.Render();
        await Task.Yield();
        presentationCancellationToken.ThrowIfCancellationRequested();
        RenderGalaxyMap();
        await Task.Yield();
        presentationCancellationToken.ThrowIfCancellationRequested();
        RenderBookmarks();
        RenderWindows();
        await Task.Yield();
        presentationCancellationToken.ThrowIfCancellationRequested();
        RenderHud();
        await Task.Yield();
        presentationCancellationToken.ThrowIfCancellationRequested();
        RenderContextMenu();
        RenderOverlay();
    }

    /// <summary>
    /// Restores cancellation routing when an active strategy screen is re-enabled.
    /// </summary>
    private void OnEnable()
    {
        GameText.Changed += MarkDirty;
        if (presentationActive)
            RegisterCancelHandlers();
    }

    /// <summary>
    /// Cancels transient strategy interactions while the screen is disabled.
    /// </summary>
    private void OnDisable()
    {
        GameText.Changed -= MarkDirty;
        UnregisterCancelHandlers();
        targetingController?.Cancel();
        contextMenuController?.Cancel();
        strategyContextMenu?.Reset();
        galacticInformationDisplayController?.Hide();
        ClearWindowMovePreview();
    }

    /// <summary>
    /// Releases game and authored-view subscriptions owned by this screen.
    /// </summary>
    private void OnDestroy()
    {
        DisposeTacticalOptions();
        tacticalShortcutSuppression?.Dispose();
        tacticalShortcutSuppression = null;
        tacticalCombatController?.Dispose();
        tacticalCombatController = null;
        pendingTacticalDriver?.Dispose();
        pendingTacticalDriver = null;
        if (tacticalCoordinator != null)
        {
            tacticalCoordinator.TacticalCombatAvailable -= HandleNetworkTacticalCombat;
            tacticalCoordinator.StateChanged -= HandleMultiplayerStateChanged;
        }
        tacticalCoordinator = null;
        briefingController?.Dispose();
        if (_appBootstrap != null)
        {
            _appBootstrap.LoadStarting -= HandleLoadStarting;
            _appBootstrap = null;
        }

        if (saveGameManager != null)
            saveGameManager.Saving -= CaptureChangedWindows;
        SetBriefingInteractionEnabled(true);
        _optionsMenuController?.Dispose();
        UnwireStrategyInputActions();
        UnregisterCancelHandlers();
        UnsubscribeViewEvents();
        idleBarController?.Dispose();
        if (gameManager != null)
        {
            gameManager.GameSpeedChanged -= MarkDirty;
            runtime.GameReplaced -= HandleGameReplaced;
            runtime.GameStateChanged -= RefreshStrategyState;
            runtime.SaveStateChanged -= HandleSaveStateChanged;
            session.Tick.CombatDecisionRequired -= HandleCombatDecisionRequired;
            session.Tick.TickCompleted -= RefreshStrategyState;
            session.Tick.TickProgressed -= HandleManufacturingProgress;
            session.Pipeline.MessageDelivered -= HandleMessageDelivered;
            session.Pipeline.ResultsResolved -= HandleCombatResultsResolved;
            session.Pipeline.BombardmentCompleted -= HandleBombardmentCompleted;
            session.Pipeline.PlanetaryAssaultsResolved -= HandlePlanetaryAssaultsResolved;
        }
    }

    /// <summary>
    /// Synchronizes pending alerts and renders invalidated UI state.
    /// </summary>
    private void Update()
    {
        // Keep input dispatch out of the middle of a window transition.
        bool openChat = chatRequested;
        bool submit = submitRequested;
        chatRequested = false;
        submitRequested = false;
        if (gameManager == null || !contentReady || runtime?.GetActiveGameSession() != session)
            return;

        TryPresentNetworkTacticalCombat();
        if (tacticalCombatController == null && !tacticalCombatStarting)
        {
            TacticalCombatSession battle = session
                .GetService<SpaceCombatCommands>()
                .ActiveTacticalCombat;
            if (battle?.WasRestored == true && !ReferenceEquals(battle, attemptedRestoredBattle))
            {
                attemptedRestoredBattle = battle;
                _ = BeginTacticalCombatAsync(battleAlertWindowController.FindWindow());
            }
        }
        if (tacticalCombatController != null)
        {
            tacticalOptionsHost?.Render();
            tacticalCombatController.Advance(Time.unscaledDeltaTime);
            return;
        }
        if (tacticalCombatStarting)
            return;
        CaptureChangedWindows();
        if (_saveIndicator.Refresh(runtime.ActiveSaveKind, Time.unscaledTime))
            dirty = true;

        if (briefingActive)
        {
            if (!CutsceneManager.HasInputFocus && Input.GetKeyDown(KeyCode.Escape))
            {
                if (briefingSkipConfirmationOpen)
                {
                    briefingSkipConfirmation.Hide();
                    CancelBriefingSkip();
                }
                else
                {
                    OpenBriefingSkipConfirmation();
                }
            }

            if (dirty)
                Render();
            return;
        }

        if (CanUseStrategyShortcuts)
        {
            if (submit && targetingController.IsTargeting)
                HandleTargetingSubmit();
            else if (
                submit
                && (
                    missionCreateWindowController?.TrySubmitActiveWindow() == true
                    || constructionWindowController?.TrySubmitActiveWindow() == true
                    || UsesOriginalControls
                        && messagesWindowController?.TrySubmitActiveWindow() == true
                )
            )
                dirty = true;
            else if (openChat && ChatAvailable && !strategyWindowManager.HasModalWindow())
                gameChat.FocusInput();
        }

        if (battleAlertWindowController.SyncPendingCombatWindow())
        {
            dirty = true;
            if (session.GetService<SpaceCombatCommands>().HasPendingDecision)
                PauseForGameplayOption(UserGameplayOption.PauseWhenSpaceBattleBegins);
        }

        Faction playerFaction = session.Game.GetPlayerFaction();
        strategyHudController.ProcessAdvisor(
            messagesWindowController?.IsOpen != true && playerFaction?.TranslateCounterpart == true
        );
        if (dirty)
            Render();
    }

    /// <summary>
    /// Completes a targeting submission without delaying the per-frame presentation loop.
    /// </summary>
    private async void HandleTargetingSubmit()
    {
        if (inputController != null)
            await inputController.SubmitTargetingAsync();
    }

    /// <summary>
    /// Submits a decision for the currently displayed encounter through the player action boundary.
    /// </summary>
    /// <param name="retreat">Whether the local side requests withdrawal.</param>
    /// <returns>The completed battle result, or null while waiting or when the response was rejected.</returns>
    private async Task<SpaceCombatResult> ResolvePendingCombatAsync(bool retreat)
    {
        if (
            !session
                .GetService<SpaceCombatCommands>()
                .TryGetPendingCombat(out PendingCombatResult pending)
        )
            return null;
        PlayerRequestOutcome result = await runtime.PlayerRequests.ExecuteAsync(
            new ResolveCombatRequest
            {
                PlanetID = pending.PlanetInstanceID,
                Tick = pending.Tick,
                Retreat = retreat,
            }
        );
        return result.Accepted ? result.SpaceCombatResult : null;
    }

    /// <summary>
    /// Plays the faction-configured new-game briefing over the initialized strategy screen.
    /// </summary>
    /// <param name="completed">Invoked after playback completes or is skipped.</param>
    public void PlayBriefing(Action completed)
    {
        StrategyBriefingTheme briefing = uiContext?.GetPlayerFactionTheme()?.StrategyBriefing;
        if (briefing == null || briefing.Segments.Count == 0)
        {
            completed?.Invoke();
            return;
        }

        briefingActive = true;
        briefingSkipConfirmationOpen = false;
        briefingEventSystem = EventSystem.current;
        SetBriefingInteractionEnabled(false);
        dirty = true;
        StopMusic();
        briefingController.Play(
            briefing,
            skipped =>
            {
                briefingActive = false;
                briefingSkipConfirmationOpen = false;
                SetBriefingInteractionEnabled(true);
                briefingEventSystem = null;
                ResumeMusic();
                if (!skipped)
                    messagesWindowController.Open(MessagesTab.Advice);
                completed?.Invoke();
                dirty = true;
            }
        );
    }

    /// <summary>
    /// Pauses briefing playback and asks whether the player wants to skip it.
    /// </summary>
    private void OpenBriefingSkipConfirmation()
    {
        briefingSkipConfirmationOpen = true;
        briefingController.Pause();
        AudioManager.EnsureExists().PauseSfx();
        SetBriefingInteractionEnabled(true);
        briefingSkipConfirmation.Show(
            GameText.Get("Tutorial.Skip", "Do you wish to skip the tutorial?")
        );
        dirty = true;
    }

    /// <summary>
    /// Cancels active narration and begins the configured skip response.
    /// </summary>
    private void ConfirmBriefingSkip()
    {
        briefingSkipConfirmationOpen = false;
        SetBriefingInteractionEnabled(false);
        AudioManager.EnsureExists().StopSfx();
        briefingController.Skip();
        dirty = true;
    }

    /// <summary>
    /// Resumes tutorial narration after the player rejects the skip request.
    /// </summary>
    private void CancelBriefingSkip()
    {
        briefingSkipConfirmationOpen = false;
        SetBriefingInteractionEnabled(false);
        briefingController.Resume();
        AudioManager.EnsureExists().ResumeSfx();
        dirty = true;
    }

    /// <summary>
    /// Enables UI event routing only while the briefing skip confirmation needs it.
    /// </summary>
    /// <param name="enabled">Whether Unity UI controls may receive input.</param>
    private void SetBriefingInteractionEnabled(bool enabled)
    {
        if (briefingEventSystem != null)
            briefingEventSystem.enabled = enabled;
    }

    /// <summary>
    /// Routes a strategy-surface pointer press to the input controller.
    /// </summary>
    /// <param name="eventData">The source pointer event.</param>
    public void OnPointerDown(PointerEventData eventData)
    {
        inputController?.OnPointerDown(eventData);
    }

    /// <summary>
    /// Routes a strategy-surface pointer release to the input controller.
    /// </summary>
    /// <param name="eventData">The source pointer event.</param>
    public void OnPointerUp(PointerEventData eventData)
    {
        inputController?.OnPointerUp(eventData);
    }

    /// <summary>
    /// Routes strategy-surface pointer movement to the input controller.
    /// </summary>
    /// <param name="eventData">The source pointer event.</param>
    public void OnPointerMove(PointerEventData eventData)
    {
        inputController?.OnPointerMove(eventData);
    }

    /// <summary>
    /// Routes a strategy-surface drag to the input controller.
    /// </summary>
    /// <param name="eventData">The source pointer event.</param>
    public void OnDrag(PointerEventData eventData)
    {
        inputController?.OnDrag(eventData);
    }

    /// <summary>
    /// Completes a strategy-surface drag through the pointer-release path.
    /// </summary>
    /// <param name="eventData">The source pointer event.</param>
    public void OnEndDrag(PointerEventData eventData)
    {
        inputController?.OnPointerUp(eventData);
    }

    /// <summary>
    /// Routes a completed strategy-surface click to the input controller.
    /// </summary>
    /// <param name="eventData">The source pointer event.</param>
    public void OnPointerClick(PointerEventData eventData)
    {
        inputController?.OnPointerClick(eventData);
    }

    /// <summary>
    /// Validates the authored strategy hierarchy before controller construction.
    /// </summary>
    private void ValidateAuthoredViews()
    {
        if (GetComponentInParent<Canvas>() == null)
            throw new InvalidOperationException("StrategyController must be under a Canvas.");

        if (transform is not RectTransform)
            throw new MissingReferenceException("StrategyController is missing RectTransform.");

        ValidateHudLayer();

        if (gameChat == null)
            throw new MissingReferenceException("Gameplay chat dock is missing.");

        if (strategySurface == null)
            throw new MissingReferenceException("Viewport is missing RectTransform.");

        if (strategySurfaceImage == null)
            throw new MissingReferenceException("Viewport is missing RawImage.");

        if (contentGroup == null)
            throw new MissingReferenceException("Strategy content CanvasGroup is missing.");

        ValidateWindowLayer();
        ValidateOverlayLayer();
        ValidateGalaxyMapLayer();
        ValidateGalacticInformationLayer();
        ValidateBookmarkLayer();
        ValidateIdleBarLayer();
        ValidateContextMenuLayer();

        if (briefingSkipConfirmation == null)
            throw new MissingReferenceException("Briefing skip confirmation dialog is missing.");
    }

    /// <summary>
    /// Validates the authored HUD layer.
    /// </summary>
    private void ValidateHudLayer()
    {
        if (strategyHud == null)
            throw new MissingReferenceException("StrategyHud is missing StrategyHudView.");

        RequireRectTransform(strategyHud, "StrategyHud");
    }

    /// <summary>
    /// Validates the authored context-menu layer.
    /// </summary>
    private void ValidateContextMenuLayer()
    {
        if (strategyContextMenu == null)
            throw new MissingReferenceException(
                "ContextMenu is missing StrategyContextMenuPresenter."
            );

        RequireRectTransform(strategyContextMenu, "ContextMenu");
    }

    /// <summary>
    /// Validates the authored strategy-window layer.
    /// </summary>
    private void ValidateWindowLayer()
    {
        if (strategyWindowLayerView == null)
            throw new MissingReferenceException("Windows is missing StrategyWindowLayerView.");
        if (strategyWindowManager == null)
            throw new MissingReferenceException("Windows is missing UIWindowManager.");
        if (strategyWindowManager.transform != strategyWindowLayerView.transform)
            throw new MissingReferenceException(
                "StrategyWindowLayerView and UIWindowManager must share the Windows root."
            );

        RequireRectTransform(strategyWindowLayerView, "Windows");
    }

    /// <summary>
    /// Validates the authored idle-bar layer.
    /// </summary>
    private void ValidateIdleBarLayer()
    {
        if (idleBar == null)
            throw new MissingReferenceException("IdleBar is missing IdleBarView.");

        RequireRectTransform(idleBar, "IdleBar");
        if (idleBar.GetComponent<UIWindow>() != null)
            throw new MissingReferenceException("IdleBar must not use a strategy-window shell.");
        if (
            strategyWindowLayerView == null
            || idleBar.transform.parent != strategyWindowLayerView.transform
        )
            throw new MissingReferenceException(
                "IdleBar must belong to the strategy-window hierarchy."
            );
    }

    /// <summary>
    /// Validates the authored overlay layer.
    /// </summary>
    private void ValidateOverlayLayer()
    {
        if (strategyOverlay == null)
            throw new MissingReferenceException("Overlay is missing StrategyOverlayView.");

        RequireRectTransform(strategyOverlay, "Overlay");
    }

    /// <summary>
    /// Validates the authored galaxy-map layer.
    /// </summary>
    private void ValidateGalaxyMapLayer()
    {
        if (galaxyMap == null)
            throw new MissingReferenceException("GalaxyMap is missing GalaxyMapView.");

        RequireRectTransform(galaxyMap, "GalaxyMap");
    }

    /// <summary>
    /// Validates the authored bookmark bar.
    /// </summary>
    private void ValidateBookmarkLayer()
    {
        if (bookmarkBar == null)
            throw new MissingReferenceException("Bookmarks is missing BookmarkBarView.");

        RequireRectTransform(bookmarkBar, "Bookmarks");
    }

    /// <summary>
    /// Validates the authored galactic-information selector.
    /// </summary>
    private void ValidateGalacticInformationLayer()
    {
        if (galacticInformationDisplayPrefab == null)
            throw new MissingReferenceException(
                "GalacticInformationDisplay prefab is missing GalacticInformationDisplayView."
            );
        RequireRectTransform(galacticInformationDisplayPrefab, "GalacticInformationDisplay prefab");
    }

    /// <summary>
    /// Verifies that an authored strategy component is hosted by a rectangle transform.
    /// </summary>
    /// <param name="component">The component to validate.</param>
    /// <param name="label">The authored hierarchy label used in errors.</param>
    private static void RequireRectTransform(Component component, string label)
    {
        if (component && component.transform is RectTransform)
            return;

        throw new MissingReferenceException($"{label} is missing RectTransform.");
    }

    /// <summary>
    /// Rebuilds the visible galaxy snapshot and reconciles all open windows against it.
    /// </summary>
    private void RebuildSnapshot()
    {
        galaxyMapController.RebuildSnapshot(
            session.Game.GetPlayerFaction(),
            session.GetService<FogOfWarQueries>()
        );
        bookmarkController.ReconcilePlanets(Sectors);
        statusWindowController.ReconcileWindows(Sectors);
        ReconcilePlanetWindows();
        planetSectorWindowController.ReconcileWindows(Sectors);
        messagesWindowController.ReconcileWindows();
        finderWindowController.ReconcileWindows();
    }

    /// <summary>
    /// Rebinds every planet-backed window by stable planet identity.
    /// </summary>
    private void ReconcilePlanetWindows()
    {
        foreach (UIWindow window in strategyWindowManager.Windows.ToList())
        {
            GalaxyMapPlanet currentPlanet = GetWindowPlanet(window);
            string planetInstanceId = currentPlanet?.Planet?.InstanceID;
            if (string.IsNullOrEmpty(planetInstanceId))
                continue;

            GalaxyMapPlanet freshPlanet = galaxyMapController.FindPlanet(planetInstanceId);
            if (freshPlanet == null)
            {
                CloseWindow(window, false);
                continue;
            }

            ReconcilePlanetWindow(window, freshPlanet);
        }
    }

    /// <summary>
    /// Routes a refreshed planet projection to the controller that owns one window.
    /// </summary>
    /// <param name="window">The planet-backed window being reconciled.</param>
    /// <param name="planet">The refreshed visible planet projection.</param>
    private void ReconcilePlanetWindow(UIWindow window, GalaxyMapPlanet planet)
    {
        if (
            strategyWindowManager.TryGetWindowView(
                window,
                out ConstructionWindowView constructionView
            )
        )
        {
            constructionWindowController.ReconcileWindow(constructionView, planet);
        }
        else if (
            strategyWindowManager.TryGetWindowView(window, out FacilityWindowView facilityView)
        )
        {
            facilityWindowController.ReconcileWindow(facilityView, planet);
        }
        else if (strategyWindowManager.TryGetWindowView(window, out FleetWindowView fleetView))
        {
            fleetWindowController.ReconcileWindow(fleetView, planet);
        }
        else if (strategyWindowManager.TryGetWindowView(window, out DefenseWindowView defenseView))
        {
            defenseWindowController.ReconcileWindow(defenseView, planet);
        }
        else if (
            strategyWindowManager.TryGetWindowView(window, out MissionsWindowView missionsView)
        )
        {
            missionsWindowController.ReconcileWindow(missionsView, planet);
        }
    }

    /// <summary>
    /// Renders the complete strategy presentation from the current controller state.
    /// </summary>
    private void Render()
    {
        idleBarController.Render();
        RenderGalaxyMap();
        RenderBookmarks();
        RenderWindows();

        RenderHud();
        RenderContextMenu();
        RenderOverlay();
        dirty = false;
    }

    /// <summary>
    /// Renders strategy windows from the current controller state.
    /// </summary>
    private void RenderWindows()
    {
        strategyWindowLayerView.RenderIdleBarLayer(
            AppBootstrap
                .Instance?.GetUserSettingsManager()
                ?.Settings?.UserInterface?.KeepIdleBarAboveWindows
                ?? false
        );
        RenderWindowContent();
    }

    /// <summary>
    /// Renders every registered strategy window from its current controller state.
    /// </summary>
    private void RenderWindowContent()
    {
        RefreshChatVisibility();
        bool hasModalWindow = strategyWindowManager.HasModalWindow();
        strategyWindowLayerView.RenderModalState(briefingActive || hasModalWindow, hasModalWindow);
        advisorReportWindowController.RenderWindows();
        statusWindowController.RenderWindows();
        encyclopediaWindowController.RenderWindows();
        _optionsMenuController.RenderWindows();
        finderWindowController.RenderWindows();
        messagesWindowController.RenderWindows();
        battleAlertWindowController.RenderWindows();
        confirmDialogWindowController.RenderWindows();
        missionCreateWindowController.RenderWindows();
        constructionWindowController.RenderWindows();
        facilityWindowController.RenderWindows();
        fleetWindowController.RenderWindows();
        defenseWindowController.RenderWindows();
        missionsWindowController.RenderWindows();
        planetSectorWindowController.RenderWindows();
    }

    /// <summary>
    /// Applies strategy-root visibility and input readiness as one state change.
    /// </summary>
    /// <param name="ready">Whether the complete initial strategy presentation is resident.</param>
    private void SetContentReady(bool ready)
    {
        contentReady = ready;
        contentGroup.alpha = ready ? 1f : 0f;
        contentGroup.interactable = ready;
        contentGroup.blocksRaycasts = ready;
        RefreshChatVisibility();
    }

    /// <summary>
    /// Shows available chat while gameplay is ready and no modal owns interaction.
    /// </summary>
    private void RefreshChatVisibility()
    {
        if (gameChat != null)
            gameChat.gameObject.SetActive(
                ChatAvailable
                    && contentReady
                    && !briefingActive
                    && strategyWindowManager?.HasModalWindow() != true
            );
    }

    /// <summary>
    /// Conceals the complete outgoing strategy presentation before a loading transition begins.
    /// </summary>
    private void HandleLoadStarting()
    {
        SetContentReady(false);
    }

    /// <summary>
    /// Projects current game resources, speed, and message state into the HUD.
    /// </summary>
    private void RenderHud()
    {
        if (strategyHud == null)
            return;

        Faction faction = session.Game.GetPlayerFaction();
        ResourceEconomySummary resourceEconomy = session
            .GetService<ResourceProductionQueries>()
            .GetSummary(faction);
        StrategyHudResourceBreakdown resourceBreakdown =
            StrategyHudController.CreateResourceBreakdown(resourceEconomy);
        strategyHudController.Render(
            new StrategyHudRenderData(
                session.Game.CurrentTick.ToString(),
                faction?.RawMaterials.ToString() ?? "0",
                faction?.RefinedMaterials.ToString() ?? "0",
                gameManager.GetGameSpeed(),
                StrategyHudController.GetUnacknowledgedMessageTypes(faction),
                resourceBreakdown,
                session.Game.Metadata?.IsMultiplayer == true
                    ? session
                        .Game.GetPlayers()
                        .Where(player => player.ControllerType == PlayerControllerType.Human)
                        .Select(player => new StrategyHudPlayerSpeedSelection(
                            player.DisplayName
                                ?? session
                                    .Game.GetFactionByOwnerInstanceID(player.FactionID)
                                    ?.LocalizedName()
                                ?? player.FactionID,
                            player.RequestedGameSpeed ?? gameManager.GetGameSpeed(),
                            player.FactionID,
                            player.GameSpeedSelectionRevision,
                            player.FactionID == faction.InstanceID,
                            uiContext.GetTheme(player.FactionID).GetPrimaryColor()
                        ))
                    : null,
                MultiplayerCoordinator.Instance?.IsMultiplayerGame == true
                && !MultiplayerCoordinator.Instance.IsSynchronized
                    ? MultiplayerCoordinator.Instance.Status
                    : string.Empty,
                _saveIndicator.SaveKind
            )
        );
    }

    /// <summary>
    /// Updates the HUD's save indicator as soon as the session's save state changes. A local
    /// autosave is captured on a later frame, so this frame presents the indicator before the capture.
    /// </summary>
    private void HandleSaveStateChanged()
    {
        if (gameManager == null || !contentReady || runtime?.GetActiveGameSession() != session)
            return;

        if (_saveIndicator.Refresh(runtime.ActiveSaveKind, Time.unscaledTime))
            RenderHud();
    }

    /// <summary>
    /// Renders the current authored context-menu state.
    /// </summary>
    private void RenderContextMenu()
    {
        if (strategyContextMenu == null)
            return;

        strategyContextMenu.RenderCurrent();
    }

    /// <summary>
    /// Projects the visible snapshot and active information filter into the galaxy map.
    /// </summary>
    private void RenderGalaxyMap()
    {
        if (galaxyMapController == null)
            return;

        galaxyMapController.Render(
            Sectors,
            PlayerFactionId,
            galacticInformationDisplayController?.FilterMode
                ?? GalacticInformationFilterMode.DisplayOff,
            GetActiveWaypointPlan(),
            GetSelectedFleetInstanceIds()
        );
    }

    /// <summary>
    /// Gets the player fleets selected across fleet and planet-sector windows.
    /// </summary>
    /// <returns>The selected fleet instance identifiers.</returns>
    private IReadOnlyCollection<string> GetSelectedFleetInstanceIds()
    {
        HashSet<string> fleetInstanceIds = new HashSet<string>(StringComparer.Ordinal);
        if (fleetWindowController != null)
            fleetInstanceIds.UnionWith(fleetWindowController.GetSelectedFleetInstanceIds());
        if (planetSectorWindowController != null)
            fleetInstanceIds.UnionWith(planetSectorWindowController.GetSelectedFleetInstanceIds());

        StrategyWindowTargetingSource waypointPlan = GetActiveWaypointPlan();
        if (waypointPlan != null)
        {
            fleetInstanceIds.UnionWith(
                waypointPlan.Items.OfType<Fleet>().Select(fleet => fleet.InstanceID)
            );
        }

        return fleetInstanceIds;
    }

    /// <summary>
    /// Refreshes only map layers whose visibility depends on the current fleet selection.
    /// </summary>
    private void RenderFleetSelectionRoutes()
    {
        GalacticInformationFilterMode filterMode =
            galacticInformationDisplayController?.FilterMode
            ?? GalacticInformationFilterMode.DisplayOff;
        StrategyWindowTargetingSource waypointPlan = GetActiveWaypointPlan();
        IReadOnlyCollection<string> selectedFleetInstanceIds = GetSelectedFleetInstanceIds();
        galaxyMapController?.RenderWaypointRoutes(
            filterMode,
            waypointPlan,
            selectedFleetInstanceIds
        );
        planetSectorWindowController?.RenderWaypointRoutes();
    }

    /// <summary>
    /// Gets the uncommitted waypoint plan currently owned by strategy targeting.
    /// </summary>
    /// <returns>The active waypoint plan, or null.</returns>
    private StrategyWindowTargetingSource GetActiveWaypointPlan()
    {
        return
            targetingController?.ActiveRequest?.Source is StrategyWindowTargetingSource source
            && source.Action == StrategyMenuAction.WaypointMove
            ? source
            : null;
    }

    /// <summary>
    /// Projects current bookmark state into the authored bookmark bar.
    /// </summary>
    private void RenderBookmarks()
    {
        if (bookmarkBar == null)
            return;

        bookmarkBar.Render(
            bookmarkController.BuildRenderData(),
            uiContext.GetPlayerFactionTheme()?.StrategyBookmarkLayout
        );
    }

    /// <summary>
    /// Renders drag, targeting, and window-move feedback above the strategy surface.
    /// </summary>
    private void RenderOverlay()
    {
        if (strategyOverlay == null)
            return;

        RectInt? dragFrameBounds = windowMovePreviewVisible ? windowMovePreviewBounds : null;
        DragPreview dragPreview = null;
        int dragPointerX = 0;
        int dragPointerY = 0;
        if (
            strategyDragController != null
            && strategyDragController.TryGetOverlay(
                out DragPreview preview,
                out int pointerX,
                out int pointerY
            )
        )
        {
            dragPreview = preview;
            dragPointerX = pointerX;
            dragPointerY = pointerY;
        }

        strategyOverlay.Render(
            new StrategyOverlayRenderData(
                dragFrameBounds,
                dragPreview,
                dragPointerX,
                dragPointerY,
                planetSectorWindowController?.IsMissionDropTargetVisible() == true
            )
        );
    }

    /// <summary>
    /// Restores a bookmarked planet window and invalidates presentation on success.
    /// </summary>
    /// <param name="index">The zero-based bookmark slot.</param>
    private void HandleBookmarkRequested(int index)
    {
        if (TryRestoreBookmark(index))
            dirty = true;
    }

    /// <summary>
    /// Executes a semantic button released by an authored window shell.
    /// </summary>
    /// <param name="window">The source window.</param>
    /// <param name="action">The semantic window action.</param>
    private void HandleWindowShellButtonRequested(UIWindow window, int action)
    {
        if (
            window == null
            || action == 0
            || strategyWindowManager.GetWindowByID(window.Id) != window
        )
            return;

        inputController?.SuppressNextClick();
        ExecuteWindowButton(window, action);
        dirty = true;
    }

    /// <summary>
    /// Routes cancellation closure through the same semantic path as the authored close button.
    /// </summary>
    /// <param name="window">The window requesting closure.</param>
    private void HandleWindowCloseRequested(UIWindow window)
    {
        ExecuteWindowButton(window, StrategyWindowButtonActions.CloseWindow);
    }

    /// <summary>
    /// Invalidates presentation after the active window changes.
    /// </summary>
    /// <param name="window">The newly active window.</param>
    private void HandleWindowFocusChanged(UIWindow window)
    {
        if (window != null)
            MarkDirty();
    }

    /// <summary>
    /// Clears move-preview state after an authored window has moved.
    /// </summary>
    /// <param name="window">The moved window.</param>
    private void HandleWindowMoved(UIWindow window)
    {
        if (window == null)
            return;

        ClearWindowMovePreview();
        MarkDirty();
    }

    /// <summary>
    /// Synchronizes durable window state after the runtime window collection changes.
    /// </summary>
    private void HandleWindowsChanged()
    {
        RefreshChatVisibility();
        if (!restoringWindows)
            windowStateDirty = true;
    }

    /// <summary>
    /// Captures changed windows after their feature controllers finish initializing them.
    /// </summary>
    private void CaptureChangedWindows()
    {
        if (!windowStateDirty || restoringWindows)
            return;

        windowStateManager?.Capture();
        windowStateDirty = false;
    }

    /// <summary>
    /// Displays immediate move-preview bounds for a dragged window shell.
    /// </summary>
    /// <param name="window">The moving window.</param>
    /// <param name="bounds">The current source-space preview bounds.</param>
    private void HandleWindowMovePreviewChanged(UIWindow window, RectInt bounds)
    {
        if (window == null)
            return;

        windowMovePreviewVisible = true;
        windowMovePreviewBounds = bounds;
        RenderOverlay();
    }

    /// <summary>
    /// Clears immediate move-preview feedback when a window drag ends.
    /// </summary>
    /// <param name="window">The moving window.</param>
    private void HandleWindowMovePreviewEnded(UIWindow window)
    {
        if (window == null)
            return;

        ClearWindowMovePreview();
        RenderOverlay();
    }

    /// <summary>
    /// Opens a feature context menu after clearing competing modal interactions.
    /// </summary>
    /// <param name="window">The source strategy window.</param>
    /// <param name="eventData">The source pointer event.</param>
    /// <param name="sourceX">The source-space horizontal menu position.</param>
    /// <param name="sourceY">The source-space vertical menu position.</param>
    private void HandleWindowContextRequested(
        UIWindow window,
        PointerEventData eventData,
        int sourceX,
        int sourceY
    )
    {
        galacticInformationDisplayController?.Hide();
        targetingController?.Cancel();
        strategyContextMenuRouter.OpenContextMenu(window, eventData, sourceX, sourceY);
        dirty = true;
    }

    /// <summary>
    /// Routes a selected authored menu command to runtime or direct action handling.
    /// </summary>
    /// <param name="command">The selected semantic command.</param>
    private void HandleContextMenuCommandSelected(StrategyMenuCommand command)
    {
        inputController?.SuppressNextClick();
        strategyContextMenuRouter.SelectRuntimeContextMenu(command);

        dirty = true;
    }

    /// <summary>
    /// Dismisses the current context menu and optionally opens the menu beneath a right click.
    /// </summary>
    /// <param name="eventData">The pointer event that dismissed the menu.</param>
    private void HandleContextMenuDismissRequested(PointerEventData eventData)
    {
        contextMenuController?.Cancel();
        strategyContextMenu?.Reset();
        inputController?.SuppressNextClick();

        if (
            eventData?.button == PointerEventData.InputButton.Right
            && TryGetSourcePosition(eventData, eventData.position, out int sourceX, out int sourceY)
        )
        {
            strategyContextMenuRouter.OpenContextMenu(eventData, sourceX, sourceY);
        }

        dirty = true;
    }

    /// <summary>
    /// Cancels competing interactions when a modal strategy window opens.
    /// </summary>
    /// <param name="window">The opened modal window.</param>
    private void HandleWindowModalOpened(UIWindow window)
    {
        if (window == null)
            return;

        bool hasModalWindow = strategyWindowManager.HasModalWindow();
        strategyWindowLayerView.RenderModalState(hasModalWindow, hasModalWindow);
        galacticInformationDisplayController?.Hide();
        targetingController?.Cancel();
        contextMenuController?.Cancel();
        strategyContextMenu?.Reset();
        dirty = true;
    }

    /// <summary>
    /// Clears transient targeting and move-preview state after any window closes.
    /// </summary>
    /// <param name="window">The closed window.</param>
    private void HandleAnyWindowClosed(UIWindow window)
    {
        if (window == null)
            return;
        if (window == pauseWindow)
            ReleasePauseWindow();

        bool hasModalWindow = strategyWindowManager.HasModalWindow();
        strategyWindowLayerView.RenderModalState(hasModalWindow, hasModalWindow);
        targetingController?.Cancel();
        ClearWindowMovePreview();
        MarkDirty();
    }

    /// <summary>
    /// Presents an incoming peer message independently of campaign reports and advisor announcements.
    /// </summary>
    /// <param name="message">The peer-authenticated sender and unchanged text.</param>
    private void HandlePeerChatReceived(MultiplayerChatMessage message)
    {
        if (runtime?.HasCoordinatedSession != true || message == null)
            return;
        gameChat.AddMessage(message.sender, message.text);
        if (
            AppBootstrap.Instance?.GetUserSettingsManager()?.Settings?.Audio?.ChatSoundsEnabled
            == true
        )
            PlaySfx(StrategyUISoundPaths.ChatReceived);
    }

    /// <summary>
    /// Offers a newly delivered player message to the advisor notification controller.
    /// </summary>
    /// <param name="delivery">The delivered message and transient presentation request.</param>
    private void HandleMessageDelivered(MessageDeliveredResult delivery)
    {
        if (delivery?.Recipient?.InstanceID != PlayerFactionId)
            return;

        messagesWindowController.ReconcileWindows();
        strategyHudController.NotifyAdvisor(
            delivery,
            delivery.Recipient.IsAdvisorMessageNotificationEnabled(delivery.Message.Type)
        );
        MarkDirty();
    }

    /// <summary>
    /// Presents completed encounters from the same simulation pipeline on either participant.
    /// </summary>
    /// <param name="results">The settled results released by the active simulation.</param>
    private void HandleCombatResultsResolved(IReadOnlyList<GameResult> results)
    {
        battleAlertWindowController.PresentResolvedResults(results);
    }

    /// <summary>
    /// Pauses after an enemy bombardment against the player's faction when configured.
    /// </summary>
    /// <param name="result">The result.</param>
    private void HandleBombardmentCompleted(BombardmentResult result)
    {
        string playerFactionId = session?.Game.GetPlayerFaction()?.InstanceID;
        if (
            result == null
            || string.IsNullOrEmpty(playerFactionId)
            || result.AttackerOwnerInstanceID == playerFactionId
            || result.DefenderOwnerInstanceID != playerFactionId
        )
            return;

        PlaySfx(StrategyUISoundPaths.OrbitalBombardment);
        PauseForGameplayOption(UserGameplayOption.PauseAfterEnemyBombardment);
    }

    /// <summary>
    /// Plays the planetary-assault alert when an opposing faction invades a player-owned planet.
    /// </summary>
    /// <param name="results">The planetary assaults resolved in the current result batch.</param>
    private void HandlePlanetaryAssaultsResolved(IReadOnlyList<PlanetaryAssaultResult> results)
    {
        string playerFactionId = session?.Game.GetPlayerFaction()?.InstanceID;
        if (
            string.IsNullOrEmpty(playerFactionId)
            || results?.Any(result =>
                result != null
                && result.AttackerOwnerInstanceID != playerFactionId
                && result.DefenderOwnerInstanceID == playerFactionId
                && result.InitialAttackerRegimentCount > 0
            ) != true
        )
            return;

        PlaySfx(StrategyUISoundPaths.PlanetaryAssault);
    }

    /// <summary>
    /// Pauses the strategy clock when the selected gameplay option is enabled.
    /// </summary>
    /// <param name="option">The option.</param>
    private void PauseForGameplayOption(UserGameplayOption option)
    {
        if (IsGameplayOptionEnabled(option))
            gameManager?.SetGameSpeed(TickSpeed.Paused);
    }

    /// <summary>
    /// Checks the local player's gameplay preference.
    /// </summary>
    /// <param name="option">The preference controlling the strategy action.</param>
    /// <returns>True when the player enabled the option.</returns>
    private static bool IsGameplayOptionEnabled(UserGameplayOption option) =>
        AppBootstrap.Instance?.GetUserSettingsManager()?.Settings?.Gameplay?.IsEnabled(option)
        == true;

    /// <summary>
    /// Returns the saved mission-odds visibility, defaulting to visible before settings initialize.
    /// </summary>
    /// <returns>The saved visibility setting, or true when settings are unavailable.</returns>
    private static bool GetShowMissionOdds()
    {
        return AppBootstrap.Instance?.GetUserSettingsManager()?.Settings?.Gameplay?.ShowMissionOdds
            ?? true;
    }

    /// <summary>
    /// Returns whether campaign-map items should open on their first click.
    /// </summary>
    /// <returns>True when quick map opening is enabled; otherwise false.</returns>
    private static bool GetQuickOpenMapItems()
    {
        return AppBootstrap
                .Instance?.GetUserSettingsManager()
                ?.Settings?.UserInterface?.QuickOpenMapItems
            ?? false;
    }

    /// <summary>
    /// Saves mission-odds visibility when the Mission Create checkbox changes.
    /// </summary>
    /// <param name="visible">Whether mission-planning estimates should be displayed.</param>
    private static void SetShowMissionOdds(bool visible)
    {
        UserSettingsManager settingsManager = AppBootstrap.Instance?.GetUserSettingsManager();
        UserGameplaySettings gameplay = settingsManager?.Settings?.Gameplay;
        if (gameplay == null || gameplay.ShowMissionOdds == visible)
            return;

        gameplay.ShowMissionOdds = visible;
        settingsManager.Save();
    }

    /// <summary>
    /// Rebinds strategy presentation and message delivery after a hot-loaded game replacement.
    /// </summary>
    /// <param name="game">The replacement active game.</param>
    private void HandleGameReplaced(GameRoot game)
    {
        attemptedRestoredBattle = null;
        if (tacticalCombatController != null && activeTacticalDriver == null)
        {
            DisposeTacticalOptions();
            tacticalCombatController.Dispose();
            tacticalCombatController = null;
            SetTacticalInteraction(false);
        }
        UIStateSection uiState = GetStrategyUIState();
        idleBarController.ResetSession(uiState.IgnoredItems);
        bookmarkController.ResetSession(uiState.BookmarkedItems);
        galacticInformationDisplayController.RestoreFilter(GetSavedGalacticInformationFilter());
        ResetStrategyPresentation();
        windowStateManager.Reset(uiState.Windows);
        StrategyAdvisorTheme outgoing = uiContext.GetPlayerFactionTheme()?.StrategyAdvisor;
        uiContext.ReplaceGame(game);
        if (!ReferenceEquals(outgoing, uiContext.GetPlayerFactionTheme()?.StrategyAdvisor))
            _ = RefreshFactionAdvisorsAsync();

        InitializeChatDock();
        windowPlacementController.RefreshMovementBounds();
        PreloadStrategySfx();
        RefreshStrategyState();
        ResumeMusic();
        RestoreWindows();
        if (!LoadingScreenController.IsLoadInProgress)
            PlayStrategyReadySound();
    }

    /// <summary>
    /// Replaces the advisor pair when a hot-loaded save changes the local faction.
    /// </summary>
    /// <returns>A task that observes completion or reports a content error.</returns>
    private async Task RefreshFactionAdvisorsAsync()
    {
        try
        {
            await strategyHudController.PrepareAdvisorsAsync(
                _appBootstrap.GetContentModelCache(),
                _appBootstrap.GetContentAssets(),
                presentationCancellationToken
            );
        }
        catch (OperationCanceledException)
            when (presentationCancellationToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (this != null)
                Debug.LogException(exception);
        }
    }

    /// <summary>
    /// Plays the established galaxy-presentation change cue when strategy becomes ready.
    /// </summary>
    internal static void PlayStrategyReadySound()
    {
        PlayStrategySfx(StrategyUISoundPaths.GalacticInformationControl);
    }

    /// <summary>
    /// Tears down presentation state that belongs to the game instance being replaced.
    /// </summary>
    private void ResetStrategyPresentation()
    {
        strategyMusicController.Reset();
        strategyHudController.ResetSession();
        battleAlertWindowController.ResetSession();
        tacticalArtworkRoster = null;
        targetingController?.Cancel();
        contextMenuController?.Cancel();
        strategyContextMenu?.Reset();
        galacticInformationDisplayController?.Hide();
        strategyDragController?.ClearItemDrag();
        ClearWindowMovePreview();

        foreach (UIWindow window in strategyWindowManager.Windows.ToList())
        {
            ClearClosingWindowState(window);
            strategyWindowManager.DestroyWindow(window);
        }

        strategyWindowLayerView.RenderModalState(false, false);
    }

    /// <summary>
    /// Preloads shared and themed sound effects required by the active strategy interface.
    /// </summary>
    private void PreloadStrategySfx()
    {
        FactionTheme playerTheme = uiContext?.GetPlayerFactionTheme();
        AudioManager.EnsureExists().PreloadSfx(StrategyUISoundPaths.GetPreloadPaths(playerTheme));
    }

    /// <summary>
    /// Executes a released main HUD button at its source-space pointer position.
    /// </summary>
    /// <param name="action">The semantic HUD action.</param>
    /// <param name="sourceX">The source-space horizontal pointer coordinate.</param>
    /// <param name="sourceY">The source-space vertical pointer coordinate.</param>
    void IStrategyHudActions.ReleaseHudButton(StrategyHudAction action, int sourceX, int sourceY)
    {
        if (action == StrategyHudAction.GalacticInformationDisplay)
            OpenGalacticInformationDisplay();
        else
            ExecuteHudAction(action);

        dirty = true;
    }

    /// <summary>
    /// Opens the requested messages tab.
    /// </summary>
    /// <param name="tab">The semantic messages tab.</param>
    void IStrategyHudActions.OpenMessagesTab(MessagesTab tab)
    {
        messagesWindowController.Open(tab);
        dirty = true;
    }

    /// <summary>
    /// Opens the speed context menu at a source-space pointer position.
    /// </summary>
    /// <param name="request">The HUD-owned menu request.</param>
    /// <param name="sourceX">The source-space horizontal pointer coordinate.</param>
    /// <param name="sourceY">The source-space vertical pointer coordinate.</param>
    void IStrategyHudActions.OpenSpeedContextMenu(
        ContextMenuRequest request,
        int sourceX,
        int sourceY
    )
    {
        targetingController?.Cancel();
        strategyContextMenuRouter.OpenRuntimeContextMenu(
            request,
            sourceX,
            sourceY,
            strategyContextMenu.SpeedMenuWidth
        );
        dirty = true;
    }

    /// <summary>
    /// Opens the protocol advisor command menu at a source-space pointer position.
    /// </summary>
    /// <param name="request">The advisor-owned menu request.</param>
    /// <param name="sourceX">The source-space horizontal pointer coordinate.</param>
    /// <param name="sourceY">The source-space vertical pointer coordinate.</param>
    void IStrategyHudActions.OpenAdvisorCommandContextMenu(
        ContextMenuRequest request,
        int sourceX,
        int sourceY
    )
    {
        targetingController?.Cancel();
        strategyContextMenuRouter.OpenRuntimeContextMenu(
            request,
            sourceX,
            sourceY,
            strategyContextMenu.Layout.FallbackMenuWidth
        );
        dirty = true;
    }

    /// <summary>
    /// Opens the droid advisor notification menu at a source-space pointer position.
    /// </summary>
    /// <param name="request">The advisor-owned menu request.</param>
    /// <param name="sourceX">The source-space horizontal pointer coordinate.</param>
    /// <param name="sourceY">The source-space vertical pointer coordinate.</param>
    void IStrategyHudActions.OpenAdvisorNotificationContextMenu(
        ContextMenuRequest request,
        int sourceX,
        int sourceY
    )
    {
        targetingController?.Cancel();
        strategyContextMenuRouter.OpenRuntimeContextMenu(
            request,
            sourceX,
            sourceY,
            strategyContextMenu.Layout.FallbackMenuWidth
        );
        dirty = true;
    }

    /// <summary>
    /// Begins advisor-directed construction targeting.
    /// </summary>
    /// <param name="manufacturingType">The requested manufacturing category.</param>
    /// <param name="sourceX">The source-space horizontal request coordinate.</param>
    /// <param name="sourceY">The source-space vertical request coordinate.</param>
    void IStrategyHudActions.BeginAdvisorConstruction(
        ManufacturingType manufacturingType,
        int sourceX,
        int sourceY
    )
    {
        advisorCommandController.BeginConstruction(manufacturingType, sourceX, sourceY);
        dirty = true;
    }

    /// <summary>
    /// Opens an advisor report in the requested mode.
    /// </summary>
    /// <param name="mode">The report mode to display.</param>
    void IStrategyHudActions.OpenAdvisorReport(AdvisorReportMode mode)
    {
        advisorReportWindowController.Open(mode);
        dirty = true;
    }

    /// <summary>
    /// Submits a response for the exact speed proposal displayed by the HUD.
    /// </summary>
    /// <param name="requestingFactionID">The proposing faction.</param>
    /// <param name="speed">The displayed requested speed.</param>
    /// <param name="revision">The displayed proposal revision.</param>
    /// <param name="accept">Whether to accept the proposal.</param>
    async void IStrategyHudActions.RespondToSpeedRequest(
        string requestingFactionID,
        TickSpeed speed,
        long revision,
        bool accept
    )
    {
        try
        {
            await runtime.PlayerRequests.ExecuteAsync(
                new RespondToSpeedRequest
                {
                    RequestingFactionID = requestingFactionID,
                    Speed = speed,
                    Revision = revision,
                    Accept = accept,
                }
            );
        }
        catch (OperationCanceledException)
        {
            // Closing the session cancels responses whose completion is no longer known.
        }
    }

    /// <summary>
    /// Sets the simulation speed selected from the HUD speed menu.
    /// </summary>
    /// <param name="speed">The selected simulation speed.</param>
    void IStrategyHudActions.SetGameSpeed(TickSpeed speed)
    {
        gameManager.SetGameSpeed(speed);
        dirty = true;
    }

    /// <summary>
    /// Invalidates the current strategy HUD render.
    /// </summary>
    void IStrategyHudActions.RequestHudRender()
    {
        dirty = true;
    }

    /// <summary>
    /// Opens the planet-sector window requested from a galaxy-map cluster.
    /// </summary>
    /// <param name="sector">The requested planet sector.</param>
    /// <param name="sourceX">The source-space horizontal pointer coordinate.</param>
    /// <param name="sourceY">The source-space vertical pointer coordinate.</param>
    void IGalaxyMapActions.OpenPlanetSectorWindow(PlanetSector sector, int sourceX, int sourceY)
    {
        if (!CanInteractWithGalaxy())
            return;

        OpenPlanetSectorWindow(sector);
        dirty = true;
    }

    /// <summary>
    /// Requests a strategy render after galaxy-map interaction state changes.
    /// </summary>
    void IGalaxyMapActions.RequestGalaxyMapRender()
    {
        dirty = true;
    }

    /// <summary>
    /// Requests a strategy render after selector state or the active filter changes.
    /// </summary>
    void IGalacticInformationDisplayActions.RequestGalacticInformationRender()
    {
        dirty = true;
    }

    /// <summary>
    /// Opens Encyclopedia information for a manufacturable template.
    /// </summary>
    /// <param name="item">The selected manufacturable template.</param>
    void IConstructionWindowActions.OpenConstructionInfo(ISceneNode item)
    {
        OpenEncyclopediaWindow(item);
    }

    /// <summary>
    /// Opens status information for the selected manufacturable template.
    /// </summary>
    /// <param name="target">The selected construction status target.</param>
    void IConstructionWindowActions.OpenConstructionStatus(StrategyStatusTarget target)
    {
        TryOpenStatusWindow(target);
    }

    /// <summary>
    /// Opens the item currently under construction at its destination.
    /// </summary>
    /// <param name="destinationPlanetId">The containing destination planet identifier.</param>
    /// <param name="manufacturedItemId">The manufactured item identifier.</param>
    /// <param name="sourceX">The source window's horizontal coordinate.</param>
    /// <param name="sourceY">The source window's vertical coordinate.</param>
    void IFacilityWindowActions.OpenFacilityManufacturedItem(
        string destinationPlanetId,
        string manufacturedItemId,
        int sourceX,
        int sourceY
    )
    {
        GalaxyMapPlanet destinationPlanet = galaxyMapController.FindPlanet(destinationPlanetId);
        if (destinationPlanet == null)
            return;

        ISceneNode manufacturedItem = string.IsNullOrEmpty(manufacturedItemId)
            ? null
            : galaxyMapController.FindVisibleNode(manufacturedItemId);
        PlanetIcon icon = GetMessageTargetIcon(manufacturedItem);
        if (icon == PlanetIcon.None)
            OpenPlanetSectorWindow(destinationPlanet.Sector);
        else
        {
            UIWindow targetWindow = OpenPlanetWindowAt(destinationPlanet, icon, sourceX, sourceY);
            SelectMessageTarget(targetWindow, manufacturedItem);
        }

        MarkDirty();
    }

    /// <summary>
    /// Opens Encyclopedia information for the active facility selection.
    /// </summary>
    /// <param name="target">The resolved facility information target.</param>
    void IFacilityWindowActions.OpenFacilityInfo(StrategyStatusTarget target)
    {
        OpenEncyclopediaWindow(target);
    }

    /// <summary>
    /// Opens status information for the active facility selection.
    /// </summary>
    /// <param name="target">The resolved facility status target.</param>
    void IFacilityWindowActions.OpenFacilityStatus(StrategyStatusTarget target)
    {
        TryOpenStatusWindow(target);
    }

    /// <summary>
    /// Rebuilds shared strategy state after an accepted facility request changes the game.
    /// </summary>
    void IFacilityWindowActions.RefreshFacilityState()
    {
        RefreshStrategyState();
    }

    /// <summary>
    /// Reports the rejected group once, regardless of how many lanes were selected.
    /// </summary>
    void IFacilityWindowActions.RejectFacilityOrder()
    {
        strategyHudController.PlayInvalidOrderRejected();
    }

    /// <summary>
    /// Opens Encyclopedia information for one selected fleet item.
    /// </summary>
    /// <param name="items">The selected items.</param>
    void IFleetWindowActions.OpenFleetEncyclopediaWindow(IReadOnlyList<ISceneNode> items)
    {
        List<ISceneNode> sourceItems = CopySceneNodes(items);
        if (sourceItems.Count == 1)
            OpenEncyclopediaWindow(sourceItems[0]);
    }

    /// <summary>
    /// Opens status information for one selected fleet item.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    void IFleetWindowActions.OpenFleetStatusWindow(StrategyStatusTarget target)
    {
        TryOpenStatusWindow(target);
    }

    /// <summary>
    /// Opens the completed planetary combat result.
    /// </summary>
    /// <param name="report">The faction-visible combat report.</param>
    void IFleetWindowActions.OpenFleetBattleResult(CombatReport report)
    {
        battleAlertWindowController.OpenReport(report);
    }

    /// <summary>
    /// Assigns one selected live officer to a command post for a strategy feature window.
    /// </summary>
    /// <param name="items">The selected strategy-window items or snapshots.</param>
    /// <param name="rank">The requested command rank.</param>
    /// <returns>True when an appointment changed.</returns>
    async Task<bool> IOfficerCommandActions.TrySetOfficerCommandAsync(
        IReadOnlyList<ISceneNode> items,
        OfficerRank rank
    )
    {
        Officer selectedOfficer = items?.Count == 1 ? items[0] as Officer : null;
        if (selectedOfficer == null)
            return false;

        return (
            await runtime.PlayerRequests.ExecuteAsync(
                new SetOfficerRankRequest { OfficerID = selectedOfficer.InstanceID, Rank = rank }
            )
        ).Accepted;
    }

    /// <summary>
    /// Opens Encyclopedia information for one Defense-window target.
    /// </summary>
    /// <param name="target">The selected information target.</param>
    void IDefenseWindowActions.OpenDefenseInfoWindow(StrategyStatusTarget target)
    {
        OpenEncyclopediaWindow(target);
    }

    /// <summary>
    /// Opens status information for one Defense-window target.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    void IDefenseWindowActions.OpenDefenseStatusWindow(StrategyStatusTarget target)
    {
        TryOpenStatusWindow(target);
    }

    /// <summary>
    /// Opens the completed planetary combat result.
    /// </summary>
    /// <param name="report">The faction-visible combat report.</param>
    void IPlanetSectorWindowActions.OpenPlanetSectorBattleResult(CombatReport report)
    {
        battleAlertWindowController.OpenReport(report);
    }

    /// <summary>
    /// Opens one planet icon window at a source-space position.
    /// </summary>
    /// <param name="planet">The represented strategy planet.</param>
    /// <param name="icon">The requested planet icon.</param>
    /// <param name="sourceX">The source-space horizontal position.</param>
    /// <param name="sourceY">The source-space vertical position.</param>
    void IPlanetSectorWindowActions.OpenPlanetSectorPlanetWindow(
        GalaxyMapPlanet planet,
        PlanetIcon icon,
        int sourceX,
        int sourceY
    )
    {
        OpenPlanetWindowAt(planet, icon, sourceX, sourceY);
    }

    /// <summary>
    /// Opens Encyclopedia information for the active planet-sector target.
    /// </summary>
    /// <param name="target">The resolved information target.</param>
    void IPlanetSectorWindowActions.OpenPlanetSectorInfo(StrategyStatusTarget target)
    {
        OpenEncyclopediaWindow(target);
    }

    /// <summary>
    /// Opens status information for the active planet-sector target.
    /// </summary>
    /// <param name="target">The resolved status target.</param>
    void IPlanetSectorWindowActions.OpenPlanetSectorStatus(StrategyStatusTarget target)
    {
        TryOpenStatusWindow(target);
    }

    /// <summary>
    /// Opens Encyclopedia information for one mission or participant.
    /// </summary>
    /// <param name="target">The selected mission information target.</param>
    void IMissionsWindowActions.OpenMissionsInfo(StrategyStatusTarget target)
    {
        OpenEncyclopediaWindow(target);
    }

    /// <summary>
    /// Opens status information for one mission or participant.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    void IMissionsWindowActions.OpenMissionsStatus(StrategyStatusTarget target)
    {
        TryOpenStatusWindow(target);
    }

    /// <summary>
    /// Opens strategy confirmation before aborting one active mission.
    /// </summary>
    /// <param name="sourceWindow">The Missions window requesting confirmation.</param>
    /// <param name="missionInstanceId">The mission to abort.</param>
    void IMissionsWindowActions.OpenAbortMissionConfirmWindow(
        UIWindow sourceWindow,
        string missionInstanceId
    )
    {
        Mission mission = session.Game?.GetSceneNodeByInstanceID<Mission>(missionInstanceId);
        windowCommandController.OpenMissionAbortConfirmWindow(
            sourceWindow,
            mission == null ? Array.Empty<ISceneNode>() : new ISceneNode[] { mission }
        );
    }

    /// <summary>
    /// Opens the Encyclopedia from the Mission Create information control.
    /// </summary>
    void IMissionCreateWindowActions.OpenMissionCreateInfo()
    {
        encyclopediaWindowController.Open();
    }

    /// <summary>
    /// Opens the strategy location represented by a message target.
    /// </summary>
    /// <param name="targetInstanceId">The preferred target instance identifier.</param>
    /// <param name="secondaryTargetInstanceId">The fallback target instance identifier.</param>
    /// <param name="locationInstanceId">The event location instance identifier.</param>
    /// <returns>True when a target location was opened.</returns>
    bool IMessagesWindowActions.OpenMessageTarget(
        string targetInstanceId,
        string secondaryTargetInstanceId,
        string locationInstanceId
    )
    {
        return OpenMessageTarget(targetInstanceId, secondaryTargetInstanceId, locationInstanceId);
    }

    /// <summary>
    /// Aborts the active mission represented by a continuing mission report.
    /// </summary>
    /// <param name="missionInstanceId">The active mission identifier.</param>
    /// <returns>True when the mission was aborted.</returns>
    Task<bool> IMessagesWindowActions.TryAbortMissionAsync(string missionInstanceId)
    {
        return windowCommandController.TryAbortMissionAsync(missionInstanceId);
    }

    /// <summary>
    /// Opens a durable combat report.
    /// </summary>
    /// <param name="report">The durable combat report.</param>
    /// <param name="returnTab">The Messages tab to restore when the report is closed.</param>
    void IMessagesWindowActions.OpenCombatReport(CombatReport report, MessagesTab returnTab)
    {
        battleAlertWindowController.OpenReport(
            report,
            () => messagesWindowController.Open(returnTab)
        );
    }

    /// <summary>
    /// Opens Encyclopedia information for a status target.
    /// </summary>
    /// <param name="target">The status target whose information should open.</param>
    void IStatusWindowActions.OpenStatusInfo(StrategyStatusTarget target)
    {
        OpenEncyclopediaWindow(target);
    }

    /// <summary>
    /// Opens the producing planet's sector and facility window.
    /// </summary>
    /// <param name="producerPlanetId">The producing planet identifier.</param>
    /// <param name="sourceX">The source window's horizontal coordinate.</param>
    /// <param name="sourceY">The source window's vertical coordinate.</param>
    void IStatusWindowActions.OpenStatusManufacturingSource(
        string producerPlanetId,
        int sourceX,
        int sourceY
    )
    {
        GalaxyMapPlanet producer = galaxyMapController.FindPlanet(producerPlanetId);
        if (OpenPlanetWindowAt(producer, PlanetIcon.Facility, sourceX, sourceY) != null)
            dirty = true;
    }

    /// <summary>
    /// Opens the fleet pane for a completed battle's planet.
    /// </summary>
    /// <param name="planet">The battle planet.</param>
    /// <param name="sourceX">The source window's horizontal coordinate.</param>
    /// <param name="sourceY">The source window's vertical coordinate.</param>
    void IBattleAlertWindowActions.OpenBattleResultFleet(Planet planet, int sourceX, int sourceY)
    {
        GalaxyMapPlanet strategyPlanet = galaxyMapController.FindPlanet(planet?.InstanceID);
        if (strategyPlanet == null)
            return;

        OpenPlanetWindowAt(strategyPlanet, PlanetIcon.Fleet, sourceX, sourceY);
        MarkDirty();
    }

    /// <summary>
    /// Opens the sector window for a completed battle.
    /// </summary>
    /// <param name="sector">The battle's planetary sector.</param>
    /// <param name="sourceX">The source window's horizontal coordinate.</param>
    /// <param name="sourceY">The source window's vertical coordinate.</param>
    void IBattleAlertWindowActions.OpenBattleResultSector(
        PlanetSector sector,
        int sourceX,
        int sourceY
    )
    {
        OpenPlanetSectorWindow(sector);
    }

    /// <summary>
    /// Rebuilds the visible strategy snapshot after combat changes game state.
    /// </summary>
    void IBattleAlertWindowActions.RebuildBattleSnapshot()
    {
        RebuildSnapshot();
    }

    /// <summary>
    /// Routes one semantic HUD action to its destination feature or scene.
    /// </summary>
    /// <param name="action">The semantic HUD action.</param>
    private void ExecuteHudAction(StrategyHudAction action)
    {
        switch (action)
        {
            case StrategyHudAction.Options:
                _optionsMenuController.Open();
                break;
            case StrategyHudAction.SystemFinder:
                finderWindowController.Open(FinderMode.Systems);
                break;
            case StrategyHudAction.FleetFinder:
                finderWindowController.Open(FinderMode.Fleets);
                break;
            case StrategyHudAction.TroopFinder:
                finderWindowController.Open(FinderMode.Troops);
                break;
            case StrategyHudAction.PersonnelFinder:
                finderWindowController.Open(FinderMode.Personnel);
                break;
            case StrategyHudAction.Encyclopedia:
                encyclopediaWindowController.Open();
                break;
        }
    }

    /// <summary>
    /// Routes one semantic window-shell action to the owning screen lifecycle.
    /// </summary>
    /// <param name="window">The source strategy window.</param>
    /// <param name="action">The semantic shell action.</param>
    private void ExecuteWindowButton(UIWindow window, int action)
    {
        if (window == null || action == 0)
            return;

        switch (action)
        {
            case StrategyWindowButtonActions.CloseWindow:
            case StrategyDialogButtonActions.Close:
                PlaySectorWindowCloseSound(window);
                if (!battleAlertWindowController.TryCloseWindow(window))
                    CloseWindow(window);
                break;
            case StrategyWindowButtonActions.OpenSector:
                GalaxyMapPlanet planet = GetWindowPlanet(window);
                if (planet != null)
                    OpenPlanetSectorWindow(planet.Sector);
                break;
            case StrategyWindowButtonActions.SwapWindow:
                planetSectorWindowController.Swap(window);
                break;
            case StrategyWindowButtonActions.MinimizeWindow:
                MinimizeWindow(window);
                break;
        }
    }

    /// <summary>
    /// Restores a minimized planet window from one bookmark slot.
    /// </summary>
    /// <param name="index">The zero-based bookmark slot.</param>
    /// <returns>True when a bookmarked window was restored.</returns>
    private bool TryRestoreBookmark(int index)
    {
        if (!bookmarkController.TryTake(index, out BookmarkEntry bookmark))
            return false;

        return OpenPlanetWindowAt(bookmark.Planet, bookmark.Icon, bookmark.X, bookmark.Y, bookmark)
            != null;
    }

    /// <summary>
    /// Replaces one planet feature window with a bookmark entry.
    /// </summary>
    /// <param name="window">The planet feature window to minimize.</param>
    private void MinimizeWindow(UIWindow window)
    {
        GalaxyMapPlanet planet = GetWindowPlanet(window);
        PlanetIcon icon = GetPlanetWindowIcon(window);
        if (planet == null || icon == PlanetIcon.None)
            return;

        if (bookmarkController.TryAdd(icon, window.X, window.Y, planet))
        {
            PlayStrategySfx(
                uiContext
                    ?.GetPlayerFactionTheme()
                    ?.StrategyWindowSounds?.PlanetWindowMinimizeSoundPath
            );
            CloseWindow(window, false);
        }
    }

    /// <summary>
    /// Opens or focuses a planet feature window at a source-space position.
    /// </summary>
    /// <param name="planet">The represented strategy planet.</param>
    /// <param name="icon">The requested feature category.</param>
    /// <param name="sourceX">The source-space horizontal position.</param>
    /// <param name="sourceY">The source-space vertical position.</param>
    /// <returns>The opened or focused window, or null when unsupported.</returns>
    private UIWindow OpenPlanetWindowAt(
        GalaxyMapPlanet planet,
        PlanetIcon icon,
        int sourceX,
        int sourceY
    )
    {
        if (planet?.Planet == null || icon == PlanetIcon.None)
            return null;

        BookmarkEntry bookmark = bookmarkController.Take(planet, icon);
        return OpenPlanetWindowAt(planet, icon, sourceX, sourceY, bookmark);
    }

    /// <summary>
    /// Opens or focuses a planet feature window, optionally restoring a bookmark.
    /// </summary>
    /// <param name="planet">The represented strategy planet.</param>
    /// <param name="icon">The requested feature category.</param>
    /// <param name="sourceX">The source-space horizontal position.</param>
    /// <param name="sourceY">The source-space vertical position.</param>
    /// <param name="bookmark">The restored bookmark, or null for a new request.</param>
    /// <returns>The opened or focused window, or null when unsupported.</returns>
    private UIWindow OpenPlanetWindowAt(
        GalaxyMapPlanet planet,
        PlanetIcon icon,
        int sourceX,
        int sourceY,
        BookmarkEntry bookmark
    )
    {
        if (planet?.Planet == null || icon == PlanetIcon.None)
            return null;

        bool sectorWasOpen = planetSectorWindowController.FindWindow(planet.Sector) != null;
        if (!sectorWasOpen && planetSectorWindowController.TryOpenInAvailableSlot(planet.Sector))
            PlayStrategySfx(StrategyUISoundPaths.SectorWindowOpen);

        int x = bookmark?.X ?? sourceX;
        int y = bookmark?.Y ?? sourceY;
        bool created;
        UIWindow window;
        switch (icon)
        {
            case PlanetIcon.Facility:
                window = facilityWindowController.Open(planet, x, y, out created);
                break;
            case PlanetIcon.Defense:
                window = defenseWindowController.Open(planet, x, y, out created);
                break;
            case PlanetIcon.Fleet:
                window = fleetWindowController.Open(planet, x, y, out created);
                break;
            case PlanetIcon.Mission:
                window = missionsWindowController.Open(planet, x, y, out created);
                break;
            default:
                return null;
        }

        if (created)
            PlayPlanetWindowOpenSound(bookmark != null);

        return window;
    }

    /// <summary>
    /// Opens the most specific strategy location represented by message identifiers.
    /// </summary>
    /// <param name="targetInstanceId">The preferred target identifier.</param>
    /// <param name="secondaryTargetInstanceId">The fallback target identifier.</param>
    /// <param name="locationInstanceId">The event location identifier.</param>
    /// <returns>True when the target sector was resolved.</returns>
    private bool OpenMessageTarget(
        string targetInstanceId,
        string secondaryTargetInstanceId,
        string locationInstanceId
    )
    {
        ISceneNode target = ResolveVisibleMessageTarget(
            targetInstanceId,
            secondaryTargetInstanceId
        );
        GalaxyMapPlanet planet = FindMessageTargetPlanet(target, locationInstanceId);
        GalaxyMapSector sector =
            planet?.Sector
            ?? FindMessageLocationSector(target?.GetInstanceID())
            ?? FindMessageLocationSector(locationInstanceId);
        if (sector == null)
            return false;

        CloseWindow(strategyWindowManager.FindWindow<MessagesWindowView>());
        CloseWindow(strategyWindowManager.FindWindow<EncyclopediaWindowView>());

        Vector2Int source = GetSectorSourcePosition(sector);
        PlanetIcon icon = GetMessageTargetIcon(target);
        if (planet != null && icon != PlanetIcon.None)
        {
            UIWindow targetWindow = OpenPlanetWindowAt(planet, icon, source.x, source.y);
            SelectMessageTarget(targetWindow, target);
        }
        else
            OpenPlanetSectorWindow(sector);

        MarkDirty();
        return true;
    }

    /// <summary>
    /// Resolves a message's preferred target from the current faction-visible snapshot.
    /// </summary>
    /// <param name="targetInstanceId">The preferred target identifier.</param>
    /// <param name="secondaryTargetInstanceId">The fallback target identifier.</param>
    /// <returns>The resolved target, or null when neither identifier resolves.</returns>
    private ISceneNode ResolveVisibleMessageTarget(
        string targetInstanceId,
        string secondaryTargetInstanceId
    )
    {
        return galaxyMapController.FindVisibleNode(targetInstanceId)
            ?? galaxyMapController.FindVisibleNode(secondaryTargetInstanceId);
    }

    /// <summary>
    /// Resolves the visible strategy planet associated with a message target or location.
    /// </summary>
    /// <param name="target">The resolved message target.</param>
    /// <param name="locationInstanceId">The message location identifier.</param>
    /// <returns>The matching visible planet, or null.</returns>
    private GalaxyMapPlanet FindMessageTargetPlanet(ISceneNode target, string locationInstanceId)
    {
        Planet targetPlanet = target as Planet ?? target?.GetParentOfType<Planet>();
        string planetId = targetPlanet?.InstanceID ?? locationInstanceId;
        if (string.IsNullOrEmpty(planetId))
            return null;

        return Sectors
            .SelectMany(sector => sector.Planets)
            .FirstOrDefault(planet => planet?.Planet?.InstanceID == planetId);
    }

    /// <summary>
    /// Maps a message target to the feature window that presents it.
    /// </summary>
    /// <param name="target">The resolved message target.</param>
    /// <returns>The matching feature category, or none.</returns>
    private static PlanetIcon GetMessageTargetIcon(ISceneNode target)
    {
        if (target == null)
            return PlanetIcon.None;
        if (target is Mission || target.GetParentOfType<Mission>() != null)
            return PlanetIcon.Mission;
        if (target is Fleet || target.GetParentOfType<Fleet>() != null)
            return PlanetIcon.Fleet;
        if (target is Building building)
        {
            return
                building.BuildingType is BuildingType.Defense or BuildingType.Weapon
                || building.IsDefenseFacility()
                ? PlanetIcon.Defense
                : PlanetIcon.Facility;
        }

        return target is Officer or SpecialForces or Regiment or Starfighter
            ? PlanetIcon.Defense
            : PlanetIcon.None;
    }

    /// <summary>
    /// Selects a resolved message target inside its destination feature window.
    /// </summary>
    /// <param name="window">The destination feature window.</param>
    /// <param name="target">The target to select.</param>
    private void SelectMessageTarget(UIWindow window, ISceneNode target)
    {
        if (window == null || target == null)
            return;

        if (strategyWindowManager.TryGetWindowView(window, out MissionsWindowView missionsView))
            missionsWindowController.SelectTarget(missionsView, target);
        else if (strategyWindowManager.TryGetWindowView(window, out FleetWindowView fleetView))
            fleetWindowController.SelectTarget(fleetView, target);
        else if (strategyWindowManager.TryGetWindowView(window, out DefenseWindowView defenseView))
            defenseWindowController.SelectTarget(defenseView, target);
        else if (
            target is Building building
            && strategyWindowManager.TryGetWindowView(window, out FacilityWindowView facilityView)
        )
            facilityWindowController.SelectTarget(facilityView, building);
    }

    /// <summary>
    /// Resolves a message location identifier to a visible sector.
    /// </summary>
    /// <param name="locationInstanceId">A sector or planet identifier.</param>
    /// <returns>The matching visible sector, or null.</returns>
    private GalaxyMapSector FindMessageLocationSector(string locationInstanceId)
    {
        if (string.IsNullOrEmpty(locationInstanceId))
            return null;

        return Sectors.FirstOrDefault(sector =>
            string.Equals(
                sector?.PlanetSector?.InstanceID,
                locationInstanceId,
                StringComparison.Ordinal
            )
            || sector?.Planets?.Any(planet =>
                string.Equals(
                    planet?.Planet?.InstanceID,
                    locationInstanceId,
                    StringComparison.Ordinal
                )
            ) == true
        );
    }

    /// <summary>
    /// Opens status for the current semantic selection in a source window.
    /// </summary>
    /// <param name="window">The source feature window.</param>
    /// <returns>True when a valid status target was opened.</returns>
    private bool TryOpenStatusWindow(UIWindow window)
    {
        return TryOpenStatusWindow(GetStatusTarget(window));
    }

    /// <summary>
    /// Opens status for one resolved target.
    /// </summary>
    /// <param name="target">The target to present.</param>
    /// <returns>True when the target initialized a status window.</returns>
    private bool TryOpenStatusWindow(StrategyStatusTarget target)
    {
        return statusWindowController.Open(target);
    }

    /// <summary>
    /// Resolves the status target owned by a feature window's current selection.
    /// </summary>
    /// <param name="window">The source feature window.</param>
    /// <returns>The selected status target, or null.</returns>
    private StrategyStatusTarget GetStatusTarget(UIWindow window)
    {
        if (
            strategyWindowManager.TryGetWindowView(
                window,
                out ConstructionWindowView constructionView
            )
        )
            return constructionWindowController.GetStatusTarget(constructionView);
        if (strategyWindowManager.TryGetWindowView(window, out FacilityWindowView facilityView))
            return facilityWindowController.GetStatusTarget(facilityView);
        if (strategyWindowManager.TryGetWindowView(window, out FleetWindowView _))
            return fleetWindowController.GetStatusTarget(window);
        if (strategyWindowManager.TryGetWindowView(window, out DefenseWindowView _))
            return defenseWindowController.GetStatusTarget(window);
        if (strategyWindowManager.TryGetWindowView(window, out MissionsWindowView missionsView))
            return missionsWindowController.GetStatusTarget(missionsView);
        if (
            strategyWindowManager.TryGetWindowView(
                window,
                out PlanetSectorWindowView planetSectorView
            )
        )
            return planetSectorWindowController.GetStatusTarget(planetSectorView);

        return null;
    }

    /// <summary>
    /// Opens Encyclopedia information for a resolved status target.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    private void OpenEncyclopediaWindow(StrategyStatusTarget target)
    {
        if (target?.ManufacturingType.HasValue == true)
        {
            encyclopediaWindowController.Open();
            return;
        }

        OpenEncyclopediaWindow(target?.Item ?? target?.Planet?.Planet);
    }

    /// <summary>
    /// Opens Encyclopedia information for one scene-graph entry.
    /// </summary>
    /// <param name="target">The entry to display.</param>
    private void OpenEncyclopediaWindow(ISceneNode target)
    {
        encyclopediaWindowController.Open(target);
    }

    /// <summary>
    /// Gets the current semantic selection owned by one strategy window.
    /// </summary>
    /// <param name="window">The source strategy window.</param>
    /// <returns>The selected scene nodes in presentation order.</returns>
    private IReadOnlyList<ISceneNode> GetContextItems(UIWindow window)
    {
        if (strategyWindowManager.TryGetWindowView(window, out FacilityWindowView _))
            return facilityWindowController.GetContextItems(window);
        if (strategyWindowManager.TryGetWindowView(window, out FleetWindowView _))
            return fleetWindowController.GetContextItems(window);
        if (strategyWindowManager.TryGetWindowView(window, out DefenseWindowView _))
            return defenseWindowController.GetContextItems(window);
        if (
            strategyWindowManager.TryGetWindowView(
                window,
                out PlanetSectorWindowView planetSectorView
            )
        )
            return planetSectorWindowController.GetContextItems(planetSectorView);

        return Array.Empty<ISceneNode>();
    }

    /// <summary>
    /// Creates the current drag preview owned by one strategy feature window.
    /// </summary>
    /// <param name="window">The source strategy window.</param>
    /// <param name="sourceX">The pointer's source-space horizontal coordinate.</param>
    /// <param name="sourceY">The pointer's source-space vertical coordinate.</param>
    /// <param name="preview">Receives the drag preview.</param>
    /// <returns>True when the feature supplied a drawable preview.</returns>
    private bool TryGetDragPreview(
        UIWindow window,
        int sourceX,
        int sourceY,
        out DragPreview preview
    )
    {
        preview = null;
        if (strategyWindowManager.TryGetWindowView(window, out FacilityWindowView _))
            return facilityWindowController.TryGetDragPreview(
                window,
                sourceX,
                sourceY,
                out preview
            );
        if (strategyWindowManager.TryGetWindowView(window, out FleetWindowView _))
            return fleetWindowController.TryGetDragPreview(window, sourceX, sourceY, out preview);
        if (strategyWindowManager.TryGetWindowView(window, out DefenseWindowView _))
            return defenseWindowController.TryGetDragPreview(window, sourceX, sourceY, out preview);
        if (
            strategyWindowManager.TryGetWindowView(
                window,
                out PlanetSectorWindowView planetSectorView
            )
        )
        {
            return planetSectorWindowController.TryGetDragPreview(
                planetSectorView,
                sourceX,
                sourceY,
                out preview
            );
        }

        return false;
    }

    /// <summary>
    /// Completes active targeting with the exact item under a feature-window pointer.
    /// </summary>
    /// <param name="window">The candidate target window.</param>
    /// <param name="eventData">The pointer event used to resolve an exact window item.</param>
    /// <returns>True when the window completed targeting.</returns>
    private bool TrySelectWindowTarget(UIWindow window, PointerEventData eventData)
    {
        if (targetingController?.IsTargeting != true)
            return false;

        if (strategyWindowManager.TryGetWindowView(window, out FleetWindowView fleetView))
            return fleetWindowController.TrySelectTarget(fleetView, eventData);

        GalaxyMapPlanet planet = GetWindowPlanet(window);
        return planet?.Planet != null
            && targetingController.TrySelectTarget(
                new StrategyMissionTarget(planet, planet.Planet)
            );
    }

    /// <summary>
    /// Clears feature-owned selection state after a mutation.
    /// </summary>
    /// <param name="window">The source feature window.</param>
    private void ClearWindowSelection(UIWindow window)
    {
        if (strategyWindowManager.TryGetWindowView(window, out FacilityWindowView facilityView))
        {
            facilityWindowController.ClearSelection(facilityView);
            return;
        }
        if (strategyWindowManager.TryGetWindowView(window, out FleetWindowView _))
        {
            fleetWindowController.ClearSelection(window);
            return;
        }
        if (strategyWindowManager.TryGetWindowView(window, out DefenseWindowView _))
        {
            defenseWindowController.ClearSelection(window);
            return;
        }
        if (
            strategyWindowManager.TryGetWindowView(
                window,
                out PlanetSectorWindowView planetSectorView
            )
        )
            planetSectorWindowController.ClearSelection(planetSectorView);
    }

    /// <summary>
    /// Maps a registered planet feature window to its category icon.
    /// </summary>
    /// <param name="window">The feature window to inspect.</param>
    /// <returns>The matching icon category, or none.</returns>
    private PlanetIcon GetPlanetWindowIcon(UIWindow window)
    {
        if (strategyWindowManager.TryGetWindowView(window, out FacilityWindowView _))
            return PlanetIcon.Facility;
        if (strategyWindowManager.TryGetWindowView(window, out FleetWindowView _))
            return PlanetIcon.Fleet;
        if (strategyWindowManager.TryGetWindowView(window, out DefenseWindowView _))
            return PlanetIcon.Defense;
        if (strategyWindowManager.TryGetWindowView(window, out MissionsWindowView _))
            return PlanetIcon.Mission;

        return PlanetIcon.None;
    }

    /// <summary>
    /// Gets the strategy planet represented by a planet-backed feature window.
    /// </summary>
    /// <param name="window">The feature window to inspect.</param>
    /// <returns>The represented planet, or null.</returns>
    private GalaxyMapPlanet GetWindowPlanet(UIWindow window)
    {
        if (
            strategyWindowManager.TryGetWindowView(
                window,
                out ConstructionWindowView constructionView
            )
        )
            return constructionWindowController.GetPlanet(constructionView);
        if (strategyWindowManager.TryGetWindowView(window, out FacilityWindowView facilityView))
            return facilityWindowController.GetPlanet(facilityView);
        if (strategyWindowManager.TryGetWindowView(window, out FleetWindowView fleetView))
            return fleetWindowController.GetPlanet(fleetView);
        if (strategyWindowManager.TryGetWindowView(window, out DefenseWindowView defenseView))
            return defenseWindowController.GetPlanet(defenseView);
        if (strategyWindowManager.TryGetWindowView(window, out MissionsWindowView missionsView))
            return missionsWindowController.GetPlanet(missionsView);

        return null;
    }

    /// <summary>
    /// Refreshes only the producing planet's open manufacturing presentation.
    /// </summary>
    /// <param name="producer">The planet whose manufacturing queue advanced.</param>
    private void HandleManufacturingProgress(Planet producer)
    {
        facilityWindowController.RenderManufacturingProgress(producer);
    }

    /// <summary>
    /// Refreshes the battle prompt and its artwork check for a new encounter.
    /// </summary>
    private void HandleCombatDecisionRequired()
    {
        tacticalArtworkRoster = null;
        RefreshStrategyState();
    }

    /// <summary>
    /// Rebuilds authoritative strategy state and invalidates presentation.
    /// </summary>
    private void RefreshStrategyState()
    {
        RebuildSnapshot();
        MarkDirty();
    }

    /// <summary>
    /// Copies a nullable scene-node collection while preserving source order.
    /// </summary>
    /// <param name="items">The source collection.</param>
    /// <returns>A non-null mutable list.</returns>
    private static List<ISceneNode> CopySceneNodes(IReadOnlyList<ISceneNode> items)
    {
        return items?.ToList() ?? new List<ISceneNode>();
    }

    /// <summary>
    /// Plays the configured close sound for a sector window.
    /// </summary>
    /// <param name="window">The closing window.</param>
    private void PlaySectorWindowCloseSound(UIWindow window)
    {
        if (strategyWindowManager.TryGetWindowView(window, out PlanetSectorWindowView _))
            PlayStrategySfx(StrategyUISoundPaths.SectorWindowClose);
    }

    /// <summary>
    /// Opens or focuses the window for a planet sector.
    /// </summary>
    /// <param name="planetSector">The planet sector to display.</param>
    /// <returns>True when the sector was opened or focused.</returns>
    private bool OpenPlanetSectorWindow(PlanetSector planetSector)
    {
        GalaxyMapSector sector = galaxyMapController.FindSector(planetSector?.InstanceID);
        return OpenPlanetSectorWindow(sector);
    }

    /// <summary>
    /// Opens or focuses one sector window and plays its authored creation sound.
    /// </summary>
    /// <param name="sector">The strategy sector to display.</param>
    /// <returns>True when the sector was opened or focused.</returns>
    private bool OpenPlanetSectorWindow(GalaxyMapSector sector)
    {
        if (sector == null)
            return false;

        if (planetSectorWindowController.Open(sector))
        {
            PlayStrategySfx(StrategyUISoundPaths.SectorWindowOpen);
            return true;
        }

        UIWindow window = planetSectorWindowController.FindWindow(sector);
        if (window == null)
            return false;

        strategyWindowManager.Focus(window);
        return true;
    }

    /// <summary>
    /// Plays the configured open or bookmark-expansion sound for a planet feature window.
    /// </summary>
    /// <param name="restored">Whether the window was restored from a bookmark.</param>
    private void PlayPlanetWindowOpenSound(bool restored)
    {
        StrategyWindowSoundTheme sounds = uiContext?.GetPlayerFactionTheme()?.StrategyWindowSounds;
        if (restored)
        {
            PlayStrategySfx(sounds?.PlanetWindowExpandSoundPath);
            return;
        }

        PlayStrategySfx(sounds?.PlanetWindowOpenSoundPath);
    }

    /// <summary>
    /// Plays one non-empty strategy sound-effect path.
    /// </summary>
    /// <param name="path">The resource path to play.</param>
    private static void PlayStrategySfx(string path)
    {
        if (!string.IsNullOrEmpty(path))
            PlaySfx(path);
    }

    /// <summary>
    /// Opens the galactic-information selector after cancelling competing interactions.
    /// </summary>
    private void OpenGalacticInformationDisplay()
    {
        targetingController?.Cancel();
        contextMenuController?.Cancel();
        strategyContextMenu?.Reset();
        EnsureGalacticInformationDisplay();
        galacticInformationDisplayController?.Show();
    }

    /// <summary>
    /// Creates and binds the selector hierarchy when the player first opens it.
    /// </summary>
    private void EnsureGalacticInformationDisplay()
    {
        if (galacticInformationDisplay != null)
            return;

        galacticInformationDisplay = Instantiate(
            galacticInformationDisplayPrefab,
            transform,
            false
        );
        galacticInformationDisplay.name = galacticInformationDisplayPrefab.name;
        ContentBindings.Apply(
            galacticInformationDisplay.gameObject,
            _appBootstrap.GetContentAssets(),
            strategyWindowManager.FactionLayers
        );
        galacticInformationDisplayController.BindDisplayView(galacticInformationDisplay);
    }

    /// <summary>
    /// Cancels active targeting requested by the strategy overlay.
    /// </summary>
    private void HandleTargetingCancelRequested()
    {
        inputController?.CancelTargeting();
    }

    /// <summary>
    /// Closes a registered strategy window and plays its configured collapse sound.
    /// </summary>
    /// <param name="window">The registered window to close.</param>
    private void CloseWindow(UIWindow window)
    {
        CloseWindow(window, true);
    }

    /// <summary>
    /// Closes a registered strategy window and releases its transient interaction state.
    /// </summary>
    /// <param name="window">The registered window to close.</param>
    /// <param name="playPlanetWindowSound">Whether to play the planet-window collapse sound.</param>
    private void CloseWindow(UIWindow window, bool playPlanetWindowSound)
    {
        if (window == null || strategyWindowManager.GetWindowByID(window.Id) != window)
            return;

        bool resumeMusic = strategyWindowManager.TryGetWindowView(
            window,
            out BattleAlertWindowView _
        );
        ClearClosingWindowState(window);
        if (playPlanetWindowSound && IsPlanetWindow(window))
        {
            PlaySfx(
                uiContext
                    ?.GetPlayerFactionTheme()
                    ?.StrategyWindowSounds?.PlanetWindowCollapseSoundPath
            );
        }

        strategyWindowManager.DestroyWindow(window);
        if (resumeMusic)
            ResumeMusic();

        MarkDirty();
    }

    /// <summary>
    /// Reports whether a registered shell hosts a planet feature window.
    /// </summary>
    /// <param name="window">The registered window to inspect.</param>
    /// <returns>True when the shell hosts a planet feature view.</returns>
    private bool IsPlanetWindow(UIWindow window)
    {
        return strategyWindowManager.TryGetWindowView(window, out FacilityWindowView _)
            || strategyWindowManager.TryGetWindowView(window, out FleetWindowView _)
            || strategyWindowManager.TryGetWindowView(window, out DefenseWindowView _)
            || strategyWindowManager.TryGetWindowView(window, out MissionsWindowView _);
    }

    /// <summary>
    /// Clears transient input, drag, targeting, and menu state owned by a closing window.
    /// </summary>
    /// <param name="window">The closing strategy window.</param>
    private void ClearClosingWindowState(UIWindow window)
    {
        inputController?.ClearWindow(window);
        strategyDragController?.ClearWindow(window);

        if (targetingController?.IsTargeting == true)
            targetingController.Cancel();

        if (
            contextMenuController?.ActiveRequest?.Source is IStrategyContextMenuSource source
            && source.Window == window
        )
            contextMenuController.Cancel();

        if (strategyContextMenu != null && strategyContextMenu.Window == window)
            strategyContextMenu.Reset();
    }

    /// <summary>
    /// Resolves the galaxy-map mission target beneath a drag pointer.
    /// </summary>
    /// <param name="eventData">The current drag pointer event.</param>
    /// <returns>The resolved mission target, or null when no planet is hit.</returns>
    private StrategyMissionTarget GetGalaxyMapDropTarget(PointerEventData eventData)
    {
        return
            galaxyMapController != null
            && galaxyMapController.TryGetMissionTarget(eventData, out StrategyMissionTarget target)
            ? target
            : null;
    }

    /// <summary>
    /// Opens the strategy destination represented by one Finder result.
    /// </summary>
    /// <param name="mode">The requesting Finder category.</param>
    /// <param name="row">The selected Finder result.</param>
    /// <returns>True when the Finder window may close.</returns>
    private bool OpenFinderTarget(FinderMode mode, FinderWindowRow row)
    {
        if (row?.Planet == null)
            return false;

        if (mode == FinderMode.Systems)
            return OpenPlanetSectorWindow(row.Planet.Sector);

        Vector2Int position = GetSectorSourcePosition(row.Planet.Sector);
        UIWindow window = OpenPlanetWindowAt(row.Planet, row.TargetIcon, position.x, position.y);
        switch (row.TargetIcon)
        {
            case PlanetIcon.Fleet:
                if (strategyWindowManager.TryGetWindowView(window, out FleetWindowView fleetView))
                    fleetWindowController.SelectFinderTarget(fleetView, row);
                return true;
            case PlanetIcon.Mission:
                if (
                    strategyWindowManager.TryGetWindowView(
                        window,
                        out MissionsWindowView missionsView
                    )
                )
                    missionsWindowController.SelectFinderTarget(missionsView, row);
                return true;
            case PlanetIcon.Defense:
                if (
                    !strategyWindowManager.TryGetWindowView(
                        window,
                        out DefenseWindowView defenseView
                    )
                )
                    return false;

                if (mode == FinderMode.Troops)
                    defenseWindowController.SelectFinderTab(
                        defenseView,
                        DefenseWindowTab.Regiments
                    );
                else if (mode == FinderMode.Personnel)
                    defenseWindowController.SelectFinderTab(
                        defenseView,
                        DefenseWindowTab.Personnel
                    );
                return true;
            default:
                return true;
        }
    }

    /// <summary>
    /// Opens the location or manufacturing window represented by an idle-bar entry.
    /// </summary>
    /// <param name="target">The selected strategy entity.</param>
    void IIdleBarActions.OpenIdleBarTarget(ISceneNode target)
    {
        Planet planet = target as Planet ?? target?.GetParentOfType<Planet>();
        GalaxyMapPlanet strategyPlanet = galaxyMapController.FindPlanet(planet?.InstanceID);
        if (target == null || strategyPlanet == null)
            return;

        Vector2Int position = GetSectorSourcePosition(strategyPlanet.Sector);
        PlanetIcon icon = target is Planet ? PlanetIcon.Facility : GetMessageTargetIcon(target);
        UIWindow window = OpenPlanetWindowAt(strategyPlanet, icon, position.x, position.y);
        SelectMessageTarget(window, target);

        MarkDirty();
    }

    /// <summary>
    /// Opens the normal entity context menu for an idle-bar entry.
    /// </summary>
    /// <param name="target">The context-clicked strategy entity.</param>
    /// <param name="eventData">The source pointer event.</param>
    /// <returns>The result of open idle bar context menu.</returns>
    ContextMenuRequest IIdleBarActions.OpenIdleBarContextMenu(
        ISceneNode target,
        PointerEventData eventData
    )
    {
        Planet planet = target as Planet ?? target?.GetParentOfType<Planet>();
        GalaxyMapPlanet strategyPlanet = galaxyMapController.FindPlanet(planet?.InstanceID);
        if (
            target == null
            || strategyPlanet == null
            || !TryGetSourcePosition(
                eventData,
                eventData?.position ?? Vector2.zero,
                out int sourceX,
                out int sourceY
            )
        )
            return null;

        ContextMenuRequest request;
        int width;
        if (target is Officer or SpecialForces)
        {
            request = defenseWindowController.CreateContextMenuForItem(
                strategyPlanet,
                target,
                sourceX,
                sourceY
            );
            width = strategyContextMenu.Layout.DefenseMenuWidth;
        }
        else if (target is Fleet fleet)
        {
            request = fleetWindowController.CreateContextMenuForFleet(
                strategyPlanet,
                fleet,
                sourceX,
                sourceY
            );
            width = FleetWindowController.GetContextMenuWidth(
                request.Commands,
                strategyContextMenu.Layout
            );
        }
        else if (target is Planet)
        {
            request = planetSectorWindowController.CreatePlanetContextMenu(
                strategyPlanet,
                sourceX,
                sourceY
            );
            width = strategyContextMenu.Layout.PlanetSectorMenuWidth;
        }
        else
        {
            return null;
        }

        galacticInformationDisplayController?.Hide();
        targetingController?.Cancel();
        strategyContextMenuRouter.OpenRuntimeContextMenu(request, sourceX, sourceY, width);
        dirty = true;
        return request;
    }

    /// <summary>
    /// Requests a strategy render after idle-bar state changes.
    /// </summary>
    void IIdleBarActions.RequestIdleBarRender()
    {
        dirty = true;
    }

    /// <summary>
    /// Temporarily emphasizes the hovered idle entity's location on the galaxy map.
    /// </summary>
    /// <param name="target">The hovered entity, or null to restore the selected display.</param>
    void IIdleBarActions.SetIdleBarLocationHighlight(ISceneNode target)
    {
        Planet planet = target as Planet ?? target?.GetParentOfType<Planet>();
        galaxyMapController.SetSpotlightPlanet(planet?.InstanceID);
    }

    /// <summary>
    /// Begins a shared strategy drag directly from one movable idle-bar entity.
    /// </summary>
    /// <param name="target">The pressed idle entity.</param>
    /// <param name="preview">The compact entity drag preview.</param>
    /// <param name="eventData">The source pointer event.</param>
    /// <returns>True when the drag candidate was accepted.</returns>
    bool IIdleBarActions.TryStartIdleBarItemDrag(
        ISceneNode target,
        DragPreview preview,
        PointerEventData eventData
    )
    {
        IReadOnlyList<ISceneNode> items = new[] { target };
        if (
            targetingController.IsTargeting
            || !StrategyContextMenuAvailability.CanMoveItems(items, PlayerFactionId)
            || !TryGetSourcePosition(
                eventData,
                eventData?.position ?? Vector2.zero,
                out int x,
                out int y
            )
        )
            return false;

        return strategyDragController.TryStartItemCandidate(target, preview, eventData, x, y);
    }

    /// <summary>
    /// Advances a shared strategy drag started from the idle bar.
    /// </summary>
    /// <param name="eventData">The source pointer event.</param>
    void IIdleBarActions.MoveIdleBarItemDrag(PointerEventData eventData)
    {
        if (strategyDragController.HasDirectItemInteraction)
            inputController.OnDrag(eventData);
    }

    /// <summary>
    /// Completes a shared strategy drag started from the idle bar.
    /// </summary>
    /// <param name="eventData">The source pointer event.</param>
    void IIdleBarActions.EndIdleBarItemDrag(PointerEventData eventData)
    {
        if (strategyDragController.HasDirectItemInteraction)
            inputController.OnPointerUp(eventData);
    }

    /// <summary>
    /// Cancels shared drag or targeting state owned directly by the idle bar.
    /// </summary>
    void IIdleBarActions.CancelIdleBarItemDrag()
    {
        if (strategyDragController?.TryCancelDirectItemInteraction() != true)
            return;

        RenderOverlay();
        MarkDirty();
    }

    /// <summary>
    /// Resolves a visible sector's source-space map position.
    /// </summary>
    /// <param name="sector">The visible sector.</param>
    /// <returns>The sector's source-space position, or zero when unavailable.</returns>
    private Vector2Int GetSectorSourcePosition(GalaxyMapSector sector)
    {
        return galaxyMapController != null && sector?.PlanetSector != null
            ? galaxyMapController.GetSectorSourcePosition(sector)
            : Vector2Int.zero;
    }

    /// <summary>
    /// Invalidates the strategy presentation for the next update.
    /// </summary>
    private void MarkDirty()
    {
        dirty = true;
    }

    /// <summary>
    /// Adds the strategy key binding listeners.
    /// </summary>
    /// <param name="input">The input manager for this game session.</param>
    /// <param name="app">The global shortcut controller for this session.</param>
    private void WireStrategyInputActions(InputManager input, AppInputController app)
    {
        _appInputController = app;
        if (_appInputController != null)
        {
            _appInputController.OptionsMenuRequested += HandleToggleOptions;
            _appInputController.IsKeyReserved = IsKeyReserved;
        }
        if (input == null)
            return;
        _strategyInput = input;
        var strategy = input.Actions.Strategy;
        input.ShortcutInput += HandleStrategyShortcut;
        InputSystem.onAfterUpdate += CaptureWindowSubmit;
        strategy.Enable();

        for (int slot = 0; slot < 12; slot++)
        {
            int index = slot;
            _boundInputActions.Add(
                strategy.Get().FindAction($"BookmarkSlot{slot + 1}", true),
                () => HandleBookmarkRequested(index)
            );
        }

        _boundInputActions.Add(
            strategy.OpenSystemFinder,
            () => finderWindowController.Open(FinderMode.Systems)
        );
        _boundInputActions.Add(
            strategy.OpenFleetFinder,
            () => finderWindowController.Open(FinderMode.Fleets)
        );
        _boundInputActions.Add(
            strategy.OpenPersonnelFinder,
            () => finderWindowController.Open(FinderMode.Personnel)
        );
        _boundInputActions.Add(
            strategy.OpenPlanetFinder,
            () => finderWindowController.Open(FinderMode.Troops)
        );
        _boundInputActions.Add(
            strategy.OpenEncyclopedia,
            () => encyclopediaWindowController.Open()
        );
        _boundInputActions.Add(
            strategy.OpenAllMessages,
            () => messagesWindowController.Open(MessagesTab.All)
        );
        _boundInputActions.Add(
            strategy.OpenMissionSetup,
            () => inputController.TryExecuteContextShortcut(StrategyMenuAction.CreateMission)
        );
        _boundInputActions.Add(
            strategy.IssueMoveOrder,
            () => inputController.TryExecuteContextShortcut(StrategyMenuAction.Move)
        );
        _boundInputActions.Add(
            strategy.ConfirmMoveOrder,
            () => inputController.TryExecuteContextShortcut(StrategyMenuAction.MoveConfirm)
        );
        _boundInputActions.Add(
            strategy.DestroySelectedUnits,
            () => inputController.TryExecuteContextShortcut(StrategyMenuAction.Scrap)
        );
        _boundInputActions.Add(strategy.PauseGame, HandlePauseShortcut);
        _boundInputActions.Add(
            strategy.QuitGame,
            () =>
            {
                if (!strategyWindowManager.HasModalWindow())
                    _optionsMenuController.RequestQuit();
            }
        );
        _boundInputActions.Add(strategy.NextWindow, () => CycleWindow(true));
        _boundInputActions.Add(strategy.PreviousWindow, () => CycleWindow(false));
        _boundInputActions.Add(strategy.ReturnToIndex, ReturnToIndex);
        _boundInputActions.Add(strategy.ShowUnitStatus, ShowSelectedUnitStatus);
        _boundInputActions.Add(strategy.OpenChat, () => chatRequested = true);
        BindAdvisorShortcut(strategy.AdvisorBuildShips, StrategyMenuAction.AdvisorBuildShips);
        BindAdvisorShortcut(strategy.AdvisorBuildTroops, StrategyMenuAction.AdvisorBuildTroops);
        BindAdvisorShortcut(
            strategy.AdvisorBuildFacilities,
            StrategyMenuAction.AdvisorBuildFacilities
        );
        BindAdvisorShortcut(strategy.GalaxyOverview, StrategyMenuAction.AdvisorGalaxyOverview);
        BindAdvisorShortcut(strategy.ManageGarrisons, StrategyMenuAction.AdvisorManageGarrisons);
        BindAdvisorShortcut(strategy.ManageProduction, StrategyMenuAction.AdvisorManageProduction);
        BindAdvisorShortcut(
            strategy.TranslateCounterpart,
            StrategyMenuAction.AdvisorTranslateCounterpart
        );
        BindAdvisorShortcut(strategy.AgentAdvice, StrategyMenuAction.AdvisorAgentAdvice);
        BindAdvisorShortcut(strategy.Objectives, StrategyMenuAction.AdvisorObjectives);
        _boundInputActions.Add(strategy.DecreaseGameSpeed, () => StepGameSpeed(false));
        _boundInputActions.Add(strategy.IncreaseGameSpeed, () => StepGameSpeed(true));
        _boundInputActions.Add(strategy.CloseAllWindows, CloseAllWindows);

        BindGalacticInformationAction(
            strategy.ShowPopularSupport,
            GalacticInformationFilterMode.PopularSupport
        );
        BindGalacticInformationAction(
            strategy.ShowUprisings,
            GalacticInformationFilterMode.Uprisings
        );
        BindGalacticInformationAction(
            strategy.ShowIdleFleets,
            GalacticInformationFilterMode.IdleFleets
        );
        BindGalacticInformationAction(
            strategy.ShowFleetsEnroute,
            GalacticInformationFilterMode.FleetsEnroute
        );
        BindGalacticInformationAction(
            strategy.ShowIdlePersonnel,
            GalacticInformationFilterMode.IdlePersonnel
        );
        BindGalacticInformationAction(
            strategy.ShowActivePersonnel,
            GalacticInformationFilterMode.ActivePersonnel
        );
        BindGalacticInformationAction(
            strategy.ShowAvailableEnergy,
            GalacticInformationFilterMode.AvailableEnergy
        );
        BindGalacticInformationAction(
            strategy.ShowAvailableRawMaterial,
            GalacticInformationFilterMode.AvailableRawMaterial
        );
        BindGalacticInformationAction(strategy.ShowMines, GalacticInformationFilterMode.Mines);
        BindGalacticInformationAction(
            strategy.ShowRefineries,
            GalacticInformationFilterMode.Refineries
        );
        BindGalacticInformationAction(
            strategy.ShowShipyards,
            GalacticInformationFilterMode.Shipyards
        );
        BindGalacticInformationAction(
            strategy.ShowTrainingFacilities,
            GalacticInformationFilterMode.TrainingFacilities
        );
        BindGalacticInformationAction(
            strategy.ShowConstructionYards,
            GalacticInformationFilterMode.ConstructionYards
        );
        BindGalacticInformationAction(
            strategy.ShowIdleShipyards,
            GalacticInformationFilterMode.IdleShipyards
        );
        BindGalacticInformationAction(
            strategy.ShowIdleTrainingFacilities,
            GalacticInformationFilterMode.IdleTrainingFacilities
        );
        BindGalacticInformationAction(
            strategy.ShowIdleConstructionYards,
            GalacticInformationFilterMode.IdleConstructionYards
        );
        BindGalacticInformationAction(
            strategy.ShowTroopers,
            GalacticInformationFilterMode.Troopers
        );
        BindGalacticInformationAction(
            strategy.ShowFighterSquadrons,
            GalacticInformationFilterMode.FighterSquadrons
        );
        BindGalacticInformationAction(
            strategy.ShowUnitShieldGenerators,
            GalacticInformationFilterMode.UnitShieldGenerators
        );
        BindGalacticInformationAction(
            strategy.ShowPlanetaryShieldGenerators,
            GalacticInformationFilterMode.PlanetaryShieldGenerators
        );
        BindGalacticInformationAction(
            strategy.ShowPlanetaryDefenseBatteries,
            GalacticInformationFilterMode.PlanetaryDefenseBatteries
        );
    }

    /// <summary>
    /// Applies the information filter selected by a keyboard shortcut.
    /// </summary>
    /// <param name="action">The shortcut for the filter.</param>
    /// <param name="mode">The information to display.</param>
    private void BindGalacticInformationAction(
        InputAction action,
        GalacticInformationFilterMode mode
    )
    {
        _boundInputActions.Add(
            action,
            () => galacticInformationDisplayController?.SelectFilterFromShortcut(mode)
        );
    }

    /// <summary>
    /// Reserves Enter before the event system can also click the selected button.
    /// Read the window keys after action processing because a rebound modifier
    /// chord can suppress the simpler Confirm action even when the window owns it.
    /// </summary>
    private void CaptureWindowSubmit()
    {
        if (
            tacticalCombatController != null
            || tacticalCombatStarting
            || _strategyInput == null
            || !_strategyInput.TryGetActions(out var actions)
            || !actions.Strategy.enabled
        )
            return;

        foreach (InputControl control in actions.Window.Confirm.controls)
        {
            if (
                control is KeyControl key
                && UIInputFocus.WasPressed(key)
                && CanUseStrategyShortcuts
                && OwnsSubmit
            )
            {
                UIInputFocus.ConsumeShortcut(key);
                submitRequested = true;
            }
        }
    }

    /// <summary>
    /// Keeps a key consumed by the active window from triggering a second shortcut.
    /// </summary>
    /// <param name="key">The pressed key.</param>
    /// <returns>Whether the key belongs to the current interaction.</returns>
    private bool IsKeyReserved(Key key)
    {
        if (tacticalCombatController != null || tacticalCombatStarting)
            return false;
        if (key is Key.Enter or Key.NumpadEnter)
        {
            if (OwnsSubmit)
                return true;

            // Let the event system submit a focused row without also running a
            // shortcut bound to the same Enter key.
            UIWindow active = strategyWindowManager?.ActiveWindow;
            GameObject selected = EventSystem.current?.currentSelectedGameObject;
            return active
                && selected
                && selected.activeInHierarchy
                && selected.transform.IsChildOf(active.transform)
                && selected.TryGetComponent<SelectableListRowView>(out _);
        }
        if (key is >= Key.F1 and <= Key.F7)
            return strategyWindowManager?.HasModalWindow() == true;
        return strategyWindowManager?.ActiveWindow?.Content switch
        {
            MessagesWindowView messages => messages.OwnsShortcut(key),
            EncyclopediaWindowView encyclopedia => encyclopedia.OwnsShortcut(key),
            _ => false,
        };
    }

    /// <summary>
    /// Executes a strategy command while this screen owns the pressed shortcut.
    /// </summary>
    /// <param name="action">The shortcut that was pressed.</param>
    /// <param name="control">The button or wheel direction that triggered it.</param>
    /// <param name="complete">Whether this input has reached a full press or wheel step.</param>
    private void HandleStrategyShortcut(InputAction action, InputControl control, bool complete)
    {
        var strategy = _strategyInput.Actions.Strategy;
        if (
            action.actionMap != strategy.Get()
            || !CanUseStrategyShortcuts
            || action == strategy.OpenChat
                && (!ChatAvailable || strategyWindowManager.HasModalWindow())
        )
            return;

        bool windowCommand = !_boundInputActions.TryGetValue(action, out Action command);
        if (windowCommand)
            command = GetWindowShortcut(action);
        if (command == null)
            return;

        // A window owns its arrow keys. Its own navigation bindings take precedence
        // over its built-in arrow handling, while unrelated shortcuts stay blocked.
        bool windowArrow =
            windowCommand
            && control
                is KeyControl
                {
                    keyCode: Key.UpArrow or Key.DownArrow or Key.LeftArrow or Key.RightArrow
                };
        if (!windowArrow && _appInputController?.IsShortcutReserved(action, control) == true)
            return;

        UIInputFocus.ConsumeShortcut(control);
        if (complete)
            command();
    }

    /// <summary>
    /// Resolves navigation only in the foreground window. Other windows retain
    /// their normal arrow keys and scrolling, even for a partial wheel step.
    /// </summary>
    /// <param name="action">The pressed strategy action.</param>
    /// <returns>The active window's command, or null to leave the input to Unity.</returns>
    private Action GetWindowShortcut(InputAction action)
    {
        UIWindow window = strategyWindowManager?.ActiveWindow;
        if (window == null || !strategyWindowManager.CanInteractWithWindow(window))
            return null;

        var strategy = _strategyInput.Actions.Strategy;
        bool forward = action == strategy.NextTab;
        if (forward || action == strategy.PreviousTab)
            return window.Content switch
            {
                FinderWindowView finder => () => finderWindowController.ChangeTab(finder, forward),
                MessagesWindowView messages => () =>
                    messagesWindowController.ChangeTab(messages, forward),
                EncyclopediaWindowView encyclopedia => () =>
                    encyclopediaWindowController.ChangeTab(encyclopedia, forward),
                FacilityWindowView facility => () =>
                    facilityWindowController.ChangeTab(facility, forward),
                MissionCreateWindowView mission => () =>
                    missionCreateWindowController.ChangeTab(mission),
                _ => null,
            };

        ListNavigation? movement = action.name switch
        {
            nameof(strategy.NavigateUp) => ListNavigation.Up,
            nameof(strategy.NavigateDown) => ListNavigation.Down,
            nameof(strategy.ScrollPageUp) => ListNavigation.PageUp,
            nameof(strategy.ScrollPageDown) => ListNavigation.PageDown,
            nameof(strategy.SelectFirstRow) => ListNavigation.First,
            nameof(strategy.SelectLastRow) => ListNavigation.Last,
            _ => null,
        };
        if (movement is ListNavigation direction)
        {
            bool singleRow = direction is ListNavigation.Up or ListNavigation.Down;
            return window.Content switch
            {
                FinderWindowView finder => () => finder.NavigateRows(direction),
                MessagesWindowView messages
                    when singleRow || !messagesWindowController.IsDetailVisible(messages) => () =>
                    messages.NavigateRows(direction),
                EncyclopediaWindowView encyclopedia
                    when singleRow || !encyclopediaWindowController.GetState(encyclopedia).Panel =>
                    () => encyclopedia.NavigateRows(direction),
                FacilityWindowView facility
                    when singleRow && facilityWindowController.IsManufacturingOverview(facility) =>
                    () =>
                        facilityWindowController.NavigateManufacturing(
                            facility,
                            direction == ListNavigation.Down
                        ),
                _ when direction is ListNavigation.PageUp or ListNavigation.PageDown => () =>
                    strategyWindowManager.ScrollPage(direction == ListNavigation.PageDown),
                _ => null,
            };
        }

        bool increase = action == strategy.IncreaseBuildQuantity;
        if (
            (increase || action == strategy.DecreaseBuildQuantity)
            && window.Content is ConstructionWindowView construction
        )
            return () => constructionWindowController.StepQuantity(construction, increase);
        return null;
    }

    /// <summary>
    /// Uses the active selection only. A pointer target belongs to its double-click or menu.
    /// </summary>
    private void ShowSelectedUnitStatus()
    {
        UIWindow window = strategyWindowManager.LastInteractedWindow;
        if (!strategyWindowManager.CanInteractWithWindow(window) || targetingController.IsTargeting)
            return;

        if (strategyWindowManager.TryGetWindowView(window, out FacilityWindowView facility))
        {
            if (strategyContextMenuRouter.DismissMenuForShortcut(window))
                TryOpenStatusWindow(facilityWindowController.GetSelectedStatusTarget(facility));
            return;
        }

        inputController.TryExecuteContextShortcut(StrategyMenuAction.Status);
    }

    /// <summary>
    /// Changes focus without moving an active order, drag or popup into another window.
    /// </summary>
    /// <param name="forward">Whether to select the next window.</param>
    private void CycleWindow(bool forward)
    {
        if (targetingController.IsTargeting || strategyDragController.HasDirectItemInteraction)
            return;
        contextMenuController.Cancel();
        strategyWindowManager.CycleFocus(forward);
    }

    /// <summary>
    /// Returns only the foreground report or encyclopedia to its list.
    /// </summary>
    private void ReturnToIndex()
    {
        UIWindow window = strategyWindowManager.ActiveWindow;
        if (!strategyWindowManager.CanInteractWithWindow(window))
            return;
        if (strategyWindowManager.TryGetWindowView(window, out MessagesWindowView messages))
            messagesWindowController.HandleIndexRequested(messages);
        else if (
            strategyWindowManager.TryGetWindowView(window, out EncyclopediaWindowView encyclopedia)
        )
            encyclopediaWindowController.ShowIndex(encyclopedia);
    }

    /// <summary>
    /// Allows advisor shortcuts only while the player is free to begin a new command.
    /// </summary>
    /// <param name="shortcut">The advisor shortcut.</param>
    /// <param name="action">The corresponding menu action.</param>
    private void BindAdvisorShortcut(InputAction shortcut, StrategyMenuAction action)
    {
        _boundInputActions.Add(
            shortcut,
            () =>
            {
                if (
                    targetingController.IsTargeting
                    || strategyDragController?.HasDirectItemInteraction == true
                    || strategyWindowManager.HasModalWindow()
                )
                    return;
                strategyHudController.ExecuteAdvisorShortcut(action);
            }
        );
    }

    /// <summary>
    /// The original shortcut waits for the player to continue. Rebellion 2 toggles the clock.
    /// </summary>
    private void HandlePauseShortcut()
    {
        if (!UsesOriginalControls)
        {
            gameManager?.TogglePause();
            return;
        }

        TickSpeed speed = gameManager.GetPlayerRequestedGameSpeed();
        if (speed == TickSpeed.Paused || strategyWindowManager.HasModalWindow())
            return;

        GameRoot pausedGame = session.Game;
        ActionDialogView template = strategyWindowLayerView.ActionDialogPrefab;
        Vector2Int position = windowPlacementController.GetCenteredWindowPosition(template);
        pauseWindow = strategyWindowManager.CreateWindow(
            template,
            strategyWindowLayerView.GetWindowParent(true),
            "PauseDialog",
            position.x,
            position.y,
            strategyWindowLayerView.GetWindowSize(template),
            modal: true,
            canFocus: true,
            canMove: false,
            behind: false,
            out ActionDialogView dialog
        );
        pauseShortcutSuppression = _appInputController.SuppressShortcuts();
        dialog.Show(
            GameText.Label("Game paused."),
            GameText.Label("Resume"),
            Resume,
            allowCancel: false
        );
        gameManager.SetGameSpeed(TickSpeed.Paused);

        void Resume()
        {
            if (pauseWindow == null || pauseWindow.Content != dialog)
                return;
            CloseWindow(pauseWindow);
            if (ReferenceEquals(session.Game, pausedGame))
                gameManager.SetGameSpeed(speed);
        }
    }

    /// <summary>
    /// Releases input when the pause dialog closes, including during a coordinated load.
    /// </summary>
    private void ReleasePauseWindow()
    {
        pauseWindow = null;
        pauseShortcutSuppression?.Dispose();
        pauseShortcutSuppression = null;
    }

    /// <summary>
    /// Steps the game speed one step faster or slower.
    /// </summary>
    /// <param name="faster">Whether to speed up.</param>
    private void StepGameSpeed(bool faster) =>
        gameManager?.StepGameSpeed(faster, includePause: !UsesOriginalControls);

    /// <summary>
    /// Closes every registered strategy window through its semantic close path.
    /// </summary>
    private void CloseAllWindows()
    {
        strategyWindowManager?.TryRequestCloseAll();
    }

    /// <summary>
    /// Removes the strategy key binding listeners.
    /// </summary>
    private void UnwireStrategyInputActions()
    {
        ReleasePauseWindow();
        if (_appInputController != null)
        {
            _appInputController.OptionsMenuRequested -= HandleToggleOptions;
            _appInputController.IsKeyReserved = null;
            _appInputController = null;
        }
        InputSystem.onAfterUpdate -= CaptureWindowSubmit;
        if (_strategyInput != null)
        {
            _strategyInput.ShortcutInput -= HandleStrategyShortcut;
            if (_strategyInput.TryGetActions(out var actions))
                actions.Strategy.Disable();
            _strategyInput = null;
        }
        _boundInputActions.Clear();
        chatRequested = false;
        submitRequested = false;
    }

    /// <summary>
    /// Determines whether the current session can submit a battle response.
    /// </summary>
    /// <returns>Whether the session may submit the response.</returns>
    private bool CanSubmitBattleResponse() =>
        tacticalCoordinator?.IsMultiplayerGame != true || tacticalCoordinator.IsSynchronized;

    /// <summary>
    /// Determines the Take Command button state from the pending battle and its artwork.
    /// </summary>
    /// <returns>Whether the button accepts input and any artwork-related reason it cannot.</returns>
    private (bool Enabled, string UnavailableReason) GetTacticalCommandAvailability()
    {
        if (
            !CanSubmitBattleResponse()
            || tacticalCoordinator?.IsMultiplayerGame == true
                && tacticalCoordinator.ActiveTacticalCombatDriver?.CompletionReady == false
        )
            return (false, null);

        SpaceCombatCommands commands = session.GetService<SpaceCombatCommands>();
        if (!commands.TryGetPendingTacticalRoster(out var roster))
        {
            tacticalArtworkRoster = null;
            return (false, GameText.Label("3D combat is unavailable for these forces."));
        }

        if (
            tacticalArtworkRoster == null
            || !ReferenceEquals(tacticalArtworkRoster.Planet, roster.Planet)
            || !tacticalArtworkRoster.Units.SequenceEqual(roster.Units)
        )
        {
            var missing = TacticalCombatRenderer.FindMissingParticipantArtwork(
                roster.Units.Select(unit => unit.Source),
                _appBootstrap.GetContentModelCache(),
                _appBootstrap.GetContentAssets()
            );
            tacticalUnavailableReason = missing is { } artwork
                ? GameText.Format(
                    "Strategy.MissingModel",
                    $"3D artwork missing for {artwork.Participant.GetDisplayName()}."
                )
                : null;
            if (missing is { Path: { Length: > 0 } } missingFile)
                Debug.LogWarning(
                    $"{tacticalUnavailableReason} Could not find '{missingFile.Path}'."
                );
            tacticalArtworkRoster = roster;
        }

        return (tacticalUnavailableReason == null, tacticalUnavailableReason);
    }

    /// <summary>
    /// Prepares an interactive encounter while preserving its pending campaign decision.
    /// </summary>
    /// <param name="origin">The report window that will display the completed result.</param>
    /// <returns>The preparation and entry operation.</returns>
    private async Task BeginTacticalCombatAsync(BattleAlertWindowView origin)
    {
        if (tacticalCombatController != null || tacticalCombatStarting)
            return;

        SpaceCombatCommands commands = session.GetService<SpaceCombatCommands>();
        TacticalCombatSession battle = commands.ActiveTacticalCombat;
        if (battle?.WasRestored != true && !GetTacticalCommandAvailability().Enabled)
            return;

        TacticalCombatFactory.EncounterRoster entryRoster = tacticalArtworkRoster;
        CancellationToken cancellationToken = presentationCancellationToken;
        tacticalCombatStarting = true;
        try
        {
            if (battle?.WasRestored != true)
            {
                await TacticalCombatRenderer.PreloadParticipantArtworkAsync(
                    entryRoster.Units.Select(unit => unit.Source),
                    _appBootstrap.GetContentModelCache(),
                    _appBootstrap.GetContentAssets(),
                    cancellationToken
                );
                cancellationToken.ThrowIfCancellationRequested();
                if (this == null || !ReferenceEquals(tacticalArtworkRoster, entryRoster))
                    return;
            }

            if (tacticalCoordinator?.IsMultiplayerGame == true)
            {
                if (!commands.TryGetPendingCombat(out PendingCombatResult pending))
                    return;
                PlayerRequestOutcome outcome = await runtime.PlayerRequests.ExecuteAsync(
                    new BeginTacticalCombatRequest
                    {
                        PlanetID = pending.PlanetInstanceID,
                        Tick = pending.Tick,
                    }
                );
                if (outcome.Accepted && outcome.SpaceCombatResult != null)
                    battleAlertWindowController.ShowTacticalResult(
                        origin,
                        outcome.SpaceCombatResult
                    );
                return;
            }
            if (tacticalCombatPrefab == null)
                throw new MissingReferenceException(
                    "The strategy screen is missing its tactical combat prefab."
                );
            battle ??= commands.BeginTacticalCombat();
            await PrepareTacticalPresentationAsync(origin, battle, null);
        }
        catch (Exception exception)
        {
            if (
                battle is { WasRestored: false }
                && ReferenceEquals(commands.ActiveTacticalCombat, battle)
            )
                commands.CancelTacticalPreparation(battle);

            if (exception is OperationCanceledException)
                return;

            string message = GameText.Label("Couldn’t start 3D combat.");
            string reason = GameText.Label("3D combat couldn’t start.");
            if (exception is TacticalCombatRenderer.ParticipantArtworkLoadException artworkFailure)
            {
                string ship = artworkFailure.Participant.GetDisplayName();
                message = GameText.Format(
                    "Strategy.ModelLoadError",
                    $"Couldn’t load the 3D artwork for {ship}."
                );
                reason = GameText.Format(
                    "Strategy.ModelLoadFailed",
                    $"3D artwork couldn’t load for {ship}."
                );
                Debug.LogWarning(exception);
            }
            else
                Debug.LogException(exception);

            if (
                this != null
                && !cancellationToken.IsCancellationRequested
                && entryRoster != null
                && ReferenceEquals(tacticalArtworkRoster, entryRoster)
            )
            {
                tacticalUnavailableReason = reason;
                battleAlertWindowController.ShowTacticalLaunchFailure(origin, message);
            }
        }
        finally
        {
            tacticalCombatStarting = false;
            TryPresentNetworkTacticalCombat();
        }
    }

    /// <summary>
    /// Retains an ordered battle announcement until this peer's strategy media is ready.
    /// </summary>
    /// <param name="driver">The admitted shared encounter and its local presentation contract.</param>
    private void HandleNetworkTacticalCombat(ITacticalCombatPresentationDriver driver)
    {
        if (driver == null || ReferenceEquals(driver, presentedTacticalDriver))
            return;
        pendingTacticalDriver = driver;
        TryPresentNetworkTacticalCombat();
    }

    /// <summary>
    /// Releases a stopped shared battle's overlay so strategy can present the connection failure or exit notice.
    /// </summary>
    private void HandleMultiplayerStateChanged()
    {
        MarkDirty();
        if (
            tacticalCoordinator == null
            || activeTacticalDriver == null && pendingTacticalDriver == null
        )
            return;
        if (
            tacticalCoordinator.IsMultiplayerGame
            && tacticalCoordinator.IsSynchronized
            && tacticalCoordinator.Failure == null
            && !tacticalCoordinator.SessionEndNotice.IsPending
        )
            return;
        TacticalCombatController controller = tacticalCombatController;
        ITacticalCombatPresentationDriver pending = pendingTacticalDriver;
        ITacticalCombatPresentationDriver active = activeTacticalDriver;
        tacticalCombatController = null;
        pendingTacticalDriver = null;
        activeTacticalDriver = null;
        DisposeTacticalOptions();
        controller?.Dispose();
        if (controller == null)
            active?.Dispose();
        pending?.Dispose();
        if (this != null)
        {
            SetTacticalInteraction(false);
            if (controller != null)
                ResumeMusic();
        }
    }

    /// <summary>
    /// Opens the local view for an admitted shared encounter without submitting another entry request.
    /// </summary>
    private async void TryPresentNetworkTacticalCombat()
    {
        if (
            pendingTacticalDriver == null
            || !contentReady
            || tacticalCombatStarting
            || tacticalCombatController != null
            || runtime?.GetActiveGameSession() != session
        )
            return;
        ITacticalCombatPresentationDriver driver = pendingTacticalDriver;
        pendingTacticalDriver = null;
        presentedTacticalDriver = driver;
        tacticalCombatStarting = true;
        try
        {
            await PrepareTacticalPresentationAsync(
                battleAlertWindowController.FindWindow(),
                driver.Session,
                driver
            );
        }
        catch (Exception exception)
        {
            if (exception is not OperationCanceledException)
                Debug.LogException(exception);
        }
        finally
        {
            tacticalCombatStarting = false;
        }
    }

    /// <summary>
    /// Loads the same authored battle view for local and coordinated encounters before releasing its ready barrier.
    /// </summary>
    /// <param name="origin">The existing battle alert, or null when the remote request opened the encounter.</param>
    /// <param name="battle">The local encounter or passive projection to present.</param>
    /// <param name="driver">The shared encounter driver, or null for local simulation ownership.</param>
    /// <returns>The asynchronous presentation preparation.</returns>
    private async Task PrepareTacticalPresentationAsync(
        BattleAlertWindowView origin,
        TacticalCombatSession battle,
        ITacticalCombatPresentationDriver driver
    )
    {
        TacticalCombatController controller = null;
        TacticalCombatView view = null;
        activeTacticalDriver = driver;
        try
        {
            if (tacticalCombatPrefab == null)
                throw new MissingReferenceException(
                    "The strategy screen is missing its tactical combat prefab."
                );
            SetTacticalInteraction(true);
            view = Instantiate(tacticalCombatPrefab);
            controller = new TacticalCombatController(
                battle,
                view,
                completed => CompleteTacticalCombat(origin, completed, driver),
                presentationCancellationToken,
                AppBootstrap.Instance.GetUserSettingsManager().Settings.Video,
                driver,
                AppBootstrap.Instance.GetInputManager(),
                AppBootstrap.Instance.GetUserSettingsManager().Settings.Input,
                uiContext
            );
            tacticalCombatController = controller;
            StopMusic();
            AppBootstrap bootstrap = AppBootstrap.Instance;
            tacticalOptionsHost = new TacticalCombatOptionsHost(
                controller,
                battle,
                view,
                (RectTransform)strategyWindowManager.transform,
                bootstrap.GetContentAssets(),
                strategyWindowLayerView.ModalBackgroundDimColor,
                (parent, windows, invalidate) =>
                    new OptionsMenuController(
                        strategyWindowLayerView.OptionsMenuWindowPrefab,
                        parent,
                        windows,
                        windowPlacementController.GetOptionsWindowPosition,
                        windows.DestroyWindow,
                        bootstrap,
                        bootstrap.GetGameSessionManager().SaveGameAsync,
                        bootstrap.LoadSaveAsync,
                        invalidate,
                        saveGameManager,
                        showModsTab: false,
                        allowSaveLoad: !battle.IsSynchronized,
                        inTacticalCombat: true
                    )
            );
            tacticalOptionsHost.VisibilityChanged += HandleTacticalOptionsVisibility;
            Planet planet = session.Game.GetSceneNodeByInstanceID<Planet>(battle.PlanetInstanceID);
            await controller.PrepareAsync(
                bootstrap.GetContentModelCache(),
                bootstrap.GetContentAssets(),
                uiContext.GetTheme,
                planet?.SpaceCombatImagePath
            );
        }
        catch
        {
            DisposeTacticalOptions();
            controller?.Dispose();
            if (controller == null)
            {
                driver?.Dispose();
                if (view != null)
                    Destroy(view.gameObject);
            }
            tacticalCombatController = null;
            activeTacticalDriver = null;
            if (this != null)
            {
                SetTacticalInteraction(false);
                if (controller != null && !presentationCancellationToken.IsCancellationRequested)
                    ResumeMusic();
            }
            throw;
        }
    }

    /// <summary>
    /// Commits a local encounter or displays the shared encounter's agreed result before restoring strategy input.
    /// </summary>
    /// <param name="origin">The originating report view.</param>
    /// <param name="battle">The completed tactical encounter.</param>
    /// <param name="driver">The shared result owner, or null when this screen commits a local encounter.</param>
    private void CompleteTacticalCombat(
        BattleAlertWindowView origin,
        TacticalCombatSession battle,
        ITacticalCombatPresentationDriver driver
    )
    {
        SpaceCombatResult result =
            driver == null
                ? session.Tick.CompleteTacticalCombat(battle)
                : driver.CommittedResult
                    ?? throw new InvalidOperationException(
                        "The shared battle has no agreed campaign result."
                    );
        DisposeTacticalOptions();
        tacticalCombatController.Dispose();
        tacticalCombatController = null;
        activeTacticalDriver = null;
        SetTacticalInteraction(false);
        battleAlertWindowController.ShowTacticalResult(origin, result);
        MarkDirty();
    }

    /// <summary>
    /// Transfers application shortcuts to Options while preserving battle ownership of campaign input.
    /// </summary>
    /// <param name="visible">Whether the application Options menu owns modal input.</param>
    private void HandleTacticalOptionsVisibility(bool visible)
    {
        if (visible)
        {
            tacticalShortcutSuppression?.Dispose();
            tacticalShortcutSuppression = null;
        }
        else if (tacticalCombatController != null)
            SetTacticalInteraction(true);
    }

    /// <summary>
    /// Releases the battle's application-menu surface before its input owner is destroyed.
    /// </summary>
    private void DisposeTacticalOptions()
    {
        if (tacticalOptionsHost == null)
            return;
        tacticalOptionsHost.VisibilityChanged -= HandleTacticalOptionsVisibility;
        tacticalOptionsHost.Dispose();
        tacticalOptionsHost = null;
    }

    /// <summary>
    /// Suspends strategy-specific input while the independently authored battle canvas owns focus.
    /// </summary>
    /// <param name="active">Whether tactical presentation owns input.</param>
    private void SetTacticalInteraction(bool active)
    {
        contentGroup.interactable = !active;
        contentGroup.blocksRaycasts = !active;
        if (active)
        {
            tacticalShortcutSuppression ??= AppBootstrap
                .Instance.GetInputManager()
                .SuppressApplicationShortcuts();
            _strategyInput?.Actions.Strategy.Disable();
            UnregisterCancelHandlers();
            targetingController?.Cancel();
            contextMenuController?.Cancel();
        }
        else
        {
            tacticalShortcutSuppression?.Dispose();
            tacticalShortcutSuppression = null;
            if (presentationActive)
            {
                _strategyInput?.Actions.Strategy.Enable();
                RegisterCancelHandlers();
            }
        }
    }

    /// <summary>
    /// Toggles the Options menu.
    /// </summary>
    private void HandleToggleOptions()
    {
        if (
            _optionsMenuController == null
            || tacticalCombatController != null
            || tacticalCombatStarting
        )
            return;

        // The tutorial uses Escape to open its confirmation dialog.
        if (briefingActive)
            return;

        if (_optionsMenuController.IsOpen)
            _optionsMenuController.TryCancel();
        else
            _optionsMenuController.Open();
    }

    /// <summary>
    /// Clears retained window move-preview state.
    /// </summary>
    private void ClearWindowMovePreview()
    {
        windowMovePreviewVisible = false;
        windowMovePreviewBounds = default;
    }

    /// <summary>
    /// Registers strategy interaction owners in front-to-back cancellation order.
    /// </summary>
    private void RegisterCancelHandlers()
    {
        if (
            !presentationActive
            || !isActiveAndEnabled
            || cancelHandlersRegistered
            || cancelStack == null
        )
            return;

        cancelStack.Register(strategyWindowManager);
        cancelStack.Register(inputController);
        cancelStack.Register(strategyContextMenuRouter);
        cancelStack.Register(galacticInformationDisplayController);
        cancelHandlersRegistered = true;
    }

    /// <summary>
    /// Removes strategy interaction owners from the cancellation stack.
    /// </summary>
    private void UnregisterCancelHandlers()
    {
        if (!cancelHandlersRegistered)
            return;

        cancelStack.Unregister(galacticInformationDisplayController);
        cancelStack.Unregister(strategyContextMenuRouter);
        cancelStack.Unregister(inputController);
        cancelStack.Unregister(strategyWindowManager);
        cancelHandlersRegistered = false;
    }

    /// <summary>
    /// Determines whether map interaction is unobstructed by menus or modal windows.
    /// </summary>
    /// <returns>True when the galaxy map may accept interaction.</returns>
    private bool CanInteractWithGalaxy()
    {
        return strategyContextMenuRouter?.IsOpen != true
            && galacticInformationDisplayController?.Open != true
            && !strategyWindowManager.HasModalWindow();
    }

    /// <summary>
    /// Converts a screen position into strategy source-space coordinates.
    /// </summary>
    /// <param name="eventData">The pointer event supplying the event camera.</param>
    /// <param name="screenPosition">The screen-space position to convert.</param>
    /// <param name="x">Receives the source-space horizontal coordinate.</param>
    /// <param name="y">Receives the source-space vertical coordinate.</param>
    /// <returns>True when the position lies within the strategy surface.</returns>
    private bool TryGetSourcePosition(
        PointerEventData eventData,
        Vector2 screenPosition,
        out int x,
        out int y
    )
    {
        x = 0;
        y = 0;

        if (eventData == null)
            return false;

        if (strategySurface == null)
            return false;

        if (
            !UILayout.TryGetSourcePosition(
                strategySurface,
                screenPosition,
                eventData.pressEventCamera,
                out Vector2Int sourcePosition
            )
        )
            return false;

        x = sourcePosition.x;
        y = sourcePosition.y;
        return true;
    }
}
