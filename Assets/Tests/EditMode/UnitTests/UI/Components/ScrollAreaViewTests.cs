using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    public class ScrollAreaViewTests
    {
        private RectTransform _contentRoot;
        private ScrollAreaDragRelay _dragRelay;
        private GameObject _rootObject;
        private ScrollAreaView _scrollArea;
        private Scrollbar _scrollbar;
        private Button _scrollDownButton;
        private Button _scrollUpButton;
        private RectTransform _scrollRoot;
        private RectTransform _slidingAreaRoot;
        private RectTransform _trackBackgroundRoot;
        private RectTransform _viewportRoot;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _rootObject = new GameObject(
                "ScrollArea",
                typeof(RectTransform),
                typeof(ScrollAreaView)
            );
            _rootObject.SetActive(false);
            _scrollArea = _rootObject.GetComponent<ScrollAreaView>();
            _scrollRoot = CreateRect("ScrollRect", _rootObject.transform, 100, 50);
            ScrollRect scrollRect = _scrollRoot.gameObject.AddComponent<ScrollRect>();
            _viewportRoot = CreateRect("Viewport", _scrollRoot, 100, 50);
            _contentRoot = CreateRect("Content", _viewportRoot, 100, 50);
            scrollRect.viewport = _viewportRoot;
            scrollRect.content = _contentRoot;
            GameObject scrollbarObject = new GameObject(
                "Scrollbar",
                typeof(RectTransform),
                typeof(Scrollbar)
            );
            scrollbarObject.transform.SetParent(_rootObject.transform, false);
            _scrollbar = scrollbarObject.GetComponent<Scrollbar>();
            _trackBackgroundRoot = CreateRect("Track", scrollbarObject.transform, 10, 30);
            _slidingAreaRoot = CreateRect("SlidingArea", scrollbarObject.transform, 10, 30);
            _scrollUpButton = CreateButton("ScrollUpButton", scrollbarObject.transform, 10, 8);
            _scrollDownButton = CreateButton("ScrollDownButton", scrollbarObject.transform, 10, 12);
            _dragRelay = _scrollRoot.gameObject.AddComponent<ScrollAreaDragRelay>();
            SetField("scrollRect", scrollRect);
            SetField("contentRoot", _contentRoot);
            SetField("scrollbar", _scrollbar);
            SetField("trackBackgroundRoot", _trackBackgroundRoot);
            SetField("slidingAreaRoot", _slidingAreaRoot);
            SetField("scrollUpButton", _scrollUpButton);
            SetField("scrollDownButton", _scrollDownButton);
            SetField("dragRelay", _dragRelay);
            _rootObject.SetActive(true);
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_rootObject);
        }

        /// <summary>
        /// Keeps the themed thumb proportional and contained after feature-specific layout.
        /// </summary>
        /// <param name="position">The requested normalized scroll position.</param>
        [TestCase(0f)]
        [TestCase(0.5f)]
        [TestCase(1f)]
        [Category("RequiresMedia")]
        public void SetLayout_MenuPrefab_KeepsSlicedThumbInsideTrack(float position)
        {
            GameObject root = UIComponentTestHelper.InstantiatePrefab(
                "Assets/Prefabs/UI/Common/MenuScrollArea.prefab"
            );
            try
            {
                ScrollAreaView area = root.GetComponent<ScrollAreaView>();
                area.SetLayout(
                    Vector2.zero,
                    new Vector2(344, 328),
                    new Vector2(350, 16),
                    new Vector2(12, 312)
                );
                area.SetContentHeight(446, 26, true);
                area.VerticalNormalizedPosition = position;
                Scrollbar scrollbar = root.GetComponentInChildren<Scrollbar>();
                RectTransform handle = scrollbar.handleRect;
                RectTransform track = handle.parent as RectTransform;
                Bounds thumbBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                    track,
                    handle
                );
                Image frame = handle
                    .GetComponentsInChildren<Image>()
                    .First(image => image.type == Image.Type.Sliced);

                Assert.AreEqual(track.rect.height * scrollbar.size, handle.rect.height, 0.001f);
                Assert.GreaterOrEqual(thumbBounds.min.y, track.rect.yMin - 0.001f);
                Assert.LessOrEqual(thumbBounds.max.y, track.rect.yMax + 0.001f);
                Assert.AreEqual(Vector2.zero, handle.sizeDelta);
                Assert.AreNotEqual(Vector4.zero, frame.sprite.border);
                Assert.IsNotNull(frame.GetComponent<ContentSpriteBinding>());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Properties_ConfiguredHierarchy_ReturnAuthoredGeometry()
        {
            Assert.AreSame(_contentRoot, _scrollArea.ContentRoot);
            Assert.AreSame(_viewportRoot, _scrollArea.ViewportRoot);
            Assert.AreSame(_scrollRoot, _scrollArea.ScrollRoot);
            Assert.AreEqual(100f, _scrollArea.ViewportWidth);
            Assert.AreEqual(50f, _scrollArea.ViewportHeight);
        }

        [Test]
        public void Properties_MissingRequiredReference_ThrowsMissingReferenceException()
        {
            SetField("contentRoot", null);

            Assert.Throws<MissingReferenceException>(() => _ = _scrollArea.ContentRoot);
        }

        [Test]
        public void Apply_InterfaceLayer_ResizesTheListContentsAndRestoresTheirMargins()
        {
            var rect = (RectTransform)_scrollArea.transform;
            UILayout.SetSourceRect(rect, 7, 8, 112, 52);
            _scrollArea.SetLayout(
                new Vector2(1, 2),
                new Vector2(100, 50),
                new Vector2(102, 2),
                new Vector2(10, 50)
            );
            _scrollArea.SetContentHeight(500, 20, true);
            var layer = _rootObject.AddComponent<InterfaceLayerBinding>();
            layer.Configure("Window/Results");
            InterfaceLayerBinding.Apply(
                _rootObject,
                new[]
                {
                    new InterfaceLayer
                    {
                        ID = layer.ID,
                        X = 5,
                        Y = 7,
                        Width = 152,
                        Height = 72,
                    },
                }
            );
            Canvas.ForceUpdateCanvases();
            Assert.That(UILayout.GetSourceRect(rect), Is.EqualTo(new RectInt(5, 7, 152, 72)));
            Assert.That(
                UILayout.GetSourceRect(_viewportRoot).size,
                Is.EqualTo(new Vector2Int(140, 70))
            );
            Assert.That(
                UILayout.GetSourceRect(_contentRoot).size,
                Is.EqualTo(new Vector2Int(140, 500))
            );
            Assert.That(
                UILayout.GetSourceRect((RectTransform)_scrollbar.transform),
                Is.EqualTo(new RectInt(142, 2, 10, 70))
            );
            InterfaceLayerBinding.Apply(_rootObject, null, restoreDefaults: true);
            Assert.That(UILayout.GetSourceRect(rect), Is.EqualTo(new RectInt(7, 8, 112, 52)));
            Assert.That(
                UILayout.GetSourceRect(_viewportRoot).size,
                Is.EqualTo(new Vector2Int(100, 50))
            );
            Assert.That(
                UILayout.GetSourceRect((RectTransform)_scrollbar.transform),
                Is.EqualTo(new RectInt(102, 2, 10, 50))
            );
        }

        [Test]
        public void SetLayout_Bounds_AppliesViewportScrollbarAndChildGeometry()
        {
            _scrollArea.SetLayout(
                new Vector2(1, 2),
                new Vector2(120, 60),
                new Vector2(130, 4),
                new Vector2(14, 100)
            );

            Assert.AreEqual(new RectInt(1, 2, 120, 60), UILayout.GetSourceRect(_scrollRoot));
            Assert.AreEqual(new RectInt(0, 0, 120, 60), UILayout.GetSourceRect(_viewportRoot));
            Assert.AreEqual(new RectInt(0, 0, 120, 60), UILayout.GetSourceRect(_contentRoot));
            Assert.AreEqual(
                new RectInt(130, 4, 14, 100),
                UILayout.GetSourceRect(_scrollbar.transform as RectTransform)
            );
            Assert.AreEqual(
                new RectInt(0, 0, 14, 8),
                UILayout.GetSourceRect(_scrollUpButton.transform as RectTransform)
            );
            Assert.AreEqual(
                new RectInt(0, 88, 14, 12),
                UILayout.GetSourceRect(_scrollDownButton.transform as RectTransform)
            );
            Assert.AreEqual(
                new RectInt(0, 8, 14, 80),
                UILayout.GetSourceRect(_trackBackgroundRoot)
            );
            Assert.AreEqual(new RectInt(0, 8, 14, 80), UILayout.GetSourceRect(_slidingAreaRoot));
        }

        /// <summary>
        /// Verifies that refreshing shared layout geometry does not discard established scrolling.
        /// </summary>
        [Test]
        public void SetLayout_AfterContentLayout_PreservesContentHeightAndScrollPosition()
        {
            _scrollArea.SetContentHeight(200, 10, true);
            _scrollRoot.GetComponent<ScrollRect>().verticalNormalizedPosition = 0.5f;
            float scrollOffset = _contentRoot.anchoredPosition.y;

            _scrollArea.SetLayout(
                new Vector2(1, 2),
                new Vector2(120, 50),
                new Vector2(130, 4),
                new Vector2(14, 100)
            );

            Assert.AreEqual(120f, _contentRoot.rect.width);
            Assert.AreEqual(200f, _contentRoot.rect.height);
            Assert.AreEqual(scrollOffset, _contentRoot.anchoredPosition.y);

            _scrollArea.SetContentHeight(200, 10, false);

            Assert.AreEqual(0.5f, _scrollbar.value, 0.01f);
        }

        [Test]
        public void SetLayout_ViewportShrinksThenGrows_RechecksScrollbarVisibility()
        {
            _scrollArea.SetContentHeight(35, 5, true);
            Assert.That(_scrollbar.gameObject.activeSelf, Is.False);
            foreach (int height in new[] { 20, 75 })
            {
                _scrollArea.SetLayout(
                    Vector2.zero,
                    new Vector2(100, height),
                    new Vector2(100, 0),
                    new Vector2(10, height)
                );
                Assert.That(_contentRoot.rect.height, Is.EqualTo(Mathf.Max(35, height)));
                Assert.That(_scrollbar.gameObject.activeSelf, Is.EqualTo(height < 35));
            }
        }

        [Test]
        public void SetContentHeight_ContentFitsViewport_HidesScrollControlsAndResetsOffset()
        {
            _contentRoot.anchoredPosition = new Vector2(0, 20);

            _scrollArea.SetContentHeight(20, 5, false);

            Assert.AreEqual(50f, _contentRoot.sizeDelta.y);
            Assert.AreEqual(Vector2.zero, _contentRoot.anchoredPosition);
            Assert.AreEqual(1f, _scrollbar.value);
            Assert.IsFalse(_scrollbar.gameObject.activeSelf);
            Assert.IsFalse(_scrollUpButton.gameObject.activeSelf);
            Assert.IsFalse(_scrollDownButton.gameObject.activeSelf);
        }

        [Test]
        public void SetContentHeight_ContentOverflowsViewport_ShowsControlsAndSizesScrollbar()
        {
            _scrollArea.SetContentHeight(200, 10, true);

            Assert.AreEqual(200f, _contentRoot.sizeDelta.y);
            Assert.AreEqual(0.25f, _scrollbar.size);
            Assert.AreEqual(1f, _scrollbar.value);
            Assert.IsTrue(_scrollbar.gameObject.activeSelf);
            Assert.IsTrue(_scrollUpButton.gameObject.activeSelf);
            Assert.IsTrue(_scrollDownButton.gameObject.activeSelf);
        }

        [Test]
        public void SetContentHeight_FirstLayout_StartsAtTopThenPreservesPosition()
        {
            _contentRoot.sizeDelta = new Vector2(100, 200);
            _scrollRoot.GetComponent<ScrollRect>().verticalNormalizedPosition = 0f;

            _scrollArea.SetContentHeight(200, 10, false);

            Assert.AreEqual(1f, _scrollbar.value, 0.01f);

            _scrollRoot.GetComponent<ScrollRect>().verticalNormalizedPosition = 0.5f;
            _scrollArea.SetContentHeight(200, 10, false);

            Assert.AreEqual(0.5f, _scrollbar.value, 0.01f);
        }

        [Test]
        public void RelayScroll_ContentOverflows_EasesTowardHalfConfiguredStep()
        {
            _scrollArea.SetContentHeight(200, 10, true);
            PointerEventData eventData = new PointerEventData(null)
            {
                scrollDelta = new Vector2(0, -1),
            };

            _scrollArea.RelayScroll(eventData);

            Assert.AreEqual(0f, _contentRoot.anchoredPosition.y, 0.01f);
            _scrollArea.AdvanceScroll(0.04f);
            Assert.Greater(_contentRoot.anchoredPosition.y, 0f);
            Assert.Less(_contentRoot.anchoredPosition.y, 5f);
            for (int frame = 0; frame < 30; frame++)
                _scrollArea.AdvanceScroll(0.04f);

            Assert.AreEqual(5f, _contentRoot.anchoredPosition.y, 0.01f);
            Assert.AreEqual(1f - 5f / 150f, _scrollbar.value, 0.01f);
        }

        [Test]
        public void RelayScroll_RapidWheelInput_AccumulatesConfiguredSteps()
        {
            _scrollArea.SetContentHeight(200, 10, true);
            PointerEventData eventData = new PointerEventData(null)
            {
                scrollDelta = new Vector2(0, -1),
            };

            _scrollArea.RelayScroll(eventData);
            _scrollArea.RelayScroll(eventData);
            for (int frame = 0; frame < 30; frame++)
                _scrollArea.AdvanceScroll(0.04f);

            Assert.AreEqual(10f, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void SetContentHeight_PendingWheelMovement_PreservesQueuedTarget()
        {
            _scrollArea.SetContentHeight(200, 10, true);
            PointerEventData eventData = new PointerEventData(null)
            {
                scrollDelta = new Vector2(0, -1),
            };
            _scrollArea.RelayScroll(eventData);

            _scrollArea.SetContentHeight(200, 10, false);
            for (int frame = 0; frame < 30; frame++)
                _scrollArea.AdvanceScroll(0.04f);

            Assert.AreEqual(5f, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [TestCase(1f, false)]
        [TestCase(0.5f, false)]
        [TestCase(0f, true)]
        public void IsAtBottom_OverflowingContent_ReportsPosition(float position, bool expected)
        {
            _scrollArea.SetContentHeight(200, 10, true);
            _scrollArea.VerticalNormalizedPosition = position;

            Assert.AreEqual(expected, _scrollArea.IsAtBottom);
        }

        [Test]
        public void IsAtBottom_QueuedScrollAwayFromBottom_ReturnsFalse()
        {
            _scrollArea.SetContentHeight(200, 10, true);
            _scrollArea.VerticalNormalizedPosition = 0f;
            _scrollArea.RelayScroll(new PointerEventData(null) { scrollDelta = Vector2.up });

            Assert.IsFalse(_scrollArea.IsAtBottom);
            Assert.AreEqual(150f, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void SetContentHeight_PreservingOffsetDuringGrowth_KeepsVisibleContent()
        {
            _scrollArea.SetContentHeight(200, 10, true);
            _scrollArea.VerticalNormalizedPosition = 0.5f;

            _scrollArea.SetContentHeight(400, 10, false, preserveScrollOffset: true);
            for (int frame = 0; frame < 30; frame++)
                _scrollArea.AdvanceScroll(0.04f);

            Assert.AreEqual(75f, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [TestCase(1, 120f)]
        [TestCase(-1, 130f)]
        public void VerticalScroll_RepositionedContent_PreservesPendingWheelMovement(
            int direction,
            float expected
        )
        {
            _scrollArea.SetContentHeight(200, 10, true);
            _scrollArea.VerticalNormalizedPosition = 0.5f;
            _scrollArea.RelayScroll(
                new PointerEventData(null) { scrollDelta = Vector2.up * direction }
            );
            var position = _scrollArea.VerticalScroll;

            _scrollArea.SetContentHeight(250, 10, true);
            _scrollArea.VerticalScroll = (
                position.Offset + 50,
                position.PendingDelta,
                position.AlignedTop
            );
            for (int frame = 0; frame < 30; frame++)
                _scrollArea.AdvanceScroll(0.04f);

            Assert.AreEqual(expected, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [TestCase(180)]
        [TestCase(170)]
        public void VerticalScroll_AlignedRowRemoved_ClampsToRemainingContent(float offset)
        {
            _scrollArea.SetContentHeight(200, 10, true);
            _scrollArea.AlignContentTop(180);
            _scrollArea.RevealContentRect(offset, _scrollArea.ViewportHeight);
            var position = _scrollArea.VerticalScroll;
            _scrollArea.SetContentHeight(200, 10, true);
            _scrollArea.VerticalScroll = position;
            position = _scrollArea.VerticalScroll;

            _scrollArea.SetContentHeight(175, 10, true);
            _scrollArea.VerticalScroll = position;

            Assert.AreEqual(125f, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void SetContentHeight_PreservingOffsetDuringGrowth_KeepsQueuedWheelMovement()
        {
            _scrollArea.SetContentHeight(200, 10, true);
            _scrollArea.VerticalNormalizedPosition = 0.5f;
            _scrollArea.RelayScroll(new PointerEventData(null) { scrollDelta = Vector2.up });

            _scrollArea.SetContentHeight(400, 10, false, preserveScrollOffset: true);
            for (int frame = 0; frame < 30; frame++)
                _scrollArea.AdvanceScroll(0.04f);

            Assert.AreEqual(70f, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void RelayScroll_NullEventData_PreservesPosition()
        {
            _scrollArea.SetContentHeight(200, 10, true);

            _scrollArea.RelayScroll(null);

            Assert.AreEqual(0f, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void RevealContentRect_ContentBelowViewport_ScrollsMinimumRequiredDistance()
        {
            _scrollArea.SetContentHeight(200, 10, true);

            _scrollArea.RevealContentRect(100, 20);

            Assert.AreEqual(70f, _contentRoot.anchoredPosition.y, 0.01f);
            Assert.AreEqual(1f - 70f / 150f, _scrollbar.value, 0.01f);
        }

        [Test]
        public void RevealContentRect_AlreadyVisibleContent_PreservesPosition()
        {
            _scrollArea.SetContentHeight(200, 10, true);

            _scrollArea.RevealContentRect(10, 20);

            Assert.AreEqual(0f, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void RevealContentRect_ContentFitsViewport_PreservesPosition()
        {
            _scrollArea.SetContentHeight(40, 10, true);

            _scrollArea.RevealContentRect(30, 10);

            Assert.AreEqual(0f, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void AlignContentTop_ContentPositionWithinScrollRange_AlignsPositionWithViewportTop()
        {
            _scrollArea.SetContentHeight(200, 10, true);

            _scrollArea.AlignContentTop(100);

            Assert.AreEqual(100f, _contentRoot.anchoredPosition.y, 0.01f);
            Assert.AreEqual(1f - 100f / 150f, _scrollbar.value, 0.01f);
        }

        [Test]
        public void AlignContentTop_ContentPositionNearEnd_AddsEnoughTrailingScrollExtent()
        {
            _scrollArea.SetContentHeight(200, 10, true);

            _scrollArea.AlignContentTop(180);

            Assert.AreEqual(230f, _contentRoot.rect.height, 0.01f);
            Assert.AreEqual(180f, _contentRoot.anchoredPosition.y, 0.01f);
            Assert.AreEqual(0f, _scrollbar.value, 0.01f);
        }

        [Test]
        public void RelayDragEvents_SubscribedHandlers_ReceivePointerEvents()
        {
            PointerEventData eventData = new PointerEventData(null);
            PointerEventData dragged = null;
            PointerEventData dragEnded = null;
            PointerEventData dropped = null;
            _scrollArea.Dragged += value => dragged = value;
            _scrollArea.DragEnded += value => dragEnded = value;
            _scrollArea.Dropped += value => dropped = value;

            _scrollArea.RelayDrag(eventData);
            _scrollArea.RelayDragEnd(eventData);
            _scrollArea.RelayDrop(eventData);

            Assert.AreSame(eventData, dragged);
            Assert.AreSame(eventData, dragEnded);
            Assert.AreSame(eventData, dropped);
        }

        [Test]
        public void DragRelay_InitializedOwner_ForwardsGestureLifecycle()
        {
            PointerEventData eventData = new PointerEventData(null)
            {
                scrollDelta = new Vector2(0, -1),
            };
            int dragCount = 0;
            int endCount = 0;
            int dropCount = 0;
            _scrollArea.Dragged += _ => dragCount++;
            _scrollArea.DragEnded += _ => endCount++;
            _scrollArea.Dropped += _ => dropCount++;
            _scrollArea.SetContentHeight(200, 10, true);
            _dragRelay.Initialize(_scrollArea);

            _dragRelay.OnInitializePotentialDrag(eventData);
            _dragRelay.OnBeginDrag(eventData);
            _dragRelay.OnDrag(eventData);
            _dragRelay.OnEndDrag(eventData);
            _dragRelay.OnDrop(eventData);
            _dragRelay.OnScroll(eventData);
            for (int frame = 0; frame < 30; frame++)
                _scrollArea.AdvanceScroll(0.04f);

            Assert.AreEqual(2, dragCount);
            Assert.AreEqual(1, endCount);
            Assert.AreEqual(1, dropCount);
            Assert.AreEqual(5f, _contentRoot.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void DragRelay_ClearedOwner_DoesNotForwardGestures()
        {
            int dragCount = 0;
            _scrollArea.Dragged += _ => dragCount++;
            _dragRelay.Initialize(_scrollArea);

            _dragRelay.Clear(_scrollArea);
            _dragRelay.OnDrag(new PointerEventData(null));

            Assert.AreEqual(0, dragCount);
        }

        /// <summary>
        /// Creates rect.
        /// </summary>
        /// <param name="objectName">The object name.</param>
        /// <param name="parent">The parent.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <returns>The created rect.</returns>
        private static RectTransform CreateRect(
            string objectName,
            Transform parent,
            int width,
            int height
        )
        {
            GameObject child = new GameObject(objectName, typeof(RectTransform));
            child.transform.SetParent(parent, false);
            RectTransform rect = child.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        /// <summary>
        /// Creates button.
        /// </summary>
        /// <param name="objectName">The object name.</param>
        /// <param name="parent">The parent.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <returns>The created button.</returns>
        private static Button CreateButton(
            string objectName,
            Transform parent,
            int width,
            int height
        )
        {
            GameObject child = new GameObject(
                objectName,
                typeof(RectTransform),
                typeof(Image),
                typeof(Button)
            );
            child.transform.SetParent(parent, false);
            child.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            return child.GetComponent<Button>();
        }

        /// <summary>
        /// Sets field.
        /// </summary>
        /// <param name="fieldName">The field name.</param>
        /// <param name="value">The value.</param>
        private void SetField(string fieldName, object value)
        {
            typeof(ScrollAreaView)
                .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_scrollArea, value);
        }
    }
}
