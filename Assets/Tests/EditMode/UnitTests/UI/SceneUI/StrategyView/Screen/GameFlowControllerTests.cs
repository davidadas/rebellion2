using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using UnityEngine;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Screen
{
    [TestFixture]
    public class GameFlowControllerTests
    {
        private GameFlowController _controller;
        private GameObject _gameObject;
        private StrategyController _strategyController;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _gameObject = new GameObject("GameFlowControllerUnderTest");
            _gameObject.SetActive(false);
            _strategyController = _gameObject.AddComponent<StrategyController>();
            _controller = _gameObject.AddComponent<GameFlowController>();
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_gameObject);
        }

        [Test]
        public void Awake_MissingSerializedStrategyController_ThrowsMissingReferenceException()
        {
            SetField("strategyController", null);

            Assert.Throws<MissingReferenceException>(() =>
                UIComponentTestHelper.InvokeLifecycle(_controller, "Awake")
            );
        }

        [Test]
        public void Awake_ComposedStrategyController_DoesNotThrow()
        {
            UIComponentTestHelper.InvokeLifecycle(_controller, "Reset");

            Assert.DoesNotThrow(() => UIComponentTestHelper.InvokeLifecycle(_controller, "Awake"));
        }

        [Test]
        public void Reset_ComposedGameObject_AssignsStrategyControllerReference()
        {
            UIComponentTestHelper.InvokeLifecycle(_controller, "Reset");

            Assert.AreSame(_strategyController, GetField<StrategyController>("strategyController"));
        }

        [Test]
        public void AdvanceActiveTick_WithRemainingStep_RetainsTickUntilFollowingFrame()
        {
            IEnumerator tick = new object[] { null }.GetEnumerator();
            SetField("activeTick", tick);

            InvokePrivate("AdvanceActiveTick");

            Assert.AreSame(tick, GetField<IEnumerator>("activeTick"));

            InvokePrivate("AdvanceActiveTick");

            Assert.IsNull(GetField<IEnumerator>("activeTick"));
        }

        [Test]
        public void GetCampaignEndingCutscenePath_PlayerWon_ReturnsConfiguredVictoryMovie()
        {
            Faction player = new Faction { InstanceID = "alliance" };
            Faction opponent = new Faction { InstanceID = "empire" };
            FactionTheme theme = new FactionTheme
            {
                VictoryCutscenePath = "alliance-victory",
                DefeatCutscenePath = "alliance-defeat",
            };

            string path = GameFlowController.GetCampaignEndingCutscenePath(
                theme,
                player,
                new VictoryResult { Winner = player }
            );

            Assert.AreEqual("alliance-victory", path);
        }

        [Test]
        public void GetCampaignEndingCutscenePath_PlayerLost_ReturnsConfiguredDefeatMovie()
        {
            Faction player = new Faction { InstanceID = "alliance" };
            Faction opponent = new Faction { InstanceID = "empire" };
            FactionTheme theme = new FactionTheme
            {
                VictoryCutscenePath = "alliance-victory",
                DefeatCutscenePath = "alliance-defeat",
            };

            string path = GameFlowController.GetCampaignEndingCutscenePath(
                theme,
                player,
                new VictoryResult { Winner = opponent }
            );

            Assert.AreEqual("alliance-defeat", path);
        }

        [TestCase("Fate of the Galaxy", "Fate of the Galaxy")]
        [TestCase(null, "test-pack")]
        [TestCase(" ", "test-pack")]
        public void VictorySummary_FinishedCampaign_CapturesFacilitiesAndCurrentCaptives(
            string packName,
            string expectedPackName
        )
        {
            GameRoot game = new GameRoot();
            game.Summary.GalaxySize = GameSize.Small;
            game.Summary.Difficulty = GameDifficulty.Hard;
            game.Summary.Seed = -145;
            game.Summary.CustomSettings = new CustomGameSettings();
            game.CurrentTick = 99;
            Faction player = new Faction { InstanceID = "player", DisplayName = "Alliance" };
            Faction opponent = new Faction { InstanceID = "opponent" };
            game.GetFactions().Add(player);
            game.GetFactions().Add(opponent);
            Planet owned = new Planet
            {
                InstanceID = "owned",
                OwnerInstanceID = player.InstanceID,
                IsColonized = true,
                EnergyCapacity = 20,
            };
            Planet destroyed = new Planet
            {
                InstanceID = "destroyed",
                OwnerInstanceID = player.InstanceID,
                IsDestroyed = true,
            };
            player.AddOwnedUnit(owned);
            player.AddOwnedUnit(destroyed);
            owned.AddChild(Facility("yard", player.InstanceID, BuildingType.ConstructionFacility));
            owned.AddChild(Facility("training", player.InstanceID, BuildingType.TrainingFacility));
            owned.AddChild(Facility("shipyard", player.InstanceID, BuildingType.Shipyard));
            Building unfinished = Facility("unfinished", player.InstanceID, BuildingType.Shipyard);
            unfinished.ManufacturingStatus = ManufacturingStatus.Building;
            owned.AddChild(unfinished);
            Building enemy = Facility("enemy", player.InstanceID, BuildingType.Shipyard);
            owned.AddChild(enemy);
            enemy.OwnerInstanceID = opponent.InstanceID;
            player.AddOwnedUnit(new Officer { IsCaptured = true });
            player.AddOwnedUnit(
                new Officer
                {
                    IsCaptured = true,
                    IsKilled = true,
                    IsEnabled = false,
                }
            );
            opponent.AddOwnedUnit(new Officer { IsCaptured = true });
            opponent.AddOwnedUnit(new Officer { IsCaptured = true });

            VictorySummary summary = VictorySummary.Capture(
                game,
                new VictoryResult { Winner = player, Tick = 42 },
                new ContentPackDefinition { ID = "test-pack", DisplayName = packName }
            );

            Assert.AreEqual("Alliance", summary.Faction);
            Assert.AreEqual(expectedPackName, summary.GamePack);
            Assert.AreEqual(GameSize.Small, summary.GalaxySize);
            Assert.AreEqual(GameDifficulty.Hard, summary.Difficulty);
            Assert.IsTrue(summary.IsCustomGame);
            Assert.AreEqual(42, summary.Day);
            Assert.AreEqual(-145, summary.Seed);
            Assert.AreEqual(1, summary.Planets);
            Assert.AreEqual(1, summary.ConstructionYards);
            Assert.AreEqual(1, summary.TrainingFacilities);
            Assert.AreEqual(1, summary.Shipyards);
            Assert.AreEqual(1, summary.FriendlyCaptives);
            Assert.AreEqual(2, summary.OpposingCaptives);
        }

        [Test]
        public void VictorySummary_RecordedHistory_IncludesBothSidesAndDeterministicMissionTies()
        {
            GameRoot game = new GameRoot();
            Faction winner = new Faction { InstanceID = "winner", DisplayName = "Winners" };
            Faction opponent = new Faction { InstanceID = "opponent", DisplayName = "Opponents" };
            game.GetFactions().Add(opponent);
            game.GetFactions().Add(winner);
            game.CampaignStatistics.TrackingStartTick = 23;
            FactionCampaignStatistics winningStats = game.CampaignStatistics.ForFaction("winner");
            winningStats.BattlesWon = 4;
            winningStats.BattlesLost = 2;
            winningStats.ShipsDestroyed = 7;
            winningStats.ShipsLost = 3;
            winningStats.OfficersCaptured = 5;
            winningStats.OfficersKilled = 6;
            winningStats.ResourcesMined = 11;
            winningStats.ResourcesRefined = 12;
            winningStats.ResourcesUsed = 13;
            winningStats.Officers["z"] = new OfficerCampaignStatistics
            {
                Name = "Zed",
                SuccessfulMissions = new Dictionary<string, long> { ["JediTraining"] = 2 },
            };
            winningStats.Officers["a"] = new OfficerCampaignStatistics
            {
                Name = "Ada",
                SuccessfulMissions = new Dictionary<string, long>
                {
                    ["JediTraining"] = 2,
                    ["Reconnaissance"] = 1,
                    ["Rescue"] = 0,
                },
            };
            winningStats.Officers["missing-name"] = new OfficerCampaignStatistics
            {
                SuccessfulMissions = new Dictionary<string, long> { ["Reconnaissance"] = 3 },
            };
            game.CampaignStatistics.ForFaction("opponent").OfficersKilled = 9;

            VictorySummary summary = VictorySummary.Capture(
                game,
                new VictoryResult { Winner = winner },
                new ContentPackDefinition { ID = "pack" }
            );
            winningStats.BattlesWon = 99;

            StringAssert.Contains("Partial history", summary.HistoryStatus);
            StringAssert.Contains("day 23", summary.HistoryStatus);
            Assert.AreEqual("Winners", summary.Factions[0].Name);
            CollectionAssert.AreEqual(
                new[] { "4", "7", "5", "6", "11", "12", "13" },
                summary.Factions[0].Values
            );
            Assert.AreEqual("Ada, Zed (2)", summary.Factions[0].Missions["JediTraining"]);
            Assert.AreEqual("missing-name (3)", summary.Factions[0].Missions["Reconnaissance"]);
            Assert.IsFalse(summary.Factions[0].Missions.ContainsKey("Rescue"));
            Assert.AreEqual("Opponents", summary.Factions[1].Name);
            Assert.AreEqual("9", summary.Factions[1].Values[3]);
            Assert.IsEmpty(summary.Factions[1].Missions);
        }

        [Test]
        public void VictorySummary_UnavailableAndEmptyHistory_DistinguishesZeroCounts()
        {
            GameRoot game = new GameRoot();
            Faction winner = new Faction { InstanceID = "winner" };
            game.GetFactions().Add(winner);
            VictoryResult result = new VictoryResult { Winner = winner };
            ContentPackDefinition pack = new ContentPackDefinition { ID = "pack" };

            VictorySummary unavailable = VictorySummary.Capture(game, result, pack);
            game.CampaignStatistics.TrackingStartTick = 0;
            VictorySummary empty = VictorySummary.Capture(game, result, pack);

            StringAssert.Contains("unavailable", unavailable.HistoryStatus);
            Assert.IsEmpty(unavailable.Factions);
            Assert.IsEmpty(empty.HistoryStatus);
            Assert.AreEqual("0", empty.Factions[0].Values[0]);
            Assert.IsEmpty(empty.Factions[0].Missions);
            Assert.IsFalse(game.CampaignStatistics.Factions.ContainsKey("winner"));
        }

        /// <summary>
        /// Creates a completed facility for a victory summary.
        /// </summary>
        /// <param name="id">The facility identifier.</param>
        /// <param name="owner">The owning faction.</param>
        /// <param name="type">The facility type.</param>
        /// <returns>The completed facility.</returns>
        private static Building Facility(string id, string owner, BuildingType type) =>
            new Building
            {
                InstanceID = id,
                OwnerInstanceID = owner,
                BuildingType = type,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

        [Test]
        public void GetHeadquartersDestroyedCutscenePath_HeadquartersLost_ReturnsDefenderMovie()
        {
            Faction defender = new Faction { InstanceID = "defender" };
            FactionThemeLibrary themes = CreateHeadquartersThemeLibrary(defender);

            string path = GameFlowController.GetHeadquartersDestroyedCutscenePath(
                themes,
                new HeadquartersCapturedResult { Defender = defender }
            );

            Assert.AreEqual("defender-headquarters-destroyed", path);
        }

        [Test]
        public void GetHeadquartersDestroyedCutscenePath_NeutralCapital_SkipsLossMovie()
        {
            Faction defender = new Faction { InstanceID = "defender" };
            FactionThemeLibrary themes = CreateHeadquartersThemeLibrary(defender);

            Assert.IsNull(
                GameFlowController.GetHeadquartersDestroyedCutscenePath(
                    themes,
                    new HeadquartersNeutralizedResult { Defender = defender }
                )
            );
        }

        [Test]
        public void GetHeadquartersDestroyedCutscenePath_MissingDefenderTheme_ReturnsNull()
        {
            FactionThemeLibrary themes = CreateDefaultOnlyThemeLibrary();

            string path = GameFlowController.GetHeadquartersDestroyedCutscenePath(
                themes,
                new HeadquartersCapturedResult
                {
                    Defender = new Faction { InstanceID = "missing-faction" },
                }
            );

            Assert.IsNull(path);
        }

        [Test]
        public void HandleVictoryDeclared_MissingPlayerTheme_StillSchedulesCampaignFinish()
        {
            GameConfig config = new GameConfig();
            config.Smuggling.LossPercentByMinimumSupport[0] = 0;
            GameRoot game = TestGame.Create(config);
            Faction player = new Faction { InstanceID = "missing-player-theme" };
            Faction opponent = new Faction { InstanceID = "opponent" };
            game.GetFactions().Add(player);
            game.GetFactions().Add(opponent);
            game.Summary.PlayerFactionID = player.InstanceID;
            game.SetFactionController(player.InstanceID, "PLAYER1", PlayerControllerType.Human);
            GameSession session = new GameSession(game, TestGameData.Create(config));
            GameManager manager = new GameManager(() => session.Game, session.Tick);
            SetField("activeSession", session);
            SetField("activeGameManager", manager);
            SetField("themeLibrary", CreateDefaultOnlyThemeLibrary());
            SetField("cutscenePlaying", true);

            Assert.DoesNotThrow(() =>
                InvokePrivate("HandleVictoryDeclared", new VictoryResult { Winner = player })
            );

            Assert.AreEqual(TickSpeed.Paused, game.GetGameSpeed());
            Assert.IsTrue(GetField<bool>("campaignEnding"));
            Assert.IsTrue(GetField<bool>("finishCampaignAfterCutscenes"));
            Assert.IsEmpty(GetField<Queue<string>>("cutsceneQueue"));
        }

        [Test]
        public void Update_NoActiveGame_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => InvokePrivate("Update"));
        }

        [Test]
        public void ShouldPlayOpeningBriefing_BriefingsDisabled_ReturnsFalse()
        {
            bool shouldPlay = GameFlowController.ShouldPlayOpeningBriefing(
                requested: true,
                completed: false,
                disabled: true
            );

            Assert.IsFalse(shouldPlay);
        }

        [Test]
        public void ShouldPlayOpeningBriefing_BriefingsEnabledAndUncompleted_ReturnsTrue()
        {
            bool shouldPlay = GameFlowController.ShouldPlayOpeningBriefing(
                requested: true,
                completed: false,
                disabled: false
            );

            Assert.IsTrue(shouldPlay);
        }

        [Test]
        public void ApplyGameLaunchSpeed_Unchanged_PreservesGameSpeed()
        {
            GameRoot game = TestGame.Create(new GameConfig());
            GameManager manager = CreateGameManager(game);
            manager.SetGameSpeed(TickSpeed.Fast);

            GameFlowController.ApplyGameLaunchSpeed(manager, GameLaunchSpeed.Unchanged);

            Assert.AreEqual(TickSpeed.Fast, manager.GetGameSpeed());
        }

        [TestCase(GameLaunchSpeed.Paused, TickSpeed.Paused)]
        [TestCase(GameLaunchSpeed.VerySlow, TickSpeed.VerySlow)]
        [TestCase(GameLaunchSpeed.Slow, TickSpeed.Slow)]
        [TestCase(GameLaunchSpeed.Medium, TickSpeed.Medium)]
        [TestCase(GameLaunchSpeed.Fast, TickSpeed.Fast)]
        public void ApplyGameLaunchSpeed_SelectedSpeed_SetsGameSpeed(
            GameLaunchSpeed launchSpeed,
            TickSpeed expected
        )
        {
            GameRoot game = TestGame.Create(new GameConfig());
            GameManager manager = CreateGameManager(game);

            GameFlowController.ApplyGameLaunchSpeed(manager, launchSpeed);

            Assert.AreEqual(expected, manager.GetGameSpeed());
        }

        [Test]
        public void LoadGameAsync_MissingFileName_ThrowsInvalidOperationException()
        {
            string originalFileName = GameLaunchContext.SaveFileName;
            try
            {
                GameLaunchContext.SaveFileName = null;

                Task load = (Task)InvokePrivate("LoadGameAsync", new object[] { null });

                Assert.ThrowsAsync<InvalidOperationException>(async () => await load);
            }
            finally
            {
                GameLaunchContext.SaveFileName = originalFileName;
            }
        }

        [Test]
        public void PlayFactionIntroAsync_NullFaction_ThrowsInvalidOperationException()
        {
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() =>
                InvokePrivate("PlayFactionIntroAsync", new object[] { null })
            );

            Assert.IsInstanceOf<InvalidOperationException>(exception.InnerException);
        }

        [Test]
        public void PlayFactionIntroAsync_IntroDisabled_ReturnsCompletedTask()
        {
            bool original = GameLaunchContext.PlayIntroCutscene;
            GameLaunchContext.PlayIntroCutscene = false;
            Task task;
            try
            {
                task = (Task)InvokePrivate("PlayFactionIntroAsync", new object[] { new Faction() });
            }
            finally
            {
                GameLaunchContext.PlayIntroCutscene = original;
            }

            Assert.IsTrue(task.IsCompletedSuccessfully);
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
                typeof(GameFlowController)
                    .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(_controller);
        }

        /// <summary>
        /// Sets field.
        /// </summary>
        /// <param name="fieldName">The field name.</param>
        /// <param name="value">The value.</param>
        private void SetField(string fieldName, object value)
        {
            typeof(GameFlowController)
                .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_controller, value);
        }

        /// <summary>
        /// Executes invoke private.
        /// </summary>
        /// <param name="methodName">The method name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <returns>The result of invoke private.</returns>
        private object InvokePrivate(string methodName, params object[] arguments)
        {
            return typeof(GameFlowController)
                .GetMethod(
                    methodName,
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic
                )
                .Invoke(_controller, arguments);
        }

        /// <summary>
        /// Creates a defender theme with a headquarters loss movie.
        /// </summary>
        /// <param name="defender">The faction whose movie is configured.</param>
        /// <returns>The themes used to select a headquarters cutscene.</returns>
        private static FactionThemeLibrary CreateHeadquartersThemeLibrary(Faction defender) =>
            new(
                new FactionThemes
                {
                    new FactionTheme { FactionInstanceID = "DEFAULT" },
                    new FactionTheme
                    {
                        FactionInstanceID = defender.InstanceID,
                        HeadquartersDestroyedCutscenePath = "defender-headquarters-destroyed",
                    },
                }
            );

        /// <summary>
        /// Creates default only theme library.
        /// </summary>
        /// <returns>The created default only theme library.</returns>
        private static FactionThemeLibrary CreateDefaultOnlyThemeLibrary()
        {
            return new FactionThemeLibrary(
                new FactionThemes { new FactionTheme { FactionInstanceID = "DEFAULT" } }
            );
        }

        /// <summary>
        /// Creates a game clock without composing an entire simulation session.
        /// </summary>
        /// <param name="game">The game graph controlled by the clock.</param>
        /// <returns>A game manager connected to a lightweight tick processor.</returns>
        private static GameManager CreateGameManager(GameRoot game)
        {
            return new GameManager(
                () => game,
                new GameTickProcessor((results, _, _, _) => new List<GameResult>(results), _ => { })
            );
        }
    }
}
