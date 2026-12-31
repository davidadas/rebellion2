using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;

namespace Rebellion.Tests.UI.SceneUI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class GameLaunchContextTests
    {
        private string _directory;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            GameLaunchContext.Reset(TestContent.Pack);
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            GameLaunchContext.Reset(TestContent.Pack);
            if (_directory != null && Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Test]
        public void PrepareDefaultScenarioLoad_ProjectChangesAfterPreparation_UsesCapturedFolder()
        {
            ContentPack installed = InstallVersionedFixture(updateInstalledVersion: false);
            ContentPack active = CopyWithIdentity(installed, "other-pack");
            UserContentSettings preferences = new();
            string id = installed.Definition.ID;
            string version = installed.Definition.Version;
            preferences.SetModLoadOrder(
                id,
                new[] { "example" },
                new[] { "1.0.0" },
                version,
                modProjectFolders: new[] { "first" }
            );
            preferences.SetPackVersion(id, version);
            var load = GameLaunchContext.PrepareDefaultScenarioLoad(
                active,
                id,
                preferences,
                version
            );
            preferences.SetModLoadOrder(
                id,
                new[] { "example" },
                new[] { "1.0.0" },
                version,
                modProjectFolders: new[] { "second" }
            );
            var error = Assert.Throws<ContentModNotFoundException>(() => load());
            Assert.That(error.Message, Does.Contain("Projects/first"));
        }

        [Test]
        public void Reset_ModifiedContext_RestoresNewGameDefaults()
        {
            GameLaunchContext.Summary.Difficulty = GameDifficulty.Hard;
            GameLaunchContext.Summary.GalaxySize = GameSize.Small;
            GameLaunchContext.Summary.VictoryCondition = GameVictoryCondition.Headquarters;
            GameLaunchContext.SaveFileName = "Campaign";
            GameLaunchContext.IsLoadGame = true;
            GameLaunchContext.PlayIntroCutscene = true;

            GameLaunchContext.Reset(TestContent.Pack);

            Assert.AreEqual(GameDifficulty.Easy, GameLaunchContext.Summary.Difficulty);
            Assert.AreEqual(GameSize.Large, GameLaunchContext.Summary.GalaxySize);
            Assert.AreEqual(
                GameVictoryCondition.Conquest,
                GameLaunchContext.Summary.VictoryCondition
            );
            Assert.AreEqual(
                GameResourceAvailability.Normal,
                GameLaunchContext.Summary.ResourceAvailability
            );
            Assert.AreEqual("FNALL1", GameLaunchContext.Summary.PlayerFactionID);
            Assert.IsNull(GameLaunchContext.SaveFileName);
            Assert.IsFalse(GameLaunchContext.IsLoadGame);
            Assert.IsFalse(GameLaunchContext.PlayIntroCutscene);
        }

        [Test]
        public void Reset_ExistingSetup_ReplacesSetupInstance()
        {
            GameSummary original = GameLaunchContext.Summary;

            GameLaunchContext.Reset(TestContent.Pack);

            Assert.AreNotSame(original, GameLaunchContext.Summary);
        }

        [Test]
        public void PrepareSaveLoad_ValidFileName_ConfiguresSavedGameLaunch()
        {
            GameLaunchContext.PlayIntroCutscene = true;

            GameLaunchContext.PrepareSaveLoad("campaign");

            Assert.AreEqual("campaign", GameLaunchContext.SaveFileName);
            Assert.IsTrue(GameLaunchContext.IsLoadGame);
            Assert.IsFalse(GameLaunchContext.PlayIntroCutscene);
        }

        [Test]
        public void Reset_PendingSavedGame_ClearsPreviousLaunchRequest()
        {
            GameLaunchContext.PrepareSaveLoad("old-campaign");

            GameLaunchContext.Reset(TestContent.Pack);

            Assert.IsNull(GameLaunchContext.SaveFileName);
            Assert.IsFalse(GameLaunchContext.IsLoadGame);
            Assert.IsFalse(GameLaunchContext.PlayIntroCutscene);
        }

        [Test]
        public void ApplyCustomGameSummary_ConfiguredSetup_ReplacesContextWithDetachedCopy()
        {
            GameSummary configured = new GameSummary
            {
                PlayerFactionID = "FNEMP1",
                Difficulty = GameDifficulty.Hard,
                GalaxySize = GameSize.Small,
                VictoryCondition = GameVictoryCondition.Headquarters,
                ResourceAvailability = GameResourceAvailability.Abundant,
                StartingFactionIDs = new[] { "FNEMP1", "FNALL1" },
                CustomSettings = new CustomGameSettings
                {
                    GenerationConfig = TestContent.Data.GenerationConfig.CreateCopy(),
                },
            };
            GameLaunchContext.PrepareSaveLoad("campaign");

            GameLaunchContext.ApplyCustomGameSummary(configured);
            configured.StartingFactionIDs[0] = "changed";
            configured.CustomSettings.GenerationConfig.FacilityGeneration.CoreMineMultiplier = 999;

            Assert.AreEqual("FNEMP1", GameLaunchContext.Summary.PlayerFactionID);
            Assert.AreEqual(GameDifficulty.Hard, GameLaunchContext.Summary.Difficulty);
            Assert.AreEqual("FNEMP1", GameLaunchContext.Summary.StartingFactionIDs[0]);
            Assert.AreNotEqual(
                999,
                GameLaunchContext
                    .Summary
                    .CustomSettings
                    .GenerationConfig
                    .FacilityGeneration
                    .CoreMineMultiplier
            );
            Assert.AreNotSame(configured, GameLaunchContext.Summary);
            Assert.IsNull(GameLaunchContext.SaveFileName);
            Assert.IsFalse(GameLaunchContext.IsLoadGame);
        }

        [Test]
        public void ApplyCustomGameSummary_NullSetup_PreservesPendingLaunch()
        {
            GameSummary original = GameLaunchContext.Summary;
            GameLaunchContext.PrepareSaveLoad("pending-campaign");

            Assert.Throws<ArgumentNullException>(() =>
                GameLaunchContext.ApplyCustomGameSummary(null)
            );

            Assert.AreSame(original, GameLaunchContext.Summary);
            Assert.AreEqual("pending-campaign", GameLaunchContext.SaveFileName);
            Assert.IsTrue(GameLaunchContext.IsLoadGame);
        }

        [Test]
        public void PrepareDefaultScenarioLoad_PackVersionChangesAfterPreparation_UsesCapturedRelease()
        {
            ContentPack activePack = TestContent.Pack;
            string packID = activePack.Definition.ID;
            const string requestedVersion = "999.0.0";
            UserContentSettings preferences = new();
            preferences.SetPackVersion(packID, requestedVersion);
            Func<ContentPack> loadPack = GameLaunchContext.PrepareDefaultScenarioLoad(
                activePack,
                packID,
                preferences
            );
            preferences.SetPackVersion(packID, activePack.Definition.Version);

            var missing = Assert.Throws<ContentPackNotFoundException>(() => loadPack());

            Assert.That(missing.RequiredVersion, Is.EqualTo(requestedVersion));
        }

        [Test]
        public void PrepareDefaultScenarioLoad_SelectedReleaseDiffersFromPreference_UsesSelectedRelease()
        {
            ContentPack activePack = TestContent.Pack;
            string packID = activePack.Definition.ID;
            UserContentSettings preferences = new();
            preferences.SetPackVersion(packID, "999.0.0");

            Func<ContentPack> loadPack = GameLaunchContext.PrepareDefaultScenarioLoad(
                activePack,
                packID,
                preferences,
                activePack.Definition.Version
            );

            ContentPack selected = loadPack();

            Assert.That(selected.Definition.Version, Is.EqualTo(activePack.Definition.Version));
        }

        [TestCase("1.0.0", "1.0.0")]
        [TestCase("999.0.0", "2.0.0")]
        [TestCase(null, "2.0.0")]
        public void DiscoverDefaultScenarioPacks_RememberedReleaseAvailability_SelectsExpectedRelease(
            string rememberedVersion,
            string expectedVersion
        )
        {
            ContentPack installed = InstallVersionedFixture();
            UserContentSettings preferences = new();
            preferences.SetPackVersion(installed.Definition.ID, rememberedVersion);
            preferences.Normalize();

            ContentPackDefinition selected = GameLaunchContext
                .DiscoverDefaultScenarioPacks(installed.ContentRootPath, preferences)
                .Single(pack => pack.ID == installed.Definition.ID);

            Assert.That(selected.Version, Is.EqualTo(expectedVersion));
        }

        [Test]
        public void PrepareDefaultScenarioLoad_ClearedReleaseWithDifferentActivePack_DoesNotRestoreVersionedMods()
        {
            ContentPack installed = InstallVersionedFixture(updateInstalledVersion: false);
            ContentPack activePack = CopyWithIdentity(installed, "other-pack");
            UserContentSettings preferences = new();
            preferences.SetModLoadOrder(
                installed.Definition.ID,
                new[] { "missing-gameplay-mod" },
                new[] { "1.0.0" },
                installed.Definition.Version
            );
            preferences.SetPackVersion(installed.Definition.ID, null);
            preferences.Normalize();

            ContentPack selected = GameLaunchContext.PrepareDefaultScenarioLoad(
                activePack,
                installed.Definition.ID,
                preferences,
                installed.Definition.Version
            )();

            Assert.That(selected.Definition.Version, Is.EqualTo(installed.Definition.Version));
            Assert.That(selected.FileResolver.Mods, Is.Empty);
        }

        /// <summary>
        /// Installs a pack fixture with an optional retained earlier release.
        /// </summary>
        /// <param name="updateInstalledVersion">Whether to retain the installed release and replace it with a newer release.</param>
        /// <returns>The originally installed pack fixture.</returns>
        private ContentPack InstallVersionedFixture(bool updateInstalledVersion = true)
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "launch-context-" + Guid.NewGuid().ToString("N")
            );
            string contentRoot = Path.Combine(_directory, "Content");
            ContentPack installed = TestPackFixture.Install(contentRoot);
            if (!updateInstalledVersion)
                return installed;

            string retained = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                ".versions",
                installed.Definition.ID + "-" + installed.Definition.Version
            );
            CopyDirectory(installed.PackRootPath, retained);
            string definitionPath = Path.Combine(installed.PackRootPath, "pack.xml");
            ContentPackDefinition definition =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(definitionPath);
            definition.Version = "2.0.0";
            ContentDefinitionSerializer.Serialize(definitionPath, definition);
            return installed;
        }

        /// <summary>
        /// Creates a detached pack wrapper with a different identity.
        /// </summary>
        /// <param name="source">The source pack.</param>
        /// <param name="packID">The replacement pack identifier.</param>
        /// <returns>The detached pack wrapper.</returns>
        private static ContentPack CopyWithIdentity(ContentPack source, string packID) =>
            new(
                source.ContentRootPath,
                source.PackRootPath,
                source.FileResolver,
                new ContentPackDefinition { ID = packID, Version = source.Definition.Version },
                source.Scenario,
                source.Factions,
                source.GameData,
                new Dictionary<string, ContentPreloadManifest>()
            );

        /// <summary>
        /// Copies every file below one directory into another directory.
        /// </summary>
        /// <param name="source">The source directory.</param>
        /// <param name="destination">The destination directory.</param>
        private static void CopyDirectory(string source, string destination)
        {
            foreach (
                string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            )
            {
                string target = Path.Combine(destination, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
        }
    }
}
