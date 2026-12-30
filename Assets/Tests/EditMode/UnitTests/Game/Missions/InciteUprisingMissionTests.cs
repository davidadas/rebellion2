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
    public class InciteUprisingMissionTests
    {
        [Test]
        public void RollParticipantSuccess_GarrisonedRegiment_DoesNotAffectScore()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            enemyPlanet.SetPopularSupport("empire", 40);
            Regiment regiment = new Regiment
            {
                InstanceID = "r1",
                OwnerInstanceID = "rebels",
                ManufacturingStatus = ManufacturingStatus.Complete,
                DefenseRating = 500,
            };
            game.AttachNode(regiment, enemyPlanet);

            Mission mission = CreateInciteUprisingMission(
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.Config.ProbabilityTables.Mission.InciteUprising = new Dictionary<int, int>
            {
                { -11, 0 },
                { -10, 100 },
            };
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            Assert.IsTrue(mission.RollParticipantSuccess(officer, new FixedRNG(0), game));
        }

        [Test]
        public void TryCreate_PlanetAlreadyInUprising_ReturnsMission()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();
            enemyPlanet.BeginUprising();

            Assert.IsNotNull(
                CreateInciteUprisingMission(
                    "empire",
                    enemyPlanet,
                    new List<IMissionParticipant> { officer },
                    new List<IMissionParticipant>()
                )
            );
        }

        [Test]
        public void TryCreate_UncolonizedEnemyPlanet_ReturnsNull()
        {
            var (_, _, planet, officer, _) = MissionSceneBuilder.Build();
            planet.IsColonized = false;

            Assert.IsNull(
                CreateInciteUprisingMission(
                    "empire",
                    planet,
                    new List<IMissionParticipant> { officer },
                    new List<IMissionParticipant>()
                )
            );
        }

        [TestCase("empire", true)]
        [TestCase(null, true)]
        [TestCase("empire", false)]
        [TestCase(null, false)]
        public void GetAbortReason_TargetNoLongerEnemy_ReturnsTargetChangedSides(
            string owner,
            bool populated
        )
        {
            var (game, _, planet, officer, _) = MissionSceneBuilder.Build();
            Mission mission = CreateInciteUprisingMission(
                "empire",
                planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, planet);
            mission.Initiate(1);
            planet.OwnerInstanceID = owner;
            planet.IsColonized = populated;

            Assert.AreEqual(
                MissionCompletionReason.TargetChangedSides,
                mission.GetAbortReason(game)
            );
        }

        [Test]
        public void ShouldRepeatAfterCompletion_NeutralPlanetWithoutFriendlyTroops_ReturnsFalse()
        {
            var (game, _, enemyPlanet, officer, _) = MissionSceneBuilder.Build();
            Mission mission = CreateInciteUprisingMission(
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            enemyPlanet.OwnerInstanceID = null;

            Assert.IsFalse(mission.ShouldRepeatAfterCompletion(game));
        }

        [Test]
        public void ShouldRepeatAfterCompletion_EnemyControlsPlanet_ReturnsTrue()
        {
            var (game, _, enemyPlanet, officer, _) = MissionSceneBuilder.Build();
            Mission mission = CreateInciteUprisingMission(
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);

            Assert.IsTrue(mission.ShouldRepeatAfterCompletion(game));
        }

        [Test]
        public void ShouldRepeatAfterCompletion_NeutralPlanetWithFriendlyTroops_ReturnsTrue()
        {
            var (game, _, enemyPlanet, officer, _) = MissionSceneBuilder.Build();
            enemyPlanet.OwnerInstanceID = "empire";
            Regiment regiment = EntityFactory.CreateRegiment("friendly-regiment", "empire");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(regiment, enemyPlanet);
            enemyPlanet.OwnerInstanceID = "rebels";
            Mission mission = CreateInciteUprisingMission(
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            enemyPlanet.OwnerInstanceID = null;

            Assert.IsTrue(mission.ShouldRepeatAfterCompletion(game));
        }

        [Test]
        public void TryCreate_OwnedPlanetTarget_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Assert.IsNull(
                CreateInciteUprisingMission(
                    "empire",
                    empirePlanet,
                    new List<IMissionParticipant> { officer },
                    new List<IMissionParticipant>()
                ),
                "TryCreate should return null when target planet is owned by the mission owner"
            );
        }

        [Test]
        public void TryCreate_NeutralPlanetTarget_ReturnsNull()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            enemyPlanet.OwnerInstanceID = null;

            Assert.IsNull(
                CreateInciteUprisingMission(
                    "empire",
                    enemyPlanet,
                    new List<IMissionParticipant> { officer },
                    new List<IMissionParticipant>()
                ),
                "TryCreate should return null when target planet is neutral (no owner to revolt against)"
            );
        }

        [Test]
        public void DisplayName_Default_IsHumanReadable()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Mission mission = CreateInciteUprisingMission(
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            Assert.AreEqual("Incite Uprising", mission.DisplayName);
        }

        [Test]
        public void GetAbortReason_UprisingAlreadyStarted_DoesNotAbort()
        {
            (
                GameRoot game,
                Planet empirePlanet,
                Planet enemyPlanet,
                Officer officer,
                FogOfWarCommands fog
            ) = MissionSceneBuilder.Build();

            Mission mission = CreateInciteUprisingMission(
                "empire",
                enemyPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, enemyPlanet);
            mission.Initiate(0);

            enemyPlanet.BeginUprising();

            Assert.IsNull(mission.GetAbortReason(game));
        }

        [Test]
        public void Serialize_RoundTrip_PreservesData()
        {
            Mission mission = new InciteUprisingMission
            {
                InstanceID = "MISSION1",
                OwnerInstanceID = "FACTION1",
                ConfigKey = "InciteUprising",
                DisplayName = "Incite Uprising",
                LocationInstanceID = "PLANET1",
                ParticipantRating = SkillRating.Diplomacy,
                HasInitiated = false,
                MaxProgress = 20,
                CurrentProgress = 0,
            };

            string xml = SerializationHelper.Serialize(mission);
            Mission deserialized = SerializationHelper.Deserialize<Mission>(xml);

            Assert.AreEqual("MISSION1", deserialized.InstanceID);
            Assert.AreEqual("InciteUprising", deserialized.ConfigKey);
            Assert.AreEqual("PLANET1", deserialized.LocationInstanceID);
            Assert.AreEqual(SkillRating.Diplomacy, deserialized.ParticipantRating);
            Assert.IsFalse(deserialized.HasInitiated);
            Assert.AreEqual(20, deserialized.MaxProgress);
        }

        [TestCase(0, 20, false)]
        [TestCase(0, 60, false)]
        [TestCase(0, 100, false)]
        [TestCase(1, 20, false)]
        [TestCase(1, 60, false)]
        [TestCase(2, 20, false)]
        [TestCase(6, 20, false)]
        [TestCase(20, 0, true)]
        [TestCase(1, 20, true)]
        public void GetObjectiveSuccessProbability_InciteDiceOutcomes_MatchesResolvedSuccessFrequency(
            int troops,
            int support,
            bool core
        )
        {
            GameConfig config = CreateCompletionConfig();
            (GameRoot game, Planet planet, Mission mission) = BuildCompletionScene(
                config,
                troops,
                support,
                core
            );
            double probability =
                mission.GetObjectiveSuccessProbability(mission.GetMainParticipants(), game, planet)
                / 100d;
            int successes = 0;
            for (int first = 0; first <= config.Uprising.DiceRange; first++)
            {
                for (int second = 0; second <= config.Uprising.DiceRange; second++)
                {
                    (GameRoot outcomeGame, Planet _, Mission outcomeMission) = BuildCompletionScene(
                        config,
                        troops,
                        support,
                        core
                    );
                    UprisingLifecycle resolver = CreateCompletionLifecycle(
                        outcomeGame,
                        new QueueRNG(
                            0,
                            (first + 0.5) / (config.Uprising.DiceRange + 1),
                            (second + 0.5) / (config.Uprising.DiceRange + 1)
                        )
                    );
                    Assert.IsTrue(
                        resolver.TryExecuteMission(outcomeMission, out List<GameResult> results)
                    );
                    if (
                        results.OfType<MissionCompletedResult>().Single().Outcome
                        == MissionOutcome.Success
                    )
                        successes++;
                }
            }
            Assert.AreEqual(
                successes / ((config.Uprising.DiceRange + 1d) * (config.Uprising.DiceRange + 1d)),
                probability,
                0.000001
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GetObjectiveSuccessProbability_TwoRegimentConsequences_CountsBothLosses(
            bool primaryEnabled
        )
        {
            GameConfig config = CreateCompletionConfig();
            config.Uprising.PrimaryConsequenceTable = new Dictionary<int, int>
            {
                { -1000, primaryEnabled ? 2 : 0 },
            };
            config.Uprising.SecondaryConsequenceTable = new Dictionary<int, int> { { -1000, 2 } };
            (GameRoot game, Planet planet, Mission mission) = BuildCompletionScene(config, 2, 20);

            double probability =
                mission.GetObjectiveSuccessProbability(mission.GetMainParticipants(), game, planet)
                / 100d;
            UprisingLifecycle resolver = CreateCompletionLifecycle(game, new QueueRNG(0));
            resolver.TryExecuteMission(mission, out List<GameResult> results);

            Assert.AreEqual(primaryEnabled ? 1 : 0, probability);
            Assert.AreEqual(
                primaryEnabled ? MissionOutcome.Success : MissionOutcome.Failed,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [Test]
        public void GetObjectiveSuccessProbability_SecondaryLossWithZeroPrimary_CompletesMission()
        {
            GameConfig config = CreateCompletionConfig();
            config.Uprising.PrimaryConsequenceTable = new Dictionary<int, int> { { 0, 0 } };
            config.Uprising.SecondaryConsequenceTable = new Dictionary<int, int> { { 0, 2 } };
            var (game, planet, mission) = BuildCompletionScene(config, 1, 20);

            Assert.AreEqual(
                100,
                mission.GetObjectiveSuccessProbability(mission.GetMainParticipants(), game, planet)
            );
            CreateCompletionLifecycle(game, new QueueRNG(0))
                .TryExecuteMission(mission, out List<GameResult> results);
            Assert.AreEqual(
                MissionOutcome.Success,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [Test]
        public void GetObjectiveSuccessProbability_ScoreBelowFirstThreshold_UsesFirstConsequence()
        {
            GameConfig config = CreateCompletionConfig();
            config.Uprising.PrimaryConsequenceTable = new Dictionary<int, int>
            {
                { int.MaxValue, 2 },
            };
            config.Uprising.SecondaryConsequenceTable.Clear();
            var (game, planet, mission) = BuildCompletionScene(config, 1, 20);

            Assert.AreEqual(
                100,
                mission.GetObjectiveSuccessProbability(mission.GetMainParticipants(), game, planet)
            );
            CreateCompletionLifecycle(game, new QueueRNG(0))
                .TryExecuteMission(mission, out List<GameResult> results);
            Assert.AreEqual(
                MissionOutcome.Success,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [TestCase(false, MissionCompletionReason.Failure)]
        [TestCase(true, MissionCompletionReason.UprisingProgress)]
        public void TryExecuteMission_IncompleteObjective_ReportsCapturedUprisingState(
            bool uprising,
            MissionCompletionReason reason
        )
        {
            var (game, planet, mission) = BuildCompletionScene(CreateCompletionConfig(), 6, 80);
            if (uprising)
                planet.BeginUprising();
            CreateCompletionLifecycle(game, new QueueRNG(0))
                .TryExecuteMission(mission, out List<GameResult> results);
            MissionCompletedResult report = results.OfType<MissionCompletedResult>().Single();

            Assert.AreEqual(MissionOutcome.Failed, report.Outcome);
            Assert.AreEqual(reason, report.CompletionReason);
        }

        [TestCase(100, -2, true)]
        [TestCase(100, 0, false)]
        [TestCase(0, -2, false)]
        public void TryExecuteMission_EnemyRetainsControl_ReportsActualSupportReduction(
            int attemptChance,
            int supportShift,
            bool reducedEnemySupport
        )
        {
            GameConfig config = CreateCompletionConfig();
            config.ProbabilityTables.Mission.InciteUprising[-1000] = attemptChance;
            config.SupportShift.OwnershipTransferThreshold = 60;
            config.Uprising.InciteMissionSupportShift = supportShift;
            config.Uprising.PrimaryConsequenceTable.Clear();
            config.Uprising.SecondaryConsequenceTable.Clear();
            var (game, planet, mission) = BuildCompletionScene(config, 0, 80, core: true);

            CreateCompletionLifecycle(game, new QueueRNG(0.5))
                .TryExecuteMission(mission, out List<GameResult> results);
            MissionCompletedResult report = results.OfType<MissionCompletedResult>().Single();

            Assert.AreEqual("empire", planet.OwnerInstanceID);
            Assert.AreEqual(
                80 + (attemptChance == 100 ? supportShift : 0),
                planet.GetPopularSupport("empire")
            );
            Assert.AreEqual(MissionOutcome.Failed, report.Outcome);
            Assert.AreEqual(reducedEnemySupport, report.ReducedEnemySupport);
        }

        [Test]
        public void GetObjectiveSuccessProbability_ObservedSnapshot_DoesNotMutateSupportGarrisonOrTimers()
        {
            (GameRoot game, Planet planet, Mission mission) = BuildCompletionScene(
                CreateCompletionConfig(),
                1,
                60
            );
            Dictionary<string, int> support = new Dictionary<string, int>(planet.PopularSupport);
            Regiment regiment = planet.GetAllRegiments().Single();

            mission.GetObjectiveSuccessProbability(mission.GetMainParticipants(), game, planet);

            CollectionAssert.AreEquivalent(support, planet.PopularSupport);
            Assert.AreSame(regiment, planet.GetAllRegiments().Single());
            Assert.IsFalse(planet.IsInUprising);
            Assert.AreEqual(0, planet.NextUprisingIncidentTick);
            Assert.AreSame(planet, mission.GetParent());
        }

        [Test]
        public void GetObjectiveSuccessProbability_AlternativeTeam_UsesSuppliedLeadershipForIncidentOdds()
        {
            GameConfig config = CreateCompletionConfig();
            config.Uprising.DiceRange = 1;
            config.Uprising.DiceAddend = 0;
            config.Uprising.MissionLeadershipDivisor = 10;
            config.Uprising.InciteMissionSupportShift = -10;
            config.Uprising.PrimaryConsequenceTable = new Dictionary<int, int>
            {
                { int.MinValue, 0 },
                { 10, 2 },
            };
            config.Uprising.SecondaryConsequenceTable.Clear();
            config.AI.Garrison.SupportThreshold = 60;
            config.SupportShift.OwnershipTransferThreshold = 60;
            (GameRoot game, Planet planet, Mission mission) = BuildCompletionScene(config, 1, 60);
            Officer alternative = EntityFactory.CreateOfficer("alternative", "rebels");
            alternative.SetBaseRating(SkillRating.Leadership, 0);

            double storedTeamOdds = mission.GetObjectiveSuccessProbability(
                mission.GetMainParticipants(),
                game,
                planet
            );
            double suppliedTeamOdds = mission.GetObjectiveSuccessProbability(
                new[] { alternative },
                game,
                planet
            );

            Assert.AreEqual(75, storedTeamOdds, 0.000001);
            Assert.AreEqual(0, suppliedTeamOdds);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GetObjectiveSuccessProbability_ProposedMissionWithDecoy_UsesBothRoles(
            bool useSnapshot
        )
        {
            GameConfig config = CreateLeadershipConfig(10);
            var (game, planet, mission) = BuildCompletionScene(config, 1, 60, decoyLeadership: 0);
            Planet observed = useSnapshot ? (Planet)planet.CreateCopy(recursive: true) : planet;
            observed.SetParent(planet.GetParent());

            double probability = mission.GetObjectiveSuccessProbability(
                mission.GetMainParticipants(),
                game,
                observed
            );

            Assert.Zero(probability);
        }

        [Test]
        public void GetObjectiveSuccessProbability_DisabledDecoy_DoesNotAffectIncidentOdds()
        {
            GameConfig config = CreateLeadershipConfig(10);
            var (game, planet, mission) = BuildCompletionScene(config, 1, 60, decoyLeadership: 0);
            mission.GetDecoyParticipants().Single().IsEnabled = false;

            double probability = mission.GetObjectiveSuccessProbability(
                mission.GetMainParticipants(),
                game,
                planet
            );

            Assert.AreEqual(75, probability, 0.000001);
        }

        [Test]
        public void GetObjectiveSuccessProbability_AlternativeTeamWithDecoy_UsesSuppliedMainTeam()
        {
            GameConfig config = CreateLeadershipConfig(10);
            var (game, planet, mission) = BuildCompletionScene(config, 1, 60, decoyLeadership: 0);
            Officer alternative = EntityFactory.CreateOfficer("alternative", "rebels");
            alternative.SetBaseRating(SkillRating.Leadership, 200);

            double probability = mission.GetObjectiveSuccessProbability(
                new[] { alternative },
                game,
                planet
            );

            Assert.AreEqual(75, probability, 0.000001);
        }

        [TestCase(InciteUprisingMission.MissionTypeID, 15, false)]
        [TestCase(InciteUprisingMission.MissionTypeID, 15, true)]
        [TestCase(SubdueUprisingMission.MissionTypeID, 5, false)]
        [TestCase(SubdueUprisingMission.MissionTypeID, 5, true)]
        public void GetObjectiveSuccessProbability_ActiveMissionWithDecoy_UsesBothRoles(
            string activeMissionType,
            int destructionThreshold,
            bool useSnapshot
        )
        {
            GameConfig config = CreateLeadershipConfig(destructionThreshold);
            var (game, planet, mission) = BuildCompletionScene(config, 1, 60);
            bool isSubdue = activeMissionType == SubdueUprisingMission.MissionTypeID;
            string owner = isSubdue ? "empire" : "rebels";
            if (isSubdue)
                planet.BeginUprising();
            Officer main = EntityFactory.CreateOfficer("active-main", owner);
            main.SetBaseRating(SkillRating.Leadership, 100);
            Officer decoy = EntityFactory.CreateOfficer("active-decoy", owner);
            decoy.SetBaseRating(SkillRating.Leadership, 0);
            Mission active = MissionTestFactory.TryCreate(
                activeMissionType,
                game,
                owner,
                planet,
                new List<IMissionParticipant> { main },
                new List<IMissionParticipant> { decoy }
            );
            Assert.IsNotNull(active);
            game.AttachNode(active, planet);
            game.AttachNode(main, active);
            game.AttachNode(decoy, active);
            active.Initiate(1);
            Planet observed = useSnapshot ? (Planet)planet.CreateCopy(recursive: true) : planet;
            observed.SetParent(planet.GetParent());

            double probability = mission.GetObjectiveSuccessProbability(
                mission.GetMainParticipants(),
                game,
                observed
            );

            Assert.AreEqual(75, probability, 0.000001);
        }

        [TestCase(false, false, false, 100)]
        [TestCase(true, false, false, 100)]
        [TestCase(false, true, false, 25)]
        [TestCase(true, true, false, 25)]
        [TestCase(false, false, true, 100)]
        [TestCase(true, false, true, 100)]
        [TestCase(false, true, true, 25)]
        [TestCase(true, true, true, 25)]
        public void GetObjectiveSuccessProbability_SectorSuppression_MatchesIncidentOdds(
            bool core,
            bool suppressionPresent,
            bool useFactionView,
            double expected
        )
        {
            GameConfig config = CreateLeadershipConfig(8);
            config.Uprising.SecondaryConsequenceTable = new Dictionary<int, int>(
                config.Uprising.PrimaryConsequenceTable
            );
            var (game, planet, mission) = BuildCompletionScene(config, 2, 60, core: core);
            if (suppressionPresent)
                AddSuppressionSource(game, planet);
            Planet observed = planet;
            if (useFactionView)
            {
                Faction observer = game.GetFactionByOwnerInstanceID("rebels");
                new FogOfWarRecorder().RecordPlanetSnapshot(
                    observer,
                    planet,
                    planet.GetParentOfType<PlanetSector>(),
                    game.CurrentTick
                );
                observed = new FogOfWarQueries(game)
                    .BuildFactionView(observer)
                    .GetChildren<PlanetSector>()
                    .Single()
                    .GetChildren<Planet>()
                    .Single(candidate => candidate.InstanceID == planet.InstanceID);
            }

            double probability = mission.GetObjectiveSuccessProbability(
                mission.GetMainParticipants(),
                game,
                observed
            );

            Assert.AreEqual(expected, probability, 0.000001);
        }

        [Test]
        public void GetObjectiveSuccessProbability_ExtremeSectorResistance_MatchesResolvedFailure()
        {
            GameConfig config = CreateCompletionConfig();
            config.Uprising.DiceRange = 1;
            config.Uprising.DiceAddend = 0;
            config.Uprising.MissionLeadershipDivisor = 10;
            config.Uprising.InciteMissionSupportShift = -10;
            config.Uprising.PrimaryConsequenceTable = new Dictionary<int, int>
            {
                { int.MinValue, 0 },
                { 10, 2 },
            };
            config.Uprising.SecondaryConsequenceTable = new Dictionary<int, int>
            {
                { int.MinValue, 0 },
                { 10, 2 },
            };
            config.AI.Garrison.SupportThreshold = 60;
            config.SupportShift.OwnershipTransferThreshold = 60;
            (GameRoot game, Planet planet, Mission mission) = BuildCompletionScene(
                config,
                2,
                60,
                core: true
            );
            game.GetFactionByOwnerInstanceID("empire").Settings.UprisingResistance = int.MaxValue;
            AddSuppressionSource(game, planet);

            double probability = mission.GetObjectiveSuccessProbability(
                mission.GetMainParticipants(),
                game,
                planet
            );
            UprisingLifecycle resolver = CreateCompletionLifecycle(game, new QueueRNG(0));
            resolver.TryExecuteMission(mission, out List<GameResult> results);

            Assert.Zero(probability);
            Assert.AreEqual(
                MissionOutcome.Failed,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
        }

        [Test]
        public void GetObjectiveSuccessProbability_SuppressingGarrison_ReducesParticipantScore()
        {
            GameConfig config = CreateCompletionConfig();
            config.Uprising.SuppressionRegiments.Add("guard", "empire");
            config.Uprising.PrimaryConsequenceTable = new Dictionary<int, int> { { 0, 2 } };
            config.Uprising.SecondaryConsequenceTable = new Dictionary<int, int> { { 0, 2 } };
            config.ProbabilityTables.Mission.InciteUprising = new Dictionary<int, int>
            {
                { 58, 0 },
                { 60, 100 },
            };
            var (game, planet, mission) = BuildCompletionScene(config, 2, 40);
            foreach (Regiment regiment in planet.GetAllRegiments())
                regiment.TypeID = "guard";

            Assert.Zero(
                mission.GetObjectiveSuccessProbability(mission.GetMainParticipants(), game, planet)
            );
            Assert.IsFalse(
                mission.RollParticipantSuccess(
                    mission.GetMainParticipants()[0],
                    new FixedRNG(0),
                    game
                )
            );
        }

        /// <summary>
        /// Creates incite uprising mission.
        /// </summary>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="target">The target.</param>
        /// <param name="mainParticipants">The main participants.</param>
        /// <param name="decoyParticipants">The decoy participants.</param>
        /// <returns>The created incite uprising mission.</returns>
        private Mission CreateInciteUprisingMission(
            string ownerInstanceId,
            Planet target,
            List<IMissionParticipant> mainParticipants,
            List<IMissionParticipant> decoyParticipants
        )
        {
            return MissionTestFactory.TryCreate(
                InciteUprisingMission.MissionTypeID,
                null,
                ownerInstanceId,
                target,
                mainParticipants,
                decoyParticipants
            );
        }

        /// <summary>
        /// Loads configured uprising rules and guarantees the isolated participant skill roll.
        /// </summary>
        /// <returns>The scenario configuration.</returns>
        private static GameConfig CreateCompletionConfig()
        {
            GameConfig config = TestConfig.Create();
            config.ProbabilityTables.Mission.InciteUprising = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            config.ProbabilityTables.Mission.SubdueUprising = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            return config;
        }

        /// <summary>
        /// Creates a two-die incident scenario that exposes mission leadership contributions.
        /// </summary>
        /// <param name="destructionThreshold">The incident score needed to destroy a regiment.</param>
        /// <returns>The controlled mission and incident rules.</returns>
        private static GameConfig CreateLeadershipConfig(int destructionThreshold)
        {
            GameConfig config = CreateCompletionConfig();
            config.Uprising.DiceRange = 1;
            config.Uprising.DiceAddend = 0;
            config.Uprising.MissionLeadershipDivisor = 10;
            config.Uprising.InciteMissionSupportShift = -10;
            config.Uprising.PrimaryConsequenceTable = new Dictionary<int, int>
            {
                { int.MinValue, 0 },
                { destructionThreshold, 2 },
            };
            config.Uprising.SecondaryConsequenceTable.Clear();
            config.AI.Garrison.SupportThreshold = 60;
            config.SupportShift.OwnershipTransferThreshold = 60;
            return config;
        }

        /// <summary>
        /// Builds an initiated mission with stationary personnel and a configured garrison.
        /// </summary>
        /// <param name="config">The shared immutable scenario configuration.</param>
        /// <param name="troops">The controller's stationary regiment count.</param>
        /// <param name="support">Popular support for the controller.</param>
        /// <param name="core">Whether the destination is in a core sector.</param>
        /// <param name="subdue">Whether to create a subdue mission instead of an incite mission.</param>
        /// <param name="decoyLeadership">Optional leadership for a stationary decoy.</param>
        /// <returns>The game, destination, and active mission.</returns>
        private static (GameRoot game, Planet planet, Mission mission) BuildCompletionScene(
            GameConfig config,
            int troops,
            int support,
            bool core = false,
            bool subdue = false,
            int? decoyLeadership = null
        )
        {
            GameRoot game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            empire.Settings.UprisingResistance = 2;
            empire.Settings.GarrisonEfficiency = 2;
            game.GetFactions().Add(empire);
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector",
                SectorType = core ? PlanetSectorType.Core : PlanetSectorType.OuterRim,
            };
            game.AttachNode(sector, game.Galaxy);
            Planet planet = new Planet
            {
                InstanceID = "target",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PopularSupport = new Dictionary<string, int>
                {
                    { "empire", support },
                    { "rebels", 100 - support },
                },
            };
            game.AttachNode(planet, sector);
            for (int index = 0; index < troops; index++)
                game.AttachNode(
                    new Regiment
                    {
                        InstanceID = $"regiment-{index}",
                        OwnerInstanceID = "empire",
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    planet
                );
            Officer officer = EntityFactory.CreateOfficer(
                "participant",
                subdue ? "empire" : "rebels"
            );
            officer.SetBaseRating(SkillRating.Leadership, 100);
            Officer decoy = null;
            if (decoyLeadership.HasValue)
            {
                decoy = EntityFactory.CreateOfficer("decoy", officer.OwnerInstanceID);
                decoy.SetBaseRating(SkillRating.Leadership, decoyLeadership.Value);
            }
            if (subdue)
                planet.BeginUprising();
            Mission mission = MissionTestFactory.TryCreate(
                subdue ? SubdueUprisingMission.MissionTypeID : InciteUprisingMission.MissionTypeID,
                game,
                officer.OwnerInstanceID,
                planet,
                new List<IMissionParticipant> { officer },
                decoy == null ? null : new List<IMissionParticipant> { decoy }
            );
            Assert.IsNotNull(mission);
            game.AttachNode(mission, planet);
            game.AttachNode(officer, mission);
            if (decoy != null)
                game.AttachNode(decoy, mission);
            mission.Initiate(1);
            return (game, planet, mission);
        }

        /// <summary>
        /// Deploys a suppression source elsewhere in the destination's sector.
        /// </summary>
        /// <param name="game">The owning scene.</param>
        /// <param name="planet">The mission destination.</param>
        private static void AddSuppressionSource(GameRoot game, Planet planet)
        {
            Planet sourcePlanet = new Planet { InstanceID = "source-planet" };
            game.AttachNode(sourcePlanet, planet.GetParent());
            Fleet fleet = EntityFactory.CreateFleet("suppression-fleet", planet.OwnerInstanceID);
            game.AttachNode(fleet, sourcePlanet);
            game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "suppression-ship",
                    OwnerInstanceID = planet.OwnerInstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    SectorSuppression = 2,
                },
                fleet
            );
        }

        /// <summary>
        /// Creates the mission resolver without ticking unrelated systems.
        /// </summary>
        /// <param name="game">The isolated scenario game.</param>
        /// <param name="rng">The controlled participant and consequence rolls.</param>
        /// <returns>The uprising resolver.</returns>
        private static UprisingLifecycle CreateCompletionLifecycle(GameRoot game, QueueRNG rng)
        {
            return TestSystems.CreateUprisingLifecycle(
                game,
                rng,
                new PlanetaryControlCommands(
                    game,
                    new PlanetaryControlQueries(game),
                    new FogOfWarQueries(game)
                )
            );
        }
    }
}
