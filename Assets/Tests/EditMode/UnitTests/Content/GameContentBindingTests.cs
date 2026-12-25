using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;

namespace Rebellion.Tests.Content
{
    public sealed class GameContentBindingTests
    {
        private ContentPack _contentPack;
        private string _directory;

        /// <summary>
        /// Uses the installed fixture content for compatibility cases.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            _contentPack = TestPackFixture.Install(Path.Combine(_directory, "Content"));
        }

        /// <summary>
        /// Removes the fixture pack and its content directory.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Test]
        public void Prepare_DifferentContentIdentity_RejectsBeforeChangingFactionSettings()
        {
            ContentPack pack = _contentPack;
            GameRoot game = new GameRoot { Summary = pack.CreateDefaultGameSummary() };
            game.Summary.PackVersion = "different";
            FactionSettings settings = new FactionSettings();
            Faction faction = new Faction
            {
                InstanceID = pack.GameData.Factions[0].InstanceID,
                Settings = settings,
            };
            game.GetFactions().Add(faction);

            Assert.Throws<InvalidOperationException>(() =>
                new GameContentBinding(pack).Prepare(game)
            );
            Assert.AreSame(settings, faction.Settings);
        }

        [Test]
        public void Prepare_LegacyFactionSettings_RestoresIndependentAuthoredSettings()
        {
            ContentPack pack = _contentPack;
            Faction template = pack.GameData.Factions[0];
            GameRoot game = new GameRoot { Summary = pack.CreateDefaultGameSummary() };
            Faction faction = new Faction
            {
                InstanceID = template.InstanceID,
                Settings = new FactionSettings { GarrisonEfficiency = 99 },
            };
            game.GetFactions().Add(faction);

            new GameContentBinding(pack).Prepare(game);

            Assert.AreEqual(
                template.Settings.GarrisonEfficiency,
                faction.Settings.GarrisonEfficiency
            );
            Assert.AreNotSame(template.Settings, faction.Settings);
        }

        [Test]
        public void Prepare_CustomFactionOverride_RestoresAuthoredConquestOfficers()
        {
            Faction template = _contentPack.GameData.Factions[0];
            FactionSettings configured = template.Settings.CreateCopy();
            configured.GarrisonEfficiency++;
            configured.ConquestOfficerInstanceIDs = new List<string> { "stale-officer" };
            GameGenerationConfig config = _contentPack.GameData.GenerationConfig.CreateCopy();
            config.FactionModifiers.Add(
                new FactionModifierConfig { FactionID = template.InstanceID, Settings = configured }
            );
            GameRoot game = CreateGame();
            game.Summary.CustomSettings = new CustomGameSettings { GenerationConfig = config };
            Faction faction = new Faction { InstanceID = template.InstanceID };
            game.GetFactions().Add(faction);

            new GameContentBinding(_contentPack).Prepare(game);

            Assert.AreEqual(configured.GarrisonEfficiency, faction.Settings.GarrisonEfficiency);
            CollectionAssert.AreEqual(
                template.Settings.ConquestOfficerInstanceIDs,
                faction.Settings.ConquestOfficerInstanceIDs
            );
            Assert.AreNotSame(configured, faction.Settings);
        }

        [Test]
        public void Prepare_StaleGalaxyCoordinates_RestoresAuthoredLayout()
        {
            ContentPack pack = _contentPack;
            PlanetSector template = pack.GameData.PlanetSectors[0];
            GameRoot game = new GameRoot { Summary = pack.CreateDefaultGameSummary() };
            PlanetSector sector = new PlanetSector
            {
                InstanceID = template.InstanceID,
                TypeID = template.TypeID,
                PositionX = template.PositionX + 100,
                PositionY = template.PositionY + 100,
            };
            game.AttachNode(sector, game.GetGalaxyMap());

            new GameContentBinding(pack).Prepare(game);

            Assert.AreEqual(template.PositionX, sector.PositionX);
            Assert.AreEqual(template.PositionY, sector.PositionY);
        }

        [Test]
        public void Prepare_MatchingIdentity_DoesNotThrow()
        {
            GameRoot game = CreateGame();

            Assert.DoesNotThrow(() => new GameContentBinding(_contentPack).Prepare(game));
        }

