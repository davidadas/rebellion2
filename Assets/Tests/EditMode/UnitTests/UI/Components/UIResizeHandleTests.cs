using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    public sealed class UIResizeHandleTests
    {
        private GameObject root;
        private RectTransform desktop;
        private RectTransform panel;
        private UIResizeHandle handle;

        /// <summary>
        /// Creates a panel and its corner handle on a fixed-size desktop.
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
            GameObject grip = new("Resize", typeof(RectTransform));
            grip.transform.SetParent(panel, false);
            handle = grip.AddComponent<UIResizeHandle>();
            handle.Configure(panel, new Vector2(280, 160));
        }

        /// <summary>
        /// Releases the authored resize controls and cursor.
        /// </summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(root);

        [Test]
        public void OnDrag_LeftButton_ResizesPanelAndReportsSize()
        {
            Vector2 changed = Vector2.zero;
            handle.SizeChanged += size => changed = size;
            PointerEventData pointer = Pointer(500, 332);
            handle.OnBeginDrag(pointer);
            pointer.position = ScreenPoint(600, 382);

            handle.OnDrag(pointer);

            Assert.AreEqual(new Vector2(500, 282), panel.sizeDelta);
            Assert.AreEqual(panel.sizeDelta, changed);
        }

        [TestCase(-100, -100, 280, 160)]
        [TestCase(2000, 2000, 700, 500)]
        public void OnDrag_SizeOutsideBounds_ClampsToUsableDesktop(
            int x,
            int y,
            int width,
            int height
        )
        {
            PointerEventData pointer = Pointer(500, 332);
            handle.OnBeginDrag(pointer);
            pointer.position = ScreenPoint(x, y);

            handle.OnDrag(pointer);

            Assert.AreEqual(new Vector2(width, height), panel.sizeDelta);
        }

        [Test]
        public void OnDrag_RightButton_PreservesSize()
        {
            PointerEventData pointer = Pointer(500, 332);
            pointer.button = PointerEventData.InputButton.Right;
            handle.OnBeginDrag(pointer);
            pointer.position = ScreenPoint(700, 400);

            handle.OnDrag(pointer);

            Assert.AreEqual(new Vector2(400, 232), panel.sizeDelta);
        }

        [Test]
        public void OnEndDrag_CompletedGesture_StopsResizing()
        {
            PointerEventData pointer = Pointer(500, 332);
            handle.OnBeginDrag(pointer);
            handle.OnEndDrag(pointer);
            pointer.position = ScreenPoint(700, 400);

            handle.OnDrag(pointer);

            Assert.AreEqual(new Vector2(400, 232), panel.sizeDelta);
        }

        [Test]
        public void OnBeginDrag_LeftButton_PreventsClickAfterResizing()
        {
            PointerEventData pointer = Pointer(500, 332);
            pointer.eligibleForClick = true;

            handle.OnBeginDrag(pointer);

            Assert.IsFalse(pointer.eligibleForClick);
        }

        /// <summary>
        /// Creates a left-button pointer in desktop coordinates.
        /// </summary>
        /// <param name="x">The source-space horizontal position.</param>
        /// <param name="y">The source-space vertical position.</param>
        /// <returns>The configured pointer.</returns>
        private PointerEventData Pointer(int x, int y) =>
            new(null)
            {
                button = PointerEventData.InputButton.Left,
                position = ScreenPoint(x, y),
                pressPosition = ScreenPoint(x, y),
            };

        /// <summary>
        /// Converts desktop coordinates to a screen pointer position.
        /// </summary>
        /// <param name="x">The source-space horizontal position.</param>
        /// <param name="y">The source-space vertical position.</param>
        /// <returns>The equivalent screen position.</returns>
        private Vector2 ScreenPoint(int x, int y) =>
            RectTransformUtility.WorldToScreenPoint(
                null,
                desktop.TransformPoint(desktop.rect.xMin + x, desktop.rect.yMax - y, 0)
            );
    }
}
