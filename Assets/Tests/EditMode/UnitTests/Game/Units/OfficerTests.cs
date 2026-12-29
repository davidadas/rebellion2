using System;
using System.Collections.Generic;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using UnityEngine;

namespace Rebellion.Tests.Game.Units
{
    [TestFixture]
    public class OfficerTests
    {
        private GameResultBus _discoveryResults;
        private JediCommands _discoveryCommands;

        /// <summary>
        /// Disconnects the discovery observer used by the test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _discoveryCommands?.Dispose();
            _discoveryCommands = null;
            _discoveryResults = null;
        }

        [TestCase(79, false)]
        [TestCase(80, true)]
        [TestCase(81, true)]
        public void ForceValue_RankCrossesDiscoveryThreshold_UpdatesBeforeNextTick(
            int rank,
            bool expectedDiscovery
        )
        {
            (GameRoot game, Officer officer) = RegisterDiscoveryOfficer(50);

            officer.ForceValue = rank;
            _discoveryResults.Publish(new ForceExperienceResult { Officer = officer });

            Assert.AreEqual(expectedDiscovery, officer.IsDiscoveringForceUser);
            Assert.AreEqual(
                expectedDiscovery ? game.CurrentTick + 1 : 0,
                officer.NextForceDiscoveryTick
            );
        }

        [TestCase(29, false)]
        [TestCase(30, true)]
        [TestCase(31, true)]
        public void ForceTrainingAdjustment_RankCrossesDiscoveryThreshold_UpdatesBeforeNextTick(
            int adjustment,
            bool expectedDiscovery
        )
        {
            (GameRoot game, Officer officer) = RegisterDiscoveryOfficer(50);

            officer.ForceTrainingAdjustment = adjustment;
            _discoveryResults.Publish(new ForceTrainingResult { Officer = officer });

            Assert.AreEqual(expectedDiscovery, officer.IsDiscoveringForceUser);
            Assert.AreEqual(
                expectedDiscovery ? game.CurrentTick + 1 : 0,
                officer.NextForceDiscoveryTick
            );
        }

        [Test]
        public void IsCaptured_ActiveScanner_CancelsDiscoveryImmediately()
        {
            (_, Officer officer) = RegisterDiscoveryOfficer(80);

            officer.IsCaptured = true;
            _discoveryResults.Publish(
                new OfficerCaptureStateResult { TargetOfficer = officer, IsCaptured = true }
            );

            Assert.IsFalse(officer.IsDiscoveringForceUser);
            Assert.Zero(officer.NextForceDiscoveryTick);
        }

        [Test]
        public void IsCaptured_ReleasedScanner_ArmsFromActualReleaseTick()
        {
            (GameRoot game, Officer officer) = RegisterDiscoveryOfficer(80);
            officer.IsCaptured = true;
            _discoveryResults.Publish(
                new OfficerCaptureStateResult { TargetOfficer = officer, IsCaptured = true }
            );
            game.CurrentTick = 70;

            officer.IsCaptured = false;
            _discoveryResults.Publish(new OfficerCaptureStateResult { TargetOfficer = officer });

            Assert.IsTrue(officer.IsDiscoveringForceUser);
            Assert.AreEqual(71, officer.NextForceDiscoveryTick);
        }

        [Test]
        public void Movement_CompletedBetweenTicks_ArmsFromActualCompletionTick()
        {
            (GameRoot game, Officer officer) = RegisterDiscoveryOfficer(80);
            officer.Movement = TestMovement.Create();
            _discoveryResults.Publish(
                new GameObjectEnrouteActiveResult { GameObject = officer, IsActive = true }
            );
            game.CurrentTick = 70;

            officer.Movement = null;
            _discoveryResults.Publish(new UnitArrivedResult { Unit = officer });

            Assert.IsTrue(officer.IsDiscoveringForceUser);
            Assert.AreEqual(71, officer.NextForceDiscoveryTick);
        }

        [Test]
        public void IsEnabled_ReenabledScanner_ArmsFromActualTick()
        {
            (GameRoot game, Officer officer) = RegisterDiscoveryOfficer(80);
            game.SetNodeEnabled(officer, false);
            _discoveryResults.Publish(new SceneNodeActivationChangedResult { Node = officer });
            game.CurrentTick = 70;

            game.SetNodeEnabled(officer, true);
            _discoveryResults.Publish(
                new SceneNodeActivationChangedResult { Node = officer, IsActive = true }
            );

            Assert.IsTrue(officer.IsDiscoveringForceUser);
            Assert.AreEqual(71, officer.NextForceDiscoveryTick);
        }

