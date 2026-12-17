using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Game.Missions
{
    [TestFixture]
    public class EspionageMissionTests
    {
        [Test]
        public void ResolveObjective_EnemyPlanetTarget_CapturesSnapshotForFaction()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            game.Config.Espionage.CoreSectorBonus = new GameConfig.RandomCountConfig();
            enemyPlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Faction empire = game.GetFactionByOwnerInstanceID("empire");
            Assert.IsTrue(
                empire.Fog.Snapshots.ContainsKey("sector1"),
                "Espionage success should capture a FOW snapshot for the faction"
            );
            CollectionAssert.AreEquivalent(
                new[] { enemyPlanet.InstanceID },
                RevealedPlanetIDs(empire)
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ResolveObjective_OwnPlanetIncomingRaid_RevealedOnlyOnSuccess(bool success)
        {
            var (game, empirePlanet, enemyPlanet, officer, _) = MissionSceneBuilder.Build();
            empirePlanet.VisitingFactionIDs.Add("empire");
            Starfighter raider = EntityFactory.CreateStarfighter("raider", "rebels");
            raider.ManufacturingStatus = ManufacturingStatus.Complete;
            raider.RaidOriginPlanetInstanceID = enemyPlanet.InstanceID;
            raider.Movement = TestMovement.Create(
                transitTicks: 10,
                movementGroupID: "raid",
                destinationPlanetInstanceID: empirePlanet.InstanceID
            );
            game.AttachNode(raider, empirePlanet);
            Mission mission = CreateMission(
                game,
                "empire",
                empirePlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.Config.ProbabilityTables.Mission.Espionage = new Dictionary<int, int>
            {
                { 0, success ? 100 : 0 },
                { 100, success ? 100 : 0 },
            };
            game.AttachNode(mission, empirePlanet);
            mission.Initiate(0);
            while (!mission.IsComplete())
                mission.IncrementProgress();
            List<GameResult> results = mission.ResolveObjective(game, new FixedRNG(0.5));

            Assert.AreEqual(
                success ? MissionOutcome.Success : MissionOutcome.Failed,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
            Faction defender = game.GetFactionByOwnerInstanceID("empire");
            Planet view = new FogOfWarQueries(game)
                .BuildFactionView(defender)
                .GetChildren<PlanetSector>()
                .SelectMany(sector => sector.GetChildren<Planet>())
                .Single(planet => planet.InstanceID == empirePlanet.InstanceID);
            Assert.AreEqual(success ? 1 : 0, view.GetChildren<Starfighter>().Count);
            if (success)
                Assert.AreEqual(raider.InstanceID, view.GetChildren<Starfighter>()[0].InstanceID);
        }

        [Test]
        public void ResolveObjective_EnemyPlanetTarget_CapturesCurrentPlanetContents()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            enemyPlanet.VisitingFactionIDs.Add("empire");
            Building building = new Building
            {
                InstanceID = "enemy_building",
                OwnerInstanceID = "rebels",
            };
            game.AttachNode(building, enemyPlanet);

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Faction empire = game.GetFactionByOwnerInstanceID("empire");
            PlanetSnapshot snapshot = empire.Fog.Snapshots["sector1"].Planets["enemy_planet"];
            Assert.IsTrue(snapshot.Buildings.Any(item => item.InstanceID == "enemy_building"));
        }

        [Test]
        public void ResolveObjective_EnemyPlanetTarget_RevealsEnemyMissions()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            enemyPlanet.VisitingFactionIDs.Add("empire");
            Mission enemyMission = EntityFactory.CreateMission(
                "enemy_mission",
                "rebels",
                enemyPlanet.InstanceID
            );
            game.AttachNode(enemyMission, enemyPlanet);

            Mission espionageMission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(espionageMission, enemyPlanet);
            espionageMission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(espionageMission, game);

            Faction empire = game.GetFactionByOwnerInstanceID("empire");
            PlanetSnapshot snapshot = empire.Fog.Snapshots["sector1"].Planets["enemy_planet"];
            Assert.AreEqual(1, snapshot.Missions.Count);
            Assert.AreEqual(enemyMission.InstanceID, snapshot.Missions[0].InstanceID);
        }

        [Test]
        public void ResolveObjective_CoreTarget_RevealsSameAllegianceCorePlanets()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            PlanetSector targetSector = enemyPlanet.GetParentOfType<PlanetSector>();
            targetSector.SectorType = PlanetSectorType.Core;
            AddSector(game, "core2", "core_planet2", PlanetSectorType.Core);
            AddSector(game, "core3", "core_planet3", PlanetSectorType.Core);
            AddSector(game, "rim1", "rim_planet1", PlanetSectorType.OuterRim);
            game.Config.Espionage.CoreSectorBonus = new GameConfig.RandomCountConfig
            {
                Base = 2,
                Spread = 0,
            };
            enemyPlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Faction empire = game.GetFactionByOwnerInstanceID("empire");
            CollectionAssert.AreEquivalent(
                new[] { "enemy_planet", "core_planet2", "core_planet3" },
                RevealedPlanetIDs(empire)
            );
        }

        [Test]
        public void ResolveObjective_CoreTarget_ReportsEveryAdditionalPlanetRevealed()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            enemyPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            PlanetSector corellian = AddSector(
                game,
                "core2",
                "core_planet2",
                PlanetSectorType.Core
            );
            corellian.DisplayName = "Corellian";
            PlanetSector sluis = AddSector(game, "core3", "core_planet3", PlanetSectorType.Core);
            sluis.DisplayName = "Sluis";
            game.Config.Espionage.CoreSectorBonus = new GameConfig.RandomCountConfig { Base = 2 };
            enemyPlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);
            while (!mission.IsComplete())
                mission.IncrementProgress();

            List<GameResult> results = mission.ResolveObjective(game, new FixedRNG(0.0));

            PlanetsRevealedResult intelligence = results.OfType<PlanetsRevealedResult>().Single();
            Assert.AreEqual(mission.InstanceID, intelligence.MissionInstanceID);
            CollectionAssert.AreEquivalent(
                new[] { "core_planet2", "core_planet3" },
                intelligence.AdditionalPlanets.Select(planet => planet.InstanceID)
            );
        }

        [Test]
        public void ResolveObjective_OuterRimTarget_DoesNotRevealBonusPlanets()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            enemyPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            AddSector(game, "core2", "core_planet2", PlanetSectorType.Core);
            game.Config.Espionage.CoreSectorBonus = new GameConfig.RandomCountConfig { Base = 10 };
            enemyPlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Faction empire = game.GetFactionByOwnerInstanceID("empire");
            CollectionAssert.AreEquivalent(new[] { "enemy_planet" }, RevealedPlanetIDs(empire));
        }

        [TestCase("empire")]
        [TestCase(null)]
        public void ResolveObjective_NonEnemyCoreTarget_DoesNotRevealBonusPlanets(
            string targetOwnerId
        )
        {
            var (game, _, enemyPlanet, officer, _) = MissionSceneBuilder.Build();
            enemyPlanet.OwnerInstanceID = targetOwnerId;
            enemyPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            AddSector(game, "core2", "core_planet2", PlanetSectorType.Core);
            game.Config.Espionage.CoreSectorBonus = new GameConfig.RandomCountConfig { Base = 10 };
            enemyPlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Faction empire = game.GetFactionByOwnerInstanceID("empire");
            CollectionAssert.AreEquivalent(new[] { "enemy_planet" }, RevealedPlanetIDs(empire));
        }

        [Test]
        public void ResolveObjective_EnemyHeadquartersTarget_CanRevealCoreAndOuterRimPlanets()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            empirePlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            Faction empire = game.GetFactionByOwnerInstanceID("empire");
            empire.HQInstanceID = empirePlanet.InstanceID;
            AddSector(game, "core2", "core_planet2", PlanetSectorType.Core, "empire");
            AddSector(game, "rim1", "rim_planet1", PlanetSectorType.OuterRim, "empire");
            AddSector(game, "neutral1", "neutral_planet1", PlanetSectorType.OuterRim, null);
            game.Config.Espionage.HeadquartersBonus = new GameConfig.RandomCountConfig
            {
                Base = 10,
            };
            empirePlanet.VisitingFactionIDs.Add("rebels");
            Officer rebelOfficer = EntityFactory.CreateOfficer("rebel_officer", "rebels");
            game.AttachNode(rebelOfficer, enemyPlanet);
            rebelOfficer.MissionReturnParentInstanceID = enemyPlanet.InstanceID;
            rebelOfficer.MissionReturnLocationInstanceID = enemyPlanet.InstanceID;

            Mission mission = CreateMission(
                game,
                "rebels",
                empirePlanet,
                new List<IMissionParticipant> { rebelOfficer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, empirePlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Faction rebels = game.GetFactionByOwnerInstanceID("rebels");
            CollectionAssert.AreEquivalent(
                new[] { "emp_planet", "core_planet2", "rim_planet1" },
                RevealedPlanetIDs(rebels)
            );
        }

        [Test]
        public void ResolveObjective_MobileHeadquartersTarget_CanRevealCoreAndOuterRimPlanets()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            enemyPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            AddSector(game, "core2", "core_planet2", PlanetSectorType.Core);
            AddSector(game, "rim1", "rim_planet1", PlanetSectorType.OuterRim);
            AddSector(game, "neutral1", "neutral_planet1", PlanetSectorType.OuterRim, null);
            Building headquarters = new Building
            {
                InstanceID = "rebel_headquarters",
                OwnerInstanceID = "rebels",
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(headquarters, enemyPlanet);
            Faction rebels = game.GetFactionByOwnerInstanceID("rebels");
            rebels.HQInstanceID = enemyPlanet.InstanceID;
            rebels.HeadquartersUnitInstanceID = headquarters.InstanceID;
            rebels.Settings.Headquarters.IsMobile = true;
            game.Config.Espionage.HeadquartersBonus = new GameConfig.RandomCountConfig
            {
                Base = 10,
            };
            enemyPlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Faction empire = game.GetFactionByOwnerInstanceID("empire");
            CollectionAssert.AreEquivalent(
                new[] { "enemy_planet", "core_planet2", "rim_planet1" },
                RevealedPlanetIDs(empire)
            );
        }

        [Test]
        public void ResolveObjective_MobileHeadquartersInTransit_UsesCoreSectorBonus()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            enemyPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            AddSector(game, "core2", "core_planet2", PlanetSectorType.Core);
            AddSector(game, "rim1", "rim_planet1", PlanetSectorType.OuterRim);
            Building headquarters = new Building
            {
                InstanceID = "rebel_headquarters",
                OwnerInstanceID = "rebels",
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(
                    transitTicks: 10,
                    ticksElapsed: 1,
                    destinationPlanetInstanceID: enemyPlanet.InstanceID
                ),
            };
            game.AttachNode(headquarters, enemyPlanet);
            Faction rebels = game.GetFactionByOwnerInstanceID("rebels");
            rebels.HQInstanceID = enemyPlanet.InstanceID;
            rebels.HeadquartersUnitInstanceID = headquarters.InstanceID;
            rebels.Settings.Headquarters.IsMobile = true;
            game.Config.Espionage.CoreSectorBonus = new GameConfig.RandomCountConfig { Base = 1 };
            game.Config.Espionage.HeadquartersBonus = new GameConfig.RandomCountConfig
            {
                Base = 10,
            };
            enemyPlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Faction empire = game.GetFactionByOwnerInstanceID("empire");
            CollectionAssert.AreEquivalent(
                new[] { "enemy_planet", "core_planet2" },
                RevealedPlanetIDs(empire)
            );
        }

        [Test]
        public void ResolveObjective_HeadquartersBuildingAwayFromCurrentHeadquarters_UsesCoreSectorBonus()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            enemyPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            AddSector(game, "core2", "core_planet2", PlanetSectorType.Core);
            AddSector(game, "rim1", "rim_planet1", PlanetSectorType.OuterRim);
            AddSector(game, "neutral1", "neutral_planet1", PlanetSectorType.OuterRim, null);
            Faction rebels = game.GetFactionByOwnerInstanceID("rebels");
            rebels.HQInstanceID = "different_planet";
            Building headquarters = new Building
            {
                InstanceID = "inactive_headquarters",
                OwnerInstanceID = "rebels",
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(headquarters, enemyPlanet);
            game.Config.Espionage.CoreSectorBonus = new GameConfig.RandomCountConfig { Base = 1 };
            game.Config.Espionage.HeadquartersBonus = new GameConfig.RandomCountConfig
            {
                Base = 10,
            };
            enemyPlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Faction empire = game.GetFactionByOwnerInstanceID("empire");
            CollectionAssert.AreEquivalent(
                new[] { "enemy_planet", "core_planet2" },
                RevealedPlanetIDs(empire)
            );
        }

        [Test]
        public void ResolveObjective_WithoutFogSystem_CompletesMission()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            enemyPlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Assert.IsTrue(mission.IsComplete());
        }

        [Test]
        public void ResolveObjective_PlanetBecameOwnedByMissionFaction_StillSucceeds()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            enemyPlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            // Planet changes hands before execution; espionage is still valid on any visited planet
            enemyPlanet.OwnerInstanceID = "empire";

            while (!mission.IsComplete())
                mission.IncrementProgress();
            List<GameResult> results = mission.ResolveObjective(game, new FixedRNG(0.0));

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().First();
            Assert.AreEqual(
                MissionOutcome.Success,
                completed.Outcome,
                "Espionage should still succeed when planet changed ownership before execution"
            );
        }

        [Test]
        public void ResolveObjective_ForeignPlanetTarget_ImprovesSuccessfulOfficerEspionageRating()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            enemyPlanet.VisitingFactionIDs.Add("empire");
            int ratingBefore = officer.GetBaseRating(SkillRating.Espionage);

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Assert.AreEqual(
                ratingBefore + 1,
                officer.GetBaseRating(SkillRating.Espionage),
                "Officer espionage rating should improve on successful espionage against another faction"
            );
        }

        [Test]
        public void ResolveObjective_MultipleOfficers_TriesNextOfficerWhenLowestScoreOfficerFails()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            enemyPlanet.VisitingFactionIDs.Add("empire");
            officer.SetBaseRating(SkillRating.Espionage, 0);
            Officer strongerOfficer = EntityFactory.CreateOfficer("o2", "empire");
            strongerOfficer.SetBaseRating(SkillRating.Espionage, 100);

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { strongerOfficer, officer },
                new List<IMissionParticipant>()
            );
            game.Config.ProbabilityTables.Mission.Espionage = new Dictionary<int, int>
            {
                { 0, 0 },
                { 100, 100 },
            };
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            while (!mission.IsComplete())
                mission.IncrementProgress();
            List<GameResult> results = mission.ResolveObjective(game, new FixedRNG(0));

            Assert.AreEqual(
                MissionOutcome.Success,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [Test]
        public void ResolveObjective_MultipleOfficersSucceed_StopsAfterFirstSuccess()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            enemyPlanet.VisitingFactionIDs.Add("empire");
            officer.SetBaseRating(SkillRating.Espionage, 50);
            Officer strongerOfficer = EntityFactory.CreateOfficer("o2", "empire");
            strongerOfficer.SetBaseRating(SkillRating.Espionage, 100);
            int officerRatingBefore = officer.GetBaseRating(SkillRating.Espionage);
            int strongerRatingBefore = strongerOfficer.GetBaseRating(SkillRating.Espionage);

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { strongerOfficer, officer },
                new List<IMissionParticipant>()
            );
            game.Config.ProbabilityTables.Mission.Espionage = new Dictionary<int, int>
            {
                { 0, 0 },
                { 50, 50 },
                { 100, 100 },
            };
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Assert.AreEqual(officerRatingBefore + 1, officer.GetBaseRating(SkillRating.Espionage));
            Assert.AreEqual(
                strongerRatingBefore,
                strongerOfficer.GetBaseRating(SkillRating.Espionage)
            );
        }

        [Test]
        public void ResolveObjective_DecoyParticipant_DoesNotImproveOfficerEspionageRating()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            enemyPlanet.VisitingFactionIDs.Add("empire");
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            int decoyRatingBefore = decoy.GetBaseRating(SkillRating.Espionage);

            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant> { decoy }
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Assert.AreEqual(
                decoyRatingBefore,
                decoy.GetBaseRating(SkillRating.Espionage),
                "Decoys should not improve from successful espionage execution"
            );
        }

        [Test]
        public void ResolveObjective_OwnPlanetTarget_DoesNotImproveOfficerEspionageRating()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            empirePlanet.VisitingFactionIDs.Add("empire");
            int ratingBefore = officer.GetBaseRating(SkillRating.Espionage);

            Mission mission = CreateMission(
                game,
                "empire",
                empirePlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, empirePlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Assert.AreEqual(
                ratingBefore,
                officer.GetBaseRating(SkillRating.Espionage),
                "Officer espionage rating should not improve on successful espionage against an owned planet"
            );
        }

        [Test]
        public void ResolveObjective_NeutralPlanetTarget_ImprovesOfficerEspionageRating()
        {
            var (game, _, enemyPlanet, officer, _) = MissionSceneBuilder.Build();
            enemyPlanet.OwnerInstanceID = null;
            enemyPlanet.VisitingFactionIDs.Add("empire");
            int ratingBefore = officer.GetBaseRating(SkillRating.Espionage);
            Mission mission = CreateMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            MissionSceneBuilder.RunToSuccess(mission, game);

            Assert.AreEqual(ratingBefore + 1, officer.GetBaseRating(SkillRating.Espionage));
        }

        [Test]
        public void TryCreate_NotVisitedPlanet_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            // empirePlanet has no VisitingFactionIDs; empire has not visited it
            Mission mission = CreateMission(
                game,
                "empire",
                empirePlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );

            Assert.IsNull(mission, "TryCreate should return null when planet has not been visited");
        }

        [Test]
        public void TryCreate_VisitedOwnPlanet_ReturnsNotNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            empirePlanet.VisitingFactionIDs.Add("empire");

            Mission mission = CreateMission(
                game,
                "empire",
                empirePlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );

            Assert.IsNotNull(
                mission,
                "TryCreate should succeed for a visited planet regardless of ownership"
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ShouldRepeatAfterCompletion_RepeatSelection_ReturnsSelection(bool repeatEnabled)
        {
            EspionageMission mission = new EspionageMission { IsRepeating = repeatEnabled };

            Assert.AreEqual(repeatEnabled, mission.ShouldRepeatAfterCompletion(null));
        }

        [Test]
        public void CreateCopy_RepeatingMission_PreservesRepeatSelection()
        {
            EspionageMission mission = new EspionageMission { IsRepeating = true };

            EspionageMission copy = (EspionageMission)mission.CreateCopy();

            Assert.IsTrue(copy.IsRepeating);
        }

        [Test]
        public void Serialize_RoundTrip_PreservesData()
        {
            Mission mission = new EspionageMission
            {
                InstanceID = "MISSION1",
                OwnerInstanceID = "FACTION1",
                ConfigKey = "Espionage",
                DisplayName = "Espionage",
                LocationInstanceID = "PLANET1",
                ParticipantRating = SkillRating.Espionage,
                HasInitiated = true,
                MaxProgress = 10,
                CurrentProgress = 5,
                DetectionResolved = true,
                PreObjectiveEncounterResolved = true,
                IsRepeating = true,
            };

            string xml = SerializationHelper.Serialize(mission);
            Mission deserialized = SerializationHelper.Deserialize<Mission>(xml);

            Assert.AreEqual("MISSION1", deserialized.InstanceID);
            Assert.AreEqual("Espionage", deserialized.ConfigKey);
            Assert.AreEqual("PLANET1", deserialized.LocationInstanceID);
            Assert.AreEqual(SkillRating.Espionage, deserialized.ParticipantRating);
            Assert.IsTrue(deserialized.HasInitiated);
            Assert.AreEqual(10, deserialized.MaxProgress);
            Assert.AreEqual(5, deserialized.CurrentProgress);
            Assert.IsTrue(deserialized.DetectionResolved);
            Assert.IsTrue(deserialized.PreObjectiveEncounterResolved);
            Assert.IsTrue(((EspionageMission)deserialized).IsRepeating);
        }

        /// <summary>
        /// Creates mission.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="owner">The owner.</param>
        /// <param name="target">The target.</param>
        /// <param name="main">The main.</param>
        /// <param name="decoy">The decoy.</param>
        /// <returns>The created mission.</returns>
        private static Mission CreateMission(
            GameRoot game,
            string owner,
            Planet target,
            List<IMissionParticipant> main,
            List<IMissionParticipant> decoy
        )
        {
            return MissionTestFactory.TryCreate(
                EspionageMission.MissionTypeID,
                game,
                owner,
                target,
                main,
                decoy
            );
        }

        /// <summary>
        /// Adds sector.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="sectorInstanceId">The sector instance id.</param>
        /// <param name="planetInstanceId">The planet instance id.</param>
        /// <param name="sectorType">The sector type.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <returns>The result of add sector.</returns>
        private static PlanetSector AddSector(
            GameRoot game,
            string sectorInstanceId,
            string planetInstanceId,
            PlanetSectorType sectorType,
            string ownerInstanceId = "rebels"
        )
        {
            PlanetSector sector = new PlanetSector
            {
                InstanceID = sectorInstanceId,
                SectorType = sectorType,
            };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(
                new Planet
                {
                    InstanceID = planetInstanceId,
                    OwnerInstanceID = ownerInstanceId,
                    IsColonized = true,
                },
                sector
            );
            return sector;
        }

        /// <summary>
        /// Executes revealed planet i ds.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <returns>The result of revealed planet i ds.</returns>
        private static List<string> RevealedPlanetIDs(Faction faction)
        {
            return faction
                .Fog.Snapshots.Values.SelectMany(snapshot => snapshot.Planets.Keys)
                .ToList();
        }
    }
}
