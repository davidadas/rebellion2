using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game
{
    [TestFixture]
    public class GameConfigTests
    {
        [TestCase(false, 37)]
        [TestCase(true, 12)]
        public void Serialize_DeathStarCurve_PreservesMissingAndEmptyTables(
            bool empty,
            int expected
        )
        {
            GameConfig config = new();
            var tables = config.ProbabilityTables.Mission;
            tables.DefaultSuccessProbability = 12;
            tables.Sabotage[25] = 37;
            if (empty)
                tables.DeathStarSabotage = new();

            GameConfig restored = SerializationHelper.Deserialize<GameConfig>(
                SerializationHelper.Serialize(config.CreateCopy())
            );
            var saved = restored.ProbabilityTables.Mission;
            Assert.AreEqual(
                expected,
                saved.GetSuccessProbability(MissionTypeIDs.DeathStarSabotage, 25)
            );
            Assert.AreEqual(37, saved.GetSuccessProbability(MissionTypeIDs.Sabotage, 25));
        }

        [Test]
        public void GetTickConfig_DeathStarSabotage_UsesSabotageTiming()
        {
            GameConfig.MissionTickRangesConfig ranges = new();

            Assert.AreSame(ranges.Sabotage, ranges.GetTickConfig(MissionTypeIDs.DeathStarSabotage));
        }

        [TestCase(false, 0)]
        [TestCase(false, 1)]
        [TestCase(false, 2)]
        [TestCase(true, 1)]
        [TestCase(true, 2)]
        public void MergeRules_EmptyDeathStarCurve_UsesDefaultSuccessProbability(
            bool inherit,
            int inheritedEntries
        )
        {
            GameConfig defaults = TestConfig.Create();
            var odds = defaults.ProbabilityTables.Mission;
            odds.DefaultSuccessProbability = 17;
            odds.Sabotage = new() { [0] = 41 };
            odds.DeathStarSabotage = new();
            for (int i = 0; i < inheritedEntries; i++)
                odds.DeathStarSabotage[i] = 73;

            string rules =
                (inherit ? "<GameConfig Inherit='true'>" : "<GameConfig>")
                + "<ProbabilityTables><Mission><DeathStarSabotage/>"
                + "</Mission></ProbabilityTables></GameConfig>";
            GameConfig config = SerializationHelper.Deserialize<GameConfig>(
                ContentXmlOverrides.MergeRules(SerializationHelper.Serialize(defaults), rules)
            );

            var tables = config.ProbabilityTables.Mission;
            Assert.IsEmpty(tables.DeathStarSabotage);
            Assert.AreEqual(17, tables.GetSuccessProbability(MissionTypeIDs.DeathStarSabotage, 0));
            Assert.AreEqual(41, tables.GetSuccessProbability(MissionTypeIDs.Sabotage, 0));
        }

        [TestCase(false, false, 73)]
        [TestCase(false, true, 29)]
        [TestCase(true, false, 1)]
        public void MergeRules_SabotageOverride_RespectsDeathStarCurve(
            bool inherit,
            bool separateCurve,
            int expected
        )
        {
            string defaults = SerializationHelper.Serialize(TestConfig.Create());
            string rules =
                (inherit ? "<GameConfig Inherit='true'>" : "<GameConfig>")
                + "<ProbabilityTables><Mission>"
                + "<Sabotage><Entry><Key>0</Key><Value>73</Value></Entry></Sabotage>"
                + (
                    separateCurve
                        ? "<DeathStarSabotage><Entry><Key>0</Key><Value>29</Value></Entry></DeathStarSabotage>"
                        : string.Empty
                )
                + "</Mission></ProbabilityTables></GameConfig>";

            GameConfig config = SerializationHelper.Deserialize<GameConfig>(
                ContentXmlOverrides.MergeRules(defaults, rules)
            );

            var tables = config.ProbabilityTables.Mission;
            Assert.AreEqual(73, tables.Sabotage[0]);
            Assert.AreEqual(expected, tables.GetSuccessTable(MissionTypeIDs.DeathStarSabotage)[0]);
        }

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
            copy.ProbabilityTables.Mission.DeathStarSabotage.Clear();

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
            config.ProbabilityTables.Mission.DeathStarSabotage = new() { [0] = 1 };
            config.Uprising.SuppressionRegiments.Add("test-guard", "test-faction");
            config.Uprising.IncidentIntelligence.Add(PlanetIntelligenceCategory.Officers);
            return config;
        }
    }
}
