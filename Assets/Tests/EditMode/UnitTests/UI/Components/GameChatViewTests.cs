using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class GameChatViewTests
    {
        private GameObject root;
        private GameChatView view;
        private MenuChatPanelView panel;
        private CancelStack cancellation;

        /// <summary>
        /// Instantiates the gameplay overlay using its shared conversation controls.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            root = UIComponentTestHelper.InstantiatePrefab(
                "Assets/Prefabs/UI/Common/GameChat.prefab"
            );
            view = root.GetComponent<GameChatView>();
            panel = root.GetComponentInChildren<MenuChatPanelView>(true);
            cancellation = new CancelStack();
            view.Initialize(new FactionTheme(), _ => Task.FromResult(true), cancellation);
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>
        /// Releases the authored overlay between tests.
        /// </summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(root);

        [Test]
        public void Initialize_FactionTheme_UsesConfiguredInterfaceColors()
        {
            FactionTheme theme = new()
            {
                ColorScheme = new FactionColorScheme
                {
                    ActiveWindowTitleColorHex = "#112233",
                    HighlightTextColorHex = "#445566",
                },
            };

            view.Initialize(theme, _ => Task.FromResult(true), cancellation);

            Assert.AreEqual(
                (Color)new Color32(0x11, 0x22, 0x33, 255),
                panel.transform.Find("Heading").GetComponent<TMP_Text>().color
            );
            Assert.AreEqual(
                (Color)new Color32(0x44, 0x55, 0x66, 255),
                panel.SendButton.GetComponentInChildren<TMP_Text>().color
            );
        }

        [Test]
        public void Initialize_StoredHistory_ReplacesPreviousConversation()
        {
            view.AddMessage("Previous player", "Old conversation");
            string history = string.Concat(
                Enumerable.Range(0, 100).Select(index => "Other player: Message " + index + "\n")
            );

            view.Initialize(new FactionTheme(), _ => Task.FromResult(true), cancellation, history);

            Assert.AreEqual(history, panel.Transcript.text);
        }

        [Test]
        public void TryCancel_DraftInProgress_PreservesText()
        {
            view.FocusInput();
            panel.MessageInput.text = "Still typing";

            Assert.IsTrue(cancellation.TryCancel());
            Assert.IsFalse(cancellation.TryCancel());
            view.FocusInput();

            Assert.AreEqual("Still typing", panel.MessageInput.text);
        }

        [Test]
        public void AddMessage_Markup_RendersPlainText()
        {
            view.AddMessage("Other player", "<b>Hello</b>");

            Assert.AreEqual("Other player: <b>Hello</b>\n", panel.Transcript.text);
            Assert.IsFalse(panel.Transcript.richText);
        }

        [Test]
        public void Initialize_AcceptedSend_ClearsInputAndShowsReply()
        {
            view.FocusInput();
            panel.MessageInput.text = "Hello";

            panel.SendButton.onClick.Invoke();

            Assert.IsEmpty(panel.MessageInput.text);
            StringAssert.Contains("You: Hello", panel.Transcript.text);
        }

        [Test]
        public void Initialize_RejectedSend_KeepsDraft()
        {
            view.Initialize(new FactionTheme(), _ => Task.FromResult(false), cancellation);
            view.FocusInput();
            panel.MessageInput.text = "Keep this";

            panel.SendButton.onClick.Invoke();

            Assert.AreEqual("Keep this", panel.MessageInput.text);
            Assert.IsEmpty(panel.Transcript.text);
        }

        [Test]
        public void Initialize_Conversation_StartsExpandedWithoutTakingFocus()
        {
            view.Initialize(new FactionTheme(), _ => Task.FromResult(true), cancellation);

            Assert.IsTrue(panel.MessageInput.gameObject.activeSelf);
            Assert.IsTrue(panel.ScrollArea.gameObject.activeSelf);
            Assert.IsTrue(panel.SendButton.gameObject.activeSelf);
            Assert.IsFalse(cancellation.TryCancel());
        }

        [Test]
        public void Initialize_PendingSend_PreventsDuplicateSubmission()
        {
            TaskCompletionSource<bool> completion = new();
            int calls = 0;
            view.Initialize(
                new FactionTheme(),
                _ =>
                {
                    calls++;
                    return completion.Task;
                },
                cancellation
            );
            view.FocusInput();
            panel.MessageInput.text = "Send once";

            panel.SendButton.onClick.Invoke();
            panel.SendButton.onClick.Invoke();
            completion.SetResult(true);

            Assert.AreEqual(1, calls);
        }

        [UnityTest]
        public IEnumerator Initialize_ReplacedConversation_IgnoresLateSend()
        {
            TaskCompletionSource<bool> completion = new();
            view.Initialize(new FactionTheme(), _ => completion.Task, cancellation);
            view.FocusInput();
            panel.MessageInput.text = "Old session";
            panel.SendButton.onClick.Invoke();

            view.Initialize(new FactionTheme(), _ => Task.FromResult(true), cancellation);
            completion.SetResult(true);
            yield return null;

            Assert.IsEmpty(panel.Transcript.text);
        }

        [Test]
        public void ToggleMinimized_HeaderButton_HidesHistoryAndInput()
        {
            panel.MessageInput.text = "Still typing";
            root.GetComponentsInChildren<Button>()
                .Single(button => button.name == "MinimizeChat")
                .onClick.Invoke();

            Assert.IsFalse(panel.ScrollArea.gameObject.activeSelf);
            Assert.IsFalse(panel.MessageInput.gameObject.activeInHierarchy);
            Assert.IsFalse(panel.SendButton.gameObject.activeInHierarchy);
            Assert.AreEqual("Still typing", panel.MessageInput.text);
        }

        [Test]
        public void ToggleMinimized_RestoringHistory_PreservesMessagesAndPosition()
        {
            view.AddMessage("Other player", "Hello");
            RectTransform rect = (RectTransform)panel.transform;
            rect.anchoredPosition = new Vector2(200, -180);

            view.ToggleMinimized();
            ClickHeader(1);

            Assert.IsTrue(panel.ScrollArea.gameObject.activeSelf);
            Assert.AreEqual("Other player: Hello\n", panel.Transcript.text);
            Assert.AreEqual(new Vector2(200, -180), rect.anchoredPosition);
            Assert.AreEqual(232, rect.rect.height);
        }

        [Test]
        public void FocusInput_MinimizedChat_RestoresInputAndDraft()
        {
            view.ToggleMinimized();
            panel.MessageInput.text = "Still typing";

            view.FocusInput();

            Assert.AreEqual("Still typing", panel.MessageInput.text);
            Assert.IsTrue(panel.MessageInput.gameObject.activeInHierarchy);
            Assert.IsTrue(panel.ScrollArea.gameObject.activeSelf);
        }

        [Test]
        public void ToggleMinimized_CollapsedChat_IsSmallAndRestoresOnClick()
        {
            view.ToggleMinimized();
            RectTransform rect = (RectTransform)panel.transform;
            TMP_Text title = panel.transform.Find("Heading").GetComponent<TMP_Text>();
            float leftPadding = title.rectTransform.anchoredPosition.x;
            float rightPadding =
                rect.rect.width - leftPadding - title.GetPreferredValues(title.text).x;
            Assert.That(rightPadding, Is.EqualTo(leftPadding).Within(1));

            ClickHeader(1);

            Assert.AreEqual(new Vector2(400, 232), ((RectTransform)panel.transform).sizeDelta);
            Assert.IsTrue(panel.MessageInput.gameObject.activeInHierarchy);
        }

        [Test]
        public void ToggleMinimized_HeaderDoubleClick_CollapsesChat()
        {
            ClickHeader(1);
            ClickHeader(2);

            Assert.IsFalse(panel.MessageInput.gameObject.activeInHierarchy);
            Assert.IsFalse(panel.ScrollArea.gameObject.activeInHierarchy);
        }

        [Test]
        public void FocusInput_CollapsedButtonDoubleClick_OpensChatOnce()
        {
            view.ToggleMinimized();

            ClickHeader(1);
            ClickHeader(2);

            Assert.IsTrue(panel.MessageInput.gameObject.activeInHierarchy);
        }

        [Test]
        public void ToggleMinimized_ExpandingNearBottom_KeepsPanelOnScreen()
        {
            Canvas.ForceUpdateCanvases();
            view.ToggleMinimized();
            RectTransform rect = (RectTransform)panel.transform;
            float desktopHeight = ((RectTransform)rect.parent).rect.height;
            rect.anchoredPosition = new Vector2(200, -(desktopHeight - 28));

            view.ToggleMinimized();

            Assert.GreaterOrEqual(rect.anchoredPosition.y, -(desktopHeight - rect.rect.height));
        }

        [Test]
        public void OnDrag_ConversationResized_ReflowsTranscriptAndControls()
        {
            ResizeChat(new Vector2(600, 360));

            Assert.AreEqual(new Vector2(600, 360), ((RectTransform)panel.transform).sizeDelta);
            Assert.AreEqual(463, ((RectTransform)panel.MessageInput.transform).rect.width);
            Assert.AreEqual(
                new Vector2(499, -324),
                ((RectTransform)panel.SendButton.transform).anchoredPosition
            );
            Assert.AreEqual(557, panel.ScrollArea.ViewportWidth);
        }

        [Test]
        public void ToggleMinimized_ResizedConversation_RestoresCustomSize()
        {
            ResizeChat(new Vector2(560, 320));

            view.ToggleMinimized();
            view.ToggleMinimized();

            Assert.AreEqual(new Vector2(560, 320), ((RectTransform)panel.transform).sizeDelta);
        }

        [Test]
        public void ToggleMinimized_CollapsedConversation_HidesResizeHandle()
        {
            UIResizeHandle handle = root.GetComponentInChildren<UIResizeHandle>(true);

            view.ToggleMinimized();

            Assert.IsFalse(handle.gameObject.activeSelf);
        }

        [Test]
        public void OnDrag_NarrowerConversation_ReflowsExistingText()
        {
            ResizeChat(new Vector2(600, 232));
            view.AddMessage(
                "Other player",
                string.Concat(Enumerable.Repeat("Story report text ", 50))
            );
            float previousHeight = panel.Transcript.rectTransform.rect.height;

            ResizeChat(new Vector2(300, 232));

            Assert.Greater(panel.Transcript.rectTransform.rect.height, previousHeight);
        }

        /// <summary>
        /// Resizes through the corner handle's public drag contract.
        /// </summary>
        /// <param name="size">The requested panel size.</param>
        private void ResizeChat(Vector2 size)
        {
            Canvas.ForceUpdateCanvases();
            UIResizeHandle handle = root.GetComponentInChildren<UIResizeHandle>(true);
            RectTransform rect = (RectTransform)panel.transform;
            Vector3 start = rect.TransformPoint(rect.rect.xMax, rect.rect.yMin, 0);
            Vector2 delta = size - rect.rect.size;
            PointerEventData pointer = new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, start),
                pressPosition = RectTransformUtility.WorldToScreenPoint(null, start),
            };
            handle.OnBeginDrag(pointer);
            pointer.position = RectTransformUtility.WorldToScreenPoint(
                null,
                start + rect.parent.TransformVector(delta.x, -delta.y, 0)
            );
            handle.OnDrag(pointer);
            handle.OnEndDrag(pointer);
        }

        /// <summary>
        /// Dispatches a completed left click through the authored header's pointer handlers.
        /// </summary>
        /// <param name="count">The platform click count for the current sequence.</param>
        private void ClickHeader(int count)
        {
            GameObject handle = root.GetComponentInChildren<UIDragHandle>().gameObject;
            ExecuteEvents.Execute(
                handle,
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    clickCount = count,
                    eligibleForClick = true,
                },
                ExecuteEvents.pointerClickHandler
            );
        }
    }
}
