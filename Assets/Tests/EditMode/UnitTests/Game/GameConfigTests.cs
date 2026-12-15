using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game
{
    [TestFixture]
    public class GameConfigTests
    {
        [Test]
        [Category("RequiresMedia")]
        public void BattleSupport_AuthoredSettings_RetainSharedAndDifficultyWeights()
        {
            GameConfig.SpaceCombatSupportConfig config = TestContent
                .Data
                .GameConfig
                .SupportShift
                .BattleSupport;

            Assert.AreEqual(10, config.Divisor);
            Assert.AreEqual(100, config.LeadingFlat);
            Assert.AreEqual(400, config.HumanLeadingGapScale);
            Assert.AreEqual(3, config.AILeadingGapScaleByDifficulty.Count);
            Assert.AreEqual(200, config.AILeadingGapScaleByDifficulty[GameDifficulty.Easy]);
            Assert.AreEqual(150, config.AILeadingGapScaleByDifficulty[GameDifficulty.Medium]);
            Assert.AreEqual(100, config.AILeadingGapScaleByDifficulty[GameDifficulty.Hard]);
            Assert.AreEqual(0, config.TrailingFlat);
            Assert.AreEqual(100, config.TrailingGapScale);
            Assert.AreEqual(20, config.MagnitudeCap);
            Assert.AreEqual(101u, config.SupportThreshold);
        }

        [Test]
        public void CreateCopy_EditingBattleSupportWeights_DoesNotChangeSource()
        {
            GameConfig source = TestConfig.Create();
            source.SupportShift.BattleSupport = new GameConfig.SpaceCombatSupportConfig
            {
                HumanLeadingGapScale = 400,
                AILeadingGapScaleByDifficulty = { [GameDifficulty.Easy] = 200 },
            };
            string before = SerializationHelper.Serialize(source);

            GameConfig copy = source.CreateCopy();
            copy.SupportShift.BattleSupport.HumanLeadingGapScale = 999;
            copy.SupportShift.BattleSupport.AILeadingGapScaleByDifficulty[GameDifficulty.Easy] = 10;

            Assert.AreEqual(before, SerializationHelper.Serialize(source));
        }

        [Test]
        public void CreateCopy_ConfiguredRules_PreservesAllValues()
        {
            GameConfig source = CreateConfiguredRules();

            GameConfig copy = source.CreateCopy();

            Assert.AreEqual(
                SerializationHelper.Serialize(source),
                SerializationHelper.Serialize(copy)
            );
        }

        [Test]
        public void FiniteTorpedoDamage_AuthoredValue_RoundTrips()
        {
            GameConfig config = SerializationHelper.Deserialize<GameConfig>(
                "<GameConfig><Combat><SpaceCombat>"
                    + "<AutoResolveFiniteTorpedoDamage>0.263</AutoResolveFiniteTorpedoDamage>"
                    + "</SpaceCombat></Combat></GameConfig>"
            );
            Assert.AreEqual(0.263, config.Combat.SpaceCombat.AutoResolveFiniteTorpedoDamage);
            config.Combat.SpaceCombat.AutoResolveFiniteTorpedoDamage = 2.5;
            GameConfig restored = SerializationHelper.Deserialize<GameConfig>(
                SerializationHelper.Serialize(config)
            );
            Assert.AreEqual(2.5, restored.Combat.SpaceCombat.AutoResolveFiniteTorpedoDamage);
            Assert.AreEqual(
                2.5,
                config.CreateCopy().Combat.SpaceCombat.AutoResolveFiniteTorpedoDamage
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MergeRules_BlockadeOverlay_ReplacesWithdrawalPenalty(bool inherit)
        {
            string baseline =
                "<GameConfig><Blockade>"
                + "<CapitalShipWithdrawalPenaltyPercent>5</CapitalShipWithdrawalPenaltyPercent>"
                + "<FighterWithdrawalPenaltyPercent>2</FighterWithdrawalPenaltyPercent>"
                + "</Blockade></GameConfig>";
            string overlay =
                (inherit ? "<GameConfig Inherit=\"true\">" : "<GameConfig>")
                + "<Blockade><FighterWithdrawalPenaltyPercent>7</FighterWithdrawalPenaltyPercent>"
                + "</Blockade></GameConfig>";

            GameConfig config = SerializationHelper.Deserialize<GameConfig>(
                ContentXmlOverrides.MergeRules(baseline, overlay)
            );

            Assert.AreEqual(5, config.Blockade.CapitalShipWithdrawalPenaltyPercent);
            Assert.AreEqual(7, config.Blockade.FighterWithdrawalPenaltyPercent);
        }

        [Test]
        public void CreateCopy_EditingNestedRules_DoesNotChangeSource()
        {
            GameConfig source = CreateConfiguredRules();
            string before = SerializationHelper.Serialize(source);
            GameConfig copy = source.CreateCopy();

            copy.AI.Selection.TechnologyUtility.Building.Capability.Curve.Exponent += 1;
            copy.Captive.EscapeAttemptInterval.Minimum += 1;
            copy.Captive.EscapeTable.Clear();
            copy.Jedi.MissionEncounterPriorityOfficerInstanceIDs.Clear();
            copy.DifficultyModifiers[GameDifficulty.Hard].ManufacturingSpeedPercent += 1;
            copy.Movement.DistanceDivisor += 1;
            copy.Uprising.SuppressionRegiments.Clear();
            copy.Uprising.IncidentIntelligence.Clear();

            Assert.AreEqual(before, SerializationHelper.Serialize(source));
        }

        [Test]
        public void Serialize_ConfiguredIncidentIntelligence_PreservesCombinedCategories()
        {
            GameConfig config = TestConfig.Create();
            config.Uprising.IncidentIntelligence.Clear();
            config.Uprising.IncidentIntelligence.Add(
                PlanetIntelligenceCategory.Officers | PlanetIntelligenceCategory.SpecialForces
            );

            GameConfig loaded = SerializationHelper.Deserialize<GameConfig>(
                SerializationHelper.Serialize(config)
            );

            CollectionAssert.AreEqual(
                config.Uprising.IncidentIntelligence,
                loaded.Uprising.IncidentIntelligence
            );
        }

        [Test]
        public void Serialize_ConfiguredSuppressionRegiments_PreservesMappings()
        {
            GameConfig config = TestConfig.Create();
            config.Uprising.SuppressionRegiments.Clear();
            config.Uprising.SuppressionRegiments.Add("guard", "owner");
            string xml = SerializationHelper.Serialize(config);

            Assert.AreEqual(
                "owner",
                SerializationHelper.Deserialize<GameConfig>(xml).Uprising.SuppressionRegiments[
                    "guard"
                ]
            );
        }

        [Test]
        public void CreateCopy_OmittedRules_PreservesNullSettings()
        {
            GameConfig source = new GameConfig
            {
                AI = null,
                DifficultyModifiers = null,
                Movement = null,
            };

            GameConfig copy = source.CreateCopy();

            Assert.AreEqual(
                SerializationHelper.Serialize(source),
                SerializationHelper.Serialize(copy)
            );
        }

        [TestCase(0, ForceRankLabel.None)]
        [TestCase(9, ForceRankLabel.None)]
        [TestCase(10, ForceRankLabel.Novice)]
        [TestCase(19, ForceRankLabel.Novice)]
        [TestCase(20, ForceRankLabel.Trainee)]
        [TestCase(79, ForceRankLabel.Trainee)]
        [TestCase(80, ForceRankLabel.ForceStudent)]
        [TestCase(99, ForceRankLabel.ForceStudent)]
        [TestCase(100, ForceRankLabel.ForceKnight)]
        [TestCase(119, ForceRankLabel.ForceKnight)]
        [TestCase(120, ForceRankLabel.ForceMaster)]
        [TestCase(-1, ForceRankLabel.ForceMaster)]
        [TestCase(-32768, ForceRankLabel.ForceMaster)]
        [TestCase(65536, ForceRankLabel.None)]
        public void GetRankLabel_StoredRatingBoundary_UsesDisplayRepresentation(
            int forceRank,
            ForceRankLabel expected
        )
        {
            Assert.AreEqual(expected, TestConfig.Create().Jedi.GetRankLabel(forceRank));
        }

        /// <summary>
        /// Supplies mutable rules and collections for the configuration copy tests.
        /// </summary>
        /// <returns>An independent configuration for the test.</returns>
        private static GameConfig CreateConfiguredRules()
        {
            GameConfig config = new GameConfig();
            config.AI.Selection.TechnologyUtility.Building.Capability.Curve.Exponent = 2;
            config.Captive.EscapeAttemptInterval.Minimum = 3;
            config.Captive.EscapeTable.Add(0, 15);
            config.Jedi.MissionEncounterPriorityOfficerInstanceIDs.Add("test-officer");
            config.DifficultyModifiers.Add(
                GameDifficulty.Hard,
                new DifficultyModifiers { ManufacturingSpeedPercent = 125 }
            );
            config.Movement.DistanceDivisor = 4;
            config.Uprising.SuppressionRegiments.Add("test-guard", "test-faction");
            config.Uprising.IncidentIntelligence.Add(PlanetIntelligenceCategory.Officers);
            return config;
        }
    }
}