        [Test]
        public void MoveNode_AssignedToMission_CancelsDiscoveryImmediately()
        {
            (GameRoot game, Officer officer) = RegisterDiscoveryOfficer(80);
            Mission mission = new SabotageMission { InstanceID = "mission" };

            game.AttachNode(mission, officer.GetParent());
            game.MoveNode(officer, mission);
            _discoveryResults.Publish(
                new MissionStartedResult
                {
                    Mission = mission,
                    Participants = new() { officer },
                }
            );

            Assert.IsFalse(officer.IsDiscoveringForceUser);
            Assert.Zero(officer.NextForceDiscoveryTick);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Movement_ContainingTransportCompletes_ArmsPassengerDiscovery(bool fleetTransit)
        {
            (GameRoot game, Officer officer) = RegisterDiscoveryOfficer(80);
            Fleet fleet = new() { InstanceID = "fleet" };
            CapitalShip ship = new()
            {
                InstanceID = "ship",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, officer.GetParent());
            game.AttachNode(ship, fleet);
            game.MoveNode(officer, ship);
            IMovable transport = fleetTransit ? fleet : ship;
            transport.Movement = TestMovement.Create();
            _discoveryResults.Publish(
                new GameObjectEnrouteActiveResult { GameObject = transport, IsActive = true }
            );
            Assert.IsFalse(officer.IsDiscoveringForceUser);
            game.CurrentTick = 70;

            transport.Movement = null;
            _discoveryResults.Publish(new UnitArrivedResult { Unit = transport });

            Assert.IsTrue(officer.IsDiscoveringForceUser);
            Assert.AreEqual(71, officer.NextForceDiscoveryTick);
        }

        [Test]
        public void IsEnabled_ContainingShipBecomesInactive_CancelsPassengerDiscovery()
        {
            (GameRoot game, Officer officer) = RegisterDiscoveryOfficer(80);
            CapitalShip ship = new()
            {
                InstanceID = "ship",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Fleet fleet = new() { InstanceID = "fleet" };
            game.AttachNode(fleet, officer.GetParent());
            game.AttachNode(ship, fleet);
            game.MoveNode(officer, ship);

            game.SetNodeEnabled(ship, false);
            _discoveryResults.Publish(new SceneNodeActivationChangedResult { Node = ship });

            Assert.IsFalse(officer.IsDiscoveringForceUser);
            Assert.Zero(officer.NextForceDiscoveryTick);
        }

        [TestCase(false, 79, false)]
        [TestCase(false, 80, true)]
        [TestCase(false, 81, true)]
        [TestCase(true, 79, false)]
        [TestCase(true, 80, true)]
        [TestCase(true, -1, false)]
        public void HealsFast_ForceRankThreshold_DoesNotRequireSensitivity(
            bool sensitive,
            int forceRank,
            bool expected
        )
        {
            Officer officer = RegisterHealingOfficer(
                new Officer { IsForceSensitive = sensitive, ForceValue = forceRank }
            );

            Assert.AreEqual(expected, officer.HealsFast());
        }

        [Test]
        public void HealsFast_NonzeroRankFallsBelowThreshold_ClearsEligibility()
        {
            Officer officer = RegisterHealingOfficer(new Officer { ForceValue = 80 });

            officer.ForceValue = 79;

            Assert.IsFalse(officer.HealsFast());
        }

        [Test]
        public void HealsFast_ConfigurationInjectedAfterRegistration_UsesInjectedRules()
        {
            GameRoot game = new();
            Officer officer = new() { InstanceID = "officer", ForceValue = 80 };
            game.AddSceneNodeByInstanceID(officer);
            GameConfig config = TestConfig.Create();
            config.Jedi.FastHealThreshold = 80;

            game.SetConfig(config);

            Assert.IsTrue(officer.HealsFast());
        }

        [Test]
        public void HealsFast_ConfigurationRebound_UsesCurrentThreshold()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Config.Jedi.FastHealThreshold = 80;
            Officer officer = new() { InstanceID = "officer", ForceValue = 79 };
            game.AddSceneNodeByInstanceID(officer);
            Assert.IsFalse(officer.HealsFast());
            GameConfig changed = TestConfig.Create();
            changed.Jedi.FastHealThreshold = 60;

            game.SetConfig(changed);

            Assert.IsTrue(officer.HealsFast());
        }

        [TestCase(32767, 32767)]
        [TestCase(32768, -32768)]
        [TestCase(65536, 0)]
        [TestCase(-32769, 32767)]
        public void ForceValue_SignedStorageBoundary_PreservesLowSixteenBits(
            int value,
            int expected
        )
        {
            Officer officer = new Officer { ForceValue = value };

            Assert.AreEqual(expected, officer.ForceValue);
        }

        [TestCase(32768, -32768)]
        [TestCase(-32769, 32767)]
        public void ForceTrainingAdjustment_SignedStorageBoundary_PreservesLowSixteenBits(
            int value,
            int expected
        )
        {
            Officer officer = new Officer { ForceTrainingAdjustment = value };

            Assert.AreEqual(expected, officer.ForceTrainingAdjustment);
        }

        [TestCase(32767, 1, -32768)]
        [TestCase(-32768, -1, 32767)]
        [TestCase(40, 10, 50)]
        public void ForceRank_TrainingAdjustedValue_UsesSignedSixteenBitSum(
            int experience,
            int training,
            int expected
        )
        {
            Officer officer = new Officer
            {
                ForceValue = experience,
                ForceTrainingAdjustment = training,
            };

            Assert.AreEqual(expected, officer.ForceRank);
        }

        [Test]
        public void Deserialize_HoldPositionConfiguration_ReadsSharedConditions()
        {
            Officer officer = SerializationHelper.Deserialize<Officer>(
                "<Officer><AIBehavior Type=\"HoldPosition\"><Conditionals>"
                    + "<HasParent UnitInstanceID=\"officer\" ParentInstanceID=\"planet\"/>"
                    + "</Conditionals></AIBehavior></Officer>"
            );

            Assert.AreEqual(OfficerAIBehaviorType.HoldPosition, officer.AIBehavior.Type);
            Assert.IsInstanceOf<HasParentConditional>(officer.AIBehavior.Conditionals[0]);
        }

        [Test]
        public void Serialize_AIBehaviorConfiguration_ExcludesContentFromSavedOfficer()
        {
            Officer officer = new() { AIBehavior = new OfficerAIBehavior() };

            string xml = SerializationHelper.Serialize(officer);

            StringAssert.DoesNotContain("AIBehavior", xml);
            Assert.IsNull(SerializationHelper.Deserialize<Officer>(xml).AIBehavior);
        }

        [TestCase(OfficerRank.None, "Han Solo")]
        [TestCase(OfficerRank.Commander, "Commander Solo")]
        [TestCase(OfficerRank.Admiral, "Admiral Solo")]
        [TestCase(OfficerRank.General, "General Solo")]
        public void GetDisplayName_CommandRank_ReturnsCommandQualifiedName(
            OfficerRank rank,
            string expected
        )
        {
            IGameEntity officer = new Officer { DisplayName = "Han Solo", CurrentRank = rank };

            Assert.AreEqual(expected, officer.GetDisplayName());
        }

        [Test]
        public void GetDisplayName_NameAlreadyIncludesCommandTitle_DoesNotRepeatTitle()
        {
            Officer officer = new Officer
            {
                DisplayName = "Admiral Ackbar",
                CurrentRank = OfficerRank.Admiral,
            };

            Assert.AreEqual("Admiral Ackbar", officer.GetDisplayName());
        }

        [Test]
        public void GetDisplayName_MultipartSurname_PreservesCompleteCommandName()
        {
            Officer officer = new Officer
            {
                DisplayName = "Garm Bel Iblis",
                CurrentRank = OfficerRank.General,
            };

            Assert.AreEqual("General Bel Iblis", officer.GetDisplayName());
        }

        [Test]
        public void GetDisplayName_WedgeAntilles_UsesSurnameCommandName()
        {
            Officer officer = new Officer
            {
                DisplayName = "Wedge Antilles",
                CurrentRank = OfficerRank.Commander,
            };

            Assert.AreEqual("Commander Antilles", officer.GetDisplayName());
        }

        [Test]
        public void IsMovable_OnActiveMission_ReturnsFalse()
        {
            Officer officer = new Officer { OwnerInstanceID = "rebels" };
            StubMission mission = new StubMission();
            mission.MaxProgress = 5;
            mission.CurrentProgress = 0; // IsComplete() == false
            officer.SetParent(mission);

            Assert.IsFalse(
                officer.IsMovable(),
                "Officer on an active mission should not be movable"
            );
        }

        [Test]
        public void IsMovable_OnCompletedMission_ReturnsTrue()
        {
            Officer officer = new Officer { OwnerInstanceID = "rebels" };
            StubMission mission = new StubMission();
            mission.MaxProgress = 1;
            mission.CurrentProgress = 1; // IsComplete() == true
            officer.SetParent(mission);

            Assert.IsTrue(officer.IsMovable(), "Officer on a completed mission should be movable");
        }

        [Test]
        public void IsMovable_WhenIdleAndNotOnMission_ReturnsTrue()
        {
            Officer officer = new Officer { Movement = null };
            bool isMovable = officer.IsMovable();
            Assert.IsTrue(isMovable);
        }

        [Test]
        public void IsMovable_WhenOnMission_ReturnsFalse()
        {
            StubMission mission = new StubMission();
            mission.MaxProgress = 5;
            mission.CurrentProgress = 0;
            Officer officer = new Officer { Movement = null };
            officer.SetParent(mission);
            bool isMovable = officer.IsMovable();
            Assert.IsFalse(isMovable);
        }

        [Test]
        public void GetBaseRating_ValidRating_ReturnsCorrectValue()
        {
            Officer officer = new Officer();
            officer.SetBaseRating(SkillRating.Diplomacy, 10);
            int ratingValue = officer.GetBaseRating(SkillRating.Diplomacy);
            Assert.AreEqual(10, ratingValue);
        }

        [Test]
        public void SetBaseRating_ValidRating_UpdatesValue()
        {
            Officer officer = new Officer();
            int updatedValue = officer.SetBaseRating(SkillRating.Combat, 15);
            Assert.AreEqual(15, updatedValue);
            Assert.AreEqual(15, officer.GetBaseRating(SkillRating.Combat));
        }

        [Test]
        public void GetEffectiveRating_Diplomacy_AppliesForceRankBonus()
        {
            Officer officer = new Officer { ForceValue = 20, ForceTrainingAdjustment = 10 };
            officer.SetBaseRating(SkillRating.Diplomacy, 50);

            Assert.AreEqual(65, officer.GetEffectiveRating(SkillRating.Diplomacy));
            Assert.AreEqual(50, officer.GetBaseRating(SkillRating.Diplomacy));
        }

        [Test]
        public void GetEffectiveRating_Espionage_AppliesForceRankBonus()
        {
            Officer officer = new Officer { ForceValue = 20, ForceTrainingAdjustment = 10 };
            officer.SetBaseRating(SkillRating.Espionage, 40);

            Assert.AreEqual(52, officer.GetEffectiveRating(SkillRating.Espionage));
            Assert.AreEqual(40, officer.GetBaseRating(SkillRating.Espionage));
        }

        [Test]
        public void GetEffectiveRating_Combat_AppliesForceRankBonusAndInjury()
        {
            Officer officer = new Officer
            {
                ForceValue = 20,
                ForceTrainingAdjustment = 10,
                InjuryPoints = 10,
            };
            officer.SetBaseRating(SkillRating.Combat, 50);

            Assert.AreEqual(55, officer.GetEffectiveRating(SkillRating.Combat));
            Assert.AreEqual(50, officer.GetBaseRating(SkillRating.Combat));
        }

        [Test]
        public void GetEffectiveRating_Combat_InjuryCannotGoBelowZero()
        {
            Officer officer = new Officer { InjuryPoints = 90 };
            officer.SetBaseRating(SkillRating.Combat, 50);

            Assert.AreEqual(0, officer.GetEffectiveRating(SkillRating.Combat));
        }

        [TestCase(SkillRating.Diplomacy)]
        [TestCase(SkillRating.Espionage)]
        [TestCase(SkillRating.Combat)]
        public void GetEffectiveRating_EnhancedValueExceedsSignedStorage_WrapsToSixteenBits(
            SkillRating rating
        )
        {
            Officer officer = new();
            officer.SetBaseRating(rating, 100);
            officer.ForceValue = short.MaxValue;

            Assert.AreEqual(-32669, officer.GetEffectiveRating(rating));
        }

        [TestCase(SkillRating.Diplomacy, 90)]
        [TestCase(SkillRating.Espionage, 90)]
        [TestCase(SkillRating.Combat, 80)]
        public void GetEffectiveRating_BaseRatingChangesAfterRead_UsesCurrentRating(
            SkillRating rating,
            int expected
        )
        {
            Officer officer = CreateForceRatingOfficer();
            officer.GetEffectiveRating(rating);

            officer.Ratings[rating] = 60;

            Assert.AreEqual(expected, officer.GetEffectiveRating(rating));
        }

        [Test]
        public void Serialize_ComputedOfficerRatings_DoesNotWriteDerivedValues()
        {
            Officer officer = RegisterHealingOfficer(CreateForceRatingOfficer());
            officer.GetEffectiveRating(SkillRating.Diplomacy);
            officer.GetEffectiveRating(SkillRating.Espionage);
            officer.GetEffectiveRating(SkillRating.Combat);
            officer.HealsFast();

            XElement xml = XElement.Parse(SerializationHelper.Serialize(officer));

            foreach (
                string field in new[]
                {
                    "EnhancedDiplomacy",
                    "EnhancedEspionage",
                    "EnhancedCombat",
                    "FastHealing",
                }
            )
                Assert.IsNull(xml.Element(field), field);
        }

        [Test]
        public void SerializeDeserialize_ForceRatings_RecomputesFromSavedInputs()
        {
            Officer officer = CreateForceRatingOfficer();

            Officer restored = SerializationHelper.Deserialize<Officer>(
                SerializationHelper.Serialize(officer)
            );

            Assert.AreEqual(75, restored.GetEffectiveRating(SkillRating.Diplomacy));
            Assert.AreEqual(60, restored.GetEffectiveRating(SkillRating.Espionage));
            Assert.AreEqual(65, restored.GetEffectiveRating(SkillRating.Combat));
        }

        [Test]
        public void GetEffectiveRating_Leadership_DoesNotApplyForceRankBonus()
        {
            Officer officer = new Officer { ForceValue = 50, ForceTrainingAdjustment = 50 };
            officer.SetBaseRating(SkillRating.Leadership, 40);

            Assert.AreEqual(40, officer.GetEffectiveRating(SkillRating.Leadership));
        }

        [Test]
        public void GetEffectiveRating_LeadershipTrait_AppliesConfiguredBonus()
        {
            Officer officer = CreateOfficerWithTrait(
                new OfficerTraitDefinition
                {
                    ID = "leadership",
                    Modifiers = new()
                    {
                        new() { Stat = OfficerTraitStat.Leadership, Percent = 50 },
                    },
                },
                "leadership"
            );
            officer.SetBaseRating(SkillRating.Leadership, 41);

            Assert.AreEqual(61, officer.GetEffectiveRating(SkillRating.Leadership));
        }

        [TestCase(SkillRating.Diplomacy, OfficerTraitStat.Diplomacy)]
        [TestCase(SkillRating.Espionage, OfficerTraitStat.Espionage)]
        [TestCase(SkillRating.Combat, OfficerTraitStat.Combat)]
        [TestCase(SkillRating.Leadership, OfficerTraitStat.Leadership)]
        [TestCase(SkillRating.ShipResearch, OfficerTraitStat.ShipResearch)]
        [TestCase(SkillRating.TroopResearch, OfficerTraitStat.TroopResearch)]
        [TestCase(SkillRating.FacilityResearch, OfficerTraitStat.FacilityResearch)]
        public void GetEffectiveRating_SignedModifiers_AdjustsEveryRatingWithoutChangingBase(
            SkillRating rating,
            OfficerTraitStat stat
        )
        {
            Officer officer = CreateOfficerWithTrait(
                new OfficerTraitDefinition
                {
                    ID = "veteran",
                    Modifiers = new()
                    {
                        new()
                        {
                            Stat = stat,
                            Amount = 10,
                            Percent = 25,
                        },
                        new()
                        {
                            Stat = stat,
                            Amount = -5,
                            Percent = -10,
                        },
                    },
                },
                "veteran"
            );
            officer.SetBaseRating(rating, 80);

            Assert.AreEqual(97, officer.GetEffectiveRating(rating));
            Assert.AreEqual(80, officer.GetBaseRating(rating));
        }

        [Test]
        public void GetEffectiveRating_MultipleTraits_AppliesPercentagesBeforeFlatAdjustments()
        {
            Officer officer = new();
            officer.SetBaseRating(SkillRating.Leadership, 43);
            officer.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition>
                {
                    ["first"] = new()
                    {
                        ID = "first",
                        Modifiers = new()
                        {
                            new()
                            {
                                Stat = OfficerTraitStat.Leadership,
                                Amount = 10,
                                Percent = 25,
                            },
                        },
                    },
                    ["second"] = new()
                    {
                        ID = "second",
                        Modifiers = new()
                        {
                            new() { Stat = OfficerTraitStat.Leadership, Percent = 25 },
                        },
                    },
                }
            );
            officer.GrantTrait("first", "event");
            officer.GrantTrait("second", "event");

            Assert.AreEqual(74, officer.GetEffectiveRating(SkillRating.Leadership));
        }

