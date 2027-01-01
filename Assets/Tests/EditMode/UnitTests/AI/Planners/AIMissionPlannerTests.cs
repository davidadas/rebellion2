using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.AI;
using Rebellion.AI.Demands;
using Rebellion.AI.Phases;
using Rebellion.AI.Planners;
using Rebellion.AI.Proposals;
using Rebellion.AI.Scorers;
using Rebellion.AI.Selectors;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tests.AI.Helpers;
using OfficerRating = Rebellion.Game.Units.SkillRating;

namespace Rebellion.Tests.AI.Planners
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class AIMissionPlannerTests
    {
        [Test]
        public void Plan_WithWeakSaboteurs_BuildsMultipleAttackerTeamAboveSuccessFloor()
        {
            GameRoot game = CreateSabotageTeamScene(
                out Faction empire,
                out Planet origin,
                out Planet _
            );
            for (int index = 0; index < 4; index++)
                game.AttachNode(
                    CreateSpecialForces(
                        "agent-" + index,
                        empire.InstanceID,
                        MissionTypeIDs.Sabotage
                    ),
                    origin
                );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
                .ToArray();

            Assert.IsNotEmpty(proposals);
            Assert.IsTrue(proposals.All(proposal => proposal.MainParticipants.Count == 3));
            Assert.IsTrue(proposals.All(proposal => proposal.DecoyParticipants.Count == 1));
            Assert.IsTrue(
                proposals.All(proposal =>
                    context
                        .MissionQueries.GetOperationalMissionOdds(
                            proposal.CreateContext(),
                            context.Assessment.GetMissionDetectors
                        )
                        .OverallSuccessProbability >= 60
                )
            );
        }

        [Test]
        public void Plan_WithRemoteSaboteur_PreservesValidImmediateTeam()
        {
            GameRoot game = CreateSabotageTeamScene(
                out Faction empire,
                out Planet origin,
                out Planet _
            );
            Planet remoteOrigin = AITestSceneBuilder.AddPlanet(
                game,
                origin.GetParentOfType<PlanetSector>(),
                "remote-origin",
                empire.InstanceID
            );
            for (int index = 0; index < 4; index++)
                game.AttachNode(
                    CreateSpecialForces(
                        "local-agent-" + index,
                        empire.InstanceID,
                        MissionTypeIDs.Sabotage
                    ),
                    origin
                );
            SpecialForces remoteAgent = CreateSpecialForces(
                "remote-agent",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            remoteAgent.Ratings[SkillRating.Espionage] = 100;
            remoteAgent.Ratings[SkillRating.Combat] = 100;
            game.AttachNode(remoteAgent, remoteOrigin);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
                .ToArray();

            Assert.IsTrue(
                proposals.Any(proposal =>
                    proposal.Participants.All(participant =>
                        participant.GetParentOfType<Planet>() == origin
                    )
                )
            );
        }

        [Test]
        public void Plan_WithCrossPlanetSabotageTeam_AddsRelocationProposal()
        {
            GameRoot game = CreateCrossPlanetSabotageScene(out Faction empire, out _);
            AIMissionStagingProposal[] proposals = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionStagingProposal>()
                .ToArray();

            Assert.IsTrue(
                proposals.Any(proposal =>
                    proposal
                        .Mission.Participants.Select(participant =>
                            participant.GetParentOfType<Planet>()
                        )
                        .Distinct()
                        .Count() > 1
                )
            );
        }

        [TestCase("empire", false)]
        [TestCase(null, false)]
        [TestCase("empire", true)]
        [TestCase(null, true)]
        public void Plan_PlanetDestroyersOverNonEnemyWorld_StagesAtSafeDeparture(
            string planetOwner,
            bool waiting
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.ProbabilityTables.Mission.DeathStarSabotage = new() { [0] = 100 };
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            Planet departure = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "departure",
                empire.InstanceID,
                positionX: 190
            );
            Planet target = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "target",
                planetOwner,
                positionX: 200
            );
            CapitalShip first = MissionSceneBuilder.AddPlanetDestroyer(
                game,
                target,
                rebels.InstanceID
            );
            // Exercise repeated objectives for relocation and a single objective for waiting.
            if (!waiting)
            {
                CapitalShip second = AITestSceneBuilder.CreateCapitalShip(
                    "second",
                    rebels.InstanceID
                );
                second.CanDestroyPlanets = true;
                game.AttachNode(second, first.GetParentOfType<Fleet>());
            }
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            SpecialForces local = CreateSpecialForces(
                "local",
                empire.InstanceID,
                MissionTypeIDs.DeathStarSabotage
            );
            SpecialForces remote = CreateSpecialForces(
                "remote",
                empire.InstanceID,
                MissionTypeIDs.DeathStarSabotage
            );
            local.Ratings[SkillRating.Espionage] = 100;
            remote.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(local, departure);
            game.AttachNode(remote, waiting ? departure : origin);
            if (waiting)
                remote.Movement = TestMovement.Create(transitTicks: 13);

            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            Assert.IsTrue(
                new AIMissionPlanner()
                    .Plan(context)
                    .OfType<AIMissionStagingProposal>()
                    .Any(proposal =>
                        proposal.Mission.MissionTypeID == MissionTypeIDs.DeathStarSabotage
                        && proposal.Destination == departure
                        && proposal.IsWaiting == waiting
                        && proposal.CanExecute(context)
                    )
            );
        }

        [Test]
        public void Plan_SplitTeamForOnePlanetDestroyer_AssemblesBeforeDispatch()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction enemy);
            const string mission = MissionTypeIDs.DeathStarSabotage;
            game.Config.ProbabilityTables.Mission.DeathStarSabotage = new() { [0] = 100 };
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet target = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "target",
                enemy.InstanceID,
                positionX: 10
            );
            MissionSceneBuilder.AddPlanetDestroyer(game, target, enemy.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, faction, target);
            // Both origins are equally far away. Relocation cannot save travel time.
            foreach (int x in new[] { 0, 20 })
            {
                Planet origin = AITestSceneBuilder.AddPlanet(
                    game,
                    sector,
                    $"home-{x}",
                    faction.InstanceID,
                    positionX: x
                );
                SpecialForces agent = CreateSpecialForces(
                    $"agent-{x}",
                    faction.InstanceID,
                    mission
                );
                agent.Ratings[SkillRating.Espionage] = 100;
                game.AttachNode(agent, origin);
            }

            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            context.AddProposals(new AIMissionPlanner().Plan(context));
            new AISelectionPhase().Execute(context);
            AIMissionStagingProposal move = context
                .SelectedProposals.OfType<AIMissionStagingProposal>()
                .Single();
            Assert.AreEqual(1, move.ExpectedMissionCount);
            Assert.IsTrue(move.CanExecute(context));
            move.Execute(context);
            int ticks = move.Participants.Single().Movement.TicksRemaining();
            var movement = new MovementTickProcessor(context.Movement);
            for (int i = 0; i < ticks; i++)
            {
                game.CurrentTick++;
                movement.ProcessTick(game);
            }

            context = AITestSceneBuilder.CreateContext(game, faction);
            context.AddProposals(new AIMissionPlanner().Plan(context));
            new AISelectionPhase().Execute(context);
            var launch = context.SelectedProposals.OfType<AIMissionProposal>().Single();
            Assert.AreEqual(mission, launch.MissionTypeID);
            Assert.IsTrue(launch.CanExecute(context));
        }

        [Test]
        public void Plan_RegularSaboteursStagingNearPlanetDestroyer_CountsOnlyOrdinaryTargets()
        {
            GameRoot game = CreateCrossPlanetSabotageScene(out Faction empire, out _);
            Planet target = game.GetSceneNodeByInstanceID<Planet>("team-target");
            MissionSceneBuilder.AddPlanetDestroyer(game, target, target.OwnerInstanceID);
            GameConfig.AISabotageUtilityConfig utility = game.Config
                .AI
                .MissionPlanning
                .Utility
                .Sabotage;
            utility.OtherUnit = utility.Infrastructure.CreateCopy();
            Fleet attack = EntityFactory.CreateFleet("attack", empire.InstanceID);
            attack.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                TargetPlanetId = target.InstanceID,
            };
            game.AttachNode(attack, game.GetSceneNodeByInstanceID<Planet>("team-origin"));
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            var counts = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionStagingProposal>()
                .Select(proposal => proposal.ExpectedMissionCount)
                .Distinct();

            CollectionAssert.AreEqual(new[] { 2 }, counts);
        }

        [Test]
        public void Plan_WithCrossPlanetSabotageTeam_ScoresEachRelocationLikeTheFullTravelCheck()
        {
            GameRoot game = CreateCrossPlanetSabotageScene(out Faction empire, out _);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            AIMissionProposalScorer scorer = new();

            var relocations = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionStagingProposal>()
                .ToArray();

            Assert.IsNotEmpty(relocations);
            foreach (var relocation in relocations)
            {
                Assert.IsTrue(relocation.HasScore);
                Assert.AreEqual(scorer.Score(context, relocation), relocation.Score);
            }
        }

        [Test]
        public void Plan_WithEqualRelocationTravel_PrefersFirstDestinationByOrdinalId()
        {
            GameRoot game = CreateCrossPlanetSabotageScene(
                out Faction empire,
                out PlanetSector sector
            );
            Planet first = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "a-assembly",
                empire.InstanceID,
                positionX: 90
            );

            var destinations = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionStagingProposal>()
                .Select(proposal => proposal.Destination)
                .Distinct()
                .ToArray();

            CollectionAssert.AreEqual(new[] { first }, destinations);
        }

        [Test]
        public void Plan_WithCrossPlanetSabotageTeamLedFromNeutralPlanet_AddsRelocationProposal()
        {
            GameRoot game = CreateSabotageTeamScene(
                out Faction empire,
                out Planet origin,
                out Planet target
            );
            PlanetSector sector = origin.GetParentOfType<PlanetSector>();
            origin.PositionX = -100;
            target.PositionX = 100;
            Planet neutralOrigin = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "neutral-origin",
                null,
                positionX: 80
            );
            AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "assembly",
                empire.InstanceID,
                positionX: 90
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "second-yard",
                BuildingType.TrainingFacility,
                ManufacturingType.Troop
            );
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet fleet = EntityFactory.CreateFleet("forward-fleet", empire.InstanceID);
            game.AttachNode(fleet, neutralOrigin);
            CapitalShip ship = AITestSceneBuilder.CreateCapitalShip(
                "forward-ship",
                empire.InstanceID
            );
            game.AttachNode(ship, fleet);
            for (int index = 0; index < 4; index++)
            {
                SpecialForces agent = CreateSpecialForces(
                    "agent-" + index,
                    empire.InstanceID,
                    MissionTypeIDs.Sabotage
                );
                game.AttachNode(agent, index < 2 ? ship : origin);
            }

            AIMissionStagingProposal[] proposals = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionStagingProposal>()
                .ToArray();

            Assert.IsTrue(
                proposals.Any(proposal =>
                    proposal.Mission.Participants.Any(participant =>
                        participant.GetParentOfType<Planet>() == neutralOrigin
                    )
                    && proposal.Mission.Participants.Any(participant =>
                        participant.GetParentOfType<Planet>() == origin
                    )
                )
            );
        }

        [Test]
        public void Plan_WithNoObservedDefenders_PreservesSabotageDecoyProtection()
        {
            GameRoot game = CreateSabotageTeamScene(
                out Faction empire,
                out Planet origin,
                out Planet _
            );
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 20;
            game.Config.AI.MissionPlanning.MinimumMissionScore = 0;
            for (int index = 0; index < 4; index++)
                game.AttachNode(
                    CreateSpecialForces(
                        "agent-" + index,
                        empire.InstanceID,
                        MissionTypeIDs.Sabotage
                    ),
                    origin
                );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
                .ToArray();

            Assert.IsNotEmpty(proposals);
            Assert.IsTrue(proposals.All(proposal => proposal.DecoyParticipants.Count > 0));
        }

        [Test]
        public void Plan_WithLoneSaboteur_DoesNotProposeUnprotectedMission()
        {
            GameRoot game = CreateSabotageTeamScene(
                out Faction empire,
                out Planet origin,
                out Planet _
            );
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 20;
            game.AttachNode(
                CreateSpecialForces("agent", empire.InstanceID, MissionTypeIDs.Sabotage),
                origin
            );

            List<AIProposal> proposals = new AIMissionPlanner().Plan(
                AITestSceneBuilder.CreateContext(game, empire)
            );

            Assert.IsFalse(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
            );
        }

        [Test]
        public void Plan_WithSpecialForcesLeader_KeepsOfficersOutOfItsTeam()
        {
            GameRoot game = CreateSabotageTeamScene(
                out Faction empire,
                out Planet origin,
                out Planet _
            );
            for (int index = 0; index < 4; index++)
                game.AttachNode(
                    CreateSpecialForces(
                        "agent-" + index,
                        empire.InstanceID,
                        MissionTypeIDs.Sabotage
                    ),
                    origin
                );
            Officer officer = EntityFactory.CreateOfficer("officer", empire.InstanceID);
            officer.IsMain = false;
            officer.Ratings[SkillRating.Diplomacy] = 0;
            officer.Ratings[SkillRating.Espionage] = 100;
            officer.Ratings[SkillRating.Combat] = 100;
            game.AttachNode(officer, origin);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .Where(proposal =>
                    proposal.MissionTypeID == MissionTypeIDs.Sabotage
                    && proposal.Participant is SpecialForces
                )
                .ToArray();

            Assert.IsNotEmpty(proposals);
            Assert.IsTrue(
                proposals.All(proposal =>
                    proposal.Participants.All(participant => participant is SpecialForces)
                )
            );
        }

        [TestCase(80)]
        [TestCase(100)]
        public void Plan_WithDefenders_PrefersDecoysWhenTheyImproveSabotageOdds(int foilPercent)
        {
            GameRoot game = CreateSabotageTeamScene(
                out Faction empire,
                out Planet origin,
                out Planet target
            );
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 20;
            game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int>
            {
                { -1000, foilPercent },
            };
            Regiment defender = AITestSceneBuilder.CreateRegiment(
                "defender",
                target.OwnerInstanceID
            );
            defender.DetectionRating = 100;
            game.AttachNode(defender, target);
            for (int index = 0; index < 3; index++)
                game.AttachNode(
                    CreateSpecialForces(
                        "agent-" + index,
                        empire.InstanceID,
                        MissionTypeIDs.Sabotage
                    ),
                    origin
                );
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
                .ToArray();

            Assert.IsNotEmpty(proposals);
            Assert.IsTrue(proposals.Any(proposal => proposal.DecoyParticipants.Count > 0));
            Assert.IsTrue(
                proposals.All(proposal =>
                    context
                        .MissionQueries.GetOperationalMissionOdds(
                            proposal.CreateContext(),
                            context.Assessment.GetMissionDetectors
                        )
                        .OverallSuccessProbability >= 20
                )
            );
        }

        [Test]
        public void Plan_WithInsufficientSabotageOdds_DoesNotLaunchPoorAttempts()
        {
            GameRoot game = CreateSabotageTeamScene(
                out Faction empire,
                out Planet origin,
                out Planet _
            );
            game.Config.ProbabilityTables.Mission.Sabotage = new Dictionary<int, int>
            {
                { -1000, 1 },
            };
            for (int index = 0; index < 3; index++)
                game.AttachNode(
                    CreateSpecialForces(
                        "agent-" + index,
                        empire.InstanceID,
                        MissionTypeIDs.Sabotage
                    ),
                    origin
                );

            List<AIProposal> proposals = new AIMissionPlanner().Plan(
                AITestSceneBuilder.CreateContext(game, empire)
            );

            Assert.IsFalse(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
            );
        }

        [Test]
        public void Plan_WithConfiguredSabotageTeamLimit_DoesNotExceedIt()
        {
            GameRoot game = CreateSabotageTeamScene(
                out Faction empire,
                out Planet origin,
                out Planet _
            );
            game.Config.AI.MissionPlanning.MaximumSabotageTeamSize = 2;
            for (int index = 0; index < 6; index++)
                game.AttachNode(
                    CreateSpecialForces(
                        "agent-" + index,
                        empire.InstanceID,
                        MissionTypeIDs.Sabotage
                    ),
                    origin
                );

            List<AIProposal> proposals = new AIMissionPlanner().Plan(
                AITestSceneBuilder.CreateContext(game, empire)
            );

            Assert.IsFalse(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
            );
        }

        [Test]
        public void Plan_WithCompetingSabotageTargets_SelectionDoesNotReuseTeamMembers()
        {
            GameRoot game = CreateSabotageTeamScene(
                out Faction empire,
                out Planet origin,
                out Planet target
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "second-yard",
                BuildingType.TrainingFacility,
                ManufacturingType.Troop
            );
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            for (int index = 0; index < 4; index++)
                game.AttachNode(
                    CreateSpecialForces(
                        "agent-" + index,
                        empire.InstanceID,
                        MissionTypeIDs.Sabotage
                    ),
                    origin
                );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            context.AddProposals(new AIMissionPlanner().Plan(context));

            new AISelectionPhase().Execute(context);

            AIMissionProposal[] selected = context
                .SelectedProposals.OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
                .ToArray();
            Assert.AreEqual(1, selected.Length);
            Assert.AreEqual(3, selected[0].MainParticipants.Count);
            Assert.AreEqual(
                selected.Sum(proposal => proposal.Participants.Count),
                selected.SelectMany(proposal => proposal.Participants).Distinct().Count()
            );
        }

        [Test]
        public void Plan_WithReconnaissanceTeam_AddsProposalForNearestUnexploredPlanet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet nearTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "near-target",
                rebels.InstanceID,
                positionX: 10
            );
            AITestSceneBuilder.AddPlanet(
                game,
                system,
                "far-target",
                rebels.InstanceID,
                positionX: 100
            );
            SpecialForces reconnaissanceTeam = new SpecialForces
            {
                InstanceID = "recon",
                OwnerInstanceID = empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                AllowedMissionTypeIDs = new List<string> { ReconnaissanceMission.MissionTypeID },
            };
            game.AttachNode(reconnaissanceTeam, origin);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIMissionPlanner().Plan(context);

            AIMissionProposal proposal = proposals
                .OfType<AIMissionProposal>()
                .Where(candidate => candidate.MissionTypeID == ReconnaissanceMission.MissionTypeID)
                .OrderByDescending(candidate => candidate.Score)
                .First();
            Assert.AreEqual(nearTarget.InstanceID, proposal.TargetPlanet.InstanceID);
        }

        [Test]
        public void Plan_WithUnexploredOuterRimPlanet_AddsReconnaissanceProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector core = AITestSceneBuilder.AddSector(game, "core");
            PlanetSector outerRim = AITestSceneBuilder.AddSector(game, "outer-rim");
            outerRim.SectorType = PlanetSectorType.OuterRim;
            Planet origin = AITestSceneBuilder.AddPlanet(game, core, "origin", empire.InstanceID);
            AITestSceneBuilder.AddPlanet(
                game,
                core,
                "core-target",
                rebels.InstanceID,
                positionX: 100
            );
            Planet outerRimTarget = AITestSceneBuilder.AddPlanet(
                game,
                outerRim,
                "outer-rim-target",
                rebels.InstanceID,
                positionX: 10
            );
            SpecialForces reconnaissanceTeam = new SpecialForces
            {
                InstanceID = "recon",
                OwnerInstanceID = empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                AllowedMissionTypeIDs = new List<string> { MissionTypeIDs.Reconnaissance },
            };
            game.AttachNode(reconnaissanceTeam, origin);

            List<AIMissionProposal> proposals = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .Where(candidate => candidate.MissionTypeID == MissionTypeIDs.Reconnaissance)
                .ToList();

            Assert.IsTrue(proposals.Count > 0);
            Assert.IsTrue(
                proposals.Any(proposal =>
                    proposal.TargetPlanet.InstanceID == outerRimTarget.InstanceID
                )
            );
        }

        [Test]
        public void Plan_WithNonMainRecruiter_DoesNotAddRecruitmentProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector planetSector = AITestSceneBuilder.AddSector(game, "sector1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                planetSector,
                "p1",
                empire.InstanceID
            );
            Officer officer = CreateRecruiter("officer", empire.InstanceID, isMain: false);
            game.AttachNode(officer, planet);
            AddRecruitableOfficer(game, empire.InstanceID);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIMissionPlanner().Plan(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == RecruitmentMission.MissionTypeID)
            );
        }

        [Test]
        public void Plan_WithMainRecruiter_AddsRecruitmentProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector planetSector = AITestSceneBuilder.AddSector(game, "sector1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                planetSector,
                "p1",
                empire.InstanceID
            );
            Officer officer = CreateRecruiter("officer", empire.InstanceID, isMain: true);
            game.AttachNode(officer, planet);
            AddRecruitableOfficer(game, empire.InstanceID);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIMissionPlanner().Plan(context);

            Assert.IsTrue(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == RecruitmentMission.MissionTypeID)
            );
        }

        [Test]
        public void Plan_WithMultipleQualifiedRecruiters_UsesLowestDiplomacyOfficer()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector planetSector = AITestSceneBuilder.AddSector(game, "sector1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                planetSector,
                "p1",
                empire.InstanceID
            );
            Officer diplomat = CreateRecruiter("diplomat", empire.InstanceID, isMain: true);
            diplomat.Ratings[SkillRating.Diplomacy] = 100;
            Officer recruiter = CreateRecruiter("recruiter", empire.InstanceID, isMain: true);
            recruiter.Ratings[SkillRating.Diplomacy] = 20;
            game.AttachNode(diplomat, planet);
            game.AttachNode(recruiter, planet);
            AddRecruitableOfficer(game, empire.InstanceID);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            string[] recruiterIds = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == RecruitmentMission.MissionTypeID)
                .Select(proposal => proposal.Participant.InstanceID)
                .Distinct()
                .ToArray();

            CollectionAssert.AreEqual(new[] { recruiter.InstanceID }, recruiterIds);
        }

        [Test]
        public void Plan_WithPreferredRecruiter_OnlyAssignsRecruitmentToOfficer()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector planetSector = AITestSceneBuilder.AddSector(game, "sector1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                planetSector,
                "p1",
                empire.InstanceID
            );
            Officer recruiter = CreateRecruiter("recruiter", empire.InstanceID, isMain: true);
            game.AttachNode(recruiter, planet);
            AddRecruitableOfficer(game, empire.InstanceID);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            string[] missionTypeIds = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.Participant == recruiter)
                .Select(proposal => proposal.MissionTypeID)
                .Distinct()
                .ToArray();

            CollectionAssert.AreEqual(new[] { RecruitmentMission.MissionTypeID }, missionTypeIds);
        }

        [Test]
        public void Plan_WithLimitedRecruitmentFrontier_RetainsHighestScoringPlanets()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet lowestSupport = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "lowest-support",
                empire.InstanceID
            );
            Planet lowSupport = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "low-support",
                empire.InstanceID
            );
            Planet highSupport = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "high-support",
                empire.InstanceID
            );
            Planet highestSupport = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "highest-support",
                empire.InstanceID
            );
            lowestSupport.SetPopularSupport(empire.InstanceID, 10);
            lowSupport.SetPopularSupport(empire.InstanceID, 30);
            highSupport.SetPopularSupport(empire.InstanceID, 70);
            highestSupport.SetPopularSupport(empire.InstanceID, 90);
            Officer officer = CreateRecruiter("officer", empire.InstanceID, isMain: true);
            game.AttachNode(officer, lowestSupport);
            AddRecruitableOfficer(game, empire.InstanceID);
            game.Config.AI.MissionPlanning.RetainedAlternativesPerMission = 2;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            string[] targetIds = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == RecruitmentMission.MissionTypeID)
                .OrderByDescending(proposal => proposal.Score)
                .Select(proposal => proposal.TargetPlanet.InstanceID)
                .ToArray();

            CollectionAssert.AreEqual(
                new[] { highestSupport.InstanceID, highSupport.InstanceID },
                targetIds
            );
        }

        [Test]
        public void Plan_WithKnownSabotageTarget_AddsExecutableTargetedProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Building building = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "target-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            SpecialForces participant = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            participant.Ratings[SkillRating.Espionage] = 100;
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .First(candidate => candidate.MissionTypeID == SabotageMission.MissionTypeID);

            Assert.AreEqual(building.InstanceID, proposal.SelectedTarget.InstanceID);
            Assert.IsTrue(proposal.CanExecute(context));

            proposal.Execute(context);

            SabotageMission mission = game.GetSceneNodesByType<SabotageMission>().Single();
            Assert.AreEqual(building.InstanceID, mission.SabotageTargetInstanceID);
        }

        [Test]
        public void Plan_WithKnownTargetWithoutDefenderIntel_AddsSabotageProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.MissionPlanning.MinimumMissionScore = 0;
            game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int> { { -1000, 0 } };
            game.Config.ProbabilityTables.Mission.Sabotage = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            Building facility = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            SpecialForces saboteur = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            saboteur.Ratings[SkillRating.Espionage] = 100;
            saboteur.Ratings[SkillRating.Combat] = 100;
            game.AttachNode(saboteur, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            empire.Fog.Snapshots[sector.InstanceID].Planets[target.InstanceID].RevealedCategories =
                PlanetIntelligenceCategory.Planet | PlanetIntelligenceCategory.Buildings;

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
                .ToArray();

            Assert.IsNotEmpty(proposals);
            Assert.IsTrue(
                proposals.All(proposal => proposal.SelectedTarget.InstanceID == facility.InstanceID)
            );
        }

        [Test]
        public void Plan_WithDuplicateSabotageTargetTypes_OffersEachDistinctTarget()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Building first = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "shipyard-a",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Building second = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "shipyard-b",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            first.TypeID = "SHIPYARD";
            second.TypeID = first.TypeID;
            SpecialForces participant = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            participant.Ratings[SkillRating.Espionage] = 100;
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == SabotageMission.MissionTypeID)
                .ToArray();

            CollectionAssert.AreEquivalent(
                new[] { first.InstanceID, second.InstanceID },
                proposals.Select(proposal => proposal.SelectedTarget.InstanceID)
            );
        }

        [Test]
        public void Plan_WithSeveralActiveHostileMissions_AddsAdditionalSabotageProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Building building = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "target-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            for (int index = 0; index < 3; index++)
            {
                StubMission activeMission = EntityFactory.CreateMission(
                    $"active-hostile-mission-{index}",
                    empire.InstanceID,
                    target.InstanceID
                );
                activeMission.ConfigKey = InciteUprisingMission.MissionTypeID;
                game.AttachNode(activeMission, target);
            }

            SpecialForces participant = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            participant.Ratings[SkillRating.Espionage] = 100;
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(candidate => candidate.MissionTypeID == SabotageMission.MissionTypeID)
                .OrderByDescending(candidate => candidate.Score)
                .First();

            Assert.AreEqual(building.InstanceID, proposal.SelectedTarget.InstanceID);
        }

        [Test]
        public void Plan_WithActiveSabotageMission_ExcludesItsSelectedTarget()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Building activeTarget = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "active-target",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Building availableTarget = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "available-target",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            SpecialForces activeParticipant = CreateSpecialForces(
                "active-saboteur",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            SpecialForces availableParticipant = CreateSpecialForces(
                "available-saboteur",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            availableParticipant.Ratings[SkillRating.Espionage] = 100;
            game.AttachNode(activeParticipant, origin);
            game.AttachNode(availableParticipant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITurnContext initialContext = AITestSceneBuilder.CreateContext(game, empire);
            new AIMissionProposal(
                new[] { activeParticipant },
                SabotageMission.MissionTypeID,
                target,
                selectedTarget: activeTarget
            ).Execute(initialContext);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal =>
                    proposal.MissionTypeID == SabotageMission.MissionTypeID
                    && proposal.Participant == availableParticipant
                )
                .ToArray();

            Assert.IsFalse(
                proposals.Any(proposal =>
                    proposal.SelectedTarget.InstanceID == activeTarget.InstanceID
                )
            );
            Assert.IsTrue(
                proposals.Any(proposal =>
                    proposal.SelectedTarget.InstanceID == availableTarget.InstanceID
                )
            );
        }

        [Test]
        public void Plan_WithShieldBlockedAttack_PrioritizesBlockingShield()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet attackTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "attack-target",
                rebels.InstanceID
            );
            Planet largerTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "larger-target",
                rebels.InstanceID
            );
            AddShield(game, attackTarget, "shield-1", rebels.InstanceID);
            AddShield(game, attackTarget, "shield-2", rebels.InstanceID);
            for (int index = 0; index < 3; index++)
            {
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    largerTarget,
                    $"shipyard-{index}",
                    BuildingType.Shipyard,
                    ManufacturingType.Ship
                );
            }

            Fleet attackFleet = EntityFactory.CreateFleet("attack-fleet", empire.InstanceID);
            attackFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                TargetPlanetId = attackTarget.InstanceID,
            };
            game.AttachNode(attackFleet, origin);
            SpecialForces participant = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, attackTarget);
            AITestSceneBuilder.RevealPlanet(game, empire, largerTarget);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(candidate => candidate.MissionTypeID == SabotageMission.MissionTypeID)
                .OrderByDescending(candidate => candidate.Score)
                .First();

            Assert.AreEqual(attackTarget.InstanceID, proposal.TargetPlanet.InstanceID);
            Assert.IsTrue(((Building)proposal.SelectedTarget).IsPlanetaryShieldGenerator());
        }

        [Test]
        public void Plan_WithAttackPreparationTargets_OffersEachEligibleTarget()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            target.SetPopularSupport(rebels.InstanceID, 40);
            target.SetPopularSupport(empire.InstanceID, 60);

            Building defense = AITestSceneBuilder.CreateBuildingTemplate(
                "defense",
                BuildingType.Weapon
            );
            defense.OwnerInstanceID = rebels.InstanceID;
            game.AttachNode(defense, target);
            Regiment regiment = AITestSceneBuilder.CreateRegiment("regiment", rebels.InstanceID);
            game.AttachNode(regiment, target);
            Starfighter starfighter = AITestSceneBuilder.CreateStarfighter(
                "starfighter",
                rebels.InstanceID
            );
            game.AttachNode(starfighter, target);
            Building shipyard = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );

            Fleet attackFleet = EntityFactory.CreateFleet("attack-fleet", empire.InstanceID);
            attackFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                TargetPlanetId = target.InstanceID,
            };
            game.AttachNode(attackFleet, origin);
            SpecialForces participant = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == SabotageMission.MissionTypeID)
                .ToArray();

            CollectionAssert.AreEquivalent(
                new[]
                {
                    defense.InstanceID,
                    regiment.InstanceID,
                    starfighter.InstanceID,
                    shipyard.InstanceID,
                },
                proposals.Select(proposal => proposal.SelectedTarget.InstanceID)
            );
        }

        [Test]
        public void Plan_WithAttackTargetAndMixedSabotageTargets_PrioritizesShieldGenerator()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Building shield = AddShield(game, target, "shield", rebels.InstanceID);
            Building battery = AITestSceneBuilder.CreateBuildingTemplate(
                "battery",
                BuildingType.Weapon
            );
            battery.OwnerInstanceID = rebels.InstanceID;
            game.AttachNode(battery, target);
            Regiment regiment = AITestSceneBuilder.CreateRegiment("regiment", rebels.InstanceID);
            game.AttachNode(regiment, target);
            Fleet attackFleet = EntityFactory.CreateFleet("attack-fleet", empire.InstanceID);
            attackFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                TargetPlanetId = target.InstanceID,
            };
            game.AttachNode(attackFleet, origin);
            SpecialForces participant = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == SabotageMission.MissionTypeID)
                .ToArray();

            CollectionAssert.AreEquivalent(
                new[] { shield.InstanceID, battery.InstanceID, regiment.InstanceID },
                proposals.Select(proposal => proposal.SelectedTarget.InstanceID)
            );
            double shieldScore = proposals
                .Single(proposal => proposal.SelectedTarget.InstanceID == shield.InstanceID)
                .Score;
            Assert.IsTrue(
                proposals
                    .Where(proposal => proposal.SelectedTarget.InstanceID != shield.InstanceID)
                    .All(proposal => shieldScore > proposal.Score)
            );
        }

        [Test]
        public void Plan_WithAttackTargetAndOnlyGarrisonedRegiment_AddsSabotageProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Regiment regiment = AITestSceneBuilder.CreateRegiment("regiment", rebels.InstanceID);
            game.AttachNode(regiment, target);
            Fleet attackFleet = EntityFactory.CreateFleet("attack-fleet", empire.InstanceID);
            attackFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                TargetPlanetId = target.InstanceID,
            };
            game.AttachNode(attackFleet, origin);
            SpecialForces participant = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            participant.Ratings[SkillRating.Espionage] = 100;
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.MissionTypeID == SabotageMission.MissionTypeID);

            Assert.AreEqual(regiment.InstanceID, proposal.SelectedTarget.InstanceID);
        }

        [TestCase(BuildingType.Shipyard, ManufacturingType.Ship)]
        [TestCase(BuildingType.TrainingFacility, ManufacturingType.Troop)]
        [TestCase(BuildingType.ConstructionFacility, ManufacturingType.Building)]
        public void Plan_NoAttackWithProductionAndEconomicTargets_OffersOnlyProductionFacility(
            BuildingType buildingType,
            ManufacturingType productionType
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            Building facility = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "facility",
                buildingType,
                productionType
            );
            foreach (
                BuildingType economicType in new[] { BuildingType.Mine, BuildingType.Refinery }
            )
            {
                Building economic = AITestSceneBuilder.CreateBuildingTemplate(
                    economicType.ToString(),
                    economicType
                );
                economic.OwnerInstanceID = rebels.InstanceID;
                economic.ConstructionCost = facility.ConstructionCost * 10;
                game.AttachNode(economic, target);
            }
            AddShield(game, target, "shield", rebels.InstanceID);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("regiment", rebels.InstanceID),
                target
            );
            SpecialForces saboteur = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            saboteur.Ratings[SkillRating.Espionage] = 100;
            saboteur.Ratings[SkillRating.Combat] = 100;
            game.AttachNode(saboteur, origin);
            target.SetPopularSupport(rebels.InstanceID, 100);
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
                .ToArray();

            Assert.AreEqual(1, proposals.Length);
            Assert.AreEqual(facility.InstanceID, proposals[0].SelectedTarget.InstanceID);
        }

        [TestCase(BuildingType.Mine)]
        [TestCase(BuildingType.Refinery)]
        public void Plan_NoAttackWithoutProductionFacility_OffersEconomicTarget(BuildingType type)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            Building economic = AITestSceneBuilder.CreateBuildingTemplate("economic", type);
            economic.OwnerInstanceID = rebels.InstanceID;
            game.AttachNode(economic, target);
            AddShield(game, target, "shield", rebels.InstanceID);
            SpecialForces saboteur = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            saboteur.Ratings[SkillRating.Espionage] = 100;
            saboteur.Ratings[SkillRating.Combat] = 100;
            game.AttachNode(saboteur, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.MissionTypeID == MissionTypeIDs.Sabotage);

            Assert.AreEqual(economic.InstanceID, proposal.SelectedTarget.InstanceID);
        }

        [TestCase(BuildingType.Mine)]
        [TestCase(BuildingType.Refinery)]
        public void Plan_AttackTargetWithOnlyEconomicFacility_OffersNoSabotage(BuildingType type)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            Building economic = AITestSceneBuilder.CreateBuildingTemplate("economic", type);
            economic.OwnerInstanceID = rebels.InstanceID;
            game.AttachNode(economic, target);
            Fleet attackFleet = EntityFactory.CreateFleet("attack-fleet", empire.InstanceID);
            attackFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                TargetPlanetId = target.InstanceID,
            };
            game.AttachNode(attackFleet, origin);
            SpecialForces saboteur = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            game.AttachNode(saboteur, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            List<AIProposal> proposals = new AIMissionPlanner().Plan(
                AITestSceneBuilder.CreateContext(game, empire)
            );

            Assert.IsFalse(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
            );
        }

        [Test]
        public void Plan_AttackTargetWithProductionAndEconomicFacilities_OffersOnlyProductionFacility()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 0;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            Building facility = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "facility",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Building mine = AITestSceneBuilder.CreateBuildingTemplate("mine", BuildingType.Mine);
            mine.OwnerInstanceID = rebels.InstanceID;
            mine.ConstructionCost = facility.ConstructionCost * 10;
            game.AttachNode(mine, target);
            Fleet attackFleet = EntityFactory.CreateFleet("attack-fleet", empire.InstanceID);
            attackFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                TargetPlanetId = target.InstanceID,
            };
            game.AttachNode(attackFleet, origin);
            SpecialForces saboteur = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            game.AttachNode(saboteur, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.MissionTypeID == MissionTypeIDs.Sabotage);

            Assert.AreEqual(facility.InstanceID, proposal.SelectedTarget.InstanceID);
        }

        [Test]
        public void Plan_NoAttackWithOnlyMilitaryTargets_OffersNoSabotage()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            AddShield(game, target, "shield", rebels.InstanceID);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("regiment", rebels.InstanceID),
                target
            );
            SpecialForces saboteur = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            game.AttachNode(saboteur, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            List<AIProposal> proposals = new AIMissionPlanner().Plan(
                AITestSceneBuilder.CreateContext(game, empire)
            );

            Assert.IsFalse(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
            );
        }

        [TestCase(100, 0, true, "rebels", MissionTypeIDs.Sabotage, "ship")]
        [TestCase(0, 100, true, "rebels", MissionTypeIDs.DeathStarSabotage, "station")]
        [TestCase(100, 100, false, "rebels", MissionTypeIDs.DeathStarSabotage, "station")]
        [TestCase(100, 100, false, "empire", MissionTypeIDs.DeathStarSabotage, "station")]
        [TestCase(100, 100, false, null, MissionTypeIDs.DeathStarSabotage, "station")]
        [TestCase(100, 100, false, "empire", MissionTypeIDs.DeathStarSabotage, "station", false)]
        [TestCase(100, 100, false, "rebels", MissionTypeIDs.DeathStarSabotage, "station", false)]
        [TestCase(100, 100, true, "rebels", MissionTypeIDs.DeathStarSabotage, "station", false)]
        public void Plan_MixedHostileFleet_RespectsSuccessFloorAndAttackOrders(
            int regularChance,
            int stationChance,
            bool preparingAttack,
            string planetOwner,
            string expectedMission,
            string expectedTarget,
            bool colonized = true
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 1;
            game.Config.ProbabilityTables.Mission.Sabotage = new() { [0] = regularChance };
            game.Config.ProbabilityTables.Mission.DeathStarSabotage = new() { [0] = stationChance };
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage,
                MissionTypeIDs.DeathStarSabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", planetOwner);
            target.IsColonized = colonized;
            Fleet hostileFleet = EntityFactory.CreateFleet("hostile-fleet", rebels.InstanceID);
            CapitalShip ship = AITestSceneBuilder.CreateCapitalShip("ship", rebels.InstanceID);
            game.AttachNode(hostileFleet, target);
            game.AttachNode(ship, hostileFleet);
            CapitalShip station = AITestSceneBuilder.CreateCapitalShip(
                "station",
                rebels.InstanceID
            );
            station.CanDestroyPlanets = true;
            game.AttachNode(station, hostileFleet);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("cargo-regiment", rebels.InstanceID),
                ship
            );
            game.AttachNode(
                AITestSceneBuilder.CreateStarfighter("cargo-fighter", rebels.InstanceID),
                ship
            );
            if (preparingAttack)
            {
                Fleet attackFleet = EntityFactory.CreateFleet("attack-fleet", empire.InstanceID);
                attackFleet.Order = new FleetOrder
                {
                    OrderType = FleetOrderType.Attack,
                    TargetPlanetId = target.InstanceID,
                };
                game.AttachNode(attackFleet, origin);
            }
            SpecialForces saboteur = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                MissionTypeIDs.Sabotage,
                MissionTypeIDs.DeathStarSabotage
            );
            saboteur.Ratings[SkillRating.Espionage] = 100;
            game.AttachNode(saboteur, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.IsSabotage);

            Assert.AreEqual(expectedMission, proposal.MissionTypeID);
            Assert.AreEqual(expectedTarget, proposal.SelectedTarget.InstanceID);
            Assert.IsTrue(proposal.CanExecute(context));
            proposal.Execute(context);
            Assert.AreEqual(
                expectedTarget,
                game.GetSceneNodesByType<SabotageMission>().Single().SabotageTargetInstanceID
            );
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void Plan_PlanetDestroyer_OffersSabotageOnlyAfterFleetArrival(
            bool fleetInTransit,
            bool expected
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.ProbabilityTables.Mission.DeathStarSabotage = new() { [0] = 100 };
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            CapitalShip ship = MissionSceneBuilder.AddPlanetDestroyer(
                game,
                target,
                rebels.InstanceID
            );
            if (fleetInTransit)
                ship.GetParentOfType<Fleet>().Movement = TestMovement.Create(transitTicks: 4);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            foreach (string id in new[] { "saboteur", "decoy" })
            {
                SpecialForces agent = CreateSpecialForces(
                    id,
                    empire.InstanceID,
                    MissionTypeIDs.DeathStarSabotage
                );
                agent.Ratings[SkillRating.Espionage] = 100;
                game.AttachNode(agent, origin);
            }

            bool offered = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .Any(proposal => proposal.MissionTypeID == MissionTypeIDs.DeathStarSabotage);

            Assert.IsNull(ship.Movement);
            Assert.AreEqual(expected, offered);
        }

        [TestCase(ManufacturingStatus.Building, false)]
        [TestCase(ManufacturingStatus.Delivering, false)]
        [TestCase(ManufacturingStatus.Complete, true)]
        public void Plan_AttackTargetWithUnavailableCapitalShip_OffersNoSabotage(
            ManufacturingStatus status,
            bool inTransit
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            Fleet hostileFleet = EntityFactory.CreateFleet("hostile-fleet", rebels.InstanceID);
            CapitalShip ship = AITestSceneBuilder.CreateCapitalShip("ship", rebels.InstanceID);
            ship.ManufacturingStatus = status;
            ship.Movement = inTransit ? TestMovement.Create(transitTicks: 10) : null;
            game.AttachNode(hostileFleet, target);
            game.AttachNode(ship, hostileFleet);
            Fleet attackFleet = EntityFactory.CreateFleet("attack-fleet", empire.InstanceID);
            attackFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                TargetPlanetId = target.InstanceID,
            };
            game.AttachNode(attackFleet, origin);
            SpecialForces saboteur = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            saboteur.Ratings[SkillRating.Espionage] = 100;
            game.AttachNode(saboteur, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            List<AIProposal> proposals = new AIMissionPlanner().Plan(
                AITestSceneBuilder.CreateContext(game, empire)
            );

            Assert.IsFalse(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
            );
        }

        [TestCase(ManufacturingStatus.Building)]
        [TestCase(ManufacturingStatus.Delivering)]
        public void Plan_NoAttackWithUnfinishedProductionFacility_OffersEconomicFallback(
            ManufacturingStatus status
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            Building facility = AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "facility",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            facility.ManufacturingStatus = status;
            Building mine = AITestSceneBuilder.CreateBuildingTemplate("mine", BuildingType.Mine);
            mine.OwnerInstanceID = rebels.InstanceID;
            game.AttachNode(mine, target);
            SpecialForces saboteur = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            saboteur.Ratings[SkillRating.Espionage] = 100;
            saboteur.Ratings[SkillRating.Combat] = 100;
            game.AttachNode(saboteur, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.MissionTypeID == MissionTypeIDs.Sabotage);

            Assert.AreEqual(mine.InstanceID, proposal.SelectedTarget.InstanceID);
        }

        [Test]
        public void Plan_WithDecoyIntents_OffersCandidatesWhilePreservingIntents()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            SpecialForces leadSpy = CreateSpecialForces(
                "lead-spy",
                empire.InstanceID,
                EspionageMission.MissionTypeID
            );
            leadSpy.Ratings[SkillRating.Espionage] = 90;
            SpecialForces specialForcesDecoy = CreateSpecialForces(
                "special-forces-decoy",
                empire.InstanceID,
                EspionageMission.MissionTypeID
            );
            specialForcesDecoy.Ratings[SkillRating.Espionage] = 60;
            Officer officerDecoy = EntityFactory.CreateOfficer("officer-decoy", empire.InstanceID);
            officerDecoy.Ratings[SkillRating.Espionage] = 100;
            game.AttachNode(leadSpy, origin);
            game.AttachNode(specialForcesDecoy, origin);
            game.AttachNode(officerDecoy, origin);

            AITestSceneBuilder.RevealPlanet(game, empire, target);
            game.CurrentTick = game.Config.AI.MissionPlanning.EspionageRefreshIntervalTicks;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            AIMissionPlanner.AssignSpecialForcesIntent(context);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(candidate => candidate.MissionTypeID == EspionageMission.MissionTypeID)
                .ToArray();

            Assert.AreEqual(
                SpecialForcesIntent.PrimaryAgent,
                context.GetSpecialForcesIntent(leadSpy)
            );
            Assert.AreEqual(
                SpecialForcesIntent.Decoy,
                context.GetSpecialForcesIntent(specialForcesDecoy)
            );
            Assert.IsTrue(proposals.Any(proposal => proposal.Participant == leadSpy));
            Assert.IsTrue(proposals.Any(proposal => proposal.Participant == specialForcesDecoy));
        }

        [Test]
        public void Plan_WithMobileHeadquartersEspionageAgent_OffersCandidatesWhilePreservingIntents()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet remoteOrigin = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "a-remote-origin",
                empire.InstanceID
            );
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "z-headquarters",
                empire.InstanceID
            );
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            headquarters.AddVisitor(empire.InstanceID);
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            empire.Settings.Headquarters.IsMobile = true;
            SpecialForces remoteAgent = CreateSpecialForces(
                "remote-agent",
                empire.InstanceID,
                EspionageMission.MissionTypeID
            );
            SpecialForces headquartersAgent = CreateSpecialForces(
                "headquarters-agent",
                empire.InstanceID,
                EspionageMission.MissionTypeID
            );
            remoteAgent.Ratings[SkillRating.Espionage] = 90;
            headquartersAgent.Ratings[SkillRating.Espionage] = 90;
            Officer officerDecoy = EntityFactory.CreateOfficer("officer-decoy", empire.InstanceID);
            officerDecoy.Ratings[SkillRating.Espionage] = 100;
            game.AttachNode(remoteAgent, remoteOrigin);
            game.AttachNode(headquartersAgent, headquarters);
            game.AttachNode(officerDecoy, remoteOrigin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            game.CurrentTick = game.Config.AI.MissionPlanning.EspionageRefreshIntervalTicks;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(candidate => candidate.MissionTypeID == EspionageMission.MissionTypeID)
                .ToArray();

            Assert.AreEqual(
                SpecialForcesIntent.PrimaryAgent,
                context.GetSpecialForcesIntent(headquartersAgent)
            );
            Assert.AreEqual(SpecialForcesIntent.Decoy, context.GetSpecialForcesIntent(remoteAgent));
            Assert.IsTrue(
                proposals.Any(proposal =>
                    proposal.Participant == headquartersAgent
                    && proposal.TargetPlanet == headquarters
                )
            );
            Assert.IsTrue(proposals.Any(proposal => proposal.Participant == remoteAgent));
        }

        [Test]
        public void Plan_WithoutQualifiedSpecialForces_DoesNotAssignOfficerDecoy()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            SpecialForces leadSpy = CreateSpecialForces(
                "lead-spy",
                empire.InstanceID,
                EspionageMission.MissionTypeID
            );
            leadSpy.Ratings[SkillRating.Espionage] = 100;
            Officer officerDecoy = EntityFactory.CreateOfficer("officer-decoy", empire.InstanceID);
            officerDecoy.Ratings[SkillRating.Espionage] = 80;
            game.AttachNode(leadSpy, origin);
            game.AttachNode(officerDecoy, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            game.CurrentTick = game.Config.AI.MissionPlanning.EspionageRefreshIntervalTicks;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate =>
                    candidate.MissionTypeID == EspionageMission.MissionTypeID
                    && candidate.Participant == leadSpy
                );

            Assert.IsEmpty(proposal.DecoyParticipants);
        }

        [Test]
        public void Execute_WithDecoy_CreatesMissionWithSeparateParticipantRoles()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Officer leadSpy = EntityFactory.CreateOfficer("lead-spy", empire.InstanceID);
            leadSpy.Ratings[SkillRating.Espionage] = 80;
            SpecialForces decoy = CreateSpecialForces(
                "decoy",
                empire.InstanceID,
                EspionageMission.MissionTypeID
            );
            SpecialForces primaryAgent = CreateSpecialForces(
                "primary-agent",
                empire.InstanceID,
                EspionageMission.MissionTypeID
            );
            decoy.Ratings[SkillRating.Espionage] = 60;
            primaryAgent.Ratings[SkillRating.Espionage] = 40;
            game.AttachNode(leadSpy, origin);
            game.AttachNode(decoy, origin);
            game.AttachNode(primaryAgent, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            game.CurrentTick = game.Config.AI.MissionPlanning.EspionageRefreshIntervalTicks;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            AIMissionPlanner.AssignSpecialForcesIntent(context);
            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate =>
                    candidate.MissionTypeID == EspionageMission.MissionTypeID
                    && candidate.Participant == leadSpy
                );
            context.SetSelectedProposals(new[] { proposal });
            new AIMissionSelector(new AISelectionState()).FinalizeSelection(context);
            proposal = context.SelectedProposals.OfType<AIMissionProposal>().Single();

            proposal.Execute(context);

            EspionageMission mission = game.GetSceneNodesByType<EspionageMission>().Single();
            CollectionAssert.AreEqual(new[] { leadSpy }, mission.GetMainParticipants());
            CollectionAssert.AreEqual(new[] { primaryAgent }, mission.GetDecoyParticipants());
        }

        [Test]
        public void Plan_WithStaleEnemyIntel_AllowsSabotageButStillExcludesUprisings()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.MissionPlanning.MinimumMissionScore = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "target-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            target.AddVisitor(empire.InstanceID);
            SpecialForces participant = CreateSpecialForces(
                "agent",
                empire.InstanceID,
                EspionageMission.MissionTypeID,
                SabotageMission.MissionTypeID,
                InciteUprisingMission.MissionTypeID
            );
            participant.Ratings[SkillRating.Espionage] = 100;
            participant.Ratings[SkillRating.Combat] = 100;
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            game.CurrentTick =
                game.Config.AI.MissionPlanning.EspionageRefreshIntervalTicks
                + game.Config.AI.MissionPlanning.HostileMissionMaximumIntelAgeTicks;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .ToArray();

            Assert.IsTrue(
                proposals.Any(proposal => proposal.MissionTypeID == EspionageMission.MissionTypeID)
            );
            Assert.IsTrue(
                proposals.Any(proposal => proposal.MissionTypeID == SabotageMission.MissionTypeID)
            );
            Assert.IsFalse(
                proposals.Any(proposal =>
                    proposal.MissionTypeID == InciteUprisingMission.MissionTypeID
                )
            );
        }

        [TestCase(1)]
        [TestCase(2)]
        public void Plan_WithStaleAttackShield_AddsSabotageProposal(int shieldCount)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            for (int index = 0; index < shieldCount; index++)
                AddShield(game, target, $"shield-{index}", rebels.InstanceID);
            Fleet attackFleet = EntityFactory.CreateFleet("attack-fleet", empire.InstanceID);
            attackFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            game.AttachNode(attackFleet, origin);
            SpecialForces participant = CreateSpecialForces(
                "saboteur",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            game.CurrentTick =
                game.Config.AI.MissionPlanning.HostileMissionMaximumIntelAgeTicks + 1;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .ToArray();

            Assert.IsTrue(
                proposals.Any(proposal =>
                    proposal.MissionTypeID == SabotageMission.MissionTypeID
                    && proposal.TargetPlanet.InstanceID == target.InstanceID
                    && ((Building)proposal.SelectedTarget).IsPlanetaryShieldGenerator()
                )
            );
        }

        [Test]
        public void Plan_StaleAttackSnapshot_OffersOnlyKnownCompletedShield()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 0;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(game, sector, "origin", empire.InstanceID);
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 1;
            SpecialForces decoy = CreateSpecialForces(
                "sabotage-decoy",
                empire.InstanceID,
                MissionTypeIDs.Sabotage
            );
            decoy.Ratings[SkillRating.Espionage] = 99;
            game.AttachNode(decoy, origin);
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            Building completed = AddShield(game, target, "completed", rebels.InstanceID);
            Building unfinished = AddShield(game, target, "unfinished", rebels.InstanceID);
            unfinished.ManufacturingStatus = ManufacturingStatus.Building;
            Fleet fleet = EntityFactory.CreateFleet("attack-fleet", empire.InstanceID);
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                TargetPlanetId = target.InstanceID,
            };
            game.AttachNode(fleet, origin);
            game.AttachNode(
                CreateSpecialForces("saboteur", empire.InstanceID, MissionTypeIDs.Sabotage),
                origin
            );
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            unfinished.ManufacturingStatus = ManufacturingStatus.Complete;
            game.CurrentTick =
                game.Config.AI.MissionPlanning.HostileMissionMaximumIntelAgeTicks + 1;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            var proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == MissionTypeIDs.Sabotage)
                .ToList();

            Assert.IsNotEmpty(proposals);
            Assert.IsTrue(
                proposals.All(proposal =>
                    proposal.SelectedTarget.InstanceID == completed.InstanceID
                )
            );
        }

        [Test]
        public void Plan_WithMultipleSpies_OffersEveryDistinctTarget()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet firstTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "target-1",
                rebels.InstanceID
            );
            Planet secondTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "target-2",
                rebels.InstanceID
            );
            for (int index = 1; index <= 2; index++)
            {
                SpecialForces spy = CreateSpecialForces(
                    $"spy-{index}",
                    empire.InstanceID,
                    EspionageMission.MissionTypeID
                );
                spy.Ratings[SkillRating.Espionage] = 100;
                game.AttachNode(spy, origin);
            }
            AITestSceneBuilder.RevealPlanet(game, empire, firstTarget);
            AITestSceneBuilder.RevealPlanet(game, empire, secondTarget);
            game.CurrentTick = game.Config.AI.MissionPlanning.EspionageRefreshIntervalTicks;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            string[] targetIds = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.MissionTypeID == EspionageMission.MissionTypeID)
                .Select(proposal => proposal.TargetPlanet.InstanceID)
                .Distinct()
                .OrderBy(instanceId => instanceId)
                .ToArray();

            CollectionAssert.AreEqual(
                new[] { firstTarget.InstanceID, secondTarget.InstanceID },
                targetIds
            );
        }

        [Test]
        public void Plan_WithQualifiedTrainerAndStudent_AddsTeamTrainingProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(game, system, "p1", empire.InstanceID);
            Officer trainer = CreateJedi("trainer", empire.InstanceID, 100, isTrainer: true);
            Officer student = CreateJedi("student", empire.InstanceID, 20, isTrainer: false);
            game.AttachNode(trainer, planet);
            game.AttachNode(student, planet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .ToArray();
            AIMissionProposal proposal = proposals.Single(candidate =>
                candidate.MissionTypeID == JediTrainingMission.MissionTypeID
            );

            CollectionAssert.AreEquivalent(new[] { trainer, student }, proposal.Participants);
            Assert.IsTrue(proposal.CanExecute(context));
            Assert.IsFalse(
                proposals.Any(candidate =>
                    candidate != proposal && candidate.Participants.Contains(trainer)
                )
            );
        }

        [Test]
        public void Plan_WithQualifiedTrainerAndNoKnownStudent_AllowsOtherMissionProposals()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(game, system, "p1", empire.InstanceID);
            planet.AddVisitor(empire.InstanceID);
            Officer trainer = CreateJedi("trainer", empire.InstanceID, 100, isTrainer: true);
            trainer.Ratings[SkillRating.Diplomacy] = 100;
            game.AttachNode(trainer, planet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .ToArray();

            Assert.IsTrue(proposals.Any(proposal => proposal.Participants.Contains(trainer)));
        }

        [Test]
        public void Plan_WithQualifiedTrainerAndRemoteStudent_AllowsOtherMissionProposals()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet trainerPlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "trainer-planet",
                empire.InstanceID
            );
            Planet studentPlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "student-planet",
                empire.InstanceID
            );
            trainerPlanet.AddVisitor(empire.InstanceID);
            Officer trainer = CreateJedi("trainer", empire.InstanceID, 100, isTrainer: true);
            trainer.Ratings[SkillRating.Diplomacy] = 100;
            Officer student = CreateJedi("student", empire.InstanceID, 20, isTrainer: false);
            game.AttachNode(trainer, trainerPlanet);
            game.AttachNode(student, studentPlanet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .ToArray();

            Assert.IsFalse(
                proposals.Any(proposal =>
                    proposal.MissionTypeID == JediTrainingMission.MissionTypeID
                )
            );
            Assert.IsTrue(proposals.Any(proposal => proposal.Participants.Contains(trainer)));
        }

        [Test]
        public void Plan_WithCapturedFriendlyOfficer_AddsRescueProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet prison = AITestSceneBuilder.AddPlanet(game, system, "prison", rebels.InstanceID);
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", empire.InstanceID);
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = rebels.InstanceID;
            game.AttachNode(prisoner, prison);
            SpecialForces participant = CreateSpecialForces(
                "rescuer",
                empire.InstanceID,
                RescueMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, prison);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.MissionTypeID == RescueMission.MissionTypeID);

            Assert.AreEqual(prisoner.InstanceID, proposal.TargetOfficer.InstanceID);
            Assert.IsTrue(proposal.CanExecute(context));
        }

        [Test]
        public void Plan_WithCapturedFriendlyOfficerAboardFleet_AddsRescueProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet prison = AITestSceneBuilder.AddPlanet(game, system, "prison", rebels.InstanceID);
            Fleet fleet = EntityFactory.CreateFleet("fleet", rebels.InstanceID);
            CapitalShip ship = AITestSceneBuilder.CreateCapitalShip("ship", rebels.InstanceID);
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", empire.InstanceID);
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = rebels.InstanceID;
            game.AttachNode(fleet, prison);
            game.AttachNode(ship, fleet);
            game.AttachNode(prisoner, ship);
            SpecialForces participant = CreateSpecialForces(
                "rescuer",
                empire.InstanceID,
                RescueMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, prison);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.MissionTypeID == RescueMission.MissionTypeID);

            Assert.AreEqual(prisoner.InstanceID, proposal.TargetOfficer.InstanceID);
            Assert.IsTrue(proposal.CanExecute(context));
        }

        [Test]
        public void Plan_WithCapturedFriendlyOfficerAtUnknownPlanet_DoesNotAddRescueProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet prison = AITestSceneBuilder.AddPlanet(game, system, "prison", rebels.InstanceID);
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", empire.InstanceID);
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = rebels.InstanceID;
            game.AttachNode(prisoner, prison);
            SpecialForces participant = CreateSpecialForces(
                "rescuer",
                empire.InstanceID,
                RescueMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIMissionPlanner().Plan(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == RescueMission.MissionTypeID)
            );
        }

        [Test]
        public void Plan_WithCapturedFriendlyOfficerMovedWithoutObservation_TargetsLastKnownPlanet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet knownPrison = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "known-prison",
                rebels.InstanceID
            );
            Planet hiddenPrison = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "hidden-prison",
                rebels.InstanceID
            );
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", empire.InstanceID);
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = rebels.InstanceID;
            game.AttachNode(prisoner, knownPrison);
            AITestSceneBuilder.RevealPlanet(game, empire, knownPrison);
            game.MoveNode(prisoner, hiddenPrison);
            SpecialForces participant = CreateSpecialForces(
                "rescuer",
                empire.InstanceID,
                RescueMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.MissionTypeID == RescueMission.MissionTypeID);

            Assert.AreEqual(knownPrison.InstanceID, proposal.TargetPlanet.InstanceID);
            Assert.AreEqual(prisoner.InstanceID, proposal.TargetOfficer.InstanceID);
            Assert.AreNotSame(prisoner, proposal.TargetOfficer);
            Assert.IsTrue(proposal.CanExecute(context));
        }

        [Test]
        public void Plan_WithCapturedFriendlyOfficerObservedAfterMove_TargetsObservedPlanet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet firstPrison = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "first-prison",
                rebels.InstanceID
            );
            Planet observedPrison = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "observed-prison",
                rebels.InstanceID
            );
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", empire.InstanceID);
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = rebels.InstanceID;
            game.AttachNode(prisoner, firstPrison);
            AITestSceneBuilder.RevealPlanet(game, empire, firstPrison);
            game.MoveNode(prisoner, observedPrison);
            AITestSceneBuilder.RevealPlanet(game, empire, observedPrison);
            SpecialForces participant = CreateSpecialForces(
                "rescuer",
                empire.InstanceID,
                RescueMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.MissionTypeID == RescueMission.MissionTypeID);

            Assert.AreEqual(observedPrison.InstanceID, proposal.TargetPlanet.InstanceID);
            Assert.AreEqual(prisoner.InstanceID, proposal.TargetOfficer.InstanceID);
            Assert.IsTrue(proposal.CanExecute(context));
        }

        [Test]
        public void Plan_WithOnlyOfficerAvailable_DoesNotAddRescueProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet prison = AITestSceneBuilder.AddPlanet(game, system, "prison", rebels.InstanceID);
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", empire.InstanceID);
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = rebels.InstanceID;
            game.AttachNode(prisoner, prison);
            Officer rescuer = EntityFactory.CreateOfficer("rescuer", empire.InstanceID);
            game.AttachNode(rescuer, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, prison);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIMissionPlanner().Plan(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == RescueMission.MissionTypeID)
            );
        }

        [Test]
        public void Plan_WithCapturedOfficerInTransit_DoesNotAddRescueProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet prison = AITestSceneBuilder.AddPlanet(game, system, "prison", rebels.InstanceID);
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", empire.InstanceID);
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = rebels.InstanceID;
            prisoner.Movement = TestMovement.Create(transitTicks: 10);
            game.AttachNode(prisoner, prison);
            SpecialForces participant = CreateSpecialForces(
                "rescuer",
                empire.InstanceID,
                RescueMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, prison);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIMissionPlanner().Plan(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIMissionProposal>()
                    .Any(proposal => proposal.MissionTypeID == RescueMission.MissionTypeID)
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Plan_WithElapsedDirectCaptiveTransit_UsesKnownDestinationOrLastKnownPlanet(
            bool destinationKnown
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet prison = AITestSceneBuilder.AddPlanet(game, system, "prison", rebels.InstanceID);
            Planet destination = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "destination",
                rebels.InstanceID
            );
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", empire.InstanceID);
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = rebels.InstanceID;
            prisoner.Movement = TestMovement.Create(
                transitTicks: 10,
                destinationPlanetInstanceID: destination.InstanceID
            );
            game.AttachNode(prisoner, prison);
            AITestSceneBuilder.RevealPlanet(game, empire, prison);
            if (destinationKnown)
                AITestSceneBuilder.RevealPlanet(game, empire, destination);
            game.CurrentTick = 10;
            SpecialForces participant = CreateSpecialForces(
                "rescuer",
                empire.InstanceID,
                RescueMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.MissionTypeID == RescueMission.MissionTypeID);

            Assert.AreEqual(
                destinationKnown ? destination.InstanceID : prison.InstanceID,
                proposal.TargetPlanet.InstanceID
            );
            Assert.AreEqual(prisoner.InstanceID, proposal.TargetOfficer.InstanceID);
            Assert.IsTrue(proposal.CanExecute(context));
        }

        [Test]
        public void Plan_WithElapsedRedirectedCarrierTransit_TargetsFinalObservedDestination()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet prison = AITestSceneBuilder.AddPlanet(game, system, "prison", rebels.InstanceID);
            Planet waypoint = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "waypoint",
                rebels.InstanceID
            );
            Planet destination = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "destination",
                rebels.InstanceID
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", rebels.InstanceID);
            CapitalShip ship = AITestSceneBuilder.CreateCapitalShip("ship", rebels.InstanceID);
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", empire.InstanceID);
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = rebels.InstanceID;
            fleet.Movement = TestMovement.Create(
                transitTicks: 10,
                destinationPlanetInstanceID: waypoint.InstanceID
            );
            fleet.Movement.Redirect(
                new MovementLeg(5, waypoint.GetPosition(), destination.InstanceID),
                waypoint.InstanceID,
                prison.InstanceID
            );
            game.AttachNode(fleet, prison);
            game.AttachNode(ship, fleet);
            game.AttachNode(prisoner, ship);
            AITestSceneBuilder.RevealPlanet(game, empire, prison);
            AITestSceneBuilder.RevealPlanet(game, empire, waypoint);
            AITestSceneBuilder.RevealPlanet(game, empire, destination);
            game.CurrentTick = 15;
            SpecialForces participant = CreateSpecialForces(
                "rescuer",
                empire.InstanceID,
                RescueMission.MissionTypeID
            );
            game.AttachNode(participant, origin);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate => candidate.MissionTypeID == RescueMission.MissionTypeID);

            Assert.AreEqual(destination.InstanceID, proposal.TargetPlanet.InstanceID);
            Assert.AreEqual(prisoner.InstanceID, proposal.TargetOfficer.InstanceID);
            Assert.IsTrue(proposal.CanExecute(context));
        }

        [Test]
        public void Plan_WithAvailableResearch_AddsMatchingDisciplineProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(game, system, "p1", empire.InstanceID);
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            empire.ResearchCatalog[ResearchDiscipline.ShipDesign] = new List<ResearchCatalogEntry>
            {
                new ResearchCatalogEntry { Order = 1 },
            };
            Officer researcher = EntityFactory.CreateOfficer("researcher", empire.InstanceID);
            researcher.ShipResearch = 60;
            game.AttachNode(researcher, planet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal proposal = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Single(candidate =>
                    candidate.MissionTypeID == ResearchMission.MissionTypeID
                    && candidate.Discipline == ResearchDiscipline.ShipDesign
                );

            Assert.AreEqual(researcher, proposal.Participant);
            Assert.IsTrue(proposal.CanExecute(context));
        }

        [Test]
        public void Plan_WithMultipleDiplomacyTargets_OffersProductionInfrastructure()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            origin.SetPopularSupport(empire.InstanceID, 100);
            Planet supportedTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "supported-target",
                null
            );
            Planet shipyardTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-target",
                null
            );
            supportedTarget.SetPopularSupport(empire.InstanceID, 30);
            shipyardTarget.SetPopularSupport(empire.InstanceID, 10);
            AITestSceneBuilder.AddProductionFacility(
                game,
                shipyardTarget,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Officer diplomat = EntityFactory.CreateOfficer("diplomat", empire.InstanceID);
            diplomat.Ratings[SkillRating.Diplomacy] = 100;
            game.AttachNode(diplomat, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, supportedTarget);
            AITestSceneBuilder.RevealPlanet(game, empire, shipyardTarget);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIMissionProposal[] proposals = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(candidate => candidate.MissionTypeID == DiplomacyMission.MissionTypeID)
                .ToArray();

            Assert.IsTrue(
                proposals.Any(proposal =>
                    proposal.TargetPlanet.InstanceID == shipyardTarget.InstanceID
                )
            );
        }

        [Test]
        public void Plan_WithHealthyMaintenance_DoesNotPrioritizeDiplomacyResources()
        {
            GameRoot game = CreateDiplomacyPriorityScene(
                maintenanceReserve: 0,
                out Faction empire,
                out Planet lexicalTarget,
                out Planet _
            );

            Planet firstTarget = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .First(proposal => proposal.MissionTypeID == MissionTypeIDs.Diplomacy)
                .TargetPlanet;

            Assert.AreEqual(lexicalTarget.InstanceID, firstTarget.InstanceID);
        }

        [Test]
        public void Plan_WithMaintenancePressure_PrioritizesDiplomacyResources()
        {
            GameRoot game = CreateDiplomacyPriorityScene(
                maintenanceReserve: int.MaxValue,
                out Faction empire,
                out Planet _,
                out Planet resourceTarget
            );

            Planet firstTarget = new AIMissionPlanner()
                .Plan(AITestSceneBuilder.CreateContext(game, empire))
                .OfType<AIMissionProposal>()
                .First(proposal => proposal.MissionTypeID == MissionTypeIDs.Diplomacy)
                .TargetPlanet;

            Assert.AreEqual(resourceTarget.InstanceID, firstTarget.InstanceID);
        }

        [Test]
        public void Plan_WithQualifiedDiplomatAndValidTarget_OffersOnlyDiplomacy()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            Planet diplomacyTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "diplomacy-target",
                null
            );
            diplomacyTarget.SetPopularSupport(empire.InstanceID, 50);
            Planet sabotageTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "sabotage-target",
                rebels.InstanceID
            );
            AddShield(game, sabotageTarget, "shield", rebels.InstanceID);
            Officer diplomat = EntityFactory.CreateOfficer("diplomat", empire.InstanceID);
            diplomat.Ratings[SkillRating.Diplomacy] = 50;
            diplomat.Ratings[SkillRating.Espionage] = 100;
            diplomat.Ratings[SkillRating.Combat] = 100;
            game.AttachNode(diplomat, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, diplomacyTarget);
            AITestSceneBuilder.RevealPlanet(game, empire, sabotageTarget);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            string[] missionTypeIds = new AIMissionPlanner()
                .Plan(context)
                .OfType<AIMissionProposal>()
                .Where(proposal => proposal.Participant == diplomat)
                .Select(proposal => proposal.MissionTypeID)
                .Distinct()
                .ToArray();

            CollectionAssert.AreEqual(new[] { DiplomacyMission.MissionTypeID }, missionTypeIds);
        }

        /// <summary>
        /// Creates a divided sabotage team with two objectives and a closer departure.
        /// </summary>
        /// <param name="empire">The acting faction.</param>
        /// <param name="sector">The sector containing the team and its target.</param>
        /// <returns>The game used to compare relocation proposals.</returns>
        private static GameRoot CreateCrossPlanetSabotageScene(
            out Faction empire,
            out PlanetSector sector
        )
        {
            GameRoot game = CreateSabotageTeamScene(
                out empire,
                out Planet origin,
                out Planet target
            );
            sector = origin.GetParentOfType<PlanetSector>();
            origin.PositionX = -100;
            target.PositionX = 100;
            Planet remoteOrigin = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "remote-origin",
                empire.InstanceID,
                positionX: -100
            );
            AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "assembly",
                empire.InstanceID,
                positionX: 90
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "second-yard",
                BuildingType.TrainingFacility,
                ManufacturingType.Troop
            );
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            for (int index = 0; index < 4; index++)
            {
                SpecialForces agent = CreateSpecialForces(
                    "agent-" + index,
                    empire.InstanceID,
                    MissionTypeIDs.Sabotage
                );
                game.AttachNode(agent, index < 2 ? origin : remoteOrigin);
            }

            return game;
        }

        /// <summary>
        /// Creates a revealed hostile production target with explicit sabotage encounter odds.
        /// </summary>
        /// <param name="empire">Receives the acting faction.</param>
        /// <param name="origin">Receives the friendly team assembly planet.</param>
        /// <param name="target">Receives the hostile sabotage destination.</param>
        /// <returns>The game used to compare sabotage team alternatives.</returns>
        private static GameRoot CreateSabotageTeamScene(
            out Faction empire,
            out Planet origin,
            out Planet target
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "team-sector");
            origin = AITestSceneBuilder.AddPlanet(game, system, "team-origin", empire.InstanceID);
            target = AITestSceneBuilder.AddPlanet(game, system, "team-target", rebels.InstanceID);
            AITestSceneBuilder.AddProductionFacility(
                game,
                target,
                "team-yard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            game.Config.AI.MissionPlanning.MaximumSabotageTeamSize = 4;
            game.Config.AI.MissionPlanning.SabotageTeamCandidateCount = 6;
            game.Config.AI.MissionPlanning.SabotageTeamAlternativesPerTarget = 2;
            game.Config.AI.MissionPlanning.MinimumSabotageSuccessPercent = 60;
            game.Config.ProbabilityTables.Mission.Sabotage = new Dictionary<int, int>
            {
                { -1000, 30 },
            };
            game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int> { { -1000, 0 } };
            game.Config.ProbabilityTables.Mission.PlanetaryDecoy = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            return game;
        }

        /// <summary>
        /// Creates two otherwise equal diplomacy targets whose identifiers and resource values
        /// expose whether maintenance pressure affects candidate priority.
        /// </summary>
        /// <param name="maintenanceReserve">The maintenance reserve used by AI selection.</param>
        /// <param name="empire">The AI faction created for the scene.</param>
        /// <param name="lexicalTarget">The target favored by the stable identifier tie-breaker.</param>
        /// <param name="resourceTarget">The target favored when resources have strategic value.</param>
        /// <returns>The configured game scene.</returns>
        private static GameRoot CreateDiplomacyPriorityScene(
            int maintenanceReserve,
            out Faction empire,
            out Planet lexicalTarget,
            out Planet resourceTarget
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out empire, out Faction _);
            game.Config.AI.Selection.MaintenanceHeadroomReserve = maintenanceReserve;
            game.Config.AI.MissionPlanning.RetainedAlternativesPerMission = 2;
            game.Config.AI.MissionPlanning.Utility.Diplomacy.ResourceNode.Weight = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet origin = AITestSceneBuilder.AddPlanet(game, system, "origin", empire.InstanceID);
            origin.SetPopularSupport(empire.InstanceID, 100);
            lexicalTarget = AITestSceneBuilder.AddPlanet(game, system, "a-target", null);
            resourceTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "z-resource-target",
                null,
                rawResourceNodes: 15
            );
            lexicalTarget.SetPopularSupport(empire.InstanceID, 50);
            resourceTarget.SetPopularSupport(empire.InstanceID, 50);
            Officer diplomat = EntityFactory.CreateOfficer("diplomat", empire.InstanceID);
            diplomat.Ratings[OfficerRating.Diplomacy] = 100;
            game.AttachNode(diplomat, origin);
            AITestSceneBuilder.RevealPlanet(game, empire, lexicalTarget);
            AITestSceneBuilder.RevealPlanet(game, empire, resourceTarget);
            return game;
        }

        /// <summary>
        /// Creates recruiter.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="isMain">Whether is main.</param>
        /// <returns>The created recruiter.</returns>
        private static Officer CreateRecruiter(
            string instanceId,
            string ownerInstanceId,
            bool isMain
        )
        {
            Officer officer = EntityFactory.CreateOfficer(instanceId, ownerInstanceId);
            officer.IsMain = isMain;
            officer.Ratings[SkillRating.Leadership] = 100;
            officer.Ratings[SkillRating.Diplomacy] = 0;
            officer.Ratings[SkillRating.Combat] = 0;
            officer.Ratings[SkillRating.Espionage] = 0;
            return officer;
        }

        /// <summary>
        /// Adds shield.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <returns>The result of add shield.</returns>
        private static Building AddShield(
            GameRoot game,
            Planet planet,
            string instanceId,
            string ownerInstanceId
        )
        {
            Building shield = AITestSceneBuilder.CreateBuildingTemplate(
                instanceId,
                BuildingType.Defense
            );
            shield.OwnerInstanceID = ownerInstanceId;
            shield.ShieldStrength = 10;
            game.AttachNode(shield, planet);
            return shield;
        }

        /// <summary>
        /// Adds recruitable officer.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        private static void AddRecruitableOfficer(GameRoot game, string ownerInstanceId)
        {
            Officer target = EntityFactory.CreateOfficer("recruitable", "neutral");
            target.RecruitingFactionInstanceIDs = new List<string> { ownerInstanceId };
            game.GetUnrecruitedOfficers().Add(target);
        }

        /// <summary>
        /// Creates special forces.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="missionTypeIds">The mission type ids.</param>
        /// <returns>The created special forces.</returns>
        private static SpecialForces CreateSpecialForces(
            string instanceId,
            string ownerInstanceId,
            params string[] missionTypeIds
        )
        {
            return new SpecialForces
            {
                InstanceID = instanceId,
                OwnerInstanceID = ownerInstanceId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                AllowedMissionTypeIDs = missionTypeIds.ToList(),
            };
        }

        /// <summary>
        /// Creates jedi.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="forceRank">The force rank.</param>
        /// <param name="isTrainer">Whether is trainer.</param>
        /// <returns>The created jedi.</returns>
        private static Officer CreateJedi(
            string instanceId,
            string ownerInstanceId,
            int forceRank,
            bool isTrainer
        )
        {
            Officer officer = EntityFactory.CreateOfficer(instanceId, ownerInstanceId);
            officer.IsForceSensitive = true;
            officer.IsKnownJedi = true;
            officer.IsForceEligible = true;
            officer.IsJediTrainer = isTrainer;
            officer.ForceValue = forceRank;
            return officer;
        }
    }
}
