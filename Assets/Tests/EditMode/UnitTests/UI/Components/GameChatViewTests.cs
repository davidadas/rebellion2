using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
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
            view.Initialize(_ => Task.FromResult(true), cancellation);
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>
        /// Releases the authored overlay between tests.
        /// </summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(root);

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
            view.Initialize(_ => Task.FromResult(false), cancellation);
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
            view.Initialize(_ => completion.Task, cancellation);
            panel.MessageInput.text = "Old session";
            panel.SendButton.onClick.Invoke();

            view.Initialize(_ => Task.FromResult(true), cancellation);
            completion.SetResult(true);
            yield return null;

            Assert.IsEmpty(panel.Transcript.text);
        }

        [Test]
        public void ToggleMinimized_HeaderButton_KeepsInputAvailable()
        {
            panel.MessageInput.text = "Still typing";
            root.GetComponentsInChildren<Button>()
                .Single(button => button.name == "MinimizeChat")
                .onClick.Invoke();

            Assert.IsFalse(panel.ScrollArea.gameObject.activeSelf);
            Assert.IsTrue(panel.MessageInput.gameObject.activeInHierarchy);
            Assert.IsTrue(panel.SendButton.gameObject.activeInHierarchy);
            Assert.AreEqual("Still typing", panel.MessageInput.text);
        }

        [Test]
        public void ToggleMinimized_RestoringHistory_PreservesMessagesAndPosition()
        {
            view.AddMessage("Other player", "Hello");
            RectTransform rect = (RectTransform)panel.transform;
            rect.anchoredPosition = new Vector2(200, -180);

            view.ToggleMinimized();
            view.ToggleMinimized();

            Assert.IsTrue(panel.ScrollArea.gameObject.activeSelf);
            Assert.AreEqual("Other player: Hello\n", panel.Transcript.text);
            Assert.AreEqual(new Vector2(200, -180), rect.anchoredPosition);
            Assert.AreEqual(232, rect.rect.height);
        }

        [Test]
        public void Initialize_MinimizedHistory_CanStillSend()
        {
            view.ToggleMinimized();
            panel.MessageInput.text = "Hello";

            panel.SendButton.onClick.Invoke();

            Assert.IsEmpty(panel.MessageInput.text);
            StringAssert.Contains("You: Hello", panel.Transcript.text);
            Assert.IsFalse(panel.ScrollArea.gameObject.activeSelf);
        }

        [Test]
        public void ToggleMinimized_ExpandingNearBottom_KeepsPanelOnScreen()
        {
            Canvas.ForceUpdateCanvases();
            view.ToggleMinimized();
            RectTransform rect = (RectTransform)panel.transform;
            float desktopHeight = ((RectTransform)rect.parent).rect.height;
            rect.anchoredPosition = new Vector2(200, -(desktopHeight - 78));

            view.ToggleMinimized();

            Assert.GreaterOrEqual(rect.anchoredPosition.y, -(desktopHeight - rect.rect.height));
        }
    }
}