        [Test]
        public void GetEffectiveRating_CombatTraitsWithForceAndInjury_AppliesEachEffectOnce()
        {
            Officer officer = CreateOfficerWithTrait(
                new OfficerTraitDefinition
                {
                    ID = "combat",
                    Modifiers = new()
                    {
                        new()
                        {
                            Stat = OfficerTraitStat.Combat,
                            Amount = 10,
                            Percent = 50,
                        },
                    },
                },
                "combat"
            );
            officer.SetBaseRating(SkillRating.Combat, 40);
            officer.ForceValue = 50;
            officer.InjuryPoints = 15;

            Assert.AreEqual(75, officer.GetEffectiveRating(SkillRating.Combat));
        }

        [Test]
        public void RevokeTrait_FinalGrant_RestoresBaseRating()
        {
            Officer officer = CreateOfficerWithTrait(
                new OfficerTraitDefinition
                {
                    ID = "research",
                    Modifiers = new()
                    {
                        new()
                        {
                            Stat = OfficerTraitStat.ShipResearch,
                            Amount = 10,
                            Percent = 50,
                        },
                    },
                }
            );
            officer.SetBaseRating(SkillRating.ShipResearch, 40);
            officer.GrantTrait("research", "event");
            Assert.AreEqual(70, officer.GetEffectiveRating(SkillRating.ShipResearch));

            officer.RevokeTrait("research", "event");

            Assert.AreEqual(40, officer.GetEffectiveRating(SkillRating.ShipResearch));
        }

