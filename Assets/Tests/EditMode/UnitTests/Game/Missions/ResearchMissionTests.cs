using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game.Missions
{
    [TestFixture]
    public class ResearchMissionTests
    {
        private GameRoot _game;
        private Faction _faction;
        private Planet _planet;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            GameConfig config = TestConfig.Create();
            _game = TestGame.Create(config);

            _faction = new Faction { InstanceID = "empire", DisplayName = "Empire" };
            _game.GetFactions().Add(_faction);

            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            _game.AttachNode(planetSector, _game.Galaxy);

            _planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 20,
                PositionX = 0,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int> { { "empire", 80 } },
            };
            _game.AttachNode(_planet, planetSector);
            _game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = "empire",
                    ProductionType = ManufacturingType.Ship,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _planet
            );
            _game.AttachNode(
                new Building
                {
                    InstanceID = "training",
                    OwnerInstanceID = "empire",
                    ProductionType = ManufacturingType.Troop,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _planet
            );
            _game.AttachNode(
                new Building
                {
                    InstanceID = "construction",
                    OwnerInstanceID = "empire",
                    ProductionType = ManufacturingType.Building,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _planet
            );
        }

        [Test]
        public void TryCreate_EnemyPlanet_ReturnsNull()
        {
            Officer officer = CreateOfficer();

            _planet.OwnerInstanceID = "rebels";

            Mission mission = MissionTestFactory.TryCreate(
                ResearchMission.MissionTypeID,
                _game,
                "empire",
                _planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                discipline: ResearchDiscipline.ShipDesign
            );

            Assert.IsNull(mission, "TryCreate should return null for an enemy planet");
        }

        [Test]
        public void TryCreate_ZeroResearchSkill_ReturnsNull()
        {
            Officer officer = CreateOfficer(shipSkill: 0);

            Mission mission = MissionTestFactory.TryCreate(
                ResearchMission.MissionTypeID,
                _game,
                "empire",
                _planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                discipline: ResearchDiscipline.ShipDesign
            );

            Assert.IsNull(mission);
        }

        [Test]
        public void TryCreate_ExhaustedDiscipline_ReturnsNull()
        {
            Officer officer = CreateOfficer();
            _faction.ResearchCatalog[ResearchDiscipline.ShipDesign] =
                new List<ResearchCatalogEntry>();

            Mission mission = MissionTestFactory.TryCreate(
                ResearchMission.MissionTypeID,
                _game,
                "empire",
                _planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                discipline: ResearchDiscipline.ShipDesign
            );

            Assert.IsNull(mission);
        }

        [Test]
        public void ResolveObjective_PositiveResearchSkillAndMinimumRoll_AwardsResearchCapacity()
        {
            Officer officer = CreateOfficer(shipSkill: 75);
            Mission mission = CreateMission(officer, ResearchDiscipline.ShipDesign);

            mission.ResolveObjective(_game, new FixedRNG(0.0));

            Assert.Greater(_faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign), 0);
        }

        [Test]
        public void ResolveObjective_Success_AwardsResearchCapacity()
        {
            Officer officer = CreateOfficer(shipSkill: 100);
            Mission mission = CreateMission(officer);

            int before = _faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign);
            mission.ResolveObjective(_game, new FixedRNG(0.0));
            int after = _faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign);

            Assert.Greater(after, before, "Successful research mission should award capacity");
        }

        [Test]
        public void ResolveObjective_RewardFundsMultipleOrders_EmitsEveryAdvancement()
        {
            _game.Config.Research.BaseResearchPoints = 5;
            _game.Config.Research.ResearchDiceRange = 0;
            SetupShipResearchCatalog(("Dreadnaught", 0, 0), ("Frigate", 1, 2), ("Cruiser", 2, 3));
            Officer officer = CreateOfficer(shipSkill: 100);
            Mission mission = CreateMission(officer);

            List<GameResult> results = mission.ResolveObjective(_game, new FixedRNG(0.0));

            List<ResearchAdvancedResult> advancements = results
                .OfType<ResearchAdvancedResult>()
                .ToList();
            CollectionAssert.AreEqual(
                new[] { 1, 2 },
                advancements.Select(advancement => advancement.ResearchOrder)
            );
            CollectionAssert.AreEqual(
                new[] { 3, 0 },
                advancements.Select(advancement => advancement.Capacity)
            );
            Assert.AreEqual(2, _faction.GetHighestUnlockedOrder(ResearchDiscipline.ShipDesign));
            Assert.AreEqual(1, results.OfType<ResearchExhaustedResult>().Count());
            Assert.AreEqual(
                MissionCompletionReason.ResearchBreakthrough,
                results.OfType<MissionCompletedResult>().Single().CompletionReason
            );
        }

        [Test]
        public void ResolveObjective_ReducedResearchSpeed_DelaysMissionResearchUnlock()
        {
            _game.Summary.CustomSettings = new CustomGameSettings
            {
                AIDifficultyModifiers = new DifficultyModifiers { ResearchSpeedPercent = 50 },
            };
            _game.Config.Research.BaseResearchPoints = 2;
            _game.Config.Research.ResearchDiceRange = 0;
            SetupShipResearchCatalog(("Dreadnaught", 0, 0), ("Frigate", 1, 2));
            Mission mission = CreateMission(CreateOfficer(shipSkill: 100));

            List<GameResult> results = mission.ResolveObjective(_game, new FixedRNG(0.0));

            Assert.IsEmpty(results.OfType<ResearchAdvancedResult>());
            Assert.AreEqual(0, _faction.GetHighestUnlockedOrder(ResearchDiscipline.ShipDesign));
            Assert.AreEqual(
                2,
                _faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign)
            );
        }

        [Test]
        public void ResolveObjective_Success_IncrementsMatchingResearchSkill()
        {
            Officer officer = CreateOfficer(shipSkill: 50);
            Mission mission = CreateMission(officer);

            mission.ResolveObjective(_game, new FixedRNG(0.0));

            Assert.AreEqual(
                51,
                officer.ShipResearch,
                "Successful research should improve the acting officer's matching research stat"
            );
        }

        [Test]
        public void ResolveObjective_Failure_NoCapacityAwarded()
        {
            Officer officer = CreateOfficer(shipSkill: 10);
            Mission mission = CreateMission(officer);

            mission.ResolveObjective(_game, new FixedRNG(0.99));

            Assert.AreEqual(
                0,
                _faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign)
            );
        }

        [Test]
        public void ResolveObjective_RollEqualsResearchChance_DoesNotAwardCapacity()
        {
            Officer officer = CreateOfficer(shipSkill: 50);
            Mission mission = CreateMission(officer);

            mission.ResolveObjective(_game, new FixedRNG(0.5));

            Assert.AreEqual(
                0,
                _faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign)
            );
            Assert.AreEqual(50, officer.ShipResearch);
        }

        [Test]
        public void ResolveObjective_ResearchTrait_UsesModifiedSuccessChance()
        {
            Officer officer = CreateOfficer(shipSkill: 40);
            officer.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition>
                {
                    ["research"] = new()
                    {
                        ID = "research",
                        Modifiers = new()
                        {
                            new()
                            {
                                Stat = OfficerTraitStat.ShipResearch,
                                Amount = 20,
                                Percent = 50,
                            },
                        },
                    },
                }
            );
            officer.GrantTrait("research", "event");
            Mission mission = CreateMission(officer);

            mission.ResolveObjective(_game, new FixedRNG(0.6));

            Assert.Greater(_faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign), 0);
            Assert.AreEqual(41, officer.ShipResearch);
        }

        [TestCase(40, 20, 0.5, 60, MissionOutcome.Success)]
        [TestCase(40, -20, 0.5, 20, MissionOutcome.Failed)]
        [TestCase(120, -20, 0.7, 80, MissionOutcome.Success)]
        [TestCase(120, -20, 0.9, 80, MissionOutcome.Failed)]
        public void ResolveObjective_MissionSuccessTrait_MatchesTheResearchEstimate(
            int skill,
            int points,
            double roll,
            double expectedProbability,
            MissionOutcome expectedOutcome
        )
        {
            _game.Config.Research.BaseResearchPoints = 1;
            Officer officer = CreateOfficer(shipSkill: skill);
            OfficerTraitDefinition trait = new()
            {
                ID = "mission-success",
                Modifiers = new()
                {
                    new() { Stat = OfficerTraitStat.OfficerMissionSuccessChance, Amount = points },
                },
            };
            officer.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );
            officer.Traits.Add(trait.ID);
            Mission mission = CreateMission(officer);

            double probability = mission.GetObjectiveSuccessProbability(new[] { officer }, _game);
            List<GameResult> results = mission.ResolveObjective(_game, new FixedRNG(roll));

            Assert.AreEqual(expectedProbability, probability, 0.001);
            Assert.AreEqual(
                expectedOutcome,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [Test]
        public void ResolveObjective_AfterResearchFacilityDestroyed_ContinuesResearch()
        {
            Officer officer = CreateOfficer(shipSkill: 100);
            Mission mission = CreateMission(officer);
            foreach (Building building in _planet.GetAllBuildings().ToList())
                _game.DetachNode(building);

            List<GameResult> results = mission.ResolveObjective(_game, new FixedRNG(0.0));

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Success, completed.Outcome);
            Assert.Greater(_faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign), 0);
        }

        [TestCase(ResearchDiscipline.ShipDesign, ManufacturingType.Ship)]
        [TestCase(ResearchDiscipline.TroopTraining, ManufacturingType.Troop)]
        [TestCase(ResearchDiscipline.FacilityDesign, ManufacturingType.Building)]
        public void TryCreate_WithOnlyOtherFacilityTypes_ReturnsNull(
            ResearchDiscipline discipline,
            ManufacturingType requiredFacilityType
        )
        {
            Officer officer = CreateOfficer(shipSkill: 100, troopSkill: 100, facilitySkill: 100);
            Building requiredFacility = _planet
                .GetProductionFacilities(requiredFacilityType)
                .Single();
            _game.DetachNode(requiredFacility);

            Mission mission = MissionTestFactory.TryCreate(
                ResearchMission.MissionTypeID,
                _game,
                "empire",
                _planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                discipline: discipline
            );

            Assert.IsNull(mission);
        }

        [Test]
        public void ResolveObjective_Failure_SkillUnchanged()
        {
            Officer officer = CreateOfficer(shipSkill: 10);
            Mission mission = CreateMission(officer);

            mission.ResolveObjective(_game, new FixedRNG(0.99));

            Assert.AreEqual(10, officer.ShipResearch, "Skill should not change on failure");
        }

        [Test]
        public void ResolveObjective_SecondParticipantSucceeds_AwardsResearchCapacity()
        {
            Officer firstOfficer = CreateOfficer(shipSkill: 10);
            Officer secondOfficer = new Officer
            {
                InstanceID = "off2",
                OwnerInstanceID = "empire",
                ShipResearch = 100,
            };
            _game.AttachNode(secondOfficer, _planet);

            Mission mission = MissionTestFactory.TryCreate(
                ResearchMission.MissionTypeID,
                _game,
                "empire",
                _planet,
                new List<IMissionParticipant> { firstOfficer, secondOfficer },
                new List<IMissionParticipant>(),
                discipline: ResearchDiscipline.ShipDesign
            );
            _game.AttachNode(mission, _planet);

            mission.ResolveObjective(_game, new FixedRNG(0.5));

            Assert.Greater(_faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign), 0);
            Assert.AreEqual(10, firstOfficer.ShipResearch);
            Assert.AreEqual(101, secondOfficer.ShipResearch);
        }

        [Test]
        public void ResolveObjective_TroopTrainingDiscipline_AwardsTroopCapacity()
        {
            Officer officer = CreateOfficer(troopSkill: 100);
            Mission mission = CreateMission(officer, ResearchDiscipline.TroopTraining);

            mission.ResolveObjective(_game, new FixedRNG(0.0));

            Assert.Greater(
                _faction.GetResearchCapacityRemaining(ResearchDiscipline.TroopTraining),
                0
            );
            Assert.AreEqual(
                0,
                _faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign)
            );
        }

        [Test]
        public void ResolveObjective_MaxSkillOfficer_AwardsResearchCapacity()
        {
            Officer officer = CreateOfficer(shipSkill: 100);
            Mission mission = CreateMission(officer);

            mission.ResolveObjective(_game, new FixedRNG(0.99));

            Assert.Greater(_faction.GetResearchCapacityRemaining(ResearchDiscipline.ShipDesign), 0);
        }

        [Test]
        public void ResolveObjective_Success_DoesNotIncrementLeadership()
        {
            Officer officer = CreateOfficer(shipSkill: 100);
            int leadershipBefore = officer.GetBaseRating(SkillRating.Leadership);
            Mission mission = CreateMission(officer);

            mission.ResolveObjective(_game, new FixedRNG(0.0));

            Assert.AreEqual(
                leadershipBefore,
                officer.GetBaseRating(SkillRating.Leadership),
                "Research missions should not increment Leadership"
            );
        }

        [Test]
        public void ShouldRepeatAfterCompletion_OwnedPlanet_ReturnsTrue()
        {
            Officer officer = CreateOfficer();
            Mission mission = CreateMission(officer);

            Assert.IsTrue(mission.ShouldRepeatAfterCompletion(_game));
        }

        [Test]
        public void ShouldRepeatAfterCompletion_PlanetLost_ReturnsFalse()
        {
            Officer officer = CreateOfficer();
            Mission mission = CreateMission(officer);

            _planet.OwnerInstanceID = "rebels";

            Assert.IsFalse(mission.ShouldRepeatAfterCompletion(_game));
        }

        [Test]
        public void ShouldRepeatAfterCompletion_AfterSuccess_ReturnsTrue()
        {
            Officer officer = CreateOfficer(shipSkill: 100);
            Mission mission = CreateMission(officer);

            mission.ResolveObjective(_game, new FixedRNG(0.0));

            Assert.IsTrue(
                mission.ShouldRepeatAfterCompletion(_game),
                "Mission should repeat after successful research"
            );
        }

        [Test]
        public void ShouldRepeatAfterCompletion_AfterFailure_ReturnsTrue()
        {
            Officer officer = CreateOfficer(shipSkill: 10);
            Mission mission = CreateMission(officer);

            mission.ResolveObjective(_game, new FixedRNG(0.99));

            Assert.IsTrue(
                mission.ShouldRepeatAfterCompletion(_game),
                "Mission should repeat after failed research"
            );
        }

        [Test]
        public void SerializeAndDeserialize_ShipDesignMission_RetainsAllProperties()
        {
            Mission mission = new ResearchMission
            {
                InstanceID = "MISSION1",
                OwnerInstanceID = "FACTION1",
                ConfigKey = "Research",
                DisplayName = "Ship Design",
                LocationInstanceID = "PLANET1",
                ParticipantRating = SkillRating.ShipResearch,
                Discipline = ResearchDiscipline.ShipDesign,
                HasInitiated = true,
                MaxProgress = 15,
                CurrentProgress = 7,
            };

            string xml = SerializationHelper.Serialize(mission);
            Mission deserialized = SerializationHelper.Deserialize<Mission>(xml);

            Assert.AreEqual("MISSION1", deserialized.InstanceID);
            Assert.AreEqual("FACTION1", deserialized.OwnerInstanceID);
            Assert.AreEqual("Research", deserialized.ConfigKey);
            Assert.AreEqual("Ship Design", deserialized.DisplayName);
            Assert.AreEqual("PLANET1", deserialized.LocationInstanceID);
            Assert.AreEqual(SkillRating.ShipResearch, deserialized.ParticipantRating);
            Assert.AreEqual(
                ResearchDiscipline.ShipDesign,
                ((ResearchMission)deserialized).Discipline
            );
            Assert.IsTrue(deserialized.HasInitiated);
            Assert.AreEqual(15, deserialized.MaxProgress);
            Assert.AreEqual(7, deserialized.CurrentProgress);
        }

        [Test]
        public void SerializeAndDeserialize_TroopTrainingMission_RetainsAllProperties()
        {
            Mission mission = new ResearchMission
            {
                InstanceID = "MISSION2",
                OwnerInstanceID = "FACTION1",
                ConfigKey = "Research",
                DisplayName = "Troop Training",
                LocationInstanceID = "PLANET1",
                Discipline = ResearchDiscipline.TroopTraining,
            };

            string xml = SerializationHelper.Serialize(mission);
            Mission deserialized = SerializationHelper.Deserialize<Mission>(xml);

            Assert.AreEqual("Research", deserialized.ConfigKey);
            Assert.AreEqual("Troop Training", deserialized.DisplayName);
            Assert.AreEqual(
                ResearchDiscipline.TroopTraining,
                ((ResearchMission)deserialized).Discipline
            );
        }

        [Test]
        public void SerializeAndDeserialize_FacilityDesignMission_RetainsAllProperties()
        {
            Mission mission = new ResearchMission
            {
                InstanceID = "MISSION3",
                OwnerInstanceID = "FACTION1",
                ConfigKey = "Research",
                DisplayName = "Facility Design",
                LocationInstanceID = "PLANET1",
                Discipline = ResearchDiscipline.FacilityDesign,
            };

            string xml = SerializationHelper.Serialize(mission);
            Mission deserialized = SerializationHelper.Deserialize<Mission>(xml);

            Assert.AreEqual("Research", deserialized.ConfigKey);
            Assert.AreEqual("Facility Design", deserialized.DisplayName);
            Assert.AreEqual(
                ResearchDiscipline.FacilityDesign,
                ((ResearchMission)deserialized).Discipline
            );
        }

        /// <summary>
        /// Sets up the faction's ship research catalog.
        /// </summary>
        /// <param name="technologies">The technologies to include by name, order, and difficulty.</param>
        private void SetupShipResearchCatalog(
            params (string name, int order, int difficulty)[] technologies
        )
        {
            IManufacturable[] templates = technologies
                .Select(technology =>
                    (IManufacturable)
                        new CapitalShip
                        {
                            DisplayName = technology.name,
                            ResearchOrder = technology.order,
                            ResearchDifficulty = technology.difficulty,
                            ManufacturingFactionInstanceIDs = new List<string> { "empire" },
                        }
                )
                .ToArray();
            _faction.RebuildResearchCatalog(templates);
        }

        /// <summary>
        /// Creates mission.
        /// </summary>
        /// <param name="officer">The officer.</param>
        /// <param name="discipline">The discipline.</param>
        /// <returns>The created mission.</returns>
        private Mission CreateMission(
            Officer officer,
            ResearchDiscipline discipline = ResearchDiscipline.ShipDesign
        )
        {
            Mission mission = MissionTestFactory.TryCreate(
                ResearchMission.MissionTypeID,
                _game,
                "empire",
                _planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                discipline: discipline
            );
            _game.AttachNode(mission, _planet);
            return mission;
        }

        /// <summary>
        /// Creates officer.
        /// </summary>
        /// <param name="shipSkill">The ship skill.</param>
        /// <param name="troopSkill">The troop skill.</param>
        /// <param name="facilitySkill">The facility skill.</param>
        /// <returns>The created officer.</returns>
        private Officer CreateOfficer(int shipSkill = 50, int troopSkill = 0, int facilitySkill = 0)
        {
            Officer officer = new Officer
            {
                InstanceID = "off1",
                OwnerInstanceID = "empire",
                ShipResearch = shipSkill,
                TroopResearch = troopSkill,
                FacilityResearch = facilitySkill,
            };
            _game.AttachNode(officer, _planet);
            return officer;
        }
    }
}
