using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.Video;

namespace Rebellion.Tests.UI.SceneUI.Cutscenes
{
    [TestFixture]
    public class CutsceneManagerTests
    {
        private const string _clipPath =
            "Assets/Tests/EditMode/UnitTests/UI/SceneUI/Cutscenes/CutsceneTestClip.webm";

        private VideoClip _clip;
        private CutsceneManager _manager;
        private GameObject _managerObject;
        private GameObject _playerPrefab;
        private AudioManager _audioManager;
        private bool _previousAudioPause;
        private ContentAssets _ownedAssets;
        private string _ownedContentRoot;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _previousAudioPause = AudioListener.pause;
            AudioListener.pause = false;
            _managerObject = new GameObject("CutsceneManager");
            _playerPrefab = CutscenePlayerFixture.Create(_managerObject.transform);
            _manager = _managerObject.AddComponent<CutsceneManager>();
            _manager.Initialize(_playerPrefab);
            _audioManager = _managerObject.AddComponent<AudioManager>();
            _manager.InitializeAudio(_audioManager);
            _clip = AssetDatabase.LoadAssetAtPath<VideoClip>(_clipPath);
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_manager != null)
            {
                CutscenePlayer player = GetField<CutscenePlayer>("activePlayer");
                if (player != null)
                {
                    UnityEngine.Object.DestroyImmediate(player.gameObject);
                    SetField("activePlayer", null);
                }

                UIComponentTestHelper.InvokeLifecycle(_manager, "OnDestroy");
                UnityEngine.Object.DestroyImmediate(_managerObject);
            }

