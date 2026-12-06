using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public sealed class SpaceCombatSupportConfigTests
    {
        [TestCase("first", GameDifficulty.Easy, 400, 200)]
        [TestCase("first", GameDifficulty.Medium, 400, 150)]
        [TestCase("first", GameDifficulty.Hard, 400, 100)]
        [TestCase("second", GameDifficulty.Easy, 200, 400)]
        [TestCase("second", GameDifficulty.Medium, 150, 400)]
        [TestCase("second", GameDifficulty.Hard, 100, 400)]
        public void TryResolveWeights_SavedLaunchSetup_AssignsHumanAndAIWeights(
            string launchFaction,
            GameDifficulty difficulty,
            int first,
            int second
        )
        {
            GameRoot game = CreateGame(launchFaction, difficulty);

            Assert.IsTrue(
                CreateConfig().TryResolveWeights(game, "first", "second", out var scales, out _)
            );
            Assert.AreEqual((first, second), scales);
        }

        [Test]
        public void TryResolveWeights_ChangedLocalFactionAndControllers_KeepsSavedHumanWeight()
        {
            GameRoot game = CreateGame("first", GameDifficulty.Hard);
            game.LocalPlayerFactionID = "second";
            game.SetFactionController("first", "computer", PlayerControllerType.AI);
            game.SetFactionController("second", "viewer", PlayerControllerType.Human);
            GameConfig.SpaceCombatSupportConfig config = CreateConfig();

            Assert.IsTrue(config.TryResolveWeights(game, "first", "second", out var scales, out _));
            Assert.AreEqual((400, 100), scales);
        }

        [TestCase("first")]
        [TestCase("second")]
        public void TryResolveWeights_RestoredMultiplayerIdentity_AppliesHumanWeightToBothFactions(
            string localFaction
        )
        {
            GameRoot game = CreateGame("unmapped-launch-faction", (GameDifficulty)99);
            game.Metadata.MultiplayerCampaign = new MultiplayerCampaignIdentity
            {
                HostUserID = "host",
                GuestUserID = "guest",
                HostFactionID = "first",
                GuestFactionID = "second",
            };
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(game)
            );
            restored.SetConfig(game.Config.CreateCopy());
            restored.LocalPlayerFactionID = localFaction;
            GameConfig.SpaceCombatSupportConfig config = CreateConfig();

            Assert.IsTrue(
                config.TryResolveWeights(restored, "first", "second", out var scales, out _)
            );
            Assert.AreEqual((400, 400), scales);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("third")]
        public void TryResolveWeights_UnsupportedLaunchFaction_RejectsEncounter(string faction)
        {
            GameRoot game = CreateGame(faction, GameDifficulty.Easy);

            Assert.IsFalse(
                CreateConfig().TryResolveWeights(game, "first", "second", out var scales, out _)
            );
            Assert.AreEqual((0, 0), scales);
        }

        [Test]
        public void TryResolveWeights_UnsupportedDifficulty_RejectsEncounter()
        {
            GameRoot game = CreateGame("first", (GameDifficulty)99);

            Assert.IsFalse(
                CreateConfig().TryResolveWeights(game, "first", "second", out var scales, out _)
            );
            Assert.AreEqual((0, 0), scales);
        }

        [Test]
        public void TryResolveWeights_MissingCampaignFaction_RejectsEncounter()
        {
            GameRoot game = CreateGame("first", GameDifficulty.Easy);
            game.GetFactions().RemoveAt(1);

            Assert.IsFalse(
                CreateConfig().TryResolveWeights(game, "first", "second", out var scales, out _)
            );
            Assert.AreEqual((0, 0), scales);
        }

        [TestCase("first", "")]
        [TestCase("first", "first")]
        [TestCase("first", "missing")]
        public void TryResolveWeights_InvalidBattleParticipants_RejectsEncounter(
            string attacker,
            string defender
        )
        {
            GameRoot game = CreateGame("first", GameDifficulty.Easy);
            Assert.IsFalse(
                CreateConfig().TryResolveWeights(game, attacker, defender, out var scales, out _)
            );
            Assert.AreEqual((0, 0), scales);
        }

        [Test]
        public void TryResolveWeights_ThreeCampaignFactions_OrdersTheTwoParticipants()
        {
            GameRoot game = CreateGame("third", GameDifficulty.Easy);
            game.GetFactions().Add(new Faction { InstanceID = "third" });

            Assert.IsTrue(
                CreateConfig().TryResolveWeights(game, "third", "second", out _, out var factions)
            );
            Assert.AreEqual("second", factions.First.InstanceID);
            Assert.AreEqual("third", factions.Second.InstanceID);
        }

        [Test]
        public void TryResolveWeights_MissingDifficulty_RejectsEncounter()
        {
            GameConfig.SpaceCombatSupportConfig config = CreateConfig();
            config.AILeadingGapScaleByDifficulty.Remove(GameDifficulty.Easy);

            Assert.IsFalse(
                config.TryResolveWeights(
                    CreateGame("first", GameDifficulty.Easy),
                    "first",
                    "second",
                    out _,
                    out _
                )
            );
        }

        [TestCase("divisor")]
        [TestCase("leading-flat")]
        [TestCase("human-scale")]
        [TestCase("ai-scales")]
        [TestCase("trailing-flat")]
        [TestCase("trailing-gap")]
        [TestCase("cap")]
        [TestCase("threshold")]
        public void TryResolveWeights_MissingRequiredInput_RejectsEncounter(string missing)
        {
            GameConfig.SpaceCombatSupportConfig config = CreateConfig();
            switch (missing)
            {
                case "divisor":
                    config.Divisor = null;
                    break;
                case "leading-flat":
                    config.LeadingFlat = null;
                    break;
                case "human-scale":
                    config.HumanLeadingGapScale = null;
                    break;
                case "ai-scales":
                    config.AILeadingGapScaleByDifficulty = null;
                    break;
                case "trailing-flat":
                    config.TrailingFlat = null;
                    break;
                case "trailing-gap":
                    config.TrailingGapScale = null;
                    break;
                case "cap":
                    config.MagnitudeCap = null;
                    break;
                case "threshold":
                    config.SupportThreshold = null;
                    break;
            }

            Assert.IsFalse(
                config.TryResolveWeights(
                    CreateGame("first", GameDifficulty.Easy),
                    "first",
                    "second",
                    out _,
                    out _
                )
            );
        }

        [Test]
        public void TryResolveWeights_ZeroDivisor_RejectsEncounter()
        {
            GameConfig.SpaceCombatSupportConfig config = CreateConfig();
            config.Divisor = 0;

            Assert.IsFalse(
                config.TryResolveWeights(
                    CreateGame("first", GameDifficulty.Easy),
                    "first",
                    "second",
                    out _,
                    out _
                )
            );
        }

        [Test]
        public void TryResolveWeights_ExplicitZeroWeights_PreservesAuthoredZeros()
        {
            GameConfig.SpaceCombatSupportConfig config = CreateConfig();
            config.HumanLeadingGapScale = 0;
            config.AILeadingGapScaleByDifficulty[GameDifficulty.Easy] = 0;

            Assert.IsTrue(
                config.TryResolveWeights(
                    CreateGame("first", GameDifficulty.Easy),
                    "first",
                    "second",
                    out var scales,
                    out _
                )
            );
            Assert.AreEqual((0, 0), scales);
        }

        [Test]
        public void CreateCopy_MissingInputs_PreservesMissingValues()
        {
            GameConfig.SpaceCombatSupportConfig source = new();

            GameConfig.SpaceCombatSupportConfig restored =
                SerializationHelper.Deserialize<GameConfig.SpaceCombatSupportConfig>(
                    SerializationHelper.Serialize(source.CreateCopy())
                );

            Assert.IsNull(restored.Divisor);
            Assert.IsNull(restored.HumanLeadingGapScale);
            Assert.IsEmpty(restored.AILeadingGapScaleByDifficulty);
        }

        [Test]
        public void Serialize_AllBattleSupportInputs_RoundTripsExactly()
        {
            GameConfig.SpaceCombatSupportConfig source = CreateConfig();
            string xml = SerializationHelper.Serialize(source);

            GameConfig.SpaceCombatSupportConfig restored =
                SerializationHelper.Deserialize<GameConfig.SpaceCombatSupportConfig>(xml);

            Assert.AreEqual(xml, SerializationHelper.Serialize(restored));
        }

        /// <summary>
        /// Creates a campaign whose live controllers are independent of saved setup.
        /// </summary>
        /// <param name="faction">The saved launch faction.</param>
        /// <param name="difficulty">The saved launch difficulty.</param>
        /// <returns>The campaign containing both authored strategic factions.</returns>
        private static GameRoot CreateGame(string faction, GameDifficulty difficulty)
        {
            GameRoot game = new()
            {
                Summary = new GameSummary { PlayerFactionID = faction, Difficulty = difficulty },
            };
            GameConfig rules = new();
            game.SetConfig(rules);
            game.GetFactions().Add(new Faction { InstanceID = "first" });
            game.GetFactions().Add(new Faction { InstanceID = "second" });
            return game;
        }

        /// <summary>
        /// Creates stock battle support weights for both human and AI participants.
        /// </summary>
        /// <returns>The authored battle support settings.</returns>
        private static GameConfig.SpaceCombatSupportConfig CreateConfig() =>
            new()
            {
                Divisor = 10,
                LeadingFlat = 100,
                HumanLeadingGapScale = 400,
                AILeadingGapScaleByDifficulty =
                {
                    [GameDifficulty.Easy] = 200,
                    [GameDifficulty.Medium] = 150,
                    [GameDifficulty.Hard] = 100,
                },
                TrailingFlat = 0,
                TrailingGapScale = 100,
                MagnitudeCap = 20,
                SupportThreshold = 101,
            };
    }
}
