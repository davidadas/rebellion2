using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game.Missions
{
    [TestFixture]
    public class JediTrainingMissionTests
    {
        private GameRoot _game;
        private Planet _planet;
        private Officer _trainer;
        private Officer _student;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
            _game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);

            _planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "rebels",
                IsColonized = true,
            };
            _game.AttachNode(_planet, planetSector);

            _trainer = CreateJedi("trainer", 120, isTrainer: true);
            _student = CreateJedi("student", 40);
        }

        [Test]
        public void GetObjectiveSuccessProbability_TrainerAndStudent_ReturnsTrainingProgressProbability()
        {
            JediTrainingMission mission = CreateMission();
            _game.Config.Jedi.TrainingCatchUpPercent = 100;
            int forceRankGap = _trainer.ForceRank - _student.ForceRank;
            double expectedProbability =
                (double)forceRankGap / 100 * forceRankGap / (forceRankGap + 1) * 100;

            double probability = mission.GetObjectiveSuccessProbability(
                new IMissionParticipant[] { _trainer, _student },
                _game
            );

            Assert.AreEqual(expectedProbability, probability, 0.0001);
        }

        [TestCase(0.0225, MissionOutcome.Success)]
        [TestCase(0.0275, MissionOutcome.Failed)]
        public void ResolveObjective_FractionalTrainingChance_MatchesTheEstimate(
            double roll,
            MissionOutcome expected
        )
        {
            _student.ForceValue = _trainer.ForceRank - 2;
            _game.Config.Jedi.TrainingCatchUpPercent = 100;
            OfficerTraitDefinition trait = new()
            {
                ID = "training",
                Modifiers = new()
                {
                    new() { Stat = OfficerTraitStat.OfficerMissionSuccessChance, Percent = 25 },
                },
            };
            _student.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );
            _student.Traits.Add(trait.ID);
            JediTrainingMission mission = CreateMission();

            double chance = mission.GetObjectiveSuccessProbability(
                new IMissionParticipant[] { _trainer, _student },
                _game
            );
            var results = mission.ResolveObjective(
                _game,
                new SequenceRNG(intValues: new[] { 0, 1 }, doubleValues: new[] { roll })
            );

            Assert.AreEqual(2.5 * 2 / 3, chance, 0.0001);
            Assert.AreEqual(expected, results.OfType<MissionCompletedResult>().Single().Outcome);
        }

        [Test]
        public void TryCreate_EnemyPlanet_ReturnsNull()
        {
            _planet.OwnerInstanceID = "empire";

            Assert.IsNull(CreateMission());
        }

        [Test]
        public void TryCreate_NoParticipants_ReturnsNull()
        {
            Assert.IsNull(CreateMission(new List<IMissionParticipant>()));
        }

        [Test]
        public void TryCreate_TrainerOnly_ReturnsNull()
        {
            Assert.IsNull(CreateMission(new List<IMissionParticipant> { _trainer }));
        }

        [Test]
        public void TryCreate_StudentOnly_ReturnsNull()
        {
            Assert.IsNull(CreateMission(new List<IMissionParticipant> { _student }));
        }

        [Test]
        public void TryCreate_NonOfficerParticipant_ReturnsNull()
        {
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "sf1",
                OwnerInstanceID = "rebels",
            };
            _game.AttachNode(specialForces, _planet);

            Assert.IsNull(
                CreateMission(new List<IMissionParticipant> { _trainer, _student, specialForces })
            );
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void TryCreate_StudentWithNonzeroForceRank_ReturnsMission(
            bool isForceSensitive,
            bool isForceEligible
        )
        {
            _student.IsForceSensitive = isForceSensitive;
            _student.IsForceEligible = isForceEligible;

            Assert.IsNotNull(CreateMission());
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void TryCreate_TrainerWithQualifiedForceRank_ReturnsMission(
            bool isForceSensitive,
            bool isForceEligible
        )
        {
            _trainer.IsForceSensitive = isForceSensitive;
            _trainer.IsForceEligible = isForceEligible;

            Assert.IsNotNull(CreateMission());
        }

        [Test]
        public void TryCreate_StudentWithZeroEffectiveForceRank_ReturnsNull()
        {
            _student.ForceTrainingAdjustment = -_student.ForceValue;

            Assert.IsNull(CreateMission());
        }

        [Test]
        public void TryCreate_TrainerBelowQualifiedThreshold_ReturnsNull()
        {
            _trainer.ForceValue = _game.Config.Jedi.ForceQualifiedThreshold - 1;

            Assert.IsNull(CreateMission());
        }

        [Test]
        public void TryCreate_ParticipantAtTrainerRank_ReturnsNull()
        {
            _student.ForceValue = _trainer.ForceRank;

            Assert.IsNull(CreateMission());
        }

        [Test]
        public void TryCreate_QualifiedParticipantBelowTrainer_ReturnsMission()
        {
            _student.ForceValue = _game.Config.Jedi.ForceQualifiedThreshold;

            Assert.IsNotNull(CreateMission());
        }

        [Test]
        public void TryCreate_FirstTrainerBelowAnotherParticipant_ReturnsNull()
        {
            Officer higherTrainer = CreateJedi("higher-trainer", 160, isTrainer: true);
            _trainer.RosterOrder = 10;
            higherTrainer.RosterOrder = 20;

            JediTrainingMission mission = CreateMission(
                new List<IMissionParticipant> { _trainer, _student, higherTrainer }
            );

            Assert.IsNull(mission);
        }

        [Test]
        public void TryCreate_FirstTrainerOutranksOtherParticipants_SelectsTrainerInRosterOrder()
        {
            Officer higherTrainer = CreateJedi("higher-trainer", 160, isTrainer: true);
            _trainer.RosterOrder = 20;
            higherTrainer.RosterOrder = 10;

            JediTrainingMission mission = CreateMission(
                new List<IMissionParticipant> { _trainer, _student, higherTrainer }
            );

            Assert.AreEqual(higherTrainer.InstanceID, mission.TrainerInstanceID);
        }

        [Test]
        public void TryCreate_ValidTeam_StoresSelectedTrainerAndTeam()
        {
            JediTrainingMission mission = CreateMission();

            Assert.AreEqual(_trainer.InstanceID, mission.TrainerInstanceID);
            Assert.AreEqual(_trainer, mission.Trainer);
            CollectionAssert.AreEqual(
                new IMissionParticipant[] { _trainer, _student },
                mission.GetMainParticipants().ToList()
            );
        }

        [Test]
        public void ResolveObjective_ClosestRankedStudentAttemptsFirst_TrainsOnlySuccessfulParticipant()
        {
            Officer secondStudent = CreateJedi("student2", 100);
            _student.ForceValue = 60;
            _student.DisplayImagePath = "student-default";
            _student.MessageImagePath = "student-message";
            _student.SetForceRankImageSet(
                ForceRankLabel.ForceStudent,
                new OfficerImageSet
                {
                    DisplayImagePath = "student-jedi",
                    MessageImagePath = "",
                    InjuredImagePath = "student-jedi-injured",
                }
            );
            secondStudent.DisplayImagePath = "other-default";
            secondStudent.SetForceRankImageSet(
                ForceRankLabel.ForceMaster,
                new OfficerImageSet { DisplayImagePath = "other-master" }
            );
            Assert.AreEqual("student-default", _student.GetImagePath(OfficerArtworkSlot.Display));
            JediTrainingMission mission = CreateMission(
                new List<IMissionParticipant> { _trainer, _student, secondStudent }
            );

            List<GameResult> results = mission.ResolveObjective(
                _game,
                new SequenceRNG(intValues: new[] { 0, 99, 0, 20 })
            );

            ForceTrainingResult training = results.OfType<ForceTrainingResult>().Single();
            Assert.AreEqual(_student, training.Officer);
            Assert.AreEqual(20, training.Progress);
            Assert.AreEqual(20, _student.ForceTrainingAdjustment);
            Assert.AreEqual(0, secondStudent.ForceTrainingAdjustment);
            Assert.AreEqual("student-jedi", _student.GetImagePath(OfficerArtworkSlot.Display));
            Assert.AreEqual("student-message", _student.GetImagePath(OfficerArtworkSlot.Message));
            Assert.AreEqual(
                "student-jedi-injured",
                _student.GetImagePath(OfficerArtworkSlot.Injured)
            );
            Assert.AreEqual(
                "student-default",
                _student.GetDefaultImageSet().GetPath(OfficerArtworkSlot.Display)
            );
            Assert.AreEqual(
                "other-default",
                secondStudent.GetImagePath(OfficerArtworkSlot.Display)
            );
            Assert.AreEqual(
                MissionOutcome.Success,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [Test]
        public void ResolveObjective_PassedTrainingRollWithZeroProgress_ReturnsFailedReport()
        {
            JediTrainingMission mission = CreateMission();

            List<GameResult> results = mission.ResolveObjective(
                _game,
                new SequenceRNG(intValues: new[] { 0, 0, 0 })
            );

            Assert.IsEmpty(results.OfType<ForceTrainingResult>());
            Assert.AreEqual(0, _student.ForceTrainingAdjustment);
            Assert.AreEqual(
                MissionOutcome.Failed,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [Test]
        public void ResolveObjective_EqualTrainingScores_AttemptsStudentsInRosterOrder()
        {
            Officer secondStudent = CreateJedi("student2", _student.ForceRank);
            _student.RosterOrder = 20;
            secondStudent.RosterOrder = 10;
            JediTrainingMission mission = CreateMission(
                new List<IMissionParticipant> { _trainer, _student, secondStudent }
            );

            List<GameResult> results = mission.ResolveObjective(
                _game,
                new SequenceRNG(intValues: new[] { 0, 0, 20, 99 })
            );

            ForceTrainingResult progress = results.OfType<ForceTrainingResult>().Single();
            Assert.AreEqual(secondStudent, progress.Officer);
            Assert.AreEqual(20, secondStudent.ForceTrainingAdjustment);
            Assert.AreEqual(0, _student.ForceTrainingAdjustment);
        }

        [Test]
        public void ResolveObjective_FailedTrainingRoll_ReturnsFailedReport()
        {
            JediTrainingMission mission = CreateMission();

            List<GameResult> results = mission.ResolveObjective(
                _game,
                new SequenceRNG(intValues: new[] { 0, 99 })
            );

            Assert.IsEmpty(results.OfType<ForceTrainingResult>());
            Assert.AreEqual(
                MissionOutcome.Failed,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [Test]
        public void ResolveObjective_ZeroCatchUpRange_DoesNotConsumeBonusRoll()
        {
            _game.Config.Jedi.TrainingCatchUpPercent = 0;
            JediTrainingMission mission = CreateMission();
            QueueRNG random = new QueueRNG(0, 0, 0.75);

            mission.ResolveObjective(_game, random);

            Assert.AreEqual(0.75, random.NextDouble());
            Assert.AreEqual(0, _student.ForceTrainingAdjustment);
        }

        [Test]
        public void ResolveObjective_TrainingProgress_DoesNotImproveDiplomacyRating()
        {
            int trainerDiplomacy = _trainer.GetBaseRating(SkillRating.Diplomacy);
            int studentDiplomacy = _student.GetBaseRating(SkillRating.Diplomacy);
            JediTrainingMission mission = CreateMission();

            mission.ResolveObjective(_game, new SequenceRNG(intValues: new[] { 0, 0, 20 }));

            Assert.AreEqual(trainerDiplomacy, _trainer.GetBaseRating(SkillRating.Diplomacy));
            Assert.AreEqual(studentDiplomacy, _student.GetBaseRating(SkillRating.Diplomacy));
        }

        [Test]
        public void GetAbortReason_TrainerCaptured_ReturnsFailure()
        {
            JediTrainingMission mission = CreateMission();
            _trainer.IsCaptured = true;

            Assert.AreEqual(MissionCompletionReason.Failure, mission.GetAbortReason(_game));
        }

        [Test]
        public void GetAbortReason_ParticipantKilled_ReturnsFailure()
        {
            JediTrainingMission mission = CreateMission();
            _student.IsKilled = true;

            Assert.AreEqual(MissionCompletionReason.Failure, mission.GetAbortReason(_game));
        }

        [Test]
        public void GetAbortReason_PlanetLost_ReturnsTargetUnavailable()
        {
            JediTrainingMission mission = CreateMission();
            _planet.OwnerInstanceID = "empire";

            Assert.AreEqual(
                MissionCompletionReason.TargetUnavailable,
                mission.GetAbortReason(_game)
            );
        }

        [Test]
        public void ShouldRepeatAfterCompletion_ValidAssignment_ReturnsFalse()
        {
            JediTrainingMission mission = CreateMission();

            Assert.IsFalse(mission.ShouldRepeatAfterCompletion(_game));
        }

        /// <summary>
        /// Creates jedi.
        /// </summary>
        /// <param name="instanceID">The instance id.</param>
        /// <param name="forceValue">The force value.</param>
        /// <param name="isTrainer">Whether is trainer.</param>
        /// <returns>The created jedi.</returns>
        private Officer CreateJedi(string instanceID, int forceValue, bool isTrainer = false)
        {
            Officer officer = EntityFactory.CreateOfficer(instanceID, "rebels");
            officer.IsForceSensitive = true;
            officer.IsJediTrainer = isTrainer;
            officer.IsForceEligible = true;
            officer.ForceValue = forceValue;
            _game.AttachNode(officer, _planet);
            return officer;
        }

        /// <summary>
        /// Creates mission.
        /// </summary>
        /// <param name="participants">The participants.</param>
        /// <param name="planet">The planet.</param>
        /// <returns>The created mission.</returns>
        private JediTrainingMission CreateMission(
            List<IMissionParticipant> participants = null,
            Planet planet = null
        )
        {
            participants ??= new List<IMissionParticipant> { _trainer, _student };
            planet ??= _planet;

            Mission mission = MissionTestFactory.TryCreate(
                JediTrainingMission.MissionTypeID,
                _game,
                "rebels",
                planet,
                participants,
                new List<IMissionParticipant>()
            );
            if (mission != null)
                _game.AttachNode(mission, planet);

            return mission as JediTrainingMission;
        }
    }
}
