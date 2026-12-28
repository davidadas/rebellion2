using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.PlanetSector
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class PlanetSectorWindowControllerTests
    {
        private const string _opposingFactionId = "FNEMP1";
        private const string _playerFactionId = "FNALL1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private TestActions _actions;
        private PlanetSectorWindowController _controller;
        private int _dirtyCount;
        private GalacticInformationFilterMode _filterMode;
        private GameFleet _fleet;
        private StrategyFleetCommandController _fleetCommandController;
        private GameRoot _game;
        private GameSession _session;
        private bool _missionCreationAvailable;
        private GalaxyMapPlanet _planet;
        private bool _quickOpenMapItems;
        private GameObject _rootObject;
        private GalaxyMapSector _sector;
        private GalaxyPlanetSector _planetSector;
        private TargetingController _targetingController;
        private UIContext _uiContext;
        private StrategyWindowLayerView _windowLayer;
        private UIWindowManager _windowManager;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dirtyCount = 0;
            _filterMode = GalacticInformationFilterMode.DisplayOff;
            _missionCreationAvailable = true;
            _quickOpenMapItems = false;
            _game = CreateGame();
            _uiContext = TestContent.CreateUIContext(
                _game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _sector = CreateSector();
            _session = TestContent.CreateGameSession(_game);
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            _windowLayer = _rootObject.GetComponentInChildren<StrategyWindowLayerView>(true);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            _targetingController = new TargetingController();
            _actions = new TestActions();
            _fleetCommandController = CreateFleetCommandController();
            _controller = CreateController();
            _controller.Initialize(_actions, _actions, _actions, _actions, (_, _) => { }, _ => { });
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_rootObject != null)
                UnityEngine.Object.DestroyImmediate(_rootObject);
        }

        [Test]
        public void Constructor_NullDependency_ThrowsArgumentNullException()
        {
            StrategyFleetCommandController fleetCommands = CreateFleetCommandController();

            Assert.Throws<ArgumentNullException>(() =>
                new PlanetSectorWindowController(
                    fleetCommands,
                    null,
                    _targetingController,
                    _windowLayer,
                    _windowManager,
                    () => new[] { _sector },
                    GetWindowPosition,
                    CloseWindow,
                    MarkDirty,
                    (_, _) => true
                )
            );
        }

        [Test]
        public void Initialize_NullWindowActions_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                _controller.Initialize(null, _actions, _actions, _actions, (_, _) => { }, _ => { })
            );
        }

        [Test]
        public void BindWindow_BeforeInitialize_ThrowsInvalidOperationException()
        {
            PlanetSectorWindowController controller = CreateController();
            PlanetSectorWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.PlanetSectorWindowPrefab,
                _rootObject.transform
            );
            UIWindow window = view.GetComponent<UIWindow>();

            Assert.Throws<InvalidOperationException>(() => controller.BindWindow(view, window));
        }

        [Test]
        public void TryInitializeWindow_NullInput_ReturnsFalse()
        {
            bool initialized = _controller.TryInitializeWindow(null, null, null, 0);

            Assert.IsFalse(initialized);
        }

        [Test]
        public void Open_ValidSector_CreatesNamedWindowInFirstSlot()
        {
            bool opened = _controller.Open(_sector);
            PlanetSectorWindowView view = GetOpenView(out UIWindow window);
            Vector2Int expectedPosition = GetWindowPosition(SectorWindowPositions.Left);

            Assert.IsTrue(opened);
            Assert.AreEqual($"PlanetSectorWindow-{_planetSector.GetDisplayName()}", view.name);
            Assert.AreEqual(expectedPosition, new Vector2Int(window.X, window.Y));
            Assert.AreSame(_sector, _controller.GetSector(view));
            Assert.AreEqual(SectorWindowPositions.Left, _controller.GetSectorPosition(view));
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void Open_WithBackgroundImage_RendersUntintedArtwork()
        {
            const string address = "Pack/Shared/Strategy/UI/Shell/galaxy-background";
            Texture2D expected = _uiContext.GetTexture(address);
            Assert.That(expected, Is.Not.Null);
            _controller = CreateController(
                new PlanetSectorWindowLayout
                {
                    BackgroundImagePath = address,
                    BackgroundColorHex = "123456",
                }
            );
            _controller.Initialize(_actions, _actions, _actions, _actions, (_, _) => { }, _ => { });

            Assert.That(_controller.Open(_sector), Is.True);

            RawImage background = GetOpenView(out _)
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "DimPanelImage");
            Assert.That(background.texture, Is.SameAs(expected));
            Assert.That(background.color, Is.EqualTo(Color.white));
        }

        [Test]
        public void Open_WithSwapButtonArtwork_AppliesBothButtonStates()
        {
            const string normal = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            const string pressed = "Pack/Factions/Empire/Strategy/Messages/Images/advice";
            _controller = CreateController(
                new PlanetSectorWindowLayout
                {
                    SwapButtonImagePath = normal,
                    SwapButtonPressedImagePath = pressed,
                }
            );
            _controller.Initialize(_actions, _actions, _actions, _actions, (_, _) => { }, _ => { });

            Assert.That(_controller.Open(_sector), Is.True);

            RawImagePressVisual swap = GetOpenView(out _)
                .GetComponentsInChildren<RawImagePressVisual>()
                .Single(control => control.name == "SwapButtonImage");
            Assert.That(swap.ReleasedTexture, Is.SameAs(_uiContext.GetTexture(normal)));
            Assert.That(swap.PressedTexture, Is.SameAs(_uiContext.GetTexture(pressed)));
        }

        [Test]
        public void Open_ExistingSector_ReturnsFalseWithoutAdditionalWindow()
        {
            bool first = _controller.Open(_planetSector);

            bool second = _controller.Open(_sector);

            Assert.IsTrue(first);
            Assert.IsFalse(second);
            Assert.AreEqual(1, _windowManager.Windows.Count);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void PlanetClicked_SingleClickWithoutQuickOpen_DoesNotOpenWindow()
        {
            PlanetSectorWindowView view = OpenWindow(out _);
            PointerEventData eventData = CreateFleetPointerEvent(
                view,
                PointerEventData.InputButton.Left,
                1
            );
            PlanetSectorPlanetView planetView = GetPlanetView(view);

            planetView.OnPointerClick(eventData);

            Assert.IsNull(_actions.OpenedPlanet);
        }

        [Test]
        public void PlanetClicked_SingleClickWithQuickOpen_DispatchesThroughHierarchyAndOpensWindow()
        {
            _quickOpenMapItems = true;
            PlanetSectorWindowView view = OpenWindow(out _);
            PointerEventData eventData = CreateFleetPointerEvent(
                view,
                PointerEventData.InputButton.Left,
                1
            );
            PlanetSectorPlanetView planetView = GetPlanetView(view);
            GameObject fleetImage = eventData.pointerCurrentRaycast.gameObject;

            GameObject pointerDownHandler = ExecuteEvents.GetEventHandler<IPointerDownHandler>(
                fleetImage
            );
            GameObject clickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(
                fleetImage
            );
            ExecuteEvents.Execute(pointerDownHandler, eventData, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(clickHandler, eventData, ExecuteEvents.pointerClickHandler);

            Assert.AreSame(planetView.gameObject, pointerDownHandler);
            Assert.AreSame(planetView.gameObject, clickHandler);
            Assert.AreSame(_planet, _actions.OpenedPlanet);
            Assert.AreEqual(PlanetIcon.Fleet, _actions.OpenedPlanetIcon);
        }

        [Test]
        public void PlanetClicked_DoubleClickWithoutQuickOpen_OpensWindow()
        {
            PlanetSectorWindowView view = OpenWindow(out _);
            PointerEventData eventData = CreateFleetPointerEvent(
                view,
                PointerEventData.InputButton.Left,
                2
            );
            PlanetSectorPlanetView planetView = GetPlanetView(view);

            planetView.OnPointerClick(eventData);

            Assert.AreSame(_planet, _actions.OpenedPlanet);
            Assert.AreEqual(PlanetIcon.Fleet, _actions.OpenedPlanetIcon);
        }

        [Test]
        public void RenderWindows_FilterChanges_RerendersOpenPlanetMarker()
        {
            Building shipyard = new Building
            {
                InstanceID = "shipyard",
                OwnerInstanceID = _playerFactionId,
                BuildingType = BuildingType.Shipyard,
                ProductionType = ManufacturingType.Ship,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _planet.Planet.EnergyCapacity = 1;
            _game.AttachNode(shipyard, _planet.Planet);
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window);

            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            RawImage markerImage = planetView
                .transform.Find("GalacticInformationImage")
                .GetComponent<RawImage>();
            Assert.IsFalse(markerImage.gameObject.activeSelf);

            _filterMode = GalacticInformationFilterMode.IdleShipyards;
            _controller.RenderWindows();

            Assert.IsTrue(markerImage.gameObject.activeSelf);
            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetPlayerFactionTheme().GalaxyBackground.PlanetIcons.XL
                ),
                markerImage.texture
            );
        }

        [Test]
        public void RenderWindow_MissionDropTargetReleasedOverHighlightedIcon_RequestsMissionCreation()
        {
            Officer officer = new Officer
            {
                InstanceID = "officer",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(officer, _planet.Planet);
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            Assert.IsFalse(
                planetView.TryGetIconSourceRect(PlanetIcon.Mission, out RectTransform _)
            );
            Assert.IsFalse(_controller.IsMissionDropTargetVisible());
            BeginMissionItemDrag(officer);

            planetView.OnPointerEnter(
                CreatePlanetPointerEvent(view, PointerEventData.InputButton.Left)
            );
            _controller.RenderWindow(view, window);

            Assert.IsTrue(planetView.TryGetIconSourceRect(PlanetIcon.Mission, out RectTransform _));
            Assert.IsTrue(_controller.IsMissionDropTargetVisible());
            PointerEventData missionPointer = CreateOverlayPointerEvent(
                view,
                "missionImage",
                PointerEventData.InputButton.Left
            );
            planetView.OnPointerMove(missionPointer);
            _controller.RenderWindow(view, window);
            RawImage missionImage = GetField<RawImage>(planetView, "missionImage");
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    _uiContext
                        .GetPlayerFactionTheme()
                        .PlanetOverlayTheme.PlanetOverlayIcons.Missions.HoverImagePath
                ),
                missionImage.texture
            );

            planetView.OnDrop(missionPointer);

            Assert.IsTrue(_actions.LastTarget.MissionCreationRequested);
            CollectionAssert.AreEqual(new ISceneNode[] { officer }, _actions.LastItems);
        }

        [Test]
        public void RenderWindow_MissionCapableDragWithoutDestinationMission_HidesMissionDropTarget()
        {
            Officer officer = new Officer
            {
                InstanceID = "officer",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(officer, _planet.Planet);
            _missionCreationAvailable = false;
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            BeginMissionItemDrag(officer);

            planetView.OnPointerEnter(
                CreatePlanetPointerEvent(view, PointerEventData.InputButton.Left)
            );
            _controller.RenderWindow(view, window);

            Assert.IsFalse(
                planetView.TryGetIconSourceRect(PlanetIcon.Mission, out RectTransform _)
            );
            Assert.IsFalse(_controller.IsMissionDropTargetVisible());
        }

        [Test]
        public void TryOpenInAvailableSlot_AvailableSlot_OpensWithoutReplacingWindow()
        {
            GalaxyMapSector secondSector = CreateSector("second", "Second Sector");
            _controller.Open(_sector);

            bool opened = _controller.TryOpenInAvailableSlot(secondSector);

            Assert.IsTrue(opened);
            Assert.AreEqual(2, _windowManager.Windows.Count);
            Assert.IsNotNull(_controller.FindWindow(_sector));
            Assert.IsNotNull(_controller.FindWindow(secondSector));
        }

        [Test]
        public void TryOpenInAvailableSlot_AllSlotsOccupied_DoesNotReplaceWindow()
        {
            GalaxyMapSector secondSector = CreateSector("second", "Second Sector");
            GalaxyMapSector thirdSector = CreateSector("third", "Third Sector");
            GalaxyMapSector fourthSector = CreateSector("fourth", "Fourth Sector");
            _controller.Open(_sector);
            _controller.Open(secondSector);
            _controller.Open(thirdSector);

            bool opened = _controller.TryOpenInAvailableSlot(fourthSector);

            Assert.IsFalse(opened);
            Assert.AreEqual(3, _windowManager.Windows.Count);
            Assert.IsNotNull(_controller.FindWindow(_sector));
            Assert.IsNotNull(_controller.FindWindow(secondSector));
            Assert.IsNotNull(_controller.FindWindow(thirdSector));
            Assert.IsNull(_controller.FindWindow(fourthSector));
        }

        [Test]
        public void TryOpenAtPosition_AvailableAuthoredSlot_RestoresRequestedSlot()
        {
            bool opened = _controller.TryOpenAtPosition(_sector, SectorWindowPositions.Right);
            PlanetSectorWindowView view = GetOpenView(out UIWindow window);

            Assert.IsTrue(opened);
            Assert.AreEqual(SectorWindowPositions.Right, _controller.GetSectorPosition(view));
            Assert.AreEqual(
                GetWindowPosition(SectorWindowPositions.Right),
                new Vector2Int(window.X, window.Y)
            );
        }

        [Test]
        public void TryOpenAtPosition_OccupiedAuthoredSlot_DoesNotReplaceWindow()
        {
            GalaxyMapSector secondSector = CreateSector("second", "Second Sector");
            _controller.TryOpenAtPosition(_sector, SectorWindowPositions.Middle);

            bool opened = _controller.TryOpenAtPosition(secondSector, SectorWindowPositions.Middle);

            Assert.IsFalse(opened);
            Assert.AreEqual(1, _windowManager.Windows.Count);
            Assert.IsNotNull(_controller.FindWindow(_sector));
            Assert.IsNull(_controller.FindWindow(secondSector));
        }

        [Test]
        public void SetSectorPosition_InitializedWindow_UpdatesSessionSlot()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow _);

            _controller.SetSectorPosition(view, SectorWindowPositions.Right);

            Assert.AreEqual(SectorWindowPositions.Right, _controller.GetSectorPosition(view));
        }

        [Test]
        public void Swap_InitializedWindow_MovesToNextSlotAndNotifiesChange()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            bool moved = false;
            window.Moved += _ => moved = true;

            _controller.Swap(window);

            Vector2Int position = GetWindowPosition(SectorWindowPositions.Middle);
            Assert.AreEqual(SectorWindowPositions.Middle, _controller.GetSectorPosition(view));
            Assert.AreEqual(position, new Vector2Int(window.X, window.Y));
            Assert.IsTrue(moved);
            Assert.AreEqual(2, _dirtyCount);
        }

        [Test]
        public void ReconcileWindows_MatchingSectorIdentity_ReplacesSectorSnapshot()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            GalaxyMapSector freshSector = CreateFreshSector();

            _controller.ReconcileWindows(new[] { freshSector });

            Assert.AreSame(freshSector, _controller.GetSector(view));
            Assert.AreSame(window, _controller.FindWindow(freshSector));
        }

        [Test]
        public void TryCreateContextMenu_NoElement_ReturnsDisabledPlanetCommands()
        {
            OpenWindow(out UIWindow window);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 177, 4, 6, 7),
                null,
                10,
                20
            );

            bool created = _controller.TryCreateContextMenu(
                context,
                out ContextMenuRequest request,
                out int width
            );

            Assert.IsTrue(created);
            Assert.AreEqual(177, width);
            Assert.AreEqual(2, request.Commands.Count);
            Assert.IsFalse(((StrategyMenuCommand)request.Commands[0]).Enabled);
            Assert.IsFalse(((StrategyMenuCommand)request.Commands[1]).Enabled);
        }

        [Test]
        public void TryCreateContextMenu_FleetElement_SelectsFleetContextAndStatus()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            PointerEventData eventData = CreateFleetPointerEvent(view);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 177, 4, 6, 7),
                eventData,
                10,
                20
            );

            bool created = _controller.TryCreateContextMenu(
                context,
                out ContextMenuRequest request,
                out int _
            );
            StrategyStatusTarget target = _controller.GetStatusTarget(view);

            Assert.IsTrue(created);
            Assert.AreEqual(8, request.Commands.Count);
            Assert.IsFalse(
                request
                    .Commands.Cast<StrategyMenuCommand>()
                    .Any(command => command.Action == StrategyMenuAction.ToggleIdleBarTracking)
            );
            CollectionAssert.AreEqual(
                new ISceneNode[] { _fleet },
                _controller.GetContextItems(view)
            );
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(_fleet, target.Item);
        }

        [Test]
        public void TryCreateContextMenu_WorkingMissionOverlay_RoutesOwnedMissionsToAbort()
        {
            DiplomacyMission firstMission = CreateWorkingMission("first-mission", _playerFactionId);
            DiplomacyMission secondMission = CreateWorkingMission(
                "second-mission",
                _playerFactionId
            );
            CreateWorkingMission("enemy-mission", _opposingFactionId);
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 177, 4, 6, 7),
                CreateOverlayPointerEvent(view, "missionImage"),
                10,
                20
            );

            bool created = _controller.TryCreateContextMenu(
                context,
                out ContextMenuRequest request,
                out int _
            );
            StrategyMenuCommand abortCommand = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(command => command.Action == StrategyMenuAction.Abort);
            _controller.OnContextMenuCommandSelected(request, abortCommand);

            Assert.IsTrue(created);
            Assert.IsTrue(abortCommand.Enabled);
            CollectionAssert.AreEqual(
                new ISceneNode[] { firstMission, secondMission },
                _controller.GetContextItems(view)
            );
            CollectionAssert.AreEqual(
                new ISceneNode[] { firstMission, secondMission },
                _actions.LastItems
            );
        }

        [Test]
        public void TryCreateContextMenu_PlanetImage_OffersPlanetTracking()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 177, 4, 6, 7),
                CreatePlanetPointerEvent(view),
                10,
                20
            );

            bool created = _controller.TryCreateContextMenu(
                context,
                out ContextMenuRequest request,
                out int _
            );

            Assert.IsTrue(created);
            StrategyMenuCommand command = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.ToggleIdleBarTracking);

            _controller.OnContextMenuCommandSelected(request, command);

            Assert.AreSame(_planet.Planet, _actions.LastTrackedEntity);
        }

        [Test]
        public void CreatePlanetContextMenu_Planet_UsesNormalPlanetCommands()
        {
            ContextMenuRequest request = _controller.CreatePlanetContextMenu(_planet, 10, 20);

            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.Encyclopedia,
                    StrategyMenuAction.Status,
                    StrategyMenuAction.ToggleIdleBarTracking,
                },
                request
                    .Commands.Cast<StrategyMenuCommand>()
                    .Select(command => command.Action)
                    .ToArray()
            );
            StrategyMenuCommand trackingCommand = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(command => command.Action == StrategyMenuAction.ToggleIdleBarTracking);

            _controller.OnContextMenuCommandSelected(request, trackingCommand);

            Assert.AreSame(_planet.Planet, _actions.LastTrackedEntity);
            Assert.AreSame(_controller, request.Receiver);
        }

        [Test]
        public void TryCreateContextMenu_FacilityImage_DoesNotOfferPlanetTracking()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 177, 4, 6, 7),
                CreateOverlayPointerEvent(view, "facilityImage"),
                10,
                20
            );

            bool created = _controller.TryCreateContextMenu(
                context,
                out ContextMenuRequest request,
                out int _
            );

            Assert.IsTrue(created);
            Assert.IsFalse(
                request
                    .Commands.Cast<StrategyMenuCommand>()
                    .Any(command => command.Action == StrategyMenuAction.ToggleIdleBarTracking)
            );
        }

        [Test]
        public void ContextMenu_PlanetaryAssault_ExecutesAndRoutesBattleResult()
        {
            _planet.Planet.OwnerInstanceID = _opposingFactionId;
            AddReadyAssaultForce(_fleet, "assault");
            _fleetCommandController = CreateFleetCommandController();
            _controller = CreateController();
            _controller.Initialize(_actions, _actions, _actions, _actions, (_, _) => { }, _ => { });
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 177, 4, 6, 7),
                CreateFleetPointerEvent(view),
                10,
                20
            );
            _controller.TryCreateContextMenu(context, out ContextMenuRequest request, out _);
            StrategyMenuCommand command = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.PlanetaryAssault);
            ContextMenuController contextMenuController = new ContextMenuController();
            contextMenuController.Open(request);

            bool selected = contextMenuController.TrySelectCommand(command);

            Assert.IsTrue(selected);
            Assert.IsNotNull(_actions.LastBattleResult);
            Assert.AreEqual(
                CombatReportType.PlanetaryAssault,
                _actions.LastBattleResult.CombatType
            );
        }

        [Test]
        public void TryCreateContextMenu_UnavailableFleetBesideReadyAssaultFleet_EnablesAssault()
        {
            _planet.Planet.OwnerInstanceID = _opposingFactionId;
            AddReadyAssaultForce(_fleet, "ready");
            AddUnavailableFleet();
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 177, 4, 6, 7),
                CreateFleetPointerEvent(view),
                10,
                20
            );

            _controller.TryCreateContextMenu(context, out ContextMenuRequest request, out _);
            StrategyMenuCommand assaultCommand = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.PlanetaryAssault);

            Assert.IsTrue(assaultCommand.Enabled);
        }

        [Test]
        public async Task TryExecutePlanetaryCombatAsync_UnavailableFleetBesideReadyAssaultFleet_UsesReadyFleetAsync()
        {
            _planet.Planet.OwnerInstanceID = _opposingFactionId;
            AddReadyAssaultForce(_fleet, "ready");
            AddUnavailableFleet();
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            CaptureFleetContext(view, window);

            bool executed = await _controller.TryExecutePlanetaryCombatAsync(
                view,
                StrategyMenuAction.PlanetaryAssault
            );

            Assert.IsTrue(executed);
            Assert.AreEqual(1, _actions.LastBattleResult.InitialAttackerRegimentCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task TryExecutePlanetaryCombatAsync_OriginatingPresentationReplaced_DoesNotOpenReportAsync(
            bool replaceGame
        )
        {
            _planet.Planet.OwnerInstanceID = _opposingFactionId;
            AddReadyAssaultForce(_fleet, "deferred");
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _fleetCommandController = CreateFleetCommandController(dispatcher);
            _controller = CreateController();
            _controller.Initialize(_actions, _actions, _actions, _actions, (_, _) => { }, _ => { });
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            CaptureFleetContext(view, window);
            Task<bool> action = _controller.TryExecutePlanetaryCombatAsync(
                view,
                StrategyMenuAction.PlanetaryAssault
            );
            Assert.AreEqual(1, dispatcher.Requests.Count);
            if (replaceGame)
                _uiContext.ReplaceGame(CreateGame());
            else
                _windowManager.DestroyWindow(window);

            completion.SetResult(new PlayerRequestOutcome(true, combatReport: new CombatReport()));
            Assert.IsTrue(await action);

            Assert.IsNull(_actions.LastBattleResult);
        }

        [Test]
        public void ClearSelection_SelectedFleet_ClearsContextAndStatus()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            CaptureFleetContext(view, window);

            _controller.ClearSelection(view);

            Assert.IsEmpty(_controller.GetContextItems(view));
            Assert.IsNull(_controller.GetStatusTarget(view));
        }

        [TestCase(PointerEventData.InputButton.Left)]
        [TestCase(PointerEventData.InputButton.Right)]
        public void MoveShortcut_SelectedFleetIcon_UsesSelectedFleetWithoutPointer(
            PointerEventData.InputButton button
        )
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            planetView.OnPointerDown(CreateFleetPointerEvent(view, button));
            Assert.AreSame(window, _windowManager.LastInteractedWindow);
            Assert.IsTrue(CreateRouter().TryExecuteShortcut(null, 0, 0, StrategyMenuAction.Move));
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            CollectionAssert.AreEqual(new[] { _fleet }, source.Items);
        }

        [Test]
        public void MoveShortcut_PlanetClickedAfterFleet_UsesHighlightedFleet()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            PlanetSectorPlanetView planet = GetPlanetView(view);
            planet.OnPointerDown(CreateFleetPointerEvent(view, PointerEventData.InputButton.Left));
            planet.OnPointerDown(CreatePlanetPointerEvent(view, PointerEventData.InputButton.Left));
            _controller.RenderWindow(view, window);

            CollectionAssert.Contains(_controller.GetSelectedFleetInstanceIds(), _fleet.InstanceID);
            Assert.IsTrue(CreateRouter().TryExecuteShortcut(null, 0, 0, StrategyMenuAction.Move));
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            CollectionAssert.AreEqual(new[] { _fleet }, source.Items);
        }

        [Test]
        public void MoveShortcut_SectorRefreshed_WaitsForRedrawBeforeHovering()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            StrategyContextMenuRouter router = CreateRouter();
            PointerEventData pointer = CreateFleetPointerEvent(view);

            _controller.ReconcileWindows(new[] { _sector });
            Assert.IsFalse(router.TryExecuteShortcut(pointer, 0, 0, StrategyMenuAction.Move));
            Assert.IsFalse(_targetingController.IsTargeting);

            _controller.RenderWindow(view, window);
            Assert.IsTrue(
                router.TryExecuteShortcut(
                    CreateFleetPointerEvent(view),
                    0,
                    0,
                    StrategyMenuAction.Move
                )
            );
        }

        [Test]
        public void MoveShortcut_HoveredFleet_DoesNotSelectIt()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            StrategyContextMenuRouter router = CreateRouter();
            Assert.IsTrue(
                router.TryExecuteShortcut(
                    CreateFleetPointerEvent(view),
                    0,
                    0,
                    StrategyMenuAction.Move
                )
            );
            _targetingController.Cancel();

            Assert.IsEmpty(_controller.GetSelectedFleetInstanceIds());
            Assert.IsEmpty(_controller.GetContextItems(view));
            Assert.IsFalse(router.TryExecuteShortcut(null, 0, 0, StrategyMenuAction.Move));
        }

        [Test]
        public void PlanetPressed_FleetIcon_MarksDirty()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            PointerEventData eventData = CreateFleetPointerEvent(
                view,
                PointerEventData.InputButton.Left
            );

            planetView.OnPointerDown(eventData);

            Assert.AreEqual(2, _dirtyCount);
        }

        [Test]
        public void PlanetReleased_FleetIcon_ClearsSharedDragCandidate()
        {
            StrategyDragController dragController = new StrategyDragController(
                _targetingController,
                _ => new ISceneNode[] { _fleet },
                (UIWindow _, int _, int _, out DragPreview preview) =>
                {
                    preview = null;
                    return false;
                },
                (PointerEventData _, Vector2 _, out int x, out int y) =>
                {
                    x = 10;
                    y = 20;
                    return true;
                },
                _ => null,
                _actions,
                5
            );
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (window, eventData) => dragController.StartItemCandidate(window, eventData, 10, 20),
                eventData =>
                {
                    dragController.TryHandleItemPointerUp(eventData);
                }
            );
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            PointerEventData eventData = CreateFleetPointerEvent(
                view,
                PointerEventData.InputButton.Left
            );

            planetView.OnPointerDown(eventData);
            Assert.IsTrue(dragController.TryCancelItemDrag());
            planetView.OnPointerDown(eventData);
            planetView.OnPointerClick(eventData);

            Assert.IsFalse(dragController.TryCancelItemDrag());
        }

        [Test]
        public void PlanetReleased_FleetIconMoveTargeting_SelectsPlanet()
        {
            GameFleet secondFleet = new GameFleet
            {
                InstanceID = "second-fleet",
                DisplayName = "Fleet Two",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(secondFleet, _planet.Planet);
            PlanetSectorWindowView view = OpenWindow(out UIWindow _);
            _controller.RenderWindow(view, _windowManager.Windows.Single());
            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            TestTargetingReceiver receiver = new TestTargetingReceiver();
            _targetingController.Begin(
                new TargetingRequest(
                    "Target",
                    new StrategyWindowTargetingSource(
                        null,
                        StrategyMenuAction.Move,
                        0,
                        0,
                        new ISceneNode[] { _fleet }
                    ),
                    receiver
                )
            );

            planetView.OnPointerClick(
                CreateFleetPointerEvent(view, PointerEventData.InputButton.Left)
            );

            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(_planet.Planet, target.Item);
            Assert.AreSame(_planet.Planet, target.GetMoveDestination());
        }

        [Test]
        public void PlanetReleased_FleetIconManufacturingTargeting_SelectsFirstFleetInWindowOrder()
        {
            GameFleet secondFleet = new GameFleet
            {
                InstanceID = "second-fleet",
                DisplayName = "Fleet Two",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(secondFleet, _planet.Planet);
            PlanetSectorWindowView view = OpenWindow(out UIWindow _);
            _controller.RenderWindow(view, _windowManager.Windows.Single());
            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            TestTargetingReceiver receiver = new TestTargetingReceiver();
            _targetingController.Begin(
                new TargetingRequest(
                    "Target",
                    new StrategyWindowTargetingSource(
                        null,
                        StrategyMenuAction.Destination,
                        0,
                        0,
                        Array.Empty<ISceneNode>()
                    ),
                    receiver
                )
            );

            planetView.OnPointerClick(
                CreateFleetPointerEvent(view, PointerEventData.InputButton.Left)
            );

            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(_fleet, target.Item);
        }

        [Test]
        public void PlanetPressed_MobileHeadquarters_BeginsDragWithHeadquartersSelectionAndPreview()
        {
            Faction player = _game.GetFactionByOwnerInstanceID(_playerFactionId);
            player.HQInstanceID = _planet.Planet.InstanceID;
            player.Settings = new FactionSettings
            {
                Headquarters = new HeadquartersSettings { IsMobile = true },
            };
            _planet.Planet.IsHeadquarters = true;
            _planet.Planet.EnergyCapacity = 1;
            Building headquarters = new Building
            {
                InstanceID = "headquarters",
                OwnerInstanceID = _playerFactionId,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(headquarters, _planet.Planet);
            UIWindow draggedWindow = null;
            PointerEventData draggedEvent = null;
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (window, eventData) =>
                {
                    draggedWindow = window;
                    draggedEvent = eventData;
                },
                _ => { }
            );
            PlanetSectorWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            PointerEventData eventData = CreateOverlayPointerEvent(view, "headquartersImage");
            eventData.button = PointerEventData.InputButton.Left;

            planetView.OnPointerDown(eventData);
            bool hasPreview = _controller.TryGetDragPreview(
                view,
                window.X + 20,
                window.Y + 20,
                out DragPreview preview
            );

            Assert.AreSame(window, draggedWindow);
            Assert.AreSame(eventData, draggedEvent);
            CollectionAssert.AreEqual(
                new ISceneNode[] { headquarters },
                _controller.GetContextItems(view)
            );
            Assert.IsTrue(hasPreview);
            Assert.AreSame(
                GetField<RawImage>(planetView, "headquartersImage").texture,
                preview.Texture
            );

            Assert.IsTrue(CreateRouter().TryExecuteShortcut(null, 0, 0, StrategyMenuAction.Move));
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            CollectionAssert.AreEqual(new[] { headquarters }, source.Items);
        }

        [Test]
        public void OnTargetSelected_KnownActions_RouteSharedCommands()
        {
            StrategyMissionTarget target = new StrategyMissionTarget(_planet, null);
            IReadOnlyList<ISceneNode> items = new ISceneNode[] { _fleet };

            _controller.OnTargetSelected(
                CreateRequest(StrategyMenuAction.CreateMission, items),
                target
            );
            _controller.OnTargetSelected(CreateRequest(StrategyMenuAction.Move, items), target);
            _controller.OnTargetSelected(
                CreateRequest(StrategyMenuAction.MoveConfirm, items),
                target
            );

            Assert.AreEqual(3, _actions.TargetedCommandCount);
            Assert.AreEqual(StrategyMenuAction.MoveConfirm, _actions.LastTargetingSource.Action);
            CollectionAssert.AreEqual(items, _actions.LastTargetingSource.Items);
            Assert.AreSame(target, _actions.LastTarget);
        }

        [Test]
        public void ViewDestroyed_InitializedSession_ReleasesSectorAssociation()
        {
            PlanetSectorWindowView view = OpenWindow(out UIWindow _);

            UIComponentTestHelper.InvokeLifecycle(view, "OnDestroy");

            Assert.IsNull(_controller.GetSector(view));
            Assert.AreEqual(-1, _controller.GetSectorPosition(view));
        }

        [Test]
        [TestCase(StrategyMenuAction.Move)]
        [TestCase(StrategyMenuAction.MoveConfirm)]
        [TestCase(StrategyMenuAction.WaypointMove)]
        public void CreateTargetForHit_MovementActionOnFleetOverlayIcon_TargetsPlanet(
            StrategyMenuAction action
        )
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Fleet, false);
            GameFleet fleet = new GameFleet();

            StrategyMissionTarget target = PlanetSectorWindowController.CreateTargetForHit(
                hit,
                CreateRequest(action, Array.Empty<ISceneNode>()),
                fleet
            );

            Assert.IsNotNull(target);
            Assert.AreSame(hit.GalaxyMapPlanet, target.Planet);
            Assert.AreSame(hit.GalaxyMapPlanet.Planet, target.Item);
            Assert.AreSame(hit.GalaxyMapPlanet.Planet, target.GetMoveDestination());
        }

        [Test]
        public void CreateTargetForHit_FacilityOverlayIcon_TargetsPlanet()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Facility, false);

            StrategyMissionTarget target = PlanetSectorWindowController.CreateTargetForHit(
                hit,
                CreateRequest(StrategyMenuAction.CreateMission, Array.Empty<ISceneNode>()),
                new GameFleet()
            );

            Assert.IsNotNull(target);
            Assert.AreSame(hit.GalaxyMapPlanet, target.Planet);
            Assert.AreSame(hit.GalaxyMapPlanet.Planet, target.Item);
        }

        [Test]
        public void CreateTargetForHit_MissionOverlayIcon_RequestsMissionCreation()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Mission, false);

            StrategyMissionTarget target = PlanetSectorWindowController.CreateTargetForHit(
                hit,
                CreateRequest(StrategyMenuAction.Move, Array.Empty<ISceneNode>()),
                null
            );

            Assert.IsNotNull(target);
            Assert.IsTrue(target.MissionCreationRequested);
            Assert.AreSame(hit.GalaxyMapPlanet.Planet, target.Item);
        }

        [Test]
        public void CreateTargetForHit_ManufacturingDestinationOnFleetOverlayIcon_TargetsFleet()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Fleet, false);
            GameFleet fleet = new GameFleet();

            StrategyMissionTarget target = PlanetSectorWindowController.CreateTargetForHit(
                hit,
                CreateRequest(StrategyMenuAction.Destination, Array.Empty<ISceneNode>()),
                fleet
            );

            Assert.IsNotNull(target);
            Assert.AreSame(hit.GalaxyMapPlanet, target.Planet);
            Assert.AreSame(fleet, target.Item);
        }

        [Test]
        public void CreateTargetForHit_EmptyHit_ReturnsNull()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.None, false);

            StrategyMissionTarget missingHit = PlanetSectorWindowController.CreateTargetForHit(
                null,
                CreateRequest(StrategyMenuAction.Move, Array.Empty<ISceneNode>()),
                _fleet
            );
            StrategyMissionTarget emptyHit = PlanetSectorWindowController.CreateTargetForHit(
                hit,
                CreateRequest(StrategyMenuAction.Move, Array.Empty<ISceneNode>()),
                _fleet
            );

            Assert.IsNull(missingHit);
            Assert.IsNull(emptyHit);
        }

        /// <summary>
        /// Begins an item drag whose selection can be routed to mission creation.
        /// </summary>
        /// <param name="item">The dragged mission participant.</param>
        private void BeginMissionItemDrag(ISceneNode item)
        {
            StrategyWindowItemDragController dragReceiver = new StrategyWindowItemDragController(
                _targetingController,
                new DragController(5),
                _ => Array.Empty<ISceneNode>(),
                (UIWindow _, int _, int _, out DragPreview preview) =>
                {
                    preview = null;
                    return false;
                },
                _ => null,
                _actions
            );
            _targetingController.Begin(
                new TargetingRequest(
                    "Move",
                    new StrategyWindowTargetingSource(
                        null,
                        StrategyMenuAction.Move,
                        0,
                        0,
                        new[] { item }
                    ),
                    dragReceiver
                )
            );
        }

        /// <summary>
        /// Routes shortcuts to the sector controller for this fixture.
        /// </summary>
        /// <returns>The router for the current window manager.</returns>
        private StrategyContextMenuRouter CreateRouter() =>
            new StrategyContextMenuRouter(
                _rootObject.GetComponentInChildren<StrategyContextMenuPresenter>(true),
                new ContextMenuController(),
                _windowManager,
                new IStrategyContextMenuProvider[] { _controller }
            );

        /// <summary>
        /// Creates a controller for the fixture's strategy view.
        /// </summary>
        /// <param name="layout">Optional pack-authored sector window overrides.</param>
        /// <returns>The created controller.</returns>
        private PlanetSectorWindowController CreateController(
            PlanetSectorWindowLayout layout = null
        )
        {
            return new PlanetSectorWindowController(
                _fleetCommandController,
                () => _uiContext,
                _targetingController,
                _windowLayer,
                _windowManager,
                () => new[] { _sector },
                GetWindowPosition,
                CloseWindow,
                MarkDirty,
                (_, _) => _missionCreationAvailable,
                () => _filterMode,
                getQuickOpenMapItems: () => _quickOpenMapItems,
                windowLayout: layout
            );
        }

        /// <summary>
        /// Creates fleet command controller.
        /// </summary>
        /// <returns>The created fleet command controller.</returns>
        /// <param name="playerRequests">Overrides request completion for deferred-operation tests.</param>
        private StrategyFleetCommandController CreateFleetCommandController(
            IPlayerRequestDispatcher playerRequests = null
        )
        {
            return new StrategyFleetCommandController(
                _session,
                () => _game.GetPlayerFaction().InstanceID,
                playerRequests
                    ?? TestPlayerRequests.Create(
                        _session,
                        () => _game.GetPlayerFaction().InstanceID
                    )
            );
        }

        /// <summary>
        /// Creates game.
        /// </summary>
        /// <returns>The created game.</returns>
        private GameRoot CreateGame()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = _playerFactionId });
            game.GetFactions().Add(new Faction { InstanceID = _opposingFactionId });
            game.Summary.PlayerFactionID = _playerFactionId;
            game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
            return game;
        }

        /// <summary>
        /// Adds one completed carrier and regiment to a fleet.
        /// </summary>
        /// <param name="fleet">The fleet receiving the assault force.</param>
        /// <param name="instanceIdPrefix">The prefix used for the created instance identifiers.</param>
        private void AddReadyAssaultForce(GameFleet fleet, string instanceIdPrefix)
        {
            CapitalShip ship = new CapitalShip
            {
                InstanceID = $"{instanceIdPrefix}-ship",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                RegimentCapacity = 1,
            };
            _game.AttachNode(ship, fleet);
            _game.AttachNode(
                new Regiment
                {
                    InstanceID = $"{instanceIdPrefix}-regiment",
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                ship
            );
        }

        /// <summary>
        /// Adds one moving player fleet beside the selected planet.
        /// </summary>
        private void AddUnavailableFleet()
        {
            _game.AttachNode(
                new GameFleet
                {
                    InstanceID = "unavailable-fleet",
                    DisplayName = "Unavailable Fleet",
                    OwnerInstanceID = _playerFactionId,
                    Movement = TestMovement.Create(),
                },
                _planet.Planet
            );
        }

        /// <summary>
        /// Creates sector.
        /// </summary>
        /// <returns>The created sector.</returns>
        private GalaxyMapSector CreateSector()
        {
            _planetSector = new GalaxyPlanetSector
            {
                InstanceID = "sector",
                DisplayName = "Core Sector",
            };
            _game.AttachNode(_planetSector, _game.GetGalaxyMap());
            Planet planet = new Planet
            {
                InstanceID = "planet",
                DisplayName = "Corellia",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
            };
            _game.AttachNode(planet, _planetSector);
            _fleet = new GameFleet
            {
                InstanceID = "fleet",
                DisplayName = "Fleet One",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(_fleet, planet);
            _planet = new GalaxyMapPlanet(_planetSector, planet, planet.GetPlanetIconPath());
            return new GalaxyMapSector(_planetSector, new[] { _planet });
        }

        /// <summary>
        /// Creates fresh sector.
        /// </summary>
        /// <returns>The created fresh sector.</returns>
        private GalaxyMapSector CreateFreshSector()
        {
            GalaxyPlanetSector planetSector = new GalaxyPlanetSector
            {
                InstanceID = _planetSector.InstanceID,
                DisplayName = "Fresh Sector",
            };
            Planet planet = new Planet
            {
                InstanceID = _planet.Planet.InstanceID,
                DisplayName = "Fresh Corellia",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
            };
            GalaxyMapPlanet strategyPlanet = new GalaxyMapPlanet(
                planetSector,
                planet,
                planet.GetPlanetIconPath()
            );
            return new GalaxyMapSector(planetSector, new[] { strategyPlanet });
        }

        /// <summary>
        /// Creates one working mission at the test planet.
        /// </summary>
        /// <param name="instanceId">The mission instance identifier.</param>
        /// <param name="ownerInstanceId">The owning faction identifier.</param>
        /// <returns>The attached working mission.</returns>
        private DiplomacyMission CreateWorkingMission(string instanceId, string ownerInstanceId)
        {
            DiplomacyMission mission = new DiplomacyMission
            {
                InstanceID = instanceId,
                OwnerInstanceID = ownerInstanceId,
            };
            Officer participant = new Officer
            {
                InstanceID = $"{instanceId}-participant",
                OwnerInstanceID = ownerInstanceId,
            };
            _game.AttachNode(mission, _planet.Planet);
            _game.AttachNode(participant, mission);
            mission.Initiate(1);
            return mission;
        }

        /// <summary>
        /// Creates an empty galaxy-map sector with the requested identity and label.
        /// </summary>
        /// <param name="instanceId">The sector instance identifier.</param>
        /// <param name="displayName">The displayed sector name.</param>
        /// <returns>The created galaxy-map sector.</returns>
        private static GalaxyMapSector CreateSector(string instanceId, string displayName)
        {
            GalaxyPlanetSector planetSector = new GalaxyPlanetSector
            {
                InstanceID = instanceId,
                DisplayName = displayName,
            };
            return new GalaxyMapSector(planetSector, Array.Empty<GalaxyMapPlanet>());
        }

        /// <summary>
        /// Opens the configured planet-sector window.
        /// </summary>
        /// <param name="window">Receives the opened window container.</param>
        /// <returns>The opened planet-sector view.</returns>
        private PlanetSectorWindowView OpenWindow(out UIWindow window)
        {
            _controller.Open(_sector);
            PlanetSectorWindowView view = GetOpenView(out window);
            _controller.RenderWindow(view, window);
            return view;
        }

        /// <summary>
        /// Gets open view.
        /// </summary>
        /// <param name="window">Receives the window.</param>
        /// <returns>The requested open view.</returns>
        private PlanetSectorWindowView GetOpenView(out UIWindow window)
        {
            window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out PlanetSectorWindowView view);
            return view;
        }

        /// <summary>
        /// Captures fleet context.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="window">The window.</param>
        private void CaptureFleetContext(PlanetSectorWindowView view, UIWindow window)
        {
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 177, 4, 6, 7),
                CreateFleetPointerEvent(view),
                10,
                20
            );
            _controller.TryCreateContextMenu(context, out _, out _);
        }

        /// <summary>
        /// Creates fleet pointer event.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="button">The button.</param>
        /// <param name="clickCount">The consecutive pointer click count.</param>
        /// <returns>The created fleet pointer event.</returns>
        private static PointerEventData CreateFleetPointerEvent(
            PlanetSectorWindowView view,
            PointerEventData.InputButton button = PointerEventData.InputButton.Right,
            int clickCount = 0
        )
        {
            PlanetSectorPlanetView planetView = GetPlanetView(view);
            RawImage fleetImage = GetField<RawImage>(planetView, "fleetImage");
            Assert.IsTrue(
                planetView.TryGetIconHitBounds(PlanetIcon.Fleet, out RectInt fleetBounds)
            );
            RectTransform planetTransform = (RectTransform)planetView.transform;
            Vector3 fleetCenter = planetTransform.TransformPoint(
                new Vector3(
                    fleetBounds.x + fleetBounds.width / 2f,
                    -(fleetBounds.y + fleetBounds.height / 2f),
                    0f
                )
            );
            return new PointerEventData(null)
            {
                button = button,
                clickCount = clickCount,
                position = RectTransformUtility.WorldToScreenPoint(null, fleetCenter),
                pointerCurrentRaycast = new RaycastResult { gameObject = fleetImage.gameObject },
                pointerPressRaycast = new RaycastResult { gameObject = fleetImage.gameObject },
            };
        }

        /// <summary>
        /// Gets the rendered test planet view.
        /// </summary>
        /// <param name="view">The containing sector window.</param>
        /// <returns>The rendered planet view.</returns>
        private static PlanetSectorPlanetView GetPlanetView(PlanetSectorWindowView view)
        {
            return view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                .Single(item => item.name == "Planet0");
        }

        /// <summary>
        /// Creates planet pointer event.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="button">The button.</param>
        /// <returns>The created planet pointer event.</returns>
        private static PointerEventData CreatePlanetPointerEvent(
            PlanetSectorWindowView view,
            PointerEventData.InputButton button = PointerEventData.InputButton.Right
        )
        {
            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            RawImage planetImage = GetField<RawImage>(planetView, "planetImage");
            return new PointerEventData(null)
            {
                button = button,
                pointerCurrentRaycast = new RaycastResult { gameObject = planetImage.gameObject },
                pointerPressRaycast = new RaycastResult { gameObject = planetImage.gameObject },
            };
        }

        /// <summary>
        /// Creates overlay pointer event.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="imageFieldName">The image field name.</param>
        /// <param name="button">The pointer button.</param>
        /// <returns>The created overlay pointer event.</returns>
        private static PointerEventData CreateOverlayPointerEvent(
            PlanetSectorWindowView view,
            string imageFieldName,
            PointerEventData.InputButton button = PointerEventData.InputButton.Right
        )
        {
            PlanetSectorPlanetView planetView =
                view.GetComponentsInChildren<PlanetSectorPlanetView>(true)
                    .Single(item => item.name == "Planet0");
            RawImage overlayImage = GetField<RawImage>(planetView, imageFieldName);
            return new PointerEventData(null)
            {
                button = button,
                pointerCurrentRaycast = new RaycastResult { gameObject = overlayImage.gameObject },
                pointerPressRaycast = new RaycastResult { gameObject = overlayImage.gameObject },
            };
        }

        /// <summary>
        /// Gets field.
        /// </summary>
        /// <param name="owner">The owner.</param>
        /// <param name="fieldName">The field name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The requested field.</returns>
        private static T GetField<T>(object owner, string fieldName)
        {
            return (T)
                owner
                    .GetType()
                    .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(owner);
        }

        /// <summary>
        /// Gets window position.
        /// </summary>
        /// <param name="position">The position.</param>
        /// <returns>The requested window position.</returns>
        private static Vector2Int GetWindowPosition(int position)
        {
            return new Vector2Int(100 + position * 10, 200 + position * 20);
        }

        /// <summary>
        /// Executes close window.
        /// </summary>
        /// <param name="window">The window.</param>
        /// <param name="immediate">Whether immediate.</param>
        private void CloseWindow(UIWindow window, bool immediate)
        {
            _windowManager.DestroyWindow(window);
        }

        /// <summary>
        /// Executes mark dirty.
        /// </summary>
        private void MarkDirty()
        {
            _dirtyCount++;
        }

        /// <summary>
        /// Creates request.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="items">The items.</param>
        /// <returns>The created request.</returns>
        private static TargetingRequest CreateRequest(
            StrategyMenuAction action,
            IReadOnlyList<ISceneNode> items
        )
        {
            return new TargetingRequest(
                StrategyWindowTargetingSource.GetPrompt(action),
                new StrategyWindowTargetingSource(null, action, 0, 0, items),
                new TestTargetingReceiver()
            );
        }

        /// <summary>
        /// Creates hit.
        /// </summary>
        /// <param name="icon">The icon.</param>
        /// <param name="planetImage">Whether planet image.</param>
        /// <returns>The created hit.</returns>
        private static PlanetSectorWindowHit CreateHit(PlanetIcon icon, bool planetImage)
        {
            GalaxyPlanetSector planetSector = new GalaxyPlanetSector();
            Planet planet = new Planet();
            GalaxyMapPlanet galaxyMapPlanet = new GalaxyMapPlanet(
                planetSector,
                planet,
                string.Empty
            );
            return new PlanetSectorWindowHit(galaxyMapPlanet, icon, planetImage);
        }

        private sealed class TestTargetingReceiver : ITargetingReceiver
        {
            public object Target { get; private set; }

            /// <summary>
            /// Executes on target selected.
            /// </summary>
            /// <param name="request">The request.</param>
            /// <param name="target">The target.</param>
            public void OnTargetSelected(TargetingRequest request, object target)
            {
                Target = target;
            }

            /// <summary>
            /// Executes on targeting cancelled.
            /// </summary>
            /// <param name="request">The request.</param>
            public void OnTargetingCancelled(TargetingRequest request) { }
        }

        private sealed class TestActions
            : IPlanetSectorWindowActions,
                IIdleBarTrackingActions,
                IStrategyWindowCommandActions,
                IStrategyConfirmationActions
        {
            public int TargetedCommandCount { get; private set; }
            public CombatReport LastBattleResult { get; private set; }
            public IReadOnlyList<ISceneNode> LastItems { get; private set; }
            public ISceneNode LastTrackedEntity { get; private set; }
            public StrategyMissionTarget LastTarget { get; private set; }
            public StrategyWindowTargetingSource LastTargetingSource { get; private set; }
            public GalaxyMapPlanet OpenedPlanet { get; private set; }
            public PlanetIcon OpenedPlanetIcon { get; private set; } = PlanetIcon.None;

            public bool IsIdleBarEnabled => true;

            /// <summary>
            /// Checks whether the idle bar tracked condition is met.
            /// </summary>
            /// <param name="entity">The entity.</param>
            /// <returns>True when the idle bar tracked condition is met; otherwise false.</returns>
            public bool IsIdleBarTracked(ISceneNode entity) => true;

            /// <summary>
            /// Executes toggle idle bar tracking.
            /// </summary>
            /// <param name="entity">The entity.</param>
            public void ToggleIdleBarTracking(ISceneNode entity)
            {
                LastTrackedEntity = entity;
            }

            /// <summary>
            /// Checks whether the retire condition is met.
            /// </summary>
            /// <param name="items">The items.</param>
            /// <returns>True when the retire condition is met; otherwise false.</returns>
            public bool CanRetire(IReadOnlyList<ISceneNode> items) => false;

            /// <summary>
            /// Executes targeted command.
            /// </summary>
            /// <param name="source">The source.</param>
            /// <param name="target">The target.</param>
            public void ExecuteTargetedCommand(
                StrategyWindowTargetingSource source,
                StrategyMissionTarget target
            )
            {
                TargetedCommandCount++;
                LastTargetingSource = source;
                LastTarget = target;
            }

            /// <summary>
            /// Executes an item drop.
            /// </summary>
            /// <param name="sourceWindow">The source window.</param>
            /// <param name="target">The exact drop target.</param>
            /// <param name="items">The dragged items.</param>
            public void ExecuteItemDrop(
                UIWindow sourceWindow,
                StrategyMissionTarget target,
                IReadOnlyList<ISceneNode> items
            )
            {
                LastItems = items;
                LastTarget = target;
            }

            /// <summary>
            /// Opens planet sector battle result.
            /// </summary>
            /// <param name="report">The faction-visible combat report.</param>
            public void OpenPlanetSectorBattleResult(CombatReport report)
            {
                LastBattleResult = report;
            }

            /// <summary>
            /// Opens planet sector planet window.
            /// </summary>
            /// <param name="planet">The planet.</param>
            /// <param name="icon">The icon.</param>
            /// <param name="sourceX">The source x.</param>
            /// <param name="sourceY">The source y.</param>
            public void OpenPlanetSectorPlanetWindow(
                GalaxyMapPlanet planet,
                PlanetIcon icon,
                int sourceX,
                int sourceY
            )
            {
                OpenedPlanet = planet;
                OpenedPlanetIcon = icon;
            }

            /// <summary>
            /// Opens planet sector info.
            /// </summary>
            /// <param name="target">The target.</param>
            public void OpenPlanetSectorInfo(StrategyStatusTarget target) { }

            /// <summary>
            /// Opens planet sector status.
            /// </summary>
            /// <param name="target">The target.</param>
            public void OpenPlanetSectorStatus(StrategyStatusTarget target) { }

            /// <summary>
            /// Opens mission abort confirmation.
            /// </summary>
            /// <param name="sourceWindow">The source window.</param>
            /// <param name="items">The selected missions.</param>
            public void OpenMissionAbortConfirmWindow(
                UIWindow sourceWindow,
                IReadOnlyList<ISceneNode> items
            )
            {
                LastItems = items;
            }

            /// <summary>
            /// Opens scrap confirm window.
            /// </summary>
            /// <param name="sourceWindow">The source window.</param>
            /// <param name="items">The items.</param>
            public void OpenScrapConfirmWindow(
                UIWindow sourceWindow,
                IReadOnlyList<ISceneNode> items
            ) { }

            /// <summary>
            /// Opens stop construction confirm window.
            /// </summary>
            /// <param name="sourceWindow">The source window.</param>
            /// <param name="items">The items.</param>
            /// <param name="onStopped">Runs after construction is stopped.</param>
            public void OpenStopConstructionConfirmWindow(
                UIWindow sourceWindow,
                IReadOnlyList<ISceneNode> items,
                Action onStopped = null
            ) { }

            /// <summary>
            /// Opens retire confirm window.
            /// </summary>
            /// <param name="sourceWindow">The source window.</param>
            /// <param name="items">The items.</param>
            public void OpenRetireConfirmWindow(
                UIWindow sourceWindow,
                IReadOnlyList<ISceneNode> items
            ) { }

            /// <summary>
            /// Opens mission create window.
            /// </summary>
            /// <param name="target">The target.</param>
            /// <param name="items">The items.</param>
            public void OpenMissionCreateWindow(
                StrategyMissionTarget target,
                IReadOnlyList<ISceneNode> items
            )
            {
                LastItems = items;
            }

            /// <summary>
            /// Attempts execute move.
            /// </summary>
            /// <param name="sourceWindow">The source window.</param>
            /// <param name="target">The target.</param>
            /// <param name="items">The items.</param>
            /// <returns>True when the operation succeeds; otherwise false.</returns>
            public Task<bool> TryExecuteMoveAsync(
                UIWindow sourceWindow,
                StrategyMissionTarget target,
                IReadOnlyList<ISceneNode> items
            )
            {
                LastItems = items;
                return Task.FromResult(true);
            }

            /// <summary>
            /// Opens move confirm window.
            /// </summary>
            /// <param name="sourceWindow">The source window.</param>
            /// <param name="target">The target.</param>
            /// <param name="items">The items.</param>
            public void OpenMoveConfirmWindow(
                UIWindow sourceWindow,
                StrategyMissionTarget target,
                IReadOnlyList<ISceneNode> items
            )
            {
                LastItems = items;
            }

            /// <summary>
            /// Attempts append fleet waypoint.
            /// </summary>
            /// <param name="source">The source.</param>
            /// <param name="target">The target.</param>
            /// <returns>True when the operation succeeds; otherwise false.</returns>
            public bool TryAppendFleetWaypoint(
                StrategyWindowTargetingSource source,
                StrategyMissionTarget target
            ) => false;

            /// <summary>
            /// Attempts commit fleet waypoint plan.
            /// </summary>
            /// <param name="source">The source.</param>
            /// <returns>True when the operation succeeds; otherwise false.</returns>
            public Task<bool> TryCommitFleetWaypointPlanAsync(
                StrategyWindowTargetingSource source
            ) => Task.FromResult(false);

            /// <summary>
            /// Attempts undo fleet waypoint plan.
            /// </summary>
            /// <param name="source">The source.</param>
            /// <returns>True when the operation succeeds; otherwise false.</returns>
            public bool TryUndoFleetWaypointPlan(StrategyWindowTargetingSource source) => false;

            /// <summary>
            /// Executes clear fleet waypoints.
            /// </summary>
            /// <param name="items">The items.</param>
            /// <returns>True when the operation succeeds; otherwise false.</returns>
            public Task<bool> ClearFleetWaypointsAsync(IReadOnlyList<ISceneNode> items) =>
                Task.FromResult(false);
        }
    }
}
