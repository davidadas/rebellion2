using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.Cutscenes
{
    [TestFixture]
    public sealed class CutscenePlayerTests : InputTestFixture
    {
        [UnityTest]
        public IEnumerator ConfigureUrlPlayback_NoFirstFrame_FreshEscapeHoldStillSkips()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            GameObject root = CutscenePlayerFixture.Create();
            try
            {
                int completions = 0;
                CutscenePlayer player = root.GetComponent<CutscenePlayer>();
                player.SetSkipInput(CutsceneSkipInput.EscapeOrPrimaryPointer);
                player.ConfigureUrlPlayback("file:///stalled.webm", () => completions++);
                player.OnApplicationFocus(true);
                yield return null;

                double started = Time.unscaledTimeAsDouble;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                yield return null;
                Assert.IsNull(root.GetComponentInChildren<RawImage>().texture);
                Assert.IsNotNull(root.GetComponentInChildren<CutsceneSkipPrompt>());
                Assert.AreEqual(0, completions);

                while (completions == 0 && Time.unscaledTimeAsDouble - started < 5d)
                    yield return null;

                Assert.AreEqual(1, completions);
                Assert.GreaterOrEqual(Time.unscaledTimeAsDouble - started, 2d);
                Assert.IsNull(root.GetComponentInChildren<CutsceneSkipPrompt>());
            }
            finally
            {
                Object.Destroy(root);
            }
        }

        [UnityTest]
        public IEnumerator ConfigureUrlPlayback_PausedGameplay_RequiresFreshUninterruptedHold()
        {
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            GameObject root = CutscenePlayerFixture.Create();
            float previousScale = Time.timeScale;
            try
            {
                root.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                root.AddComponent<Image>().raycastTarget = false;
                Time.timeScale = 0f;
                int completions = 0;
                CutscenePlayer player = root.GetComponent<CutscenePlayer>();
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;

                player.ConfigureUrlPlayback("file:///test.webm", () => completions++);
                player.OnApplicationFocus(true);
                root.GetComponentInChildren<RawImage>().texture = Texture2D.whiteTexture;
                yield return null;
                Assert.IsNull(root.GetComponentInChildren<CutsceneSkipPrompt>());
                Assert.IsTrue(root.GetComponent<Image>().raycastTarget);
                Assert.IsNotNull(root.GetComponent<GraphicRaycaster>());

                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;
                CutsceneSkipPrompt prompt = root.GetComponentInChildren<CutsceneSkipPrompt>();
                Assert.IsNotNull(prompt);
                Assert.AreEqual(0, completions);

                player.OnApplicationFocus(false);
                Assert.IsFalse(prompt.gameObject.activeSelf);
                player.OnApplicationFocus(true);
                yield return null;
                Assert.IsFalse(prompt.gameObject.activeSelf);
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return null;

                double started = Time.unscaledTimeAsDouble;
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                while (completions == 0 && Time.unscaledTimeAsDouble - started < 5)
                    yield return null;

                Assert.AreEqual(1, completions);
                Assert.GreaterOrEqual(Time.unscaledTimeAsDouble - started, 2d);
                Assert.IsFalse(prompt.gameObject.activeSelf);
                yield return null;
                Assert.AreEqual(1, completions);
            }
            finally
            {
                Time.timeScale = previousScale;
                Object.Destroy(root);
            }
        }
    }
}
