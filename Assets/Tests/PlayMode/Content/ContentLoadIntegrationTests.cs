using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.GameEvents;
using Rebellion.Gameplay;
using Rebellion.Generation;
using Rebellion.Multiplayer;
using Rebellion.Util.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.Video;
using Action = global::System.Action;
using Array = global::System.Array;
using Convert = global::System.Convert;
using PlayerRequestOutcome = global::Rebellion.Game.PlayerRequests.PlayerRequestOutcome;
using SetSpeedRequest = global::Rebellion.Game.PlayerRequests.SetSpeedRequest;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentLoadIntegrationTests
    {
        private const string _settingsBackupKey = "ContentLoadIntegrationTests.SettingsBackup";

        /// <summary>
        /// Preserves preferences and resets launch state before creating application services.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            string settingsPath = Path.Combine(UserDataPaths.Root, "user-settings.json");
            SessionState.SetString(
                _settingsBackupKey,
                File.Exists(settingsPath)
                    ? Convert.ToBase64String(
                        Encoding.UTF8.GetBytes(AtomicTextFile.ReadAllText(settingsPath))
                    )
                    : "-"
            );
            GameLaunchContext.Reset(TestContent.Pack);
        }

        /// <summary>
        /// Releases application services before leaving play mode to avoid a shutdown settings save.
        /// </summary>
        /// <returns>The cleanup sequence.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (!Application.isPlaying)
                yield break;

            foreach (
                LoadingScreenController loading in Object.FindObjectsByType<LoadingScreenController>(
                    FindObjectsInactive.Include
                )
            )
                Object.Destroy(loading.gameObject);
            foreach (string sceneName in new[] { "StrategyView", "MainMenu" })
            {
                Scene scene = SceneManager.GetSceneByName(sceneName);
                if (scene.IsValid() && scene.isLoaded)
                {
                    if (SceneManager.GetActiveScene() == scene)
                    {
                        Scene cleanup = SceneManager.GetSceneByName("ContentLoadTestCleanup");
                        if (!cleanup.IsValid())
                            cleanup = SceneManager.CreateScene("ContentLoadTestCleanup");
                        SceneManager.SetActiveScene(cleanup);
                    }
                    yield return SceneManager.UnloadSceneAsync(scene);
                }
            }
            DestroyApplication();
            if (MultiplayerCoordinator.Instance != null)
                Object.Destroy(MultiplayerCoordinator.Instance.gameObject);
            yield return null;
            string settingsPath = Path.Combine(UserDataPaths.Root, "user-settings.json");
            string settingsBackup = SessionState.GetString(_settingsBackupKey, "-");
            if (settingsBackup == "-")
                File.Delete(settingsPath);
            else
                AtomicTextFile.WriteAllText(
                    settingsPath,
                    Encoding.UTF8.GetString(Convert.FromBase64String(settingsBackup))
                );
            SessionState.EraseString(_settingsBackupKey);
        }

        [UnityTest]
        public IEnumerator InstantiateAsync_AfterPreloadSceneUnloads_ReusesCachedModel()
        {
            const string address = "Application/MainMenu/Models/medallion_rebel";
            ContentModelCache models = AppBootstrap.EnsureExists().GetContentModelCache();
            Scene destination = SceneManager.GetActiveScene();
            Scene source = SceneManager.CreateScene(
                nameof(InstantiateAsync_AfterPreloadSceneUnloads_ReusesCachedModel)
            );
            GameObject parent = new("Model cache test");
            try
            {
                SceneManager.SetActiveScene(source);
                Task preload = models.PreloadAsync(new[] { address });
                yield return new WaitUntil(() => preload.IsCompleted);
                preload.GetAwaiter().GetResult();

                SceneManager.SetActiveScene(destination);
                yield return SceneManager.UnloadSceneAsync(source);

                Task<ContentModelInstance> create = models.InstantiateAsync(
                    address,
                    parent.transform,
                    default
                );
                yield return new WaitUntil(() => create.IsCompleted);
                using ContentModelInstance model = create.GetAwaiter().GetResult();
                Assert.That(model.ModelRoot.GetComponentInChildren<MeshRenderer>(), Is.Not.Null);
                Assert.That(model.ModelRoot.gameObject.scene, Is.EqualTo(destination));
            }
            finally
            {
                Object.Destroy(parent);
                if (source.IsValid() && source.isLoaded)
                {
                    SceneManager.SetActiveScene(destination);
                    SceneManager.UnloadSceneAsync(source);
                }
            }
        }

        [UnityTest]
        public IEnumerator EnsureExists_PreparedContent_RetainsExactPackAcrossReplacementAndRecovery()
        {
            AppBootstrap previous = AppBootstrap.EnsureExists();
            ContentPack previousPack = previous.GetContentPack();
            ContentLoadOperation operation = previous.CreateContentLoadOperation();
            Task preparation = operation.PrepareContentReloadAsync(
                previousPack.Definition.ID,
                previous.GetUserSettingsManager().Settings.Content.DisabledModIDs
            );
            while (!preparation.IsCompleted)
                yield return null;
            preparation.GetAwaiter().GetResult();
            ContentPack candidate = operation.Pack;
            Assert.AreNotSame(previousPack, candidate);

            DestroyApplication();
            yield return null;
            AppBootstrap replacement = AppBootstrap.EnsureExists(candidate);

            Assert.AreSame(candidate, replacement.GetContentPack());
            Assert.AreEqual(candidate.Definition.ID, GameLaunchContext.Summary.PackID);
            Assert.IsTrue(operation.BeginRecovery());

            DestroyApplication();
            yield return null;
            AppBootstrap restored = AppBootstrap.EnsureExists(operation.Pack);
            operation.Complete(restored.GetContentPack(), restored.GetUserSettingsManager());

            Assert.AreSame(previousPack, restored.GetContentPack());
            Assert.IsFalse(GameLaunchContext.IsLoadGame);
            Assert.IsNull(GameLaunchContext.SaveFileName);
            Assert.IsFalse(operation.BeginRecovery());
        }

        [UnityTest]
        public IEnumerator LoadSave_ReorderedStackWithArchivedRelease_RestoresMenuContentOnReturn()
        {
            SceneManager.sceneLoaded += DisableSceneRendering;
            string saveName = "mod-order-" + System.Guid.NewGuid().ToString("N");
            string firstMod = saveName + "-z";
            string lastMod = saveName + "-a";
            string[] savedOrder = { firstMod, lastMod };
            string[] fixtureFolders = null;
            try
            {
                AppBootstrap previous = AppBootstrap.EnsureExists();
                ContentPack original = previous.GetContentPack();
                string mods = ContentFileResolver.ResolveModsRootPath(original.ContentRootPath);
                string firstFolder = Path.Combine(mods, firstMod);
                string lastFolder = Path.Combine(mods, lastMod);
                string archivedFolder = Path.Combine(mods, ".versions", lastMod + "-1.0.0");
                fixtureFolders = new[] { firstFolder, lastFolder, archivedFolder };
                WriteSaveFixtureMod(firstFolder, original.Definition, firstMod, "1.0.0");
                WriteSaveFixtureMod(lastFolder, original.Definition, lastMod, "1.0.0");
                ContentPack saved = ContentPackLoader.OpenDefaultScenario(
                    original.ContentRootPath,
                    original.Definition.ID,
                    System.Array.Empty<string>(),
                    preferredModOrder: savedOrder
                );
                GameSummary summary = GameLaunchContext.CreateDefaultSummary(saved);
                summary.GalaxySize = GameSize.Small;
                SaveGameManager.Instance.SaveGameData(
                    new GameBuilder(summary, saved.GameData).Build(),
                    saveName
                );
                Directory.CreateDirectory(Path.GetDirectoryName(archivedFolder));
                Directory.Move(lastFolder, archivedFolder);
                WriteSaveFixtureMod(lastFolder, original.Definition, lastMod, "2.0.0");

                Assert.IsTrue(previous.LoadSave(saveName));
                LoadingScreenController loading =
                    Object.FindAnyObjectByType<LoadingScreenController>();
                DisableRendering(loading.gameObject);
                float deadline = Time.realtimeSinceStartup + 90f;
                Button continueButton = null;
                while (Time.realtimeSinceStartup < deadline)
                {
                    continueButton = loading
                        .GetComponentsInChildren<Button>()
                        .FirstOrDefault(button =>
                            button.name == "ContinueButton" && button.interactable
                        );
                    if (continueButton != null)
                        break;
                    yield return null;
                }

                Assert.IsNotNull(continueButton, "The campaign did not finish loading.");
                ContentFileResolver restored = AppBootstrap.Instance.GetContentPack().FileResolver;
                CollectionAssert.AreEqual(savedOrder, restored.Mods.Select(mod => mod.ID));
                Assert.That(
                    File.ReadAllText(restored.ResolveFile("Pack/release-check.txt")),
                    Is.EqualTo(lastMod + "@1.0.0")
                );
                continueButton.onClick.Invoke();
                while (
                    LoadingScreenController.IsLoadInProgress && Time.realtimeSinceStartup < deadline
                )
                    yield return null;

                AppBootstrap current = AppBootstrap.Instance;
                current.GetGameSessionManager().EndGame();
                Assert.IsTrue(current.LoadScene("MainMenu"));
                LoadingScreenController menuLoading =
                    Object.FindAnyObjectByType<LoadingScreenController>();
                DisableRendering(menuLoading.gameObject);
                deadline = Time.realtimeSinceStartup + 90f;
                while (
                    (
                        SceneManager.GetActiveScene().name != "MainMenu"
                        || LoadingScreenController.IsLoadInProgress
                    )
                    && Time.realtimeSinceStartup < deadline
                )
                    yield return null;

                Assert.AreEqual("MainMenu", SceneManager.GetActiveScene().name);
                Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
                Assert.AreSame(original, AppBootstrap.Instance.GetContentPack());
            }
            finally
            {
                SceneManager.sceneLoaded -= DisableSceneRendering;
                SaveGameManager.Instance.DeleteSave(saveName);
                foreach (string path in fixtureFolders ?? System.Array.Empty<string>())
                    if (Directory.Exists(path))
                        Directory.Delete(path, true);
            }
        }

        [UnityTest]
        public IEnumerator GetMultiplayerCoordinator_ContentReplacement_RetainsMultiplayerService()
        {
            AppBootstrap previous = AppBootstrap.EnsureExists();
            MultiplayerCoordinator multiplayer = previous.GetMultiplayerCoordinator();
            ContentPack pack = previous.GetContentPack();
            Assert.AreNotSame(previous.gameObject, multiplayer.gameObject);

            DestroyApplication();
            yield return null;

            AppBootstrap replacement = AppBootstrap.EnsureExists(pack);

            Assert.IsNotNull(multiplayer);
            Assert.AreSame(multiplayer, MultiplayerCoordinator.Instance);
            Assert.AreSame(multiplayer, replacement.GetMultiplayerCoordinator());
        }

        [UnityTest]
        public IEnumerator OnDestroy_ActiveSession_ReleasesSessionAndRejectsStaleRequests()
        {
            AppBootstrap bootstrap = AppBootstrap.EnsureExists();
            ContentPack pack = bootstrap.GetContentPack();
            GameSummary summary = GameLaunchContext.CreateDefaultSummary(pack);
            summary.GalaxySize = GameSize.Small;
            GameRoot game = new GameBuilder(summary, pack.GameData).Build();
            GameSessionManager manager = bootstrap.GetGameSessionManager();
            manager.StartGame(game);
            var requests = manager.PlayerRequests;

            DestroyApplication();
            yield return null;

            Assert.IsFalse(manager.HasActiveGame);
            Task<PlayerRequestOutcome> request = requests.ExecuteAsync(
                new SetSpeedRequest { Speed = TickSpeed.Fast }
            );
            while (!request.IsCompleted)
                yield return null;
            Assert.IsFalse(request.GetAwaiter().GetResult().Accepted);
        }

        [UnityTest]
        public IEnumerator StartCustomGame_ReplacedContent_PreparesStrategyBeforePlayingIntro()
        {
            SceneManager.sceneLoaded += DisableSceneRendering;
            try
            {
                AppBootstrap previous = AppBootstrap.EnsureExists();
                ContentPack active = previous.GetContentPack();
                ContentPack selected = ContentPackLoader.OpenExact(
                    active.ContentRootPath,
                    active.Definition.ID,
                    active.Scenario.ID,
                    previous.GetUserSettingsManager().Settings.Content.DisabledModIDs
                );
                GameSummary summary = GameLaunchContext.CreateDefaultSummary(selected);
                summary.GalaxySize = GameSize.Small;
                summary.Difficulty = GameDifficulty.Hard;
                summary.CustomSettings = new CustomGameSettings
                {
                    GenerationConfig = selected.GameData.GenerationConfig.CreateCopy(),
                };
                summary.CustomSettings.GenerationConfig.DisabledEventCategories =
                    new List<GameEventCategory> { GameEventCategory.Story };

                LoadingScreenController.StartCustomGame(previous, selected, summary);

                LoadingScreenController loading =
                    Object.FindAnyObjectByType<LoadingScreenController>();
                DisableRendering(loading.gameObject);
                Button continueButton = loading
                    .GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "ContinueButton");
                float deadline = Time.realtimeSinceStartup + 60f;
                while (
                    !continueButton.gameObject.activeInHierarchy
                    && Time.realtimeSinceStartup < deadline
                )
                    yield return null;

                Assert.IsTrue(
                    continueButton.gameObject.activeInHierarchy,
                    "The custom game never became ready."
                );
                Assert.AreSame(selected, AppBootstrap.Instance.GetContentPack());
                Assert.IsTrue(AppBootstrap.Instance.GetGameSessionManager().HasActiveGame);
                GameRoot game = AppBootstrap
                    .Instance.GetGameSessionManager()
                    .GetActiveGameSession()
                    .Game;
                Assert.AreEqual(GameDifficulty.Hard, game.Summary.Difficulty);
                Assert.IsFalse(
                    game.GetEventPool()
                        .Any(gameEvent => gameEvent.Category == GameEventCategory.Story)
                );
                Assert.IsTrue(
                    game.GetEventPool()
                        .Any(gameEvent => gameEvent.Category == GameEventCategory.Disaster)
                );
                Assert.IsNull(
                    Object.FindAnyObjectByType<CutscenePlayer>(),
                    "The intro must wait until Continue releases the loading overlay."
                );
            }
            finally
            {
                SceneManager.sceneLoaded -= DisableSceneRendering;
            }
        }

        [UnityTest]
        public IEnumerator StartCustomGame_MainMenuSceneLoaded_UnloadsPlanetPresentation()
        {
            SceneManager.sceneLoaded += DisableSceneRendering;
            try
            {
                AppBootstrap bootstrap = AppBootstrap.EnsureExists();
                Assert.IsTrue(bootstrap.LoadScene("MainMenu"));
                float deadline = Time.realtimeSinceStartup + 60f;
                MainMenuView menu = null;
                while (menu == null && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    menu = Object.FindAnyObjectByType<MainMenuView>();
                }
                Assert.IsNotNull(menu, "The main menu never loaded.");
                Canvas menuCanvas = menu.transform.root.GetComponentInChildren<Canvas>(true);
                while (!menuCanvas.enabled && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.IsTrue(menuCanvas.enabled, "The main menu never became interactive.");
                Assert.IsFalse(
                    menu.transform.root.GetComponentsInChildren<Camera>(true)
                        .Any(camera => camera.enabled),
                    "Menu initialization re-enabled rendering disabled by the scene owner."
                );
                GameObject planetRig = menu.transform.root.Find("PlanetRig").gameObject;
                Assert.IsTrue(planetRig.activeInHierarchy);

                ContentPack pack = bootstrap.GetContentPack();
                GameSummary summary = GameLaunchContext.CreateDefaultSummary(pack);
                summary.GalaxySize = GameSize.Small;
                LoadingScreenController.StartCustomGame(bootstrap, pack, summary);
                LoadingScreenController loading =
                    Object.FindAnyObjectByType<LoadingScreenController>();
                DisableRendering(loading.gameObject);
                Button continueButton = loading
                    .GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "ContinueButton");
                deadline = Time.realtimeSinceStartup + 60f;
                while (
                    !continueButton.gameObject.activeInHierarchy
                    && Time.realtimeSinceStartup < deadline
                )
                    yield return null;

                Assert.IsTrue(
                    continueButton.gameObject.activeInHierarchy,
                    "The game never became ready."
                );
                Assert.IsFalse(SceneManager.GetSceneByName("MainMenu").isLoaded);
                Assert.IsTrue(
                    planetRig == null,
                    "The main-menu planet rig survived the scene transition."
                );
                Assert.That(
                    Object.FindObjectsByType<LoadingScreenView>(FindObjectsInactive.Include),
                    Has.Length.EqualTo(1)
                );
            }
            finally
            {
                SceneManager.sceneLoaded -= DisableSceneRendering;
            }
        }

        [UnityTest]
        public IEnumerator EnsureExists_ReconstructedApplication_CreatesCutscenePlayersAtEveryStage()
        {
            AppBootstrap previous = AppBootstrap.EnsureExists();
            ContentPack previousPack = previous.GetContentPack();
            AssertCutscenePlayback(previous);

            ContentLoadOperation operation = previous.CreateContentLoadOperation();
            Task preparation = operation.PrepareContentReloadAsync(
                previousPack.Definition.ID,
                previous.GetUserSettingsManager().Settings.Content.DisabledModIDs
            );
            while (!preparation.IsCompleted)
                yield return null;
            preparation.GetAwaiter().GetResult();

            DestroyApplication();
            yield return null;
            AppBootstrap replacement = AppBootstrap.EnsureExists(operation.Pack);
            AssertCutscenePlayback(replacement);

            Assert.IsTrue(operation.BeginRecovery());
            DestroyApplication();
            yield return null;
            AppBootstrap restored = AppBootstrap.EnsureExists(operation.Pack);
            AssertCutscenePlayback(restored);
        }

        [UnityTest]
        public IEnumerator RecoverInterruptedMultiplayerLoad_CommittedReady_ReturnsToMenuWithCurrentContent()
        {
            yield return RecoverCommittedMultiplayerLoad(false);
        }

        [UnityTest]
        public IEnumerator RecoverInterruptedMultiplayerLoad_ContinueDismissed_ReturnsToMenuWithCurrentContent()
        {
            yield return RecoverCommittedMultiplayerLoad(true);
        }

        /// <summary>
        /// Interrupts initial multiplayer reconstruction at its actual application-destruction boundary.
        /// </summary>
        /// <returns>The recovery sequence verifying one service replacement and one menu navigation.</returns>
        [UnityTest]
        public IEnumerator RecoverInterruptedMultiplayerLoad_ReconstructingInitialLaunch_ReturnsToMenuOnce()
        {
            int menuLoads = 0;
            int strategyLoads = 0;
            bool recoveryAccepted = false;
            bool recoveryAcknowledged = false;
            BootstrapDestructionObserver observer = null;
            Action requestRecovery = () =>
                recoveryAccepted = AppBootstrap.RecoverInterruptedMultiplayerLoad();
            List<AppBootstrap> replacements = new();
            UnityAction<Scene, LoadSceneMode> observeScene = (scene, mode) =>
            {
                DisableSceneRendering(scene, mode);
                if (scene.name == "MainMenu")
                    menuLoads++;
                if (scene.name == "StrategyView")
                    strategyLoads++;
            };
            SceneManager.sceneLoaded += observeScene;
            try
            {
                AppBootstrap previous = AppBootstrap.EnsureExists();
                ContentPack previousPack = previous.GetContentPack();
                ContentPack selected = ContentPackLoader.OpenExact(
                    previousPack.ContentRootPath,
                    previousPack.Definition.ID,
                    previousPack.Scenario.ID,
                    previous.GetUserSettingsManager().Settings.Content.DisabledModIDs
                );
                GameSummary summary = GameLaunchContext.CreateDefaultSummary(selected);
                summary.GalaxySize = GameSize.Small;
                string hostFactionID = selected.Scenario.DefaultPlayerFactionID;
                string guestFactionID = selected.Scenario.PlayableFactionIDs.First(id =>
                    id != hostFactionID
                );
                observer = previous.gameObject.AddComponent<BootstrapDestructionObserver>();
                observer.Destroyed += requestRecovery;

                LoadingScreenController.StartMultiplayer(
                    previous,
                    selected,
                    new MultiplayerLaunchConfiguration(
                        summary,
                        hostFactionID,
                        hostFactionID,
                        guestFactionID
                    )
                );
                LoadingScreenController loading =
                    Object.FindAnyObjectByType<LoadingScreenController>();
                DisableRendering(loading.gameObject);

                float deadline = Time.realtimeSinceStartup + 60f;
                while (
                    (
                        !recoveryAccepted
                        || SceneManager.GetActiveScene().name != "MainMenu"
                        || LoadingScreenController.IsLoadInProgress
                    )
                    && Time.realtimeSinceStartup < deadline
                )
                {
                    AppBootstrap current = AppBootstrap.Instance;
                    if (
                        current != null
                        && !ReferenceEquals(current, previous)
                        && !replacements.Any(item => ReferenceEquals(item, current))
                    )
                        replacements.Add(current);
                    if (recoveryAccepted && !recoveryAcknowledged)
                        recoveryAcknowledged = TryAcknowledgeRecoveryPrompt();
                    yield return null;
                }

                Assert.IsTrue(
                    recoveryAccepted,
                    "Reconstruction never reached its destruction boundary."
                );
                Assert.IsTrue(recoveryAcknowledged, "The recovery prompt never became available.");
                Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
                Assert.AreEqual("MainMenu", SceneManager.GetActiveScene().name);
                Assert.AreEqual(1, replacements.Count);
                Assert.AreEqual(1, menuLoads);
                Assert.AreEqual(0, strategyLoads);
                Assert.AreSame(previousPack, AppBootstrap.Instance.GetContentPack());
                Assert.IsFalse(AppBootstrap.Instance.GetGameSessionManager().HasActiveGame);
                Assert.IsFalse(GameLaunchContext.IsMultiplayer);
                Assert.IsFalse(GameLaunchContext.IsLoadGame);
                Assert.IsNull(GameLaunchContext.LocalPlayerFactionID);
                Assert.IsNull(GameLaunchContext.SaveFileName);
            }
            finally
            {
                if (observer != null)
                    observer.Destroyed -= requestRecovery;
                SceneManager.sceneLoaded -= observeScene;
            }
        }

        /// <summary>
        /// Interrupts an accepted Continue fade before its deferred gameplay activation can execute.
        /// </summary>
        /// <returns>The recovery sequence verifying obsolete activation callbacks remain invalid.</returns>
        [UnityTest]
        public IEnumerator RecoverInterruptedMultiplayerLoad_ContinueFading_DiscardsActivationCallback()
        {
            yield return RecoverCommittedMultiplayerLoad(true, true);
        }

        [UnityTest]
        public IEnumerator ActivatePresentationAsync_ApplicationDestroyedDuringActivation_CancelsPendingInitialization()
        {
            yield return AssertActivationCanceled(destroyApplication: true);
        }

        [UnityTest]
        public IEnumerator ActivatePresentationAsync_SceneDestroyedDuringActivation_CancelsPendingInitialization()
        {
            yield return AssertActivationCanceled(destroyApplication: false);
        }

        [UnityTest]
        public IEnumerator PreloadAsync_ApplicationDestroyedDuringAudioLoad_CancelsPendingPreload()
        {
            AppBootstrap bootstrap = AppBootstrap.EnsureExists();
            ContentAssets assets = bootstrap.GetContentAssets();
            using CancellationTokenSource cancellation =
                CancellationTokenSource.CreateLinkedTokenSource(bootstrap.destroyCancellationToken);
            ContentPreloadManifest manifest = new ContentPreloadManifest
            {
                TexturesPerFrame = 1,
                Audio = { "Application/Audio/pending" },
            };
            Task preload = assets.PreloadAsync(manifest, cancellation.Token);

            Assert.IsFalse(preload.IsCompleted);
            Object.DestroyImmediate(bootstrap.gameObject);
            float deadline = Time.realtimeSinceStartup + 5f;
            while (!preload.IsCompleted && Time.realtimeSinceStartup < deadline)
                yield return null;

            Assert.IsTrue(preload.IsCanceled, preload.Exception?.ToString());
        }

        /// <summary>
        /// Creates a legacy mod with a marker that identifies the release providing the file.
        /// </summary>
        /// <param name="folder">The fixture mod folder.</param>
        /// <param name="baseline">The game pack the mod targets.</param>
        /// <param name="id">The mod's saved identity.</param>
        /// <param name="version">The installed release.</param>
        private static void WriteSaveFixtureMod(
            string folder,
            ContentPackDefinition baseline,
            string id,
            string version
        )
        {
            string pack = Path.Combine(folder, "Content", "Pack");
            Directory.CreateDirectory(pack);
            File.WriteAllText(
                Path.Combine(folder, "mod.xml"),
                $"<ContentModDefinition><ID>{id}</ID><Version>{version}</Version>"
                    + $"<DisplayName>{id}</DisplayName><BasePackID>{baseline.ID}</BasePackID>"
                    + $"<BasePackVersion>{baseline.Version}</BasePackVersion></ContentModDefinition>"
            );
            File.WriteAllText(Path.Combine(pack, "release-check.txt"), id + "@" + version);
        }

        /// <summary>
        /// Exercises committed-load interruption through the actual ready view and application scene router.
        /// </summary>
        /// <param name="dismissContinue">Whether the local player has already dismissed the loading view.</param>
        /// <param name="interruptDuringFade">Whether recovery supersedes the accepted Continue before its exit fade finishes.</param>
        /// <returns>The real scene-transition verification sequence.</returns>
        private static IEnumerator RecoverCommittedMultiplayerLoad(
            bool dismissContinue,
            bool interruptDuringFade = false
        )
        {
            SceneManager.sceneLoaded += DisableSceneRendering;
            List<(FactionTheme Theme, string IntroPath)> introPaths = new();
            try
            {
                AppBootstrap previous = AppBootstrap.EnsureExists();
                ContentPack active = previous.GetContentPack();
                ContentPack selected = ContentPackLoader.OpenExact(
                    active.ContentRootPath,
                    active.Definition.ID,
                    active.Scenario.ID,
                    previous.GetUserSettingsManager().Settings.Content.DisabledModIDs
                );
                foreach (FactionTheme theme in selected.GameData.FactionThemes)
                {
                    introPaths.Add((theme, theme.IntroCutscenePath));
                    theme.IntroCutscenePath = null;
                }
                GameSummary summary = GameLaunchContext.CreateDefaultSummary(selected);
                summary.GalaxySize = GameSize.Small;
                LoadingScreenController.StartCustomGame(previous, selected, summary);
                LoadingScreenController loading =
                    Object.FindAnyObjectByType<LoadingScreenController>();
                DisableRendering(loading.gameObject);
                Button continueButton = loading
                    .GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "ContinueButton");
                float deadline = Time.realtimeSinceStartup + 60f;
                while (
                    !continueButton.gameObject.activeInHierarchy
                    && Time.realtimeSinceStartup < deadline
                )
                    yield return null;
                Assert.IsTrue(
                    continueButton.gameObject.activeInHierarchy,
                    "The replacement strategy never became ready."
                );
                AppBootstrap current = AppBootstrap.Instance;
                GameSessionManager runtime = current.GetGameSessionManager();
                Assert.IsTrue(runtime.HasActiveGame);
                runtime.GetActiveGameManager().ApplyGameSpeed(TickSpeed.Paused);
                int activationCallbacks = 0;
                int continueCallbacks = 0;
                Assert.IsTrue(
                    LoadingScreenController.CompletePendingLoad(
                        current,
                        () => activationCallbacks++,
                        continueAccepted: () => continueCallbacks++
                    )
                );
                if (dismissContinue)
                {
                    continueButton.onClick.Invoke();
                    if (interruptDuringFade)
                        Assert.IsTrue(LoadingScreenController.IsLoadInProgress);
                    else
                    {
                        deadline = Time.realtimeSinceStartup + 15f;
                        while (
                            LoadingScreenController.IsLoadInProgress
                            && Time.realtimeSinceStartup < deadline
                        )
                            yield return null;
                        Assert.IsFalse(
                            LoadingScreenController.IsLoadInProgress,
                            "Continue never released the loading presentation."
                        );
                    }
                }
                string packID = current.GetUserSettingsManager().Settings.Content.ActivePackID;
                string scenarioID = current
                    .GetUserSettingsManager()
                    .Settings.Content.ActiveScenarioID;
                string[] disabledMods = current
                    .GetUserSettingsManager()
                    .Settings.Content.DisabledModIDs.ToArray();
                string hostFactionID = selected.Scenario.DefaultPlayerFactionID;
                string guestFactionID = selected.Scenario.PlayableFactionIDs.First(id =>
                    id != hostFactionID
                );
                GameLaunchContext.PrepareMultiplayer(
                    new MultiplayerLaunchConfiguration(
                        summary,
                        hostFactionID,
                        hostFactionID,
                        guestFactionID
                    )
                );

                Assert.IsTrue(AppBootstrap.RecoverInterruptedMultiplayerLoad());

                Assert.IsFalse(runtime.HasActiveGame);
                Assert.IsFalse(GameLaunchContext.IsMultiplayer);
                Assert.IsFalse(GameLaunchContext.IsLoadGame);
                Assert.IsNull(GameLaunchContext.LocalPlayerFactionID);
                Assert.IsNull(GameLaunchContext.SaveFileName);
                bool recoveryAcknowledged = false;
                deadline = Time.realtimeSinceStartup + 60f;
                while (
                    (
                        SceneManager.GetActiveScene().name != "MainMenu"
                        || LoadingScreenController.IsLoadInProgress
                    )
                    && Time.realtimeSinceStartup < deadline
                )
                {
                    if (!recoveryAcknowledged)
                        recoveryAcknowledged = TryAcknowledgeRecoveryPrompt();
                    yield return null;
                }
                Assert.IsTrue(recoveryAcknowledged, "The recovery prompt never became available.");
                Assert.AreEqual("MainMenu", SceneManager.GetActiveScene().name);
                Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
                Assert.AreSame(current, AppBootstrap.Instance);
                Assert.AreSame(selected, AppBootstrap.Instance.GetContentPack());
                Assert.AreEqual(
                    packID,
                    current.GetUserSettingsManager().Settings.Content.ActivePackID
                );
                Assert.AreEqual(
                    scenarioID,
                    current.GetUserSettingsManager().Settings.Content.ActiveScenarioID
                );
                CollectionAssert.AreEqual(
                    disabledMods,
                    current.GetUserSettingsManager().Settings.Content.DisabledModIDs
                );
                Assert.IsFalse(current.GetGameSessionManager().HasActiveGame);
                Assert.AreEqual(
                    dismissContinue && !interruptDuringFade ? 1 : 0,
                    activationCallbacks
                );
                Assert.AreEqual(dismissContinue ? 1 : 0, continueCallbacks);
            }
            finally
            {
                foreach ((FactionTheme theme, string introPath) in introPaths)
                    theme.IntroCutscenePath = introPath;
                SceneManager.sceneLoaded -= DisableSceneRendering;
            }
        }

        /// <summary>
        /// Clicks Return to Menu once the recovered menu is ready and the error is visible.
        /// </summary>
        /// <returns>Whether the recovery prompt was acknowledged.</returns>
        private static bool TryAcknowledgeRecoveryPrompt()
        {
            if (SceneManager.GetActiveScene().name != "MainMenu")
                return false;

            LoadingScreenView loading = Object.FindAnyObjectByType<LoadingScreenView>();
            if (loading == null)
                return false;

            Button returnButton = loading
                .GetComponentsInChildren<Button>()
                .SingleOrDefault(button =>
                    button.name == "ContinueButton"
                    && button.interactable
                    && button
                        .GetComponentsInChildren<TMP_Text>()
                        .Any(label => label.text == "RETURN TO MENU")
                );
            if (returnButton == null)
                return false;

            Assert.That(
                loading
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label =>
                        label.name == "FailureDetailTextField"
                        && !string.IsNullOrWhiteSpace(label.text)
                    ),
                Is.True,
                "The error should stay visible until acknowledged."
            );
            returnButton.onClick.Invoke();
            return true;
        }

        /// <summary>
        /// Verifies that a caller-owned scene lifetime cancels pending strategy activation.
        /// </summary>
        /// <param name="destroyApplication">Whether to destroy the application or the strategy scene root.</param>
        /// <returns>The cancellation regression sequence.</returns>
        private IEnumerator AssertActivationCanceled(bool destroyApplication)
        {
            AppBootstrap bootstrap = AppBootstrap.EnsureExists();
            Task preload = Task.WhenAll(
                bootstrap.InitializeMainMenuContentAsync(),
                bootstrap.InitializeStrategyContentAsync()
            );
            while (!preload.IsCompleted)
                yield return null;
            preload.GetAwaiter().GetResult();

            ContentPack pack = bootstrap.GetContentPack();
            GameSummary summary = GameLaunchContext.CreateDefaultSummary(pack);
            summary.GalaxySize = GameSize.Small;
            GameRoot game = new GameBuilder(summary, pack.GameData).Build();
            GameSessionManager runtime = bootstrap.GetGameSessionManager();
            GameSession session = runtime.StartGame(game);
            ContentAssets assets = bootstrap.GetContentAssets();
            GameObject root = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab"
                )
            );
            try
            {
                root.GetComponentInChildren<GameFlowController>(true).enabled = false;
                DisableRendering(root);
                StrategyController controller = root.GetComponentInChildren<StrategyController>(
                    true
                );
                UIContext context = new UIContext(
                    game,
                    new FactionThemeLibrary(pack.GameData.FactionThemes),
                    new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>()),
                    assets.GetTexture,
                    assets.GetTextureContentBounds,
                    assets.GetSmoothTexture
                );
                using CancellationTokenSource cancellation =
                    CancellationTokenSource.CreateLinkedTokenSource(
                        controller.destroyCancellationToken,
                        bootstrap.destroyCancellationToken
                    );
                controller.Initialize(
                    session,
                    runtime.GetActiveGameManager(),
                    runtime,
                    context,
                    cancellation.Token
                );

                Task activation = controller.ActivatePresentationAsync(startMusic: false);
                if (destroyApplication)
                    DestroyApplication();
                else
                    Object.Destroy(root);

                float deadline = Time.realtimeSinceStartup + 5f;
                while (!activation.IsCompleted && Time.realtimeSinceStartup < deadline)
                    yield return null;

                Assert.IsTrue(activation.IsCanceled, activation.Exception?.ToString());
            }
            finally
            {
                if (root != null)
                    Object.Destroy(root);
            }
        }

        /// <summary>
        /// Prevents scene rendering from adding GPU work to a load-lifecycle integration test.
        /// </summary>
        /// <param name="scene">The scene whose game objects were initialized.</param>
        /// <param name="mode">The scene-loading mode.</param>
        private static void DisableSceneRendering(Scene scene, LoadSceneMode mode)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                DisableRendering(root);
        }

        /// <summary>
        /// Disables GPU rendering on every graphics backend without changing object lifecycle state.
        /// </summary>
        /// <param name="root">The loading presentation or scene root under test.</param>
        private static void DisableRendering(GameObject root)
        {
            foreach (Camera camera in root.GetComponentsInChildren<Camera>(true))
                camera.enabled = false;
            foreach (Canvas canvas in root.GetComponentsInChildren<Canvas>(true))
                canvas.enabled = false;
        }

        /// <summary>
        /// Exercises player creation through the same runtime resource binding used in player builds.
        /// </summary>
        /// <param name="bootstrap">The initialized application whose playback must work.</param>
        private static void AssertCutscenePlayback(AppBootstrap bootstrap)
        {
            VideoClip clip = AssetDatabase.LoadAssetAtPath<VideoClip>(
                "Assets/Tests/EditMode/UnitTests/UI/SceneUI/Cutscenes/CutsceneTestClip.webm"
            );
            Assert.IsNotNull(clip);
            CutsceneManager manager = bootstrap.GetCutsceneManager();
            try
            {
                Assert.DoesNotThrow(() => manager.Play(clip, null));
                Assert.IsNotNull(Object.FindAnyObjectByType<CutscenePlayer>());
            }
            finally
            {
                manager.Play((VideoClip)null, null);
            }
        }

        /// <summary>
        /// Schedules service destruction using the same Unity lifetime boundary as the loading controller.
        /// </summary>
        private static void DestroyApplication()
        {
            if (AudioManager.Instance != null)
                Object.Destroy(AudioManager.Instance.gameObject);
            if (AppBootstrap.Instance != null)
                Object.Destroy(AppBootstrap.Instance.gameObject);
        }

        /// <summary>
        /// Exposes the real destruction boundary of the bootstrap being replaced by a loading operation.
        /// </summary>
        private sealed class BootstrapDestructionObserver : MonoBehaviour
        {
            public event Action Destroyed;

            /// <summary>
            /// Notifies the integration test while the outgoing application's destruction completes.
            /// </summary>
            private void OnDestroy()
            {
                Destroyed?.Invoke();
            }
        }
    }
}
