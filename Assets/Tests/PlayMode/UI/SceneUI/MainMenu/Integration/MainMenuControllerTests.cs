using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Multiplayer;
using Rebellion.UI.SceneUI.MainMenu.Multiplayer;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Rebellion.Tests.UI.SceneUI.MainMenu.Integration
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class MainMenuControllerTests
    {
        private const string _settingsBackupKey = "MainMenuControllerAgreementTests.SettingsBackup";
        private GameObject _gameObject;
        private MainMenuView _view;
        private LegalDocumentsView _documents;
        private UserSettingsManager _settings;
        private Button _multiplayer;
        private Button _accept;
        private string _blockedSettingsPath;

        /// <summary>
        /// Starts the authored controls with isolated consent state and suspended decorative rendering.
        /// </summary>
        /// <returns>The menu startup sequence.</returns>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            string path = Path.Combine(UserDataPaths.Root, "user-settings.json");
            SessionState.SetString(
                _settingsBackupKey,
                File.Exists(path) ? Convert.ToBase64String(File.ReadAllBytes(path)) : "-"
            );
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            global::UserSettings settings = new global::UserSettings();
            settings.Analytics.Consent = UserAnalyticsConsent.Denied;
            File.WriteAllText(path, JsonUtility.ToJson(settings));
            _blockedSettingsPath = null;
            yield return StartMenu();
        }

        /// <summary>
        /// Releases the menu and runtime services, then restores the user's settings for the next test.
        /// </summary>
        /// <returns>The cleanup sequence.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_blockedSettingsPath != null && Directory.Exists(_blockedSettingsPath))
                Directory.Delete(_blockedSettingsPath);
            if (Application.isPlaying)
            {
                Object.Destroy(_gameObject);
                DestroyBootstrap();
                if (MultiplayerCoordinator.Instance != null)
                    Object.Destroy(MultiplayerCoordinator.Instance.gameObject);
                yield return null;
            }
            else
                Object.DestroyImmediate(_gameObject);

            string backup = SessionState.GetString(_settingsBackupKey, "not-backed-up");
            if (backup != "not-backed-up")
            {
                string path = Path.Combine(UserDataPaths.Root, "user-settings.json");
                if (backup == "-")
                    File.Delete(path);
                else
                    File.WriteAllBytes(path, Convert.FromBase64String(backup));
                SessionState.EraseString(_settingsBackupKey);
            }
            GameLaunchContext.Reset(TestContent.Pack);
        }

        [UnityTest]
        public IEnumerator StartGameRequested_FactionSelected_TakesOffAfter200Milliseconds()
        {
            Transform camera = _gameObject.transform.Find("PlanetRig/Camera");
            Vector3 position = camera.localPosition;
            Quaternion rotation = camera.localRotation;
            string factionId = TestContent.Pack.Scenario.PlayableFactionIDs[0];
            double takeoffTime = Time.unscaledTimeAsDouble + 0.2;
            _view.GetFactionButton(factionId).GetComponent<Button>().onClick.Invoke();

            while (Time.unscaledTimeAsDouble < takeoffTime)
            {
                Assert.AreEqual(position, camera.localPosition);
                Assert.That(Quaternion.Angle(rotation, camera.localRotation), Is.LessThan(0.01f));
                yield return null;
            }

            yield return null;
            Assert.AreNotEqual(position, camera.localPosition);
        }

        [UnityTest]
        public IEnumerator StartGameRequested_SkipDuringTurn_FinishesOnceWithoutStartingJump()
        {
            yield return CheckDepartureSkip(1f, 0);
        }

        [UnityTest]
        public IEnumerator StartGameRequested_SkipAfterJump_FinishesOnceWithoutReplayingJump()
        {
            yield return CheckDepartureSkip(2.5f, 1);
        }

        [Test]
        public void StartCustomGame_ActiveContent_FliesWithSelectedCampaignSettings()
        {
            GameSummary summary = GameLaunchContext.CreateDefaultSummary(TestContent.Pack);
            summary.PlayerFactionID = summary.StartingFactionIDs.Single(id =>
                id != summary.PlayerFactionID
            );
            summary.Difficulty = GameDifficulty.Hard;

            ApplyCustomGame(TestContent.Pack, summary);

            Assert.IsTrue(_gameObject.GetComponentInChildren<MainMenuDeparture>().IsActive);
            Assert.IsNull(_gameObject.GetComponentInChildren<NewGameSettingsView>());
            Assert.AreEqual(summary.PlayerFactionID, GameLaunchContext.Summary.PlayerFactionID);
            Assert.AreEqual(summary.Difficulty, GameLaunchContext.Summary.Difficulty);
            Assert.IsFalse(AppBootstrap.Instance.IsSceneTransitionInProgress);
        }

        [Test]
        public void StartCustomGame_ChangedContent_DefersPackSwitchUntilDepartureEnds()
        {
            ContentPack selected = ContentPackLoader.OpenActive();
            selected.Definition.Version += "-test";
            GameSummary summary = GameLaunchContext.CreateDefaultSummary(selected);
            Assert.IsFalse(TestContent.Pack.MatchesContentIdentity(summary));

            ApplyCustomGame(selected, summary);

            Assert.IsTrue(_gameObject.GetComponentInChildren<MainMenuDeparture>().IsActive);
            Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
            Assert.AreSame(TestContent.Pack, AppBootstrap.Instance.GetContentPack());
        }

        [UnityTest]
        public IEnumerator StartGameRequested_FactionSelected_PlaysChimeWithoutEngineNoise()
        {
            AudioManager audio = AudioManager.Instance;
            float chimeDuration = audio.GetLoadedSfxDuration(
                "Application/MainMenu/Audio/faction-select"
            );
            Assert.Greater(chimeDuration, 0f);
            string factionId = TestContent.Pack.Scenario.PlayableFactionIDs[1];
            _view.GetFactionButton(factionId).GetComponent<Button>().onClick.Invoke();

            Assert.IsTrue(
                audio.GetComponents<AudioSource>().Any(source => !source.loop && source.isPlaying)
            );
            yield return new WaitForSecondsRealtime(chimeDuration + 0.2f);
            Assert.IsFalse(
                audio.GetComponents<AudioSource>().Any(source => !source.loop && source.isPlaying)
            );
        }

        [UnityTest]
        public IEnumerator StartGameRequested_TurnEnds_StartsHyperspaceSoundAndMusicFade()
        {
            const string jumpPath = "Application/MainMenu/Audio/hyperspace-jump";
            AudioManager audio = AudioManager.Instance;
            AudioSource[] sources = audio.GetComponents<AudioSource>();
            yield return new WaitUntil(
                () => sources.Any(source => source.loop && source.isPlaying),
                TimeSpan.FromSeconds(10),
                () => Assert.Fail("The menu music did not start.")
            );
            AudioSource music = sources.Single(source => source.loop && source.isPlaying);
            AudioSource effects = sources.Single(source => !source.loop);
            float volume = music.volume;
            MainMenuDeparture departure = _gameObject.GetComponentInChildren<MainMenuDeparture>();
            string factionId = TestContent.Pack.Scenario.PlayableFactionIDs[0];
            _view.GetFactionButton(factionId).GetComponent<Button>().onClick.Invoke();
            // The selection chime and the jump share the same one-shot source.
            audio.StopSfx();

            departure.Advance(2f);
            // The menu preloads the clip in ContentAssets. AudioManager retains it on first play.
            Assert.AreEqual(
                0f,
                audio.GetLoadedSfxDuration(jumpPath),
                "Hyperspace was requested during the turn."
            );
            Assert.IsFalse(effects.isPlaying, "An unexpected effect started during the turn.");
            Assert.IsTrue(music.isPlaying);
            Assert.AreEqual(volume, music.volume);

            departure.Advance(0.2f);
            Assert.Greater(
                audio.GetLoadedSfxDuration(jumpPath),
                0f,
                "The jump did not request the hyperspace sound."
            );
            Assert.IsTrue(effects.isPlaying, "The jump did not start a new sound effect.");
            Assert.IsTrue(music.isPlaying, "The music stopped instead of fading out.");
            Assert.Less(music.volume, volume, "The music did not start fading at the jump.");
        }

        [UnityTest]
        public IEnumerator StartGameRequested_ReenabledMenu_UsesReplacementBootstrap()
        {
            MainMenuController controller = _view.GetComponent<MainMenuController>();
            controller.enabled = false;
            DestroyBootstrap();
            yield return null;

            AppBootstrap.EnsureExists(TestContent.Pack);
            controller.enabled = true;
            string factionId = TestContent.Pack.Scenario.PlayableFactionIDs[1];
            _view.GetFactionButton(factionId).GetComponent<Button>().onClick.Invoke();

            Assert.AreEqual(factionId, GameLaunchContext.Summary.PlayerFactionID);
            Assert.IsTrue(_gameObject.GetComponentInChildren<MainMenuDeparture>().IsActive);
        }

        [Test]
        public void MultiplayerRequested_MatchingSavedVersion_OpensWithoutPrompt()
        {
            _settings.AcceptAgreement(_documents.Agreement);
            _settings.Load();

            _multiplayer.onClick.Invoke();

            Assert.IsFalse(_documents.IsVisible);
            AssertMultiplayerOpen();
        }

        [Test]
        public void MultiplayerRequested_SignedOut_ShowsSignInPromptAndBrowserGuidance()
        {
            _settings.AcceptAgreement(_documents.Agreement);
            _settings.Load();

            _multiplayer.onClick.Invoke();

            MultiplayerMenuOverlay overlay = GetMultiplayerOverlay();
            ConfirmationDialogView confirmation = _view
                .OptionsWindowManager.Windows.Select(window =>
                    window.GetComponentInChildren<ConfirmationDialogView>(true)
                )
                .Single(dialog => dialog != null);
            Assert.AreEqual(
                "You are not signed in. Sign in now to play online?",
                confirmation
                    .GetComponentsInChildren<TMP_Text>(true)
                    .Single(text => text.name == "MessageTextField")
                    .text
            );
            Assert.IsTrue(
                overlay
                    .GetComponentsInChildren<TMP_Text>(true)
                    .Any(text => text.text == "Sign in to play online.")
            );
            Assert.IsFalse(
                overlay
                    .GetComponentsInChildren<TMP_Text>(true)
                    .Any(text => text.text == "No games found.")
            );
        }

        [UnityTest]
        public IEnumerator GalaxySizeLever_ShiftedCockpit_ReceivesClickAtHandle()
        {
            MainMenuArtwork artwork = _gameObject.GetComponentInChildren<MainMenuArtwork>();
            artwork.Prepare(
                new MainMenuLayout
                {
                    Controls = new()
                    {
                        new MainMenuControlLayout
                        {
                            ID = "Cockpit",
                            X = 85,
                            Y = 10,
                        },
                    },
                }
            );
            yield return null;

            RectTransform handle = (RectTransform)
                artwork.transform.Find("Cockpit/GalaxySizeLever/Handle");
            GraphicRaycaster raycaster = handle.GetComponentInParent<GraphicRaycaster>();
            var pointer = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(
                    raycaster.eventCamera,
                    handle.TransformPoint(handle.rect.center)
                ),
                button = PointerEventData.InputButton.Left,
            };
            var hits = new List<RaycastResult>();
            raycaster.Raycast(pointer, hits);

            Assert.IsNotEmpty(hits);
            GameObject receiver = ExecuteEvents.ExecuteHierarchy(
                hits[0].gameObject,
                pointer,
                ExecuteEvents.pointerClickHandler
            );
            Assert.AreSame(handle.parent.gameObject, receiver);
            Assert.AreEqual(GameSize.Medium, GameLaunchContext.Summary.GalaxySize);
        }

        [UnityTest]
        public IEnumerator ExitLever_PressAndRelease_MovesAndReturnsTheHandle()
        {
            Transform handle = _gameObject.transform.Find("LeverRig/Exit/Handle");
            EventTrigger trigger = _gameObject
                .transform.Find("UI/Canvas/Viewport/MainMenuControls/ExitButton")
                .GetComponent<EventTrigger>();
            PointerEventData pointer = new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
            };
            Quaternion rest = handle.localRotation;

            trigger.OnPointerDown(pointer);
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(Quaternion.Angle(rest, handle.localRotation), Is.EqualTo(79f).Within(0.1f));

            trigger.OnPointerUp(pointer);
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(Quaternion.Angle(rest, handle.localRotation), Is.LessThan(0.1f));
        }

        [UnityTest]
        public IEnumerator CockpitLights_InitializedMenu_AdvancesPanelLighting()
        {
            RawImage strip = _gameObject
                .transform.Find("UI/Canvas/Viewport/CockpitLights/Port outer strip")
                .GetComponent<RawImage>();
            float initial = strip.uvRect.y;

            yield return new WaitForSecondsRealtime(0.3f);

            Assert.AreNotEqual(initial, strip.uvRect.y);
        }

        [Test]
        public void MultiplayerRequested_ChangedAgreement_RequiresAcceptanceAgain()
        {
            _settings.AcceptAgreement(
                new PlayerAgreement(
                    _documents.Agreement.Text + "\nEarlier agreement",
                    _documents.Agreement.PrivacyNotice
                )
            );
            _settings.Load();

            _multiplayer.onClick.Invoke();

            Assert.IsTrue(_documents.IsVisible);
            Assert.IsEmpty(_view.OptionsWindowManager.Windows);
            Assert.IsFalse(_documents.Agreement.IsAccepted(_settings.Settings));
        }

        [UnityTest]
        public IEnumerator MultiplayerClosed_SameFrameConnectionChange_DoesNotRenderClosedBrowser()
        {
            _settings.AcceptAgreement(_documents.Agreement);
            _multiplayer.onClick.Invoke();
            AssertMultiplayerOpen();

            MainMenuController controller =
                _gameObject.GetComponentInChildren<MainMenuController>();
            if (
                _view.OptionsWindowManager.Windows.Any(window =>
                    window.GetComponentInChildren<ConfirmationDialogView>(true) != null
                )
            )
                Assert.IsTrue(controller.TryCancel());
            Assert.IsTrue(controller.TryCancel());
            Assert.DoesNotThrow(MultiplayerCoordinator.Instance.Disconnect);
            yield return null;

            Assert.IsEmpty(_view.OptionsWindowManager.Windows);
        }

        [Test]
        public void MultiplayerRequested_ChangedPrivacyNotice_RequiresAcceptanceAgain()
        {
            _settings.AcceptAgreement(
                new PlayerAgreement(
                    _documents.Agreement.Text,
                    _documents.Agreement.PrivacyNotice + "\nEarlier privacy notice"
                )
            );
            _settings.Load();

            _multiplayer.onClick.Invoke();

            Assert.IsTrue(_documents.IsVisible);
            Assert.IsEmpty(_view.OptionsWindowManager.Windows);
            Assert.IsFalse(_documents.Agreement.IsAccepted(_settings.Settings));
        }

        [Test]
        public void MultiplayerAccepted_BothDocumentsAccepted_PersistsBeforeOpening()
        {
            _multiplayer.onClick.Invoke();

            _accept.onClick.Invoke();

            Assert.IsTrue(_documents.IsVisible);
            Assert.IsEmpty(_view.OptionsWindowManager.Windows);
            Assert.IsFalse(_documents.Agreement.IsAccepted(_settings.Settings));

            _accept.onClick.Invoke();

            Assert.IsFalse(_documents.IsVisible);
            AssertMultiplayerOpen();
            AssertAcceptanceSaved();
        }

        [UnityTest]
        public IEnumerator MultiplayerAccepted_NewApplicationInstance_OpensWithoutPrompt()
        {
            _multiplayer.onClick.Invoke();
            _accept.onClick.Invoke();
            _accept.onClick.Invoke();
            _settings.Save();
            Object.Destroy(_gameObject);
            DestroyBootstrap();
            Object.Destroy(MultiplayerCoordinator.Instance.gameObject);
            yield return null;

            yield return StartMenu();
            _multiplayer.onClick.Invoke();

            Assert.IsFalse(_documents.IsVisible);
            AssertMultiplayerOpen();
            AssertAcceptanceSaved();
        }

        [Test]
        public void MultiplayerAccepted_PersistenceFailure_KeepsClosedUntilSuccessfulRetry()
        {
            _multiplayer.onClick.Invoke();
            string path = _settings.GetSettingsFilePath();
            File.Delete(path);
            Directory.CreateDirectory(path);
            _blockedSettingsPath = path;

            _accept.onClick.Invoke();
            LogAssert.Expect(LogType.Error, new Regex("IOException|UnauthorizedAccessException"));
            _accept.onClick.Invoke();

            Assert.IsTrue(_documents.IsVisible);
            Assert.IsEmpty(_view.OptionsWindowManager.Windows);
            Assert.IsFalse(_documents.Agreement.IsAccepted(_settings.Settings));
            Assert.AreEqual(
                "Your acceptance could not be saved. Please try again.",
                _documents
                    .transform.Find("DocumentPanel/Console/Status")
                    .GetComponent<TMP_Text>()
                    .text
            );

            Directory.Delete(path);
            _blockedSettingsPath = null;
            _accept.onClick.Invoke();

            Assert.IsFalse(_documents.IsVisible);
            AssertMultiplayerOpen();
            AssertAcceptanceSaved();
        }

        /// <summary>
        /// Checks that a fresh skip finishes the flight once and leaves the screen black.
        /// </summary>
        /// <param name="elapsed">Flight time before the skip.</param>
        /// <param name="expectedJumps">Number of jumps expected before the skip.</param>
        /// <returns>The selection and skip sequence across two frames.</returns>
        private IEnumerator CheckDepartureSkip(float elapsed, int expectedJumps)
        {
            MainMenuDeparture departure = _gameObject.GetComponentInChildren<MainMenuDeparture>();
            int jumps = 0;
            departure.JumpStarted += () => jumps++;
            string factionId = TestContent.Pack.Scenario.PlayableFactionIDs[0];
            _view.GetFactionButton(factionId).GetComponent<Button>().onClick.Invoke();
            yield return null;

            Assert.IsFalse(departure.Advance(elapsed));
            Assert.IsTrue(departure.Advance(0f, skipRequested: true));
            Assert.IsFalse(departure.Advance(0f, skipRequested: true));
            Assert.IsFalse(departure.Advance(5f));
            Assert.AreEqual(expectedJumps, jumps);
            RawImage fade = _gameObject
                .transform.Find("UI/Canvas/DepartureFade")
                .GetComponent<RawImage>();
            Assert.AreEqual(Color.black, fade.color);
        }

        /// <summary>
        /// Starts a custom campaign through the menu's settings window.
        /// </summary>
        /// <param name="pack">The chosen content.</param>
        /// <param name="summary">The custom campaign settings.</param>
        private void ApplyCustomGame(ContentPack pack, GameSummary summary)
        {
            _gameObject
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "NewGameSettingsButton")
                .onClick.Invoke();
            NewGameSettingsView window = _gameObject.GetComponentInChildren<NewGameSettingsView>();
            window.Initialize(pack, summary);
            window.transform.Find("ContentRoot/Apply").GetComponent<Button>().onClick.Invoke();
        }

        /// <summary>
        /// Starts a fresh runtime and the authored menu using the current saved settings.
        /// </summary>
        /// <returns>The menu initialization sequence.</returns>
        private IEnumerator StartMenu()
        {
            AppBootstrap.EnsureExists(TestContent.Pack);
            _gameObject = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Prefabs/UI/MainMenu/MainMenuRoot.prefab"
                )
            );
            foreach (Camera camera in _gameObject.GetComponentsInChildren<Camera>(true))
                camera.enabled = false;
            _view = _gameObject.GetComponentInChildren<MainMenuView>(true);
            _documents = _gameObject.GetComponentInChildren<LegalDocumentsView>(true);
            _settings = AppBootstrap.Instance.GetUserSettingsManager();
            _multiplayer = _gameObject
                .GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "MultiplayerButton");
            _accept = _documents
                .transform.Find("DocumentPanel/Console/AcceptButton")
                .GetComponent<Button>();
            Canvas canvas = _gameObject.transform.Find("UI/Canvas").GetComponent<Canvas>();
            float deadline = Time.realtimeSinceStartup + 30f;
            while (!canvas.enabled && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.IsTrue(canvas.enabled, "The main-menu controller did not finish starting.");
            Assert.IsFalse(_documents.IsVisible);
        }

        /// <summary>
        /// Stops pending menu music before Unity disables the bootstrap's audio sources.
        /// </summary>
        private static void DestroyBootstrap()
        {
            AudioManager.Instance?.StopMusic();
            if (AppBootstrap.Instance != null)
                Object.Destroy(AppBootstrap.Instance.gameObject);
        }

        /// <summary>
        /// Checks that the controller created the actual multiplayer window.
        /// </summary>
        private void AssertMultiplayerOpen()
        {
            Assert.IsNotNull(GetMultiplayerOverlay());
        }

        /// <summary>
        /// Returns the multiplayer overlay hosted by the menu's current window stack.
        /// </summary>
        /// <returns>The open multiplayer overlay.</returns>
        private MultiplayerMenuOverlay GetMultiplayerOverlay()
        {
            return _view
                .OptionsWindowManager.Windows.Select(window =>
                    window.GetComponentInChildren<MultiplayerMenuOverlay>(true)
                )
                .Single(overlay => overlay != null);
        }

        /// <summary>
        /// Reads the persisted user preferences independently of the live settings instance.
        /// </summary>
        private void AssertAcceptanceSaved()
        {
            global::UserSettings saved = JsonUtility.FromJson<global::UserSettings>(
                File.ReadAllText(_settings.GetSettingsFilePath())
            );
            Assert.AreEqual(_documents.Agreement.Version, saved.AcceptedAgreementVersion);
        }
    }
}