        [Test]
        public void GrantTrait_MultipleSources_DoesNotStackSameTrait()
        {
            Officer officer = CreateOfficerWithTrait(
                new OfficerTraitDefinition
                {
                    ID = "leadership",
                    Modifiers = new()
                    {
                        new() { Stat = OfficerTraitStat.Leadership, Percent = 50 },
                    },
                }
            );
            officer.SetBaseRating(SkillRating.Leadership, 40);

            Assert.IsTrue(officer.GrantTrait("leadership", "first-event"));
            Assert.IsTrue(officer.GrantTrait("leadership", "second-event"));

            Assert.AreEqual(60, officer.GetEffectiveRating(SkillRating.Leadership));
        }

        [Test]
        public void RevokeTrait_RemainingSource_PreservesTraitEffect()
        {
            Officer officer = CreateOfficerWithTrait(
                new OfficerTraitDefinition
                {
                    ID = "leadership",
                    Modifiers = new()
                    {
                        new() { Stat = OfficerTraitStat.Leadership, Percent = 50 },
                    },
                }
            );
            officer.SetBaseRating(SkillRating.Leadership, 40);
            officer.GrantTrait("leadership", "first-event");
            officer.GrantTrait("leadership", "second-event");

            Assert.IsTrue(officer.RevokeTrait("leadership", "first-event"));

            Assert.AreEqual(60, officer.GetEffectiveRating(SkillRating.Leadership));
        }

        [Test]
        public void GetPersonnelTravelTime_TravelTrait_AdjustsDuration()
        {
            Officer officer = CreateOfficerWithTrait(
                new OfficerTraitDefinition
                {
                    ID = "travel",
                    Modifiers = new()
                    {
                        new() { Stat = OfficerTraitStat.PersonnelTravelTime, Percent = -50 },
                    },
                },
                "travel"
            );

            Assert.AreEqual(50, officer.GetPersonnelTravelTime(100));
        }

        [TestCase(101, -50, 0, 50)]
        [TestCase(80, -25, -5, 55)]
        [TestCase(80, 25, 5, 105)]
        [TestCase(80, 0, -5, 75)]
        [TestCase(80, 0, 5, 85)]
        public void GetPersonnelTravelTime_SignedAdjustments_AppliesPercentageBeforeTicks(
            int baseTicks,
            int percent,
            int amount,
            int expectedTicks
        )
        {
            Officer officer = CreateOfficerWithTrait(
                new OfficerTraitDefinition
                {
                    ID = "travel",
                    Modifiers = new()
                    {
                        new()
                        {
                            Stat = OfficerTraitStat.PersonnelTravelTime,
                            Percent = percent,
                            Amount = amount,
                        },
                    },
                },
                "travel"
            );

            Assert.AreEqual(expectedTicks, officer.GetPersonnelTravelTime(baseTicks));
        }

