using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class GameChatViewTests
    {
        private GameObject root;
        private GameObject events;
        private GameChatView view;
        private MenuChatPanelView panel;
        private Image header;
        private FactionTheme theme;

        /// <summary>
        /// Creates only the authored chat controls, without a game or network session.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            events = new GameObject("ChatEvents", typeof(EventSystem));
            root = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Prefabs/UI/Common/GameChat.prefab"
                )
            );
            view = root.GetComponent<GameChatView>();
            panel = root.GetComponentInChildren<MenuChatPanelView>();
            header = root.GetComponentsInChildren<Image>()
                .Single(image => image.name == "ChatHeader");
            theme = new FactionTheme { FactionPrimaryColorHex = "#ff0000" };
            view.Initialize(theme, _ => Task.FromResult(true), new CancelStack());
            view.ToggleMinimized();
        }

        /// <summary>
        /// Releases the component hierarchy and pending canvas updates.
        /// </summary>
        /// <returns>The frame used to finish destruction.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(root);
            Object.Destroy(events);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Initialize_NewConversation_CollapsesWithoutTakingFocus()
        {
            view.FocusInput();
            yield return null;
            GameObject other = SelectOtherControl();

            view.Initialize(theme, _ => Task.FromResult(true), new CancelStack());
            yield return null;

            Assert.IsFalse(panel.MessageInput.gameObject.activeInHierarchy);
            Assert.IsFalse(panel.ScrollArea.gameObject.activeInHierarchy);
            Assert.AreSame(other, EventSystem.current.currentSelectedGameObject);
        }

        [UnityTest]
        public IEnumerator AddMessage_CollapsedChat_FlashesUntilOpened()
        {
            view.ToggleMinimized();
            Color idle = header.color;

            view.AddMessage("Other player", "Ready?");
            yield return null;
            yield return null;

            Assert.AreNotEqual(idle, header.color);
            view.FocusInput();
            yield return null;
            Assert.AreEqual(idle, header.color);
        }

        [UnityTest]
        public IEnumerator AddMessage_StoredHistory_DoesNotFlash()
        {
            view.ToggleMinimized();
            Color idle = header.color;

            view.AddMessage("Other player", "Earlier message", notify: false);
            yield return null;
            yield return null;

            Assert.AreEqual(idle, header.color);
        }

        [UnityTest]
        public IEnumerator Initialize_StoredHistory_DoesNotFlash()
        {
            view.ToggleMinimized();
            Color idle = header.color;

            view.Initialize(
                theme,
                _ => Task.FromResult(true),
                new CancelStack(),
                "Other player: Earlier message\n"
            );
            yield return null;
            yield return null;

            Assert.AreEqual(idle, header.color);
        }

        [UnityTest]
        public IEnumerator OnDisable_FocusedChat_ReleasesKeyboardAndCancellation()
        {
            CancelStack cancellation = new();
            view.Initialize(theme, _ => Task.FromResult(true), cancellation);
            view.FocusInput();
            yield return null;

            root.SetActive(false);

            Assert.IsNull(EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(panel.MessageInput.isFocused);
            Assert.IsFalse(cancellation.TryCancel());
        }

        [UnityTest]
        public IEnumerator FocusInput_HiddenChat_PreservesOtherSelection()
        {
            root.SetActive(false);
            GameObject other = SelectOtherControl();

            view.FocusInput();
            yield return null;

            Assert.AreSame(other, EventSystem.current.currentSelectedGameObject);
        }

        [UnityTest]
        public IEnumerator Initialize_ChatShownAgain_PreservesDraftAndHistory()
        {
            view.AddMessage("Other player", "Earlier message");
            panel.MessageInput.text = "Unsent draft";
            root.SetActive(false);

            view.AddMessage("Other player", "Message while hidden");
            root.SetActive(true);
            yield return null;

            Assert.AreEqual("Unsent draft", panel.MessageInput.text);
            Assert.AreEqual(
                "Other player: Earlier message\nOther player: Message while hidden\n",
                panel.Transcript.text
            );
        }

        [UnityTest]
        public IEnumerator Initialize_OwnSendCompletesWhileCollapsed_DoesNotFlashOrReopen()
        {
            TaskCompletionSource<bool> completion = new();
            view.Initialize(theme, _ => completion.Task, new CancelStack());
            view.FocusInput();
            panel.MessageInput.text = "My reply";
            panel.SendButton.onClick.Invoke();
            view.ToggleMinimized();
            Color idle = header.color;

            completion.SetResult(true);
            yield return null;
            yield return null;

            Assert.AreEqual(idle, header.color);
            Assert.IsFalse(panel.MessageInput.gameObject.activeInHierarchy);
            StringAssert.Contains("You: My reply", panel.Transcript.text);
        }

        [UnityTest]
        public IEnumerator TryCancel_InputDeselected_LeavesChatExpanded()
        {
            CancelStack cancellation = new();
            view.Initialize(theme, _ => Task.FromResult(true), cancellation);
            view.FocusInput();
            yield return null;

            SelectOtherControl();

            Assert.IsFalse(cancellation.TryCancel());
            Assert.IsTrue(panel.MessageInput.gameObject.activeInHierarchy);
        }

        [UnityTest]
        public IEnumerator Initialize_SendCompletesAfterFocusMoves_PreservesSelection()
        {
            TaskCompletionSource<bool> completion = new();
            view.Initialize(theme, _ => completion.Task, new CancelStack());
            view.FocusInput();
            yield return null;
            panel.MessageInput.text = "My reply";
            panel.SendButton.onClick.Invoke();
            GameObject other = SelectOtherControl();

            completion.SetResult(true);
            yield return null;
            yield return null;

            Assert.AreSame(other, EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(panel.MessageInput.isFocused);
        }

        [UnityTest]
        public IEnumerator Initialize_SendCompletesAfterDeselecting_LeavesInputUnfocused()
        {
            TaskCompletionSource<bool> completion = new();
            view.Initialize(theme, _ => completion.Task, new CancelStack());
            view.FocusInput();
            yield return null;
            panel.MessageInput.text = "My reply";
            panel.SendButton.onClick.Invoke();
            EventSystem.current.SetSelectedGameObject(null);

            completion.SetResult(true);
            yield return null;
            yield return null;

            Assert.IsNull(EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(panel.MessageInput.isFocused);
        }

        [UnityTest]
        public IEnumerator Initialize_ImmediateSend_KeepsInputFocused()
        {
            panel.MessageInput.text = "My reply";

            panel.SendButton.onClick.Invoke();
            yield return null;
            yield return null;

            Assert.AreSame(
                panel.MessageInput.gameObject,
                EventSystem.current.currentSelectedGameObject
            );
            Assert.IsTrue(panel.MessageInput.isFocused);
        }

        [UnityTest]
        public IEnumerator FocusInput_CollapsedButtonDoubleClick_KeepsInputFocused()
        {
            view.ToggleMinimized();
            UIDragHandle handle = root.GetComponentInChildren<UIDragHandle>();
            PointerEventData pointer = new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                clickCount = 1,
                eligibleForClick = true,
            };
            handle.OnPointerClick(pointer);
            yield return null;

            EventSystem.current.SetSelectedGameObject(null);
            pointer.clickCount = 2;
            handle.OnPointerClick(pointer);
            yield return null;

            Assert.AreSame(
                panel.MessageInput.gameObject,
                EventSystem.current.currentSelectedGameObject
            );
            Assert.IsTrue(panel.MessageInput.isFocused);
        }

        [UnityTest]
        public IEnumerator Initialize_DesktopShrinks_KeepsExpandedChatOnScreen()
        {
            ResizeDesktop(new Vector2(800, 600));
            RectTransform rect = (RectTransform)panel.transform;
            rect.anchoredPosition = new Vector2(400, -368);

            ResizeDesktop(new Vector2(500, 400));
            yield return null;

            Assert.AreEqual(new Vector2(100, -168), rect.anchoredPosition);
        }

        [UnityTest]
        public IEnumerator ToggleMinimized_DesktopShrinks_KeepsButtonOnScreen()
        {
            ResizeDesktop(new Vector2(800, 600));
            view.ToggleMinimized();
            RectTransform rect = (RectTransform)panel.transform;
            rect.anchoredPosition = new Vector2(800 - rect.rect.width, -572);

            ResizeDesktop(new Vector2(500, 400));
            yield return null;

            Assert.That(rect.anchoredPosition.x + rect.rect.width, Is.EqualTo(500).Within(0.01f));
            Assert.AreEqual(-372, rect.anchoredPosition.y);
        }

        [UnityTest]
        public IEnumerator OnDisable_ImmediatelyAfterFocus_PreservesOtherSelection()
        {
            view.FocusInput();
            root.SetActive(false);
            GameObject other = SelectOtherControl();
            root.SetActive(true);
            yield return null;
            yield return null;

            Assert.AreSame(other, EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(panel.MessageInput.isFocused);
        }

        [UnityTest]
        public IEnumerator FocusInput_SelectionChangesImmediately_DoesNotReclaimFocus()
        {
            view.FocusInput();
            GameObject other = SelectOtherControl();
            yield return null;
            yield return null;

            Assert.AreSame(other, EventSystem.current.currentSelectedGameObject);
        }

        [UnityTest]
        public IEnumerator ToggleMinimized_BeforeFocusCompletes_PreservesOtherSelection()
        {
            view.FocusInput();
            view.ToggleMinimized();
            GameObject other = SelectOtherControl();
            view.ToggleMinimized();
            yield return null;
            yield return null;

            Assert.AreSame(other, EventSystem.current.currentSelectedGameObject);
        }

        [UnityTest]
        public IEnumerator Initialize_LongStoredHistory_RevealsLatestMessage()
        {
            string history = string.Concat(
                Enumerable.Range(0, 200).Select(i => "Other: Message " + i + "\n")
            );
            view.Initialize(theme, _ => Task.FromResult(true), new CancelStack(), history);
            view.FocusInput();
            yield return null;
            yield return null;

            Assert.That(panel.ScrollArea.VerticalNormalizedPosition, Is.LessThan(0.01f));
        }

        [UnityTest]
        public IEnumerator AddMessage_CollapsedBurst_RevealsLatestMessage()
        {
            view.ToggleMinimized();
            for (int i = 0; i < 100; i++)
                view.AddMessage("Other player", "Message " + i);
            view.FocusInput();
            yield return null;
            yield return null;

            Assert.That(panel.ScrollArea.VerticalNormalizedPosition, Is.LessThan(0.01f));
        }

        /// <summary>
        /// Resizes the canvas directly without depending on the test runner's screen resolution.
        /// </summary>
        /// <param name="size">The available desktop dimensions.</param>
        private void ResizeDesktop(Vector2 size)
        {
            root.GetComponent<CanvasScaler>().enabled = false;
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            ((RectTransform)root.transform).sizeDelta = size;
        }

        /// <summary>
        /// Selects another window's control through the normal event-system boundary.
        /// </summary>
        /// <returns>The independently selected control.</returns>
        private GameObject SelectOtherControl()
        {
            GameObject other = new("Other control", typeof(RectTransform), typeof(Button));
            other.transform.SetParent(events.transform, false);
            EventSystem.current.SetSelectedGameObject(other);
            return other;
        }
    }
}