        [Test]
        public void Prepare_MissingIdentity_ThrowsInvalidOperationException()
        {
            GameRoot game = new GameRoot { Summary = new GameSummary() };

            Assert.Throws<InvalidOperationException>(() =>
                new GameContentBinding(_contentPack).Prepare(game)
            );
        }

        [Test]
        public void Prepare_DifferentPack_ThrowsInvalidOperationException()
        {
            GameRoot game = CreateGame();
            game.Summary.PackID = "different-pack";

            Assert.Throws<InvalidOperationException>(() =>
                new GameContentBinding(_contentPack).Prepare(game)
            );
        }

        [Test]
        public void Prepare_DifferentVersion_ThrowsInvalidOperationException()
        {
            GameRoot game = CreateGame();
            game.Summary.PackVersion = "different-version";

            Assert.Throws<InvalidOperationException>(() =>
                new GameContentBinding(_contentPack).Prepare(game)
            );
        }

        [Test]
        public void Prepare_DifferentScenario_ThrowsInvalidOperationException()
        {
            GameRoot game = CreateGame();
            game.Summary.ScenarioID = "different-scenario";

            Assert.Throws<InvalidOperationException>(() =>
                new GameContentBinding(_contentPack).Prepare(game)
            );
        }

        [TestCase("DevExample", null, "Projects/DevExample", "Installed")]
        [TestCase(null, "DevExample", "Installed", "Projects/DevExample")]
        [TestCase("First", "Second", "Projects/First", "Projects/Second")]
        public void Prepare_SameReleaseDifferentFolder_ReportsTheRequiredSource(
            string savedFolder,
            string activeFolder,
            string required,
            string current
        )
        {
            string directory =
                activeFolder == null
                    ? Path.Combine(_directory, "Mods", "example")
                    : Path.Combine(_directory, "Projects", activeFolder);
            Directory.CreateDirectory(Path.Combine(directory, "Content", "Pack"));
            File.WriteAllText(
                Path.Combine(directory, "mod.xml"),
                "<ContentModDefinition><ID>example</ID><DisplayName>Example</DisplayName><Version>1.0.0</Version>"
                    + $"<BasePackID>{_contentPack.Definition.ID}</BasePackID>"
                    + $"<BasePackVersion>{_contentPack.Definition.Version}</BasePackVersion></ContentModDefinition>"
            );
            var active = ContentPackLoader.OpenDefaultScenario(
                _contentPack.ContentRootPath,
                _contentPack.Definition.ID,
                Array.Empty<string>(),
                new[] { "example" },
                appliedModVersions: new[] { "1.0.0" },
                modProjectFolders: activeFolder == null
                    ? Array.Empty<string>()
                    : new[] { activeFolder }
            );
            var game = new GameRoot { Summary = active.CreateDefaultGameSummary() };
            game.Summary.ModProjectFolders =
                savedFolder == null ? Array.Empty<string>() : new[] { savedFolder };

            var error = Assert.Throws<InvalidOperationException>(() =>
                new GameContentBinding(active).Prepare(game)
            );

            Assert.That(
                error.Message,
                Does.Contain($"example@1.0.0 ({required})")
                    .And.EndWith($"example@1.0.0 ({current})] is active.")
            );
        }

        [Test]
        public void Prepare_SaveHasDifferentMods_ThrowsInvalidOperationException()
        {
            GameRoot game = CreateGame();
            game.Summary.ModIDs = new[] { "missing-mod" };
            game.Summary.ModVersions = new[] { "1.0.0" };

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                new GameContentBinding(_contentPack).Prepare(game)
            );
            StringAssert.Contains("mods [missing-mod@1.0.0]", exception.Message);
            StringAssert.Contains("mods [] is active", exception.Message);
        }

        /// <summary>
        /// Creates a world matching the active content identity.
        /// </summary>
        /// <returns>The world used by compatibility cases.</returns>
        private GameRoot CreateGame() =>
            new GameRoot { Summary = _contentPack.CreateDefaultGameSummary() };
    }
}
