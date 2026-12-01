using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEngine;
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
            root.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ChatHeader")
                .onClick.Invoke();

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
            Assert.AreEqual(new Vector2(104, 28), ((RectTransform)panel.transform).sizeDelta);

            root.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ChatHeader")
                .onClick.Invoke();

            Assert.AreEqual(new Vector2(400, 232), ((RectTransform)panel.transform).sizeDelta);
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
    }
}
