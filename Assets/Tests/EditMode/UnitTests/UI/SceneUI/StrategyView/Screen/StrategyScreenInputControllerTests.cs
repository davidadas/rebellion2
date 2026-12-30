using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Screen
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class StrategyScreenInputControllerTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private GameObject _rootObject;
        private UIWindowManager _windowManager;
        private StrategyContextMenuRouter _contextMenuRouter;
        private GalaxyMapController _galaxyMapController;
        private TargetingController _targetingController;
        private StrategyDragController _dragController;
        private StrategyScreenInputController _controller;
        private UIWindow _window;
        private UIWindow _otherWindow;
        private Texture2D _dragTexture;
        private RecordingTargetingCursor _cursor;
        private RecordingTargetingReceiver _receiver;
        private IReadOnlyList<ISceneNode> _contextItems;
        private StrategyMissionTarget _mapTarget;
        private bool _resolvePosition;
        private bool _hasDragPreview;
        private bool _selectWindowTarget;
        private bool _openStatus;
        private int _sourceX;
        private int _sourceY;
        private int _selectWindowTargetCount;
        private int _openStatusCount;
        private int _dirtyCount;
        private int _overlayCount;
        private PointerEventData _selectedWindowEvent;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            StrategyContextMenuPresenter presenter =
                _rootObject.GetComponentInChildren<StrategyContextMenuPresenter>(true);
            _contextMenuRouter = new StrategyContextMenuRouter(
                presenter,
                new ContextMenuController(),
                _windowManager,
                Array.Empty<IStrategyContextMenuProvider>()
            );
            _cursor = new RecordingTargetingCursor();
            _receiver = new RecordingTargetingReceiver();
            _targetingController = new TargetingController(_cursor);
            _galaxyMapController = new GalaxyMapController(() => null);
            _dragTexture = new Texture2D(1, 1);
            _contextItems = Array.Empty<ISceneNode>();
            _mapTarget = null;
            _resolvePosition = true;
            _hasDragPreview = false;
            _selectWindowTarget = false;
            _openStatus = false;
            _sourceX = 40;
            _sourceY = 50;
            _selectWindowTargetCount = 0;
            _openStatusCount = 0;
            _dirtyCount = 0;
            _overlayCount = 0;
            _selectedWindowEvent = null;
            _dragController = CreateDragController();
            _controller = CreateController();
            _window = CreateRegisteredWindow("Window", 1);
            _otherWindow = CreateRegisteredWindow("OtherWindow", 2);
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_dragTexture != null)
                UnityEngine.Object.DestroyImmediate(_dragTexture);
            if (_rootObject != null)
                UnityEngine.Object.DestroyImmediate(_rootObject);
        }

        [Test]
        public void Constructor_NullDependency_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyScreenInputController(
                    null,
                    _targetingController,
                    _contextMenuRouter,
                    _windowManager,
                    TrySelectWindowTarget,
                    TryOpenStatus,
                    _dragController,
                    ResolvePosition,
                    MarkDirty,
                    RenderOverlay
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyScreenInputController(
                    _galaxyMapController,
                    null,
                    _contextMenuRouter,
                    _windowManager,
                    TrySelectWindowTarget,
                    TryOpenStatus,
                    _dragController,
                    ResolvePosition,
                    MarkDirty,
                    RenderOverlay
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyScreenInputController(
                    _galaxyMapController,
                    _targetingController,
                    null,
                    _windowManager,
                    TrySelectWindowTarget,
                    TryOpenStatus,
                    _dragController,
                    ResolvePosition,
                    MarkDirty,
                    RenderOverlay
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyScreenInputController(
                    _galaxyMapController,
                    _targetingController,
                    _contextMenuRouter,
                    null,
                    TrySelectWindowTarget,
                    TryOpenStatus,
                    _dragController,
                    ResolvePosition,
                    MarkDirty,
                    RenderOverlay
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyScreenInputController(
                    _galaxyMapController,
                    _targetingController,
                    _contextMenuRouter,
                    _windowManager,
                    null,
                    TryOpenStatus,
                    _dragController,
                    ResolvePosition,
                    MarkDirty,
                    RenderOverlay
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyScreenInputController(
                    _galaxyMapController,
                    _targetingController,
                    _contextMenuRouter,
                    _windowManager,
                    TrySelectWindowTarget,
                    null,
                    _dragController,
                    ResolvePosition,
                    MarkDirty,
                    RenderOverlay
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyScreenInputController(
                    _galaxyMapController,
                    _targetingController,
                    _contextMenuRouter,
                    _windowManager,
                    TrySelectWindowTarget,
                    TryOpenStatus,
                    null,
                    ResolvePosition,
                    MarkDirty,
                    RenderOverlay
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyScreenInputController(
                    _galaxyMapController,
                    _targetingController,
                    _contextMenuRouter,
                    _windowManager,
                    TrySelectWindowTarget,
                    TryOpenStatus,
                    _dragController,
                    null,
                    MarkDirty,
                    RenderOverlay
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyScreenInputController(
                    _galaxyMapController,
                    _targetingController,
                    _contextMenuRouter,
                    _windowManager,
                    TrySelectWindowTarget,
                    TryOpenStatus,
                    _dragController,
                    ResolvePosition,
                    null,
                    RenderOverlay
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyScreenInputController(
                    _galaxyMapController,
                    _targetingController,
                    _contextMenuRouter,
                    _windowManager,
                    TrySelectWindowTarget,
                    TryOpenStatus,
                    _dragController,
                    ResolvePosition,
                    MarkDirty,
                    null
                )
            );
        }

        [Test]
        public void PointerHandlers_NullOrUnresolvedEvent_DoNothing()
        {
            PointerEventData eventData = CreatePointerEvent(_window.gameObject);
            _resolvePosition = false;

            _controller.OnPointerDown(null);
            _controller.OnPointerUp(null);
            _controller.OnPointerMove(null);
            _controller.OnDrag(null);
            _controller.OnPointerClick(null);
            _controller.OnPointerDown(eventData);
            _controller.OnPointerMove(eventData);
            _controller.OnDrag(eventData);
            _controller.OnPointerClick(eventData);

            Assert.AreEqual(0, _dirtyCount);
            Assert.AreEqual(0, _overlayCount);
            Assert.AreSame(_otherWindow, _windowManager.ActiveWindow);
        }

        [Test]
        public void OnPointerDown_LeftWindow_FocusesWindowAndMarksDirty()
        {
            PointerEventData eventData = CreatePointerEvent(_window.gameObject);

            _controller.OnPointerDown(eventData);

            Assert.AreSame(_window, _windowManager.ActiveWindow);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OnPointerDown_RightWindow_OpensContextMenuAndMarksDirty()
        {
            PointerEventData eventData = CreatePointerEvent(
                _window.gameObject,
                PointerEventData.InputButton.Right
            );

            _controller.OnPointerDown(eventData);

            Assert.IsTrue(_contextMenuRouter.IsOpen);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OnPointerDown_ActiveTargeting_MovesCursorAndSuppressesNextClick()
        {
            BeginTargeting();
            PointerEventData eventData = CreateStatusDoubleClickEvent(_window);

            _controller.OnPointerDown(eventData);
            _controller.OnPointerClick(eventData);

            Assert.AreEqual(_sourceX, _cursor.LastX);
            Assert.AreEqual(_sourceY, _cursor.LastY);
            Assert.AreEqual(1, _cursor.MoveCount);
            Assert.AreEqual(0, _openStatusCount);
        }

        [Test]
        public void OnPointerUp_TargetingWindowAccepted_MarksDirtyAndSuppressesClick()
        {
            BeginTargeting();
            _selectWindowTarget = true;
            PointerEventData eventData = CreateStatusDoubleClickEvent(_window);

            _controller.OnPointerUp(eventData);
            _controller.OnPointerClick(eventData);

            Assert.AreEqual(1, _selectWindowTargetCount);
            Assert.AreSame(eventData, _selectedWindowEvent);
            Assert.AreEqual(1, _dirtyCount);
            Assert.AreEqual(0, _openStatusCount);
            Assert.AreEqual(0, _receiver.CancelledCount);
        }

        [Test]
        public void OnPointerUp_TargetingWithoutTarget_CancelsAndMarksDirty()
        {
            BeginTargeting();
            PointerEventData eventData = CreatePointerEvent(null);

            _controller.OnPointerUp(eventData);

            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.AreEqual(1, _receiver.CancelledCount);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OnPointerUp_TargetingRightButton_MovesCursorWithoutCancelling()
        {
            BeginTargeting();
            PointerEventData eventData = CreatePointerEvent(
                _window.gameObject,
                PointerEventData.InputButton.Right
            );

            _controller.OnPointerUp(eventData);

            Assert.IsTrue(_targetingController.IsTargeting);
            Assert.AreEqual(1, _cursor.MoveCount);
            Assert.AreEqual(0, _receiver.CancelledCount);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OnPointerUp_RightButtonWithoutTargeting_DoesNotMarkDirty()
        {
            PointerEventData eventData = CreatePointerEvent(
                _window.gameObject,
                PointerEventData.InputButton.Right
            );

            _controller.OnPointerUp(eventData);

            Assert.AreEqual(0, _dirtyCount);
        }

        [Test]
        public void OnPointerUp_UnresolvedItemCandidate_ClearsDragAndMarksDirty()
        {
            _contextItems = new ISceneNode[] { new Officer() };
            PointerEventData eventData = CreatePointerEvent(_window.gameObject);
            _controller.StartItemDrag(_window, eventData);
            _resolvePosition = false;

            _controller.OnPointerUp(eventData);

            Assert.AreEqual(1, _dirtyCount);
            Assert.IsFalse(_dragController.TryGetOverlay(out _, out _));
        }

        [Test]
        public void CompleteItemDrag_ActiveTargeting_ClearsCandidateWithoutCancellingTargeting()
        {
            BeginTargeting();
            _contextItems = new ISceneNode[] { new Officer() };
            PointerEventData eventData = CreatePointerEvent(_window.gameObject);
            _controller.StartItemDrag(_window, eventData);

            _controller.CompleteItemDrag(eventData);

            Assert.IsTrue(_targetingController.IsTargeting);
            Assert.IsFalse(_dragController.TryCancelItemDrag());
            Assert.AreEqual(0, _receiver.CancelledCount);
        }

        [Test]
        public void CompleteItemDrag_ClearedCandidate_AllowsSingleCancelToCloseActiveWindow()
        {
            _windowManager.Focus(_window);
            _contextItems = new ISceneNode[] { new Officer() };
            PointerEventData eventData = CreatePointerEvent(_window.gameObject);
            _controller.StartItemDrag(_window, eventData);
            UIWindow closedWindow = null;
            _windowManager.WindowCloseRequested += window => closedWindow = window;
            CancelStack cancelStack = new CancelStack();
            cancelStack.Register(_windowManager);
            cancelStack.Register(_controller);

            _controller.CompleteItemDrag(eventData);
            bool cancelled = cancelStack.TryCancel();

            Assert.IsTrue(cancelled);
            Assert.AreSame(_window, closedWindow);
        }

        [Test]
        public void TryCancel_UndoableTargeting_ConsumesCancelBeforeActiveWindow()
        {
            _windowManager.Focus(_window);
            RecordingUndoTargetingReceiver receiver = new RecordingUndoTargetingReceiver();
            _targetingController.Begin(new TargetingRequest("Target", null, receiver));
            UIWindow closedWindow = null;
            _windowManager.WindowCloseRequested += window => closedWindow = window;
            CancelStack cancelStack = new CancelStack();
            cancelStack.Register(_windowManager);
            cancelStack.Register(_controller);

            bool cancelled = cancelStack.TryCancel();

            Assert.IsTrue(cancelled);
            Assert.IsTrue(_targetingController.IsTargeting);
            Assert.AreEqual(1, receiver.UndoCount);
            Assert.IsNull(closedWindow);
        }

        [Test]
        public void CancelTargeting_ActiveThenInactive_ReturnsMatchingState()
        {
            BeginTargeting();

            bool first = _controller.CancelTargeting();
            bool second = _controller.TryCancel();

            Assert.IsTrue(first);
            Assert.IsFalse(second);
            Assert.AreEqual(1, _receiver.CancelledCount);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void TryCancel_ActiveItemDrag_ClearsTargetingAndOverlay()
        {
            _contextItems = new ISceneNode[] { new Officer() };
            _hasDragPreview = true;
            PointerEventData eventData = CreatePointerEvent(_window.gameObject);
            _sourceX = 10;
            _sourceY = 20;
            _controller.StartItemDrag(_window, eventData);
            _sourceX = 40;
            _sourceY = 50;
            _controller.OnDrag(eventData);

            bool cancelled = _controller.TryCancel();

            Assert.IsTrue(cancelled);
            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.IsFalse(_dragController.TryGetOverlay(out _, out _));
            Assert.AreEqual(2, _overlayCount);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void TryCancel_ReplacedManufacturingDrag_PreservesNewRequest()
        {
            _hasDragPreview = true;
            PointerEventData pointer = CreatePointerEvent(_window.gameObject);
            var source = new FacilityWindowController.FacilityDestinationTargetingSource(
                _window,
                null,
                "producer",
                new[] { FacilityWindowTab.Shipyards }
            );
            _controller.StartItemDrag(
                _window,
                pointer,
                new TargetingRequest("Drag", source, _receiver)
            );
            _sourceX += 4;
            _controller.OnDrag(pointer);
            Assert.IsTrue(_dragController.TryGetOverlay(out _, out _));
            var next = new TargetingRequest("New", _otherWindow, _receiver);
            _targetingController.Begin(next);

            Assert.IsTrue(_controller.TryCancel());

            Assert.AreSame(next, _targetingController.ActiveRequest);
            Assert.IsFalse(_dragController.TryGetOverlay(out _, out _));
        }

        [Test]
        public void OnPointerMove_ActiveTargeting_MovesCursor()
        {
            BeginTargeting();
            PointerEventData eventData = CreatePointerEvent(null);

            _controller.OnPointerMove(eventData);

            Assert.AreEqual(1, _cursor.MoveCount);
            Assert.AreEqual(_sourceX, _cursor.LastX);
            Assert.AreEqual(_sourceY, _cursor.LastY);
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(true, false)]
        public void StartItemDrag_CustomRequest_OnlyTargetsAfterThresholdAndCancelsOnMiss(
            bool drag,
            bool resolveRelease
        )
        {
            _hasDragPreview = true;
            PointerEventData pointer = CreatePointerEvent(_window.gameObject);
            TargetingRequest request = new("Select destination", _window, _receiver);

            _controller.StartItemDrag(_window, pointer, request);
            _sourceX += 2;
            _controller.OnDrag(pointer);
            Assert.IsFalse(_targetingController.IsTargeting);
            if (drag)
            {
                _sourceX += 10;
                _controller.OnDrag(pointer);
                Assert.AreSame(request, _targetingController.ActiveRequest);
                Assert.IsTrue(_dragController.TryGetOverlay(out _, out _));
            }

            _resolvePosition = resolveRelease;
            _controller.CompleteItemDrag(pointer);
            Assert.IsFalse(_dragController.TryGetOverlay(out _, out _));
            Assert.IsFalse(_targetingController.IsTargeting);
            Assert.AreEqual(drag ? 1 : 0, _receiver.CancelledCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CompleteItemDrag_CustomRequest_UsesMapOnlyWhenNoWindowHandledDrop(
            bool windowHandled
        )
        {
            _hasDragPreview = true;
            PointerEventData pointer = CreatePointerEvent(_window.gameObject);
            var planet = new Rebellion.Game.Galaxy.Planet { InstanceID = "destination" };
            var projection = new GalaxyMapPlanet(
                new Rebellion.Game.Galaxy.PlanetSector(),
                planet,
                "FNALL1"
            );
            _mapTarget = new StrategyMissionTarget(projection, planet);
            var windowTarget = new StrategyMissionTarget(projection, new CapitalShip());
            var nextRequest = new TargetingRequest("Next command", _otherWindow, _receiver);

            _controller.StartItemDrag(
                _window,
                pointer,
                new TargetingRequest("Select destination", _window, _receiver)
            );
            _sourceX += 10;
            _controller.OnDrag(pointer);
            if (windowHandled)
            {
                Assert.IsTrue(_targetingController.TrySelectTarget(windowTarget));
                _targetingController.Begin(nextRequest);
            }

            _controller.CompleteItemDrag(pointer);

            Assert.AreSame(windowHandled ? windowTarget : _mapTarget, _receiver.SelectedTarget);
            Assert.AreSame(windowHandled ? nextRequest : null, _targetingController.ActiveRequest);
            Assert.AreEqual(0, _receiver.CancelledCount);
            Assert.IsFalse(_dragController.TryGetOverlay(out _, out _));
        }

        [TestCase(3, 3, false)]
        [TestCase(4, 0, true)]
        [TestCase(0, -4, true)]
        [TestCase(0, 0, false)]
        public void OnDrag_ManufacturingCard_ChecksReleaseFromFirstMove(
            int dx,
            int dy,
            bool accepted
        )
        {
            _hasDragPreview = true;
            PointerEventData pointer = CreatePointerEvent(_window.gameObject);
            var source = new FacilityWindowController.FacilityDestinationTargetingSource(
                _window,
                null,
                "producer",
                new[] { FacilityWindowTab.Shipyards }
            );
            var request = new TargetingRequest("Destination", source, _receiver);
            _controller.StartItemDrag(_window, pointer, request);
            _controller.OnDrag(pointer);
            Assert.IsFalse(_dragController.TryGetOverlay(out _, out _));
            _sourceX++;
            _controller.OnDrag(pointer);
            Assert.IsTrue(_dragController.TryGetOverlay(out _, out _));
            int originX = _sourceX;
            _sourceX += 20;
            _controller.OnDrag(pointer);
            _sourceX = originX + dx;
            _sourceY += dy;
            Assert.AreEqual(accepted, source.CanDrop());
            _controller.CompleteItemDrag(pointer);
            Assert.IsFalse(_dragController.TryGetOverlay(out _, out _));
        }

        [Test]
        public void OnDrag_ItemCandidateStartsPreview_RendersOverlayAndSuppressesClick()
        {
            _contextItems = new ISceneNode[] { new Officer() };
            _hasDragPreview = true;
            PointerEventData eventData = CreateStatusDoubleClickEvent(_window);
            _sourceX = 10;
            _sourceY = 20;
            _controller.StartItemDrag(_window, eventData);
            _sourceX = 40;
            _sourceY = 50;

            _controller.OnDrag(eventData);
            _controller.OnPointerClick(eventData);

            Assert.AreEqual(1, _overlayCount);
            Assert.AreEqual(0, _openStatusCount);
        }

        [Test]
        public void OnPointerClick_StatusDoubleClick_OpensStatusAndMarksDirty()
        {
            _openStatus = true;
            PointerEventData eventData = CreateStatusDoubleClickEvent(_window);

            _controller.OnPointerClick(eventData);

            Assert.AreEqual(1, _openStatusCount);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OnPointerClick_NonactivatingClicks_DoNotOpenStatus()
        {
            _openStatus = true;

            _controller.OnPointerClick(
                CreatePointerEvent(_window.gameObject, PointerEventData.InputButton.Left, 1)
            );
            _controller.OnPointerClick(
                CreatePointerEvent(_window.gameObject, PointerEventData.InputButton.Right, 2)
            );

            Assert.AreEqual(0, _openStatusCount);
            Assert.AreEqual(0, _dirtyCount);
        }

        [Test]
        public void OnPointerClick_UnmarkedWindowDoubleClick_MarksWindowDirtyWithoutOpeningStatus()
        {
            _openStatus = true;
            PointerEventData eventData = CreatePointerEvent(
                _window.gameObject,
                PointerEventData.InputButton.Left,
                2
            );

            _controller.OnPointerClick(eventData);

            Assert.AreEqual(0, _openStatusCount);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void SuppressNextClick_RepeatedStatusDoubleClick_IgnoresFirstAndHandlesSecond()
        {
            _openStatus = true;
            PointerEventData eventData = CreateStatusDoubleClickEvent(_window);
            _controller.SuppressNextClick();

            _controller.OnPointerClick(eventData);
            _controller.OnPointerClick(eventData);

            Assert.AreEqual(1, _openStatusCount);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void StartItemDrag_NullWindow_DoesNotCreateCandidate()
        {
            _contextItems = new ISceneNode[] { new Officer() };
            _hasDragPreview = true;
            PointerEventData eventData = CreatePointerEvent(null);

            _controller.StartItemDrag(null, eventData);
            _controller.OnDrag(eventData);

            Assert.AreEqual(0, _overlayCount);
            Assert.IsFalse(_dragController.TryGetOverlay(out _, out _));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task OnPointerUp_SubmissionPending_PreservesActiveRequestAsync(
            bool resolvesPosition
        )
        {
            _receiver.SubmissionCompletion = new TaskCompletionSource<bool>();
            TargetingRequest request = new("Target", null, _receiver, true);
            _targetingController.Begin(request);
            Task<bool> submission = _controller.SubmitTargetingAsync();
            _resolvePosition = resolvesPosition;

            try
            {
                _controller.OnPointerUp(CreatePointerEvent(_window.gameObject));

                Assert.AreSame(request, _targetingController.ActiveRequest);
            }
            finally
            {
                _receiver.SubmissionCompletion.SetResult(false);
                await submission;
            }
        }

        [Test]
        public async Task SubmitTargetingAsync_CancelledRequestAccepted_DoesNotConsumeLaterClickAsync()
        {
            _receiver.SubmissionCompletion = new TaskCompletionSource<bool>();
            _targetingController.Begin(new TargetingRequest("Target", null, _receiver, true));
            Task<bool> submission = _controller.SubmitTargetingAsync();
            _targetingController.Cancel();
            _openStatus = true;
            PointerEventData eventData = CreateStatusDoubleClickEvent(_window);
            _controller.OnPointerDown(eventData);

            _receiver.SubmissionCompletion.SetResult(true);
            await submission;
            _controller.OnPointerUp(eventData);
            _controller.OnPointerClick(eventData);

            Assert.AreEqual(1, _openStatusCount);
        }

        /// <summary>
        /// Creates controller.
        /// </summary>
        /// <returns>The created controller.</returns>
        private StrategyScreenInputController CreateController()
        {
            return new StrategyScreenInputController(
                _galaxyMapController,
                _targetingController,
                _contextMenuRouter,
                _windowManager,
                TrySelectWindowTarget,
                TryOpenStatus,
                _dragController,
                ResolvePosition,
                MarkDirty,
                RenderOverlay
            );
        }

        /// <summary>
        /// Creates drag controller.
        /// </summary>
        /// <returns>The created drag controller.</returns>
        private StrategyDragController CreateDragController()
        {
            return new StrategyDragController(
                _targetingController,
                _ => _contextItems,
                ResolveDragPreview,
                ResolvePosition,
                _ => _mapTarget,
                new WindowCommandActions(),
                5
            );
        }

        /// <summary>
        /// Creates registered window.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="id">The id.</param>
        /// <returns>The created registered window.</returns>
        private UIWindow CreateRegisteredWindow(string name, int id)
        {
            GameObject windowObject = new GameObject(
                name,
                typeof(RectTransform),
                typeof(CanvasGroup),
                typeof(UIWindow)
            );
            windowObject.transform.SetParent(_windowManager.transform, false);
            UIWindow window = windowObject.GetComponent<UIWindow>();
            window.Configure(id, 0, 0, 100, 100, false, true, true);
            _windowManager.Register(window, false);
            return window;
        }

        /// <summary>
        /// Creates status double click event.
        /// </summary>
        /// <param name="window">The window.</param>
        /// <returns>The created status double click event.</returns>
        private PointerEventData CreateStatusDoubleClickEvent(UIWindow window)
        {
            GameObject target = new GameObject("StatusTarget", typeof(RectTransform));
            target.transform.SetParent(window.transform, false);
            target.AddComponent<StatusDoubleClickTarget>();
            return CreatePointerEvent(target, PointerEventData.InputButton.Left, 2);
        }

        /// <summary>
        /// Creates pointer event.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <param name="button">The button.</param>
        /// <param name="clickCount">The click count.</param>
        /// <returns>The created pointer event.</returns>
        private static PointerEventData CreatePointerEvent(
            GameObject target,
            PointerEventData.InputButton button = PointerEventData.InputButton.Left,
            int clickCount = 1
        )
        {
            return new PointerEventData(null)
            {
                button = button,
                clickCount = clickCount,
                pointerId = -1,
                pressPosition = new Vector2(10, 20),
                pointerCurrentRaycast = new RaycastResult { gameObject = target },
                pointerPressRaycast = new RaycastResult { gameObject = target },
            };
        }

        /// <summary>
        /// Executes begin targeting.
        /// </summary>
        private void BeginTargeting()
        {
            _targetingController.Begin(new TargetingRequest("Target", this, _receiver), 1, 2);
        }

        /// <summary>
        /// Resolves position.
        /// </summary>
        /// <param name="eventData">The event data.</param>
        /// <param name="screenPosition">The screen position.</param>
        /// <param name="x">Receives the x.</param>
        /// <param name="y">Receives the y.</param>
        /// <returns>True when the operation succeeds; otherwise false.</returns>
        private bool ResolvePosition(
            PointerEventData eventData,
            Vector2 screenPosition,
            out int x,
            out int y
        )
        {
            x = _sourceX;
            y = _sourceY;
            return _resolvePosition;
        }

        /// <summary>
        /// Resolves drag preview.
        /// </summary>
        /// <param name="window">The window.</param>
        /// <param name="sourceX">The source x.</param>
        /// <param name="sourceY">The source y.</param>
        /// <param name="preview">Receives the preview.</param>
        /// <returns>True when the operation succeeds; otherwise false.</returns>
        private bool ResolveDragPreview(
            UIWindow window,
            int sourceX,
            int sourceY,
            out DragPreview preview
        )
        {
            preview = DragPreviewTestFactory.Create(_dragTexture, 20, 30, 2, 3);
            return _hasDragPreview;
        }

        /// <summary>
        /// Attempts select window target.
        /// </summary>
        /// <param name="window">The window.</param>
        /// <param name="eventData">The pointer event used to resolve the target.</param>
        /// <returns>True when the operation succeeds; otherwise false.</returns>
        private bool TrySelectWindowTarget(UIWindow window, PointerEventData eventData)
        {
            _selectWindowTargetCount++;
            _selectedWindowEvent = eventData;
            return _selectWindowTarget;
        }

        /// <summary>
        /// Attempts open status.
        /// </summary>
        /// <param name="window">The window.</param>
        /// <returns>True when the operation succeeds; otherwise false.</returns>
        private bool TryOpenStatus(UIWindow window)
        {
            _openStatusCount++;
            return _openStatus;
        }

        /// <summary>
        /// Executes mark dirty.
        /// </summary>
        private void MarkDirty()
        {
            _dirtyCount++;
        }

        /// <summary>
        /// Renders overlay.
        /// </summary>
        private void RenderOverlay()
        {
            _overlayCount++;
        }

        private sealed class RecordingTargetingCursor : ITargetingCursor
        {
            public int MoveCount { get; private set; }
            public int LastX { get; private set; }
            public int LastY { get; private set; }

            /// <summary>
            /// Shows the requested operation.
            /// </summary>
            /// <param name="x">The x.</param>
            /// <param name="y">The y.</param>
            public void Show(int x, int y) { }

            /// <summary>
            /// Executes move to.
            /// </summary>
            /// <param name="x">The x.</param>
            /// <param name="y">The y.</param>
            public void MoveTo(int x, int y)
            {
                MoveCount++;
                LastX = x;
                LastY = y;
            }

            /// <summary>
            /// Hides the requested operation.
            /// </summary>
            public void Hide() { }
        }

        private sealed class RecordingTargetingReceiver
            : ITargetingReceiver,
                ITargetingSubmissionReceiver
        {
            public int CancelledCount { get; private set; }
            public object SelectedTarget { get; private set; }
            public TaskCompletionSource<bool> SubmissionCompletion { get; set; }

            /// <summary>
            /// Supplies the configured submission completion without executing an order.
            /// </summary>
            /// <param name="request">The submitted targeting request.</param>
            /// <returns>The deferred completion or a rejected submission.</returns>
            public Task<bool> TrySubmitTargetingAsync(TargetingRequest request) =>
                SubmissionCompletion?.Task ?? Task.FromResult(false);

            /// <summary>
            /// Executes on target selected.
            /// </summary>
            /// <param name="request">The request.</param>
            /// <param name="target">The target.</param>
            public void OnTargetSelected(TargetingRequest request, object target)
            {
                SelectedTarget = target;
            }

            /// <summary>
            /// Executes on targeting cancelled.
            /// </summary>
            /// <param name="request">The request.</param>
            public void OnTargetingCancelled(TargetingRequest request)
            {
                CancelledCount++;
            }
        }

        private sealed class RecordingUndoTargetingReceiver
            : ITargetingReceiver,
                ITargetingUndoReceiver
        {
            public int UndoCount { get; private set; }

            /// <summary>
            /// Handles a selected target without ending the repeating request.
            /// </summary>
            /// <param name="request">The active request.</param>
            /// <param name="target">The selected target.</param>
            public void OnTargetSelected(TargetingRequest request, object target) { }

            /// <summary>
            /// Handles cancellation after the receiver declines to keep targeting active.
            /// </summary>
            /// <param name="request">The canceled request.</param>
            public void OnTargetingCancelled(TargetingRequest request) { }

            /// <summary>
            /// Records one targeting undo and keeps the request active.
            /// </summary>
            /// <param name="request">The active request.</param>
            /// <returns>True so the current cancellation is consumed by targeting.</returns>
            public bool TryUndoTargeting(TargetingRequest request)
            {
                UndoCount++;
                return true;
            }
        }

        private sealed class WindowCommandActions : IStrategyWindowCommandActions
        {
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

        private sealed class StatusDoubleClickTarget
            : MonoBehaviour,
                IStrategyStatusDoubleClickTarget { }
    }
}