        [Test]
        public void GetPersonnelTravelTime_MultipleModifiers_CombinesPercentagesBeforeRounding()
        {
            Officer officer = CreateOfficerWithTrait(
                new OfficerTraitDefinition
                {
                    ID = "travel",
                    Modifiers = new()
                    {
                        new()
                        {
                            Stat = OfficerTraitStat.PersonnelTravelTime,
                            Percent = -25,
                            Amount = -2,
                        },
                        new() { Stat = OfficerTraitStat.PersonnelTravelTime, Percent = -25 },
                    },
                },
                "travel"
            );

            Assert.AreEqual(48, officer.GetPersonnelTravelTime(101));
        }

        [Test]
        public void GetEffectiveRating_ShipResearch_DoesNotApplyForceRankBonus()
        {
            Officer officer = new Officer { ForceValue = 50, ForceTrainingAdjustment = 50 };
            officer.SetBaseRating(SkillRating.ShipResearch, 40);

            Assert.AreEqual(40, officer.GetEffectiveRating(SkillRating.ShipResearch));
        }

        [Test]
        public void IncrementBaseRating_WithForceBonus_IncrementsBaseRatingOnly()
        {
            Officer officer = new Officer { ForceValue = 50 };
            officer.SetBaseRating(SkillRating.Diplomacy, 40);

            officer.IncrementBaseRating(SkillRating.Diplomacy);

            Assert.AreEqual(41, officer.GetBaseRating(SkillRating.Diplomacy));
            Assert.AreEqual(61, officer.GetEffectiveRating(SkillRating.Diplomacy));
        }

        [Test]
        public void IsOnMission_WhenAssignedToMission_ReturnsTrue()
        {
            StubMission mission = new StubMission();
            Officer officer = new Officer();
            officer.SetParent(mission);
            bool isOnMission = officer.IsOnMission();
            Assert.IsTrue(isOnMission);
        }

        [Test]
        public void IsOnMission_WhenNotAssignedToMission_ReturnsFalse()
        {
            Officer officer = new Officer();
            bool isOnMission = officer.IsOnMission();
            Assert.IsFalse(isOnMission);
        }

        [Test]
        public void TryCapture_WhenStationary_SetsCaptureState()
        {
            Officer officer = new Officer();

            bool captured = officer.TryCapture(
                "captor",
                TestConfig.Create().Captive.EscapeAttemptInterval,
                0,
                new SequenceRNG(intValues: new[] { 48 }),
                canEscape: false
            );

            Assert.IsTrue(captured);
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual("captor", officer.CaptorInstanceID);
            Assert.IsFalse(officer.CanEscape);
        }

        [Test]
        public void TryCapture_NewNonEscapingCapture_ConsumesInitialIntervalBeforeCancellation()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Officer officer = new();
            FixedRandomProvider random = new(new[] { 0.25, 0.75 });

            officer.TryCapture(
                "captor",
                game.Config?.Captive?.EscapeAttemptInterval,
                game.CurrentTick,
                random,
                canEscape: false
            );

