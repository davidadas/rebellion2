using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Object = global::UnityEngine.Object;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    public class UIWindowManagerTests
    {
        private GameObject _windowManagerObject;

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_windowManagerObject != null)
                Object.DestroyImmediate(_windowManagerObject);
        }

        [Test]
        public void TryCancel_ActiveWindow_EmitsCloseRequest()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow window = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            UIWindow closedWindow = null;
            windowManager.WindowCloseRequested += requestedWindow => closedWindow = requestedWindow;

            bool cancelled = windowManager.TryCancel();

            Assert.IsTrue(cancelled);
            Assert.AreSame(window, closedWindow);
        }

        [Test]
        public void ApplyInterfaceLayers_DynamicControl_UsesRepresentedFactionOrder()
        {
            UIWindowManager windowManager = CreateWindowManager();
            GameObject root = new GameObject("Window", typeof(RectTransform));
            root.transform.SetParent(windowManager.transform, false);
            GameObject first = new GameObject("First", typeof(RectTransform));
            first.transform.SetParent(root.transform, false);
            first.AddComponent<InterfaceLayerBinding>().Configure("Window/First");
            windowManager.ApplyInterfaceLayers(root, Array.Empty<InterfaceLayer>());
            GameObject second = new GameObject("Second", typeof(RectTransform));
            second.transform.SetParent(root.transform, false);
            second.AddComponent<InterfaceLayerBinding>().Configure("Window/Second");
            var layers = new[]
            {
                new InterfaceLayer { ID = "Window/Second", Order = -100 },
            };

            windowManager.ApplyInterfaceLayers(root, layers);

            Assert.That(second.transform.GetSiblingIndex(), Is.Zero);
            Assert.That(
                second.GetComponent<InterfaceLayerBinding>().AppliedOrder,
                Is.EqualTo(-100)
            );
        }

        [Test]
        public void CycleFocus_ThreeWindows_WrapsBothWaysAndRespectsModals()
        {
            UIWindowManager manager = CreateWindowManager();
            UIWindow first = CreateWindow(manager, 1, modal: false, canFocus: true);
            UIWindow second = CreateWindow(manager, 2, modal: false, canFocus: true);
            UIWindow third = CreateWindow(manager, 3, modal: false, canFocus: true);
            manager.Focus(first);
            manager.CycleFocus(true);
            Assert.AreSame(second, manager.ActiveWindow);
            manager.CycleFocus(true);
            Assert.AreSame(third, manager.ActiveWindow);
            manager.CycleFocus(true);
            Assert.AreSame(first, manager.ActiveWindow);
            manager.CycleFocus(false);
            Assert.AreSame(third, manager.ActiveWindow);
            UIWindow modal = CreateWindow(manager, 4, modal: true, canFocus: true);
            manager.CycleFocus(true);
            Assert.AreSame(modal, manager.ActiveWindow);
        }

        [Test]
        public void TryCancel_FocusedWindow_UsesFocusedWindow()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow firstWindow = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            CreateWindow(windowManager, 2, modal: false, canFocus: true);
            UIWindow closedWindow = null;
            windowManager.WindowCloseRequested += requestedWindow => closedWindow = requestedWindow;

            windowManager.Focus(firstWindow);
            bool cancelled = windowManager.TryCancel();

            Assert.IsTrue(cancelled);
            Assert.AreSame(firstWindow, closedWindow);
        }

        [Test]
        public void TryCancel_WithoutActiveWindow_ReturnsFalse()
        {
            UIWindowManager windowManager = CreateWindowManager();
            CreateWindow(windowManager, 1, modal: false, canFocus: false);

            bool cancelled = windowManager.TryCancel();

            Assert.IsFalse(cancelled);
        }

        [Test]
        public void TryCancel_WithoutCloseListener_ReturnsFalse()
        {
            UIWindowManager windowManager = CreateWindowManager();
            CreateWindow(windowManager, 1, modal: false, canFocus: true);

            bool cancelled = windowManager.TryCancel();

            Assert.IsFalse(cancelled);
        }

        [Test]
        public void TryCancel_ContentConsumesCancel_DoesNotEmitCloseRequest()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow window = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            TestCancelableContent content = window.gameObject.AddComponent<TestCancelableContent>();
            window.SetContent(content);
            int closeRequestCount = 0;
            windowManager.WindowCloseRequested += _ => closeRequestCount++;

            bool cancelled = windowManager.TryCancel();

            Assert.IsTrue(cancelled);
            Assert.AreEqual(1, content.CancelCount);
            Assert.AreEqual(0, closeRequestCount);
        }

        [Test]
        public void TryRequestCloseAll_ModelessAndModalWindows_ClosesEntireStackTopDown()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow firstWindow = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            UIWindow secondWindow = CreateWindow(windowManager, 2, modal: false, canFocus: true);
            UIWindow modalWindow = CreateWindow(windowManager, 3, modal: true, canFocus: true);
            List<UIWindow> closedWindows = new List<UIWindow>();
            windowManager.WindowCloseRequested += window =>
            {
                closedWindows.Add(window);
                windowManager.DestroyWindow(window);
            };

            bool closed = windowManager.TryRequestCloseAll();

            Assert.IsTrue(closed);
            Assert.AreEqual(0, windowManager.Windows.Count);
            CollectionAssert.AreEqual(
                new[] { modalWindow, secondWindow, firstWindow },
                closedWindows
            );
        }

        [Test]
        public void Register_ModalWindow_BlocksEarlierWindow()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow firstWindow = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            UIWindow modalWindow = CreateWindow(windowManager, 2, modal: true, canFocus: true);

            Assert.IsFalse(windowManager.CanInteractWithWindow(firstWindow));
            Assert.IsTrue(windowManager.CanInteractWithWindow(modalWindow));
            Assert.AreSame(modalWindow, windowManager.ActiveWindow);
        }

        [Test]
        public void ToggleExclusiveWindow_RepeatedRequest_ClosesCurrentWindow()
        {
            UIWindowManager windowManager = CreateWindowManager();
            TestContent prefab = CreateWindowPrefab<TestContent>();
            windowManager.WindowCloseRequested += windowManager.DestroyWindow;
            UIWindow first = ToggleExclusiveWindow(windowManager, prefab, null);

            UIWindow second = ToggleExclusiveWindow(windowManager, prefab, null);

            Assert.IsNotNull(first);
            Assert.IsNull(second);
            Assert.AreEqual(0, windowManager.Windows.Count);
        }

        [Test]
        public void ToggleExclusiveWindow_DifferentRequest_ReplacesCurrentWindow()
        {
            UIWindowManager windowManager = CreateWindowManager();
            TestContent firstPrefab = CreateWindowPrefab<TestContent>();
            OtherTestContent secondPrefab = CreateWindowPrefab<OtherTestContent>();
            windowManager.WindowCloseRequested += windowManager.DestroyWindow;
            UIWindow first = ToggleExclusiveWindow(windowManager, firstPrefab, null);

            UIWindow second = ToggleExclusiveWindow(windowManager, secondPrefab, null);

            Assert.IsNotNull(second);
            Assert.AreNotSame(first, second);
            Assert.AreEqual(1, windowManager.Windows.Count);
            Assert.AreSame(second, windowManager.Windows[0]);
        }

        [Test]
        public void ToggleExclusiveWindow_SuccessiveRequests_RegisterOnlyOneWindow()
        {
            UIWindowManager windowManager = CreateWindowManager();
            TestContent firstPrefab = CreateWindowPrefab<TestContent>();
            OtherTestContent secondPrefab = CreateWindowPrefab<OtherTestContent>();
            windowManager.WindowCloseRequested += windowManager.DestroyWindow;

            ToggleExclusiveWindow(windowManager, firstPrefab, null);
            ToggleExclusiveWindow(windowManager, secondPrefab, null);
            ToggleExclusiveWindow(windowManager, firstPrefab, null);

            Assert.AreEqual(1, windowManager.Windows.Count);
            Assert.IsTrue(windowManager.Windows[0].Content is TestContent);
        }

        [Test]
        public void ToggleExclusiveWindow_BlockingOverlay_DoesNotChangeExclusiveWindow()
        {
            UIWindowManager windowManager = CreateWindowManager();
            TestContent prefab = CreateWindowPrefab<TestContent>();
            windowManager.WindowCloseRequested += windowManager.DestroyWindow;
            UIWindow exclusive = ToggleExclusiveWindow(windowManager, prefab, null);
            UIWindow overlay = CreateWindow(windowManager, 200, modal: true, canFocus: true);

            UIWindow result = ToggleExclusiveWindow(windowManager, prefab, null);

            Assert.IsNull(result);
            Assert.AreEqual(2, windowManager.Windows.Count);
            Assert.Contains(exclusive, (ICollection)windowManager.Windows);
            Assert.AreSame(overlay, windowManager.ActiveWindow);
        }

        [Test]
        public void ToggleExclusiveWindow_AfterExternalClose_OpensReplacement()
        {
            UIWindowManager windowManager = CreateWindowManager();
            TestContent prefab = CreateWindowPrefab<TestContent>();
            UIWindow first = ToggleExclusiveWindow(windowManager, prefab, null);
            windowManager.DestroyWindow(first);

            UIWindow replacement = ToggleExclusiveWindow(windowManager, prefab, null);

            Assert.IsNotNull(replacement);
            Assert.AreEqual(1, windowManager.Windows.Count);
            Assert.AreSame(replacement, windowManager.Windows[0]);
        }

        [Test]
        public void RequestFocus_FixedWindow_RecordsInteractionWithoutChangingStack()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow active = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            UIWindow fixedWindow = CreateWindow(windowManager, 2, modal: false, canFocus: false);

            Assert.IsFalse(fixedWindow.RequestFocus());
            Assert.AreSame(fixedWindow, windowManager.LastInteractedWindow);
            Assert.AreSame(active, windowManager.ActiveWindow);

            Assert.IsTrue(active.RequestFocus());
            Assert.AreSame(active, windowManager.LastInteractedWindow);
            fixedWindow.RequestFocus();
            windowManager.Unregister(fixedWindow);
            Assert.AreSame(active, windowManager.LastInteractedWindow);
        }

        [Test]
        public void Unregister_NestedDialogs_RestoresFixedWindowWithoutChangingFocus()
        {
            UIWindowManager manager = CreateWindowManager();
            UIWindow active = CreateWindow(manager, 1, modal: false, canFocus: true);
            UIWindow sector = CreateWindow(manager, 2, modal: false, canFocus: false);
            sector.RequestFocus();
            UIWindow dialog = CreateWindow(manager, 3, modal: true, canFocus: true);
            UIWindow prompt = CreateWindow(manager, 4, modal: true, canFocus: true);

            manager.Unregister(prompt);
            Assert.AreSame(dialog, manager.LastInteractedWindow);
            manager.Unregister(dialog);

            Assert.AreSame(sector, manager.LastInteractedWindow);
            Assert.AreSame(active, manager.ActiveWindow);
        }

        [Test]
        public void Unregister_PreviousWindowClosedWhileBlocked_SkipsClosedWindow()
        {
            UIWindowManager manager = CreateWindowManager();
            UIWindow active = CreateWindow(manager, 1, modal: false, canFocus: true);
            UIWindow sector = CreateWindow(manager, 2, modal: false, canFocus: false);
            sector.RequestFocus();
            UIWindow dialog = CreateWindow(manager, 3, modal: true, canFocus: true);

            manager.Unregister(sector);
            manager.Unregister(dialog);

            Assert.AreSame(active, manager.LastInteractedWindow);
        }

        [Test]
        public void RequestFocus_BlockedByModal_KeepsModalAsLastInteraction()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow blocked = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            UIWindow modal = CreateWindow(windowManager, 2, modal: true, canFocus: true);

            Assert.IsFalse(blocked.RequestFocus());
            Assert.AreSame(modal, windowManager.LastInteractedWindow);
        }

        [Test]
        public void Focus_ActiveWindow_DoesNotEmitFocusChanged()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow window = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            int focusChangedCount = 0;
            windowManager.FocusChanged += _ => focusChangedCount++;

            bool focused = windowManager.Focus(window);

            Assert.IsTrue(focused);
            Assert.AreEqual(0, focusChangedCount);
        }

        [Test]
        public void Unregister_ActiveWindow_PromotesPreviousFocusableWindow()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow firstWindow = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            UIWindow secondWindow = CreateWindow(windowManager, 2, modal: false, canFocus: true);

            windowManager.Unregister(secondWindow);

            Assert.AreSame(firstWindow, windowManager.ActiveWindow);
            Assert.IsTrue(firstWindow.ActiveWindow);
        }

        [Test]
        public void FindWindow_RegisteredContent_ReturnsOwningWindow()
        {
            UIWindowManager windowManager = CreateWindowManager();
            CreateWindow(windowManager, 1, modal: false, canFocus: true);
            UIWindow expected = CreateWindow(windowManager, 2, modal: false, canFocus: true);
            TestCancelableContent content =
                expected.gameObject.AddComponent<TestCancelableContent>();
            expected.SetContent(content);

            UIWindow window = windowManager.FindWindow<TestCancelableContent>();

            Assert.AreSame(expected, window);
        }

        [Test]
        public void FindWindow_MissingContent_ReturnsNull()
        {
            UIWindowManager windowManager = CreateWindowManager();
            CreateWindow(windowManager, 1, modal: false, canFocus: true);

            UIWindow window = windowManager.FindWindow<TestCancelableContent>();

            Assert.IsNull(window);
        }

        [Test]
        public void FindWindowView_MatchingPredicate_ReturnsAuthoredContent()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow first = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            UIWindow second = CreateWindow(windowManager, 2, modal: false, canFocus: true);
            TestCancelableContent firstContent =
                first.gameObject.AddComponent<TestCancelableContent>();
            TestCancelableContent expected =
                second.gameObject.AddComponent<TestCancelableContent>();
            first.SetContent(firstContent);
            second.SetContent(expected);

            TestCancelableContent result = windowManager.FindWindowView<TestCancelableContent>(
                content => ReferenceEquals(content, expected)
            );

            Assert.AreSame(expected, result);
        }

        [Test]
        public void CreateWindow_ImmovableModelessWindow_PreservesAuthoredPosition()
        {
            UIWindowManager windowManager = CreateWindowManager();
            windowManager.SetMovementBounds(new RectInt(100, 100, 200, 200));
            TestContent prefab = CreateWindowPrefab<TestContent>();

            UIWindow window = windowManager.CreateWindow(
                prefab,
                windowManager.transform,
                "FixedWindow",
                500,
                400,
                new Vector2Int(100, 80),
                false,
                false,
                false,
                false,
                out TestContent _
            );

            Assert.AreEqual(new Vector2Int(500, 400), new Vector2Int(window.X, window.Y));
        }

        [Test]
        public void ForEachWindow_MixedContent_VisitsMatchingWindowsOnly()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow expectedWindow = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            UIWindow otherWindow = CreateWindow(windowManager, 2, modal: false, canFocus: true);
            TestCancelableContent expected =
                expectedWindow.gameObject.AddComponent<TestCancelableContent>();
            expectedWindow.SetContent(expected);
            otherWindow.SetContent(otherWindow.gameObject.AddComponent<TestContent>());
            int visitCount = 0;
            UIWindow visitedWindow = null;
            TestCancelableContent visitedContent = null;

            windowManager.ForEachWindow<TestCancelableContent>(
                (window, content) =>
                {
                    visitCount++;
                    visitedWindow = window;
                    visitedContent = content;
                }
            );

            Assert.AreEqual(1, visitCount);
            Assert.AreSame(expectedWindow, visitedWindow);
            Assert.AreSame(expected, visitedContent);
        }

        [Test]
        public void Register_NewWindow_RaisesWindowsChanged()
        {
            UIWindowManager windowManager = CreateWindowManager();
            int changedCount = 0;
            windowManager.WindowsChanged += () => changedCount++;

            CreateWindow(windowManager, 1, modal: false, canFocus: true);

            Assert.AreEqual(1, changedCount);
        }

        [Test]
        public void Unregister_RegisteredWindow_RaisesWindowsChanged()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow window = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            int changedCount = 0;
            windowManager.WindowsChanged += () => changedCount++;

            windowManager.Unregister(window);

            Assert.AreEqual(1, changedCount);
        }

        [Test]
        public void Focus_BackgroundWindow_RaisesWindowsChanged()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow firstWindow = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            CreateWindow(windowManager, 2, modal: false, canFocus: true);
            int changedCount = 0;
            windowManager.WindowsChanged += () => changedCount++;

            windowManager.Focus(firstWindow);

            Assert.AreEqual(1, changedCount);
        }

        [Test]
        public void NotifyMoved_RegisteredWindow_RaisesWindowsChanged()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow window = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            int changedCount = 0;
            windowManager.WindowsChanged += () => changedCount++;

            window.NotifyMoved();

            Assert.AreEqual(1, changedCount);
        }

        [Test]
        public void Resize_RegisteredWindow_RaisesWindowsChanged()
        {
            UIWindowManager windowManager = CreateWindowManager();
            UIWindow window = CreateWindow(windowManager, 1, modal: false, canFocus: true);
            int changedCount = 0;
            windowManager.WindowsChanged += () => changedCount++;

            window.Resize(120, 90);

            Assert.AreEqual(1, changedCount);
        }

        /// <summary>
        /// Creates window manager.
        /// </summary>
        /// <returns>The created window manager.</returns>
        private UIWindowManager CreateWindowManager()
        {
            _windowManagerObject = new GameObject(
                "WindowManager",
                typeof(RectTransform),
                typeof(UIWindowManager)
            );
            RectTransform windowManagerRect = _windowManagerObject.GetComponent<RectTransform>();
            windowManagerRect.sizeDelta = new Vector2(640, 481);
            return _windowManagerObject.GetComponent<UIWindowManager>();
        }

        /// <summary>
        /// Creates window.
        /// </summary>
        /// <param name="windowManager">The window manager.</param>
        /// <param name="id">The id.</param>
        /// <param name="modal">Whether modal.</param>
        /// <param name="canFocus">Whether can focus.</param>
        /// <returns>The created window.</returns>
        private UIWindow CreateWindow(
            UIWindowManager windowManager,
            int id,
            bool modal,
            bool canFocus
        )
        {
            GameObject windowObject = new GameObject(
                $"Window{id}",
                typeof(RectTransform),
                typeof(UIWindow)
            );
            windowObject.transform.SetParent(_windowManagerObject.transform, false);
            UIWindow window = windowObject.GetComponent<UIWindow>();
            window.Configure(id, 0, 0, 100, 80, modal, canFocus, canMove: false);
            windowManager.Register(window, behind: false);
            return window;
        }

        /// <summary>
        /// Creates one authored test-window prefab beneath the fixture root.
        /// </summary>
        /// <typeparam name="TContent">The feature content component type.</typeparam>
        /// <returns>The created feature content component.</returns>
        private TContent CreateWindowPrefab<TContent>()
            where TContent : MonoBehaviour
        {
            GameObject prefabObject = new GameObject(
                "TestWindowPrefab",
                typeof(RectTransform),
                typeof(UIWindow)
            );
            prefabObject.transform.SetParent(_windowManagerObject.transform, false);
            return prefabObject.AddComponent<TContent>();
        }

        /// <summary>
        /// Requests one exclusive test window with standard fixture geometry.
        /// </summary>
        /// <typeparam name="TContent">The feature content component type.</typeparam>
        /// <param name="windowManager">The manager under test.</param>
        /// <param name="prefab">The authored test-window prefab.</param>
        /// <param name="matchesRequestedWindow">The optional same-request predicate.</param>
        /// <returns>The created window, or null when the request closed or was blocked.</returns>
        private static UIWindow ToggleExclusiveWindow<TContent>(
            UIWindowManager windowManager,
            TContent prefab,
            Predicate<TContent> matchesRequestedWindow
        )
            where TContent : MonoBehaviour
        {
            return windowManager.ToggleExclusiveWindow(
                prefab,
                windowManager.transform,
                "TestExclusiveWindow",
                0,
                0,
                new Vector2Int(100, 80),
                false,
                matchesRequestedWindow,
                out TContent _
            );
        }

        private sealed class TestCancelableContent : MonoBehaviour, ICancelable
        {
            public int CancelCount { get; private set; }

            /// <summary>
            /// Attempts cancel.
            /// </summary>
            /// <returns>True when the operation succeeds; otherwise false.</returns>
            public bool TryCancel()
            {
                CancelCount++;
                return true;
            }
        }

        private sealed class TestContent : MonoBehaviour { }

        private sealed class OtherTestContent : MonoBehaviour { }
    }
}
