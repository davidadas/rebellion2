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
        private TargetingRequest _dragRequest;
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
            _dragRequest = null;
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
                (window, _, request) =>
                {
                    _dragStartWindow = window;
                    _dragRequest = request;
                },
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
        public void TryGetConstructionDestinationIDs_ProjectedSystem_KeepsPlanetTarget()
        {
            Planet target = new()
            {
                InstanceID = "dest",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
            };
            _game.AttachNode(target, _planet.PlanetSector);
            GameFleet fleet = new() { InstanceID = "source", OwnerInstanceID = _playerFactionId };
            _game.AttachNode(fleet, _planet.Planet);
            CapitalShip ship = new()
            {
                InstanceID = "ship",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _game.AttachNode(ship, fleet);
            _planet.Planet.AddToManufacturingQueue(ship);
            Assert.IsTrue(
                _session
                    .GetService<ManufacturingCommands>()
                    .RetargetManufacturingDestination(
                        _planet.Planet,
                        ManufacturingType.Ship,
                        target,
                        _playerFactionId
                    ),
                "retarget"
            );
            var view = OpenWindow(out _);
            Assert.IsTrue(
                _controller.TryGetConstructionDestinationIDs(
                    view,
                    FacilityWindowTab.Shipyards,
                    out string planet,
                    out string item
                )
            );
            Assert.AreEqual("dest", planet);
            Assert.IsNull(item, "planet target became fleet");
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
                    (_, _, _) => { },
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

        [TestCase(false)]
        [TestCase(true)]
        public void ManufacturingDrag_PlanetDetails_RedirectsOrderAndPreservesProgress(
            bool onMissionRow
        )
        {
            Planet destination = new()
            {
                InstanceID = "destination",
                DisplayName = "Kessel",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            _game.AttachNode(destination, _planet.PlanetSector);
            GalaxyMapPlanet projection = new(_planet.PlanetSector, destination, _playerFactionId);
            UIWindow otherWindow = _controller.Open(projection, 300, 30, out _);
            Assert.IsTrue(
                _windowManager.TryGetWindowView(otherWindow, out FacilityWindowView other)
            );
            Building order = new()
            {
                InstanceID = "order",
                OwnerInstanceID = _playerFactionId,
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 7,
                ConstructionCost = 20,
            };
            _planet.Planet.EnergyCapacity = 10;
            _game.AttachNode(order, _planet.Planet);
            _planet.Planet.ManufacturingQueue[ManufacturingType.Building] =
                new List<IManufacturable> { order };
            FacilityWindowView view = OpenWindow(out UIWindow window);
            ManufacturingLaneCardView card = GetLane(view, window, 2);
            PointerEventData pointer = new(null) { eligibleForClick = true };

            card.GetComponent<UIPointerGestureRelay>().OnPointerDown(pointer);
            Assert.AreSame(window, _dragStartWindow);
            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.AreEqual(
                StrategyMenuAction.Destination,
                ((IStrategyTargetingSource)_dragRequest.Source).Action
            );
            Assert.IsTrue(_controller.TryGetDragPreview(window, 10, 20, out DragPreview preview));
            Assert.IsTrue(preview.HasDrawableImages);
            Assert.AreEqual(new RectInt(4, 10, 28, 15), preview.Images[0].Bounds);
            Assert.AreEqual(3, preview.HotspotX);
            Assert.AreEqual(3, preview.HotspotY);
            card.OnDrag(pointer);
            Assert.IsFalse(pointer.eligibleForClick);
            Assert.AreEqual(1, _dragMoveCount);
            _targetingController.Begin(_dragRequest);
            if (onMissionRow)
            {
                var mission = new Rebellion.Game.Missions.DiplomacyMission
                {
                    InstanceID = "mission",
                };
                _game.AttachNode(mission, destination);
                Assert.IsTrue(
                    _targetingController.TrySelectTarget(
                        new StrategyMissionTarget(projection, mission)
                    )
                );
            }
            else
                other.OnDrop(pointer);
            card.OnEndDrag(pointer);

            Assert.AreEqual(1, _dragEndCount);
            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.AreSame(destination, order.GetParentOfType<Planet>());
            Assert.AreEqual(7, order.ManufacturingProgress);
            Assert.AreSame(
                order,
                _planet.Planet.ManufacturingQueue[ManufacturingType.Building].Single()
            );
            Assert.AreEqual(1, _facilityActions.RefreshCount);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void ManufacturingDrag_SelectedIdleLanes_RetargetsOnlyCapturedLanes(
            bool holdControl,
            bool useMenu
        )
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            ManufacturingLaneCardView first = GetLane(view, window, 0);
            ManufacturingLaneCardView second =
                view.GetComponentsInChildren<ManufacturingLaneCardView>(true)
                    .Single(c => c.Index == 1);
            PointerEventData pointer = new(null);
            UIPointerGestureRelay ship = first.GetComponent<UIPointerGestureRelay>();
            UIPointerGestureRelay troop = second.GetComponent<UIPointerGestureRelay>();
            ship.OnPointerDown(pointer);
            ship.OnPointerClick(pointer);
            _selectionModifiers = new SelectionModifierState(true, false);
            troop.OnPointerDown(pointer);
            troop.OnPointerClick(pointer);
            if (!holdControl)
                _selectionModifiers = default;
            _dragRequest = null;
            if (useMenu)
                BeginManufacturingDestinationTargeting(view, window, FacilityWindowTab.Shipyards);
            else
            {
                ship.OnPointerDown(pointer);
                Assert.IsNotNull(_dragRequest);
                _targetingController.Begin(_dragRequest);
            }
            Assert.IsTrue(_controller.TryGetDragPreview(window, 10, 20, out DragPreview preview));
            Assert.AreEqual(4, preview.Images.Count);
            Assert.AreSame(preview.Images[0].Texture, preview.Images[2].Texture);
            Assert.AreSame(preview.Images[1].Texture, preview.Images[3].Texture);
            Assert.AreEqual(new RectInt(5, 13, 28, 15), preview.Images[2].Bounds);
            _controller.ClearSelection(view);
            GameFleet fleet = new() { InstanceID = "fleet", OwnerInstanceID = _playerFactionId };
            _game.AttachNode(fleet, _planet.Planet);
            Assert.IsTrue(
                _targetingController.TrySelectTarget(new StrategyMissionTarget(_planet, fleet))
            );

            foreach (
                FacilityWindowTab tab in new[]
                {
                    FacilityWindowTab.Shipyards,
                    FacilityWindowTab.Training,
                    FacilityWindowTab.Construction,
                }
            )
            {
                Assert.IsTrue(
                    _controller.TryGetConstructionDestinationIDs(
                        view,
                        tab,
                        out _,
                        out string itemId
                    )
                );
                Assert.AreEqual(
                    tab == FacilityWindowTab.Construction ? null : fleet.InstanceID,
                    itemId
                );
            }
            Assert.AreEqual(1, _facilityActions.RefreshCount);
        }

        [Test]
        public void ManufacturingClick_ControlOnSelectedLane_RemovesOnlyOnRelease()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            UIPointerGestureRelay relay = GetLane(view, window, 0)
                .GetComponent<UIPointerGestureRelay>();
            PointerEventData pointer = new(null);
            relay.OnPointerDown(pointer);
            relay.OnPointerClick(pointer);
            _selectionModifiers = new SelectionModifierState(true, false);
            relay.OnPointerDown(pointer);
            Assert.IsTrue(_controller.TryGetDragPreview(window, 0, 0, out _));
            _selectionModifiers = default;
            relay.OnPointerClick(pointer);
            Assert.IsFalse(_controller.TryGetDragPreview(window, 0, 0, out _));
        }

        [Test]
        public void ManufacturingDrag_ProducerReboundBeforeDrop_CannotRedirectReplacement()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            GetLane(view, window, 0)
                .GetComponent<UIPointerGestureRelay>()
                .OnPointerDown(new PointerEventData(null));
            _targetingController.Begin(_dragRequest);
            Planet replacement = new()
            {
                InstanceID = "replacement",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(replacement, _planet.PlanetSector);
            _controller.ReconcileWindow(
                view,
                new GalaxyMapPlanet(_planet.PlanetSector, replacement, _playerFactionId)
            );
            _targetingController.TrySelectTarget(new StrategyMissionTarget(_planet, null));
            Assert.IsNull(replacement.GetManufacturingDestinationID(ManufacturingType.Ship));
            Assert.AreEqual(0, _facilityActions.RefreshCount);
        }

        [Test]
        public void ManufacturingDrag_ForeignProducer_DoesNotStart()
        {
            _planet.Planet.OwnerInstanceID = "FNEMP1";
            FacilityWindowView view = OpenWindow(out UIWindow window);
            ManufacturingLaneCardView card = GetLane(view, window, 0);
            card.GetComponent<UIPointerGestureRelay>().OnPointerDown(new PointerEventData(null));

            Assert.IsNull(_dragStartWindow);
            Assert.IsFalse(_targetingController.IsTargeting);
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
            first.OnPointerClick(pointer);
            ManufacturingType? expected = _controller.GetStatusTarget(view).ManufacturingType;
            Assert.IsNotNull(expected);
            _selectionModifiers = new SelectionModifierState(true, false);
            second.OnPointerDown(pointer);
            second.OnPointerClick(pointer);
            Assert.IsNull(_controller.GetSelectedStatusTarget(view));

            second.OnPointerDown(pointer);
            second.OnPointerClick(pointer);
            Assert.AreEqual(expected, _controller.GetSelectedStatusTarget(view).ManufacturingType);
            Assert.AreNotEqual(expected, _controller.GetStatusTarget(view).ManufacturingType);

            first.OnPointerDown(pointer);
            first.OnPointerClick(pointer);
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

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void ManufacturingDrag_Overlay_PreservesLayersAndReleasesHitArea(int count)
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            GetLane(view, window, 0);
            StrategyOverlayView overlay = _rootObject.GetComponentInChildren<StrategyOverlayView>(
                true
            );
            UIComponentTestHelper.InvokeLifecycle(overlay, "Awake");
            PointerEventData pointer = new(null);
            _selectionModifiers = new SelectionModifierState(true, false);
            foreach (
                var card in view.GetComponentsInChildren<ManufacturingLaneCardView>(true)
                    .Take(count)
            )
            {
                var relay = card.GetComponent<UIPointerGestureRelay>();
                relay.OnPointerDown(pointer);
                relay.OnPointerClick(pointer);
            }
            Assert.IsTrue(_controller.TryGetDragPreview(window, 10, 20, out DragPreview preview));
            overlay.Render(new StrategyOverlayRenderData(null, preview, 100, 80));
            var layers = overlay
                .GetComponentsInChildren<UnityEngine.UI.RawImage>(true)
                .Where(image =>
                    image.gameObject.activeSelf
                    && preview.Images.Any(layer => layer.Texture == image.texture)
                )
                .ToArray();
            Assert.AreEqual(2 * count, layers.Length);
            for (int index = 0; index < layers.Length; index++)
            {
                var image = layers[index];
                var layer = preview.Images[index];
                RectInt expected = layer.Bounds;
                expected.position += new Vector2Int(97, 77);
                Assert.AreEqual(expected, UILayout.GetSourceRect(image.rectTransform));
                Assert.AreSame(layer.Texture, image.texture);
                Assert.IsFalse(image.raycastTarget);
                Assert.AreEqual(Color.white, image.color);
            }
            overlay.Render(null);
            Assert.IsTrue(layers.All(image => !image.gameObject.activeSelf));
        }

        [Test]
        public async Task ManufacturingDrag_ThreeLanes_SubmitsOnceBeforeWindowClosesAsync()
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            _controller.Initialize(
                _facilityActions,
                _facilityActions,
                _trackingActions,
                (_, _, request) => _dragRequest = request,
                _ => { },
                _ => { }
            );
            FacilityWindowView view = OpenWindow(out UIWindow window);
            ManufacturingLaneCardView first = GetLane(view, window, 0);
            PointerEventData pointer = new(null);
            _selectionModifiers = new SelectionModifierState(true, false);
            foreach (var card in view.GetComponentsInChildren<ManufacturingLaneCardView>(true))
            {
                var relay = card.GetComponent<UIPointerGestureRelay>();
                relay.OnPointerDown(pointer);
                relay.OnPointerClick(pointer);
            }
            _selectionModifiers = default;
            first.GetComponent<UIPointerGestureRelay>().OnPointerDown(pointer);
            Assert.IsTrue(_controller.TryGetDragPreview(window, 10, 20, out DragPreview preview));
            Assert.AreEqual(6, preview.Images.Count);
            Assert.AreEqual(new RectInt(7, 16, 28, 15), preview.Images[4].Bounds);
            _targetingController.Begin(_dragRequest);
            _targetingController.TrySelectTarget(new StrategyMissionTarget(_planet, null));
            var submitted = (RetargetManufacturingRequest)dispatcher.Requests.Single();
            Assert.AreEqual(ManufacturingType.Ship, submitted.ManufacturingType);
            CollectionAssert.AreEqual(
                new[] { ManufacturingType.Troop, ManufacturingType.Building },
                submitted.AdditionalTypes
            );
            _windowManager.DestroyWindow(window);
            completion.SetResult(new PlayerRequestOutcome(true));
            await Task.Yield();
            Assert.AreEqual(1, dispatcher.Requests.Count);
            Assert.AreEqual(1, _facilityActions.RefreshCount);
        }

        [Test]
        public void IdleConstruction_DropOnFleet_RejectsOnce()
        {
            FacilityWindowView view = OpenWindow(out UIWindow window);
            GameFleet fleet = new() { InstanceID = "fleet", OwnerInstanceID = _playerFactionId };
            _game.AttachNode(fleet, _planet.Planet);
            BeginManufacturingDestinationTargeting(view, window, FacilityWindowTab.Construction);
            _targetingController.TrySelectTarget(new StrategyMissionTarget(_planet, fleet));
            Assert.AreEqual(1, _facilityActions.RejectionCount);
            Assert.AreEqual(0, _facilityActions.RefreshCount);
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
            _windowManager.DestroyWindow(window);
            view = OpenWindow(out _);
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
                ManufacturingStatus = ManufacturingStatus.Complete,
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
                (_, _, _) => { },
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
                instanceId =>
                    _game.GetSceneNodeByInstanceID<ISceneNode>(instanceId) is Planet p
                        ? (ISceneNode)p.CreateCopy()
                        : _game.GetSceneNodeByInstanceID<ISceneNode>(instanceId),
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
        /// Binds and renders a manufacturing overview for pointer gestures.
        /// </summary>
        /// <param name="view">The facility view.</param>
        /// <param name="window">The owning window.</param>
        /// <param name="index">The lane to return.</param>
        /// <returns>The authored lane card.</returns>
        private ManufacturingLaneCardView GetLane(
            FacilityWindowView view,
            UIWindow window,
            int index
        )
        {
            ManufacturingLaneCardView[] cards =
                view.GetComponentsInChildren<ManufacturingLaneCardView>(true);
            foreach (ManufacturingLaneCardView card in cards)
                UIComponentTestHelper.InvokeLifecycle(card, "Awake");
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            view.InitializeContent(TestContent.Assets);
            _controller.RenderWindow(view, window);
            return cards.Single(card => card.Index == index);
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

            public int RejectionCount { get; private set; }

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

            /// <summary>
            /// Records the rejected order for assertions.
            /// </summary>
            public void RejectFacilityOrder() => RejectionCount++;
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
