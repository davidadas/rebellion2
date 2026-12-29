using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.PlayerRequests;
using Rebellion.Gameplay;
using UnityEditor;
using UnityEngine;
using Array = global::System.Array;
using Guid = global::System.Guid;
using InvalidOperationException = global::System.InvalidOperationException;

namespace Rebellion.Tests.App
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class AppBootstrapTests
    {
        private AppBootstrap _bootstrap;
        private GameObject _gameObject;
        private string _modDirectory;
        private string _packDirectory;
        private string _settingsPath;
        private byte[] _settingsBytes;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _settingsPath = Path.Combine(UserDataPaths.Root, "user-settings.json");
            _settingsBytes = File.Exists(_settingsPath) ? File.ReadAllBytes(_settingsPath) : null;
            DestroyAudioManagers();
            GameLaunchContext.Reset(TestContent.Pack);
            GameLaunchContext.Summary.PlayerFactionID = null;
            GameLaunchContext.Summary.PackID = null;
            GameLaunchContext.Summary.PackVersion = null;
            GameLaunchContext.Summary.ScenarioID = null;

            _gameObject = new GameObject("AppBootstrapUnderTest");
            _gameObject.SetActive(false);
            _bootstrap = _gameObject.AddComponent<AppBootstrap>();
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            try
            {
                LoadingScreenController loadingController =
                    Object.FindAnyObjectByType<LoadingScreenController>(
                        FindObjectsInactive.Include
                    );
                if (loadingController != null)
                    Object.DestroyImmediate(loadingController.gameObject);
                if (_bootstrap != null)
                    UIComponentTestHelper.InvokeLifecycle(_bootstrap, "ReleaseRuntimeServices");
                Object.DestroyImmediate(_gameObject);
                DestroyAudioManagers();
                if (_packDirectory != null && Directory.Exists(_packDirectory))
                    Directory.Delete(_packDirectory, true);
                if (_modDirectory != null && Directory.Exists(_modDirectory))
                    Directory.Delete(_modDirectory, true);
                _modDirectory = null;
                _packDirectory = null;
                GameLaunchContext.Reset(TestContent.Pack);
            }
            finally
            {
                if (_settingsBytes == null)
                    File.Delete(_settingsPath);
                else
                    File.WriteAllBytes(_settingsPath, _settingsBytes);
            }
        }

        [Test]
        public void EnsureExists_EditMode_RejectsRuntimeBootstrapCreation()
        {
            Assert.Throws<InvalidOperationException>(() => AppBootstrap.EnsureExists());

            Assert.IsFalse(
                Object
                    .FindObjectsByType<AppBootstrap>(FindObjectsInactive.Include)
                    .Any(bootstrap => bootstrap.gameObject.name == "AppBootstrap (Auto)")
            );
        }

        [Test]
        public void CreateContentLoadOperation_DerivedPack_PreparesSelectionWithoutReplacingActiveContent()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            ContentPack active = _bootstrap.GetContentPack();
            string packID = CreateDerivedPack(active);

            ContentLoadOperation operation = _bootstrap.CreateContentLoadOperation();
            operation
                .PrepareContentReloadAsync(packID, Array.Empty<string>())
                .GetAwaiter()
                .GetResult();

            Assert.AreEqual(packID, operation.Pack.Definition.ID);
            Assert.AreEqual(active.Scenario.ID, operation.Pack.Scenario.ID);
            Assert.AreSame(active, _bootstrap.GetContentPack());
            Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InitializeRuntimeCore_ReplacedDefault_UpdatesNewGameAndKeepsSavesStrict(
            bool explicitChoice
        )
        {
            var pack = TestContent.Pack;
            string id = pack.Definition.ID;
            string current = pack.Definition.Version;
            const string missing = "0.0.0";
            Assert.AreNotEqual(missing, current);
            _modDirectory = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                "incomplete-release-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_modDirectory);
            var shadow = XDocument.Load(Path.Combine(pack.PackRootPath, "pack.xml"));
            shadow.Root.Element("Version").Value = "99.0.0";
            shadow.Save(Path.Combine(_modDirectory, "pack.xml"));
            var content = new UserContentSettings();
            content.SetModLoadOrder(id, Array.Empty<string>(), packVersion: missing);
            if (explicitChoice)
            {
                content.SetActivePack(id, missing, pack.Scenario.ID);
            }
            File.WriteAllText(
                _settingsPath,
                JsonUtility.ToJson(new global::UserSettings { Content = content })
            );
            Assert.AreEqual(missing, UserSettingsManager.ReadContentSelection().GetPackVersion(id));
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            ContentPack active = _bootstrap.GetContentPack();
            Assert.AreEqual(id, active.Definition.ID);
            Assert.AreEqual(current, active.Definition.Version);
            Assert.AreEqual(pack.PackRootPath, active.PackRootPath);
            Assert.IsNotEmpty(_bootstrap.ContentRecoveryMessage);
            var manager = _bootstrap.GetUserSettingsManager();
            var settings = manager.Settings.Content;
            Assert.AreEqual(current, settings.GetPackVersion(id));
            var open = GameLaunchContext.PrepareDefaultScenarioLoad(active, id, settings);
            Assert.AreEqual(current, open().Definition.Version);
            manager.Save();
            Assert.AreEqual(current, UserSettingsManager.ReadContentSelection().GetPackVersion(id));
            Assert.Throws<ContentPackNotFoundException>(() =>
                ContentPackLoader.OpenSaved(
                    active.ContentRootPath,
                    new GameMetadata
                    {
                        PackID = id,
                        PackVersion = missing,
                        ScenarioID = pack.Scenario.ID,
                        ModIDs = Array.Empty<string>(),
                        ModVersions = Array.Empty<string>(),
                    }
                )
            );
        }

        [TestCase("main-menu")]
        [TestCase("strategy")]
        public void CreateContentLoadOperation_MalformedApplicationPreload_RejectsSelection(
            string preloadID
        )
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            ContentPack active = _bootstrap.GetContentPack();
            string modContentRoot = CreateContentMod(active);
            string preloadDirectory = Path.Combine(modContentRoot, "Application", "Preload");
            Directory.CreateDirectory(preloadDirectory);
            File.WriteAllText(
                Path.Combine(preloadDirectory, preloadID + ".xml"),
                "<ContentPreload><TexturesPerFrame>0</TexturesPerFrame>"
                    + "<Textures/><TextureDirectories/><Audio/><Models/></ContentPreload>"
            );

            Assert.Throws<InvalidDataException>(() =>
                _bootstrap
                    .CreateContentLoadOperation()
                    .PrepareContentReloadAsync(active.Definition.ID, Array.Empty<string>())
                    .GetAwaiter()
                    .GetResult()
            );

            Assert.AreSame(active, _bootstrap.GetContentPack());
        }

        [Test]
        public void CreateContentLoadOperation_MissingPack_RejectsSelectionWithoutFallingBack()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            ContentPack active = _bootstrap.GetContentPack();

            Assert.Throws<InvalidOperationException>(() =>
                _bootstrap
                    .CreateContentLoadOperation()
                    .PrepareContentReloadAsync("not-installed", Array.Empty<string>())
                    .GetAwaiter()
                    .GetResult()
            );

            Assert.AreSame(active, _bootstrap.GetContentPack());
        }

        [Test]
        public void ReloadContent_PendingSelection_LeavesContentPreferencesUnchanged()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            string[] original = _bootstrap.GetUserSettingsManager().Settings.Content.DisabledModIDs;
            string[] disabledModIDs = { "other-pack-mod", "selected-pack-mod" };

            bool started = _bootstrap.ReloadContent(
                _bootstrap.GetContentPack().Definition.ID,
                disabledModIDs
            );

            Assert.IsTrue(started);
            CollectionAssert.AreEqual(
                original,
                _bootstrap.GetUserSettingsManager().Settings.Content.DisabledModIDs
            );
            Assert.AreEqual(_settingsBytes != null, File.Exists(_settingsPath));
            if (_settingsBytes != null)
                CollectionAssert.AreEqual(_settingsBytes, File.ReadAllBytes(_settingsPath));
        }

        [Test]
        public void ReloadContent_ActiveCampaign_LeavesCampaignRunning()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            GameSessionManager runtime = _bootstrap.GetGameSessionManager();
            GameRoot game = CreateCompatibleGame(_bootstrap.GetContentPack(), 42);
            runtime.StartGame(game);

            bool started = _bootstrap.ReloadContent(
                TestContent.Pack.Definition.ID,
                Array.Empty<string>()
            );

            Assert.IsFalse(started);
            Assert.AreSame(game, runtime.GetActiveGame());
            Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
        }

        [Test]
        public void ReloadContent_MainMenu_StartsContentTransitionWithoutSaveRequest()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            int transitions = 0;
            _bootstrap.LoadStarting += () => transitions++;

            bool started = _bootstrap.ReloadContent(
                _bootstrap.GetContentPack().Definition.ID,
                Array.Empty<string>()
            );

            Assert.IsTrue(started);
            Assert.IsTrue(LoadingScreenController.IsLoadInProgress);
            Assert.AreEqual(1, transitions);
            Assert.IsFalse(GameLaunchContext.IsLoadGame);
            Assert.IsNull(GameLaunchContext.SaveFileName);
        }

        [Test]
        public void ReloadContent_PendingTransition_RejectsDuplicateRequest()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            string packID = _bootstrap.GetContentPack().Definition.ID;
            Assert.IsTrue(_bootstrap.ReloadContent(packID, Array.Empty<string>()));

            Assert.IsFalse(_bootstrap.ReloadContent(packID, Array.Empty<string>()));
        }

        [Test]
        public void CompletePendingLoad_DifferentBootstrap_LeavesTransitionPending()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            _bootstrap.ReloadContent(
                _bootstrap.GetContentPack().Definition.ID,
                Array.Empty<string>()
            );
            GameObject otherObject = new GameObject("UnrelatedBootstrap");
            otherObject.SetActive(false);
            try
            {
                AppBootstrap other = otherObject.AddComponent<AppBootstrap>();

                Assert.IsFalse(LoadingScreenController.CompletePendingLoad(other));

                Assert.IsTrue(LoadingScreenController.IsLoadInProgress);
            }
            finally
            {
                Object.DestroyImmediate(otherObject);
            }
        }

        [Test]
        public void InitializeRuntimeCore_BlankLaunchContext_SetsActiveContentDefaults()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            ContentPack activeContent = _bootstrap.GetContentPack();

            Assert.AreEqual(
                activeContent.Scenario.DefaultPlayerFactionID,
                GameLaunchContext.Summary.PlayerFactionID
            );
            Assert.AreEqual(activeContent.Definition.ID, GameLaunchContext.Summary.PackID);
            Assert.AreEqual(
                activeContent.Definition.Version,
                GameLaunchContext.Summary.PackVersion
            );
            Assert.AreEqual(activeContent.Scenario.ID, GameLaunchContext.Summary.ScenarioID);
        }

        [Test]
        public void StartCustomGame_SelectedContent_PreservesLaunchConfigurationThroughLoadingPresentation()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            ContentPack selected = _bootstrap.GetContentPack();
            GameSummary summary = GameLaunchContext.CreateDefaultSummary(selected);
            summary.Difficulty = GameDifficulty.Hard;
            summary.CustomSettings = new CustomGameSettings
            {
                GenerationConfig = selected.GameData.GenerationConfig.CreateCopy(),
            };
            summary.CustomSettings.GenerationConfig.FacilityGeneration.CoreMineMultiplier = 17;
            int transitionCount = 0;
            _bootstrap.LoadStarting += () => transitionCount++;

            LoadingScreenController.StartCustomGame(_bootstrap, selected, summary);
            summary.CustomSettings.GenerationConfig.FacilityGeneration.CoreMineMultiplier = 999;

            Assert.AreEqual(1, transitionCount);
            Assert.IsTrue(LoadingScreenController.IsLoadInProgress);
            Assert.IsFalse(GameLaunchContext.IsLoadGame);
            Assert.IsTrue(GameLaunchContext.PlayIntroCutscene);
            Assert.AreEqual(GameDifficulty.Hard, GameLaunchContext.Summary.Difficulty);
            Assert.AreEqual(
                17,
                GameLaunchContext
                    .Summary
                    .CustomSettings
                    .GenerationConfig
                    .FacilityGeneration
                    .CoreMineMultiplier
            );
        }

        [Test]
        public async Task LoadSaveAsync_ActiveContent_BeginsPresentedSceneTransitionAsync()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            ContentPack contentPack = _bootstrap.GetContentPack();
            GameSessionManager runtime = _bootstrap.GetGameSessionManager();
            GameRoot activeGame = CreateCompatibleGame(contentPack, 1);
            runtime.StartGame(activeGame);
            string fileName = $"bootstrap-hot-load-{Guid.NewGuid():N}";
            SaveGameManager saveGameManager = SaveGameManager.Instance;
            int transitionCount = 0;
            _bootstrap.LoadStarting += () => transitionCount++;
            try
            {
                saveGameManager.SaveGameData(
                    CreateCompatibleGame(contentPack, 42),
                    fileName,
                    "Bootstrap Hot Load"
                );

                bool loaded = await _bootstrap.LoadSaveAsync(fileName);

                Assert.IsTrue(loaded);
                Assert.AreEqual(1, transitionCount);
                Assert.IsFalse(runtime.HasActiveGame);
                Assert.AreEqual(fileName, GameLaunchContext.SaveFileName);
                Assert.IsTrue(GameLaunchContext.IsLoadGame);
                Assert.IsNotNull(
                    Object.FindAnyObjectByType<LoadingScreenController>(FindObjectsInactive.Include)
                );
            }
            finally
            {
                File.Delete(saveGameManager.GetSaveFilePath(fileName));
                File.Delete(saveGameManager.GetSaveMetadataFilePath(fileName));
            }
        }

        [Test]
        public async Task LoadSaveAsync_CoordinatedOwner_WaitsWithoutStartingContentTransitionAsync()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            GameSessionManager runtime = _bootstrap.GetGameSessionManager();
            GameRoot activeGame = CreateCompatibleGame(_bootstrap.GetContentPack(), 7);
            TestPersistenceCoordinator coordinator = new TestPersistenceCoordinator();
            runtime.StartGame(activeGame, coordinator);
            int transitionCount = 0;
            _bootstrap.LoadStarting += () => transitionCount++;

            Task<bool> loading = _bootstrap.LoadSaveAsync("host-only-checkpoint");

            Assert.IsFalse(loading.IsCompleted);
            Assert.AreEqual("host-only-checkpoint", coordinator.LoadedFileName);
            Assert.IsFalse(_bootstrap.LoadSave("host-only-checkpoint"));
            Assert.AreSame(activeGame, runtime.GetActiveGame());
            Assert.AreEqual(0, transitionCount);
            Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
            coordinator.Completion.SetResult(true);

            Assert.IsTrue(await loading);
            Assert.AreSame(activeGame, runtime.GetActiveGame());
            Assert.AreEqual(0, transitionCount);
        }

        [Test]
        public void RecoverFromLoadFailure_ActiveTransition_ClearsLoadingState()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            ContentPack contentPack = _bootstrap.GetContentPack();
            string fileName = $"bootstrap-failed-load-{Guid.NewGuid():N}";
            SaveGameManager saveGameManager = SaveGameManager.Instance;

            try
            {
                saveGameManager.SaveGameData(
                    CreateCompatibleGame(contentPack, 42),
                    fileName,
                    "Bootstrap Failed Load"
                );
                Assert.IsTrue(_bootstrap.LoadSave(fileName));
                Assert.IsTrue(LoadingScreenController.IsLoadInProgress);

                Assert.IsTrue(LoadingScreenController.RecoverFromLoadFailure());

                Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
            }
            finally
            {
                File.Delete(saveGameManager.GetSaveFilePath(fileName));
                File.Delete(saveGameManager.GetSaveMetadataFilePath(fileName));
            }
        }

        [Test]
        public void CompleteFailedRecovery_ActiveTransition_ClearsLoadingState()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            ContentPack contentPack = _bootstrap.GetContentPack();
            string fileName = $"bootstrap-menu-failed-load-{Guid.NewGuid():N}";
            SaveGameManager saveGameManager = SaveGameManager.Instance;

            try
            {
                saveGameManager.SaveGameData(
                    CreateCompatibleGame(contentPack, 42),
                    fileName,
                    "Bootstrap Menu Failed Load"
                );
                Assert.IsTrue(_bootstrap.LoadSave(fileName));
                Assert.IsTrue(LoadingScreenController.IsLoadInProgress);

                Assert.IsTrue(LoadingScreenController.CompleteFailedRecovery(_bootstrap, null));

                Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
            }
            finally
            {
                File.Delete(saveGameManager.GetSaveFilePath(fileName));
                File.Delete(saveGameManager.GetSaveMetadataFilePath(fileName));
            }
        }

        [Test]
        public async Task InitializeMainMenuContentAsync_DestroyedDuringPreload_CompletesSafelyAsync()
        {
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");
            Task preload = _bootstrap.InitializeMainMenuContentAsync();

            Object.DestroyImmediate(_gameObject);
            _gameObject = null;

            await preload;

            Assert.IsNull(AppBootstrap.Instance);
        }

        /// <summary>
        /// Creates a distinct installed pack that inherits the active pack's content.
        /// </summary>
        /// <param name="active">The installed base pack.</param>
        /// <returns>The derived pack identifier.</returns>
        private string CreateDerivedPack(ContentPack active)
        {
            string packID = $"reload-test-{Guid.NewGuid():N}";
            _packDirectory = Path.Combine(active.ContentRootPath, "Packs", packID);
            Directory.CreateDirectory(_packDirectory);
            XDocument definition = XDocument.Load(Path.Combine(active.PackRootPath, "pack.xml"));
            definition.Root.SetElementValue("ID", packID);
            definition.Root.SetElementValue("DisplayName", "Reload test pack");
            definition.Root.SetElementValue("BasePackID", active.Definition.ID);
            definition.Save(Path.Combine(_packDirectory, "pack.xml"));
            return packID;
        }

        /// <summary>
        /// Creates an enabled content mod compatible with the supplied pack.
        /// </summary>
        /// <param name="active">The pack the test mod extends.</param>
        /// <returns>The test mod's content root.</returns>
        private string CreateContentMod(ContentPack active)
        {
            string modID = $"reload-test-mod-{Guid.NewGuid():N}";
            _modDirectory = Path.Combine(
                Directory.GetParent(active.ContentRootPath).FullName,
                "Mods",
                modID
            );
            Directory.CreateDirectory(_modDirectory);
            File.WriteAllText(
                Path.Combine(_modDirectory, "mod.xml"),
                $"<ContentModDefinition><ID>{modID}</ID>"
                    + "<Version>1.0.0</Version><DisplayName>Reload test mod</DisplayName>"
                    + $"<BasePackID>{active.Definition.ID}</BasePackID>"
                    + $"<BasePackVersion>{active.Definition.Version}</BasePackVersion>"
                    + "</ContentModDefinition>"
            );
            string contentRoot = Path.Combine(_modDirectory, "Content");
            Directory.CreateDirectory(contentRoot);
            return contentRoot;
        }

        private sealed class TestPersistenceCoordinator : IGameSessionOwner
        {
            public bool CanRequestSave => true;
            public SaveGameKind? ActiveSaveKind => null;
            internal readonly TaskCompletionSource<bool> Completion = new();
            internal string LoadedFileName;

            /// <summary>
            /// Accepts the prepared fixture world.
            /// </summary>
            /// <param name="game">The world entering the session.</param>
            public void PrepareGame(GameRoot game) { }

            /// <summary>
            /// Accepts the fixture session manager.
            /// </summary>
            /// <param name="runtime">The manager starting the session.</param>
            public void BindSessionManager(GameSessionManager runtime) { }

            /// <summary>
            /// Leaves readiness outside the load-routing fixture.
            /// </summary>
            /// <param name="runtime">The manager with a ready presentation.</param>
            public void NotifyPresentationReady(GameSessionManager runtime) { }

            /// <summary>
            /// Releases the fixture session manager.
            /// </summary>
            /// <param name="runtime">The manager ending the session.</param>
            public void ReleaseSessionManager(GameSessionManager runtime) { }

            /// <summary>
            /// Leaves simulation advancement outside the fixture.
            /// </summary>
            /// <param name="elapsedSeconds">The elapsed frame interval.</param>
            /// <returns>False because the fixture does not advance ticks.</returns>
            public bool TryBeginGameTick(float elapsedSeconds) => false;

            /// <summary>
            /// Keeps campaign completion outside this load-routing fixture.
            /// </summary>
            /// <returns>A completed rejection.</returns>
            public Task<bool> WaitForCampaignCompletionAsync() => Task.FromResult(false);

            /// <summary>
            /// Rejects commands outside the load-routing fixture.
            /// </summary>
            /// <param name="request">The requested player operation.</param>
            /// <returns>A completed rejection.</returns>
            public Task<PlayerRequestOutcome> ExecuteAsync(PlayerRequest request) =>
                TestPlayerRequests.RejectAll().ExecuteAsync(request);

            /// <summary>
            /// Rejects saves, which this bootstrap transition fixture does not perform.
            /// </summary>
            /// <param name="fileName">The save identifier.</param>
            /// <param name="displayName">The save display name.</param>
            /// <returns>A completed rejection.</returns>
            public Task<bool> SaveGameAsync(string fileName, string displayName) =>
                Task.FromResult(false);

            /// <summary>
            /// Captures a load while the fixture controls shared completion.
            /// </summary>
            /// <param name="fileName">The save identifier.</param>
            /// <returns>The pending shared completion.</returns>
            public Task<bool> LoadGameAsync(string fileName)
            {
                LoadedFileName = fileName;
                return Completion.Task;
            }

            /// <summary>
            /// Ignores scheduling because this fixture does not advance simulation ticks.
            /// </summary>
            /// <param name="settings">The automatic-save preferences.</param>
            public void ProcessAutosaveTick(UserGameplaySettings settings) { }
        }

        /// <summary>
        /// Removes persistent audio managers created by bootstrap initialization.
        /// </summary>
        private static void DestroyAudioManagers()
        {
            foreach (
                AudioManager manager in Object.FindObjectsByType<AudioManager>(
                    FindObjectsInactive.Include
                )
            )
            {
                Object.DestroyImmediate(manager.gameObject);
            }
        }

        /// <summary>
        /// Creates a minimal game carrying the supplied content identity.
        /// </summary>
        /// <param name="contentPack">The content pack the game belongs to.</param>
        /// <param name="tick">The current turn value.</param>
        /// <returns>The compatible game.</returns>
        private static GameRoot CreateCompatibleGame(ContentPack contentPack, int tick)
        {
            return new GameRoot
            {
                CurrentTick = tick,
                Summary = new GameSummary
                {
                    PackID = contentPack.Definition.ID,
                    PackVersion = contentPack.Definition.Version,
                    ScenarioID = contentPack.Scenario.ID,
                    ModIDs = contentPack.FileResolver.Mods.Select(mod => mod.ID).ToArray(),
                    ModVersions = contentPack
                        .FileResolver.Mods.Select(mod => mod.Version)
                        .ToArray(),
                },
            };
        }
    }
}
