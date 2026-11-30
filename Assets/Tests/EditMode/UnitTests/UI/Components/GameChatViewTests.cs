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
            view.Initialize(true, _ => Task.FromResult(true), cancellation);
        }

        /// <summary>
        /// Releases the authored overlay between tests.
        /// </summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(root);

        [Test]
        public void TryCancel_DraftInProgress_PreservesText()
        {
            view.Open();
            panel.MessageInput.text = "Still typing";

            Assert.IsTrue(cancellation.TryCancel());
            Assert.IsFalse(cancellation.TryCancel());
            view.Open();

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
            view.Open();
            panel.MessageInput.text = "Hello";

            panel.SendButton.onClick.Invoke();

            Assert.IsEmpty(panel.MessageInput.text);
            StringAssert.Contains("You: Hello", panel.Transcript.text);
        }

        [Test]
        public void Initialize_RejectedSend_KeepsDraft()
        {
            view.Initialize(false, _ => Task.FromResult(false), cancellation);
            view.Open();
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
                false,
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
            view.Initialize(false, _ => completion.Task, cancellation);
            panel.MessageInput.text = "Old session";
            panel.SendButton.onClick.Invoke();

            view.Initialize(true, _ => Task.FromResult(true), cancellation);
            completion.SetResult(true);
            yield return null;

            Assert.IsEmpty(panel.Transcript.text);
        }

        [Test]
        public void Open_LauncherClicked_ShowsSharedPanel()
        {
            root.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ChatLauncher")
                .onClick.Invoke();

            Assert.IsTrue(panel.gameObject.activeSelf);
        }
    }
}
