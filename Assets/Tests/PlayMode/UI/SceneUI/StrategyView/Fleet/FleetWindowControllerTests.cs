using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Fleet
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class FleetWindowControllerTests
    {
        private const string _opposingFactionId = "FNEMP1";
        private const string _playerFactionId = "FNALL1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private FleetWindowController _controller;
        private TestActions _actions;
        private int _dirtyCount;
        private int _selectionRouteRenderCount;
        private GameRoot _game;
        private GameSession _session;
        private SelectionModifierState _selectionModifiers;
        private GameFleet _fleet;
        private Officer _officer;
        private GalaxyMapPlanet _planet;
        private GameObject _rootObject;
        private StrategyFleetCommandController _fleetCommandController;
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
            CreateFixture();
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            DestroyFixture();
        }

        [UnityTest]
        public IEnumerator OnContextMenuCommandSelected_OlderRenameCompletes_PreservesNewRename()
        {
            yield return VerifyDeferredRename(true);
        }

        [UnityTest]
        public IEnumerator RenderWindow_SubmittedRenamePendingOrRejected_KeepsInputClosed()
        {
            yield return VerifyDeferredRename(false);
        }

        [UnityTest]
        public IEnumerator DestroyWindow_RenameActive_ReleasesWindowWithoutErrors()
        {
            BeginFleetRename();
            FleetWindowView view = _windowManager.FindWindowView<FleetWindowView>(_ => true);
            UIWindow window = view.GetComponent<UIWindow>();
            _controller.RenderWindow(view, window, true);
            Assert.IsTrue(view.GetComponentInChildren<TMP_InputField>(true).gameObject.activeSelf);

            _windowManager.DestroyWindow(window);
            yield return null;

            Assert.IsTrue(view == null);
            Assert.IsEmpty(_windowManager.Windows);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void Constructor_NullFleetCommandController_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new FleetWindowController(
                    null,
                    TestPlayerRequests.Create(_session, () => _playerFactionId),
                    () => _uiContext,
                    _targetingController,
                    _windowLayer,
                    _windowManager,
                    (_, _) => Vector2Int.zero,
                    () => { }
                )
            );
        }

        [Test]
        public void Initialize_NullWindowActions_ThrowsArgumentNullException()
        {
            TestActions actions = new TestActions();

            Assert.Throws<ArgumentNullException>(() =>
                _controller.Initialize(
                    null,
                    actions,
                    actions,
                    actions,
                    (_, _) => { },
                    _ => { },
                    _ => { }
                )
            );
        }

        [Test]
        public void TryInitializeWindow_BeforeInitialize_ThrowsInvalidOperationException()
        {
            FleetWindowController controller = CreateController();
            FleetWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.FleetWindowPrefab,
                _rootObject.transform
            );
            UIWindow window = view.GetComponent<UIWindow>();

            Assert.Throws<InvalidOperationException>(() =>
                controller.TryInitializeWindow(view, window, _planet)
            );
        }

        [Test]
        public void TryInitializeWindow_NullPlanet_ReturnsFalse()
        {
            FleetWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.FleetWindowPrefab,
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
            Assert.AreEqual($"FleetWindow-{_planet.Planet.GetDisplayName()}", window.Content.name);
            Assert.AreEqual(new Vector2Int(37, 49), new Vector2Int(window.X, window.Y));
            Assert.IsFalse(window.Modal);
            Assert.AreEqual(1, _dirtyCount);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out FleetWindowView view));
            Assert.AreSame(_planet, _controller.GetPlanet(view));
            Assert.AreEqual(0, _controller.GetSelectedFleetIndex(view));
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
        public void SelectTarget_ContainedOfficer_SelectsFleetAndPersonnelTab()
        {
            FleetWindowView view = OpenWindow(out UIWindow _);

            bool selected = _controller.SelectTarget(view, _officer);

            Assert.IsTrue(selected);
            Assert.AreEqual(FleetWindowTab.Personnel, _controller.GetActiveTab(view));
            Assert.AreEqual(0, _controller.GetSelectedFleetIndex(view));
        }

        [Test]
        public void ClearSelection_PopulatedFleet_PreservesRequiredFleetSelection()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.SelectTarget(view, _officer);

            _controller.ClearSelection(window);

            Assert.AreEqual(0, _controller.GetSelectedFleetIndex(view));
            Assert.AreEqual(FleetWindowTab.Personnel, _controller.GetActiveTab(view));
        }

        [Test]
        public void WindowDrop_ActiveTargeting_SelectsCurrentFleet()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));

            view.OnDrop(new PointerEventData(null));

            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(_fleet, target.Item);
            Assert.AreSame(_fleet, target.GetMoveDestination());
        }

        [Test]
        public void OnDrop_EmbarkedUnitCard_SelectsContainingFleet()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.SelectTarget(view, _officer);
            _controller.RenderWindow(view, window, true);
            StrategyUnitCardView card = view.GetComponentsInChildren<StrategyUnitCardView>()
                .Single();
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(
                CreateTargetingRequest(window, StrategyMenuAction.Move, receiver)
            );

            card.GetComponent<UIPointerGestureRelay>().OnDrop(new PointerEventData(null));

            Assert.IsFalse(_targetingController.IsTargeting);
            StrategyMissionTarget target = receiver.Target as StrategyMissionTarget;
            Assert.IsNotNull(target);
            Assert.AreSame(_officer, target.Item);
            Assert.AreSame(_fleet, target.GetMoveDestination());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TrySelectTarget_FleetRowPointer_SelectsExactFleet(bool mission)
        {
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            FleetListRowView row = view.GetComponentsInChildren<FleetListRowView>(true)
                .Single(item => item.Index == 0 && item.gameObject.activeInHierarchy);
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(
                mission
                    ? CreateTargetingRequest(window, StrategyMenuAction.CreateMission, receiver)
                    : new TargetingRequest("Target", null, receiver)
            );
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerCurrentRaycast = new RaycastResult
                {
                    gameObject = row.NameTextField.gameObject,
                },
            };

            bool selected = _controller.TrySelectTarget(view, eventData);

            Assert.IsTrue(selected);
            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(_fleet, target.Item);
        }

        [Test]
        public void TrySelectTarget_CreateMissionCapitalShipPointer_SelectsExactShip()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            CapitalShip ship = _fleet.GetChildren<CapitalShip>().Single();
            StrategyUnitCardView card = view.GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(item => item.gameObject.activeInHierarchy);
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(
                CreateTargetingRequest(window, StrategyMenuAction.CreateMission, receiver)
            );
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerCurrentRaycast = new RaycastResult
                {
                    gameObject = card.NameTextField.gameObject,
                },
            };

            bool selected = _controller.TrySelectTarget(view, eventData);

            Assert.IsTrue(selected);
            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(ship, target.Item);
        }

        [Test]
        public void TrySelectTarget_CreateMissionStarfighterPointer_SelectsExactStarfighter()
        {
            CapitalShip ship = _fleet.GetChildren<CapitalShip>().Single();
            ship.StarfighterCapacity = 1;
            Starfighter starfighter = new Starfighter
            {
                InstanceID = "starfighter",
                DisplayName = "Starfighter",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(starfighter, ship);
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.SelectTarget(view, starfighter);
            _controller.RenderWindow(view, window, true);
            StrategyUnitCardView card = view.GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(item => item.gameObject.activeInHierarchy);
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(
                CreateTargetingRequest(window, StrategyMenuAction.CreateMission, receiver)
            );
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerCurrentRaycast = new RaycastResult
                {
                    gameObject = card.NameTextField.gameObject,
                },
            };

            bool selected = _controller.TrySelectTarget(view, eventData);

            Assert.IsTrue(selected);
            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(starfighter, target.Item);
        }

        [Test]
        public void TrySelectTarget_DestinationDetailPanelPointer_SelectsDisplayedFleet()
        {
            GameFleet secondFleet = CreateFleet("second-fleet", "Second Fleet", out _);
            _planet.Planet.AddChild(secondFleet);
            AttachFleetGraph(_planet.Planet, secondFleet);
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.SelectTarget(view, secondFleet);
            _controller.RenderWindow(view, window, true);
            RectTransform detailPanel =
                view.transform.Find("DetailBackgroundImage") as RectTransform;
            Vector2 screenPosition = RectTransformUtility.WorldToScreenPoint(
                null,
                detailPanel.TransformPoint(detailPanel.rect.center)
            );
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(
                CreateTargetingRequest(window, StrategyMenuAction.Destination, receiver)
            );
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = screenPosition,
            };

            bool selected = _controller.TrySelectTarget(view, eventData);

            Assert.IsTrue(selected);
            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(secondFleet, target.Item);
        }

        [Test]
        public void TrySelectTarget_CreateMissionDetailPanelPointer_SelectsPlanet()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            RectTransform detailPanel =
                view.transform.Find("DetailBackgroundImage") as RectTransform;
            Vector2 screenPosition = RectTransformUtility.WorldToScreenPoint(
                null,
                detailPanel.TransformPoint(detailPanel.rect.center)
            );
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(
                CreateTargetingRequest(window, StrategyMenuAction.CreateMission, receiver)
            );
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = screenPosition,
            };

            bool selected = _controller.TrySelectTarget(view, eventData);

            Assert.IsTrue(selected);
            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(_planet.Planet, target.Item);
        }

        [Test]
        public void WindowDrop_WithoutSelectedFleet_SelectsRepresentedPlanet()
        {
            _planet.Planet.RemoveChildren<GameFleet>(_ => true);
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));

            view.OnDrop(new PointerEventData(null));

            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(_planet.Planet, target.Item);
            Assert.AreSame(_planet.Planet, target.GetMoveDestination());
        }

        [Test]
        public void RenderWindow_AfterAllFleetsRemoved_ClearsSelectedFleetDetails()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);

            foreach (GameFleet fleet in _planet.Planet.GetChildren<GameFleet>().ToList())
                _game.DeleteNode(fleet);
            _controller.RenderWindow(view, window, true);

            Assert.AreEqual(-1, _controller.GetSelectedFleetIndex(view));
        }

        [Test]
        public void RenderWindow_EighteenFleets_ShowsUsableFleetListScrollbar()
        {
            _windowManager.SetContentSource(TestContent.Assets);
            for (int index = 2; index <= 18; index++)
            {
                GameFleet fleet = CreateFleet($"fleet-{index}", $"Fleet {index}", out _);
                _planet.Planet.AddChild(fleet);
                AttachFleetGraph(_planet.Planet, fleet);
            }
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);

            FleetListRowView[] rows = view.GetComponentsInChildren<FleetListRowView>(true)
                .Where(row => row.gameObject.activeInHierarchy)
                .ToArray();
            ScrollAreaView scrollArea = rows[0].GetComponentInParent<ScrollAreaView>();
            Scrollbar scrollbar = scrollArea.GetComponentInChildren<Scrollbar>(true);
            PointerEventData scroll = new PointerEventData(null)
            {
                scrollDelta = new Vector2(0f, -1f),
            };

            scrollArea.RelayScroll(scroll);
            for (int frame = 0; frame < 30; frame++)
                scrollArea.AdvanceScroll(0.04f);

            Assert.AreEqual(18, rows.Length);
            Assert.IsTrue(scrollbar.gameObject.activeInHierarchy);
            Assert.IsNotNull(scrollbar.handleRect.GetComponent<RawImage>().texture);
            Assert.Greater(scrollArea.ContentRoot.anchoredPosition.y, 0f);
        }

        [Test]
        public void FleetListDrop_ActiveTargeting_SelectsRepresentedPlanet()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));
            ScrollAreaView fleetScrollArea = view.GetComponentsInChildren<FleetListRowView>(true)
                .Single(item => item.gameObject.activeInHierarchy)
                .GetComponentInParent<ScrollAreaView>();

            fleetScrollArea.RelayDrop(new PointerEventData(null));

            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(_planet.Planet, target.Item);
            Assert.AreSame(_planet.Planet, target.GetMoveDestination());
        }

        [Test]
        public void DetailItemDrop_ActiveTargeting_SelectsDroppedItem()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));
            StrategyUnitCardView item = view.GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(candidate => candidate.gameObject.activeInHierarchy);

            item.GetComponent<UIPointerGestureRelay>().OnDrop(new PointerEventData(null));

            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            StrategyMissionTarget target = (StrategyMissionTarget)receiver.Target;
            CapitalShip ship = _fleet.GetChildren<CapitalShip>().Single();
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(ship, target.Item);
            Assert.AreSame(ship, target.GetMoveDestination());
        }

        [Test]
        public void FleetRowPress_UnselectedFleetLabel_StartsDragOnFirstGesture()
        {
            GameFleet secondFleet = CreateFleet("second-fleet", "Second Fleet", out _);
            _planet.Planet.AddChild(secondFleet);
            AttachFleetGraph(_planet.Planet, secondFleet);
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
                _ => { },
                _ => { }
            );
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            FleetListRowView row = view.GetComponentsInChildren<FleetListRowView>(true)
                .Single(item => item.Index == 1 && item.gameObject.activeInHierarchy);

            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerId = 1,
                pressPosition = new Vector2(20, 30),
                pointerCurrentRaycast = new RaycastResult
                {
                    gameObject = row.NameTextField.gameObject,
                },
                pointerPressRaycast = new RaycastResult
                {
                    gameObject = row.NameTextField.gameObject,
                },
            };

            row.GetComponent<UIPointerGestureRelay>().OnPointerDown(eventData);

            Assert.AreSame(window, draggedWindow);
            Assert.AreSame(eventData, draggedEvent);
            Assert.AreEqual(1, _controller.GetSelectedFleetIndex(view));
            CollectionAssert.AreEqual(
                new ISceneNode[] { secondFleet },
                _controller.GetContextItems(window)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FleetRowRelease_CompletedClick_PreservesExpectedSelection(
            bool releaseShiftBeforeMouseUp
        )
        {
            GameFleet secondFleet = CreateFleet("second-fleet", "Second Fleet", out _);
            _planet.Planet.AddChild(secondFleet);
            AttachFleetGraph(_planet.Planet, secondFleet);
            int completedDragCount = 0;
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (_, _) => { },
                _ => { },
                _ => completedDragCount++
            );
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            FleetListRowView row = view.GetComponentsInChildren<FleetListRowView>(true)
                .Single(item => item.Index == 1 && item.gameObject.activeInHierarchy);

            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerCurrentRaycast = new RaycastResult
                {
                    gameObject = row.NameTextField.gameObject,
                },
                pointerPressRaycast = new RaycastResult
                {
                    gameObject = row.NameTextField.gameObject,
                },
            };
            UIPointerGestureRelay pointerGestures = row.GetComponent<UIPointerGestureRelay>();

            if (releaseShiftBeforeMouseUp)
                _selectionModifiers = new SelectionModifierState(false, true);
            pointerGestures.OnPointerDown(eventData);
            _selectionModifiers = default;
            pointerGestures.OnPointerClick(eventData);

            CollectionAssert.AreEquivalent(
                releaseShiftBeforeMouseUp
                    ? new[] { _fleet.InstanceID, secondFleet.InstanceID }
                    : new[] { secondFleet.InstanceID },
                _controller.GetSelectedFleetInstanceIds()
            );
            Assert.AreEqual(1, _controller.GetSelectedFleetIndex(view));
            Assert.AreEqual(1, _dirtyCount);
            Assert.AreEqual(1, _selectionRouteRenderCount);
            Assert.AreEqual(1, completedDragCount);
        }

        [Test]
        public void FleetRowDoubleClick_CollapsedFleet_TogglesCapitalShipRowsAndTargetsShip()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.SelectTarget(view, _officer);

            _controller.RenderWindow(view, window, true);
            FleetListRowView row = view.GetComponentsInChildren<FleetListRowView>(true)
                .Single(item => item.Index == 0 && item.gameObject.activeInHierarchy);

            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                clickCount = 2,
            };

            row.GetComponent<UIPointerGestureRelay>().OnPointerDown(eventData);
            row.GetComponent<UIPointerGestureRelay>().OnPointerClick(eventData);
            _controller.RenderWindow(view, window, true);

            Assert.AreEqual(0, _controller.GetSelectedFleetIndex(view));
            Assert.AreEqual(FleetWindowTab.Personnel, _controller.GetActiveTab(view));
            Assert.AreEqual(
                "Fleet Officer",
                view.GetComponentsInChildren<StrategyUnitCardView>(true)
                    .Single(item => item.gameObject.activeInHierarchy)
                    .NameTextField.text
            );
            FleetListRowView[] expandedRows = view.GetComponentsInChildren<FleetListRowView>(true)
                .Where(item => item.gameObject.activeInHierarchy)
                .OrderBy(item => item.Index)
                .ToArray();
            Assert.AreEqual(2, expandedRows.Length);
            Assert.IsFalse(expandedRows[0].IsCapitalShip);
            Assert.IsTrue(expandedRows[1].IsCapitalShip);
            Assert.AreEqual("Capital Ship", expandedRows[1].NameTextField.text);

            CapitalShip ship = _fleet.GetChildren<CapitalShip>().Single();
            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));
            expandedRows[1].GetComponent<UIPointerGestureRelay>().OnDrop(eventData);

            Assert.AreSame(ship, ((StrategyMissionTarget)receiver.Target).Item);

            row.GetComponent<UIPointerGestureRelay>().OnPointerDown(eventData);
            row.GetComponent<UIPointerGestureRelay>().OnPointerClick(eventData);
            _controller.RenderWindow(view, window, true);

            Assert.AreEqual(
                1,
                view.GetComponentsInChildren<FleetListRowView>(true)
                    .Count(item => item.gameObject.activeInHierarchy)
            );
        }

        [Test]
        public void DetailItemRelease_ActiveTargeting_SelectsExactItemAndCompletesDrag()
        {
            int completedDragCount = 0;
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (_, _) => { },
                _ => { },
                _ => completedDragCount++
            );
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            CapitalShip ship = _fleet.GetChildren<CapitalShip>().Single();
            StrategyUnitCardView card = view.GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(item => item.gameObject.activeInHierarchy);

            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
            };

            card.GetComponent<UIPointerGestureRelay>().OnPointerDown(eventData);
            card.GetComponent<UIPointerGestureRelay>().OnPointerClick(eventData);

            Assert.AreEqual(1, completedDragCount);
            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            Assert.AreSame(ship, ((StrategyMissionTarget)receiver.Target).Item);
        }

        [Test]
        public void FleetRowRelease_RepeatingTargeting_SelectsFleetOnceAndCompletesDrag()
        {
            int completedDragCount = 0;
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (_, _) => { },
                _ => { },
                _ => completedDragCount++
            );
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            FleetListRowView row = view.GetComponentsInChildren<FleetListRowView>(true)
                .Single(item => item.gameObject.activeInHierarchy);

            RecordingTargetingReceiver receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(
                new TargetingRequest("Target", null, receiver, remainsActiveAfterSelection: true)
            );
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
            };

            row.GetComponent<UIPointerGestureRelay>().OnPointerDown(eventData);
            row.GetComponent<UIPointerGestureRelay>().OnPointerClick(eventData);

            Assert.AreEqual(1, completedDragCount);
            Assert.IsTrue(_targetingController.IsTargeting);
            Assert.AreEqual(1, receiver.SelectedCount);
            Assert.IsInstanceOf<StrategyMissionTarget>(receiver.Target);
            Assert.AreSame(_fleet, ((StrategyMissionTarget)receiver.Target).Item);
        }

        [Test]
        public void ReconcileWindow_FreshProjection_RebindsPlanetAndTargetByIdentity()
        {
            FleetWindowView view = OpenWindow(out UIWindow _);
            _controller.SelectTarget(view, _officer);
            GameFleet freshFleet = CreateFleet(
                _fleet.InstanceID,
                "Fresh Fleet",
                out Officer freshOfficer
            );
            Planet freshPlanetNode = new Planet
            {
                InstanceID = _planet.Planet.InstanceID,
                DisplayName = "Fresh Planet",
            };
            freshPlanetNode.AddChild(freshFleet);
            AttachFleetGraph(freshPlanetNode, freshFleet);
            GalaxyMapPlanet freshPlanet = new GalaxyMapPlanet(
                new GalaxyPlanetSector { InstanceID = "fresh-sector" },
                freshPlanetNode,
                _playerFactionId
            );

            _controller.ReconcileWindow(view, freshPlanet);

            Assert.AreSame(freshPlanet, _controller.GetPlanet(view));
            Assert.AreEqual(0, _controller.GetSelectedFleetIndex(view));
            Assert.IsTrue(_controller.SelectTarget(view, freshOfficer));
        }

        [Test]
        public void TryCreateContextMenu_NoContextItem_ReturnsDisabledInformationCommands()
        {
            OpenWindow(out UIWindow window);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 177, 188, 4, 5, 6, 7),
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
            Assert.IsTrue(
                request.Commands.Cast<StrategyMenuCommand>().All(command => !command.Enabled)
            );
        }

        [Test]
        public void MissionShortcut_FleetOfficerSelected_IgnoresFleetRowUnderPointer()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            Assert.IsTrue(_controller.SelectTarget(view, _officer));
            _controller.RenderWindow(view, window, true);
            StrategyContextMenuPresenter presenter =
                UIComponentTestHelper.InstantiatePrefabComponent<StrategyContextMenuPresenter>(
                    _strategyViewPrefabPath
                );
            presenter.transform.SetParent(_rootObject.transform, false);
            var router = new StrategyContextMenuRouter(
                presenter,
                new ContextMenuController(),
                _windowManager,
                new IStrategyContextMenuProvider[] { _controller }
            );
            PointerEventData pointer = CreateFleetPointerEvent(view);

            Assert.IsTrue(
                router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.CreateMission)
            );
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            Assert.AreSame(_officer, source.Items.Single());
            _targetingController.Cancel();

            _planet.Planet.RemoveChild(_fleet);
            _controller.ReconcileWindow(view, _planet);
            Assert.IsFalse(
                router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.CreateMission)
            );
            Assert.IsFalse(_targetingController.IsTargeting);
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void Targeting_ReplacedFleetDuringClick_DoesNotTargetReusedControl(
            bool row,
            bool redraw
        )
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window, true);
            GameObject control = row
                ? view.GetComponentInChildren<FleetListRowView>().gameObject
                : view.GetComponentInChildren<StrategyUnitCardView>().gameObject;
            var receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));
            var pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                clickCount = 2,
            };
            ExecuteEvents.Execute(control, pointer, ExecuteEvents.pointerDownHandler);

            _planet.Planet.RemoveChild(_fleet);
            GameFleet replacement = CreateFleet("replacement", "Replacement Fleet", out _);
            _planet.Planet.AddChild(replacement);
            AttachFleetGraph(_planet.Planet, replacement);
            _controller.ReconcileWindow(view, _planet);
            if (redraw)
                _controller.RenderWindow(view, window, true);
            Assert.IsTrue(
                ExecuteEvents.Execute(control, pointer, ExecuteEvents.pointerClickHandler)
            );

            Assert.IsNull(receiver.Target);
            Assert.IsTrue(_targetingController.IsTargeting);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Targeting_DropBeforeRedraw_DoesNotTargetReplacement(bool row)
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window, true);
            GameObject control = row
                ? view.GetComponentInChildren<FleetListRowView>().gameObject
                : view.GetComponentInChildren<StrategyUnitCardView>().gameObject;
            var receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));
            _planet.Planet.RemoveChild(_fleet);
            GameFleet replacement = CreateFleet("replacement", "Replacement Fleet", out _);
            _planet.Planet.AddChild(replacement);
            AttachFleetGraph(_planet.Planet, replacement);
            _controller.ReconcileWindow(view, _planet);

            Assert.IsTrue(
                ExecuteEvents.Execute(
                    control,
                    new PointerEventData(null),
                    ExecuteEvents.dropHandler
                )
            );
            Assert.IsNull(receiver.Target);
            Assert.IsTrue(_targetingController.IsTargeting);
            Assert.IsFalse(_controller.TrySelectTarget(view, CreateFleetPointerEvent(view)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Targeting_UnchangedFleetBeforeRedraw_AcceptsClick(bool row)
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window, true);
            _controller.ReconcileWindow(view, _planet);
            GameObject control = row
                ? view.GetComponentInChildren<FleetListRowView>().gameObject
                : view.GetComponentInChildren<StrategyUnitCardView>().gameObject;
            var receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));
            var pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                clickCount = 2,
            };
            ExecuteEvents.Execute(control, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(control, pointer, ExecuteEvents.pointerClickHandler);

            _controller.RenderWindow(view, window, true);
            Assert.AreEqual(
                1,
                view.GetComponentsInChildren<FleetListRowView>().Length,
                "A targeting click must not expand the fleet."
            );
            Assert.AreSame(
                row ? (ISceneNode)_fleet : _fleet.GetChildren<CapitalShip>().Single(),
                ((StrategyMissionTarget)receiver.Target)?.Item
            );
        }

        [TestCase(FleetWindowTab.CapitalShips)]
        [TestCase(FleetWindowTab.Personnel)]
        public void TabClick_AnotherWindowActive_FocusesFleetWindow(FleetWindowTab tab)
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window, true);
            var planet = new Planet
            {
                InstanceID = "other",
                DisplayName = "Other",
                OwnerInstanceID = _playerFactionId,
            };
            UIWindow other = _controller.Open(
                new GalaxyMapPlanet(new GalaxyPlanetSector(), planet, _playerFactionId),
                10,
                20,
                out bool _
            );
            Assert.AreSame(other, _windowManager.LastInteractedWindow);
            Button button = view.GetComponentsInChildren<Button>()
                .Single(item => item.name == $"{tab}TabButtonImage");
            ExecuteEvents.Execute(
                button.gameObject,
                new PointerEventData(null) { button = PointerEventData.InputButton.Left },
                ExecuteEvents.pointerClickHandler
            );

            Assert.AreSame(window, _windowManager.LastInteractedWindow);
            Assert.AreEqual(tab, _controller.GetActiveTab(view));
        }

        [Test]
        public void Shortcut_ReplacedFleet_WaitsForRedrawBeforeHovering()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window, true);
            PointerEventData pointer = CreateFleetPointerEvent(view);
            IStrategyShortcutProvider shortcuts = _controller;
            _planet.Planet.RemoveChild(_fleet);
            GameFleet replacement = CreateFleet("replacement", "Replacement Fleet", out _);
            _planet.Planet.AddChild(replacement);
            AttachFleetGraph(_planet.Planet, replacement);
            _controller.ReconcileWindow(view, _planet);

            Assert.IsNull(shortcuts.CreateShortcutRequest(window, pointer, 10, 20));
            Assert.IsNull(shortcuts.CreateShortcutRequest(window, null, 10, 20));
            _controller.RenderWindow(view, window, true);
            ContextMenuRequest hovered = shortcuts.CreateShortcutRequest(
                window,
                CreateFleetPointerEvent(view),
                10,
                20
            );
            StrategyMenuCommand move = hovered
                .Commands.Cast<StrategyMenuCommand>()
                .Single(command => command.Action == StrategyMenuAction.Move);
            Assert.IsTrue(move.Enabled);
            _controller.OnContextMenuCommandSelected(hovered, move);
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            Assert.AreSame(replacement, source.Items.Single());
        }

        [Test]
        public void Shortcut_HoveredFleet_UsesMenuRulesWithoutSelectingRow()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window, true);
            PointerEventData pointer = CreateFleetPointerEvent(view);
            IStrategyShortcutProvider shortcuts = _controller;

            ContextMenuRequest hovered = shortcuts.CreateShortcutRequest(window, pointer, 10, 20);

            Assert.IsNotNull(hovered);
            Assert.IsEmpty(_controller.GetContextItems(window));
            Assert.IsNull(shortcuts.CreateShortcutRequest(window, null, 10, 20));
            Assert.IsNotNull(shortcuts.CreateShortcutRequest(window, pointer, 10, 20));
            Assert.IsTrue(
                _controller.TryCreateContextMenu(
                    new StrategyContextMenuProviderContext(
                        window,
                        new StrategyContextMenuLayout(1, 177, 188, 4, 5, 6, 7),
                        pointer,
                        10,
                        20
                    ),
                    out ContextMenuRequest clicked,
                    out _
                )
            );
            CollectionAssert.AreEqual(new[] { _fleet }, _controller.GetContextItems(window));
            CollectionAssert.AreEqual(
                clicked
                    .Commands.Cast<StrategyMenuCommand>()
                    .Select(command => (command.Action, command.Enabled)),
                hovered
                    .Commands.Cast<StrategyMenuCommand>()
                    .Select(command => (command.Action, command.Enabled))
            );
        }

        [Test]
        public void TryCreateContextMenu_OwnedFleet_AddsIdleBarTrackingCommand()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window, true);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 177, 188, 4, 5, 6, 7),
                CreateFleetPointerEvent(view),
                10,
                20
            );

            bool created = _controller.TryCreateContextMenu(
                context,
                out ContextMenuRequest request,
                out _
            );

            Assert.IsTrue(created);
            StrategyMenuCommand trackingCommand = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(command => command.Action == StrategyMenuAction.ToggleIdleBarTracking);
            Assert.IsTrue(trackingCommand.Enabled);
            Assert.AreEqual(StrategyContextMenuIconKeys.CheckMark, trackingCommand.IconKey);
        }

        [Test]
        public void CreateContextMenuForFleet_OwnedFleet_UsesNormalFleetCommands()
        {
            ContextMenuRequest request = _controller.CreateContextMenuForFleet(
                _planet,
                _fleet,
                10,
                20
            );

            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.Move,
                    StrategyMenuAction.MoveConfirm,
                    StrategyMenuAction.WaypointMove,
                    StrategyMenuAction.PlanetaryBombardment,
                    StrategyMenuAction.PlanetaryAssault,
                    StrategyMenuAction.Rename,
                    StrategyMenuAction.Encyclopedia,
                    StrategyMenuAction.Status,
                    StrategyMenuAction.Scrap,
                    StrategyMenuAction.ToggleIdleBarTracking,
                },
                request
                    .Commands.Cast<StrategyMenuCommand>()
                    .Select(command => command.Action)
                    .ToArray()
            );
            Assert.AreSame(_controller, request.Receiver);
        }

        [Test]
        public void OnContextMenuCommandSelected_DirectFleetStatus_RoutesExactTarget()
        {
            ContextMenuRequest request = _controller.CreateContextMenuForFleet(
                _planet,
                _fleet,
                10,
                20
            );
            StrategyMenuCommand command = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.Status);

            _controller.OnContextMenuCommandSelected(request, command);

            Assert.AreSame(_planet, _actions.LastStatusTarget.Planet);
            Assert.AreSame(_fleet, _actions.LastStatusTarget.Item);
        }

        [Test]
        public void OnContextMenuCommandSelected_DirectFleetRename_OpensFleetWindowForRename()
        {
            ContextMenuRequest request = _controller.CreateContextMenuForFleet(
                _planet,
                _fleet,
                10,
                20
            );
            StrategyMenuCommand command = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.Rename);

            _controller.OnContextMenuCommandSelected(request, command);

            FleetWindowView view = _windowManager.FindWindowView<FleetWindowView>(_ => true);
            UIWindow window = view.GetComponent<UIWindow>();
            _controller.RenderWindow(view, window, true);
            Assert.IsTrue(view.GetComponentInChildren<TMP_InputField>(true).gameObject.activeSelf);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task OnContextMenuCommandSelected_OriginatingPresentationReplaced_DoesNotOpenReportAsync(
            bool replaceGame
        )
        {
            _planet.Planet.OwnerInstanceID = _opposingFactionId;
            _fleet.GetChildren<CapitalShip>()[0].Bombardment = 1;
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _fleetCommandController = CreateFleetCommandController(dispatcher);
            _controller = CreateController();
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (_, _) => { },
                _ => { },
                _ => { }
            );
            ContextMenuRequest request = _controller.CreateContextMenuForFleet(
                _planet,
                _fleet,
                10,
                20
            );
            StrategyMenuCommand command = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.PlanetaryBombardment)
                .SubmenuCommands.Single(item =>
                    item.Action == StrategyMenuAction.GeneralBombardment
                );
            _controller.OnContextMenuCommandSelected(request, command);
            Assert.AreEqual(1, dispatcher.Requests.Count);
            if (replaceGame)
                _uiContext.ReplaceGame(CreateGame());
            else
                UnityEngine.Object.DestroyImmediate(_rootObject);

            completion.SetResult(new PlayerRequestOutcome(true, combatReport: new CombatReport()));
            await Task.Yield();

            Assert.IsNull(_actions.LastBattleResult);
        }

        [Test]
        public void OnContextMenuCommandSelected_BombardmentLeaf_ExecutesAndRoutesBattleResult()
        {
            _planet.Planet.OwnerInstanceID = _opposingFactionId;
            _fleet.GetChildren<CapitalShip>()[0].Bombardment = 1;
            _planet.Planet.RemoveChild(_fleet);
            _fleet.SetParent(null);
            _planet.Planet.AddChild(_fleet);
            _fleet.SetParent(_planet.Planet);
            _fleetCommandController = CreateFleetCommandController();
            _controller = CreateController();
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (_, _) => { },
                _ => { },
                _ => { }
            );
            FleetWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window, true);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 177, 188, 4, 5, 6, 7),
                CreateFleetPointerEvent(view),
                10,
                20
            );
            _controller.TryCreateContextMenu(context, out ContextMenuRequest request, out _);
            StrategyMenuCommand parent = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(command => command.Action == StrategyMenuAction.PlanetaryBombardment);
            StrategyMenuCommand command = parent.SubmenuCommands.Single(item =>
                item.Action == StrategyMenuAction.GeneralBombardment
            );
            ContextMenuController contextMenuController = new ContextMenuController();
            contextMenuController.Open(request);

            bool selected = contextMenuController.TrySelectCommand(command);

            Assert.IsTrue(selected);
            Assert.IsNotNull(_actions.LastBattleResult);
            Assert.AreEqual(CombatReportType.Bombardment, _actions.LastBattleResult.CombatType);
            Assert.AreEqual(BombardmentType.General, _actions.LastBattleResult.BombardmentType);
        }

        [Test]
        public void OnContextMenuCommandSelected_CapitalShipRename_MarksNameAsAssigned()
        {
            FleetWindowView view = OpenWindow(out UIWindow window);

            _controller.RenderWindow(view, window, true);
            CapitalShip ship = _fleet.GetChildren<CapitalShip>().Single();
            StrategyUnitCardView card = view.GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(item => item.gameObject.activeInHierarchy);
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Right,
                pointerCurrentRaycast = new RaycastResult
                {
                    gameObject = card.NameTextField.gameObject,
                },
                pointerPressRaycast = new RaycastResult
                {
                    gameObject = card.NameTextField.gameObject,
                },
            };
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 177, 188, 4, 5, 6, 7),
                eventData,
                10,
                20
            );
            _controller.TryCreateContextMenu(context, out ContextMenuRequest request, out _);
            StrategyMenuCommand command = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.Rename);
            ContextMenuController contextMenuController = new ContextMenuController();
            contextMenuController.Open(request);

            bool selected = contextMenuController.TrySelectCommand(command);
            _controller.RenderWindow(view, window, true);
            TMP_InputField input = view.GetComponentInChildren<TMP_InputField>(true);
            input.SetTextWithoutNotify("Named Ship");
            input.onSubmit.Invoke(input.text);

            Assert.IsTrue(selected);
            Assert.AreEqual("Named Ship", ship.DisplayName);
            Assert.IsTrue(ship.HasAssignedName);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task OnContextMenuCommandSelected_RenamePresentationReplaced_DoesNotInvalidatePresentationAsync(
            bool replaceGame
        )
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (_, _) => { },
                _ => { },
                _ => { }
            );
            ContextMenuRequest request = _controller.CreateContextMenuForFleet(
                _planet,
                _fleet,
                10,
                20
            );
            StrategyMenuCommand command = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.Rename);
            _controller.OnContextMenuCommandSelected(request, command);
            FleetWindowView view = _windowManager.FindWindowView<FleetWindowView>(_ => true);
            UIWindow window = view.GetComponent<UIWindow>();

            _controller.RenderWindow(view, window, true);
            TMP_InputField input = view.GetComponentInChildren<TMP_InputField>(true);
            input.SetTextWithoutNotify("Renamed fleet");
            input.onSubmit.Invoke(input.text);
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
        public void OnContextMenuCommandSelected_OfficerRank_RoutesAppointmentAndRefreshes()
        {
            _officer.AllowedRanks = new[] { OfficerRank.Admiral };
            _actions.OfficerCommandResult = true;
            FleetWindowView view = OpenWindow(out UIWindow window);

            Assert.IsTrue(_controller.SelectTarget(view, _officer));
            _controller.RenderWindow(view, window, true);
            StrategyUnitCardView card = view.GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(item => item.gameObject.activeInHierarchy);
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Right,
                pointerCurrentRaycast = new RaycastResult
                {
                    gameObject = card.NameTextField.gameObject,
                },
                pointerPressRaycast = new RaycastResult
                {
                    gameObject = card.NameTextField.gameObject,
                },
            };
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 177, 188, 4, 5, 6, 7),
                eventData,
                10,
                20
            );
            _controller.TryCreateContextMenu(context, out ContextMenuRequest request, out _);
            StrategyMenuCommand parent = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.Command);
            StrategyMenuCommand command = parent.SubmenuCommands.Single(item =>
                item.Action == StrategyMenuAction.CommandAdmiral
            );
            ContextMenuController contextMenuController = new ContextMenuController();
            contextMenuController.Open(request);

            bool selected = contextMenuController.TrySelectCommand(command);

            Assert.IsTrue(selected);
            Assert.AreEqual(1, _actions.OfficerCommandCount);
            Assert.AreEqual(OfficerRank.Admiral, _actions.LastOfficerRank);
        }

        [Test]
        public void ViewDestroyed_InitializedSession_ReleasesPlanetAssociation()
        {
            FleetWindowView view = OpenWindow(out UIWindow _);

            UnityEngine.Object.DestroyImmediate(view.gameObject);

            Assert.IsNull(_controller.GetPlanet(view));
        }

        [Test]
        public async Task OnContextMenuCommandSelected_CreateFleetReplyAfterSelectionChanged_PreservesSelectionAsync()
        {
            GameFleet otherFleet = CreateFleet(
                "other-fleet",
                "Other Fleet",
                out Officer otherOfficer
            );
            _game.AttachNode(otherFleet, _planet.Planet);
            AttachFleetGraph(_planet.Planet, otherFleet);
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _fleetCommandController = CreateFleetCommandController(dispatcher);
            _controller = CreateController(dispatcher);
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (_, _) => { },
                _ => { },
                _ => { }
            );
            FleetWindowView view = OpenWindow(out UIWindow window);
            CapitalShip ship = _fleet.GetChildren<CapitalShip>().Single();
            ContextMenuRequest request = CreateItemContextMenu(view, window, ship);
            StrategyMenuCommand command = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.CreateFleet);
            Assert.IsTrue(command.Enabled);
            _controller.OnContextMenuCommandSelected(request, command);
            Assert.AreEqual(1, dispatcher.Requests.Count);
            CreateItemContextMenu(view, window, otherOfficer);
            CollectionAssert.AreEqual(new[] { otherOfficer }, _controller.GetContextItems(window));

            PlayerRequestOutcome outcome = await TestPlayerRequests
                .Create(_session, () => _playerFactionId)
                .ExecuteAsync(dispatcher.Requests.Single());
            Assert.IsTrue(outcome.Accepted);
            completion.SetResult(outcome);
            await Task.Yield();

            CollectionAssert.AreEqual(new[] { otherOfficer }, _controller.GetContextItems(window));
        }

        /// <summary>
        /// Selects an entity and opens its menu through the rendered detail card.
        /// </summary>
        /// <param name="view">The live fleet view.</param>
        /// <param name="window">The owning window.</param>
        /// <param name="item">The entity selected before opening the menu.</param>
        /// <returns>The public context-menu request.</returns>
        private ContextMenuRequest CreateItemContextMenu(
            FleetWindowView view,
            UIWindow window,
            ISceneNode item
        )
        {
            Assert.IsTrue(_controller.SelectTarget(view, item));
            _controller.RenderWindow(view, window, true);
            StrategyUnitCardView card = view.GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(candidate => candidate.gameObject.activeInHierarchy);
            PointerEventData pointer = new(null)
            {
                button = PointerEventData.InputButton.Right,
                pointerCurrentRaycast = new RaycastResult
                {
                    gameObject = card.NameTextField.gameObject,
                },
            };
            Assert.IsTrue(
                _controller.TryCreateContextMenu(
                    new StrategyContextMenuProviderContext(
                        window,
                        new StrategyContextMenuLayout(1, 177, 188, 4, 5, 6, 7),
                        pointer,
                        10,
                        20
                    ),
                    out ContextMenuRequest request,
                    out _
                )
            );
            return request;
        }

        /// <summary>
        /// Creates model and authored-view state for one test.
        /// </summary>
        private void CreateFixture()
        {
            _selectionModifiers = default;
            _dirtyCount = 0;
            _selectionRouteRenderCount = 0;
            _game = CreateGame();
            _uiContext = TestContent.CreateUIContext(
                _game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _planet = CreatePlanet(_game);
            _fleet = CreateFleet("fleet", "First Fleet", out _officer);
            _planet.Planet.AddChild(_fleet);
            AttachFleetGraph(_planet.Planet, _fleet);
            _session = TestContent.CreateGameSession(_game);
            _rootObject = UIComponentTestHelper
                .InstantiatePrefabComponent<StrategyWindowLayerView>(_strategyViewPrefabPath)
                .gameObject;
            _windowLayer = _rootObject.GetComponentInChildren<StrategyWindowLayerView>(true);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            _targetingController = new TargetingController();
            _fleetCommandController = CreateFleetCommandController();
            _controller = CreateController();
            _actions = new TestActions();
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (_, _) => { },
                _ => { },
                _ => { }
            );
        }

        /// <summary>
        /// Releases the fixture before mode transitions and after tests.
        /// </summary>
        private void DestroyFixture()
        {
            UnityEngine.Object.DestroyImmediate(_rootObject);
            _rootObject = null;
            _session?.Dispose();
            _session = null;
        }

        /// <summary>
        /// Selects Rename through a fresh public fleet context menu.
        /// </summary>
        private void BeginFleetRename()
        {
            ContextMenuRequest request = _controller.CreateContextMenuForFleet(
                _planet,
                _fleet,
                10,
                20
            );
            StrategyMenuCommand rename = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.Rename);
            ContextMenuController menu = new();
            menu.Open(request);
            Assert.IsTrue(menu.TrySelectCommand(rename));
        }

        /// <summary>
        /// Completes one request after another render or another edit of the same target.
        /// </summary>
        /// <param name="beginNewRename">Whether to start a newer draft before accepting the old request.</param>
        /// <returns>The deferred public-control verification sequence.</returns>
        private IEnumerator VerifyDeferredRename(bool beginNewRename)
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            _controller.Initialize(
                _actions,
                _actions,
                _actions,
                _actions,
                (_, _) => { },
                _ => { },
                _ => { }
            );
            BeginFleetRename();
            FleetWindowView view = _windowManager.FindWindowView<FleetWindowView>(_ => true);
            UIWindow window = view.GetComponent<UIWindow>();
            _controller.RenderWindow(view, window, true);
            TMP_InputField input = view.GetComponentInChildren<TMP_InputField>(true);
            input.SetTextWithoutNotify("Submitted name");
            input.onSubmit.Invoke(input.text);
            Assert.AreEqual(1, dispatcher.Requests.Count);
            Assert.IsFalse(input.gameObject.activeSelf);

            _controller.RenderWindow(view, window, true);
            Assert.IsFalse(input.gameObject.activeSelf, "Rendering reopened the submitted edit.");
            if (beginNewRename)
            {
                BeginFleetRename();
                _controller.RenderWindow(view, window, true);
                input.SetTextWithoutNotify("New rename draft");
                Assert.IsTrue(input.gameObject.activeSelf);
            }

            completion.SetResult(new PlayerRequestOutcome(beginNewRename));
            yield return null;
            _controller.RenderWindow(view, window, true);

            Assert.AreEqual(beginNewRename, input.gameObject.activeSelf);
            if (beginNewRename)
                Assert.AreEqual("New rename draft", input.text);
        }

        /// <summary>
        /// Creates controller.
        /// </summary>
        /// <returns>The created controller.</returns>
        /// <param name="playerRequests">Overrides request completion for deferred-operation tests.</param>
        private FleetWindowController CreateController(
            IPlayerRequestDispatcher playerRequests = null
        )
        {
            return new FleetWindowController(
                _fleetCommandController,
                playerRequests ?? TestPlayerRequests.Create(_session, () => _playerFactionId),
                () => _uiContext,
                _targetingController,
                _windowLayer,
                _windowManager,
                (x, y) => new Vector2Int(x + 17, y + 19),
                () => _dirtyCount++,
                getSelectionModifiers: () => _selectionModifiers,
                renderSelectionRoutes: () => _selectionRouteRenderCount++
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
        /// Creates planet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <returns>The created planet.</returns>
        private GalaxyMapPlanet CreatePlanet(GameRoot game)
        {
            GalaxyPlanetSector planetSector = new GalaxyPlanetSector
            {
                InstanceID = "sector",
                DisplayName = "Core Sector",
            };
            game.AttachNode(planetSector, game.GetGalaxyMap());
            Planet planet = new Planet
            {
                InstanceID = "planet",
                DisplayName = "Corellia",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
            };
            game.AttachNode(planet, planetSector);
            return new GalaxyMapPlanet(planetSector, planet, _playerFactionId);
        }

        /// <summary>
        /// Creates fleet.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="displayName">The display name.</param>
        /// <param name="officer">Receives the officer.</param>
        /// <returns>The created fleet.</returns>
        private GameFleet CreateFleet(string instanceId, string displayName, out Officer officer)
        {
            CapitalShip ship = new CapitalShip
            {
                InstanceID = $"{instanceId}-ship",
                DisplayName = "Capital Ship",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
            };
            officer = new Officer
            {
                InstanceID = $"{instanceId}-officer",
                DisplayName = "Fleet Officer",
                OwnerInstanceID = _playerFactionId,
            };
            ship.AddChild(officer);
            return new GameFleet(_playerFactionId, displayName, new List<CapitalShip> { ship })
            {
                InstanceID = instanceId,
            };
        }

        /// <summary>
        /// Attaches fleet graph.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="fleet">The fleet.</param>
        private static void AttachFleetGraph(Planet planet, GameFleet fleet)
        {
            fleet.SetParent(planet);
            foreach (CapitalShip ship in fleet.GetChildren<CapitalShip>())
            {
                ship.SetParent(fleet);
                foreach (ISceneNode child in ship.GetChildren())
                    child.SetParent(ship);
            }
        }

        /// <summary>
        /// Opens window.
        /// </summary>
        /// <param name="window">Receives the window.</param>
        /// <returns>The result of open window.</returns>
        private FleetWindowView OpenWindow(out UIWindow window)
        {
            window = _controller.Open(_planet, 20, 30, out bool _);
            _windowManager.TryGetWindowView(window, out FleetWindowView view);
            return view;
        }

        /// <summary>
        /// Creates fleet pointer event.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The created fleet pointer event.</returns>
        private static PointerEventData CreateFleetPointerEvent(FleetWindowView view)
        {
            FleetListRowView row = view.GetComponentsInChildren<FleetListRowView>(true)
                .Single(item => item.gameObject.activeInHierarchy);
            return new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Right,
                pointerCurrentRaycast = new RaycastResult
                {
                    gameObject = row.transform.GetChild(0).gameObject,
                },
                pointerPressRaycast = new RaycastResult
                {
                    gameObject = row.transform.GetChild(0).gameObject,
                },
            };
        }

        /// <summary>
        /// Creates a strategy-window targeting request for one action.
        /// </summary>
        /// <param name="window">The source window.</param>
        /// <param name="action">The targeting action.</param>
        /// <param name="receiver">The targeting result receiver.</param>
        /// <returns>The created targeting request.</returns>
        private static TargetingRequest CreateTargetingRequest(
            UIWindow window,
            StrategyMenuAction action,
            ITargetingReceiver receiver
        )
        {
            return new TargetingRequest(
                StrategyWindowTargetingSource.GetPrompt(action),
                new StrategyWindowTargetingSource(window, action, 0, 0, Array.Empty<ISceneNode>()),
                receiver
            );
        }

        private sealed class RecordingTargetingReceiver : ITargetingReceiver
        {
            public int SelectedCount { get; private set; }

            public object Target { get; private set; }

            /// <summary>
            /// Executes on target selected.
            /// </summary>
            /// <param name="request">The request.</param>
            /// <param name="target">The target.</param>
            public void OnTargetSelected(TargetingRequest request, object target)
            {
                SelectedCount++;
                Target = target;
            }

            /// <summary>
            /// Executes on targeting cancelled.
            /// </summary>
            /// <param name="request">The request.</param>
            public void OnTargetingCancelled(TargetingRequest request) { }
        }

        private sealed class TestActions
            : IFleetWindowActions,
                IIdleBarTrackingActions,
                IStrategyWindowCommandActions,
                IStrategyConfirmationActions
        {
            public CombatReport LastBattleResult { get; private set; }

            public StrategyStatusTarget LastStatusTarget { get; private set; }

            public OfficerRank LastOfficerRank { get; private set; }

            public int OfficerCommandCount { get; private set; }

            public bool OfficerCommandResult { get; set; }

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
            public void ToggleIdleBarTracking(ISceneNode entity) { }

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
            ) { }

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
            ) { }

            /// <summary>
            /// Opens fleet battle result.
            /// </summary>
            /// <param name="report">The faction-visible combat report.</param>
            public void OpenFleetBattleResult(CombatReport report)
            {
                LastBattleResult = report;
            }

            /// <summary>
            /// Opens fleet encyclopedia window.
            /// </summary>
            /// <param name="items">The items.</param>
            public void OpenFleetEncyclopediaWindow(IReadOnlyList<ISceneNode> items) { }

            /// <summary>
            /// Opens fleet status window.
            /// </summary>
            /// <param name="target">The selected status target.</param>
            public void OpenFleetStatusWindow(StrategyStatusTarget target)
            {
                LastStatusTarget = target;
            }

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
            /// Attempts to assign the selected officer to a command post.
            /// </summary>
            /// <param name="items">The selected items.</param>
            /// <param name="rank">The requested command rank.</param>
            /// <returns>True when the appointment changed.</returns>
            public Task<bool> TrySetOfficerCommandAsync(
                IReadOnlyList<ISceneNode> items,
                OfficerRank rank
            )
            {
                OfficerCommandCount++;
                LastOfficerRank = rank;
                return Task.FromResult(OfficerCommandResult);
            }

            /// <summary>
            /// Opens mission create window.
            /// </summary>
            /// <param name="target">The target.</param>
            /// <param name="items">The items.</param>
            public void OpenMissionCreateWindow(
                StrategyMissionTarget target,
                IReadOnlyList<ISceneNode> items
            ) { }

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
                return Task.FromResult(false);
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
            ) { }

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
