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
        public IEnumerator Initialize_OwnSendCompletesWhileCollapsed_DoesNotFlashOrReopen()
        {
            TaskCompletionSource<bool> completion = new();
            view.Initialize(theme, _ => completion.Task, new CancelStack());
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
    }
}
