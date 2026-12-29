using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Defense
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class DefenseWindowControllerTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private DefenseWindowController _controller;
        private int _dirtyCount;
        private Officer _officer;
        private GalaxyMapPlanet _planet;
        private GameObject _rootObject;
        private SelectionModifierState _selectionModifiers;
        private TargetingController _targetingController;
        private TestActions _testActions;
        private Texture2D _texture;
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
            _selectionModifiers = default;
            _texture = new Texture2D(1, 1);
            GameRoot game = CreateGame();
            _uiContext = CreateUIContext(game);
            _planet = CreatePlanet(game);
            _officer = new Officer
            {
                InstanceID = "officer",
                OwnerInstanceID = _playerFactionId,
                DisplayImagePath = "entity",
            };
            _planet.Planet.AddTestChild(_officer);
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            _windowLayer = _rootObject.GetComponentInChildren<StrategyWindowLayerView>(true);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            _targetingController = new TargetingController();
            _controller = CreateController();
            _testActions = new TestActions();
            _controller.Initialize(
                _testActions,
                _testActions,
                _testActions,
                _testActions,
                (_, _) => { },
                _ => { },
                _ => { }
            );
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_rootObject);
            UnityEngine.Object.DestroyImmediate(_texture);
        }

        [Test]
        public void Constructor_NullUIContextProvider_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new DefenseWindowController(
                    null,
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
        public void BindWindow_BeforeInitialize_ThrowsInvalidOperationException()
        {
            DefenseWindowController controller = CreateController();
            DefenseWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.DefenseWindowPrefab,
                _rootObject.transform
            );

            Assert.Throws<InvalidOperationException>(() => controller.BindWindow(view));
        }

        [Test]
        public void TryInitializeWindow_NullPlanet_ReturnsFalse()
        {
            DefenseWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.DefenseWindowPrefab,
                _rootObject.transform
            );

            bool initialized = _controller.TryInitializeWindow(view, null);

            Assert.IsFalse(initialized);
            Assert.IsNull(_controller.GetPlanet(view));
        }

        [Test]
        public void Open_ValidPlanet_CreatesNamedWindowAtResolvedPosition()
        {
            UIWindow window = _controller.Open(_planet, 20, 30, out bool created);

            Assert.IsTrue(created);
            Assert.AreEqual(
                $"DefenseWindow-{_planet.Planet.GetDisplayName()}",
                window.Content.name
            );
            Assert.AreEqual(new Vector2Int(37, 49), new Vector2Int(window.X, window.Y));
            Assert.IsFalse(window.Modal);
            Assert.AreEqual(1, _dirtyCount);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out DefenseWindowView view));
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
        public void SelectFinderTab_ValidTab_ChangesActiveTab()
        {
            DefenseWindowView view = OpenWindow(out UIWindow _);

            _controller.SelectFinderTab(view, DefenseWindowTab.Regiments);

            Assert.AreEqual(DefenseWindowTab.Regiments, _controller.GetActiveTab(view));
        }

        [Test]
        public void SelectTarget_MatchingItem_SelectsItemAndStatusTarget()
        {
            DefenseWindowView view = OpenWindow(out UIWindow window);

            bool selected = _controller.SelectTarget(view, _officer);

            Assert.IsTrue(selected);
            CollectionAssert.AreEqual(new[] { 0 }, _controller.GetSelectedItems(view));
            StrategyStatusTarget target = _controller.GetStatusTarget(window);
            Assert.AreSame(_planet, target.Planet);
            Assert.AreSame(_officer, target.Item);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void MissionShortcut_RosterChangesDuringClick_NeverSelectsReplacement(
            bool redraw,
            bool removePressed
        )
        {
            DefenseWindowView view = OpenSelectionGrid();
            int index = removePressed ? 0 : 1;
            PointerEventData pointer = PressCard(view, index);
            GameObject card = pointer.pointerCurrentRaycast.gameObject;

            _planet.Planet.RemoveChild(_officer);
            _controller.ReconcileWindow(view, _planet);
            if (redraw)
                _controller.RenderWindow(view, _windowManager.LastInteractedWindow, true);
            Assert.AreSame(card, HoverCard(view, index).pointerCurrentRaycast.gameObject);
            ExecuteEvents.Execute(card, pointer, ExecuteEvents.pointerClickHandler);

            Assert.AreEqual(
                !removePressed,
                CreateRouter().TryExecuteShortcut(null, 0, 0, StrategyMenuAction.CreateMission)
            );
            if (!removePressed)
            {
                var source = (StrategyWindowTargetingSource)
                    _targetingController.ActiveRequest.Source;
                Assert.AreEqual("officer-1", source.Items.Single().InstanceID);
            }
        }

        [Test]
        public void Targeting_DropBeforeRedraw_DoesNotTargetReplacement()
        {
            DefenseWindowView view = OpenSelectionGrid();
            var receiver = new RecordingTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));
            PointerEventData pointer = HoverCard(view, 1);
            _planet.Planet.RemoveChild(_officer);
            _controller.ReconcileWindow(view, _planet);

            Assert.IsTrue(
                ExecuteEvents.Execute(
                    pointer.pointerCurrentRaycast.gameObject,
                    pointer,
                    ExecuteEvents.dropHandler
                )
            );
            Assert.IsNull(receiver.Target);
            Assert.IsTrue(_targetingController.IsTargeting);
        }

        [Test]
        public void MissionShortcut_UnchangedRosterBeforeRedraw_AcceptsClick()
        {
            DefenseWindowView view = OpenSelectionGrid();
            _controller.ReconcileWindow(view, _planet);
            PointerEventData pointer = PressCard(view, 1);
            ExecuteEvents.Execute(
                pointer.pointerCurrentRaycast.gameObject,
                pointer,
                ExecuteEvents.pointerClickHandler
            );

            Assert.IsTrue(
                CreateRouter().TryExecuteShortcut(null, 0, 0, StrategyMenuAction.CreateMission)
            );
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            Assert.AreEqual("officer-1", source.Items.Single().InstanceID);
        }

        [Test]
        public void MissionShortcut_PressBeforeRedraw_IgnoresStaleCard()
        {
            DefenseWindowView view = OpenSelectionGrid();
            _planet.Planet.RemoveChild(_officer);
            _controller.ReconcileWindow(view, _planet);
            PointerEventData pointer = PressCard(view, 1);
            _controller.RenderWindow(view, _windowManager.LastInteractedWindow, true);
            ExecuteEvents.Execute(
                pointer.pointerCurrentRaycast.gameObject,
                pointer,
                ExecuteEvents.pointerClickHandler
            );

            Assert.IsFalse(
                CreateRouter().TryExecuteShortcut(null, 0, 0, StrategyMenuAction.CreateMission)
            );
        }

        [TestCase(DefenseWindowTab.Personnel)]
        [TestCase(DefenseWindowTab.Regiments)]
        public void MissionShortcut_ClickTabInEmptySelectionWindow_DoesNotUseOtherWindow(
            DefenseWindowTab tab
        )
        {
            var theme = _uiContext.GetTheme(_playerFactionId).StrategyWindows.Defense;
            theme.PersonnelTab = theme.TroopTab = new WindowTabImageTheme
            {
                ActiveImagePath = "selection",
                InactiveImagePath = "selection",
                DisabledImagePath = "selection",
                EmptyImagePath = "selection",
            };
            _planet.Planet.AddTestChild(
                new Regiment
                {
                    InstanceID = "trooper",
                    OwnerInstanceID = _playerFactionId,
                    DisplayImagePath = "entity",
                }
            );
            DefenseWindowView first = OpenSelectionGrid();
            UIWindow firstWindow = _windowManager.LastInteractedWindow;
            UIWindow secondWindow = SelectOfficerInSecondWindow(out _);
            Assert.AreSame(secondWindow, _windowManager.LastInteractedWindow);

            Button button = first
                .GetComponentsInChildren<Button>()
                .Single(item => item.name == $"{tab}TabButtonImage");
            ExecuteEvents.Execute(
                button.gameObject,
                new PointerEventData(null) { button = PointerEventData.InputButton.Left },
                ExecuteEvents.pointerClickHandler
            );

            Assert.AreEqual(tab, _controller.GetActiveTab(first));
            Assert.AreSame(firstWindow, _windowManager.LastInteractedWindow);
            Assert.IsFalse(
                CreateRouter().TryExecuteShortcut(null, 0, 0, StrategyMenuAction.CreateMission)
            );
        }

        [Test]
        public void MissionShortcut_TwoWindows_UsesOnlyTheLastInteractedSelection()
        {
            DefenseWindowView first = OpenSelectionGrid();
            PressCard(first, 0);
            UIWindow firstWindow = _windowManager.LastInteractedWindow;
            UIWindow secondWindow = SelectOfficerInSecondWindow(out Officer officer);
            StrategyContextMenuRouter router = CreateRouter();

            AssertMissionOfficer(officer);
            firstWindow.RequestFocus();
            AssertMissionOfficer(_officer);
            secondWindow.RequestFocus();
            AssertMissionOfficer(officer);
            _windowManager.Unregister(secondWindow);
            AssertMissionOfficer(_officer);

            void AssertMissionOfficer(Officer expected)
            {
                Assert.IsTrue(
                    router.TryExecuteShortcut(
                        HoverCard(first, 1),
                        10,
                        20,
                        StrategyMenuAction.CreateMission
                    )
                );
                var source = (StrategyWindowTargetingSource)
                    _targetingController.ActiveRequest.Source;
                Assert.AreSame(expected, source.Items.Single());
                _targetingController.Cancel();
            }
        }

        [TestCase(0, StrategyMenuAction.CreateMission)]
        [TestCase(1, StrategyMenuAction.CreateMission)]
        [TestCase(2, StrategyMenuAction.CreateMission)]
        [TestCase(0, StrategyMenuAction.Move)]
        [TestCase(2, StrategyMenuAction.MoveConfirm)]
        public void Shortcut_PointerOutsideWindow_UsesSelectedCard(
            int index,
            StrategyMenuAction action
        )
        {
            DefenseWindowView view = OpenSelectionGrid();
            PointerEventData press = PressCard(view, index);
            press
                .pointerCurrentRaycast.gameObject.GetComponent<UIPointerGestureRelay>()
                .OnPointerClick(press);
            var outside = new PointerEventData(null)
            {
                pointerCurrentRaycast = new RaycastResult { gameObject = _rootObject },
            };

            Assert.IsTrue(CreateRouter().TryExecuteShortcut(outside, 10, 20, action));

            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            Assert.AreEqual(action, source.Action);
            Assert.AreEqual(
                index == 0 ? "officer" : $"officer-{index}",
                source.Items.Single().InstanceID
            );
        }

        [Test]
        public void MissionShortcut_OutsideStrategySurface_UsesSelectionAndKeepsActiveTargeting()
        {
            DefenseWindowView view = OpenSelectionGrid();
            PressCard(view, 2);
            StrategyContextMenuRouter router = CreateRouter();
            var drag = new StrategyDragController(
                _targetingController,
                _controller.GetContextItems,
                _controller.TryGetDragPreview,
                OutsideSurface,
                _ => null,
                _testActions,
                5
            );
            var input = new StrategyScreenInputController(
                new GalaxyMapController(() => null),
                _targetingController,
                router,
                _windowManager,
                (_, _) => false,
                _ => false,
                drag,
                OutsideSurface,
                () => _dirtyCount++,
                () => { }
            );
            EventSystem previous = EventSystem.current;
            var host = new GameObject("Shortcut input", typeof(ShortcutEventSystem));
            try
            {
                EventSystem.current = host.GetComponent<EventSystem>();
                Assert.IsTrue(input.TryExecuteContextShortcut(StrategyMenuAction.CreateMission));
                var source = (StrategyWindowTargetingSource)
                    _targetingController.ActiveRequest.Source;
                Assert.AreEqual("officer-2", source.Items.Single().InstanceID);
                Assert.IsFalse(input.TryExecuteContextShortcut(StrategyMenuAction.Move));
                Assert.AreSame(source, _targetingController.ActiveRequest.Source);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                if (previous != null)
                    EventSystem.current = previous;
            }

            static bool OutsideSurface(
                PointerEventData data,
                Vector2 position,
                out int x,
                out int y
            )
            {
                x = y = 0;
                return false;
            }
        }

        [Test]
        public void Shortcut_HoveringAnotherOfficer_KeepsEntireSelection()
        {
            DefenseWindowView view = OpenSelectionGrid();
            PressCard(view, 0);
            _selectionModifiers = new SelectionModifierState(true, false);
            PressCard(view, 2);

            Assert.IsTrue(
                CreateRouter()
                    .TryExecuteShortcut(
                        HoverCard(view, 1),
                        10,
                        20,
                        StrategyMenuAction.CreateMission
                    )
            );

            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            CollectionAssert.AreEqual(
                new[] { "officer", "officer-2" },
                source.Items.Select(item => item.InstanceID)
            );
        }

        [Test]
        public void Shortcut_DisabledForSelection_DoesNotOrderHoveredOfficer()
        {
            DefenseWindowView view = OpenSelectionGrid();
            _officer.InjuryPoints = 1;
            Assert.IsTrue(_controller.SelectTarget(view, _officer));

            Assert.IsFalse(
                CreateRouter()
                    .TryExecuteShortcut(
                        HoverCard(view, 1),
                        10,
                        20,
                        StrategyMenuAction.CreateMission
                    )
            );
            Assert.IsFalse(_targetingController.IsTargeting);
        }

        [Test]
        public void MissionShortcut_NoSelection_IgnoresHoveredPersonnel()
        {
            DefenseWindowView view = OpenSelectionGrid();
            StrategyContextMenuRouter router = CreateRouter();

            Assert.IsFalse(
                router.TryExecuteShortcut(
                    HoverCard(view, 0),
                    10,
                    20,
                    StrategyMenuAction.CreateMission
                )
            );
            Assert.IsEmpty(_controller.GetSelectedItems(view));
            Assert.IsFalse(
                router.TryExecuteShortcut(
                    HoverCard(view, 1),
                    10,
                    20,
                    StrategyMenuAction.CreateMission
                )
            );
            Assert.IsFalse(_targetingController.IsTargeting);
        }

        [Test]
        public void Shortcut_RemovedSelection_DoesNotFallBackToHoveredOfficer()
        {
            DefenseWindowView view = OpenSelectionGrid();
            PressCard(view, 0);
            PointerEventData pointer = HoverCard(view, 2);
            _planet.Planet.RemoveChild(_officer);

            StrategyContextMenuRouter router = CreateRouter();
            Assert.IsFalse(
                router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.CreateMission)
            );
            Assert.IsFalse(router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.Move));
            Assert.IsFalse(_targetingController.IsTargeting);
        }

        [TestCase(false, StrategyMenuAction.Move)]
        [TestCase(true, StrategyMenuAction.Move)]
        [TestCase(true, StrategyMenuAction.CreateMission)]
        public void Shortcut_RosterChangedBeforeRedraw_UsesDisplayedOfficer(
            bool selected,
            StrategyMenuAction action
        )
        {
            DefenseWindowView view = OpenSelectionGrid();
            if (selected)
                PressCard(view, 1);
            PointerEventData pointer = HoverCard(view, selected ? 2 : 1);
            _planet.Planet.RemoveChild(_officer);

            Assert.IsTrue(CreateRouter().TryExecuteShortcut(pointer, 10, 20, action));
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            Assert.AreEqual("officer-1", source.Items.Single().InstanceID);
        }

        [Test]
        public void Shortcut_HoveredOfficerLeft_DoesNotOrderReplacement()
        {
            DefenseWindowView view = OpenSelectionGrid();
            PointerEventData pointer = HoverCard(view, 0);
            _planet.Planet.RemoveChild(_officer);

            Assert.IsFalse(
                CreateRouter().TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.Move)
            );
            Assert.IsFalse(_targetingController.IsTargeting);
        }

        [Test]
        public void Shortcut_OverlayCoversOfficer_BlocksPointerUntilUncovered()
        {
            DefenseWindowView view = OpenSelectionGrid();
            StrategyContextMenuRouter router = CreateRouter();
            EventSystem previous = EventSystem.current;
            var host = new GameObject("Pointer hits", typeof(ShortcutEventSystem));
            try
            {
                EventSystem.current = host.GetComponent<EventSystem>();
                var raycaster = host.AddComponent<CardRaycaster>();
                raycaster.Card = HoverCard(view, 1).pointerCurrentRaycast.gameObject;
                raycaster.Cover = host;
                var pointer = new PointerEventData(EventSystem.current);
                Assert.IsFalse(router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.Move));
                Assert.IsFalse(_targetingController.IsTargeting);

                raycaster.Cover = null;
                pointer = new PointerEventData(EventSystem.current);
                Assert.IsTrue(router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.Move));
                var source = (StrategyWindowTargetingSource)
                    _targetingController.ActiveRequest.Source;
                Assert.AreEqual("officer-1", source.Items.Single().InstanceID);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [Test]
        public void MoveShortcut_NoSelection_UsesHoveredOfficer()
        {
            DefenseWindowView view = OpenSelectionGrid();
            StrategyContextMenuRouter router = CreateRouter();
            Assert.IsEmpty(_controller.GetSelectedItems(view));

            Assert.IsTrue(
                router.TryExecuteShortcut(HoverCard(view, 1), 10, 20, StrategyMenuAction.Move)
            );
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            Assert.AreEqual("officer-1", source.Items.Single().InstanceID);
            _targetingController.Cancel();

            Assert.IsEmpty(_controller.GetSelectedItems(view));
            Assert.IsTrue(
                router.TryExecuteShortcut(HoverCard(view, 0), 10, 20, StrategyMenuAction.Move)
            );
            source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            Assert.AreSame(_officer, source.Items.Single());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Shortcut_ReconciledGrid_WaitsForRedrawBeforeHovering(bool selectedOfficerLeft)
        {
            DefenseWindowView view = OpenSelectionGrid();
            StrategyContextMenuRouter router = CreateRouter();
            if (selectedOfficerLeft)
                PressCard(view, 0);
            PointerEventData pointer = HoverCard(view, 1);
            _planet.Planet.RemoveChild(_officer);
            _controller.ReconcileWindow(view, _planet);

            Assert.IsFalse(
                router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.CreateMission)
            );
            Assert.IsFalse(router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.Move));
            Assert.IsFalse(
                router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.MoveConfirm)
            );
            Assert.IsFalse(_targetingController.IsTargeting);

            _controller.RenderWindow(view, _windowManager.LastInteractedWindow, true);
            pointer = HoverCard(view, 1);
            Assert.IsFalse(
                router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.CreateMission)
            );
            Assert.IsTrue(router.TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.Move));
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            Assert.AreEqual("officer-2", source.Items.Single().InstanceID);
        }

        [Test]
        public void MissionShortcut_ReconciledSelection_UsesSurvivingOfficerBeforeRedraw()
        {
            DefenseWindowView view = OpenSelectionGrid();
            PressCard(view, 1);
            PointerEventData pointer = HoverCard(view, 1);
            _planet.Planet.RemoveChild(_officer);
            _controller.ReconcileWindow(view, _planet);

            Assert.IsTrue(
                CreateRouter().TryExecuteShortcut(pointer, 10, 20, StrategyMenuAction.CreateMission)
            );
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            Assert.AreEqual("officer-1", source.Items.Single().InstanceID);
        }

        [TestCase(StrategyMenuAction.CreateMission, false)]
        [TestCase(StrategyMenuAction.Move, false)]
        [TestCase(StrategyMenuAction.MoveConfirm, false)]
        [TestCase(StrategyMenuAction.CreateMission, true)]
        [TestCase(StrategyMenuAction.Move, true)]
        public void Shortcut_IdleBarMenu_DismissesWithoutOrderingAnOfficerBehindIt(
            StrategyMenuAction action,
            bool selected
        )
        {
            DefenseWindowView view = OpenSelectionGrid();
            if (selected)
                PressCard(view, 2);
            StrategyContextMenuRouter router = CreateRouter();
            router.OpenRuntimeContextMenu(
                _controller.CreateContextMenuForItem(_planet, _officer, 10, 20),
                10,
                20,
                170
            );
            Assert.IsTrue(router.IsOpen);

            Assert.IsFalse(router.TryExecuteShortcut(HoverCard(view, 1), 10, 20, action));
            Assert.IsFalse(router.IsOpen);
            Assert.IsFalse(_targetingController.IsTargeting);
        }

        [Test]
        public void MissionShortcut_ActiveWindowMenu_UsesItsSelectedOfficer()
        {
            DefenseWindowView view = OpenSelectionGrid();
            StrategyContextMenuRouter router = CreateRouter();
            router.OpenContextMenu(_windowManager.LastInteractedWindow, HoverCard(view, 0), 10, 20);
            Assert.IsTrue(router.IsOpen);

            Assert.IsTrue(
                router.TryExecuteShortcut(
                    HoverCard(view, 1),
                    10,
                    20,
                    StrategyMenuAction.CreateMission
                )
            );
            Assert.IsFalse(router.IsOpen);
            var source = (StrategyWindowTargetingSource)_targetingController.ActiveRequest.Source;
            Assert.AreSame(_officer, source.Items.Single());
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void ItemClick_ModifierReleasedBeforeMouseUp_PreservesSelection(
            bool control,
            bool shift
        )
        {
            DefenseWindowView view = OpenSelectionGrid();
            PressCard(view, 0);
            _selectionModifiers = new SelectionModifierState(control, shift);
            PointerEventData pointer = PressCard(view, 2);
            int[] expected = shift ? new[] { 0, 1, 2 } : new[] { 0, 2 };
            CollectionAssert.AreEquivalent(expected, _controller.GetSelectedItems(view));

            _selectionModifiers = default;
            view.GetComponentsInChildren<StrategyUnitCardView>()
                .Single(card => card.Index == 2)
                .GetComponent<UIPointerGestureRelay>()
                .OnPointerClick(pointer);

            CollectionAssert.AreEquivalent(expected, _controller.GetSelectedItems(view));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void ItemClick_ModifierPressedAfterMouseDown_UsesUnmodifiedSelection(
            bool control,
            bool shift
        )
        {
            DefenseWindowView view = OpenSelectionGrid();
            PressCard(view, 0);
            _selectionModifiers = new SelectionModifierState(true, false);
            PointerEventData pointer = PressCard(view, 2);
            view.GetComponentsInChildren<StrategyUnitCardView>()
                .Single(card => card.Index == 2)
                .GetComponent<UIPointerGestureRelay>()
                .OnPointerClick(pointer);
            _selectionModifiers = default;
            pointer = PressCard(view, 0);
            CollectionAssert.AreEquivalent(new[] { 0, 2 }, _controller.GetSelectedItems(view));

            _selectionModifiers = new SelectionModifierState(control, shift);
            view.GetComponentsInChildren<StrategyUnitCardView>()
                .Single(card => card.Index == 0)
                .GetComponent<UIPointerGestureRelay>()
                .OnPointerClick(pointer);

            CollectionAssert.AreEquivalent(new[] { 0 }, _controller.GetSelectedItems(view));
        }

        [Test]
        public void OnPointerClick_ScrollbarWithMultipleSelectedUnits_PreservesSelection()
        {
            DefenseWindowView view = OpenSelectionGrid();
            PressCard(view, 0);
            _selectionModifiers = new SelectionModifierState(true, false);
            PressCard(view, 2);
            _selectionModifiers = default;
            Scrollbar scrollbar = view.GetComponentInChildren<Scrollbar>(true);
            PointerEventData pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerPressRaycast = new RaycastResult { gameObject = scrollbar.gameObject },
                pointerCurrentRaycast = new RaycastResult { gameObject = scrollbar.gameObject },
            };

            ExecuteEvents.ExecuteHierarchy(
                scrollbar.gameObject,
                pointer,
                ExecuteEvents.pointerClickHandler
            );

            CollectionAssert.AreEquivalent(new[] { 0, 2 }, _controller.GetSelectedItems(view));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void SelectTarget_FollowedByRangeSelection_SelectsIntermediateCards(
            bool hasPreviousClick,
            bool clickBackground
        )
        {
            DefenseWindowView view = OpenSelectionGrid();
            if (hasPreviousClick)
                PressCard(view, 5);

            Assert.IsTrue(_controller.SelectTarget(view, _officer));
            SelectRange(view, clickBackground);

            CollectionAssert.AreEquivalent(
                Enumerable.Range(0, clickBackground ? 6 : 3),
                _controller.GetSelectedItems(view)
            );
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ItemPressed_ContextSelectionThenRangeSelection_SelectsIntermediateCards(
            bool hasPreviousClick,
            bool clickBackground
        )
        {
            DefenseWindowView view = OpenSelectionGrid();
            if (hasPreviousClick)
                PressCard(view, 5);

            PressCard(view, 0, PointerEventData.InputButton.Right);
            SelectRange(view, clickBackground);

            CollectionAssert.AreEquivalent(
                Enumerable.Range(0, clickBackground ? 6 : 3),
                _controller.GetSelectedItems(view)
            );
        }

        [Test]
        public void HandleSurfaceClicked_RangeSelectionOnEmptyGridSpace_SelectsIntersectingCards()
        {
            for (int index = 1; index < 6; index++)
            {
                _planet.Planet.AddTestChild(
                    new Officer
                    {
                        InstanceID = $"officer-{index}",
                        OwnerInstanceID = _playerFactionId,
                        DisplayImagePath = "entity",
                    }
                );
            }
            DefenseWindowView view = OpenWindow(out UIWindow window);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.RenderWindow(view, window, true);
            Canvas.ForceUpdateCanvases();
            StrategyUnitCardView firstCard = view.GetComponentsInChildren<StrategyUnitCardView>()
                .Single(card => card.Index == 0);
            UIComponentTestHelper.InvokeLifecycle(firstCard, "Awake");
            RectTransform firstCardRect = (RectTransform)firstCard.transform;
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    firstCardRect.TransformPoint(30, -35, 0)
                ),
                pointerCurrentRaycast = new RaycastResult { gameObject = firstCard.gameObject },
            };
            firstCard.GetComponent<UIPointerGestureRelay>().OnPointerDown(eventData);
            _selectionModifiers = new SelectionModifierState(false, true);
            ScrollAreaView scroll = view.GetComponentInChildren<ScrollAreaView>();
            eventData.position = RectTransformUtility.WorldToScreenPoint(
                null,
                scroll.ContentRoot.TransformPoint(210, -100, 0)
            );
            eventData.pointerCurrentRaycast = new RaycastResult
            {
                gameObject = scroll.ViewportRoot.gameObject,
            };

            view.OnPointerClick(eventData);

            CollectionAssert.AreEquivalent(
                Enumerable.Range(0, 6),
                _controller.GetSelectedItems(view)
            );
        }

        [Test]
        public void ItemPress_ModifiedPortraitSelection_RendersSelectionBeforeStartingDrag()
        {
            Officer secondOfficer = new Officer
            {
                InstanceID = "second-officer",
                OwnerInstanceID = _playerFactionId,
                DisplayImagePath = "entity",
            };
            _planet.Planet.AddTestChild(secondOfficer);
            int dragStartCount = 0;
            _controller.Initialize(
                new TestActions(),
                new TestActions(),
                new TestActions(),
                new TestActions(),
                (_, _) => dragStartCount++,
                _ => { },
                _ => { }
            );
            DefenseWindowView view = OpenWindow(out UIWindow window);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            Assert.IsTrue(_controller.SelectTarget(view, _officer));
            _controller.RenderWindow(view, window, true);
            _selectionModifiers = new SelectionModifierState(true, false);
            StrategyUnitCardView[] cards = view.GetComponentsInChildren<StrategyUnitCardView>(true)
                .Where(card => card.gameObject.activeInHierarchy)
                .OrderBy(card => card.Index)
                .ToArray();
            StrategyUnitCardView secondCard = cards[1];
            UIComponentTestHelper.InvokeLifecycle(secondCard, "Awake");
            RectTransform entityRect = secondCard.transform.Find("EntityImage") as RectTransform;
            Vector2 pointerPosition = RectTransformUtility.WorldToScreenPoint(
                null,
                entityRect.TransformPoint(entityRect.rect.center)
            );
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerId = -1,
                position = pointerPosition,
                pressPosition = pointerPosition,
                pointerCurrentRaycast = new RaycastResult { gameObject = entityRect.gameObject },
                pointerPressRaycast = new RaycastResult { gameObject = entityRect.gameObject },
            };

            secondCard.GetComponent<UIPointerGestureRelay>().OnPointerDown(eventData);

            CollectionAssert.AreEquivalent(new[] { 0, 1 }, _controller.GetSelectedItems(view));
            Assert.IsTrue(cards[0].transform.Find("SelectionImage").gameObject.activeSelf);
            Assert.IsTrue(cards[1].transform.Find("SelectionImage").gameObject.activeSelf);
            Assert.AreEqual(1, dragStartCount);
        }

        [Test]
        public void ItemRelease_DraggableOfficer_CompletesDragCandidate()
        {
            int completedDragCount = 0;
            _controller.Initialize(
                _testActions,
                _testActions,
                _testActions,
                _testActions,
                (_, _) => { },
                _ => { },
                _ => completedDragCount++
            );
            DefenseWindowView view = OpenWindow(out UIWindow window);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.RenderWindow(view, window, true);
            StrategyUnitCardView card = view.GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(item => item.gameObject.activeInHierarchy);
            UIComponentTestHelper.InvokeLifecycle(card, "Awake");
            RectTransform entityRect = card.transform.Find("EntityImage") as RectTransform;
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerCurrentRaycast = new RaycastResult { gameObject = entityRect.gameObject },
                pointerPressRaycast = new RaycastResult { gameObject = entityRect.gameObject },
            };
            UIPointerGestureRelay pointerGestures = card.GetComponent<UIPointerGestureRelay>();

            pointerGestures.OnPointerDown(eventData);
            pointerGestures.OnPointerClick(eventData);

            Assert.AreEqual(1, completedDragCount);
        }

        [Test]
        public void ItemRelease_ActiveTargeting_SelectsExactItemAndCompletesDrag()
        {
            Regiment regiment = new Regiment
            {
                InstanceID = "regiment",
                OwnerInstanceID = _playerFactionId,
                DisplayImagePath = "entity",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _planet.Planet.AddTestChild(regiment);
            int completedDragCount = 0;
            _controller.Initialize(
                _testActions,
                _testActions,
                _testActions,
                _testActions,
                (_, _) => { },
                _ => { },
                _ => completedDragCount++
            );
            DefenseWindowView view = OpenWindow(out UIWindow window);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.SelectFinderTab(view, DefenseWindowTab.Regiments);
            _controller.RenderWindow(view, window, true);
            StrategyUnitCardView card = view.GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(item => item.gameObject.activeInHierarchy);
            UIComponentTestHelper.InvokeLifecycle(card, "Awake");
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
            Assert.AreSame(regiment, ((StrategyMissionTarget)receiver.Target).Item);
        }

        [Test]
        public void WindowDrop_ActiveTargeting_SelectsRepresentedPlanet()
        {
            DefenseWindowView view = OpenWindow(out UIWindow window);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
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
        public void ReconcileWindow_FreshProjection_RebindsPlanetAndSelectionByIdentity()
        {
            DefenseWindowView view = OpenWindow(out UIWindow _);
            _controller.SelectTarget(view, _officer);
            Officer freshOfficer = new Officer
            {
                InstanceID = _officer.InstanceID,
                OwnerInstanceID = _playerFactionId,
            };
            Planet freshPlanetNode = new Planet
            {
                InstanceID = _planet.Planet.InstanceID,
                DisplayName = "Fresh Planet",
            };
            freshPlanetNode.AddTestChild(freshOfficer);
            GalaxyMapPlanet freshPlanet = new GalaxyMapPlanet(
                new GalaxyPlanetSector { InstanceID = "fresh-sector" },
                freshPlanetNode,
                _playerFactionId
            );

            _controller.ReconcileWindow(view, freshPlanet);

            Assert.AreSame(freshPlanet, _controller.GetPlanet(view));
            CollectionAssert.AreEqual(new[] { 0 }, _controller.GetSelectedItems(view));
        }

        [Test]
        public void ClearSelection_SelectedItem_RemovesSelectionAndStatusTarget()
        {
            DefenseWindowView view = OpenWindow(out UIWindow window);
            _controller.SelectTarget(view, _officer);

            _controller.ClearSelection(window);

            Assert.IsEmpty(_controller.GetSelectedItems(view));
            Assert.IsNull(_controller.GetStatusTarget(window));
        }

        [Test]
        public void TryCreateContextMenu_NoContextItem_ReturnsDisabledInformationCommands()
        {
            OpenWindow(out UIWindow window);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 4, 177, 6, 7),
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
        public void CreateContextMenuForItem_Officer_UsesNormalDefenseCommands()
        {
            ContextMenuRequest request = _controller.CreateContextMenuForItem(
                _planet,
                _officer,
                10,
                20
            );

            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.Move,
                    StrategyMenuAction.MoveConfirm,
                    StrategyMenuAction.CreateMission,
                    StrategyMenuAction.Command,
                    StrategyMenuAction.Encyclopedia,
                    StrategyMenuAction.Status,
                    StrategyMenuAction.Retire,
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
        public void ContextMenu_CommandGeneral_AssignsRankAndRefreshesStrategyState()
        {
            _officer.AllowedRanks = new[] { OfficerRank.General };
            _testActions.OfficerCommandChangeResult = true;
            ContextMenuRequest request = _controller.CreateContextMenuForItem(
                _planet,
                _officer,
                10,
                20
            );
            StrategyMenuCommand command = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.Command)
                .SubmenuCommands.Single(item => item.Action == StrategyMenuAction.CommandGeneral);

            _controller.OnContextMenuCommandSelected(request, command);

            CollectionAssert.AreEqual(new ISceneNode[] { _officer }, _testActions.CommandItems);
            Assert.AreEqual(OfficerRank.General, _testActions.CommandRank);
        }

        [Test]
        public void ContextMenu_DirectOfficerMoveConfirm_StartsTargetingWithoutSourceWindow()
        {
            ContextMenuRequest request = _controller.CreateContextMenuForItem(
                _planet,
                _officer,
                10,
                20
            );
            StrategyMenuCommand command = request
                .Commands.Cast<StrategyMenuCommand>()
                .Single(item => item.Action == StrategyMenuAction.MoveConfirm);

            _controller.OnContextMenuCommandSelected(request, command);

            Assert.IsTrue(_targetingController.IsTargeting);
            Assert.IsInstanceOf<StrategyWindowTargetingSource>(
                _targetingController.ActiveRequest.Source
            );
            StrategyWindowTargetingSource source = (StrategyWindowTargetingSource)
                _targetingController.ActiveRequest.Source;
            Assert.IsNull(source.Window);
            CollectionAssert.AreEqual(new ISceneNode[] { _officer }, source.Items);
        }

        [Test]
        public void ViewDestroyed_InitializedSession_ReleasesPlanetAssociation()
        {
            DefenseWindowView view = OpenWindow(out UIWindow _);

            UIComponentTestHelper.InvokeLifecycle(view, "OnDestroy");

            Assert.IsNull(_controller.GetPlanet(view));
        }

        /// <summary>
        /// Creates a shortcut router bound to the rendered Defense window.
        /// </summary>
        /// <returns>The router using this fixture's window manager.</returns>
        private StrategyContextMenuRouter CreateRouter() =>
            new StrategyContextMenuRouter(
                _rootObject.GetComponentInChildren<StrategyContextMenuPresenter>(true),
                new ContextMenuController(),
                _windowManager,
                new IStrategyContextMenuProvider[] { _controller }
            );

        /// <summary>
        /// Points at a card without selecting it.
        /// </summary>
        /// <param name="view">The rendered grid.</param>
        /// <param name="index">The visible card index.</param>
        /// <returns>The hover event.</returns>
        private static PointerEventData HoverCard(DefenseWindowView view, int index)
        {
            var card = view.GetComponentsInChildren<StrategyUnitCardView>()
                .Single(item => item.Index == index);
            return new PointerEventData(null)
            {
                pointerCurrentRaycast = new RaycastResult { gameObject = card.gameObject },
            };
        }

        /// <summary>
        /// Opens a second Defense window and selects its only officer.
        /// </summary>
        /// <param name="officer">The officer selected in the second window.</param>
        /// <returns>The second window.</returns>
        private UIWindow SelectOfficerInSecondWindow(out Officer officer)
        {
            var planet = new Planet
            {
                InstanceID = "second",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
                DisplayName = "Second",
            };
            officer = new Officer
            {
                InstanceID = "other",
                OwnerInstanceID = _playerFactionId,
                DisplayImagePath = "entity",
            };
            planet.AddTestChild(officer);
            UIWindow secondWindow = _controller.Open(
                new GalaxyMapPlanet(new GalaxyPlanetSector(), planet, _playerFactionId),
                10,
                20,
                out bool _
            );
            PressCard(RenderCards(secondWindow), 0);
            return secondWindow;
        }

        /// <summary>
        /// Opens a rendered personnel grid containing six selectable officers.
        /// </summary>
        /// <returns>The initialized Defense window.</returns>
        private DefenseWindowView OpenSelectionGrid()
        {
            for (int index = 1; index < 6; index++)
            {
                _planet.Planet.AddTestChild(
                    new Officer
                    {
                        InstanceID = $"officer-{index}",
                        OwnerInstanceID = _playerFactionId,
                        DisplayImagePath = "entity",
                    }
                );
            }
            return RenderCards(_controller.Open(_planet, 20, 30, out bool _));
        }

        /// <summary>
        /// Renders and binds the cards for pointer interactions.
        /// </summary>
        /// <param name="window">The open Defense window.</param>
        /// <returns>The rendered view.</returns>
        private DefenseWindowView RenderCards(UIWindow window)
        {
            _windowManager.TryGetWindowView(window, out DefenseWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.RenderWindow(view, window, true);
            Canvas.ForceUpdateCanvases();
            foreach (
                StrategyUnitCardView card in view.GetComponentsInChildren<StrategyUnitCardView>()
            )
                UIComponentTestHelper.InvokeLifecycle(card, "Awake");
            return view;
        }

        /// <summary>
        /// Presses an officer card through its pointer gesture relay.
        /// </summary>
        /// <param name="view">The source Defense window.</param>
        /// <param name="index">The officer card to press.</param>
        /// <param name="button">The mouse button used for the gesture.</param>
        /// <returns>The pointer event used for the press.</returns>
        private static PointerEventData PressCard(
            DefenseWindowView view,
            int index,
            PointerEventData.InputButton button = PointerEventData.InputButton.Left
        )
        {
            StrategyUnitCardView card = view.GetComponentsInChildren<StrategyUnitCardView>()
                .Single(item => item.Index == index);
            PointerEventData eventData = new PointerEventData(null)
            {
                button = button,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    card.transform.TransformPoint(30, -35, 0)
                ),
                pointerCurrentRaycast = new RaycastResult { gameObject = card.gameObject },
            };
            card.GetComponent<UIPointerGestureRelay>().OnPointerDown(eventData);
            return eventData;
        }

        /// <summary>
        /// Extends selection through an officer card or empty grid space.
        /// </summary>
        /// <param name="view">The source Defense window.</param>
        /// <param name="clickBackground">Whether the gesture ends on empty grid space.</param>
        private void SelectRange(DefenseWindowView view, bool clickBackground)
        {
            _selectionModifiers = new SelectionModifierState(false, true);
            if (!clickBackground)
            {
                PressCard(view, 2);
                return;
            }

            ScrollAreaView scroll = view.GetComponentInChildren<ScrollAreaView>();
            view.OnPointerClick(
                new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = RectTransformUtility.WorldToScreenPoint(
                        null,
                        scroll.ContentRoot.TransformPoint(210, -100, 0)
                    ),
                    pointerCurrentRaycast = new RaycastResult
                    {
                        gameObject = scroll.ViewportRoot.gameObject,
                    },
                }
            );
        }

        /// <summary>
        /// Creates controller.
        /// </summary>
        /// <returns>The created controller.</returns>
        private DefenseWindowController CreateController()
        {
            return new DefenseWindowController(
                () => _uiContext,
                _targetingController,
                _windowLayer,
                _windowManager,
                (x, y) => new Vector2Int(x + 17, y + 19),
                () => _dirtyCount++,
                () => _selectionModifiers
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
        /// Creates ui context.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <returns>The created ui context.</returns>
        private UIContext CreateUIContext(GameRoot game)
        {
            FactionTheme playerTheme = new FactionTheme
            {
                FactionInstanceID = _playerFactionId,
                FactionPrimaryColorHex = "#ffffff",
                StrategyWindows = new StrategyWindowsTheme
                {
                    Defense = new DefenseWindowTheme { SelectionImagePath = "selection" },
                },
            };
            FactionThemes themes = new FactionThemes
            {
                new FactionTheme { FactionInstanceID = "DEFAULT" },
                playerTheme,
            };
            return new UIContext(
                game,
                new FactionThemeLibrary(themes),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>()),
                _ => _texture
            );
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
        private DefenseWindowView OpenWindow(out UIWindow window)
        {
            window = _controller.Open(_planet, 20, 30, out bool _);
            _windowManager.TryGetWindowView(window, out DefenseWindowView view);
            return view;
        }

        [ExecuteAlways]
        private sealed class ShortcutEventSystem : EventSystem { }

        [ExecuteAlways]
        private sealed class CardRaycaster : BaseRaycaster
        {
            public GameObject Card { get; set; }
            public GameObject Cover { get; set; }
            public override Camera eventCamera => null;
            public override int sortOrderPriority => int.MaxValue;

            /// <summary>
            /// Reports the optional overlay in front of the officer card.
            /// </summary>
            /// <param name="eventData">The pointer being tested.</param>
            /// <param name="resultAppendList">The hits collected by the event system.</param>
            public override void Raycast(
                PointerEventData eventData,
                List<RaycastResult> resultAppendList
            )
            {
                if (Cover != null)
                    resultAppendList.Add(
                        new RaycastResult
                        {
                            module = this,
                            gameObject = Cover,
                            depth = 2,
                        }
                    );
                resultAppendList.Add(
                    new RaycastResult
                    {
                        module = this,
                        gameObject = Card,
                        depth = 1,
                    }
                );
            }
        }

        private sealed class RecordingTargetingReceiver : ITargetingReceiver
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
            : IDefenseWindowActions,
                IIdleBarTrackingActions,
                IStrategyWindowCommandActions,
                IStrategyConfirmationActions
        {
            public bool IsIdleBarEnabled => true;

            public IReadOnlyList<ISceneNode> CommandItems { get; private set; }

            public OfficerRank CommandRank { get; private set; }

            public bool OfficerCommandChangeResult { get; set; }

            /// <summary>
            /// Records one requested officer command assignment.
            /// </summary>
            /// <param name="items">The selected Defense-window items.</param>
            /// <param name="rank">The requested rank.</param>
            /// <returns>The configured command result.</returns>
            public Task<bool> TrySetOfficerCommandAsync(
                IReadOnlyList<ISceneNode> items,
                OfficerRank rank
            )
            {
                CommandItems = items;
                CommandRank = rank;
                return Task.FromResult(OfficerCommandChangeResult);
            }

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
            /// Opens defense status window.
            /// </summary>
            /// <param name="target">The target.</param>
            public void OpenDefenseStatusWindow(StrategyStatusTarget target) { }

            /// <summary>
            /// Opens defense info window.
            /// </summary>
            /// <param name="target">The target.</param>
            public void OpenDefenseInfoWindow(StrategyStatusTarget target) { }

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
