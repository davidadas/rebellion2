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
        [TestCase(GameConfig.SpaceCombatSupportContext.FirstFactionEasy, 400, 200)]
        [TestCase(GameConfig.SpaceCombatSupportContext.FirstFactionMedium, 400, 150)]
        [TestCase(GameConfig.SpaceCombatSupportContext.FirstFactionHard, 400, 100)]
        [TestCase(GameConfig.SpaceCombatSupportContext.SecondFactionEasy, 200, 400)]
        [TestCase(GameConfig.SpaceCombatSupportContext.SecondFactionMedium, 150, 400)]
        [TestCase(GameConfig.SpaceCombatSupportContext.SecondFactionHard, 100, 400)]
        [TestCase(GameConfig.SpaceCombatSupportContext.Multiplayer, 400, 400)]
        [Category("RequiresMedia")]
        public void BattleSupport_AuthoredContext_RetainsCompleteSideParameters(
            GameConfig.SpaceCombatSupportContext context,
            int firstGapScale,
            int secondGapScale
        )
        {
            GameConfig.SpaceCombatSupportConfig config = TestContent
                .Data
                .GameConfig
                .SupportShift
                .BattleSupport;
            GameConfig.SpaceCombatSupportProfile profile = config.Profiles[context];

            Assert.AreEqual(7, config.Profiles.Count);
            Assert.AreEqual(10, profile.Divisor);
            Assert.AreEqual(firstGapScale, profile.FirstSide.LeadingGapScale);
            Assert.AreEqual(secondGapScale, profile.SecondSide.LeadingGapScale);
            foreach (
                GameConfig.SpaceCombatSupportSideConfig side in new[]
                {
                    profile.FirstSide,
                    profile.SecondSide,
                }
            )
            {
                Assert.AreEqual(100, side.LeadingFlat);
                Assert.AreEqual(0, side.TrailingFlat);
                Assert.AreEqual(100, side.TrailingGapScale);
                Assert.AreEqual(20, side.MagnitudeCap);
                Assert.AreEqual(101u, side.SupportThreshold);
            }
        }

        [Test]
        public void CreateCopy_EditingBattleSupportProfile_DoesNotChangeSource()
        {
            GameConfig source = TestConfig.Create();
            source.SupportShift.BattleSupport = new GameConfig.SpaceCombatSupportConfig
            {
                Profiles =
                {
                    [GameConfig.SpaceCombatSupportContext.FirstFactionEasy] =
                        new GameConfig.SpaceCombatSupportProfile
                        {
                            FirstSide = new GameConfig.SpaceCombatSupportSideConfig
                            {
                                LeadingGapScale = 100,
                            },
                        },
                },
            };
            string before = SerializationHelper.Serialize(source);

            GameConfig copy = source.CreateCopy();
            copy.SupportShift
                .BattleSupport
                .Profiles[GameConfig.SpaceCombatSupportContext.FirstFactionEasy]
                .FirstSide
                .LeadingGapScale = 999;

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
