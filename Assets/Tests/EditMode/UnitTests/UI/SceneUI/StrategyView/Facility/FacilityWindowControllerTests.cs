using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;
using UnityEngine;
using UnityEngine.EventSystems;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Facility
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class FacilityWindowControllerTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private Building _building;
        private ConstructionWindowController _constructionController;
        private FacilityWindowController _controller;
        private int _dirtyCount;
        private int _dragEndCount;
        private int _dragMoveCount;
        private UIWindow _dragStartWindow;
        private FacilityActions _facilityActions;
        private ManufacturingTrackingActions _trackingActions;
        private GameRoot _game;
        private GameSession _session;
        private SelectionModifierState _selectionModifiers;
        private GalaxyMapPlanet _planet;
        private GameObject _rootObject;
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
            _dragEndCount = 0;
            _dragMoveCount = 0;
            _dragStartWindow = null;
            _selectionModifiers = default;
            _game = CreateGame();
            _session = TestContent.CreateGameSession(_game);
            _uiContext = TestContent.CreateUIContext(
                _game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _planet = CreatePlanet(_game);
            _building = new Building
            {
                InstanceID = "shipyard",
                DisplayName = "Corellian Shipyard",
                OwnerInstanceID = _playerFactionId,
                BuildingType = BuildingType.Shipyard,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _planet.Planet.AddTestChild(_building);
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            _windowLayer = _rootObject.GetComponentInChildren<StrategyWindowLayerView>(true);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            _targetingController = new TargetingController();
            _constructionController = CreateConstructionController();
            _constructionController.Initialize(new ConstructionActions());
            _controller = CreateController();
            _facilityActions = new FacilityActions();
            _trackingActions = new ManufacturingTrackingActions();
            _controller.Initialize(
                _facilityActions,
                _facilityActions,
                _trackingActions,
                (window, _) => _dragStartWindow = window,
                _ => _dragMoveCount++,
                _ => _dragEndCount++
            );
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_rootObject);
        }

        [Test]
        public void RenderManufacturingProgress_CompletedQueueHead_RefreshesOnlyManufacturingView()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            CapitalShip first = new()
            {
                InstanceID = "first",
                ConstructionCost = 100,
                ManufacturingProgress = 10,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            CapitalShip next = new()
            {
                InstanceID = "next",
                ConstructionCost = 100,
                ManufacturingProgress = 40,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _planet.Planet.ManufacturingQueue[ManufacturingType.Ship] = new List<IManufacturable>
            {
                first,
                next,
            };
            Planet projected = (Planet)_planet.Planet.CreateCopy();
            projected.ManufacturingQueue = _planet.Planet.ManufacturingQueue.ToDictionary(
                entry => entry.Key,
                entry => new List<IManufacturable>(entry.Value)
            );
            GalaxyMapPlanet projection = new(_planet.PlanetSector, projected, string.Empty);
            _controller.ReconcileWindow(view, projection);
            _controller.RenderWindow(view, window);
            ManufacturingLaneCardView card =
                view.GetComponentsInChildren<ManufacturingLaneCardView>(true)
                    .Single(item => item.name == "ShipyardsManufacturingLaneCard");
            RectTransform fill = card.GetComponentsInChildren<RectTransform>(true)
                .Single(item => item.name == "ProgressFillImage");
            int originalWidth = UILayout.GetSourceRect(fill).width;
            int originalInvalidations = _dirtyCount;
            _planet.Planet.ManufacturingQueue[ManufacturingType.Ship].RemoveAt(0);

            _controller.RenderManufacturingProgress(_planet.Planet);

            Assert.Greater(UILayout.GetSourceRect(fill).width, originalWidth);
            Assert.AreEqual(originalInvalidations, _dirtyCount);
            Assert.AreSame(projection, _controller.GetPlanet(view));
        }

        [TestCase("other", _playerFactionId)]
        [TestCase("planet", "enemy")]
        public void RenderManufacturingProgress_UnrelatedProducer_DoesNotRefreshWindow(
            string producerId,
            string ownerId
        )
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            CapitalShip order = new()
            {
                InstanceID = "order",
                ConstructionCost = 100,
                ManufacturingProgress = 10,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _planet.Planet.ManufacturingQueue[ManufacturingType.Ship] = new List<IManufacturable>
            {
                order,
            };
            _controller.RenderWindow(view, window);
            ManufacturingLaneCardView card =
                view.GetComponentsInChildren<ManufacturingLaneCardView>(true)
                    .Single(item => item.name == "ShipyardsManufacturingLaneCard");
            RectTransform fill = card.GetComponentsInChildren<RectTransform>(true)
                .Single(item => item.name == "ProgressFillImage");
            int originalWidth = UILayout.GetSourceRect(fill).width;
            order.ManufacturingProgress = 50;

            _controller.RenderManufacturingProgress(
                new Planet { InstanceID = producerId, OwnerInstanceID = ownerId }
            );

            Assert.AreEqual(originalWidth, UILayout.GetSourceRect(fill).width);
        }

        [Test]
        public void Constructor_NullPlayerActions_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new FacilityWindowController(
                    null,
                    _constructionController,
                    () => _uiContext,
                    _targetingController,
                    _windowLayer,
                    _windowManager,
                    (_, _) => Vector2Int.zero,
                    () => { },
                    _ => null
                )
            );
        }

        [Test]
        public void Initialize_NullActions_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                _controller.Initialize(
                    null,
                    new FacilityActions(),
                    new ManufacturingTrackingActions(),
                    (_, _) => { },
                    _ => { },
                    _ => { }
                )
            );
        }

        [Test]
        public void BindWindow_BeforeInitialize_ThrowsInvalidOperationException()
        {
            FacilityWindowController controller = CreateController();
            FacilityWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.FacilityWindowPrefab,
                _rootObject.transform
            );

            Assert.Throws<InvalidOperationException>(() => controller.BindWindow(view));
        }

        [Test]
        public void TryInitializeWindow_NullPlanet_ReturnsFalse()
        {
            FacilityWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.FacilityWindowPrefab,
                _rootObject.transform
            );
            UIWindow window = view.GetComponent<UIWindow>();

            bool initialized = _controller.TryInitializeWindow(view, window, null);

            Assert.IsFalse(initialized);
            Assert.IsNull(_controller.GetPlanet(view));
        }

        [Test]
        public void Open_ValidPlanet_CreatesNamedWindowAtResolvedPosition()
        {
            UIWindow window = _controller.Open(_planet, 20, 30, out bool created);

            Assert.IsTrue(created);
            Assert.AreEqual(
                $"FacilityWindow-{_planet.Planet.GetDisplayName()}",
                window.Content.name
            );
            Assert.AreEqual(new Vector2Int(37, 49), new Vector2Int(window.X, window.Y));
            Assert.IsFalse(window.Modal);
            Assert.AreEqual(1, _dirtyCount);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out FacilityWindowView view));
            Assert.AreSame(_planet, _controller.GetPlanet(view));
        }

        [Test]
        public void Open_ExistingPlanet_ReusesWindowWithoutAdditionalInvalidation()
        {
            UIWindow firstWindow = _controller.Open(_planet, 20, 30, out bool firstCreated);

            UIWindow secondWindow = _controller.Open(_planet, 40, 50, out bool secondCreated);

            Assert.IsTrue(firstCreated);
            Assert.IsFalse(secondCreated);
            Assert.AreSame(firstWindow, secondWindow);
            Assert.AreEqual(1, _windowManager.Windows.Count);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void SelectTarget_MatchingBuilding_SelectsInventoryStatusAndScrapTarget()
        {
            FacilityWindowView view = OpenWindow(out UIWindow _);

            bool selected = _controller.SelectTarget(view, _building);

            Assert.IsTrue(selected);
            StrategyStatusTarget target = _controller.GetStatusTarget(view);
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(_building, target.Item);
            CollectionAssert.AreEqual(
                new ISceneNode[] { _building },
                _controller.GetScrapItems(view)
            );
        }

        [Test]
        public void TryGetConstructionDestinationIDs_ManufacturingTab_ReturnsPlanetFallback()
        {
            FacilityWindowView view = OpenWindow(out UIWindow _);

            bool found = _controller.TryGetConstructionDestinationIDs(
                view,
                FacilityWindowTab.Shipyards,
                out string destinationPlanetId,
                out string destinationItemId
            );

            Assert.IsTrue(found);
            Assert.AreEqual(_planet.Planet.InstanceID, destinationPlanetId);
            Assert.IsNull(destinationItemId);
        }

        [Test]
        public void ReconcileWindow_FreshProjection_RebindsPlanetAndSelectionByIdentity()
        {
            FacilityWindowView view = OpenWindow(out UIWindow _);
            _controller.SelectTarget(view, _building);
            Building freshBuilding = new Building
            {
                InstanceID = _building.InstanceID,
                DisplayName = "Fresh Shipyard",
                OwnerInstanceID = _playerFactionId,
                BuildingType = BuildingType.Shipyard,
            };
            Planet freshPlanetNode = new Planet
            {
                InstanceID = _planet.Planet.InstanceID,
                DisplayName = "Fresh Planet",
            };
            freshPlanetNode.AddTestChild(freshBuilding);
            GalaxyMapPlanet freshPlanet = new GalaxyMapPlanet(
                new GalaxyPlanetSector { InstanceID = "fresh-sector" },
                freshPlanetNode,
                _playerFactionId
            );

            _controller.ReconcileWindow(view, freshPlanet);

            Assert.AreSame(freshPlanet, _controller.GetPlanet(view));
            CollectionAssert.AreEqual(
                new ISceneNode[] { freshBuilding },
                _controller.GetScrapItems(view)
            );
        }

        [Test]
        public void ClearSelection_SelectedBuilding_RemovesStatusAndScrapTargets()
        {
            FacilityWindowView view = OpenWindow(out UIWindow _);
            _controller.SelectTarget(view, _building);

            _controller.ClearSelection(view);

            Assert.IsNull(_controller.GetStatusTarget(view));
            Assert.IsEmpty(_controller.GetScrapItems(view));
        }

        [Test]
        public void InventoryItemDrag_UnderConstructionBuilding_RoutesSelectionAndDragEvents()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            Assert.IsTrue(_controller.SelectTarget(view, _building));
            _controller.RenderWindow(view, window);
            FacilityInventoryItemView item =
                view.GetComponentsInChildren<FacilityInventoryItemView>(true)
                    .Single(candidate => candidate.gameObject.activeSelf);
            UIComponentTestHelper.InvokeLifecycle(item, "Awake");
            Assert.IsTrue(item.TryGetDragImage(out _, out RectTransform imageTransform));
            PointerEventData pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    imageTransform.TransformPoint(imageTransform.rect.center)
                ),
            };

            item.GetComponent<UIPointerGestureRelay>().OnPointerDown(pointer);
            item.OnDrag(pointer);
            item.OnEndDrag(pointer);

            CollectionAssert.AreEqual(
                new ISceneNode[] { _building },
                _controller.GetContextItems(window)
            );
            Assert.AreSame(window, _dragStartWindow);
            Assert.AreEqual(1, _dragMoveCount);
            Assert.AreEqual(1, _dragEndCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InventoryItemClick_ControlRemoval_PreservesDeselection(
            bool releaseControlBeforeMouseUp
        )
        {
            Building secondBuilding = new Building
            {
                InstanceID = "second-shipyard",
                DisplayName = "Second Shipyard",
                OwnerInstanceID = _playerFactionId,
                BuildingType = BuildingType.Shipyard,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _planet.Planet.AddTestChild(secondBuilding);
            FacilityWindowView view = OpenWindow(out UIWindow window);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            Assert.IsTrue(_controller.SelectTarget(view, _building));
            _controller.RenderWindow(view, window);
            FacilityInventoryItemView[] items =
                view.GetComponentsInChildren<FacilityInventoryItemView>(true)
                    .Where(candidate => candidate.gameObject.activeSelf)
                    .ToArray();
            Assert.AreEqual(2, items.Length);
            foreach (FacilityInventoryItemView item in items)
                UIComponentTestHelper.InvokeLifecycle(item, "Awake");
            _selectionModifiers = new SelectionModifierState(true, false);
            Assert.IsTrue(items[1].TryGetDragImage(out _, out RectTransform secondImageTransform));
            PointerEventData additionPointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    secondImageTransform.TransformPoint(secondImageTransform.rect.center)
                ),
            };
            items[1].GetComponent<UIPointerGestureRelay>().OnPointerDown(additionPointer);
            items[1].GetComponent<UIPointerGestureRelay>().OnPointerClick(additionPointer);
            Assert.IsNull(_controller.GetSelectedStatusTarget(view));
            Assert.AreSame(secondBuilding, _controller.GetStatusTarget(view).Item);
            _dragStartWindow = null;
            Assert.IsTrue(items[0].TryGetDragImage(out _, out RectTransform firstImageTransform));
            PointerEventData removalPointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    firstImageTransform.TransformPoint(firstImageTransform.rect.center)
                ),
            };

            items[0].GetComponent<UIPointerGestureRelay>().OnPointerDown(removalPointer);
            if (releaseControlBeforeMouseUp)
                _selectionModifiers = default;
            items[0].GetComponent<UIPointerGestureRelay>().OnPointerClick(removalPointer);

            Assert.IsNull(_dragStartWindow);
            CollectionAssert.AreEqual(
                new ISceneNode[] { secondBuilding },
                _controller.GetContextItems(window)
            );
            Assert.AreSame(secondBuilding, _controller.GetSelectedStatusTarget(view).Item);
        }

        [Test]
        public void NavigateManufacturing_Overview_SelectsAVisibleLaneWithoutWrapping()
        {
            FacilityWindowView view = OpenWindow(out _);
            Assert.IsTrue(_controller.IsManufacturingOverview(view));
            _controller.NavigateManufacturing(view, false);
            Assert.AreEqual(
                ManufacturingType.Ship,
                _controller.GetSelectedStatusTarget(view).ManufacturingType
            );
            _controller.NavigateManufacturing(view, true);
            Assert.AreEqual(
                ManufacturingType.Troop,
                _controller.GetSelectedStatusTarget(view).ManufacturingType
            );
            _controller.NavigateManufacturing(view, true);
            _controller.NavigateManufacturing(view, true);
            Assert.AreEqual(
                ManufacturingType.Building,
                _controller.GetSelectedStatusTarget(view).ManufacturingType
            );
            _controller.ChangeTab(view, true);
            Assert.IsFalse(_controller.IsManufacturingOverview(view));
            _controller.ChangeTab(view, false);
            Assert.IsTrue(_controller.IsManufacturingOverview(view));
            Assert.IsNull(_controller.GetSelectedStatusTarget(view));
        }

        [Test]
        public void StatusShortcut_ChangingLaneSelection_IgnoresLastPointerTarget()
        {
            FacilityWindowView view = OpenWindow(out _);
            ManufacturingLaneCardView[] cards =
                view.GetComponentsInChildren<ManufacturingLaneCardView>(true);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            foreach (ManufacturingLaneCardView card in cards)
                UIComponentTestHelper.InvokeLifecycle(card, "Awake");

            UIPointerGestureRelay first = cards[0].GetComponent<UIPointerGestureRelay>();
            UIPointerGestureRelay second = cards[1].GetComponent<UIPointerGestureRelay>();
            PointerEventData pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
            };
            first.OnPointerDown(pointer);
            ManufacturingType? expected = _controller.GetStatusTarget(view).ManufacturingType;
            Assert.IsNotNull(expected);
            _selectionModifiers = new SelectionModifierState(true, false);
            second.OnPointerDown(pointer);
            Assert.IsNull(_controller.GetSelectedStatusTarget(view));

            second.OnPointerDown(pointer);
            Assert.AreEqual(expected, _controller.GetSelectedStatusTarget(view).ManufacturingType);
            Assert.AreNotEqual(expected, _controller.GetStatusTarget(view).ManufacturingType);

            first.OnPointerDown(pointer);
            Assert.IsNull(_controller.GetSelectedStatusTarget(view));
        }

        [Test]
        public void OnContextMenuCommandSelected_ManufacturingReservation_TogglesSelectedLane()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            ManufacturingLaneCardView card =
                view.GetComponentsInChildren<ManufacturingLaneCardView>(true)
                    .Single(candidate => candidate.name == "ConstructionManufacturingLaneCard");
            UIComponentTestHelper.InvokeLifecycle(card, "Awake");
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            PointerEventData pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Right,
            };
            card.GetComponent<UIPointerGestureRelay>().OnPointerDown(pointer);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 4, 5, 6, 7),
                pointer,
                10,
                20
            );
            StrategyMenuCommand reserve = FacilityWindowContextMenuBuilder
                .Build(
                    _planet.Planet,
                    FacilityWindowTab.Manufacturing,
                    FacilityWindowTab.Construction,
                    null,
                    _playerFactionId
                )
                .Single(command => command.Action == StrategyMenuAction.Reserve);
            ContextMenuRequest request = new ContextMenuRequest(
                context,
                new IContextMenuCommand[] { reserve },
                _controller
            );

            _controller.OnContextMenuCommandSelected(request, reserve);

            Assert.IsTrue(_planet.Planet.IsManufacturingReserved(ManufacturingType.Building));
            Assert.IsFalse(_planet.Planet.IsManufacturingReserved(ManufacturingType.Ship));
            Assert.IsFalse(_planet.Planet.IsManufacturingReserved(ManufacturingType.Troop));
        }

        [Test]
        public void OnContextMenuCommandSelected_ManufacturingTracking_TogglesSelectedLane()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            ManufacturingLaneCardView card =
                view.GetComponentsInChildren<ManufacturingLaneCardView>(true)
                    .Single(candidate => candidate.name == "TrainingManufacturingLaneCard");
            UIComponentTestHelper.InvokeLifecycle(card, "Awake");
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            PointerEventData pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Right,
            };
            card.GetComponent<UIPointerGestureRelay>().OnPointerDown(pointer);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 4, 5, 6, 7),
                pointer,
                10,
                20
            );
            StrategyMenuCommand tracked = FacilityWindowContextMenuBuilder
                .Build(
                    _planet.Planet,
                    FacilityWindowTab.Manufacturing,
                    FacilityWindowTab.Training,
                    null,
                    _playerFactionId,
                    trackingEnabled: true,
                    manufacturingTracked: true
                )
                .Single(command => command.Action == StrategyMenuAction.ToggleIdleBarTracking);
            ContextMenuRequest request = new ContextMenuRequest(
                context,
                new IContextMenuCommand[] { tracked },
                _controller
            );

            _controller.OnContextMenuCommandSelected(request, tracked);

            Assert.AreSame(_planet.Planet, _trackingActions.LastPlanet);
            Assert.AreEqual(ManufacturingType.Troop, _trackingActions.LastType);
        }

        [Test]
        public void OnTargetSelected_ManufacturingDestinationFleet_StoresExactFleet()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            GameFleet fleet = new GameFleet
            {
                InstanceID = "destination-fleet",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(fleet, _planet.Planet);
            BeginManufacturingDestinationTargeting(view, window);

            bool selected = _targetingController.TrySelectTarget(
                new StrategyMissionTarget(_planet, fleet)
            );
            bool found = _controller.TryGetConstructionDestinationIDs(
                view,
                FacilityWindowTab.Training,
                out string destinationPlanetId,
                out string destinationItemId
            );

            Assert.IsTrue(selected);
            Assert.IsTrue(found);
            Assert.AreEqual(_planet.Planet.InstanceID, destinationPlanetId);
            Assert.AreEqual(fleet.InstanceID, destinationItemId);
        }

        [Test]
        public void OnTargetSelected_ManufacturingDestinationCapitalShip_StoresExactShip()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            GameFleet fleet = new GameFleet
            {
                InstanceID = "destination-fleet",
                OwnerInstanceID = _playerFactionId,
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "destination-ship",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(fleet, _planet.Planet);
            _game.AttachNode(ship, fleet);
            BeginManufacturingDestinationTargeting(view, window);

            bool selected = _targetingController.TrySelectTarget(
                new StrategyMissionTarget(_planet, ship)
            );
            bool found = _controller.TryGetConstructionDestinationIDs(
                view,
                FacilityWindowTab.Training,
                out string destinationPlanetId,
                out string destinationItemId
            );

            Assert.IsTrue(selected);
            Assert.IsTrue(found);
            Assert.AreEqual(_planet.Planet.InstanceID, destinationPlanetId);
            Assert.AreEqual(ship.InstanceID, destinationItemId);
        }

        [TestCase(FacilityWindowTab.Training, false, false)]
        [TestCase(FacilityWindowTab.Training, true, false)]
        [TestCase(FacilityWindowTab.Shipyards, false, false)]
        [TestCase(FacilityWindowTab.Shipyards, true, false)]
        [TestCase(FacilityWindowTab.Training, false, true)]
        [TestCase(FacilityWindowTab.Shipyards, false, true)]
        public void TryGetConstructionDestinationIDs_QueuedUnit_UsesCurrentDestination(
            FacilityWindowTab tab,
            bool retargetToShip,
            bool splitCarrier
        )
        {
            bool training = tab == FacilityWindowTab.Training;
            IManufacturable template = training
                ? new Regiment { TypeID = "regiment", ConstructionCost = 20 }
                : new Starfighter { TypeID = "starfighter", ConstructionCost = 20 };
            ManufacturingType type = template.GetManufacturingType();
            Planet producer = _planet.Planet;
            producer.EnergyCapacity = 2;
            _game.AttachNode(
                new Building
                {
                    InstanceID = "production-facility",
                    OwnerInstanceID = _playerFactionId,
                    BuildingType = training ? BuildingType.TrainingFacility : BuildingType.Shipyard,
                    ProductionType = type,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                producer
            );
            GameFleet fleet = new()
            {
                InstanceID = "destination-fleet",
                OwnerInstanceID = _playerFactionId,
            };
            CapitalShip firstCarrier = new()
            {
                InstanceID = "first-carrier",
                OwnerInstanceID = _playerFactionId,
                RegimentCapacity = 2,
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            CapitalShip secondCarrier = new()
            {
                InstanceID = "second-carrier",
                OwnerInstanceID = _playerFactionId,
                RegimentCapacity = 2,
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(fleet, producer);
            _game.AttachNode(firstCarrier, fleet);
            _game.AttachNode(secondCarrier, fleet);
            ManufacturingCommands commands = _session.GetService<ManufacturingCommands>();
            Assert.IsTrue(
                commands.SetManufacturingOrder(producer, template, fleet, 1, _playerFactionId)
            );

            CapitalShip carrier = (CapitalShip)
                producer.ManufacturingQueue[type].Single().GetParent();
            if (splitCarrier)
            {
                GameFleet split = new()
                {
                    InstanceID = "split",
                    OwnerInstanceID = _playerFactionId,
                };
                _game.AttachNode(split, producer);
                Assert.IsTrue(
                    _session
                        .GetService<MovementCommands>()
                        .TryRequestMove(new ISceneNode[] { carrier }, split, _playerFactionId)
                );
                Assert.AreSame(split, carrier.GetParent());
            }
            if (retargetToShip)
            {
                Assert.IsTrue(
                    commands.RetargetManufacturingDestination(
                        producer,
                        type,
                        secondCarrier,
                        _playerFactionId
                    )
                );
            }

            FacilityWindowView view = OpenWindow(out _);
            bool found = _controller.TryGetConstructionDestinationIDs(
                view,
                tab,
                out string planetId,
                out string itemId
            );

            Assert.IsTrue(found);
            Assert.AreEqual(producer.InstanceID, planetId);
            string expected =
                splitCarrier ? carrier.InstanceID
                : retargetToShip ? secondCarrier.InstanceID
                : fleet.InstanceID;
            Assert.AreEqual(expected, itemId);
            int quantity = splitCarrier ? 2 : 4;
            bool expanded = commands.SetManufacturingOrder(
                producer,
                template,
                _game.GetSceneNodeByInstanceID<ISceneNode>(itemId),
                quantity,
                _playerFactionId
            );
            Assert.AreEqual(!retargetToShip, expanded);
            Assert.AreEqual(retargetToShip ? 1 : quantity, producer.ManufacturingQueue[type].Count);
            if (splitCarrier)
                Assert.IsTrue(
                    producer.ManufacturingQueue[type].All(item => item.GetParent() == carrier)
                );
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task OnTargetSelected_OriginatingPresentationReplaced_DoesNotInvalidatePresentationAsync(
            bool replaceGame
        )
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            _controller.Initialize(
                _facilityActions,
                _facilityActions,
                _trackingActions,
                (_, _) => { },
                _ => { },
                _ => { }
            );
            FacilityWindowView view = OpenWindow(out UIWindow window);
            GameFleet fleet = new()
            {
                InstanceID = "destination-fleet",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(fleet, _planet.Planet);
            BeginManufacturingDestinationTargeting(view, window);
            Assert.IsTrue(
                _targetingController.TrySelectTarget(new StrategyMissionTarget(_planet, fleet))
            );
            Assert.AreEqual(1, dispatcher.Requests.Count);
            if (replaceGame)
                _uiContext.ReplaceGame(CreateGame());
            else
                _windowManager.DestroyWindow(window);
            int dirtyCount = _dirtyCount;

            completion.SetResult(new PlayerRequestOutcome(true));
            await Task.Yield();

            Assert.AreEqual(dirtyCount, _dirtyCount);
        }

        [Test]
        public void OnTargetSelected_RemoteBuildingDestination_RefreshesSharedPlanetState()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            Planet destination = new Planet
            {
                InstanceID = "destination-planet",
                DisplayName = "Kessel",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            _game.AttachNode(destination, _planet.PlanetSector);
            Building order = new Building
            {
                InstanceID = "building-order",
                OwnerInstanceID = _playerFactionId,
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _planet.Planet.EnergyCapacity = 10;
            _game.AttachNode(order, _planet.Planet);
            _planet.Planet.ManufacturingQueue[ManufacturingType.Building] =
                new List<IManufacturable> { order };
            GalaxyMapPlanet destinationProjection = new(
                _planet.PlanetSector,
                destination,
                _playerFactionId
            );
            BeginManufacturingDestinationTargeting(view, window, FacilityWindowTab.Construction);

            bool selected = _targetingController.TrySelectTarget(
                new StrategyMissionTarget(destinationProjection, null)
            );

            Assert.IsTrue(selected);
            Assert.AreSame(destination, order.GetParentOfType<Planet>());
            Assert.AreEqual(1, destination.GetEnergyUsed());
            Assert.AreEqual(1, _facilityActions.RefreshCount);
        }

        [Test]
        public void ManufacturingItemRequest_ActiveShip_RoutesItemAndWindowPosition()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            GameFleet fleet = new GameFleet
            {
                InstanceID = "destination-fleet",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(fleet, _planet.Planet);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "manufactured-ship",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _game.AttachNode(ship, fleet);
            _planet.Planet.ManufacturingQueue[ManufacturingType.Ship] = new List<IManufacturable>
            {
                ship,
            };
            ManufacturingLaneCardView card =
                view.GetComponentsInChildren<ManufacturingLaneCardView>(true)
                    .Single(item => item.name == "ShipyardsManufacturingLaneCard");
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");

            card.RequestCurrentItem();

            Assert.AreEqual(_planet.Planet.InstanceID, _facilityActions.DestinationPlanetId);
            Assert.AreEqual(ship.InstanceID, _facilityActions.ManufacturedItemId);
            Assert.AreEqual(window.X, _facilityActions.DestinationSourceX);
            Assert.AreEqual(window.Y, _facilityActions.DestinationSourceY);
        }

        [Test]
        public void ManufacturingItemRequest_IdleLane_DoesNotRoute()
        {
            FacilityWindowView view = OpenWindow(out _);
            ManufacturingLaneCardView card =
                view.GetComponentsInChildren<ManufacturingLaneCardView>(true)
                    .Single(item => item.name == "ShipyardsManufacturingLaneCard");
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");

            card.RequestCurrentItem();

            Assert.IsNull(_facilityActions.ManufacturedItemId);
            Assert.IsNull(_facilityActions.DestinationPlanetId);
        }

        [Test]
        public void OnContextMenuCommandSelected_ManufacturingStopConfirmed_ResetsDestinationToProducerPlanet()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            GameFleet fleet = new GameFleet
            {
                InstanceID = "destination-fleet",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(fleet, _planet.Planet);
            BeginManufacturingDestinationTargeting(view, window);
            _targetingController.TrySelectTarget(new StrategyMissionTarget(_planet, fleet));
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 4, 5, 6, 7),
                null,
                10,
                20
            );
            StrategyMenuCommand stop = new StrategyMenuCommand(
                StrategyMenuAction.Stop,
                "Stop",
                true
            );
            ContextMenuRequest request = new ContextMenuRequest(
                context,
                new IContextMenuCommand[] { stop },
                _controller
            );

            _controller.OnContextMenuCommandSelected(request, stop);
            _facilityActions.ConfirmStopConstruction();
            bool found = _controller.TryGetConstructionDestinationIDs(
                view,
                FacilityWindowTab.Training,
                out string destinationPlanetId,
                out string destinationItemId
            );

            Assert.IsTrue(found);
            Assert.AreEqual(_planet.Planet.InstanceID, destinationPlanetId);
            Assert.IsNull(destinationItemId);
        }

        [Test]
        public void ViewDestroyed_InitializedSession_ReleasesPlanetAssociation()
        {
            FacilityWindowView view = OpenWindow(out UIWindow _);

            UIComponentTestHelper.InvokeLifecycle(view, "OnDestroy");

            Assert.IsNull(_controller.GetPlanet(view));
        }

        /// <summary>
        /// Creates controller.
        /// </summary>
        /// <returns>The created controller.</returns>
        /// <param name="playerRequests">Overrides request completion for deferred-operation tests.</param>
        private FacilityWindowController CreateController(
            IPlayerRequestDispatcher playerRequests = null
        )
        {
            return new FacilityWindowController(
                playerRequests ?? TestPlayerRequests.Create(_session, () => _playerFactionId),
                _constructionController,
                () => _uiContext,
                _targetingController,
                _windowLayer,
                _windowManager,
                (x, y) => new Vector2Int(x + 17, y + 19),
                () => _dirtyCount++,
                instanceId => _game.GetSceneNodeByInstanceID<ISceneNode>(instanceId),
                () => _selectionModifiers
            );
        }

        /// <summary>
        /// Creates construction controller.
        /// </summary>
        /// <returns>The created construction controller.</returns>
        private ConstructionWindowController CreateConstructionController()
        {
            return new ConstructionWindowController(
                _session,
                TestPlayerRequests.Create(_session, () => _playerFactionId),
                () => _uiContext,
                _windowLayer,
                _windowManager,
                (_, _) => Vector2Int.zero,
                () => Vector2Int.zero,
                _ => { },
                () => { },
                instanceId => _game.GetSceneNodeByInstanceID<ISceneNode>(instanceId)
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
            game.Summary.PlayerFactionID = _playerFactionId;
            game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
            return game;
        }

        /// <summary>
        /// Creates planet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <returns>The created planet.</returns>
        private GalaxyMapPlanet CreatePlanet(GameRoot game)
        {
            GalaxyPlanetSector sector = new GalaxyPlanetSector
            {
                InstanceID = "sector",
                DisplayName = "Core Sector",
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet planet = new Planet
            {
                InstanceID = "planet",
                DisplayName = "Corellia",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
            };
            game.AttachNode(planet, sector);
            return new GalaxyMapPlanet(sector, planet, _playerFactionId);
        }

        /// <summary>
        /// Opens window.
        /// </summary>
        /// <param name="window">Receives the window.</param>
        /// <returns>The result of open window.</returns>
        private FacilityWindowView OpenWindow(out UIWindow window)
        {
            window = _controller.Open(_planet, 20, 30, out bool _);
            _windowManager.TryGetWindowView(window, out FacilityWindowView view);
            return view;
        }

        /// <summary>
        /// Begins destination targeting from a manufacturing card.
        /// </summary>
        /// <param name="view">The open facility view.</param>
        /// <param name="window">The open facility window.</param>
        /// <param name="manufacturingTab">The manufacturing tab containing the target card.</param>
        private void BeginManufacturingDestinationTargeting(
            FacilityWindowView view,
            UIWindow window,
            FacilityWindowTab manufacturingTab = FacilityWindowTab.Training
        )
        {
            string cardName = manufacturingTab switch
            {
                FacilityWindowTab.Shipyards => "ShipyardsManufacturingLaneCard",
                FacilityWindowTab.Training => "TrainingManufacturingLaneCard",
                FacilityWindowTab.Construction => "ConstructionManufacturingLaneCard",
                _ => throw new ArgumentOutOfRangeException(
                    nameof(manufacturingTab),
                    manufacturingTab,
                    null
                ),
            };
            ManufacturingLaneCardView card =
                view.GetComponentsInChildren<ManufacturingLaneCardView>(true)
                    .Single(candidate => candidate.name == cardName);
            UIComponentTestHelper.InvokeLifecycle(card, "Awake");
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            PointerEventData pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Right,
            };
            card.GetComponent<UIPointerGestureRelay>().OnPointerDown(pointer);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 4, 5, 6, 7),
                pointer,
                10,
                20
            );
            StrategyMenuCommand destination = FacilityWindowContextMenuBuilder
                .Build(
                    _planet.Planet,
                    FacilityWindowTab.Manufacturing,
                    manufacturingTab,
                    null,
                    _playerFactionId
                )
                .Single(command => command.Action == StrategyMenuAction.Destination);
            ContextMenuRequest request = new ContextMenuRequest(
                context,
                new IContextMenuCommand[] { destination },
                _controller
            );

            _controller.OnContextMenuCommandSelected(request, destination);
        }

        private sealed class ConstructionActions : IConstructionWindowActions
        {
            /// <summary>
            /// Opens construction info.
            /// </summary>
            /// <param name="item">The item.</param>
            public void OpenConstructionInfo(ISceneNode item) { }

            /// <summary>
            /// Opens construction status.
            /// </summary>
            /// <param name="target">The target.</param>
            public void OpenConstructionStatus(StrategyStatusTarget target) { }
        }

        private sealed class FacilityActions : IFacilityWindowActions, IStrategyConfirmationActions
        {
            private Action _onStopConstructionConfirmed;

            public string ManufacturedItemId { get; private set; }

            public string DestinationPlanetId { get; private set; }

            public int DestinationSourceX { get; private set; }

            public int DestinationSourceY { get; private set; }

            public int RefreshCount { get; private set; }

            /// <summary>
            /// Checks whether the retire condition is met.
            /// </summary>
            /// <param name="items">The items.</param>
            /// <returns>True when the retire condition is met; otherwise false.</returns>
            public bool CanRetire(IReadOnlyList<ISceneNode> items) => false;

            /// <summary>
            /// Records a manufactured-item navigation request.
            /// </summary>
            /// <param name="destinationPlanetId">The containing planet identifier.</param>
            /// <param name="manufacturedItemId">The manufactured item identifier.</param>
            /// <param name="sourceX">The source horizontal coordinate.</param>
            /// <param name="sourceY">The source vertical coordinate.</param>
            public void OpenFacilityManufacturedItem(
                string destinationPlanetId,
                string manufacturedItemId,
                int sourceX,
                int sourceY
            )
            {
                DestinationPlanetId = destinationPlanetId;
                ManufacturedItemId = manufacturedItemId;
                DestinationSourceX = sourceX;
                DestinationSourceY = sourceY;
            }

            /// <summary>
            /// Opens facility status.
            /// </summary>
            /// <param name="target">The target.</param>
            public void OpenFacilityStatus(StrategyStatusTarget target) { }

            /// <summary>
            /// Opens facility info.
            /// </summary>
            /// <param name="target">The target.</param>
            public void OpenFacilityInfo(StrategyStatusTarget target) { }

            /// <summary>
            /// Opens mission abort confirmation.
            /// </summary>
            /// <param name="sourceWindow">The source window.</param>
            /// <param name="items">The selected missions.</param>
            public void OpenMissionAbortConfirmWindow(
                UIWindow sourceWindow,
                IReadOnlyList<ISceneNode> items
            ) { }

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
            )
            {
                _onStopConstructionConfirmed = onStopped;
            }

            /// <summary>
            /// Confirms the pending stop-construction request.
            /// </summary>
            public void ConfirmStopConstruction()
            {
                _onStopConstructionConfirmed?.Invoke();
            }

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
            /// Refreshes facility state.
            /// </summary>
            public void RefreshFacilityState()
            {
                RefreshCount++;
            }
        }

        private sealed class ManufacturingTrackingActions : IIdleBarManufacturingTrackingActions
        {
            public bool IsIdleBarEnabled => true;

            public Planet LastPlanet { get; private set; }

            public ManufacturingType LastType { get; private set; }

            /// <summary>
            /// Reports whether a planetary manufacturing lane is tracked.
            /// </summary>
            /// <param name="planet">The planet containing the manufacturing lane.</param>
            /// <param name="type">The manufacturing lane type.</param>
            /// <returns>Always true for this test action recorder.</returns>
            public bool IsIdleBarTracked(Planet planet, ManufacturingType type) => true;

            /// <summary>
            /// Records the planetary manufacturing lane whose tracking state changed.
            /// </summary>
            /// <param name="planet">The planet containing the manufacturing lane.</param>
            /// <param name="type">The manufacturing lane type.</param>
            public void ToggleIdleBarTracking(Planet planet, ManufacturingType type)
            {
                LastPlanet = planet;
                LastType = type;
            }
        }
    }
}
