using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    public class UIDragHandleTests
    {
        private GameObject root;
        private RectTransform desktop;
        private RectTransform panel;
        private UIDragHandle handle;

        /// <summary>
        /// Creates a top-left panel and its title handle on a fixed-size desktop.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Desktop", typeof(RectTransform));
            desktop = (RectTransform)root.transform;
            desktop.sizeDelta = new Vector2(800, 600);
            panel = (RectTransform)new GameObject("Panel", typeof(RectTransform)).transform;
            panel.SetParent(desktop, false);
            UILayout.SetSourceRect(panel, 100, 100, 400, 232);
            GameObject header = new("Header", typeof(RectTransform));
            header.transform.SetParent(panel, false);
            handle = header.AddComponent<UIDragHandle>();
        }

        /// <summary>
        /// Releases the drag hierarchy between tests.
        /// </summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(root);

        [Test]
        public void OnDrag_LeftButton_MovesPanelWithPointer()
        {
            PointerEventData pointer = Pointer(120, 110);
            handle.OnBeginDrag(pointer);
            pointer.position = ScreenPoint(220, 160);

            handle.OnDrag(pointer);

            Assert.AreEqual(new Vector2(200, -150), panel.anchoredPosition);
        }

        [TestCase(-100, -100, 0, 0)]
        [TestCase(2000, 2000, 400, -368)]
        public void OnDrag_OutsideDesktop_KeepsPanelOnScreen(
            int x,
            int y,
            int expectedX,
            int expectedY
        )
        {
            PointerEventData pointer = Pointer(100, 100);
            handle.OnBeginDrag(pointer);
            pointer.position = ScreenPoint(x, y);

            handle.OnDrag(pointer);

            Assert.AreEqual(new Vector2(expectedX, expectedY), panel.anchoredPosition);
        }

        [Test]
        public void OnBeginDrag_LeftButton_PreventsClickAfterDragging()
        {
            PointerEventData pointer = Pointer(100, 100);
            pointer.eligibleForClick = true;

            handle.OnBeginDrag(pointer);

            Assert.IsFalse(pointer.eligibleForClick);
        }

        [Test]
        public void OnDrag_RightButton_DoesNotMovePanel()
        {
            PointerEventData pointer = Pointer(100, 100);
            pointer.button = PointerEventData.InputButton.Right;
            handle.OnBeginDrag(pointer);
            pointer.position = ScreenPoint(300, 300);

            handle.OnDrag(pointer);

            Assert.AreEqual(new Vector2(100, -100), panel.anchoredPosition);
        }

        [TestCase(PointerEventData.InputButton.Left, 1)]
        [TestCase(PointerEventData.InputButton.Right, 0)]
        public void OnPointerClick_PointerButton_ForwardsOnlyLeftClick(
            PointerEventData.InputButton button,
            int expectedClicks
        )
        {
            int clicks = 0;
            handle.Clicked += _ => clicks++;
            PointerEventData pointer = Pointer(100, 100);
            pointer.button = button;
            pointer.eligibleForClick = true;

            handle.OnPointerClick(pointer);

            Assert.AreEqual(expectedClicks, clicks);
        }

        [Test]
        public void OnPointerClick_AfterDragging_DoesNotRaiseClick()
        {
            int clicks = 0;
            handle.Clicked += _ => clicks++;
            PointerEventData pointer = Pointer(100, 100);
            pointer.eligibleForClick = true;
            handle.OnBeginDrag(pointer);

            handle.OnPointerClick(pointer);

            Assert.AreEqual(0, clicks);
        }

        /// <summary>
        /// Creates a pointer using the desktop's source coordinates.
        /// </summary>
        /// <param name="x">The horizontal source coordinate.</param>
        /// <param name="y">The vertical source coordinate.</param>
        /// <returns>The left-button pointer event.</returns>
        private PointerEventData Pointer(int x, int y) =>
            new(null) { position = ScreenPoint(x, y), button = PointerEventData.InputButton.Left };

        /// <summary>
        /// Converts desktop source coordinates to an overlay pointer position.
        /// </summary>
        /// <param name="x">The horizontal source coordinate.</param>
        /// <param name="y">The vertical source coordinate.</param>
        /// <returns>The screen position.</returns>
        private Vector2 ScreenPoint(int x, int y) =>
            RectTransformUtility.WorldToScreenPoint(
                null,
                desktop.TransformPoint(desktop.rect.xMin + x, desktop.rect.yMax - y, 0)
            );
    }
}