            Time.timeScale = 1f;
            AudioListener.pause = _previousAudioPause;
            _ownedAssets?.Dispose();
            _ownedAssets = null;
            if (_ownedContentRoot != null && Directory.Exists(_ownedContentRoot))
                Directory.Delete(_ownedContentRoot, true);
            _ownedContentRoot = null;
        }

        [Test]
        public void Initialize_NullPrefab_ThrowsArgumentNullException()
        {
            ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
                _manager.Initialize(null)
            );

            Assert.AreEqual("prefab", exception.ParamName);
        }

        [Test]
        public void Play_NullClip_InvokesCompletionWithoutChangingApplicationState()
        {
            int completedCount = 0;
            Time.timeScale = 0.75f;

            _manager.Play((VideoClip)null, () => completedCount++);

            Assert.AreEqual(1, completedCount);
            Assert.AreEqual(0.75f, Time.timeScale);
            Assert.IsFalse(AudioListener.pause);
        }

        [Test]
        public void Play_DisabledVideos_CompletesBothStartupMoviesWithoutResolvingFiles()
        {
            _manager.Initialize(null, disableVideos: true);
            _manager.PlaybackStarting += () => Assert.Fail("Playback should never start.");
            _manager.PlaybackFinished += () => Assert.Fail("No presentation should be released.");
            Time.timeScale = 0.75f;
            int menuLoads = 0;

            _manager.Play(
                ContentPackDefinition.DefaultStartupIntroVideoPath,
                () =>
                    _manager.Play(
                        ContentPackDefinition.DefaultOpeningCrawlVideoPath,
                        () => menuLoads++
                    )
            );

            Assert.AreEqual(1, menuLoads);
            Assert.AreEqual(0.75f, Time.timeScale);
            Assert.IsFalse(AudioListener.pause);
        }

        [Test]
        public void Play_DisabledVideos_CompletesAnAssignedClipWithoutPausing()
        {
            _manager.Initialize(null, disableVideos: true);
            Assert.IsNotNull(_clip);
            int completions = 0;
            _manager.Play(_clip, () => completions++);

            Assert.AreEqual(1, completions);
            Assert.IsFalse(AudioListener.pause);
        }

        [Test]
        public void PlayOwned_DisabledVideos_CompletesOnceAndReturnsSafeOwnership()
        {
            _manager.Initialize(null, disableVideos: true);
            int completions = 0;
            IDisposable ownership = _manager.PlayOwned("Pack/Videos/outcome", () => completions++);

            Assert.AreEqual(1, completions);
            ownership.Dispose();
            ownership.Dispose();
            Assert.AreEqual(1, completions);
            Assert.IsFalse(AudioListener.pause);
        }

        [Test]
        public void Play_ValidClip_PausesApplicationAndCreatesPlayer()
        {
            _manager.Play(_clip, null);
            CutscenePlayer player = GetField<CutscenePlayer>("activePlayer");

            Assert.IsNotNull(player);
            Assert.IsTrue(UIInputFocus.BlocksShortcuts);
            Assert.AreEqual(0f, Time.timeScale);
            Assert.IsTrue(AudioListener.pause);
            Assert.AreSame(_clip, player.GetComponent<VideoPlayer>().clip);
        }

        [Test]
        public void Play_ValidClip_NotifiesPresentationStart()
        {
            int startingCount = 0;
            _manager.PlaybackStarting += () => startingCount++;

            _manager.Play(_clip, null);

            Assert.AreEqual(1, startingCount);
        }

        [Test]
        public void Play_ValidClip_AppliesMasterScaledVideoVolume()
        {
            _audioManager.SetMasterVolume(0.5f);
            _audioManager.SetVideoVolume(0.25f);

            _manager.Play(_clip, null);
            CutscenePlayer player = GetField<CutscenePlayer>("activePlayer");

            Assert.AreEqual(0.125f, player.GetComponent<AudioSource>().volume);
        }

        [Test]
        public void Play_ReplacementClip_PreservesInitialTimeScaleForRestoration()
        {
            Time.timeScale = 0.75f;
            _manager.Play(_clip, null);
            CutscenePlayer firstPlayer = GetField<CutscenePlayer>("activePlayer");

            _manager.Play(_clip, null);
            CutscenePlayer secondPlayer = GetField<CutscenePlayer>("activePlayer");

            Assert.AreNotSame(firstPlayer, secondPlayer);
            Assert.AreEqual(0f, Time.timeScale);

            UIComponentTestHelper.InvokeLifecycle(_manager, "OnDestroy");
            UnityEngine.Object.DestroyImmediate(_manager.gameObject);
            _manager = null;

            Assert.AreEqual(0.75f, Time.timeScale);
        }

        [Test]
        public void Play_ReplacementClip_PreservesInitialAudioPauseForRestoration()
        {
            AudioListener.pause = true;
            _manager.Play(_clip, null);
            _manager.Play(_clip, null);

            UIComponentTestHelper.InvokeLifecycle(_manager, "OnDestroy");
            UnityEngine.Object.DestroyImmediate(_manager.gameObject);
            _manager = null;

            Assert.IsTrue(AudioListener.pause);
        }

        [Test]
        public void OnDestroy_ActivePlayback_RestoresPreviousApplicationState()
        {
            Time.timeScale = 0.75f;
            _manager.Play(_clip, null);

            UIComponentTestHelper.InvokeLifecycle(_manager, "OnDestroy");
            UnityEngine.Object.DestroyImmediate(_manager.gameObject);
            _manager = null;

            Assert.AreEqual(0.75f, Time.timeScale);
            Assert.IsFalse(AudioListener.pause);
        }

        [Test]
        public void Play_NullClipDuringActivePlayback_NotifiesPresentationFinish()
        {
            int finishedCount = 0;
            _manager.PlaybackFinished += () => finishedCount++;
            _manager.Play(_clip, null);

            _manager.Play((VideoClip)null, null);

            Assert.AreEqual(1, finishedCount);
            Assert.IsFalse(UIInputFocus.BlocksShortcuts);
        }

        [UnityTest]
        public IEnumerator Play_DefaultAddress_RequiresHold()
        {
            InitializeOwnedContent();

            _manager.Play("Application/Videos/blank.webm", null);

            Assert.AreEqual(CutsceneSkipInput.HoldToSkip, FindPlayingInstance().SkipInput);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Play_StartupRequest_PreservesImmediateSkip()
        {
            InitializeOwnedContent();

            _manager.Play("Application/Videos/blank.webm", null, CutsceneSkipInput.AnyInput);

            Assert.AreEqual(CutsceneSkipInput.AnyInput, FindPlayingInstance().SkipInput);
            yield return null;
        }

        [Test]
        public void Play_ImportedClip_RequiresHold()
        {
            _manager.Play(_clip, null);

            Assert.AreEqual(CutsceneSkipInput.HoldToSkip, FindPlayingInstance().SkipInput);
        }

        [UnityTest]
        public IEnumerator PlayOwned_DefaultRequest_RequiresHold()
        {
            InitializeOwnedContent();

            using IDisposable ownership = _manager.PlayOwned("Application/Videos/blank.webm", null);

            Assert.AreEqual(CutsceneSkipInput.HoldToSkip, FindPlayingInstance().SkipInput);
            yield return null;
        }

        [Test]
        public void Play_ReplacementEnds_ReleasesApplicationShortcuts()
        {
            InputManager input = _managerObject.AddComponent<InputManager>();
            _manager.InitializeInput(input);
            _manager.Play(_clip, null);
            _manager.Play(_clip, null);

            Assert.IsTrue(input.AreApplicationShortcutsSuppressed);
            _manager.Play((VideoClip)null, null);
            Assert.IsFalse(input.AreApplicationShortcutsSuppressed);
        }

        [UnityTest]
        public IEnumerator PlayOwned_CancelledWithAnotherModal_PreservesOtherShortcutSuppression()
        {
            InitializeOwnedContent();
            InputManager input = _managerObject.AddComponent<InputManager>();
            _manager.InitializeInput(input);
            using IDisposable modal = input.SuppressApplicationShortcuts();
            IDisposable playback = _manager.PlayOwned("Application/Videos/blank.webm", null);

            playback.Dispose();

            Assert.IsTrue(input.AreApplicationShortcutsSuppressed);
            modal.Dispose();
            Assert.IsFalse(input.AreApplicationShortcutsSuppressed);
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlayOwned_DisposedOwnership_RestoresApplicationState()
        {
            InitializeOwnedContent();
            Time.timeScale = 0.75f;
            IDisposable ownership = _manager.PlayOwned(
                "Application/Videos/blank.webm",
                null,
                CutsceneSkipInput.EscapeOrPrimaryPointer
            );

            ownership.Dispose();

            Assert.AreEqual(0.75f, Time.timeScale);
            Assert.IsFalse(AudioListener.pause);
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlayOwned_StaleOwnershipDisposed_PreservesReplacementPlayback()
        {
            InitializeOwnedContent();
            IDisposable first = _manager.PlayOwned("Application/Videos/blank.webm", null);
            using IDisposable replacement = _manager.PlayOwned(
                "Application/Videos/blank.webm",
                null
            );

            first.Dispose();

            Assert.AreEqual(0f, Time.timeScale);
            Assert.IsTrue(AudioListener.pause);
            replacement.Dispose();
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlayOwned_DisposedOwnership_DoesNotCompleteCancelledPlayback()
        {
            InitializeOwnedContent();
            int completions = 0;
            IDisposable ownership = _manager.PlayOwned(
                "Application/Videos/blank.webm",
                () => completions++
            );

            ownership.Dispose();

            Assert.AreEqual(0, completions);
            yield return null;
        }

        /// <summary>
        /// Finds the active player independently of the template.
        /// </summary>
        /// <returns>The single player instantiated by the manager.</returns>
        private CutscenePlayer FindPlayingInstance()
        {
            return UnityEngine
                .Object.FindObjectsByType<CutscenePlayer>()
                .Single(player => player.gameObject != _playerPrefab);
        }

        /// <summary>
        /// Gets field.
        /// </summary>
        /// <param name="fieldName">The field name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The requested field.</returns>
        private T GetField<T>(string fieldName)
        {
            return (T)
                typeof(CutsceneManager)
                    .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(_manager);
        }

        /// <summary>
        /// Sets field.
        /// </summary>
        /// <param name="fieldName">The field name.</param>
        /// <param name="value">The value.</param>
        private void SetField(string fieldName, object value)
        {
            typeof(CutsceneManager)
                .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_manager, value);
        }

        /// <summary>
        /// Copies the existing portable video fixture into external content for scoped playback requests.
        /// </summary>
        private void InitializeOwnedContent()
        {
            _ownedContentRoot = Path.Combine(
                Path.GetTempPath(),
                "rebellion2-owned-video",
                Guid.NewGuid().ToString("N")
            );
            string videoDirectory = Path.Combine(_ownedContentRoot, "Application", "Videos");
            string packRoot = Path.Combine(_ownedContentRoot, "Pack");
            Directory.CreateDirectory(videoDirectory);
            Directory.CreateDirectory(packRoot);
            File.Copy(_clipPath, Path.Combine(videoDirectory, "blank.webm"));
            _ownedAssets = new ContentAssets(new ContentFileResolver(_ownedContentRoot, packRoot));
            _manager.InitializeContent(_ownedAssets);
        }
    }
}