            Assert.IsTrue(officer.IsCaptured);
            Assert.IsFalse(officer.CanEscape);
            Assert.AreEqual(0, officer.NextEscapeAttemptTick);
            Assert.AreEqual(0.75, random.NextDouble());
        }

        [Test]
        public void TryCapture_EscapableOfficer_ArmsTimerBeforeReturning()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.CurrentTick = 100;
            game.Config.Captive.EscapeAttemptInterval.Minimum = 48;
            game.Config.Captive.EscapeAttemptInterval.Maximum = 108;
            Officer officer = new Officer();

            officer.TryCapture(
                "captor",
                game.Config?.Captive?.EscapeAttemptInterval,
                game.CurrentTick,
                new SequenceRNG(intValues: new[] { 108 })
            );

            Assert.AreEqual(208, officer.NextEscapeAttemptTick);
        }

        [Test]
        public void TryCapture_FixedEscapeInterval_DoesNotAdvanceRandomStream()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.CurrentTick = 100;
            game.Config.Captive.EscapeAttemptInterval.Minimum = 48;
            game.Config.Captive.EscapeAttemptInterval.Maximum = 48;
            Officer officer = new Officer();

            officer.TryCapture(
                "captor",
                game.Config?.Captive?.EscapeAttemptInterval,
                game.CurrentTick,
                new ThrowingRNG()
            );

            Assert.AreEqual(148, officer.NextEscapeAttemptTick);
        }

        [Test]
        public void TryCapture_ExistingEscapePermission_PreservesPendingTimer()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Officer officer = new Officer
            {
                IsCaptured = true,
                CanEscape = true,
                NextEscapeAttemptTick = 180,
            };

            officer.TryCapture(
                "captor",
                game.Config?.Captive?.EscapeAttemptInterval,
                game.CurrentTick,
                new ThrowingRNG()
            );

            Assert.AreEqual(180, officer.NextEscapeAttemptTick);
        }

        [Test]
        public void TryCapture_DisabledEscapePermission_CancelsPendingTimer()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Officer officer = new Officer { CanEscape = true, NextEscapeAttemptTick = 180 };

            officer.TryCapture(
                "captor",
                game.Config?.Captive?.EscapeAttemptInterval,
                game.CurrentTick,
                new ThrowingRNG(),
                canEscape: false
            );

            Assert.AreEqual(0, officer.NextEscapeAttemptTick);
        }

        [Test]
        public void TryCapture_AfterRelease_ArmsNewEscapeTimer()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Config.Captive.EscapeAttemptInterval.Minimum = 48;
            game.Config.Captive.EscapeAttemptInterval.Maximum = 108;
            Officer officer = new Officer();
            SequenceRNG random = new SequenceRNG(intValues: new[] { 48, 108 });
            officer.TryCapture(
                "captor",
                game.Config?.Captive?.EscapeAttemptInterval,
                game.CurrentTick,
                random
            );
            officer.ReleaseFromCaptivity();
            game.CurrentTick = 100;

            officer.TryCapture(
                "captor",
                game.Config?.Captive?.EscapeAttemptInterval,
                game.CurrentTick,
                random
            );

            Assert.AreEqual(208, officer.NextEscapeAttemptTick);
        }

        [Test]
        public void TryCapture_WithDirectMovement_RejectsCapture()
        {
            Officer officer = new Officer
            {
                DisplayName = "Test Officer",
                Movement = TestMovement.Create(),
            };
            bool captured = officer.TryCapture(
                "captor",
                TestConfig.Create().Captive.EscapeAttemptInterval,
                0,
                new ThrowingRNG()
            );

            Assert.IsFalse(captured);
            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.CaptorInstanceID);
        }

        [Test]
        public void TryCapture_AboardMovingFleet_RejectsCapture()
        {
            Officer officer = new Officer
            {
                DisplayName = "Test Officer",
                OwnerInstanceID = "owner",
            };
            CapitalShip ship = new CapitalShip { OwnerInstanceID = "owner" };
            Fleet fleet = new Fleet { OwnerInstanceID = "owner", Movement = TestMovement.Create() };
            officer.SetParent(ship);
            ship.SetParent(fleet);
            bool captured = officer.TryCapture(
                "captor",
                TestConfig.Create().Captive.EscapeAttemptInterval,
                0,
                new ThrowingRNG()
            );

            Assert.IsFalse(captured);
            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.CaptorInstanceID);
        }

        [Test]
        public void CreateCopy_BackgroundImagePath_PreservesOverride()
        {
            Officer officer = new Officer { BackgroundImagePath = "Pack/Art/officer-background" };

            Officer copy = (Officer)officer.CreateCopy();

            Assert.AreEqual(officer.BackgroundImagePath, copy.BackgroundImagePath);
        }

        [Test]
        public void SerializeDeserialize_Officer_PreservesAllData()
        {
            Officer originalOfficer = EntityFactory.CreateOfficer(
                "officer",
                "faction",
                canBetray: false,
                loyalty: 75
            );
            originalOfficer.IsMain = true;
            originalOfficer.RosterOrder = 7;
            originalOfficer.CurrentRank = OfficerRank.Admiral;
            originalOfficer.Ratings = new Dictionary<SkillRating, int>
            {
                { SkillRating.Espionage, 15 },
                { SkillRating.Leadership, 25 },
            };
            originalOfficer.Movement = null;
            originalOfficer.IsForceSensitive = true;
            originalOfficer.IsForceEligible = true;
            originalOfficer.ForceValue = 75;
            originalOfficer.ForceTrainingAdjustment = 10;
            originalOfficer.NextForceDiscoveryTick = 713;
            originalOfficer.ForceDiscoveryOrder = 4294967300L;
            originalOfficer.NextEscapeAttemptTick = 725;
            originalOfficer.MissionReturnParentInstanceID = "return-parent";
            originalOfficer.MissionReturnLocationInstanceID = "return-location";
            originalOfficer.DisplayImagePath = "default-display";
            originalOfficer.BindForceRules(TestConfig.Create().Jedi);
            originalOfficer.SetForceRankImageSet(
                ForceRankLabel.Trainee,
                new OfficerImageSet { DisplayImagePath = "trainee-display" }
            );
            originalOfficer.SetForceRankImageSet(
                ForceRankLabel.ForceStudent,
                new OfficerImageSet { DisplayImagePath = "student-display" }
            );
            originalOfficer.SetForceRankImageSet(
                ForceRankLabel.ForceKnight,
                new OfficerImageSet { DisplayImagePath = "knight-display" }
            );
            originalOfficer.SetForceRankImageSet(
                ForceRankLabel.ForceMaster,
                new OfficerImageSet { DisplayImagePath = "master-display" }
            );
            originalOfficer.Traits.Add("smuggler");
            originalOfficer.TraitGrants.Add(
                new OfficerTraitGrant { TraitID = "leadership", SourceID = "event" }
            );
            string xml = SerializationHelper.Serialize(originalOfficer);
            Officer deserializedOfficer = SerializationHelper.Deserialize<Officer>(xml);
            deserializedOfficer.BindForceRules(TestConfig.Create().Jedi);
            Officer copiedOfficer = (Officer)originalOfficer.CreateCopy();

            StringAssert.Contains("<CanBetray>False</CanBetray>", xml);
            StringAssert.Contains("<ImageSet", xml);
            StringAssert.Contains("<TraineeImageSet>", xml);
            StringAssert.Contains("<StudentImageSet>", xml);
            StringAssert.Contains("<KnightImageSet>", xml);
            StringAssert.Contains("<MasterImageSet>", xml);
            Assert.AreEqual(
                "student-display",
                deserializedOfficer.GetImagePath(OfficerArtworkSlot.Display)
            );
            Assert.AreEqual(
                "trainee-display",
                deserializedOfficer.GetFallbackImagePath(OfficerArtworkSlot.Display)
            );
            Assert.AreEqual(
                "student-display",
                copiedOfficer.GetImagePath(OfficerArtworkSlot.Display)
            );
            Assert.AreNotSame(originalOfficer.GetImageSet(), copiedOfficer.GetImageSet());
            copiedOfficer.ApplyImageSet(
                new OfficerImageSet { DisplayImagePath = "copied-override" }
            );
            Assert.AreEqual(
                "student-display",
                originalOfficer.GetImagePath(OfficerArtworkSlot.Display)
            );
            Assert.AreEqual(
                "copied-override",
                copiedOfficer.GetImagePath(OfficerArtworkSlot.Display)
            );
            Assert.AreEqual(
                "knight-display",
                copiedOfficer.GetForceRankImageSet(ForceRankLabel.ForceKnight).DisplayImagePath
            );
            Assert.AreEqual(
                "master-display",
                copiedOfficer.GetForceRankImageSet(ForceRankLabel.ForceMaster).DisplayImagePath
            );
            StringAssert.Contains("<Loyalty>75</Loyalty>", xml);
            Assert.AreEqual(713, deserializedOfficer.NextForceDiscoveryTick);
            Assert.AreEqual(4294967300L, deserializedOfficer.ForceDiscoveryOrder);
            CollectionAssert.AreEqual(originalOfficer.Traits, deserializedOfficer.Traits);
            Assert.AreEqual(1, deserializedOfficer.TraitGrants.Count);
            Assert.AreEqual("leadership", deserializedOfficer.TraitGrants[0].TraitID);
            Assert.AreEqual("event", deserializedOfficer.TraitGrants[0].SourceID);
            Assert.AreEqual(originalOfficer.IsMain, deserializedOfficer.IsMain, "IsMain mismatch");
            Assert.AreEqual(originalOfficer.RosterOrder, deserializedOfficer.RosterOrder);
            Assert.AreEqual(
                originalOfficer.CurrentRank,
                deserializedOfficer.CurrentRank,
                "CurrentRank mismatch"
            );
            Assert.AreEqual(
                originalOfficer.Movement,
                deserializedOfficer.Movement,
                "MovementStatus mismatch"
            );
            Assert.AreEqual(
                originalOfficer.IsForceSensitive,
                deserializedOfficer.IsForceSensitive,
                "IsForceSensitive mismatch"
            );
            Assert.AreEqual(
                originalOfficer.IsForceEligible,
                deserializedOfficer.IsForceEligible,
                "IsForceEligible mismatch"
            );
            Assert.AreEqual(
                originalOfficer.NextEscapeAttemptTick,
                deserializedOfficer.NextEscapeAttemptTick,
                "NextEscapeAttemptTick mismatch"
            );
            Assert.AreEqual(
                originalOfficer.ForceValue,
                deserializedOfficer.ForceValue,
                "ForceValue mismatch"
            );
            Assert.AreEqual(
                originalOfficer.ForceTrainingAdjustment,
                deserializedOfficer.ForceTrainingAdjustment,
                "ForceTrainingAdjustment mismatch"
            );
            Assert.AreEqual(
                originalOfficer.CanBetray,
                deserializedOfficer.CanBetray,
                "CanBetray mismatch"
            );
            Assert.AreEqual(
                originalOfficer.Loyalty,
                deserializedOfficer.Loyalty,
                "Loyalty mismatch"
            );
            Assert.AreEqual(
                originalOfficer.MissionReturnParentInstanceID,
                deserializedOfficer.MissionReturnParentInstanceID
            );
            Assert.AreEqual(
                originalOfficer.MissionReturnLocationInstanceID,
                deserializedOfficer.MissionReturnLocationInstanceID
            );
            Assert.AreEqual(25, deserializedOfficer.GetEffectiveRating(SkillRating.Leadership));
            Assert.AreEqual(
                originalOfficer.GetBaseRating(SkillRating.Espionage),
                deserializedOfficer.GetBaseRating(SkillRating.Espionage),
                "Espionage rating mismatch"
            );
            Assert.AreEqual(
                originalOfficer.GetBaseRating(SkillRating.Leadership),
                deserializedOfficer.GetBaseRating(SkillRating.Leadership),
                "Leadership rating mismatch"
            );
        }

        [Test]
        public void ShipResearch_SetAndGet_ReturnsCorrectValue()
        {
            Officer officer = new Officer();
            officer.ShipResearch = 50;
            Assert.AreEqual(50, officer.ShipResearch);
        }

        [Test]
        public void TroopResearch_SetAndGet_ReturnsCorrectValue()
        {
            Officer officer = new Officer();
            officer.TroopResearch = 30;
            Assert.AreEqual(30, officer.TroopResearch);
        }

        [Test]
        public void FacilityResearch_SetAndGet_ReturnsCorrectValue()
        {
            Officer officer = new Officer();
            officer.FacilityResearch = 40;
            Assert.AreEqual(40, officer.FacilityResearch);
        }

        [Test]
        public void IsRecruitable_SetToTrue_ReturnsTrue()
        {
            Officer officer = new Officer();
            officer.IsRecruitable = true;
            Assert.IsTrue(officer.IsRecruitable);
        }

        [Test]
        public void IsRecruitable_SetToFalse_ReturnsFalse()
        {
            Officer officer = new Officer();
            officer.IsRecruitable = false;
            Assert.IsFalse(officer.IsRecruitable);
        }

        [Test]
        public void IsCaptured_SetToTrue_ReturnsTrue()
        {
            Officer officer = new Officer();
            officer.IsCaptured = true;
            Assert.IsTrue(officer.IsCaptured);
        }

        [Test]
        public void IsCaptured_SetToFalse_ReturnsFalse()
        {
            Officer officer = new Officer();
            officer.IsCaptured = false;
            Assert.IsFalse(officer.IsCaptured);
        }

        [Test]
        public void TryAdjustLoyalty_BetrayableOfficer_ChangesAndClampsLoyalty()
        {
            Officer officer = EntityFactory.CreateOfficer(
                "officer",
                "faction",
                canBetray: true,
                loyalty: 75
            );

            Assert.IsTrue(officer.TryAdjustLoyalty(10));
            Assert.AreEqual(85, officer.Loyalty);
            Assert.IsTrue(officer.TryAdjustLoyalty(int.MaxValue));
            Assert.AreEqual(100, officer.Loyalty);
            Assert.IsTrue(officer.TryAdjustLoyalty(int.MinValue));
            Assert.AreEqual(0, officer.Loyalty);
            Assert.IsFalse(officer.TryAdjustLoyalty(-1));
            Assert.AreEqual(0, officer.Loyalty);
        }

        [Test]
        public void TryAdjustLoyalty_NonBetrayableOfficer_DoesNotChangeLoyalty()
        {
            Officer officer = EntityFactory.CreateOfficer(
                "officer",
                "faction",
                canBetray: false,
                loyalty: 75
            );

            Assert.IsFalse(officer.TryAdjustLoyalty(-10));
            Assert.AreEqual(75, officer.Loyalty);
        }

        [Test]
        public void CanPerformMission_AnyMissionTypeID_ReturnsTrue()
        {
            Officer officer = new Officer();

            Assert.IsTrue(officer.CanPerformMission(SabotageMission.MissionTypeID));
            Assert.IsTrue(officer.CanPerformMission(EspionageMission.MissionTypeID));
            Assert.IsTrue(officer.CanPerformMission(AssassinationMission.MissionTypeID));
        }

        [Test]
        public void GetVoicePath_ConfiguredEventPool_ReturnsConfiguredPath()
        {
            Officer officer = new Officer
            {
                VoiceSet = new OfficerVoiceSet
                {
                    PersonnelArrivedPaths = new List<string> { "configured" },
                },
            };

            Assert.AreEqual(
                "configured",
                officer.GetVoicePath(OfficerVoiceLineType.PersonnelArrived, null)
            );
        }

        /// <summary>
        /// Registers an officer with the configured game rules used by healing eligibility.
        /// </summary>
        /// <param name="officer">The officer whose healing eligibility is evaluated.</param>
        /// <param name="threshold">The configured minimum rank for fast healing.</param>
        /// <returns>The registered officer.</returns>
        private static Officer RegisterHealingOfficer(Officer officer, int threshold = 80)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Config.Jedi.FastHealThreshold = threshold;
            officer.InstanceID ??= "healing-officer";
            game.AddSceneNodeByInstanceID(officer);
            return officer;
        }

        /// <summary>
        /// Registers a trainer with a configured discovery threshold and a known campaign clock.
        /// </summary>
        /// <param name="rank">The trainer's initial Force rank.</param>
        /// <returns>The game and its registered trainer.</returns>
        private (GameRoot Game, Officer Officer) RegisterDiscoveryOfficer(int rank)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Config.Jedi.DiscoveringForceUserThreshold = 80;
            game.CurrentTick = 42;
            _discoveryResults = new GameResultBus();
            _discoveryCommands = new JediCommands(game, new FixedRNG());
            _discoveryCommands.Connect(_discoveryResults);
            Officer officer = new()
            {
                InstanceID = "discovery-officer",
                IsJediTrainer = true,
                ForceValue = rank,
            };
            PlanetSector sector = new() { InstanceID = "discovery-sector" };
            Planet planet = new() { InstanceID = "discovery-planet", IsColonized = true };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(officer, planet);
            _discoveryResults.Publish(new GameObjectCreatedResult { GameObject = officer });
            return (game, officer);
        }

        /// <summary>
        /// Creates an officer whose Force-adjusted ratings differ from their base values.
        /// </summary>
        /// <returns>The officer with a nonzero Force rank and an injury.</returns>
        private static Officer CreateForceRatingOfficer()
        {
            Officer officer = new();
            officer.SetBaseRating(SkillRating.Diplomacy, 50);
            officer.SetBaseRating(SkillRating.Espionage, 40);
            officer.SetBaseRating(SkillRating.Combat, 50);
            officer.ForceValue = 50;
            officer.InjuryPoints = 10;
            return officer;
        }

        /// <summary>
        /// Creates an officer connected to one trait definition for focused behavior tests.
        /// </summary>
        /// <param name="definition">The trait definition.</param>
        /// <param name="inherentTraitID">The optional inherent trait identifier.</param>
        /// <returns>The configured officer.</returns>
        private static Officer CreateOfficerWithTrait(
            OfficerTraitDefinition definition,
            string inherentTraitID = null
        )
        {
            Officer officer = new Officer();
            if (!string.IsNullOrEmpty(inherentTraitID))
                officer.Traits.Add(inherentTraitID);
            officer.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [definition.ID] = definition }
            );
            return officer;
        }

        [TestCase(0, "default-display")]
        [TestCase(10, "default-display")]
        [TestCase(20, "trainee-display")]
        [TestCase(80, "trainee-display")]
        [TestCase(100, "trainee-display")]
        [TestCase(120, "trainee-display")]
        public void GetImagePath_OnlyTraineeArtwork_SwitchesAtTraineeAndPersistsThroughMaster(
            int forceValue,
            string expected
        )
        {
            Officer officer = CreateForceArtworkOfficer(forceValue);
            officer.SetForceRankImageSet(
                ForceRankLabel.Trainee,
                new OfficerImageSet { DisplayImagePath = "trainee-display" }
            );

            Assert.AreEqual(expected, officer.GetImagePath(OfficerArtworkSlot.Display));
            Assert.AreEqual(forceValue >= 20, officer.UsesForceRankImageSet);
        }

        [TestCase(0, "default-display")]
        [TestCase(10, "default-display")]
        [TestCase(20, "default-display")]
        [TestCase(80, "student-display")]
        [TestCase(100, "knight-display")]
        [TestCase(120, "knight-display")]
        public void GetImagePath_StudentAndKnightArtwork_FollowsRankAndFallsBackFromMaster(
            int forceValue,
            string expected
        )
        {
            Officer officer = CreateForceArtworkOfficer(forceValue);
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceStudent,
                new OfficerImageSet { DisplayImagePath = "student-display" }
            );
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceKnight,
                new OfficerImageSet { DisplayImagePath = "knight-display" }
            );

            Assert.AreEqual(expected, officer.GetImagePath(OfficerArtworkSlot.Display));
            Assert.AreEqual(forceValue >= 80, officer.UsesForceRankImageSet);
        }

        [Test]
        public void GetImageSet_PartialTierOverrides_CascadesPerSlotAndCandidates()
        {
            Officer officer = CreateForceArtworkOfficer(120);
            officer.MessageImagePath = "default-message";
            officer.InjuredImagePath = "default-injured";
            officer.SetForceRankImageSet(
                ForceRankLabel.Trainee,
                new OfficerImageSet
                {
                    DisplayImagePath = "trainee-display",
                    MessageImagePath = "trainee-message",
                }
            );
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceKnight,
                new OfficerImageSet { DisplayImagePath = "knight-display" }
            );
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceMaster,
                new OfficerImageSet { InjuredImagePath = "master-injured" }
            );

            OfficerImageSet active = officer.GetImageSet();
            Assert.AreEqual("knight-display", active.DisplayImagePath);
            Assert.AreEqual("trainee-message", active.MessageImagePath);
            Assert.AreEqual("master-injured", active.InjuredImagePath);
            Assert.AreEqual(
                "trainee-display",
                officer.GetFallbackImagePath(OfficerArtworkSlot.Display)
            );
            Assert.AreEqual(
                "default-message",
                officer.GetFallbackImagePath(OfficerArtworkSlot.Message)
            );
            Assert.AreEqual(
                "default-injured",
                officer.GetFallbackImagePath(OfficerArtworkSlot.Injured)
            );
            CollectionAssert.AreEqual(
                new[] { "knight-display", "trainee-display", "default-display" },
                officer.GetImagePathCandidates(OfficerArtworkSlot.Display)
            );
        }

        [Test]
        public void GetImagePath_UndiscoveredForceUser_RemainsOnDefaultArtwork()
        {
            Officer officer = CreateForceArtworkOfficer(120);
            officer.IsForceEligible = false;
            officer.SetForceRankImageSet(
                ForceRankLabel.Trainee,
                new OfficerImageSet { DisplayImagePath = "trainee-display" }
            );

            Assert.AreEqual(ForceRankLabel.None, officer.GetActiveForceRankLabel());
            Assert.IsFalse(officer.UsesForceRankImageSet);
            Assert.AreEqual("default-display", officer.GetImagePath(OfficerArtworkSlot.Display));
        }

        [Test]
        public void ApplyImageSet_ScriptedOverride_UpdatesActiveTiersWithoutChangingHigherTiers()
        {
            Officer officer = CreateForceArtworkOfficer(80);
            officer.SetForceRankImageSet(
                ForceRankLabel.Trainee,
                new OfficerImageSet { DisplayImagePath = "trainee-display" }
            );
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceStudent,
                new OfficerImageSet { DisplayImagePath = "student-display" }
            );
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceKnight,
                new OfficerImageSet { DisplayImagePath = "knight-display" }
            );

            officer.ApplyImageSet(new OfficerImageSet { DisplayImagePath = "scripted-display" });

            Assert.AreEqual(
                "scripted-display",
                officer.GetDefaultImageSet().GetPath(OfficerArtworkSlot.Display)
            );
            Assert.AreEqual(
                "scripted-display",
                officer.GetForceRankImageSet(ForceRankLabel.Trainee).DisplayImagePath
            );
            Assert.AreEqual(
                "scripted-display",
                officer.GetForceRankImageSet(ForceRankLabel.ForceStudent).DisplayImagePath
            );
            Assert.AreEqual(
                "knight-display",
                officer.GetForceRankImageSet(ForceRankLabel.ForceKnight).DisplayImagePath
            );
        }

        /// <summary>
        /// Creates a revealed Force-sensitive officer bound to the checked-in rank thresholds.
        /// </summary>
        /// <param name="forceValue">The officer's numeric Force value.</param>
        /// <returns>The configured officer.</returns>
        private static Officer CreateForceArtworkOfficer(int forceValue)
        {
            Officer officer = new()
            {
                DisplayImagePath = "default-display",
                IsForceSensitive = true,
                IsForceEligible = true,
                ForceValue = forceValue,
            };
            officer.BindForceRules(TestConfig.Create().Jedi);
            return officer;
        }
    }
}
