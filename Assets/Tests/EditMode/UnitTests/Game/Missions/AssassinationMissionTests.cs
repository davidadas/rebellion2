using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.Game.Missions
{
    [TestFixture]
    public class AssassinationMissionTests
    {
        [Test]
        public void TryCreate_ValidTarget_ReturnsNotNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            game.AttachNode(target, enemyPlanet);

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );

            Assert.IsNotNull(
                mission,
                "TryCreate should succeed with a valid enemy officer on the target planet"
            );
            Assert.AreEqual("target", ((AssassinationMission)mission).TargetOfficerInstanceID);
        }

        [Test]
        public void TryCreate_TargetInTransit_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            target.Movement = TestMovement.Create();
            game.AttachNode(target, enemyPlanet);

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );

            Assert.IsNull(mission);
        }

        [Test]
        public void TryCreate_NullTarget_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                null,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                null
            );

            Assert.IsNull(mission, "TryCreate should return null when target is null");
        }

        [Test]
        public void TryCreate_NonPlanetTarget_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                officer,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                null
            );

            Assert.IsNull(mission, "TryCreate should return null when target is not a Planet");
        }

        [Test]
        public void TryCreate_NoValidTarget_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                null
            );

            Assert.IsNull(
                mission,
                "TryCreate should return null when no valid target officers exist"
            );
        }

        [Test]
        public void TryCreate_FriendlyOfficerAsTarget_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Officer friendly = EntityFactory.CreateOfficer("friendly", "empire");
            game.AttachNode(friendly, empirePlanet);

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                friendly
            );

            Assert.IsNull(
                mission,
                "TryCreate should return null when target belongs to the same faction"
            );
        }

        [Test]
        public void TryCreate_TargetAlreadyCaptured_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            target.IsCaptured = true;
            game.AttachNode(target, enemyPlanet);

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );

            Assert.IsNull(mission, "TryCreate should return null when target is already captured");
        }

        [Test]
        public void ResolveObjective_FirstHitSurvives_DoesNotAttemptSecondAssassin()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer firstAssassin,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            Officer secondAssassin = EntityFactory.CreateOfficer("second-assassin", "empire");
            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            target.IsMain = false;
            game.AttachNode(target, enemyPlanet);
            firstAssassin.SetBaseRating(SkillRating.Combat, 100);
            secondAssassin.SetBaseRating(SkillRating.Combat, 100);
            target.SetBaseRating(SkillRating.Combat, 0);
            int firstRating = firstAssassin.GetBaseRating(SkillRating.Combat);
            int secondRating = secondAssassin.GetBaseRating(SkillRating.Combat);
            game.Config.ProbabilityTables.Mission.Assassination = new Dictionary<int, int>
            {
                { 0, 100 },
                { 100, 100 },
            };
            game.Config.Assassination.KillProbability = 50;

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { firstAssassin, secondAssassin },
                new List<IMissionParticipant>(),
                target
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);
            while (!mission.IsComplete())
                mission.IncrementProgress();

            List<GameResult> results = mission.ResolveObjective(
                game,
                new SequenceRNG(intValues: new[] { 0, 0, 99 }, doubleValues: new[] { 0.0 })
            );

            Assert.AreEqual(1, results.OfType<OfficerInjuryChangedResult>().Count());
            Assert.IsEmpty(results.OfType<OfficerAssassinatedResult>());
            Assert.IsFalse(target.IsKilled);
            Assert.AreEqual(firstRating, firstAssassin.GetBaseRating(SkillRating.Combat));
            Assert.AreEqual(secondRating, secondAssassin.GetBaseRating(SkillRating.Combat));
            Assert.AreEqual(
                MissionOutcome.Failed,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [Test]
        public void TryCreate_TargetAlreadyKilled_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            target.IsKilled = true;
            game.AttachNode(target, enemyPlanet);

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );

            Assert.IsNull(mission, "TryCreate should return null when target is already killed");
        }

        [Test]
        public void TryCreate_TargetOnWrongPlanet_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Officer target = EntityFactory.CreateOfficer("target", "rebels");

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );

            Assert.IsNull(
                mission,
                "TryCreate should return null when target is not on the mission target planet"
            );
        }

        [Test]
        public void ResolveObjective_SpecialForcesSucceedsAndKillCheckPasses_CreditsSpecialForces()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            game.AttachNode(target, enemyPlanet);
            officer.SetBaseRating(SkillRating.Combat, 0);
            target.SetBaseRating(SkillRating.Combat, 0);
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                OwnerInstanceID = "empire",
            };
            specialForces.SetBaseRating(SkillRating.Combat, 100);
            game.Config.ProbabilityTables.Mission.Assassination = new Dictionary<int, int>
            {
                { 0, 0 },
                { 100, 100 },
            };

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer, specialForces },
                new List<IMissionParticipant>(),
                target
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            while (!mission.IsComplete())
                mission.IncrementProgress();

            List<GameResult> results = mission.ResolveObjective(game, new FixedRNG(0.0));

            Assert.IsTrue(
                results.Any(r => r is OfficerInjuryChangedResult),
                "Should produce OfficerInjuryChangedResult before kill"
            );

            OfficerAssassinatedResult killed = results.OfType<OfficerAssassinatedResult>().Single();
            Assert.AreEqual("target", killed.TargetOfficer.InstanceID);
            Assert.AreEqual(
                specialForces.InstanceID,
                killed.Assassin.InstanceID,
                "Assassin should be the participant whose attempt succeeded"
            );
            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Success, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.Success, completed.CompletionReason);
        }

        [Test]
        public void ResolveObjective_SuccessKillCheckFails_TargetSurvivesWithInjury()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            game.AttachNode(target, enemyPlanet);
            int originalCombat = officer.GetBaseRating(SkillRating.Combat);

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );
            game.Config.ProbabilityTables.Mission.Assassination = new Dictionary<int, int>
            {
                { 0, 100 },
            };
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            while (!mission.IsComplete())
                mission.IncrementProgress();

            List<GameResult> results = mission.ResolveObjective(
                game,
                new SequenceRNG(intValues: new[] { 0, 0, 99 }, doubleValues: new[] { 0.0 })
            );

            Assert.IsFalse(target.IsKilled, "Target should survive when kill check fails");
            Assert.Greater(target.InjuryPoints, 0, "Target should have injury points");
            Assert.IsTrue(
                results.Any(r => r is OfficerInjuryChangedResult),
                "Should produce OfficerInjuryChangedResult"
            );
            Assert.IsFalse(
                results.Any(r => r is OfficerKilledResult),
                "Should not produce OfficerKilledResult when target survives"
            );
            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.Failure, completed.CompletionReason);
            Assert.AreEqual(
                originalCombat,
                officer.GetBaseRating(SkillRating.Combat),
                "A hit that the target survives must not improve the assassin"
            );
        }

        [Test]
        public void ResolveObjective_MainCharacterHit_TargetSurvivesAndMissionFails()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            target.IsMain = true;
            game.AttachNode(target, enemyPlanet);
            game.Config.ProbabilityTables.Mission.Assassination = new Dictionary<int, int>
            {
                { 0, 100 },
            };
            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );
            game.AttachNode(mission, enemyPlanet);

            List<GameResult> results = mission.ResolveObjective(game, new FixedRNG(0));

            Assert.IsNotEmpty(results.OfType<OfficerInjuryChangedResult>());
            Assert.IsEmpty(results.OfType<OfficerKilledResult>());
            Assert.AreEqual(
                MissionOutcome.Failed,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [Test]
        public void ResolveObjective_MinorCharacterKilled_ImprovesSuccessfulAssassinCombat()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            game.AttachNode(target, enemyPlanet);
            int originalCombat = officer.GetBaseRating(SkillRating.Combat);
            game.Config.ProbabilityTables.Mission.Assassination = new Dictionary<int, int>
            {
                { 0, 100 },
            };
            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );
            game.AttachNode(mission, enemyPlanet);

            List<GameResult> results = mission.ResolveObjective(game, new FixedRNG(0));

            Assert.IsNotEmpty(results.OfType<OfficerKilledResult>());
            Assert.AreEqual(
                MissionOutcome.Success,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
            Assert.AreEqual(originalCombat + 1, officer.GetBaseRating(SkillRating.Combat));
        }

        [Test]
        public void ProcessTick_TargetAlreadyKilled_ReturnsFailed()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            game.AttachNode(target, enemyPlanet);

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            // Target is killed after mission creation but before execution
            target.IsKilled = true;

            MovementCommands movement = new MovementCommands(
                game,
                fog,
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands missionSystem = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.0),
                movement
            );

            List<GameResult> results = missionSystem.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().First();
            Assert.AreEqual(
                MissionOutcome.Failed,
                completed.Outcome,
                "Mission should fail when target is already killed before execution"
            );
        }

        [Test]
        public void ProcessTick_TargetMovedToDifferentPlanet_DoesNotRollOrImproveParticipant()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            // A second enemy planet the target can legally move to
            Planet anotherEnemyPlanet = new Planet
            {
                InstanceID = "another_enemy",
                OwnerInstanceID = "rebels",
                IsColonized = true,
            };
            game.AttachNode(
                anotherEnemyPlanet,
                game.GetSceneNodeByInstanceID<PlanetSector>("sector1")
            );

            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            game.AttachNode(target, enemyPlanet);

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);
            int originalCombat = officer.GetBaseRating(SkillRating.Combat);

            // Target moves to a different planet before mission executes
            game.MoveNode(target, anotherEnemyPlanet);

            MovementCommands movement = new MovementCommands(
                game,
                fog,
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands missionSystem = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );

            List<GameResult> results = missionSystem.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().First();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.TargetUnavailable, completed.CompletionReason);
            Assert.AreEqual(originalCombat, officer.GetBaseRating(SkillRating.Combat));
        }

        [Test]
        public void ResolveObjective_TargetRemovedFromScene_ReturnsFailed()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            game.AttachNode(target, enemyPlanet);

            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            game.DetachNode(target);

            while (!mission.IsComplete())
                mission.IncrementProgress();
            List<GameResult> results = mission.ResolveObjective(game, new FixedRNG(0.0));

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().First();
            Assert.AreEqual(
                MissionOutcome.Failed,
                completed.Outcome,
                "Mission should fail when target has left the scene before execution"
            );
        }

        [Test]
        public void RollParticipantSuccess_Default_SubtractsTargetCombatFromParticipantCombat()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            Officer target = EntityFactory.CreateOfficer("target", "rebels");
            game.AttachNode(target, enemyPlanet);
            officer.SetBaseRating(SkillRating.Combat, 80);
            target.SetBaseRating(SkillRating.Combat, 60);
            game.Config.ProbabilityTables.Mission.Assassination = new Dictionary<int, int>
            {
                { 0, 0 },
                { 20, 100 },
            };
            Mission mission = CreateAssassinationMission(
                game,
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                target
            );

            bool advantageSucceeded = mission.RollParticipantSuccess(
                officer,
                new FixedRNG(0.5),
                game
            );
            target.SetBaseRating(SkillRating.Combat, 80);
            bool equalCombatSucceeded = mission.RollParticipantSuccess(
                officer,
                new FixedRNG(0),
                game
            );

            Assert.IsTrue(advantageSucceeded);
            Assert.IsFalse(equalCombatSucceeded);
        }

        [Test]
        public void Serialize_RoundTrip_PreservesData()
        {
            Mission mission = new AssassinationMission
            {
                InstanceID = "MISSION1",
                OwnerInstanceID = "FACTION1",
                ConfigKey = "Assassination",
                DisplayName = "Assassination",
                LocationInstanceID = "PLANET1",
                ParticipantRating = SkillRating.Combat,
                TargetOfficerInstanceID = "OFFICER1",
                HasInitiated = true,
                MaxProgress = 2,
                CurrentProgress = 1,
            };

            string xml = SerializationHelper.Serialize(mission);
            Mission deserialized = SerializationHelper.Deserialize<Mission>(xml);

            Assert.AreEqual("MISSION1", deserialized.InstanceID);
            Assert.AreEqual("Assassination", deserialized.ConfigKey);
            Assert.AreEqual(
                "OFFICER1",
                ((AssassinationMission)deserialized).TargetOfficerInstanceID
            );
            Assert.AreEqual(SkillRating.Combat, deserialized.ParticipantRating);
            Assert.IsTrue(deserialized.HasInitiated);
            Assert.AreEqual(2, deserialized.MaxProgress);
            Assert.AreEqual(1, deserialized.CurrentProgress);
        }

        /// <summary>
        /// Creates assassination mission.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="target">The target.</param>
        /// <param name="mainParticipants">The main participants.</param>
        /// <param name="decoyParticipants">The decoy participants.</param>
        /// <param name="targetOfficer">The target officer.</param>
        /// <returns>The created assassination mission.</returns>
        private static Mission CreateAssassinationMission(
            GameRoot game,
            string ownerInstanceId,
            ISceneNode target,
            List<IMissionParticipant> mainParticipants,
            List<IMissionParticipant> decoyParticipants,
            Officer targetOfficer
        )
        {
            return MissionTestFactory.TryCreate(
                AssassinationMission.MissionTypeID,
                game,
                ownerInstanceId,
                target,
                mainParticipants,
                decoyParticipants,
                targetOfficer: targetOfficer
            );
        }
    }
}
