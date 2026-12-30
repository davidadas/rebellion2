using System.Collections;
using System.Linq;
using NUnit.Framework;
using Rebellion.Tests.UI.Input;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.Video;

namespace Rebellion.Tests.UI.SceneUI.Cutscenes
{
    [TestFixture]
    public sealed class CutsceneManagerTests
    {
        private GameObject _root;
        private CutsceneManager _manager;
        private GameObject _template;

        private static VideoClip TestClip =>
            AssetDatabase.LoadAssetAtPath<VideoClip>(
                "Assets/Tests/EditMode/UnitTests/UI/SceneUI/Cutscenes/CutsceneTestClip.webm"
            );

        /// <summary>
        /// Creates a live manager with a fixture player template.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Cutscene manager fixture");
            _manager = _root.AddComponent<CutsceneManager>();
            _template = CutscenePlayerFixture.Create(_root.transform);
            _manager.Initialize(_template);
        }

        /// <summary>
        /// Destroys the manager and its template after playback.
        /// </summary>
        /// <returns>The frame needed to finish the destruction.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(_root);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Play_SelectedCreditsButton_IgnoresSubmitThroughCompletion()
        {
            QueuedMouseTestEventSystem events = _root.AddComponent<QueuedMouseTestEventSystem>();
            EventSystem.current = events;
            QueuedMouseTestInput input = _root.AddComponent<QueuedMouseTestInput>();
            _root.AddComponent<QueuedMouseInputModule>().inputOverride = input;
            events.SetFocus(true);
            events.ProcessFrame();
            events.ProcessFrame();
            Button credits = new GameObject(
                "Credits",
                typeof(RectTransform)
            ).AddComponent<Button>();
            credits.transform.SetParent(_root.transform, false);
            int starts = 0;
            int completions = 0;
            credits.onClick.AddListener(() =>
            {
                starts++;
                _manager.Play(TestClip, () => completions++);
            });
            events.SetSelectedGameObject(credits.gameObject);

            credits.onClick.Invoke();
            input.Submit = true;
            events.ProcessFrame();
            Assert.AreEqual(1, starts);
            Assert.AreSame(credits.gameObject, events.currentSelectedGameObject);
            input.Submit = false;
            events.ProcessFrame();

            // The player can finish before the event system processes this frame's Space press.
            FindPlayer().Skip();
            input.Submit = true;
            events.ProcessFrame();
            Assert.AreEqual(1, starts);
            Assert.AreEqual(0, completions);

            input.Submit = false;
            yield return null;
            Assert.AreEqual(1, completions);
            Assert.IsTrue(events.sendNavigationEvents);
            events.ProcessFrame();
            input.Submit = true;
            events.ProcessFrame();
            Assert.AreEqual(2, starts);
            Assert.AreEqual(1, completions);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Play_ReplacementAndCancellation_RestoreNavigation(bool enabled)
        {
            EventSystem events = _root.AddComponent<EventSystem>();
            EventSystem.current = events;
            events.sendNavigationEvents = enabled;

            _manager.Play(TestClip, null);
            _manager.Play(TestClip, null);
            Assert.IsFalse(events.sendNavigationEvents);
            _manager.Play((VideoClip)null, null);

            Assert.AreEqual(enabled, events.sendNavigationEvents);
        }

        [UnityTest]
        public IEnumerator Play_NoFirstFrame_TimesOutAndRestoresPresentationOnce()
        {
            EventSystem events = _root.AddComponent<EventSystem>();
            EventSystem.current = events;
            InputManager input = _root.AddComponent<InputManager>();
            _manager.InitializeInput(input);
            float previousScale = Time.timeScale;
            bool previousPause = AudioListener.pause;
            int completions = 0;

            double started = Time.unscaledTimeAsDouble;
            _manager.Play(TestClip, () => completions++);
            // Suppress frame, error and end-of-stream notifications from the backend.
            FindPlayer().GetComponent<VideoPlayer>().Stop();
            Assert.AreEqual(0f, Time.timeScale);
            Assert.IsTrue(input.AreApplicationShortcutsSuppressed);
            Assert.IsFalse(events.sendNavigationEvents);

            while (completions == 0 && Time.unscaledTimeAsDouble - started < 15d)
                yield return null;

            Assert.GreaterOrEqual(Time.unscaledTimeAsDouble - started, 10d);
            Assert.AreEqual(1, completions);
            Assert.IsNull(FindPlayer());
            Assert.AreEqual(previousScale, Time.timeScale);
            Assert.AreEqual(previousPause, AudioListener.pause);
            Assert.IsFalse(input.AreApplicationShortcutsSuppressed);
            Assert.IsTrue(events.sendNavigationEvents);
        }

        [UnityTest]
        public IEnumerator Play_SkippedVideo_ReleasesPlayerBeforeStartingNextVideo()
        {
            EventSystem events = _root.AddComponent<EventSystem>();
            EventSystem.current = events;
            VideoClip clip = TestClip;
            Assert.IsNotNull(clip);
            CutscenePlayer firstPlayer = null;
            bool firstPlayerReleasedBeforeCompletion = false;
            _manager.Play(
                clip,
                () =>
                {
                    firstPlayerReleasedBeforeCompletion = firstPlayer == null;
                    _manager.Play(clip, null);
                }
            );
            firstPlayer = FindPlayer();
            Assert.IsNotNull(firstPlayer);

            firstPlayer.Skip();

            Assert.IsFalse(firstPlayerReleasedBeforeCompletion);
            Assert.IsFalse(events.sendNavigationEvents);
            yield return null;

            Assert.IsTrue(firstPlayerReleasedBeforeCompletion);
            Assert.IsFalse(events.sendNavigationEvents);
            CutscenePlayer secondPlayer = FindPlayer();
            Assert.IsNotNull(secondPlayer);
            Assert.AreNotSame(firstPlayer, secondPlayer);

            secondPlayer.Skip();
            Assert.IsFalse(events.sendNavigationEvents);
            yield return null;
            Assert.IsTrue(events.sendNavigationEvents);
        }

        /// <summary>
        /// Finds the live player created by the manager.
        /// </summary>
        /// <returns>The playback instance, if present.</returns>
        private CutscenePlayer FindPlayer()
        {
            return Object
                .FindObjectsByType<CutscenePlayer>()
                .SingleOrDefault(player => player.gameObject != _template);
        }
    }
}
