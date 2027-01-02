using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

/// <summary>
/// Verifies mission execution and participant cleanup.
/// </summary>
namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class MissionCommandsTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void InitiateMission_DepartureFoiled_RevealsOnlyLocalTarget(bool localTarget)
        {
            var (game, planet, officer, movement) = BuildScene(factionOwnsPlanet: true);
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            (_, CapitalShip transport) = AddMissionReturnFleet(
                game,
                planet,
                "local-transport",
                "empire"
            );
            game.MoveNode(officer, transport);
            Planet target = localTarget
                ? planet
                : new Planet { InstanceID = "remote-target", IsColonized = true };
            if (!localTarget)
                game.AttachNode(target, planet.GetParent());
            target.OwnerInstanceID = "rebels";
            target.PopularSupport["rebels"] = 70;
            target.AddVisitor("empire");
            officer.MissionReturnParentInstanceID = null;
            officer.MissionReturnLocationInstanceID = localTarget ? null : target.InstanceID;
            Fleet fleet = EntityFactory.CreateFleet("local-detectors", "rebels");
            game.AttachNode(fleet, planet);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "local-carrier",
                OwnerInstanceID = "rebels",
                StarfighterCapacity = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(ship, fleet);
            game.AttachNode(
                new Starfighter
                {
                    InstanceID = "local-detector",
                    OwnerInstanceID = "rebels",
                    DetectionRating = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                ship
            );
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            DisableCaptureEvasionInjury(game);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );
            List<GameResult> results = new();
            commands.ResultsProduced += results.AddRange;

            Assert.That(
                commands.InitiateMission(
                    CreateContext(InciteUprisingMission.MissionTypeID, officer, target)
                ),
                Is.True
            );

            Assert.That(
                results.OfType<MissionCompletedResult>().Single().Outcome,
                Is.EqualTo(MissionOutcome.Foiled)
            );
            Faction faction = game.GetFactionByOwnerInstanceID("empire");
            if (localTarget)
                Assert.That(
                    faction.Fog.Snapshots["sector1"].Planets[target.InstanceID].PopularSupport[
                        "rebels"
                    ],
                    Is.EqualTo(70)
                );
            else
                Assert.That(
                    faction.Fog.Snapshots.Values.SelectMany(sector => sector.Planets.Keys),
                    Does.Not.Contain(target.InstanceID)
                );
        }

        [Test]
        public void ProcessTick_LastLocalOfficerDiesBeforeArrival_RefreshesControlIntelligence()
        {
            var (game, _, mission, commands) = BuildConcurrentMissionsScene();
            Planet target = mission.GetParentOfType<Planet>();
            Officer officer = (Officer)mission.GetMainParticipants().Single();
            officer.MissionReturnLocationInstanceID = target.InstanceID;
            game.MoveNode(officer, mission);
            officer.IsKilled = true;
            officer.IsEnabled = false;

            commands.ProcessMissionTick(game);

            Assert.That(mission.GetParent(), Is.Null);
            Faction faction = game.GetFactionByOwnerInstanceID(mission.OwnerInstanceID);
            Assert.That(
                faction.Fog.Snapshots["sector1"].Planets[target.InstanceID].PopularSupport[
                    "rebels"
                ],
                Is.EqualTo(target.PopularSupport["rebels"])
            );
        }

        [Test]
        public void AbortMission_UnstartedMissionWithStaleReturnLocation_DoesNotRevealTarget()
        {
            var (game, _, mission, commands) = BuildConcurrentMissionsScene();
            Planet target = mission.GetParentOfType<Planet>();
            Officer officer = (Officer)mission.GetMainParticipants().Single();
            officer.MissionReturnParentInstanceID = "empire_planet";
            officer.MissionReturnLocationInstanceID = target.InstanceID;
            mission.HasInitiated = false;

            Assert.That(commands.AbortMission(mission.InstanceID), Is.True);

            Faction faction = game.GetFactionByOwnerInstanceID(mission.OwnerInstanceID);
            Assert.That(
                faction.Fog.Snapshots.Values.SelectMany(sector => sector.Planets.Keys),
                Does.Not.Contain(target.InstanceID)
            );
        }

        [Test]
        public void ProcessTick_FailedInciteAttempt_RefreshesTargetControlIntelligence()
        {
            var (game, _, mission, commands) = BuildConcurrentMissionsScene(ownerSupport: 80);
            Planet target = mission.GetParentOfType<Planet>();
            Faction faction = game.GetFactionByOwnerInstanceID(mission.OwnerInstanceID);
            FogOfWarRecorder recorder = new();
            target.PopularSupport["rebels"] = 40;
            recorder.RecordIntelligenceSnapshot(
                faction,
                target,
                target.GetParentOfType<PlanetSector>(),
                1,
                PlanetIntelligenceCategory.PlanetControl
            );
            target.PopularSupport["rebels"] = 80;
            target.BeginUprising();
            game.Config.ProbabilityTables.Mission.InciteUprising.Clear();
            game.Config.ProbabilityTables.Mission.InciteUprising.Add(-200, 0);
            game.CurrentTick = 2;

            commands.ProcessMissionTick(game);

            PlanetSnapshot snapshot = faction.Fog.Snapshots["sector1"].Planets[target.InstanceID];
            Assert.That(snapshot.PopularSupport["rebels"], Is.EqualTo(80));
            Assert.That(snapshot.IsInUprising, Is.True);
        }

        [Test]
        public void ProcessTick_DiplomacyTargetChangesSidesDuringTravel_DoesNotRevealDestination()
        {
            var (game, mission, _, commands) = BuildConcurrentMissionsScene();
            Planet target = mission.GetParentOfType<Planet>();
            Faction faction = game.GetFactionByOwnerInstanceID(mission.OwnerInstanceID);
            Officer officer = (Officer)mission.GetMainParticipants().Single();
            Planet origin = new Planet
            {
                InstanceID = "origin",
                OwnerInstanceID = faction.InstanceID,
                IsColonized = true,
            };
            game.AttachNode(origin, target.GetParent());
            game.MoveNode(officer, mission);
            officer.MissionReturnParentInstanceID = origin.InstanceID;
            officer.MissionReturnLocationInstanceID = origin.InstanceID;
            officer.Movement = TestMovement.Create(
                transitTicks: 10,
                previousLocationInstanceID: origin.InstanceID,
                destinationPlanetInstanceID: target.InstanceID
            );
            target.OwnerInstanceID = "empire";

            commands.ProcessMissionTick(game);

            Assert.AreSame(mission, officer.GetParent());
            Assert.That(
                faction.Fog.Snapshots.Values.SelectMany(sector => sector.Planets.Keys),
                Does.Not.Contain(target.InstanceID)
            );
        }

        [TestCase("rebels", false, MissionCompletionReason.TargetChangedSides)]
        [TestCase("rebels", true, MissionCompletionReason.TargetChangedSides)]
        [TestCase(null, true, MissionCompletionReason.Failure)]
        public void ProcessTick_HiddenOuterRimChange_AbortsDiplomacyOnlyOnArrival(
            string actualOwner,
            bool hiddenUprising,
            MissionCompletionReason expectedReason
        )
        {
            var (game, faction, target, officer, movement, commands) = StartRemoteDiplomacy(
                actualOwner: actualOwner
            );
            if (hiddenUprising)
                target.BeginUprising();
            Mission mission = officer.GetParentOfType<Mission>();
            string origin = officer.MissionReturnLocationInstanceID;
            int travelTicks = officer.Movement.TransitTicks;
            Assert.Greater(travelTicks, 1);

            for (int tick = 1; tick < travelTicks; tick++)
            {
                game.CurrentTick++;
                movement.ProcessTick(game);
                Assert.IsEmpty(commands.ProcessMissionTick(game).OfType<MissionCompletedResult>());
                Assert.AreSame(mission, officer.GetParent());
                Assert.IsNull(faction.Fog.GetPlanetSnapshot(target.InstanceID).OwnerInstanceID);
            }

            game.CurrentTick++;
            movement.ProcessTick(game);
            Assert.IsNull(officer.Movement);
            MissionCompletedResult result = commands
                .ProcessMissionTick(game)
                .OfType<MissionCompletedResult>()
                .Single();
            Assert.AreEqual(expectedReason, result.CompletionReason);
            Assert.AreEqual(actualOwner, result.ReportedTargetOwnerInstanceID);
            Assert.AreEqual(origin, result.ReturnDestination.InstanceID);
        }

        [TestCase(PlanetSectorType.OuterRim)]
        [TestCase(PlanetSectorType.Core)]
        public void ProcessTick_VisibleUprising_AbortsDiplomacyBeforeArrival(
            PlanetSectorType sectorType
        )
        {
            var (game, faction, target, officer, movement, commands) = StartRemoteDiplomacy(
                actualOwner: null,
                sectorType: sectorType
            );
            game.CurrentTick++;
            movement.ProcessTick(game);
            Assert.IsNotNull(officer.Movement);
            target.BeginUprising();
            if (sectorType == PlanetSectorType.OuterRim)
                new FogOfWarCommands(game).ObservePlanet(faction, target);

            Assert.AreEqual(
                sectorType == PlanetSectorType.OuterRim,
                faction.Fog.GetPlanetSnapshot(target.InstanceID).IsInUprising
            );
            MissionCompletedResult result = commands
                .ProcessMissionTick(game)
                .OfType<MissionCompletedResult>()
                .Single();

            Assert.AreEqual(MissionCompletionReason.Failure, result.CompletionReason);
            Assert.AreSame(result.ReturnDestination, officer.GetParent());
        }

        [Test]
        public void ProcessTick_FleetRevealsHostileOwnerInTransit_AbortsDiplomacyBeforeArrival()
        {
            var (game, faction, target, officer, movement, commands) = StartRemoteDiplomacy();
            movement.ProcessTick(game);
            Assert.IsNotNull(officer.Movement);
            Assert.IsEmpty(commands.ProcessMissionTick(game).OfType<MissionCompletedResult>());
            AddMissionReturnFleet(game, target, "scout", faction.InstanceID);
            using var observer = new FogOfWarObserver(
                game,
                new FogOfWarCommands(game),
                new FogOfWarQueries(game),
                new FogOfWarRecorder()
            );
            observer.RefreshVisibleKnowledge();

            MissionCompletedResult result = commands
                .ProcessMissionTick(game)
                .OfType<MissionCompletedResult>()
                .Single();

            Assert.AreEqual(MissionCompletionReason.TargetChangedSides, result.CompletionReason);
            Assert.AreEqual("rebels", result.ReportedTargetOwnerInstanceID);
            Assert.AreSame(result.ReturnDestination, officer.GetParent());
        }

        [Test]
        public void ProcessTick_OnlyNeutralityReportedInTransit_ReportsNeutralityForDiplomacy()
        {
            var (game, faction, target, _, movement, commands) = StartRemoteDiplomacy(
                knownOwner: "empire",
                actualOwner: "empire"
            );
            movement.ProcessTick(game);
            target.OwnerInstanceID = null;
            new FogOfWarCommands(game).ObservePlanetOwnership(target, new[] { faction });
            target.OwnerInstanceID = "rebels";

            var results = commands.ProcessMissionTick(game);
            MessageDefinition definition = new()
            {
                ResultType = MessageResultType.MissionReport,
                Outcome = MessageResultOutcome.Failed,
                MissionCompletionReason = MissionCompletionReason.TargetChangedSides,
                MessageType = MessageType.Mission,
                Body = "{target_change}",
                UnattributedBody = "{target_change}",
                TargetNeutralTemplate = "Neutral",
                TargetJoinedTemplate = "Joined {target_owner}",
            };
            var report = new MessageFactory(new[] { definition })
                .CreateMessages(results, game)
                .Single(delivery => delivery.Recipient == faction);

            Assert.AreEqual("Neutral", report.Message.Body);
        }

        [Test]
        public void AbortMission_RepeatingMissionBeforeNextProgress_RefreshesControlIntelligence()
        {
            var (game, _, mission, commands) = BuildConcurrentMissionsScene(ownerSupport: 80);
            Planet target = mission.GetParentOfType<Planet>();
            Faction faction = game.GetFactionByOwnerInstanceID(mission.OwnerInstanceID);
            Officer officer = (Officer)mission.GetMainParticipants().Single();
            officer.MissionReturnLocationInstanceID = "empire_planet";
            officer.MissionReturnParentInstanceID = "empire_planet";
            game.MoveNode(officer, mission);
            game.Config.ProbabilityTables.Mission.InciteUprising.Clear();
            game.Config.ProbabilityTables.Mission.InciteUprising.Add(-200, 0);
            commands.ProcessMissionTick(game);
            Assert.That(mission.CurrentProgress, Is.Zero);
            target.PopularSupport["rebels"] = 70;

            Assert.That(commands.AbortMission(mission.InstanceID), Is.True);

            Assert.That(
                faction.Fog.Snapshots["sector1"].Planets[target.InstanceID].PopularSupport[
                    "rebels"
                ],
                Is.EqualTo(70)
            );
        }

        [Test]
        public void AbortMission_TravellingParticipants_DoesNotRevealDestination()
        {
            var (game, _, mission, commands) = BuildConcurrentMissionsScene();
            Planet target = mission.GetParentOfType<Planet>();
            Faction faction = game.GetFactionByOwnerInstanceID(mission.OwnerInstanceID);
            Officer officer = (Officer)mission.GetMainParticipants().Single();
            game.MoveNode(officer, mission);
            officer.Movement = TestMovement.Create(
                transitTicks: 10,
                previousLocationInstanceID: "empire_planet",
                destinationPlanetInstanceID: target.InstanceID
            );

            Assert.That(commands.AbortMission(mission.InstanceID), Is.True);

            Assert.That(
                faction.Fog.Snapshots.Values.SelectMany(sector => sector.Planets.Keys),
                Does.Not.Contain(target.InstanceID)
            );
        }

        [Test]
        public void AbortMission_LocalParticipants_RefreshesControlIntelligence()
        {
            var (game, _, mission, commands) = BuildConcurrentMissionsScene();
            Planet target = mission.GetParentOfType<Planet>();
            Faction faction = game.GetFactionByOwnerInstanceID(mission.OwnerInstanceID);
            Officer officer = (Officer)mission.GetMainParticipants().Single();
            officer.MissionReturnLocationInstanceID = target.InstanceID;
            game.MoveNode(officer, mission);

            Assert.That(commands.AbortMission(mission.InstanceID), Is.True);

            PlanetSnapshot snapshot = faction.Fog.Snapshots["sector1"].Planets[target.InstanceID];
            Assert.That(
                snapshot.PopularSupport["rebels"],
                Is.EqualTo(target.PopularSupport["rebels"])
            );
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void AbortMission_DiplomatAtNewlyOwnedPlanet_RemainsAtMissionPlanet(
            bool blockaded,
            bool hasDetectionBlocker
        )
        {
            var (game, home, officer, movement) = BuildScene(factionOwnsPlanet: true);
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            Planet target = new Planet
            {
                InstanceID = "diplomacy-target",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
                EnergyCapacity = 5,
                PopularSupport = new Dictionary<string, int> { { "empire", 50 }, { "rebels", 50 } },
            };
            game.AttachNode(target, home.GetParent());
            target.AddVisitor("empire");
            MissionCommands missions = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );
            Assert.IsTrue(
                missions.InitiateMission(
                    CreateContext(DiplomacyMission.MissionTypeID, officer, target)
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            int outboundTicks = officer.Movement.TransitTicks;
            for (int tick = 0; tick < outboundTicks; tick++)
                new MovementTickProcessor(movement).ProcessTick(game);
            Assert.IsNull(officer.Movement);
            Assert.AreSame(mission, officer.GetParent());
            target.OwnerInstanceID = "empire";
            target.PopularSupport["empire"] = 65;
            target.PopularSupport["rebels"] = 35;
            if (hasDetectionBlocker)
            {
                game.AttachNode(
                    new Building
                    {
                        InstanceID = "detection-blocker",
                        OwnerInstanceID = "empire",
                        IsDetectionBlocker = true,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    target
                );
            }
            if (blockaded)
            {
                Fleet fleet = EntityFactory.CreateFleet("blockading-fleet", "rebels");
                CapitalShip ship = new CapitalShip
                {
                    InstanceID = "blockading-ship",
                    OwnerInstanceID = "rebels",
                    DetectionRating = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                game.AttachNode(fleet, target);
                game.AttachNode(ship, fleet);
            }
            Assert.AreEqual(blockaded, BlockadeQueries.IsBlockadedFor(null, target, "empire"));
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            List<GameResult> results = new List<GameResult>();
            missions.ResultsProduced += results.AddRange;

            Assert.IsTrue(missions.AbortMission(mission.InstanceID));

            Assert.IsNull(mission.GetParent());
            Assert.AreSame(target, officer.GetParent());
            Assert.IsNull(officer.Movement);
            Assert.IsEmpty(results.OfType<GameObjectEnrouteResult>());
        }

        [Test]
        public void AbortMission_DiplomatStillTravelingToFriendlyPlanet_ReturnsTowardOrigin()
        {
            var (game, home, officer, movement) = BuildScene(factionOwnsPlanet: true);
            Planet target = new Planet
            {
                InstanceID = "diplomacy-target",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int> { { "empire", 50 } },
            };
            game.AttachNode(target, home.GetParent());
            target.AddVisitor("empire");
            MissionCommands missions = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );
            Assert.IsTrue(
                missions.InitiateMission(
                    CreateContext(DiplomacyMission.MissionTypeID, officer, target)
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            int outboundTicks = officer.Movement.TransitTicks;
            Assert.Greater(outboundTicks, 1);
            for (int tick = 0; tick < outboundTicks / 2; tick++)
                new MovementTickProcessor(movement).ProcessTick(game);
            var position = officer.Movement.CurrentPosition;
            int expectedReturnTicks = new MovementQueries(game).CalculateTransitTicks(
                officer,
                position,
                target,
                home
            );

            Assert.IsTrue(missions.AbortMission(mission.InstanceID));

            Assert.IsNull(mission.GetParent());
            Assert.AreSame(home, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.AreEqual(position, officer.Movement.CurrentPosition);
            Assert.AreEqual(expectedReturnTicks, officer.Movement.TransitTicks);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InitiateMission_OfficersSharingTravelTrait_DepartAndArriveTogether(
            bool traitOnDecoy
        )
        {
            var (game, context, officer, decoy, movement, missions) = BuildTravelMissionScene();
            Planet home = officer.GetParentOfType<Planet>();
            MovementQueries queries = new MovementQueries(game);
            int normalTicks = queries.CalculateTransitTicks(
                officer,
                home,
                (Planet)context.Location
            );
            BindTravelTrait(traitOnDecoy ? decoy : officer);
            int expectedTicks = queries.CalculateTransitTicks(
                traitOnDecoy ? decoy : officer,
                home,
                (Planet)context.Location
            );

            Assert.IsTrue(missions.InitiateMission(context));

            Assert.Less(expectedTicks, normalTicks);
            Assert.AreEqual(expectedTicks, officer.Movement.TransitTicks);
            Assert.AreEqual(expectedTicks, decoy.Movement.TransitTicks);
            Assert.AreEqual(officer.Movement.MovementGroupID, decoy.Movement.MovementGroupID);
            Assert.AreEqual(home.InstanceID, officer.MissionReturnParentInstanceID);
            Assert.AreEqual(home.InstanceID, decoy.MissionReturnParentInstanceID);
            for (int tick = 0; tick < expectedTicks - 1; tick++)
                new MovementTickProcessor(movement).ProcessTick(game);
            Assert.IsNotNull(officer.Movement);
            Assert.IsNotNull(decoy.Movement);
            new MovementTickProcessor(movement).ProcessTick(game);
            Assert.IsNull(officer.Movement);
            Assert.IsNull(decoy.Movement);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_SuccessfulSabotage_SharesReturnTravelByDestination(
            bool separateContainers
        )
        {
            var (game, context, officer, decoy, movement, missions) = BuildTravelMissionScene();
            Planet home = officer.GetParentOfType<Planet>();
            if (separateContainers)
            {
                Fleet fleet = EntityFactory.CreateFleet("home-fleet", "empire");
                CapitalShip ship = new CapitalShip
                {
                    InstanceID = "home-ship",
                    OwnerInstanceID = "empire",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                game.AttachNode(fleet, home);
                game.AttachNode(ship, fleet);
                game.MoveNode(decoy, ship);
            }
            var decoyHome = decoy.GetParent();
            BindTravelTrait(officer);
            var queries = new MovementQueries(game);
            Planet target = (Planet)context.Location;
            int expectedTicks = queries.CalculateTransitTicks(officer, target, home);
            int decoyTicks = separateContainers
                ? queries.CalculateTransitTicks(decoy, target, home)
                : expectedTicks;
            Assert.IsTrue(missions.InitiateMission(context));
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            officer.Movement = null;
            decoy.Movement = null;
            while (!mission.IsComplete())
                mission.IncrementProgress();

            List<GameResult> results = missions.ProcessMissionTick(game);

            Assert.AreEqual(
                MissionOutcome.Success,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
            Assert.AreSame(home, officer.GetParent());
            Assert.AreSame(decoyHome, decoy.GetParent());
            Assert.AreEqual(expectedTicks, officer.Movement.TransitTicks);
            Assert.AreEqual(decoyTicks, decoy.Movement.TransitTicks);
            Assert.AreEqual(
                !separateContainers,
                officer.Movement.MovementGroupID == decoy.Movement.MovementGroupID
            );
            for (int tick = 0; tick < decoyTicks; tick++)
                new MovementTickProcessor(movement).ProcessTick(game);
            Assert.IsNull(officer.Movement);
            Assert.IsNull(decoy.Movement);
        }

        [Test]
        public void InitiateMission_OfficersDepartingDifferentPlanets_ReturnsFalse()
        {
            var (game, context, officer, decoy, _, missions) = BuildTravelMissionScene();
            Planet home = officer.GetParentOfType<Planet>();
            Planet otherHome = new Planet
            {
                InstanceID = "other-home",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 0,
                PositionY = 100,
            };
            game.AttachNode(otherHome, home.GetParent());
            game.MoveNode(decoy, otherHome);
            Assert.IsFalse(missions.InitiateMission(context));
            Assert.IsNull(officer.Movement);
            Assert.IsNull(decoy.Movement);
            Assert.IsEmpty(game.GetSceneNodesByType<Mission>());
        }

        [TestCase(false, false, false)]
        [TestCase(false, true, false)]
        [TestCase(true, false, false)]
        [TestCase(true, true, false)]
        [TestCase(false, false, true)]
        [TestCase(false, true, true)]
        [TestCase(true, false, true)]
        [TestCase(true, true, true)]
        public void AbortMission_EspionageWithSharedTravel_ReturnsOfficersTogether(
            bool traitOnDecoy,
            bool arrived,
            bool reload
        )
        {
            var (game, context, officer, decoy, movement, missions) = BuildTravelMissionScene();
            context.MissionTypeID = EspionageMission.MissionTypeID;
            context.SelectedTarget = null;
            ((Planet)context.Location).AddVisitor(officer.GetOwnerInstanceID());
            Planet home = officer.GetParentOfType<Planet>();
            BindTravelTrait(traitOnDecoy ? decoy : officer);
            Assert.IsTrue(missions.InitiateMission(context));
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            int outboundTicks = officer.Movement.TransitTicks;
            int elapsedTicks = arrived ? outboundTicks : outboundTicks / 2;
            MovementTickProcessor processor = new MovementTickProcessor(movement);
            for (int tick = 0; tick < elapsedTicks; tick++)
                processor.ProcessTick(game);
            if (reload)
            {
                GameConfig config = game.Config;
                game = SerializationHelper.Deserialize<GameRoot>(
                    SerializationHelper.Serialize(game)
                );
                game.SetConfig(config);
                home = game.GetSceneNodeByInstanceID<Planet>(home.InstanceID);
                officer = game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID);
                decoy = game.GetSceneNodeByInstanceID<Officer>(decoy.InstanceID);
                mission = game.GetSceneNodeByInstanceID<Mission>(mission.InstanceID);
                movement = new MovementCommands(
                    game,
                    new FogOfWarCommands(game),
                    new FleetCommands(game),
                    new FogOfWarQueries(game),
                    new MovementQueries(game)
                );
                missions = TestSystems.CreateMissionCommands(game, new FixedRNG(0.0), movement);
                processor = new MovementTickProcessor(movement);
                (traitOnDecoy ? decoy : officer).BindTraitDefinitions(
                    new Dictionary<string, OfficerTraitDefinition>
                    {
                        ["travel"] = new OfficerTraitDefinition
                        {
                            ID = "travel",
                            Modifiers = new()
                            {
                                new()
                                {
                                    Stat = OfficerTraitStat.PersonnelTravelTime,
                                    Percent = -50,
                                    Scope = OfficerTraitModifierScope.Group,
                                },
                            },
                        },
                    }
                );
            }
            Officer modifier = traitOnDecoy ? decoy : officer;
            Planet missionPlanet = mission.GetParentOfType<Planet>();
            int expectedTicks = new MovementQueries(game).CalculateTransitTicks(
                modifier,
                modifier.Movement?.CurrentPosition ?? missionPlanet.GetPosition(),
                missionPlanet,
                home
            );

            Assert.IsTrue(missions.AbortMission(mission.InstanceID));

            Assert.AreEqual(expectedTicks, officer.Movement.TransitTicks);
            Assert.AreEqual(expectedTicks, decoy.Movement.TransitTicks);
            Assert.AreEqual(officer.Movement.MovementGroupID, decoy.Movement.MovementGroupID);
            for (int tick = 0; tick < expectedTicks; tick++)
                processor.ProcessTick(game);
            Assert.IsNull(officer.Movement);
            Assert.IsNull(decoy.Movement);
            Assert.AreSame(home, officer.GetParent());
            Assert.AreSame(home, decoy.GetParent());
        }

        [Test]
        public void AbortMission_ReturnDestinationLost_KeepsPartyTogether()
        {
            var (game, context, officer, decoy, _, _) = BuildTravelMissionScene();
            game.SetFactionController("empire", "empire-player", PlayerControllerType.Human);
            game.SetFactionController("rebels", "rebel-player", PlayerControllerType.Human);
            context.MissionTypeID = EspionageMission.MissionTypeID;
            context.SelectedTarget = null;
            ((Planet)context.Location).AddVisitor(officer.GetOwnerInstanceID());
            ((Planet)context.Location).SetFullPopularSupport("rebels");
            Planet home = officer.GetParentOfType<Planet>();
            home.SetFullPopularSupport("empire");
            Planet fallback = new Planet
            {
                InstanceID = "fallback-home",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 400,
                PositionY = 0,
            };
            fallback.SetFullPopularSupport("empire");
            game.AttachNode(fallback, home.GetParent());
            BindTravelTrait(decoy);
            using GameSession session = new GameSession(
                game,
                TestGameData.Create(
                    game.Config,
                    officerTraits: new[]
                    {
                        new OfficerTraitDefinition
                        {
                            ID = "travel",
                            Modifiers = new()
                            {
                                new()
                                {
                                    Stat = OfficerTraitStat.PersonnelTravelTime,
                                    Percent = -50,
                                    Scope = OfficerTraitModifierScope.Group,
                                },
                            },
                        },
                    }
                )
            );
            MissionCommands missions = session.GetService<MissionCommands>();
            Assert.IsTrue(missions.InitiateMission(context));
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            int outboundTicks = officer.Movement.TransitTicks;
            mission.Initiate(outboundTicks + 1000);
            for (int tick = 0; tick < outboundTicks; tick++)
                session.Tick.ProcessTick();
            Assert.AreSame(mission, officer.GetParent());
            Assert.AreSame(mission, decoy.GetParent());
            Assert.AreEqual("rebels", ((Planet)context.Location).GetOwnerInstanceID());
            Assert.IsTrue(missions.AbortMission(mission.InstanceID));
            Assert.IsNotNull(officer.Movement);
            Assert.IsNotNull(decoy.Movement);
            Assert.AreEqual(officer.Movement.TransitTicks, decoy.Movement.TransitTicks);
            home.SetFullPopularSupport("rebels");
            PlanetOwnershipChangedResult ownershipChange = session
                .GetService<PlanetaryControlCommands>()
                .TransferPlanet(home, game.GetFactionByOwnerInstanceID("rebels"));
            session.Pipeline.ProcessResults(
                new GameResult[] { ownershipChange },
                processMessages: false
            );

            Assert.AreSame(fallback, officer.GetParent());
            Assert.AreSame(fallback, decoy.GetParent());
            Assert.AreEqual(officer.Movement.TransitTicks, decoy.Movement.TransitTicks);
            Assert.AreEqual(officer.Movement.MovementGroupID, decoy.Movement.MovementGroupID);
            int returnTicks = officer.Movement.TransitTicks;
            for (int tick = 0; tick < returnTicks - 1; tick++)
                session.Tick.ProcessTick();
            Assert.IsNotNull(officer.Movement);
            Assert.IsNotNull(decoy.Movement);
            session.Tick.ProcessTick();
            Assert.IsNull(officer.Movement);
            Assert.IsNull(decoy.Movement);
            Assert.AreSame(fallback, officer.GetParent());
            Assert.AreSame(fallback, decoy.GetParent());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AbortMission_ShipAndSurfaceParticipants_ShareTravelOnlyWithSameDestination(
            bool shipLost
        )
        {
            var (game, context, officer, decoy, movement, missions) = BuildTravelMissionScene();
            Planet home = officer.GetParentOfType<Planet>();
            var (fleet, ship) = AddMissionReturnFleet(game, home, "home", "empire");
            game.MoveNode(officer, ship);
            BindTravelTrait(officer);
            Assert.IsTrue(missions.InitiateMission(context));
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            var processor = new MovementTickProcessor(movement);
            int outboundTicks = officer.Movement.TransitTicks;
            for (int tick = 0; tick < outboundTicks; tick++)
                processor.ProcessTick(game);
            if (shipLost)
                game.DeleteNode(fleet);

            Assert.IsTrue(missions.AbortMission(mission.InstanceID));

            Assert.AreSame(shipLost ? (ContainerNode)home : ship, officer.GetParent());
            Assert.AreSame(home, decoy.GetParent());
            Assert.AreEqual(
                shipLost,
                officer.Movement.MovementGroupID == decoy.Movement.MovementGroupID
            );
            if (shipLost)
                Assert.AreEqual(officer.Movement.TransitTicks, decoy.Movement.TransitTicks);
            else
                Assert.Less(officer.Movement.TransitTicks, decoy.Movement.TransitTicks);
        }

        [Test]
        public void AbortMission_ParticipantsAtDifferentTransitPositions_ReturnIndependently()
        {
            var (game, context, officer, decoy, _, missions) = BuildTravelMissionScene();
            Planet home = officer.GetParentOfType<Planet>();
            BindTravelTrait(officer);
            Assert.IsTrue(missions.InitiateMission(context));
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            officer.Movement.SetPosition(new Point(100, 0));
            decoy.Movement.SetPosition(new Point(40, 0));
            MovementQueries queries = new MovementQueries(game);
            int expectedOfficerTicks = queries.CalculateTransitTicks(
                officer,
                officer.Movement.CurrentPosition,
                (Planet)context.Location,
                home
            );
            int expectedDecoyTicks = queries.CalculateTransitTicks(
                decoy,
                decoy.Movement.CurrentPosition,
                (Planet)context.Location,
                home
            );

            Assert.IsTrue(missions.AbortMission(mission.InstanceID));

            Assert.AreEqual(expectedOfficerTicks, officer.Movement.TransitTicks);
            Assert.AreEqual(expectedDecoyTicks, decoy.Movement.TransitTicks);
            Assert.AreNotEqual(officer.Movement.MovementGroupID, decoy.Movement.MovementGroupID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InitiateMission_DecoyDepartingHostileSystem_ExposesOnlySurfaceDecoy(
            bool aboardShip
        )
        {
            var (game, planet, spy, _, movement) = BuildDetectionScene();
            planet.VisitingFactionIDs.Add("empire");
            game.DeleteNode(planet.GetChildren<Fleet>().Single());
            SpecialForces decoy = new SpecialForces
            {
                InstanceID = "departure-decoy",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                AllowedMissionTypeIDs = new List<string> { EspionageMission.MissionTypeID },
            };
            if (aboardShip)
            {
                Fleet fleet = EntityFactory.CreateFleet("departure-fleet", "empire");
                CapitalShip ship = new CapitalShip
                {
                    InstanceID = "departure-ship",
                    OwnerInstanceID = "empire",
                    RegimentCapacity = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                game.AttachNode(fleet, planet);
                game.AttachNode(ship, fleet);
                game.MoveNode(spy, ship);
                game.AttachNode(decoy, ship);
            }
            else
            {
                planet.OwnerInstanceID = "empire";
                game.MoveNode(spy, planet);
                game.AttachNode(decoy, planet);
                planet.OwnerInstanceID = "rebels";
            }
            SetDecoyTable(game, new Dictionary<int, int> { { -1000, 0 } });
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );
            List<GameResult> results = new List<GameResult>();
            system.ResultsProduced += results.AddRange;

            Assert.IsTrue(
                system.InitiateMission(
                    CreateContext(
                        EspionageMission.MissionTypeID,
                        new List<IMissionParticipant> { spy },
                        new List<IMissionParticipant> { decoy },
                        planet
                    )
                )
            );

            Assert.AreEqual(
                !aboardShip,
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Any(result => result.DestroyedObject == decoy)
            );
            Mission mission = results.OfType<MissionStartedResult>().Single().Mission;
            Assert.AreEqual(aboardShip, mission.GetDecoyParticipants(true).Contains(decoy));
        }

        [Test]
        public void ProcessTick_BetrayingOfficer_AbortsWithoutDetectorConfrontation()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true,
                canBetray: true,
                loyalty: 0
            );
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            Planet returnPlanet = AddMissionReturnPlanet(
                game,
                planet.GetParentOfType<PlanetSector>(),
                "return-planet",
                "empire",
                positionX: 100
            );
            officer.MissionReturnParentInstanceID = returnPlanet.InstanceID;
            officer.MissionReturnLocationInstanceID = returnPlanet.InstanceID;
            planet.OwnerInstanceID = "rebels";
            Officer defender = EntityFactory.CreateOfficer("defender", "rebels");
            defender.CurrentRank = OfficerRank.General;
            game.AttachNode(defender, planet);
            game.AttachNode(
                new Regiment
                {
                    InstanceID = "detector",
                    OwnerInstanceID = "rebels",
                    DetectionRating = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            StubMission mission = CreateMission(game, planet, officer);
            mission.Initiate(0);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Foiled, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.Foiled, completed.CompletionReason);
            Assert.IsNull(completed.FoilingFactionInstanceID);
            Assert.IsFalse(officer.IsCaptured);
            Assert.IsFalse(results.OfType<OfficerCaptureStateResult>().Any());
            Assert.IsNull(mission.GetParent());
        }

        [Test]
        public void ProcessTick_BetrayingDecoy_DoesNotResolveDetectorConfrontation()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            Planet returnPlanet = AddMissionReturnPlanet(
                game,
                planet.GetParentOfType<PlanetSector>(),
                "return-planet",
                "empire",
                positionX: 100
            );
            planet.OwnerInstanceID = "rebels";
            Officer defender = EntityFactory.CreateOfficer("defender", "rebels");
            defender.CurrentRank = OfficerRank.General;
            game.AttachNode(defender, planet);
            game.AttachNode(
                new Regiment
                {
                    InstanceID = "detector",
                    OwnerInstanceID = "rebels",
                    DetectionRating = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            Officer decoy = EntityFactory.CreateOfficer(
                "decoy",
                "empire",
                canBetray: true,
                loyalty: 0
            );
            decoy.MissionReturnParentInstanceID = returnPlanet.InstanceID;
            decoy.MissionReturnLocationInstanceID = returnPlanet.InstanceID;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            StubMission mission = CreateMission(game, planet, officer);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);
            mission.Initiate(0);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(decoy.IsCaptured);
            Assert.IsFalse(
                results
                    .OfType<OfficerCaptureStateResult>()
                    .Any(result => result.TargetOfficer == decoy)
            );
        }

        [Test]
        public void ProcessTick_DiplomacyBetrayal_TerminatesRepeatingMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true,
                canBetray: true,
                loyalty: 0
            );
            planet.AddVisitor("empire");
            Mission mission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, planet);
            game.MoveNode(officer, mission);
            mission.Initiate(0);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.IsFalse(completed.CanContinue);
            Assert.IsFalse(results.OfType<PopularSupportShiftResult>().Any());
            Assert.IsNull(mission.GetParent());
        }

        [Test]
        public void ProcessTick_DiplomacyParticipantAlreadyKilled_RemovesParticipantAndMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            planet.AddVisitor("empire");
            Mission mission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, planet);
            game.MoveNode(officer, mission);
            mission.Initiate(0);
            new PersonnelCommands(game, new PersonnelQueries(game)).KillOfficer(officer);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.IsNull(mission.GetParent());
            Assert.AreSame(planet, officer.GetParent());
            Assert.IsEmpty(system.ProcessMissionTick(game));
        }

        [Test]
        public void ProcessTick_DiplomacyParticipantAlreadyKilledWithSurvivor_ContinuesMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            Officer survivor = new Officer
            {
                InstanceID = "survivor",
                OwnerInstanceID = "empire",
                MissionReturnParentInstanceID = planet.InstanceID,
                MissionReturnLocationInstanceID = planet.InstanceID,
            };
            game.AttachNode(survivor, planet);
            planet.AddVisitor("empire");
            Mission mission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { officer, survivor },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, planet);
            game.MoveNode(officer, mission);
            game.MoveNode(survivor, mission);
            mission.Initiate(2);
            mission.DetectionResolved = true;
            new PersonnelCommands(game, new PersonnelQueries(game)).KillOfficer(officer);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsEmpty(results);
            Assert.AreSame(planet, mission.GetParent());
            Assert.AreSame(planet, officer.GetParent());
            Assert.AreSame(mission, survivor.GetParent());
            CollectionAssert.AreEqual(
                new IMissionParticipant[] { survivor },
                mission.GetMainParticipants(includeDisabled: true)
            );
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_ResearchBetrayal_TerminatesRepeatingMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true,
                canBetray: true,
                loyalty: 0
            );
            officer.FacilityResearch = 1;
            AddResearchFacilities(game, planet);
            Mission mission = MissionTestFactory.TryCreate(
                ResearchMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>(),
                discipline: ResearchDiscipline.FacilityDesign
            );
            game.AttachNode(mission, planet);
            game.MoveNode(officer, mission);
            mission.Initiate(0);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.IsFalse(completed.CanContinue);
            Assert.IsFalse(results.OfType<ResearchOrderedResult>().Any());
            Assert.IsNull(mission.GetParent());
        }

        [Test]
        public void ProcessTick_RepeatingEspionage_ContinuesWithoutNewEncountersOrReturnTravel()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            spy.GrowsForceOnMission = true;
            spy.IsForceEligible = true;
            spy.ForceValue = 10;
            game.Config.Jedi.ForceGrowthPerMission = 1;
            planet.AddVisitor("empire");
            game.Config.ProbabilityTables.Mission.Espionage = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            game.Config.ProbabilityTables.Mission.TickRanges.Espionage =
                new GameConfig.MissionTickConfig();
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            DisableCaptureEvasionInjury(game);
            MissionContext context = new MissionContext
            {
                Game = game,
                MissionTypeID = EspionageMission.MissionTypeID,
                OwnerInstanceId = "empire",
                Location = planet,
                MainParticipants = new List<IMissionParticipant> { spy },
                DecoyParticipants = new List<IMissionParticipant>(),
                IsRepeating = true,
            };
            Assert.IsTrue(new MissionFactory(game).TryCreateMission(context, out Mission mission));
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.Initiate(0);
            mission.DetectionResolved = true;
            mission.PreObjectiveEncounterResolved = true;
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> firstResults = commands.ProcessMissionTick(game);
            List<GameResult> secondResults = commands.ProcessMissionTick(game);
            MissionCompletedResult first = firstResults.OfType<MissionCompletedResult>().Single();
            MissionCompletedResult second = secondResults.OfType<MissionCompletedResult>().Single();

            Assert.AreEqual(MissionOutcome.Success, first.Outcome);
            Assert.AreEqual(MissionOutcome.Success, second.Outcome);
            Assert.IsTrue(first.CanContinue);
            Assert.IsTrue(second.CanContinue);
            Assert.IsTrue(mission.DetectionResolved);
            Assert.IsTrue(mission.PreObjectiveEncounterResolved);
            Assert.AreSame(planet, mission.GetParent());
            Assert.AreSame(mission, spy.GetParent());
            Assert.IsNull(spy.Movement);
            Assert.IsFalse(spy.IsCaptured);
            Assert.AreEqual(10, spy.ForceValue);
            Assert.IsEmpty(firstResults.OfType<ForceExperienceResult>());
            Assert.IsEmpty(secondResults.OfType<ForceExperienceResult>());
        }

        [Test]
        public void ProcessTick_CompletedWithoutReturnDestination_CapturesOfficerAndDetachesMission()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });

            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(planetSector, game.Galaxy);

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = null,
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int>(),
            };
            game.AttachNode(planet, planetSector);

            Officer officer = new Officer
            {
                InstanceID = "o1",
                OwnerInstanceID = "empire",
                Movement = null,
            };

            FogOfWarCommands fogOfWar = new FogOfWarCommands(game);
            MovementCommands movement = new MovementCommands(
                game,
                fogOfWar,
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands missionSystem = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.AttachNode(officer, mission);

            while (!mission.IsComplete())
                mission.IncrementProgress();

            List<GameResult> results = missionSystem.ProcessMissionTick(game);
            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();

            Assert.IsNull(mission.GetParent());
            Assert.AreSame(planet, officer.GetParent());
            Assert.AreSame(officer, game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID));
            Assert.IsNull(officer.Movement);
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsTrue(officer.CanEscape);
            Assert.IsNull(completed.ReturnDestination);
            Assert.IsTrue(
                results.Any(result =>
                    result is OfficerCaptureStateResult capture
                    && capture.TargetOfficer == officer
                    && capture.IsCaptured
                    && capture.Context == planet
                )
            );
        }

        [Test]
        public void ProcessTick_MissingOwnerFaction_DetachesMission()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            game.AttachNode(planetSector, game.Galaxy);

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = null,
                IsColonized = true,
                PopularSupport = new Dictionary<string, int>(),
            };
            game.AttachNode(planet, planetSector);

            StubMission mission = new StubMission(null, planet.InstanceID);
            game.AttachNode(mission, planet);

            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands missionSystem = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            Assert.DoesNotThrow(() => missionSystem.ProcessMissionTick(game));
            Assert.IsFalse(game.GetSceneNodesByType<StubMission>().Contains(mission));
        }

        [Test]
        public void ProcessTick_CompletedParticipantParentedToMission_ReturnsParticipantToPlanet()
        {
            // Regression: officer parented to the mission (as happens after Initiate moves them
            // there) caused IsMovable() to return false and RequestMove to throw on teardown.
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);

            // Simulate the officer having arrived at the mission mid-execution.
            game.MoveNode(officer, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            system.ProcessMissionTick(game);

            Assert.AreSame(planet, officer.GetParent());
            Assert.IsFalse(game.GetSceneNodesByType<StubMission>().Contains(mission));
        }

        [Test]
        public void ProcessTick_CompletedParticipantOnNeutralPlanet_ReturnsToNearestFriendlyPlanet()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.Galaxy);

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = null,
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(planet, sector);

            Planet homePlanet = new Planet
            {
                InstanceID = "home",
                TypeID = "home-planet",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
            };
            game.AttachNode(homePlanet, sector);

            Officer officer = new Officer { InstanceID = "o1", OwnerInstanceID = "empire" };
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );

            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            mission.AddChild(officer);
            officer.SetParent(mission);

            MissionCommands missionSystem = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            Assert.DoesNotThrow(() => missionSystem.ProcessMissionTick(game));
            Assert.AreSame(homePlanet, officer.GetParent());
            Assert.AreNotSame(planet, officer.GetParent());
            Assert.IsFalse(officer.IsCaptured);
        }

        [Test]
        public void ProcessTick_FailedWithNearestFriendlyFleet_ReturnsParticipantsToFleet()
        {
            (
                GameRoot game,
                PlanetSector sector,
                Planet missionPlanet,
                StubMission mission,
                Officer officer,
                SpecialForces specialForces,
                MissionCommands system
            ) = BuildFailedMissionReturnScene();
            Planet fleetLocation = AddMissionReturnPlanet(
                game,
                sector,
                "fleet-location",
                ownerInstanceId: null,
                positionX: 25
            );
            (_, CapitalShip carrier) = AddMissionReturnFleet(
                game,
                fleetLocation,
                "return",
                "empire"
            );
            AddMissionReturnPlanet(game, sector, "far-planet", "empire", positionX: 100);
            List<GameResult> results = system.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreSame(carrier, officer.GetParent());
            Assert.AreSame(carrier, specialForces.GetParent());
            Assert.AreSame(fleetLocation, completed.ReturnDestination);
            Assert.IsFalse(officer.IsCaptured);
        }

        [Test]
        public void ProcessTick_FailedWithNearestFriendlyPlanet_ReturnsParticipantsToPlanet()
        {
            (
                GameRoot game,
                PlanetSector sector,
                Planet _,
                StubMission mission,
                Officer officer,
                SpecialForces specialForces,
                MissionCommands system
            ) = BuildFailedMissionReturnScene();
            Planet destination = AddMissionReturnPlanet(
                game,
                sector,
                "nearest-planet",
                "empire",
                positionX: 25
            );
            List<GameResult> results = system.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreSame(destination, officer.GetParent());
            Assert.AreSame(destination, specialForces.GetParent());
            Assert.AreSame(destination, completed.ReturnDestination);
            Assert.IsFalse(officer.IsCaptured);
        }

        [Test]
        public void ProcessTick_FailedWithBlockadedNearestPlanet_ReturnsParticipantsToSafePlanet()
        {
            (
                GameRoot game,
                PlanetSector sector,
                Planet _,
                StubMission mission,
                Officer officer,
                SpecialForces specialForces,
                MissionCommands system
            ) = BuildFailedMissionReturnScene();
            Planet blockadedPlanet = AddMissionReturnPlanet(
                game,
                sector,
                "blockaded-planet",
                "empire",
                positionX: 25
            );
            AddMissionReturnFleet(game, blockadedPlanet, "blockading", "rebels");
            Planet safePlanet = AddMissionReturnPlanet(
                game,
                sector,
                "safe-planet",
                "empire",
                positionX: 100
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(BlockadeQueries.IsBlockaded(null, blockadedPlanet));
            Assert.AreEqual(
                MissionOutcome.Failed,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
            Assert.AreSame(safePlanet, officer.GetParent());
            Assert.AreSame(safePlanet, specialForces.GetParent());
            Assert.IsFalse(officer.IsCaptured);
        }

        [Test]
        public void ProcessTick_FailedWithBlockadedRecordedPlanet_ReturnsParticipantsToSafePlanet()
        {
            (
                GameRoot game,
                PlanetSector sector,
                Planet _,
                StubMission mission,
                Officer officer,
                SpecialForces specialForces,
                MissionCommands system
            ) = BuildFailedMissionReturnScene();
            Planet blockadedPlanet = AddMissionReturnPlanet(
                game,
                sector,
                "recorded-planet",
                "empire",
                positionX: 25
            );
            AddMissionReturnFleet(game, blockadedPlanet, "blockading-recorded", "rebels");
            Planet safePlanet = AddMissionReturnPlanet(
                game,
                sector,
                "safe-planet",
                "empire",
                positionX: 100
            );
            officer.MissionReturnParentInstanceID = blockadedPlanet.InstanceID;
            officer.MissionReturnLocationInstanceID = blockadedPlanet.InstanceID;
            specialForces.MissionReturnParentInstanceID = blockadedPlanet.InstanceID;
            specialForces.MissionReturnLocationInstanceID = blockadedPlanet.InstanceID;

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(BlockadeQueries.IsBlockaded(null, blockadedPlanet));
            Assert.AreEqual(
                MissionOutcome.Failed,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
            Assert.AreSame(safePlanet, officer.GetParent());
            Assert.AreSame(safePlanet, specialForces.GetParent());
            Assert.IsFalse(officer.IsCaptured);
        }

        [Test]
        public void ProcessTick_FailedWithNoSafeDestination_CapturesOfficerAndDestroysSpecialForces()
        {
            (
                GameRoot game,
                PlanetSector sector,
                Planet missionPlanet,
                StubMission mission,
                Officer officer,
                SpecialForces specialForces,
                MissionCommands system
            ) = BuildFailedMissionReturnScene();
            Planet blockadedPlanet = AddMissionReturnPlanet(
                game,
                sector,
                "blockaded-planet",
                "empire",
                positionX: 25
            );
            AddMissionReturnFleet(game, blockadedPlanet, "blockading", "rebels");

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(BlockadeQueries.IsBlockaded(null, blockadedPlanet));
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual("rebels", officer.CaptorInstanceID);
            Assert.AreSame(missionPlanet, officer.GetParent());
            Assert.IsNull(
                game.GetSceneNodeByInstanceID<SpecialForces>(specialForces.InstanceID, true)
            );
            Assert.IsTrue(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Any(result => result.DestroyedObject == specialForces)
            );
        }

        [Test]
        public void ProcessTick_OnCompletion_DetachesMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            system.ProcessMissionTick(game);

            Assert.IsNull(
                mission.GetParent(),
                "Mission should be detached from scene graph after completion"
            );
        }

        [Test]
        public void ProcessTick_DiploBeforeIncite_DiploAbortsOnNextLifecycleStep()
        {
            (
                GameRoot game,
                Mission diplomacyMission,
                Mission inciteMission,
                MissionCommands missionSystem
            ) = BuildConcurrentMissionsScene();

            Planet planet = inciteMission.GetParentOfType<Planet>();
            IMissionParticipant participant = inciteMission.GetMainParticipants().Single();
            int leadershipBefore = participant.GetEffectiveRating(SkillRating.Leadership);
            List<GameResult> results = missionSystem.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Last();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.IsTrue(results.OfType<PlanetUprisingStartedResult>().Any());
            Assert.AreEqual(planet, diplomacyMission.GetParent());
            Assert.IsTrue(planet.IsInUprising);
            Assert.AreEqual(
                leadershipBefore,
                participant.GetEffectiveRating(SkillRating.Leadership)
            );

            List<GameResult> diplomacyResults = missionSystem.ProcessMissionTick(game);

            Assert.AreEqual(
                MissionCompletionReason.Failure,
                diplomacyResults.OfType<MissionCompletedResult>().Single().CompletionReason
            );
            Assert.IsNull(diplomacyMission.GetParent());
        }

        [Test]
        public void ProcessTick_InciteBeforeDiplo_DiploAbortsInSameTick()
        {
            (
                GameRoot game,
                Mission diplomacyMission,
                Mission inciteMission,
                MissionCommands missionSystem
            ) = BuildConcurrentMissionsScene(inciteFirst: true);

            List<GameResult> results = missionSystem.ProcessMissionTick(game);

            Assert.IsTrue(results.OfType<PlanetUprisingStartedResult>().Any());
            MissionCompletedResult diplomacyResult = results
                .OfType<MissionCompletedResult>()
                .Single(result => result.MissionInstanceID == diplomacyMission.InstanceID);
            Assert.AreEqual(MissionCompletionReason.Failure, diplomacyResult.CompletionReason);
            Assert.IsNull(diplomacyMission.GetParent());
        }

        [Test]
        public void ProcessTick_InciteRemovesOpposingControlWithoutOwnTroops_SucceedsAndImprovesAgent()
        {
            (
                GameRoot game,
                Mission diplomacyMission,
                Mission inciteMission,
                MissionCommands missionSystem
            ) = BuildConcurrentMissionsScene(ownerSupport: 60, hasGarrison: false);
            Officer participant = (Officer)inciteMission.GetMainParticipants().Single();
            int leadershipBefore = participant.GetBaseRating(SkillRating.Leadership);

            List<GameResult> results = missionSystem.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Last();
            Assert.AreEqual(MissionOutcome.Success, completed.Outcome);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Planet>("rebels_planet").OwnerInstanceID);
            Assert.AreEqual(
                leadershipBefore + 1,
                participant.GetBaseRating(SkillRating.Leadership)
            );
        }

        [Test]
        public void ProcessTick_DiplomacyCompletionFromFleet_ParticipantRemainsAtTargetPlanet()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new Faction { InstanceID = "empire" };
            game.GetFactions().Add(faction);
            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "sector",
                SectorType = PlanetSectorType.OuterRim,
            };
            game.AttachNode(planetSector, game.Galaxy);
            Planet origin = new Planet
            {
                InstanceID = "origin",
                OwnerInstanceID = faction.InstanceID,
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            Planet target = new Planet
            {
                InstanceID = "target",
                OwnerInstanceID = faction.InstanceID,
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int> { { faction.InstanceID, 99 } },
            };
            target.AddVisitor(faction.InstanceID);
            game.AttachNode(origin, planetSector);
            game.AttachNode(target, planetSector);
            Fleet fleet = EntityFactory.CreateFleet("fleet", faction.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, origin);
            game.AttachNode(ship, fleet);
            Officer officer = EntityFactory.CreateOfficer("diplomat", faction.InstanceID);
            game.AttachNode(officer, ship);
            game.Config.ProbabilityTables.Mission.Diplomacy = new Dictionary<int, int>
            {
                { -200, 100 },
            };
            game.Config.SupportShift.DiplomacyOwnedPlanetSupportBase = 1;
            game.Config.SupportShift.DiplomacyOwnedPlanetSupportRange = 0;
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands missions = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0),
                movement
            );

            Assert.IsTrue(
                missions.InitiateMission(
                    CreateContext(DiplomacyMission.MissionTypeID, officer, target)
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            officer.Movement = null;
            mission.MaxProgress = 0;

            List<GameResult> results = missions.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Success, completed.Outcome);
            Assert.AreSame(target, completed.ReturnDestination);
            Assert.AreSame(target, officer.GetParent());
            Assert.IsNull(officer.Movement);
            Assert.IsNull(mission.GetParent());
        }

        [Test]
        public void ProcessTick_AnyParticipantInTransit_DoesNotProgressOrExecute()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            Officer traveler = new Officer
            {
                InstanceID = "o2",
                OwnerInstanceID = "empire",
                Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 0),
            };

            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            mission.AddChild(officer);
            mission.AddChild(traveler);
            officer.SetParent(mission);
            traveler.SetParent(mission);
            mission.Initiate(0);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.AreEqual(0, mission.CurrentProgress);
            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, game.GetSceneNodesByType<StubMission>().Count);
        }

        [Test]
        public void ProcessTick_AnyParticipantInTransit_NoDetectionOrCapture()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            Officer traveler = new Officer
            {
                InstanceID = "o2",
                OwnerInstanceID = "empire",
                Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 0),
            };

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            game.AttachNode(traveler, mission);
            mission.Initiate(0);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(spy.IsCaptured);
            Assert.IsFalse(traveler.IsCaptured);
            Assert.IsFalse(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(r => r.Outcome == MissionOutcome.Foiled)
            );
        }

        [Test]
        public void ProcessTick_MainParticipantRemoved_ReturnsFailedMissionCompletedResult()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            mission.Initiate(0);
            mission.RemoveChild(officer);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.Failure, completed.CompletionReason);
            Assert.IsFalse(completed.CanContinue);
            Assert.AreEqual(0, game.GetSceneNodesByType<StubMission>().Count);
        }

        [Test]
        public void ProcessTick_DetectionRollFails_MissionContinues()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 10 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.Initiate(2);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.99),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.IsFalse(
                spy.IsCaptured,
                "Officer should not be captured when detection roll fails"
            );
            Assert.AreEqual(
                1,
                mission.CurrentProgress,
                "Mission progress should increment when not detected"
            );
        }

        [Test]
        public void ProcessTick_DiplomacyWithHostileDetector_CanBeFoiled()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            planet.OwnerInstanceID = null;
            planet.PopularSupport["empire"] = 50;
            planet.AddVisitor("empire");

            Mission mission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { spy },
                new List<IMissionParticipant>()
            );
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.Initiate(0);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            MissionCompletedResult completed = results
                .OfType<MissionCompletedResult>()
                .Single(result => result.Outcome == MissionOutcome.Foiled);
            Assert.AreEqual(defender.OwnerInstanceID, completed.FoilingFactionInstanceID);
        }

        [Test]
        public void ProcessTick_DiplomacyWithoutHostileDetector_DoesNotInjureParticipant()
        {
            (GameRoot game, Planet planet, Officer diplomat, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            planet.OwnerInstanceID = null;
            planet.PopularSupport["empire"] = 50;
            planet.AddVisitor("empire");
            foreach (Regiment regiment in planet.GetChildren<Regiment>().ToList())
                game.DeleteNode(regiment);
            game.DeleteNode(planet.GetChildren<Fleet>().Single());

            Mission mission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { diplomat },
                new List<IMissionParticipant>()
            );
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            game.AttachNode(mission, planet);
            game.MoveNode(diplomat, mission);
            mission.Initiate(0);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
            Assert.IsFalse(diplomat.IsCaptured);
            Assert.Zero(diplomat.InjuryPoints);
            Assert.IsFalse(results.OfType<OfficerInjuredResult>().Any());
        }

        [Test]
        public void ProcessTick_RecruitmentOnFriendlyPlanetWithHostileDetector_CanBeFoiled()
        {
            (
                GameRoot game,
                Planet planet,
                Officer recruiter,
                Officer _,
                MovementCommands movement
            ) = BuildDetectionScene();
            planet.OwnerInstanceID = "empire";
            recruiter.IsMain = true;
            Officer candidate = EntityFactory.CreateOfficer("candidate", "rebels");
            candidate.RecruitingFactionInstanceIDs = new List<string> { "empire" };
            game.GetUnrecruitedOfficers().Add(candidate);

            Mission mission = MissionTestFactory.TryCreate(
                RecruitmentMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { recruiter }
            );
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(recruiter, mission);
            mission.Initiate(2);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
        }

        [Test]
        public void ProcessTick_RecruitmentOnFriendlyPlanetWithSuccessfulDecoy_Continues()
        {
            (
                GameRoot game,
                Planet planet,
                Officer recruiter,
                Officer _,
                MovementCommands movement
            ) = BuildDetectionScene();
            planet.OwnerInstanceID = "empire";
            recruiter.IsMain = true;
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            Officer candidate = EntityFactory.CreateOfficer("candidate", "rebels");
            candidate.RecruitingFactionInstanceIDs = new List<string> { "empire" };
            game.GetUnrecruitedOfficers().Add(candidate);

            Mission mission = MissionTestFactory.TryCreate(
                RecruitmentMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { recruiter },
                new List<IMissionParticipant> { decoy }
            );
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetDecoyTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(recruiter, mission);
            game.AttachNode(decoy, mission);
            mission.Initiate(2);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
            Assert.IsFalse(recruiter.IsCaptured);
        }

        [Test]
        public void ProcessTick_FoilScore_UsesEspionageInsteadOfMissionRating()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            spy.SetBaseRating(SkillRating.Diplomacy, 200);
            spy.SetBaseRating(SkillRating.Espionage, 0);
            defender.SetBaseRating(SkillRating.Espionage, 10);
            planet.GetChildren<Regiment>().Single().DetectionRating = 10;

            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.Config.ProbabilityTables.Mission.FoilDefenderScalingPercent = 35;
            game.Config.ProbabilityTables.Mission.FoilFlatScoreAdjustment = -1;
            SetFoilTable(game, new Dictionary<int, int> { { -100, 100 }, { 50, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured);
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
        }

        [Test]
        public void ProcessTick_DetectorRatingAndRank_SelectMatchingCommander()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer general,
                MovementCommands movement
            ) = BuildDetectionScene();
            general.SetBaseRating(SkillRating.Espionage, 40);
            Officer admiral = EntityFactory.CreateOfficer("admiral", "rebels");
            admiral.CurrentRank = OfficerRank.Admiral;
            admiral.SetBaseRating(SkillRating.Espionage, 100);
            game.AttachNode(admiral, planet);
            Regiment detector = planet.GetChildren<Regiment>().Single();
            detector.DefenseRating = 999;
            detector.DetectionRating = 17;

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { -10000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            Regiment selectedDetector = planet.GetChildren<Regiment>().Single();
            Assert.AreSame(general, mission.FindDetectorCommander(selectedDetector));
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.0),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
        }

        [Test]
        public void ProcessTick_DirectDetectorWithoutFleet_CanFoilMission()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            foreach (Fleet fleet in planet.GetChildren<Fleet>().ToList())
                game.DetachNode(fleet);
            spy.SetBaseRating(SkillRating.Espionage, 0);
            defender.SetBaseRating(SkillRating.Espionage, 0);
            SetFoilTable(game, new Dictionary<int, int> { { -10000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -10000, 0 } });
            DisableCaptureEvasionInjury(game);
            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.0),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured);
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
        }

        [Test]
        public void ProcessTick_GroundStarfighterWithoutFleet_CanFoilMission()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            foreach (Fleet fleet in planet.GetChildren<Fleet>().ToList())
                game.DeleteNode(fleet);
            game.DeleteNode(planet.GetChildren<Regiment>().Single());
            spy.SetBaseRating(SkillRating.Espionage, 0);
            defender.CurrentRank = OfficerRank.Commander;
            defender.SetBaseRating(SkillRating.Espionage, 0);
            Starfighter detector = new Starfighter
            {
                InstanceID = "ground-fighter",
                OwnerInstanceID = "rebels",
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(detector, planet);
            SetFoilTable(game, new Dictionary<int, int> { { -10000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -10000, 0 } });
            DisableCaptureEvasionInjury(game);
            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.0),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured);
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
        }

        [Test]
        public void GetDecoyProbability_DeparturePlanet_UsesOriginCommander()
        {
            (
                GameRoot game,
                Planet target,
                Officer spy,
                Officer targetGeneral,
                MovementCommands movement
            ) = BuildDetectionScene();
            targetGeneral.SetBaseRating(SkillRating.Espionage, 100);
            Planet origin = new Planet
            {
                InstanceID = "origin",
                OwnerInstanceID = "rebels",
                IsColonized = true,
            };
            game.AttachNode(origin, target.GetParent());
            Officer originGeneral = EntityFactory.CreateOfficer("origin-general", "rebels");
            originGeneral.CurrentRank = OfficerRank.General;
            originGeneral.SetBaseRating(SkillRating.Espionage, 0);
            game.AttachNode(originGeneral, origin);
            Regiment detector = CreateCompletedRegiment("origin-detector", "rebels");
            detector.DetectionRating = 0;
            game.AttachNode(detector, origin);
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            decoy.SetBaseRating(SkillRating.Espionage, 100);
            StubMission mission = new StubMission("empire", target.InstanceID);
            game.AttachNode(mission, target);
            game.Config.ProbabilityTables.Mission.DecoyDefenderScalingPercent = 100;
            SetDecoyTable(game, new Dictionary<int, int> { { 0, 10 }, { 100, 99 } });

            double probability = new MissionQueries(game).GetDecoyProbability(
                mission,
                decoy,
                detector,
                origin
            );

            Assert.AreEqual(99, probability);
        }

        [Test]
        public void ProcessTick_TwoDetectors_FoilsWhenOnlySecondSucceeds()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.SetBaseRating(SkillRating.Espionage, 0);
            defender.SetBaseRating(SkillRating.Espionage, 0);
            planet.GetChildren<Regiment>().Single().DetectionRating = 0;
            game.AttachNode(
                new Regiment
                {
                    InstanceID = "r2",
                    OwnerInstanceID = "rebels",
                    DetectionRating = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );

            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.Config.ProbabilityTables.Mission.FoilFlatScoreAdjustment = -1;
            SetFoilTable(game, new Dictionary<int, int> { { -100, 100 }, { 1, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 100 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
            Assert.IsFalse(spy.IsCaptured);
        }

        [Test]
        public void ProcessTick_CompletedBuilding_DoesNotDetectMission()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            game.DeleteNode(planet.GetChildren<Regiment>().Single());
            game.DeleteNode(planet.GetChildren<Fleet>().Single());
            planet.EnergyCapacity = 1;
            game.AttachNode(
                new Building
                {
                    InstanceID = "building",
                    OwnerInstanceID = "rebels",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );

            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_DetectionAlreadyResolved_DoesNotRollAgain()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            system.ProcessMissionTick(game);
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.IsFalse(spy.IsCaptured);
            Assert.AreEqual(2, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_CompletedUnitOnIncompleteCapitalShip_DoesNotDetectMission()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            game.DeleteNode(planet.GetChildren<Regiment>().Single());
            game.DeleteNode(planet.GetChildren<Fleet>().Single());
            Fleet fleet = new Fleet { InstanceID = "fleet", OwnerInstanceID = "rebels" };
            CapitalShip capitalShip = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "rebels",
                StarfighterCapacity = 1,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            Starfighter starfighter = new Starfighter
            {
                InstanceID = "fighter",
                OwnerInstanceID = "rebels",
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(capitalShip, fleet);
            game.AttachNode(starfighter, capitalShip);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_FleetDetector_UsesFleetDecoyTable()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            game.DeleteNode(planet.GetChildren<Regiment>().Single());
            Fleet fleet = new Fleet { InstanceID = "fleet", OwnerInstanceID = "rebels" };
            CapitalShip capitalShip = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "rebels",
                StarfighterCapacity = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter starfighter = new Starfighter
            {
                InstanceID = "fighter",
                OwnerInstanceID = "rebels",
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(capitalShip, fleet);
            game.AttachNode(starfighter, capitalShip);
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            decoy.SetBaseRating(SkillRating.Espionage, 200);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.Config.ProbabilityTables.Mission.PlanetaryDecoy = new Dictionary<int, int>
            {
                { -1000, 0 },
            };
            game.Config.ProbabilityTables.Mission.FleetDecoy = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_UnblockedFleetDetector_FoilsMission()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            game.DeleteNode(planet.GetChildren<Regiment>().Single());
            Fleet fleet = new Fleet { InstanceID = "fleet", OwnerInstanceID = "rebels" };
            CapitalShip capitalShip = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "rebels",
                StarfighterCapacity = 1,
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter starfighter = new Starfighter
            {
                InstanceID = "fighter",
                OwnerInstanceID = "rebels",
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(capitalShip, fleet);
            game.AttachNode(starfighter, capitalShip);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
        }

        [Test]
        public void ProcessTick_InTransitFleetDetector_DoesNotFoilMission()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            game.DeleteNode(planet.GetChildren<Regiment>().Single());
            game.DeleteNode(planet.GetChildren<Fleet>().Single());
            Fleet fleet = new Fleet
            {
                InstanceID = "fleet",
                OwnerInstanceID = "rebels",
                Movement = TestMovement.Create(transitTicks: 10),
            };
            CapitalShip capitalShip = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "rebels",
                StarfighterCapacity = 1,
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter starfighter = new Starfighter
            {
                InstanceID = "fighter",
                OwnerInstanceID = "rebels",
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(capitalShip, fleet);
            game.AttachNode(starfighter, capitalShip);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_FriendlyBuilding_BlocksFleetDetection()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            game.DeleteNode(planet.GetChildren<Regiment>().Single());
            Fleet fleet = new Fleet { InstanceID = "fleet", OwnerInstanceID = "rebels" };
            CapitalShip capitalShip = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "rebels",
                StarfighterCapacity = 1,
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter starfighter = new Starfighter
            {
                InstanceID = "fighter",
                OwnerInstanceID = "rebels",
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            planet.OwnerInstanceID = "empire";
            planet.EnergyCapacity = 1;
            Building building = new Building
            {
                InstanceID = "detection-blocker",
                OwnerInstanceID = "empire",
                IsDetectionBlocker = true,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(capitalShip, fleet);
            game.AttachNode(starfighter, capitalShip);
            game.AttachNode(building, planet);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_FriendlyBuilding_BlocksApproachPlanetaryDetection()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            planet.OwnerInstanceID = "empire";
            planet.EnergyCapacity = 1;
            Building building = new Building
            {
                InstanceID = "detection-blocker",
                OwnerInstanceID = "empire",
                IsDetectionBlocker = true,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(building, planet);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_MainSpecialForces_ReducesFoilScore()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            spy.SetBaseRating(SkillRating.Espionage, 0);
            defender.SetBaseRating(SkillRating.Espionage, 0);
            planet.GetChildren<Regiment>().Single().DetectionRating = 0;

            SpecialForces support = new SpecialForces
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            support.SetBaseRating(SkillRating.Espionage, 0);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.Config.ProbabilityTables.Mission.FoilDefenderScalingPercent = 35;
            game.Config.ProbabilityTables.Mission.FoilFlatScoreAdjustment = -1;
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 }, { 1, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            game.AttachNode(support, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured);
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
        }

        [Test]
        public void ProcessTick_EvasionFails_CapturesParticipant()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured, "Officer should be captured when detection succeeds");
            Assert.AreEqual(
                "rebels",
                spy.CaptorInstanceID,
                "CaptorInstanceID should be set to the planet owner's faction"
            );
            Assert.IsTrue(
                results.Any(r => r is OfficerCaptureStateResult),
                "Should produce OfficerCaptureStateResult"
            );
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(r => r.Outcome == MissionOutcome.Foiled),
                "Should produce MissionCompletedResult with Foiled outcome"
            );
        }

        [Test]
        public void ProcessTick_CapturedByOrbitalFleetOverOwnPlanet_RecordsCapturingUnit()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Starfighter capturingUnit,
                MovementCommands movement
            ) = BuildOrbitalDetectionScene(planetOwnerId: "empire");

            List<GameResult> results = RunOrbitalCaptureMission(game, planet, spy, movement);

            Assert.IsTrue(spy.IsCaptured);
            Assert.AreEqual(
                "rebels",
                spy.CaptorInstanceID,
                "Captor should be the hostile detector's faction, not the planet owner"
            );
            Assert.AreSame(
                capturingUnit,
                results.OfType<OfficerCaptureStateResult>().Single().CapturingUnit
            );
        }

        [Test]
        public void ProcessTick_CapturedByOrbitalFleetOverNeutralPlanet_RecordsCapturingUnit()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Starfighter capturingUnit,
                MovementCommands movement
            ) = BuildOrbitalDetectionScene(planetOwnerId: null);

            List<GameResult> results = RunOrbitalCaptureMission(game, planet, spy, movement);

            Assert.IsTrue(spy.IsCaptured);
            Assert.AreEqual("rebels", spy.CaptorInstanceID);
            Assert.AreSame(
                capturingUnit,
                results.OfType<OfficerCaptureStateResult>().Single().CapturingUnit
            );
        }

        [Test]
        public void ProcessTick_CapturedByDetectorWithCommander_RecordsCommander()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Starfighter detector,
                MovementCommands movement
            ) = BuildOrbitalDetectionScene(planetOwnerId: "empire");
            Officer commander = EntityFactory.CreateOfficer("fleet-commander", "rebels");
            commander.CurrentRank = OfficerRank.Commander;
            game.AttachNode(commander, detector.GetParentOfType<CapitalShip>());

            List<GameResult> results = RunOrbitalCaptureMission(game, planet, spy, movement);

            Assert.AreSame(
                commander,
                results.OfType<OfficerCaptureStateResult>().Single().CapturingUnit
            );
        }

        [Test]
        public void ProcessTick_CapturedByGarrisonOnEnemyPlanet_StaysOnCaptorPlanet()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured);
            Assert.AreEqual("rebels", spy.CaptorInstanceID);
            Assert.AreSame(
                planet,
                spy.GetParent(),
                "An officer caught by a planet's own garrison stays on that captor world"
            );
            Assert.IsNull(spy.GetParentOfType<CapitalShip>());
        }

        [Test]
        public void ProcessTick_EspionageDetected_AppliesFoiledParticipantConsequences()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            planet.VisitingFactionIDs.Add("empire");
            Mission mission = MissionTestFactory.TryCreate(
                EspionageMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { spy },
                new List<IMissionParticipant>()
            );
            Assert.IsNotNull(mission);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured);
            Assert.IsFalse(spy.IsKilled);
            Assert.IsTrue(results.Any(r => r is OfficerCaptureStateResult));
            Assert.IsFalse(results.Any(r => r is OfficerKilledResult));
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
            Assert.IsNull(mission.GetParent());
        }

        [Test]
        public void ProcessTick_DetectionSucceedsWithoutCaptureOrKill_FoilsMission()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();

            spy.IsCaptured = true;
            spy.CaptorInstanceID = "rebels";

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.Initiate(0);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.Any(result => result is OfficerCaptureStateResult));
            Assert.IsFalse(results.Any(result => result is OfficerKilledResult));
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
            Assert.IsNull(mission.GetParent());
        }

        [Test]
        public void ProcessTick_EvasionFails_MovesCaptiveToMissionPlanet()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.AreEqual(
                planet,
                spy.GetParent(),
                "Captured mission participant should stay on the mission planet"
            );
            Assert.AreEqual(
                0,
                game.GetSceneNodesByType<StubMission>().Count,
                "Mission should be removed after a participant is captured"
            );
        }

        [Test]
        public void ProcessTick_EvasionSucceeds_ReturnsParticipant()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.GrowsForceOnMission = true;
            spy.IsForceEligible = true;
            spy.ForceValue = 10;
            game.Config.Jedi.ForceGrowthPerMission = 1;

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 100 } });
            DisableCaptureEvasionInjury(game);
            mission.MaxProgress = 5;
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(spy.IsKilled);
            Assert.IsFalse(spy.IsCaptured);
            Assert.AreEqual("empire-home", spy.GetParent()?.GetInstanceID());
            Assert.IsFalse(results.Any(result => result is OfficerKilledResult));
            Assert.IsFalse(results.Any(result => result is OfficerCaptureStateResult));
            ForceExperienceResult growth = results.OfType<ForceExperienceResult>().Single();
            Assert.AreSame(spy, growth.Officer);
            Assert.AreEqual(10, growth.PreviousForceRank);
            Assert.AreEqual(11, growth.CurrentForceRank);
            Assert.AreEqual(11, spy.ForceValue);
        }

        [Test]
        public void ProcessTick_ParticipantInjuredAfterInitiation_DoesNotAbortMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            mission.Initiate(0);
            mission.MaxProgress = 5;

            officer.InjuryPoints = 1;

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.AreEqual(
                1,
                game.GetSceneNodesByType<StubMission>().Count,
                "Mission should not abort when participant membership is unchanged"
            );
        }

        [Test]
        public void ProcessTick_DetectionWithoutEvasionTable_UsesConfiguredDefault()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            game.Config.ProbabilityTables.Mission.DefaultEvasionProbability = 0;
            DisableCaptureEvasionInjury(game);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int>());
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured, "Officer should use the default evasion probability");
            Assert.IsTrue(
                results.Any(r => r is OfficerCaptureStateResult),
                "Should produce OfficerCaptureStateResult"
            );
        }

        [Test]
        public void ProcessTick_DetectionOnOwnPlanet_NeverDetected()
        {
            (GameRoot game, Planet planet, Officer spy, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.IsFalse(spy.IsCaptured, "Missions on own planets should never be detected");
        }

        [Test]
        public void ProcessTick_DetectorWithoutCommander_CanFoil()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            game.DetachNode(defender);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            mission.MaxProgress = 5;
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(spy.IsKilled);
            Assert.IsTrue(spy.IsCaptured);
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
            Assert.AreEqual(0, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_DetectionWithDecoy_PreventsCapture()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            decoy.SetBaseRating(SkillRating.Espionage, 200);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });

            SetDecoyTable(game, new Dictionary<int, int> { { -50, 0 }, { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.IsFalse(spy.IsCaptured, "Successful decoy should prevent capture");
        }

        [TestCase(0)]
        [TestCase(25)]
        public void ProcessTick_HostileFleetForceUser_ResolvesEncounterAndFoilsMission(
            int defenderInjury
        )
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.IsForceSensitive = true;
            spy.IsForceEligible = true;
            spy.ForceValue = 50;
            defender.IsForceSensitive = true;
            defender.IsForceEligible = true;
            defender.ForceValue = 80;
            defender.InjuryPoints = defenderInjury;
            game.MoveNode(
                defender,
                planet
                    .GetChildren<Fleet>()
                    .Single(fleet => fleet.InstanceID == "detection-fleet")
                    .GetChildren<CapitalShip>()
                    .Single()
            );
            game.Config.Jedi.EncounterProbabilityOffset = -100;
            ObserveForceEncounters(game);
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsEmpty(results.OfType<DuelResult>());
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
            Assert.AreEqual(1, game.EventRuntime.GetVariable("encounter.count"));
        }

        [Test]
        public void ProcessTick_MultipleForceUsers_ResolvesEachSelectedPair()
        {
            (
                GameRoot game,
                Planet planet,
                Officer first,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            Officer second = EntityFactory.CreateOfficer("second", "empire");
            Officer secondDefender = EntityFactory.CreateOfficer("second-defender", "rebels");
            foreach (Officer officer in new[] { first, second, defender, secondDefender })
            {
                officer.IsMain = true;
                officer.ForceValue = 80;
            }
            game.AttachNode(secondDefender, planet);
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            ObserveForceEncounters(game);
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.DetectionResolved = true;
            mission.MaxProgress = 0;
            game.AttachNode(mission, planet);
            game.MoveNode(first, mission);
            game.AttachNode(second, mission);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.99),
                movement
            );

            List<GameResult> results = commands.ProcessMissionTick(game);

            Assert.IsEmpty(results.OfType<DuelResult>());
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
            Assert.AreEqual(2, game.EventRuntime.GetVariable("encounter.count"));
        }

        [Test]
        public void ProcessTick_BetrayalWithGroundDefenders_ResolvesConsequencesWithoutExternalAttribution()
        {
            (GameRoot game, Planet planet, Officer original, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            game.DeleteNode(original);
            Officer traitor = EntityFactory.CreateOfficer(
                "traitor",
                "empire",
                canBetray: true,
                loyalty: 0
            );
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.DetectionResolved = true;
            mission.MaxProgress = 0;
            game.AttachNode(mission, planet);
            game.AttachNode(traitor, mission);
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            DisableCaptureEvasionInjury(game);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = commands.ProcessMissionTick(game);

            Assert.IsTrue(traitor.IsCaptured);
            Assert.IsNotEmpty(results.OfType<OfficerCaptureStateResult>());
            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Foiled, completed.Outcome);
            Assert.IsNull(completed.FoilingFactionInstanceID);
        }

        [Test]
        public void ProcessTick_HostilePlanetaryForceUser_FoilsMissionWithoutOrdinaryDetectors()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.IsForceSensitive = true;
            spy.IsForceEligible = true;
            spy.ForceValue = 50;
            defender.IsForceSensitive = true;
            defender.IsForceEligible = true;
            defender.ForceValue = 80;
            foreach (Regiment detector in planet.GetChildren<Regiment>().ToList())
                game.DetachNode(detector);
            game.Config.Jedi.EncounterProbabilityOffset = -100;
            ObserveForceEncounters(game);
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.DetectionResolved = true;
            mission.MaxProgress = 0;
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsEmpty(results.OfType<DuelResult>());
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
            Assert.AreEqual(1, game.EventRuntime.GetVariable("encounter.count"));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ProcessTick_EncounterActionRemovesMission_StopsCheckpointCleanup(
            bool beforeObjective,
            bool pairedDecoy
        )
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.IsMain = true;
            spy.ForceValue = pairedDecoy ? 0 : 80;
            defender.IsMain = true;
            defender.ForceValue = 80;
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            game.Config.DuelResolution.CombatCaptureAvoidance = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            DisableCaptureEvasionInjury(game);
            if (!beforeObjective)
                game.MoveNode(
                    defender,
                    planet.GetChildren<Fleet>().Single().GetChildren<CapitalShip>().Single()
                );
            StubMission mission = new("empire", planet.InstanceID)
            {
                DetectionResolved = beforeObjective,
                MaxProgress = 1,
            };
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            if (pairedDecoy)
            {
                Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
                decoy.IsMain = true;
                decoy.ForceValue = 80;
                decoy.MissionReturnLocationInstanceID = spy.MissionReturnLocationInstanceID;
                mission.AddDecoyParticipant(decoy);
                game.AttachNode(decoy, mission);
            }
            game.GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "capture-participant",
                        Triggers = new List<GameTrigger> { new DuelCompletedTrigger() },
                        Actions = new List<GameAction>
                        {
                            new SetCaptureStatusAction
                            {
                                OfficerInstanceID = spy.InstanceID,
                                IsCaptured = true,
                                CaptorFactionInstanceID = defender.OwnerInstanceID,
                                CanEscape = false,
                            },
                        },
                    }
                );
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.99),
                movement
            );

            List<GameResult> results = commands.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured);
            Assert.IsNull(mission.GetParent());
            Assert.AreSame(planet, spy.GetParent());
            Assert.AreEqual(1, results.OfType<OfficerCaptureStateResult>().Count());
            Assert.IsEmpty(results.OfType<MissionCompletedResult>());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_ForcePairFoilsMission_RecordsDefendingFaction(bool beforeObjective)
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.IsMain = true;
            spy.ForceValue = 80;
            defender.IsMain = true;
            defender.ForceValue = 80;
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            if (!beforeObjective)
                game.MoveNode(
                    defender,
                    planet.GetChildren<Fleet>().Single().GetChildren<CapitalShip>().Single()
                );
            StubMission mission = new("empire", planet.InstanceID)
            {
                DetectionResolved = beforeObjective,
                MaxProgress = 1,
            };
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.99),
                movement
            );

            MissionCompletedResult completed = commands
                .ProcessMissionTick(game)
                .OfType<MissionCompletedResult>()
                .Single();

            Assert.AreEqual(MissionOutcome.Foiled, completed.Outcome);
            Assert.AreEqual(defender.OwnerInstanceID, completed.FoilingFactionInstanceID);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void InitiateMission_ForceDecoyUnavailableBeforeDeparture_TravelsOnlyWhenAvailable(
            bool injured,
            bool captured
        )
        {
            (
                GameRoot game,
                Planet target,
                Officer primary,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            Planet origin = primary.GetParentOfType<Planet>();
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            decoy.IsMain = true;
            decoy.ForceValue = 80;
            game.AttachNode(decoy, origin);
            defender.IsMain = true;
            defender.ForceValue = 80;
            Fleet fleet = target.GetChildren<Fleet>().Single();
            game.MoveNode(defender, fleet.GetChildren<CapitalShip>().Single());
            game.MoveNode(fleet, origin);
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            game.Config.DuelResolution.CombatCaptureAvoidance = new Dictionary<int, int>
            {
                { -1000, captured ? 0 : 100 },
            };
            game.Config.DuelResolution.MinimumInjuryChance = injured ? 100 : 0;
            game.Config.DuelResolution.InjuryBase = 1;
            game.Config.Recovery.MaxInjuryPoints = 100;
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 0;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            target.AddVisitor("empire");
            ObserveForceEncounters(game);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.99),
                movement
            );

            bool initiated = commands.InitiateMission(
                CreateContext(
                    EspionageMission.MissionTypeID,
                    new List<IMissionParticipant> { primary },
                    new List<IMissionParticipant> { decoy },
                    target
                )
            );

            Assert.IsTrue(initiated);
            Assert.AreEqual(injured, decoy.InjuryPoints > 0);
            Assert.AreEqual(captured, decoy.IsCaptured);
            bool available = !injured && !captured;
            Assert.AreEqual(1, game.EventRuntime.GetVariable("encounter.count"));
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            Assert.AreSame(available ? (ISceneNode)mission : origin, decoy.GetParent());
            Assert.AreEqual(available, mission.GetDecoyParticipants().Contains(decoy));
            Assert.AreEqual(available, decoy.Movement != null);
        }

        [Test]
        public void ProcessTick_SelectedForceEncounter_SkipsBetrayalBeforeResolvingPair()
        {
            (
                GameRoot game,
                Planet planet,
                Officer original,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            game.DeleteNode(original);
            Officer participant = EntityFactory.CreateOfficer(
                "participant",
                "empire",
                canBetray: true,
                loyalty: 0
            );
            participant.IsMain = true;
            participant.ForceValue = 80;
            defender.IsMain = true;
            defender.ForceValue = 80;
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            game.Config.DuelResolution.CombatCaptureAvoidance = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            game.Config.DuelResolution.MinimumInjuryChance = 0;
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 0;
            StubMission mission = new("empire", planet.InstanceID)
            {
                DetectionResolved = true,
                MaxProgress = 0,
            };
            game.AttachNode(mission, planet);
            game.AttachNode(participant, mission);
            ObserveForceEncounters(game);
            QueueRNG random = new(0.01, 0.99, 0.99, 0.99, 0.99, 0.75);
            MissionCommands commands = TestSystems.CreateMissionCommands(game, random, movement);

            commands.ProcessMissionTick(game);

            Assert.AreEqual(0.75, random.NextDouble());
            Assert.AreEqual("empire", participant.OwnerInstanceID);
            Assert.AreEqual(1, game.EventRuntime.GetVariable("encounter.count"));
        }

        [Test]
        public void ProcessTick_UninjuredForceDecoy_RemainsAssignedWithoutFoilingMission()
        {
            (
                GameRoot game,
                Planet planet,
                Officer primary,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            decoy.IsMain = true;
            decoy.ForceValue = 80;
            decoy.MissionReturnLocationInstanceID = primary.MissionReturnLocationInstanceID;
            defender.IsMain = true;
            defender.ForceValue = 80;
            game.MoveNode(
                defender,
                planet.GetChildren<Fleet>().Single().GetChildren<CapitalShip>().Single()
            );
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            game.Config.DuelResolution.CombatCaptureAvoidance = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            game.Config.DuelResolution.MinimumInjuryChance = 0;
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 0;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            StubMission mission = new("empire", planet.InstanceID) { MaxProgress = 5 };
            game.AttachNode(mission, planet);
            game.MoveNode(primary, mission);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);
            ObserveForceEncounters(game);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.99),
                movement
            );

            List<GameResult> results = commands.ProcessMissionTick(game);

            Assert.AreEqual(1, game.EventRuntime.GetVariable("encounter.count"));
            Assert.AreSame(mission, decoy.GetParent());
            Assert.Contains(decoy, mission.GetDecoyParticipants().ToList());
            Assert.IsFalse(decoy.IsCaptured);
            Assert.Zero(decoy.InjuryPoints);
            Assert.IsEmpty(results.OfType<MissionCompletedResult>());
        }

        [Test]
        public void ProcessTick_DefenderOnAnotherMission_PreservesInjuryAssignment()
        {
            (
                GameRoot game,
                Planet planet,
                Officer primary,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            primary.IsMain = true;
            primary.ForceValue = 80;
            defender.IsMain = true;
            defender.ForceValue = 80;
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            game.Config.DuelResolution.MinimumInjuryChance = 100;
            game.Config.DuelResolution.InjuryBase = 1;
            StubMission attackingMission = new("empire", planet.InstanceID)
            {
                DetectionResolved = true,
                MaxProgress = 0,
            };
            StubMission defendingMission = new("rebels", planet.InstanceID)
            {
                DetectionResolved = true,
                PreObjectiveEncounterResolved = true,
                MaxProgress = 100,
            };
            game.AttachNode(attackingMission, planet);
            game.AttachNode(defendingMission, planet);
            game.MoveNode(primary, attackingMission);
            game.MoveNode(defender, defendingMission);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0),
                movement
            );

            OfficerInjuredResult injury = commands
                .ProcessMissionTick(game)
                .OfType<OfficerInjuredResult>()
                .Single(result => result.Officer == defender);

            Assert.AreEqual(defendingMission.InstanceID, injury.MissionInstanceID);
            Assert.AreSame(defendingMission, injury.ParentAtInjury);
        }

        [Test]
        public void ProcessTick_ArrivalWithPlanetaryForceUser_DoesNotTriggerForceEncounter()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.IsForceSensitive = true;
            spy.IsForceEligible = true;
            spy.ForceValue = 100;
            defender.IsForceSensitive = true;
            defender.IsForceEligible = true;
            defender.ForceValue = 100;
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_ArrivalWithDetectionBlocker_DoesNotTriggerFleetForceEncounter()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.IsForceSensitive = true;
            spy.IsForceEligible = true;
            spy.ForceValue = 100;
            defender.IsForceSensitive = true;
            defender.IsForceEligible = true;
            defender.ForceValue = 100;
            game.MoveNode(
                defender,
                planet
                    .GetChildren<Fleet>()
                    .Single(fleet => fleet.InstanceID == "detection-fleet")
                    .GetChildren<CapitalShip>()
                    .Single()
            );
            planet.OwnerInstanceID = "empire";
            planet.EnergyCapacity = 1;
            game.AttachNode(
                new Building
                {
                    InstanceID = "detection-blocker",
                    OwnerInstanceID = "empire",
                    IsDetectionBlocker = true,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_ZeroForceRankParticipant_DoesNotTriggerForceEncounter()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.IsForceSensitive = true;
            spy.IsForceEligible = true;
            spy.ForceValue = 0;
            defender.IsForceSensitive = true;
            defender.IsForceEligible = true;
            defender.ForceValue = 80;
            game.MoveNode(
                defender,
                planet
                    .GetChildren<Fleet>()
                    .Single(fleet => fleet.InstanceID == "detection-fleet")
                    .GetChildren<CapitalShip>()
                    .Single()
            );
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_ForceRankDefenderBelowMinimum_DoesNotTriggerForceEncounter()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.IsForceSensitive = true;
            spy.IsForceEligible = true;
            spy.ForceValue = 1;
            defender.IsForceSensitive = true;
            defender.IsForceEligible = true;
            defender.ForceValue = 1;
            game.MoveNode(
                defender,
                planet
                    .GetChildren<Fleet>()
                    .Single(fleet => fleet.InstanceID == "detection-fleet")
                    .GetChildren<CapitalShip>()
                    .Single()
            );
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_ForceDefenderAssignedToAnotherMission_DoesNotTriggerForceEncounter()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();
            spy.ForceValue = 100;
            defender.ForceValue = 100;
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });

            StubMission defendingMission = new StubMission("rebels", planet.InstanceID);
            defendingMission.MaxProgress = 5;
            game.AttachNode(defendingMission, planet);
            game.MoveNode(defender, defendingMission);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(results.OfType<MissionCompletedResult>().Any());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_DecoyCheck_AlwaysUsesEspionage()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            Officer decoy = new Officer
            {
                InstanceID = "decoy",
                OwnerInstanceID = "empire",
                Ratings = new Dictionary<SkillRating, int>
                {
                    { SkillRating.Espionage, 0 },
                    { SkillRating.Combat, 200 },
                    { SkillRating.Diplomacy, 0 },
                    { SkillRating.Leadership, 0 },
                },
            };

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });

            SetDecoyTable(game, new Dictionary<int, int> { { -50, 0 }, { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured);
        }

        [Test]
        public void ProcessTick_HighDetectorRating_DecoyFails()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            // A high detector rating makes decoy probability very low.
            for (int i = 0; i < 5; i++)
            {
                Regiment regiment = new Regiment
                {
                    InstanceID = $"extra_r{i}",
                    OwnerInstanceID = "rebels",
                    DetectionRating = 50,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                game.AttachNode(regiment, planet);
            }

            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });

            SetDecoyTable(game, new Dictionary<int, int> { { -200, 0 }, { 200, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.IsTrue(
                spy.IsCaptured,
                "A high detector rating should make the decoy fail, allowing capture"
            );
        }

        [Test]
        public void ProcessTick_DetectionPicksOneRandomDecoy_NotAll()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            // Two decoys: one with Espionage=0 (will fail), one with Espionage=200 (would pass).
            // FixedRNG NextInt returns min (0), so first decoy is always picked.
            // If all decoys were checked, the second would save the spy.
            Officer weakDecoy = EntityFactory.CreateOfficer("decoy_weak", "empire");
            weakDecoy.SetBaseRating(SkillRating.Espionage, 0);

            Officer strongDecoy = EntityFactory.CreateOfficer("decoy_strong", "empire");
            strongDecoy.SetBaseRating(SkillRating.Espionage, 200);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });

            SetDecoyTable(game, new Dictionary<int, int> { { -50, 0 }, { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.AddDecoyParticipant(weakDecoy);
            mission.AddDecoyParticipant(strongDecoy);
            game.AttachNode(weakDecoy, mission);
            game.AttachNode(strongDecoy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.IsTrue(
                spy.IsCaptured,
                "Only one random decoy should be rolled, not all; weak decoy picked first should fail"
            );
        }

        [Test]
        public void ProcessTick_FailedDecoyEscapes_ReturnsSeparatelyAndCannotBeReused()
        {
            (GameRoot game, Planet planet, Officer spy, Starfighter _, MovementCommands movement) =
                BuildOrbitalDetectionScene();
            Officer escapedDecoy = EntityFactory.CreateOfficer("decoy_escaped", "empire");
            escapedDecoy.SetBaseRating(SkillRating.Espionage, 0);
            escapedDecoy.SetBaseRating(SkillRating.Combat, 200);
            escapedDecoy.MissionReturnLocationInstanceID = "empire-home";
            Officer remainingDecoy = EntityFactory.CreateOfficer("decoy_remaining", "empire");
            remainingDecoy.SetBaseRating(SkillRating.Espionage, 200);
            remainingDecoy.MissionReturnLocationInstanceID = "empire-home";

            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            SetDecoyTable(game, new Dictionary<int, int> { { -50, 0 }, { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.AddDecoyParticipant(escapedDecoy);
            mission.AddDecoyParticipant(remainingDecoy);
            game.AttachNode(escapedDecoy, mission);
            game.AttachNode(remainingDecoy, mission);
            BindTravelTrait(spy);
            int expectedReturnTicks = new MovementQueries(game).CalculateTransitTicks(
                escapedDecoy,
                planet,
                game.GetSceneNodeByInstanceID<Planet>("empire-home")
            );

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            system.ProcessMissionTick(game);

            Assert.AreEqual("empire-home", escapedDecoy.GetParent()?.InstanceID);
            Assert.IsNotNull(escapedDecoy.Movement);
            Assert.AreEqual(expectedReturnTicks, escapedDecoy.Movement.TransitTicks);
            Assert.AreSame(mission, remainingDecoy.GetParent());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_FailedDecoyEscapesAndMissionIsFoiled_ReturnsTogetherWithSharedSpeed(
            bool preObjective
        )
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Starfighter detector,
                MovementCommands movement
            ) = BuildOrbitalDetectionScene(planetOwnerId: "rebels");
            if (preObjective)
                game.MoveNode(detector, planet);
            game.Config.Movement.DistanceDivisor = 1;
            game.Config.Movement.DefaultPersonnelHyperdrive = 100;
            Planet home = game.GetSceneNodeByInstanceID<Planet>("empire-home");
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            decoy.MissionReturnParentInstanceID = home.InstanceID;
            decoy.MissionReturnLocationInstanceID = home.InstanceID;
            BindTravelTrait(decoy);
            int sharedTicks = new MovementQueries(game).CalculateTransitTicks(decoy, planet, home);
            int soloTicks = new MovementQueries(game).CalculateTransitTicks(spy, planet, home);
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = preObjective ? 1 : 5;
            mission.DetectionResolved = preObjective;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetDecoyTable(game, new Dictionary<int, int> { { -1000, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 100 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.AreEqual(
                MissionOutcome.Foiled,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
            Assert.AreSame(home, spy.GetParent());
            Assert.AreSame(home, decoy.GetParent());
            Assert.Less(sharedTicks, soloTicks);
            Assert.AreEqual(sharedTicks, spy.Movement.TransitTicks);
            Assert.AreEqual(sharedTicks, decoy.Movement.TransitTicks);
            Assert.AreEqual(spy.Movement.MovementGroupID, decoy.Movement.MovementGroupID);
        }

        [Test]
        public void ProcessTick_FoiledAtFriendlyPlanet_EscapedDecoyReturnsWhilePrimaryStays()
        {
            (GameRoot game, Planet planet, Officer spy, Starfighter _, MovementCommands movement) =
                BuildOrbitalDetectionScene();
            Planet home = game.GetSceneNodeByInstanceID<Planet>("empire-home");
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            decoy.MissionReturnParentInstanceID = home.InstanceID;
            decoy.MissionReturnLocationInstanceID = home.InstanceID;
            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetDecoyTable(game, new Dictionary<int, int> { { -1000, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 100 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);

            List<GameResult> results = TestSystems
                .CreateMissionCommands(game, new FixedRNG(0.01), movement)
                .ProcessMissionTick(game);

            Assert.AreEqual(
                MissionOutcome.Foiled,
                results.OfType<MissionCompletedResult>().Single().Outcome
            );
            Assert.AreSame(planet, spy.GetParent());
            Assert.IsNull(spy.Movement);
            Assert.AreSame(home, decoy.GetParent());
            Assert.IsNotNull(decoy.Movement);
        }

        [Test]
        public void ProcessTick_DetectorFoilsAfterSuccessfulDecoy_SparesSuccessfulDecoy()
        {
            (GameRoot game, Planet planet, Officer spy, Starfighter _, MovementCommands movement) =
                BuildOrbitalDetectionScene();
            Officer successfulDecoy = EntityFactory.CreateOfficer("successful-decoy", "empire");
            successfulDecoy.SetBaseRating(SkillRating.Espionage, 200);
            Officer failedDecoy = EntityFactory.CreateOfficer("failed-decoy", "empire");
            failedDecoy.SetBaseRating(SkillRating.Espionage, 0);

            StubMission mission = new StubMission("empire", planet.InstanceID);
            mission.MaxProgress = 5;
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetDecoyTable(game, new Dictionary<int, int> { { -50, 0 }, { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.AddDecoyParticipant(successfulDecoy);
            mission.AddDecoyParticipant(failedDecoy);
            game.AttachNode(successfulDecoy, mission);
            game.AttachNode(failedDecoy, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new SequenceRNG(intValues: new[] { 0, 1, 0, 0 }),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(failedDecoy.IsCaptured);
            Assert.IsFalse(successfulDecoy.IsCaptured);
            Assert.IsTrue(spy.IsCaptured);
            Assert.AreEqual(
                1,
                results
                    .OfType<OfficerCaptureStateResult>()
                    .Count(result =>
                        result.TargetOfficer == successfulDecoy
                        || result.TargetOfficer == failedDecoy
                    )
            );
        }

        [Test]
        public void ProcessTick_DetectionCapturesParticipant_CancelsMission()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            Officer secondSpy = EntityFactory.CreateOfficer("o2", "empire");

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            game.AttachNode(secondSpy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsNull(
                mission.GetParent(),
                "Mission should be torn down when any participant is captured"
            );
            Assert.IsTrue(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(r => r.Outcome == MissionOutcome.Foiled),
                "Should produce Foiled outcome when mission is canceled by detection"
            );
        }

        [Test]
        public void ProcessTick_DetectionWithSpecialForces_DestroysUnit()
        {
            (
                GameRoot game,
                Planet planet,
                Officer spy,
                Officer defender,
                MovementCommands movement
            ) = BuildDetectionScene();

            SpecialForces sf = new SpecialForces { InstanceID = "sf1", OwnerInstanceID = "empire" };
            sf.MissionReturnParentInstanceID = spy.MissionReturnParentInstanceID;
            sf.MissionReturnLocationInstanceID = spy.MissionReturnLocationInstanceID;

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            game.AttachNode(mission, planet);
            mission.AddChild(sf);
            sf.SetParent(mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsNull(sf.GetParent(), "SpecialForces should be detached when detected");
            Assert.IsTrue(
                results.Any(r =>
                    r is GameObjectDestroyedResult destroyed
                    && destroyed.Reason == UnitDestructionReason.Detection
                ),
                "Should produce GameObjectDestroyedResult for destroyed SpecialForces"
            );
        }

        [Test]
        public void ProcessTick_SpecialForcesEvadesDetector_IsNotDestroyed()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                MissionReturnParentInstanceID = spy.MissionReturnParentInstanceID,
                MissionReturnLocationInstanceID = spy.MissionReturnLocationInstanceID,
            };

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.AttachNode(specialForces, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.AreSame(
                specialForces,
                game.GetSceneNodeByInstanceID<SpecialForces>(specialForces.InstanceID)
            );
            Assert.IsFalse(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Any(result => result.DestroyedObject == specialForces)
            );
        }

        [Test]
        public void ProcessTick_OfficerEvadesDetector_EscapesAfterInjuryCheck()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            spy.IsMain = true;
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 100;
            game.Config.DuelResolution.MinimumInjuryChance = 100;
            game.Config.DuelResolution.InjuryBase = 1;
            game.Config.DuelResolution.InjurySecondaryRollMaximum = 0;
            game.Config.Recovery.MaxInjuryPoints = 100;

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(spy.IsCaptured);
            Assert.Greater(spy.InjuryPoints, 0);
            Assert.IsNotEmpty(results.OfType<OfficerInjuredResult>());
        }

        [Test]
        public void ProcessTick_MinorOfficerEvadesDetector_DiesAfterInjuryCheck()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            spy.IsMain = false;
            spy.GrowsForceOnMission = true;
            spy.IsForceEligible = true;
            spy.ForceValue = 10;
            game.Config.Jedi.ForceGrowthPerMission = 1;
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 100;
            game.Config.DuelResolution.MinimumInjuryChance = 100;
            game.Config.DuelResolution.InjuryBase = 1;
            game.Config.DuelResolution.InjurySecondaryRollMaximum = 0;
            game.Config.Recovery.MaxInjuryPoints = 100;
            game.Config.Assassination.KillProbability = 100;

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 100 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsKilled);
            Assert.IsFalse(spy.IsCaptured);
            Assert.Greater(spy.InjuryPoints, 0);
            Assert.IsNotEmpty(results.OfType<OfficerInjuredResult>());
            Assert.AreSame(mission, results.OfType<OfficerKilledResult>().Single().ParentAtDeath);
            ForceExperienceResult growth = results.OfType<ForceExperienceResult>().Single();
            Assert.AreSame(spy, growth.Officer);
            Assert.AreEqual(11, spy.ForceValue);
        }

        [Test]
        public void ProcessTick_OfficerFailsToEvadeDetector_CapturesAfterInjuryCheck()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            spy.IsMain = true;
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 100;
            game.Config.DuelResolution.MinimumInjuryChance = 100;
            game.Config.DuelResolution.InjuryBase = 1;
            game.Config.DuelResolution.InjurySecondaryRollMaximum = 0;
            game.Config.Recovery.MaxInjuryPoints = 100;
            game.Config.Assassination.KillProbability = 0;

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(spy.IsCaptured);
            Assert.Greater(spy.InjuryPoints, 0);
            Assert.IsNotEmpty(results.OfType<OfficerInjuredResult>());
        }

        [Test]
        public void ProcessTick_FailedDecoyCapture_DoesNotReuseDecoy()
        {
            (GameRoot game, Planet planet, Officer spy, Officer _, MovementCommands movement) =
                BuildDetectionScene();
            spy.IsMain = true;
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 100;
            game.Config.DuelResolution.MinimumInjuryChance = 100;
            game.Config.DuelResolution.InjuryBase = 1;
            game.Config.DuelResolution.InjurySecondaryRollMaximum = 0;
            game.Config.Recovery.MaxInjuryPoints = 100;
            game.Config.Assassination.KillProbability = 0;
            game.AttachNode(
                new Regiment
                {
                    InstanceID = "r2",
                    OwnerInstanceID = "rebels",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );

            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetDecoyTable(game, new Dictionary<int, int> { { -1000, 0 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(decoy.IsCaptured);
            Assert.IsFalse(decoy.IsKilled);
            Assert.AreSame(planet, decoy.GetParent());
            Assert.Greater(decoy.InjuryPoints, 0);
            Assert.IsNotEmpty(results.OfType<OfficerInjuredResult>());
            Assert.AreEqual(
                1,
                results
                    .OfType<OfficerCaptureStateResult>()
                    .Count(result => result.TargetOfficer == decoy && result.IsCaptured)
            );
            Assert.IsEmpty(results.OfType<OfficerAssassinatedResult>());
        }

        [Test]
        public void ProcessTick_FactionViewSabotageTargetMissingAtArrival_FailsAndTearsDown()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            Regiment regiment = EntityFactory.CreateRegiment("regiment", "rebels");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(regiment, targetPlanet);

            missions.InitiateMission(
                CreateContext(
                    SabotageMission.MissionTypeID,
                    participant,
                    targetPlanet,
                    selectedTarget: regiment
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            participant.Movement = null;
            game.DetachNode(regiment);

            List<GameResult> results = missions.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.TargetUnavailable, completed.CompletionReason);
            Assert.AreSame(origin, completed.ReturnDestination);
            Assert.AreEqual(0, game.GetSceneNodesByType<Mission>().Count);
        }

        [TestCase(ManufacturingStatus.Complete, true)]
        [TestCase(ManufacturingStatus.Delivering, false)]
        public void ProcessTick_PlanetDestroyerUnavailableOnArrival_ReportsTargetUnavailable(
            ManufacturingStatus status,
            bool fleetInTransit
        )
        {
            var (game, _, planet, participant, _, missions) = BuildOfficerTargetMissionScene(
                friendlyTarget: false,
                capturedTarget: false
            );
            CapitalShip ship = MissionSceneBuilder.AddPlanetDestroyer(game, planet, "rebels");
            Assert.IsTrue(
                missions.InitiateMission(
                    CreateContext(
                        MissionTypeIDs.DeathStarSabotage,
                        participant,
                        planet,
                        selectedTarget: ship
                    )
                )
            );
            ship.ManufacturingStatus = status;
            if (fleetInTransit)
                ship.GetParentOfType<Fleet>().Movement = TestMovement.Create(transitTicks: 10);
            participant.Movement = null;

            List<GameResult> results = missions.ProcessMissionTick(game);

            Assert.AreEqual(
                MissionCompletionReason.TargetUnavailable,
                results.OfType<MissionCompletedResult>().Single().CompletionReason
            );
        }

        [Test]
        public void ProcessTick_SabotageTargetBeginsConstructionBeforeArrival_FailsAndTearsDown()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            Regiment regiment = EntityFactory.CreateRegiment("regiment", "rebels");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(regiment, targetPlanet);
            missions.InitiateMission(
                CreateContext(
                    SabotageMission.MissionTypeID,
                    participant,
                    targetPlanet,
                    selectedTarget: regiment
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            participant.Movement = null;
            regiment.ManufacturingStatus = ManufacturingStatus.Building;

            List<GameResult> results = missions.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.TargetUnavailable, completed.CompletionReason);
            Assert.AreEqual(0, game.GetSceneNodesByType<Mission>().Count);
        }

        [Test]
        public void ProcessTick_AbductionTargetCapturedBeforeArrival_FailsAndTearsDown()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            missions.InitiateMission(
                CreateContext(
                    AbductionMission.MissionTypeID,
                    participant,
                    targetPlanet,
                    selectedTarget: target
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            participant.Movement = null;
            target.IsCaptured = true;

            List<GameResult> results = missions.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.TargetUnavailable, completed.CompletionReason);
            Assert.AreEqual(0, game.GetSceneNodesByType<Mission>().Count);
        }

        [Test]
        public void ProcessTick_AbductionTargetBeginsTransitBeforeArrival_FailsAndTearsDown()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            missions.InitiateMission(
                CreateContext(
                    AbductionMission.MissionTypeID,
                    participant,
                    targetPlanet,
                    selectedTarget: target
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            participant.Movement = null;
            target.Movement = TestMovement.Create();

            List<GameResult> results = missions.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.TargetUnavailable, completed.CompletionReason);
            Assert.AreEqual(0, game.GetSceneNodesByType<Mission>().Count);
        }

        [Test]
        public void ProcessTick_AbductionTargetMovedAfterFactionViewSnapshot_FailsAndTearsDown()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            Planet otherPlanet = new Planet
            {
                InstanceID = "other-planet",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PopularSupport = new Dictionary<string, int> { { "rebels", 50 } },
            };
            game.AttachNode(otherPlanet, targetPlanet.GetParent());

            Planet viewPlanet = new Planet { InstanceID = targetPlanet.InstanceID };
            Officer viewTarget = EntityFactory.CreateOfficer(target.InstanceID, "rebels");
            viewTarget.SetParent(viewPlanet);

            game.MoveNode(target, otherPlanet);

            bool created = missions.InitiateMission(
                CreateContext(
                    AbductionMission.MissionTypeID,
                    participant,
                    viewPlanet,
                    selectedTarget: viewTarget
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            participant.Movement = null;

            List<GameResult> results = missions.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.IsTrue(created);
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.TargetUnavailable, completed.CompletionReason);
            Assert.AreEqual(0, game.GetSceneNodesByType<Mission>().Count);
        }

        [Test]
        public void ProcessTick_TargetArrivesJustBeforeAssassinationTeam_MissionProceeds()
        {
            var (game, context, officer, decoy, movement, missions) = BuildTravelMissionScene();
            Planet targetPlanet = (Planet)context.Location;
            Planet viewPlanet = new Planet { InstanceID = targetPlanet.InstanceID };
            Officer viewTarget = EntityFactory.CreateOfficer("target", "rebels");
            viewTarget.SetParent(viewPlanet);
            context.MissionTypeID = AssassinationMission.MissionTypeID;
            context.Location = viewPlanet;
            context.SelectedTarget = viewTarget;

            Assert.IsTrue(missions.InitiateMission(context));
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            MovementTickProcessor travel = new(movement);
            int travelTicks = officer.Movement.TicksRemaining();
            Assert.Greater(travelTicks, 1);
            for (int tick = 1; tick < travelTicks; tick++)
            {
                travel.ProcessTick(game);
                Assert.IsEmpty(missions.ProcessMissionTick(game).OfType<MissionCompletedResult>());
            }
            Assert.AreEqual(0, mission.CurrentProgress);
            Assert.AreEqual(1, decoy.Movement.TicksRemaining());

            Officer target = EntityFactory.CreateOfficer(viewTarget.InstanceID, "rebels");
            game.AttachNode(target, targetPlanet);
            travel.ProcessTick(game);
            missions.ProcessMissionTick(game);

            Assert.IsFalse(mission.IsWaitingForParticipants());
            Assert.AreEqual(1, mission.CurrentProgress);
        }

        [Test]
        public void ProcessTick_TargetPlanetDestroyedDuringTravel_FailsImmediately()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            missions.InitiateMission(
                CreateContext(
                    AssassinationMission.MissionTypeID,
                    participant,
                    targetPlanet,
                    selectedTarget: target
                )
            );
            targetPlanet.IsDestroyed = true;

            List<GameResult> results = missions.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.TargetUnavailable, completed.CompletionReason);
            Assert.IsEmpty(game.GetSceneNodesByType<Mission>());
        }

        [Test]
        public void ProcessTick_AssassinationTargetCapturedBeforeArrival_FailsAndTearsDown()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            missions.InitiateMission(
                CreateContext(
                    AssassinationMission.MissionTypeID,
                    participant,
                    targetPlanet,
                    selectedTarget: target
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            participant.Movement = null;
            target.IsCaptured = true;

            List<GameResult> results = missions.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.TargetUnavailable, completed.CompletionReason);
            Assert.AreEqual(0, game.GetSceneNodesByType<Mission>().Count);
        }

        [Test]
        public void ProcessTick_RescueTargetFreedBeforeArrival_FailsAndTearsDown()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: true, capturedTarget: true);
            missions.InitiateMission(
                CreateContext(
                    RescueMission.MissionTypeID,
                    participant,
                    targetPlanet,
                    selectedTarget: target
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            participant.Movement = null;
            target.IsCaptured = false;

            List<GameResult> results = missions.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.TargetUnavailable, completed.CompletionReason);
            Assert.AreEqual(0, game.GetSceneNodesByType<Mission>().Count);
        }

        [Test]
        public void ProcessTick_CapturedParticipantWithDifferentCaptor_StaysOnMissionPlanet()
        {
            (GameRoot game, Planet missionPlanet, Officer officer, MovementCommands movement) =
                BuildScene(factionOwnsPlanet: true);
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            Planet rebelPlanet = new Planet
            {
                InstanceID = "rebel_planet",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int> { { "rebels", 50 } },
            };
            game.AttachNode(rebelPlanet, missionPlanet.GetParent());

            StubMission mission = CreateMission(game, missionPlanet, officer);
            game.MoveNode(officer, mission);
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "rebels";

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            system.ProcessMissionTick(game);

            Assert.AreEqual(
                missionPlanet,
                officer.GetParent(),
                "Captured participant should not be moved to a separate captor planet"
            );
        }

        [Test]
        public void ProcessTick_OfficerKilledResult_DisablesAndRetainsKilledOfficer()
        {
            (GameRoot game, Planet planet, Officer participant, MovementCommands movement) =
                BuildScene(factionOwnsPlanet: true);
            Officer target = EntityFactory.CreateOfficer("target", "empire");
            game.AttachNode(target, planet);
            OfficerKillingMission mission = new OfficerKillingMission(
                "empire",
                planet.InstanceID,
                participant,
                target
            );
            game.AttachNode(mission, planet);
            game.MoveNode(participant, mission);
            mission.MaxProgress = 0;
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsTrue(target.IsKilled);
            Assert.IsFalse(target.IsActive());
            Assert.AreSame(planet, results.OfType<OfficerKilledResult>().Single().ParentAtDeath);
            Assert.AreSame(
                target,
                game.GetSceneNodeByInstanceID<Officer>(target.InstanceID, includeDisabled: true)
            );
        }

        [Test]
        public void ProcessTick_ParticipantAttachedToMissionViaSceneGraph_DoesNotThrow()
        {
            // Regression: when BeginMission reparents an officer to the mission via
            // game.AttachNode, TearDownMission previously threw "cannot attach node because
            // it already has a parent" because it called AttachNode without DetachNode first.
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);

            // Simulate BeginMission: move officer to mission via scene graph (not SetParent).
            game.DetachNode(officer);
            game.AttachNode(officer, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            Assert.DoesNotThrow(() => system.ProcessMissionTick(game));
            Assert.AreEqual(
                planet,
                officer.GetParent(),
                "Officer should be reparented to the mission planet on teardown"
            );
        }

        [Test]
        public void ProcessTick_FriendlyLocation_ParticipantsRemainAtPlanet()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );

            Fleet fleet = new Fleet { InstanceID = "fleet1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            game.DetachNode(officer);
            game.AttachNode(officer, ship);

            StubMission mission = CreateMission(game, planet, officer);

            officer.MissionReturnParentInstanceID = ship.InstanceID;
            officer.MissionReturnLocationInstanceID = planet.InstanceID;
            game.DetachNode(officer);
            game.AttachNode(officer, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            system.ProcessMissionTick(game);

            Assert.AreEqual(
                planet,
                officer.GetParent(),
                "Officer should remain at a friendly mission location"
            );
        }

        [Test]
        public void ProcessTick_FriendlyUncolonizedLocation_RetainsOfficerLocally()
        {
            (GameRoot game, Planet origin, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            Planet missionPlanet = new Planet
            {
                InstanceID = "mission-planet",
                OwnerInstanceID = officer.OwnerInstanceID,
                IsColonized = false,
                PositionX = 100,
                PositionY = 0,
            };
            game.AttachNode(missionPlanet, origin.GetParent());
            StubMission mission = CreateMission(game, missionPlanet, officer);
            game.MoveNode(officer, mission);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.AreSame(missionPlanet, officer.GetParent());
            Assert.IsNull(officer.Movement);
            Assert.IsFalse(officer.IsCaptured);
            Assert.IsFalse(results.OfType<OfficerCaptureStateResult>().Any());
            Assert.IsNull(mission.GetParent());
        }

        [Test]
        public void ProcessTick_HostileLocation_OriginFleetMoved_ReturnsToRecordedShip()
        {
            (GameRoot game, Planet planetA, Officer officer, MovementCommands movement) =
                BuildScene(factionOwnsPlanet: true);
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector sectorB = new PlanetSector
            {
                InstanceID = "sector2",
                PositionX = 100,
                PositionY = 0,
            };
            game.AttachNode(sectorB, game.Galaxy);
            Planet planetB = new Planet
            {
                InstanceID = "p2",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int> { { "empire", 50 } },
            };
            game.AttachNode(planetB, sectorB);

            Fleet fleet = new Fleet { InstanceID = "fleet1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planetA);
            game.AttachNode(ship, fleet);

            game.DetachNode(officer);
            game.AttachNode(officer, ship);

            StubMission mission = CreateMission(game, planetA, officer);
            officer.MissionReturnParentInstanceID = ship.InstanceID;
            officer.MissionReturnLocationInstanceID = planetA.InstanceID;
            game.DetachNode(officer);
            game.AttachNode(officer, mission);

            // Fleet moves away from planet A to planet B while the mission is in progress.
            game.DetachNode(ship);
            game.DetachNode(fleet);
            game.AttachNode(fleet, planetB);
            game.AttachNode(ship, fleet);
            planetA.OwnerInstanceID = "rebels";

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.AreEqual(
                ship,
                officer.GetParent(),
                "Officer should return to its recorded ship when the origin fleet has moved"
            );
            Assert.AreSame(
                planetB,
                results.OfType<MissionCompletedResult>().Single().ReturnDestination
            );
        }

        [Test]
        public void ProcessTick_DiplomacyTargetCaptured_ReturnsOfficerToNearestFriendlyPlanet()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            Planet friendlyPlanet = new Planet
            {
                InstanceID = "friendly-planet",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
            };
            game.AttachNode(friendlyPlanet, planet.GetParent());
            planet.AddVisitor("empire");
            planet.SetPopularSupport("empire", 50);
            Mission mission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            game.AttachNode(mission, planet);
            mission.Initiate(0);
            officer.MissionReturnParentInstanceID = planet.InstanceID;
            officer.MissionReturnLocationInstanceID = planet.InstanceID;
            game.MoveNode(officer, mission);
            planet.OwnerInstanceID = "rebels";

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            List<GameResult> results = system.ProcessMissionTick(game);

            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.CaptorInstanceID);
            Assert.AreSame(friendlyPlanet, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.IsFalse(results.OfType<OfficerCaptureStateResult>().Any());
        }

        [Test]
        public void ProcessTick_CapturedParticipant_SkipsMovement()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            officer.SetParent(mission);
            officer.IsCaptured = true;

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            system.ProcessMissionTick(game);

            Assert.IsNull(
                officer.Movement,
                "Captured officer should not have movement queued during teardown"
            );
        }

        /// <summary>
        /// Ends a repeating espionage mission when its initial departure is foiled.
        /// </summary>
        [Test]
        public void InitiateMission_RepeatingEspionageFoiledOnDeparture_TerminatesBeforeTravel()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            game.AttachNode(sector, game.Galaxy);
            Planet origin = new Planet
            {
                InstanceID = "origin",
                OwnerInstanceID = "empire",
                IsColonized = true,
            };
            Planet target = new Planet
            {
                InstanceID = "target",
                OwnerInstanceID = "rebels",
                IsColonized = true,
            };
            game.AttachNode(origin, sector);
            game.AttachNode(target, sector);
            target.AddVisitor("empire");

            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            game.AttachNode(officer, origin);
            Fleet originFleet = new Fleet
            {
                InstanceID = "origin-fleet",
                OwnerInstanceID = "rebels",
            };
            game.AttachNode(originFleet, origin);
            CapitalShip originShip = new CapitalShip
            {
                InstanceID = "origin-ship",
                OwnerInstanceID = "rebels",
                StarfighterCapacity = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(originShip, originFleet);
            game.AttachNode(
                new Starfighter
                {
                    InstanceID = "origin-detector",
                    OwnerInstanceID = "rebels",
                    DetectionRating = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                originShip
            );
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 50 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 0 } });
            DisableCaptureEvasionInjury(game);
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = new List<GameResult>();
            system.ResultsProduced += results.AddRange;
            bool initiated = system.InitiateMission(
                CreateContext(EspionageMission.MissionTypeID, officer, target, isRepeating: true)
            );

            Assert.IsTrue(initiated);
            Assert.AreSame(origin, officer.GetParent());
            Assert.IsNull(officer.Movement);
            Assert.IsFalse(game.GetSceneNodesByType<Mission>().Any());
            OfficerCaptureStateResult capture = results
                .OfType<OfficerCaptureStateResult>()
                .Single();
            MissionCompletedResult completed = results
                .OfType<MissionCompletedResult>()
                .Single(result => result.Outcome == MissionOutcome.Foiled);
            Assert.AreEqual(completed.MissionInstanceID, capture.MissionInstanceID);
            Assert.IsFalse(completed.CanContinue);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InitiateMission_RepeatingEspionageWithHostileGarrison_ChecksSurfaceSpiesOnly(
            bool aboardShip
        )
        {
            var (game, origin, officer, _, movement) = BuildDetectionScene();
            Planet target = officer.GetParentOfType<Planet>();
            target.AddVisitor("empire");
            game.DeleteNode(origin.GetChildren<Fleet>().Single());
            SpecialForces spies = new SpecialForces
            {
                InstanceID = "spies",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                AllowedMissionTypeIDs = new List<string> { EspionageMission.MissionTypeID },
            };
            if (aboardShip)
            {
                Fleet fleet = EntityFactory.CreateFleet("departure-fleet", "empire");
                CapitalShip ship = new CapitalShip
                {
                    InstanceID = "departure-ship",
                    OwnerInstanceID = "empire",
                    RegimentCapacity = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                game.AttachNode(fleet, origin);
                game.AttachNode(ship, fleet);
                game.AttachNode(spies, ship);
            }
            else
            {
                origin.OwnerInstanceID = "empire";
                game.AttachNode(spies, origin);
                origin.OwnerInstanceID = "rebels";
            }

            SetFoilTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -1000, 100 } });
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );
            List<GameResult> results = new();
            system.ResultsProduced += results.AddRange;

            Assert.IsTrue(
                system.InitiateMission(
                    CreateContext(EspionageMission.MissionTypeID, spies, target, isRepeating: true)
                )
            );

            Assert.AreEqual(
                aboardShip,
                spies.Movement?.DestinationPlanetInstanceID == target.InstanceID
            );
            Assert.AreEqual(
                !aboardShip,
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
        }

        [Test]
        public void InitiateMission_HostileForceUserOnMission_DoesNotFoilBeforeTravel()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            game.AttachNode(sector, game.Galaxy);
            Planet origin = new Planet
            {
                InstanceID = "origin",
                OwnerInstanceID = "empire",
                IsColonized = true,
            };
            Planet target = new Planet
            {
                InstanceID = "target",
                OwnerInstanceID = "rebels",
                IsColonized = true,
            };
            game.AttachNode(origin, sector);
            game.AttachNode(target, sector);

            Officer participant = EntityFactory.CreateOfficer("participant", "empire");
            participant.IsForceSensitive = true;
            participant.IsForceEligible = true;
            participant.ForceValue = 1;
            game.AttachNode(participant, origin);
            StubMission hostileMission = new StubMission("rebels", origin.InstanceID);
            hostileMission.InstanceID = "hostile-mission";
            game.AttachNode(hostileMission, origin);
            Officer defender = EntityFactory.CreateOfficer("defender", "rebels");
            defender.IsForceSensitive = true;
            defender.IsForceEligible = true;
            defender.ForceValue = 60;
            game.AttachNode(defender, hostileMission);
            Regiment sabotageTarget = CreateCompletedRegiment("target-regiment", "rebels");
            game.AttachNode(sabotageTarget, target);
            game.Config.Jedi.EncounterProbabilityOffset = 100;
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );

            List<GameResult> results = new List<GameResult>();
            system.ResultsProduced += results.AddRange;
            bool initiated = system.InitiateMission(
                CreateContext(
                    SabotageMission.MissionTypeID,
                    participant,
                    target,
                    selectedTarget: sabotageTarget
                )
            );

            Assert.IsTrue(initiated);
            Assert.IsInstanceOf<SabotageMission>(participant.GetParent());
            Assert.IsNotNull(participant.Movement);
            Assert.IsFalse(
                results
                    .OfType<MissionCompletedResult>()
                    .Any(result => result.Outcome == MissionOutcome.Foiled)
            );
        }

        [Test]
        public void InitiateMission_ParticipantAssigned_SetsParticipantParentToMission()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.Galaxy);

            Planet empirePlanet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(empirePlanet, sector);

            Planet targetPlanet = new Planet
            {
                InstanceID = "p2",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
            };
            game.AttachNode(targetPlanet, sector);

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            game.AttachNode(officer, empirePlanet);
            Regiment sabotageTarget = CreateCompletedRegiment("r1", "rebels");
            game.AttachNode(sabotageTarget, targetPlanet);

            FogOfWarCommands fog = new FogOfWarCommands(game);
            MovementCommands movement = new MovementCommands(
                game,
                fog,
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands missionSystem = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            missionSystem.InitiateMission(
                CreateContext(
                    SabotageMission.MissionTypeID,
                    officer,
                    targetPlanet,
                    selectedTarget: sabotageTarget
                )
            );

            Mission mission = game.GetSceneNodesByType<Mission>().FirstOrDefault();
            Assert.IsNotNull(mission, "Mission should be created");
            Assert.AreEqual(
                mission,
                officer.GetParent(),
                "Participant should be parented to the mission after BeginMission"
            );
            Assert.AreEqual(empirePlanet.InstanceID, officer.MissionReturnParentInstanceID);
            Assert.AreEqual(empirePlanet.InstanceID, officer.MissionReturnLocationInstanceID);
        }

        [Test]
        public void InitiateMission_AssignedParticipant_IsOnMission()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.Galaxy);

            Planet empirePlanet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(empirePlanet, sector);

            Planet targetPlanet = new Planet
            {
                InstanceID = "p2",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
            };
            game.AttachNode(targetPlanet, sector);

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            game.AttachNode(officer, empirePlanet);
            Regiment sabotageTarget = CreateCompletedRegiment("r1", "rebels");
            game.AttachNode(sabotageTarget, targetPlanet);

            FogOfWarCommands fog = new FogOfWarCommands(game);
            MovementCommands movement = new MovementCommands(
                game,
                fog,
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands missionSystem = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            missionSystem.InitiateMission(
                CreateContext(
                    SabotageMission.MissionTypeID,
                    officer,
                    targetPlanet,
                    selectedTarget: sabotageTarget
                )
            );

            Assert.IsTrue(
                officer.IsOnMission(),
                "Officer should report IsOnMission after BeginMission"
            );
        }

        [Test]
        public void ProcessTick_WithCompletedMission_ReturnsMissionCompletedResult()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            while (!mission.IsComplete())
                mission.IncrementProgress();

            IReadOnlyList<GameResult> results = new MissionTickProcessor(
                TestSystems.GetMissionResolver(system)
            ).ProcessTick(game);

            Assert.IsTrue(
                results.Any(r => r is MissionCompletedResult),
                "ProcessTick should aggregate results from all missions and include MissionCompletedResult"
            );
        }

        [Test]
        public void ProcessTick_RecruitmentMissionsExhaustCandidates_ReturnsOneRecruitmentExhaustedResult()
        {
            (GameRoot game, Planet planet, Officer firstOfficer, MovementCommands movement) =
                BuildScene(factionOwnsPlanet: true);
            Faction faction = game.GetFactions().Single(faction => faction.InstanceID == "empire");
            firstOfficer.IsMain = true;
            Officer secondOfficer = EntityFactory.CreateOfficer("o2", "empire");
            secondOfficer.IsMain = true;
            game.AttachNode(secondOfficer, planet);

            Officer firstTarget = EntityFactory.CreateOfficer("target1", "rebels");
            firstTarget.RecruitingFactionInstanceIDs = new List<string> { "empire" };
            Officer secondTarget = EntityFactory.CreateOfficer("target2", "rebels");
            secondTarget.RecruitingFactionInstanceIDs = new List<string> { "empire" };
            game.GetUnrecruitedOfficers().Add(firstTarget);
            game.GetUnrecruitedOfficers().Add(secondTarget);

            Mission firstMission = MissionTestFactory.TryCreate(
                RecruitmentMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { firstOfficer }
            );
            Mission secondMission = MissionTestFactory.TryCreate(
                RecruitmentMission.MissionTypeID,
                game,
                "empire",
                planet,
                new List<IMissionParticipant> { secondOfficer }
            );
            game.AttachNode(firstMission, planet);
            game.AttachNode(secondMission, planet);
            game.DetachNode(firstOfficer);
            game.DetachNode(secondOfficer);
            game.AttachNode(firstOfficer, firstMission);
            game.AttachNode(secondOfficer, secondMission);
            firstMission.Initiate(0);
            secondMission.Initiate(0);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.0),
                movement
            );
            IReadOnlyList<GameResult> results = new MissionTickProcessor(
                TestSystems.GetMissionResolver(system)
            ).ProcessTick(game);

            RecruitmentExhaustedResult exhausted = results
                .OfType<RecruitmentExhaustedResult>()
                .Single();
            Assert.AreEqual(faction, exhausted.Faction);
            Assert.AreEqual(planet, exhausted.Planet);
        }

        [Test]
        public void ProcessTick_WithSpecialForcesParticipant_AppearsInParticipants()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );

            SpecialForces sf = new SpecialForces
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                Movement = null,
            };

            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.AttachNode(sf, mission);

            while (!mission.IsComplete())
                mission.IncrementProgress();

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            List<GameResult> results = system.ProcessMissionTick(game);
            MissionCompletedResult completedResult = results
                .OfType<MissionCompletedResult>()
                .First();

            Assert.IsTrue(
                completedResult.Participants.Any(p => p.InstanceID == "sf1"),
                "SpecialForces participant must appear in Participants"
            );
        }

        [Test]
        public void ProcessTick_WithDecoyParticipant_DecoyAppearsInParticipants()
        {
            // Both main and decoy participants should appear in MissionCompletedResult.Participants.
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );

            Officer decoy = new Officer
            {
                InstanceID = "o2",
                DisplayName = "o2",
                OwnerInstanceID = "empire",
                Movement = null,
            };

            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.MoveNode(officer, mission);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);

            while (!mission.IsComplete())
                mission.IncrementProgress();

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            List<GameResult> results = system.ProcessMissionTick(game);
            MissionCompletedResult completedResult = results
                .OfType<MissionCompletedResult>()
                .First();

            Assert.IsTrue(
                completedResult.Participants.Any(p => p.InstanceID == "o2"),
                "Decoy must appear in Participants"
            );
        }

        [Test]
        public void AbortMission_ActiveMission_ReturnsParticipantAndDetachesMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            mission.Initiate(1);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            bool aborted = system.AbortMission(mission.InstanceID);

            Assert.IsTrue(aborted);
            Assert.AreEqual(planet, officer.GetParent());
            Assert.IsNull(mission.GetParent());
        }

        [Test]
        public void AbortMissions_ActiveMissionSelection_AbortsEveryMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            Officer secondOfficer = new Officer { InstanceID = "o2", OwnerInstanceID = "empire" };
            game.AttachNode(secondOfficer, planet);
            StubMission firstMission = CreateMission(game, planet, officer);
            StubMission secondMission = CreateMission(game, planet, secondOfficer);
            game.MoveNode(officer, firstMission);
            game.MoveNode(secondOfficer, secondMission);
            firstMission.Initiate(1);
            secondMission.Initiate(1);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            bool aborted = system.AbortMissions(
                new[] { firstMission.InstanceID, secondMission.InstanceID }
            );

            Assert.IsTrue(aborted);
            Assert.AreEqual(planet, officer.GetParent());
            Assert.AreEqual(planet, secondOfficer.GetParent());
            Assert.IsNull(firstMission.GetParent());
            Assert.IsNull(secondMission.GetParent());
        }

        [Test]
        public void AbortMissions_SelectionContainsMissingMission_PreservesEveryMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            mission.Initiate(1);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            bool aborted = system.AbortMissions(new[] { mission.InstanceID, "missing" });

            Assert.IsFalse(aborted);
            Assert.AreEqual(planet, mission.GetParent());
            Assert.AreEqual(mission, officer.GetParent());
        }

        [Test]
        public void AbortMission_ParticipantInTransit_ReturnsParticipantToOrigin()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            officer.Movement = TestMovement.Create(transitTicks: 10);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            bool aborted = system.AbortMission(mission.InstanceID);

            Assert.IsTrue(aborted);
            Assert.AreEqual(planet, officer.GetParent());
            Assert.IsNull(mission.GetParent());
        }

        /// <summary>
        /// Verifies abort capture is published at its original tick and never replayed by ticking.
        /// </summary>
        [Test]
        public void AbortMission_StrandedOfficer_PublishesCaptureImmediatelyOnce()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            planet.OwnerInstanceID = "captor";
            game.GetFactions().Add(new Faction { InstanceID = "captor" });
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            game.CurrentTick = 42;
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new SequenceRNG(intValues: new[] { 48 }),
                movement
            );

            List<GameResult> results = new List<GameResult>();
            system.ResultsProduced += results.AddRange;
            Assert.IsTrue(system.AbortMission(mission.InstanceID));
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsNull(mission.GetParent());

            OfficerCaptureStateResult capture = results
                .OfType<OfficerCaptureStateResult>()
                .Single();
            Assert.AreSame(officer, capture.TargetOfficer);
            Assert.AreEqual(42, capture.Tick);
            Assert.AreEqual(90, officer.NextEscapeAttemptTick);
            Assert.AreEqual(mission.InstanceID, capture.MissionInstanceID);
            Assert.IsEmpty(
                new MissionTickProcessor(TestSystems.GetMissionResolver(system)).ProcessTick(game)
            );
        }

        [Test]
        public void InitiateMission_ResearchWithDiscipline_AttachesResearchMissionToPlanet()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            officer.FacilityResearch = 1;
            AddResearchFacilities(game, planet);
            FogOfWarCommands fog = new FogOfWarCommands(game);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            system.InitiateMission(
                CreateContext(
                    ResearchMission.MissionTypeID,
                    officer,
                    planet,
                    discipline: ResearchDiscipline.FacilityDesign
                )
            );

            Mission mission = game.GetSceneNodesByType<Mission>().FirstOrDefault();
            Assert.IsNotNull(mission, "Research mission should be created and attached");
            Assert.AreEqual(
                ResearchDiscipline.FacilityDesign,
                ((ResearchMission)mission).Discipline
            );
            Assert.AreEqual(planet, mission.GetParent());
        }

        [Test]
        public void ProcessTick_ResearchFacilityRemoved_FailsWithNoResearchFacilities()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            officer.FacilityResearch = 1;
            AddResearchFacilities(game, planet);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            Assert.IsTrue(
                system.InitiateMission(
                    CreateContext(
                        ResearchMission.MissionTypeID,
                        officer,
                        planet,
                        discipline: ResearchDiscipline.FacilityDesign
                    )
                )
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            Building constructionYard = planet
                .GetProductionFacilities(ManufacturingType.Building)
                .Single();
            game.DetachNode(constructionYard);

            List<GameResult> results = system.ProcessMissionTick(game);

            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(
                MissionCompletionReason.NoResearchFacilities,
                completed.CompletionReason
            );
            Assert.IsEmpty(game.GetSceneNodesByType<Mission>());
        }

        /// <summary>
        /// Verifies starting a mission publishes its start result without requiring a tick.
        /// </summary>
        [Test]
        public void InitiateMission_StartedMission_PublishesMissionStartedResultImmediately()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            officer.FacilityResearch = 1;
            AddResearchFacilities(game, planet);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            List<GameResult> results = new List<GameResult>();
            commands.ResultsProduced += results.AddRange;
            bool initiated = commands.InitiateMission(
                CreateContext(
                    ResearchMission.MissionTypeID,
                    officer,
                    planet,
                    discipline: ResearchDiscipline.FacilityDesign
                )
            );

            Assert.IsTrue(initiated);
            MissionStartedResult started = results.OfType<MissionStartedResult>().Single();
            Assert.AreEqual(ResearchMission.MissionTypeID, started.MissionTypeID);
            Assert.AreSame(planet, started.Location);
            Assert.AreSame(started.Mission, game.GetSceneNodesByType<Mission>().Single());
            Assert.AreEqual(new[] { officer }, started.Participants);
        }

        [Test]
        public void InitiateMission_CommandingOfficer_ClearsCommandRank()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            officer.FacilityResearch = 1;
            officer.CurrentRank = OfficerRank.Commander;
            AddResearchFacilities(game, planet);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            List<GameResult> rankResults = new List<GameResult>();
            TestSystems.GetPersonnelCommands(commands).ResultsProduced += results =>
                rankResults.AddRange(results);

            bool initiated = commands.InitiateMission(
                CreateContext(
                    ResearchMission.MissionTypeID,
                    officer,
                    planet,
                    discipline: ResearchDiscipline.FacilityDesign
                )
            );

            Assert.IsTrue(initiated);
            Assert.AreEqual(OfficerRank.None, officer.CurrentRank);
            OfficerRankChangedResult rankChanged = rankResults
                .OfType<OfficerRankChangedResult>()
                .Single();
            Assert.AreEqual(OfficerRank.None, rankChanged.Rank);
            Assert.AreEqual(OfficerRank.Commander, rankChanged.PreviousRank);
            Assert.IsNull(rankResults.OfType<OfficerCommandChangedResult>().Single().CommandTarget);
        }

        [Test]
        public void InitiateMission_ExhaustedResearch_ReturnsFalse()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            officer.ShipResearch = 1;
            AddResearchFacilities(game, planet);
            game.GetFactions().Single().ResearchCatalog[ResearchDiscipline.ShipDesign] =
                new List<ResearchCatalogEntry>();
            MissionCommands missions = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            bool initiated = missions.InitiateMission(
                CreateContext(
                    ResearchMission.MissionTypeID,
                    officer,
                    planet,
                    discipline: ResearchDiscipline.ShipDesign
                )
            );

            Assert.IsFalse(initiated);
            Assert.IsEmpty(game.GetSceneNodesByType<Mission>());
        }

        [TestCase(GameDifficulty.Easy, 0, 5)]
        [TestCase(GameDifficulty.Medium, 0, 5)]
        [TestCase(GameDifficulty.Hard, 50, 4)]
        [TestCase(GameDifficulty.Hard, int.MaxValue, 1)]
        public void InitiateMission_AIFaction_AppliesExecutionSpeedIncrease(
            GameDifficulty difficulty,
            int increasePercent,
            int expectedTicks
        )
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            game.Summary = new GameSummary { Difficulty = difficulty, PlayerFactionID = "empire" };
            game.SetFactionController("empire", "player", PlayerControllerType.AI);
            planet.AddVisitor("empire");
            game.Config.DifficultyModifiers[difficulty] = new DifficultyModifiers
            {
                MissionExecutionSpeedIncreasePercent = increasePercent,
            };
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            bool created = system.InitiateMission(
                CreateContext(DiplomacyMission.MissionTypeID, officer, planet)
            );

            Assert.IsTrue(created);
            Assert.AreEqual(
                expectedTicks,
                game.GetSceneNodesByType<DiplomacyMission>().Single().MaxProgress
            );
        }

        [Test]
        public void InitiateMission_HumanFaction_DoesNotApplyExecutionSpeedIncrease()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            game.Summary = new GameSummary
            {
                Difficulty = GameDifficulty.Hard,
                PlayerFactionID = "empire",
            };
            game.SetFactionController("empire", "player", PlayerControllerType.Human);
            planet.AddVisitor("empire");
            game.Config.DifficultyModifiers[GameDifficulty.Hard] = new DifficultyModifiers
            {
                MissionExecutionSpeedIncreasePercent = 50,
            };
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            bool created = system.InitiateMission(
                CreateContext(DiplomacyMission.MissionTypeID, officer, planet)
            );

            Assert.IsTrue(created);
            Assert.AreEqual(5, game.GetSceneNodesByType<DiplomacyMission>().Single().MaxProgress);
        }

        [TestCase(0, 60)]
        [TestCase(30, 90)]
        public void InitiateMission_JediTraining_UsesConfiguredExecutionRange(
            int rolledSpread,
            int expectedTicks
        )
        {
            (GameRoot game, Planet planet, Officer trainer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            trainer.IsForceSensitive = true;
            trainer.IsJediTrainer = true;
            trainer.IsForceEligible = true;
            trainer.ForceValue = 120;
            Officer student = EntityFactory.CreateOfficer("student", "empire");
            student.IsForceSensitive = true;
            student.IsForceEligible = true;
            student.ForceValue = 40;
            game.AttachNode(student, planet);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new SequenceRNG(intValues: new[] { rolledSpread }),
                movement
            );

            bool created = system.InitiateMission(
                CreateContext(
                    JediTrainingMission.MissionTypeID,
                    new List<IMissionParticipant> { trainer, student },
                    new List<IMissionParticipant>(),
                    planet
                )
            );

            Assert.IsTrue(created);
            Assert.AreEqual(
                expectedTicks,
                game.GetSceneNodesByType<JediTrainingMission>().Single().MaxProgress
            );
        }

        [Test]
        public void InitiateMission_WithFactionViewObjects_UsesLiveSceneGraphNodes()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            Regiment regiment = CreateCompletedRegiment("regiment", "rebels");
            game.AttachNode(regiment, targetPlanet);
            Planet viewPlanet = new Planet { InstanceID = targetPlanet.InstanceID };
            Officer viewParticipant = EntityFactory.CreateOfficer(participant.InstanceID, "empire");
            Regiment viewRegiment = CreateCompletedRegiment(regiment.InstanceID, "rebels");
            viewRegiment.SetParent(viewPlanet);

            bool created = missions.InitiateMission(
                CreateContext(
                    SabotageMission.MissionTypeID,
                    new List<IMissionParticipant> { viewParticipant },
                    new List<IMissionParticipant>(),
                    viewPlanet,
                    selectedTarget: viewRegiment
                )
            );

            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            Assert.IsTrue(created);
            Assert.AreEqual(targetPlanet, mission.GetParent());
            Assert.AreEqual(participant, mission.GetMainParticipants().Single());
        }

        [Test]
        public void InitiateMission_EnemyRegimentFactionViewTarget_AttachesToLivePlanet()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            Regiment regiment = EntityFactory.CreateRegiment("regiment", "rebels");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(regiment, targetPlanet);
            Planet viewPlanet = new Planet { InstanceID = targetPlanet.InstanceID };
            Regiment viewRegiment = EntityFactory.CreateRegiment(regiment.InstanceID, "rebels");
            viewRegiment.ManufacturingStatus = ManufacturingStatus.Complete;
            viewRegiment.SetParent(viewPlanet);

            bool created = missions.InitiateMission(
                CreateContext(
                    SabotageMission.MissionTypeID,
                    participant,
                    viewPlanet,
                    selectedTarget: viewRegiment
                )
            );

            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            Assert.IsTrue(created);
            Assert.AreEqual(targetPlanet, mission.GetParent());
            Assert.AreEqual(targetPlanet.InstanceID, mission.LocationInstanceID);
            Assert.AreEqual(
                regiment.InstanceID,
                ((SabotageMission)mission).SabotageTargetInstanceID
            );
        }

        [Test]
        public void InitiateMission_EnemyOfficerFactionViewTarget_AttachesToLivePlanet()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            Planet viewPlanet = new Planet { InstanceID = targetPlanet.InstanceID };
            Officer viewTarget = EntityFactory.CreateOfficer(target.InstanceID, "rebels");
            viewTarget.SetParent(viewPlanet);

            bool created = missions.InitiateMission(
                CreateContext(
                    AbductionMission.MissionTypeID,
                    participant,
                    viewPlanet,
                    selectedTarget: viewTarget
                )
            );

            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            Assert.IsTrue(created);
            Assert.AreEqual(targetPlanet, mission.GetParent());
            Assert.AreEqual(target.InstanceID, ((AbductionMission)mission).TargetOfficerInstanceID);
        }

        [TestCase(SabotageMission.MissionTypeID)]
        [TestCase(AbductionMission.MissionTypeID)]
        [TestCase(AssassinationMission.MissionTypeID)]
        [TestCase(RescueMission.MissionTypeID)]
        public void InitiateMission_AssumedArrivedTarget_FailsOnlyWhenTeamFindsItMissing(
            string missionTypeID
        )
        {
            bool rescue = missionTypeID == RescueMission.MissionTypeID;
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: rescue, capturedTarget: rescue);
            IMovable movingTarget = target;
            if (missionTypeID == SabotageMission.MissionTypeID)
            {
                Regiment regiment = EntityFactory.CreateRegiment("regiment", "rebels");
                regiment.ManufacturingStatus = ManufacturingStatus.Delivering;
                game.AttachNode(regiment, targetPlanet);
                movingTarget = regiment;
            }
            movingTarget.Movement = TestMovement.Create(transitTicks: 20, ticksElapsed: 15);
            Faction observer = game.GetFactionByOwnerInstanceID("empire");
            new FogOfWarRecorder().RecordEspionageSnapshot(
                observer,
                targetPlanet,
                targetPlanet.GetParentOfType<PlanetSector>(),
                10
            );
            game.CurrentTick = 14;
            FogOfWarQueries visibility = new(game);
            Planet beforeArrival = visibility
                .BuildFactionView(observer)
                .GetChildren<Planet>(recursive: true)
                .Single(planet => planet.InstanceID == targetPlanet.InstanceID);
            Assert.IsFalse(
                new MissionQueries(game).CanCreateMission(
                    CreateContext(
                        missionTypeID,
                        participant,
                        beforeArrival,
                        selectedTarget: beforeArrival
                            .GetChildren<IMovable>(recursive: true)
                            .Single(unit => unit.InstanceID == movingTarget.InstanceID)
                    )
                )
            );
            game.DetachNode(movingTarget);
            game.CurrentTick = 15;
            Planet arrived = visibility
                .BuildFactionView(observer)
                .GetChildren<Planet>(recursive: true)
                .Single(planet => planet.InstanceID == targetPlanet.InstanceID);

            bool created = missions.InitiateMission(
                CreateContext(
                    missionTypeID,
                    participant,
                    arrived,
                    selectedTarget: arrived
                        .GetChildren<IMovable>(recursive: true)
                        .Single(unit => unit.InstanceID == movingTarget.InstanceID)
                )
            );
            Assert.IsTrue(created);
            Assert.IsNotNull(participant.Movement);
            Assert.IsEmpty(missions.ProcessMissionTick(game).OfType<MissionCompletedResult>());
            Assert.IsTrue(game.GetSceneNodesByType<Mission>().Single().IsWaitingForParticipants());

            participant.Movement = null;
            List<GameResult> results = missions.ProcessMissionTick(game);
            MissionCompletedResult completed = results.OfType<MissionCompletedResult>().Single();
            Assert.AreEqual(MissionOutcome.Failed, completed.Outcome);
            Assert.AreEqual(MissionCompletionReason.TargetUnavailable, completed.CompletionReason);
            Assert.IsEmpty(game.GetSceneNodesByType<Mission>());
            Assert.IsNotNull(movingTarget.Movement);
        }

        [Test]
        public void InitiateMission_StaleCompletedViewTarget_CreatesMissionFromObservedState()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            Regiment liveRegiment = EntityFactory.CreateRegiment("regiment", "rebels");
            liveRegiment.ManufacturingStatus = ManufacturingStatus.Building;
            game.AttachNode(liveRegiment, targetPlanet);

            Planet viewPlanet = new Planet { InstanceID = targetPlanet.InstanceID };
            Regiment viewRegiment = EntityFactory.CreateRegiment(liveRegiment.InstanceID, "rebels");
            viewRegiment.ManufacturingStatus = ManufacturingStatus.Complete;
            viewRegiment.SetParent(viewPlanet);

            bool created = missions.InitiateMission(
                CreateContext(
                    SabotageMission.MissionTypeID,
                    participant,
                    viewPlanet,
                    selectedTarget: viewRegiment
                )
            );

            Assert.IsTrue(created);
            Assert.AreEqual(1, game.GetSceneNodesByType<Mission>().Count);
        }

        [Test]
        public void InitiateMission_IneligibleSelectedTarget_ReturnsFalse()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);

            bool created = missions.InitiateMission(
                CreateContext(
                    SabotageMission.MissionTypeID,
                    participant,
                    targetPlanet,
                    selectedTarget: target
                )
            );

            Assert.IsFalse(created);
            Assert.AreEqual(0, game.GetSceneNodesByType<Mission>().Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InitiateMission_FleetAtDifferentPlanetThanSabotageTarget_ReturnsFalse(
            bool planetDestroyer
        )
        {
            var (game, origin, planet, officer, _, missions) = BuildOfficerTargetMissionScene(
                friendlyTarget: false,
                capturedTarget: false
            );
            Fleet location = EntityFactory.CreateFleet("other-fleet", "rebels");
            game.AttachNode(location, origin);
            CapitalShip ship = MissionSceneBuilder.AddPlanetDestroyer(game, planet, "rebels");
            ship.CanDestroyPlanets = planetDestroyer;
            string missionTypeID = planetDestroyer
                ? MissionTypeIDs.DeathStarSabotage
                : MissionTypeIDs.Sabotage;

            bool started = missions.InitiateMission(
                CreateContext(missionTypeID, officer, location, selectedTarget: ship)
            );

            Assert.IsFalse(started);
            Assert.IsEmpty(game.GetSceneNodesByType<Mission>());
            Assert.AreSame(origin, officer.GetParent());
        }

        [Test]
        public void InitiateMission_ObservedFleetHasMoved_UsesLastKnownPlanet()
        {
            var (game, origin, planet, officer, _, missions) = BuildOfficerTargetMissionScene(
                friendlyTarget: false,
                capturedTarget: false
            );
            CapitalShip ship = MissionSceneBuilder.AddPlanetDestroyer(game, planet, "rebels");
            Fleet fleet = ship.GetParentOfType<Fleet>();
            Fleet observedFleet = (Fleet)fleet.CreateCopy(recursive: true);
            observedFleet.SetParent(new Planet { InstanceID = planet.InstanceID });
            CapitalShip observedShip = observedFleet.GetChildren<CapitalShip>().Single();
            game.MoveNode(fleet, origin);
            List<GameResult> results = new();
            missions.ResultsProduced += results.AddRange;

            bool started = missions.InitiateMission(
                CreateContext(
                    MissionTypeIDs.DeathStarSabotage,
                    officer,
                    observedFleet,
                    selectedTarget: observedShip
                )
            );

            Assert.IsTrue(started);
            MissionStartedResult dispatch = results.OfType<MissionStartedResult>().Single();
            Assert.AreSame(planet, dispatch.Location);
            Assert.AreEqual(planet.InstanceID, dispatch.Mission.LocationInstanceID);
        }

        [Test]
        public void InitiateMission_SabotageTargetOnDifferentPlanet_ReturnsFalse()
        {
            (
                GameRoot game,
                Planet origin,
                Planet targetPlanet,
                Officer participant,
                Officer target,
                MissionCommands missions
            ) = BuildOfficerTargetMissionScene(friendlyTarget: false, capturedTarget: false);
            Planet otherPlanet = new Planet
            {
                InstanceID = "other-planet",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PopularSupport = new Dictionary<string, int> { { "rebels", 50 } },
            };
            game.AttachNode(otherPlanet, targetPlanet.GetParent());
            Regiment regiment = EntityFactory.CreateRegiment("regiment", "rebels");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(regiment, otherPlanet);

            bool created = missions.InitiateMission(
                CreateContext(
                    SabotageMission.MissionTypeID,
                    participant,
                    targetPlanet,
                    selectedTarget: regiment
                )
            );

            Assert.IsFalse(created);
            Assert.AreEqual(0, game.GetSceneNodesByType<Mission>().Count);
        }

        /// <summary>
        /// Sends a diplomat using the faction's last observation of a remote planet.
        /// </summary>
        /// <param name="knownOwner">The owner recorded before the order was issued.</param>
        /// <param name="actualOwner">The owner when the diplomat departs.</param>
        /// <param name="sectorType">The region determining whether uprisings are public.</param>
        /// <returns>The game, observer, destination, diplomat, and systems advancing the trip.</returns>
        private (
            GameRoot game,
            Faction faction,
            Planet target,
            Officer officer,
            MovementTickProcessor movement,
            MissionCommands commands
        ) StartRemoteDiplomacy(
            string knownOwner = null,
            string actualOwner = "rebels",
            PlanetSectorType sectorType = PlanetSectorType.OuterRim
        )
        {
            var (game, home, officer, movement) = BuildScene(factionOwnsPlanet: true);
            Faction faction = game.GetFactionByOwnerInstanceID(officer.OwnerInstanceID);
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            PlanetSector sector = home.GetParentOfType<PlanetSector>();
            sector.SectorType = sectorType;
            Planet target = new Planet
            {
                InstanceID = "diplomacy-target",
                OwnerInstanceID = knownOwner,
                IsColonized = true,
                PositionX = 100,
                PopularSupport = new Dictionary<string, int> { { "empire", 50 } },
            };
            game.AttachNode(target, sector);
            new FogOfWarCommands(game).ObservePlanet(faction, target);
            target.OwnerInstanceID = actualOwner;
            Planet observed = new FogOfWarQueries(game)
                .BuildFactionView(faction)
                .GetChildren<Planet>(recursive: true)
                .Single(planet => planet.InstanceID == target.InstanceID);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.01),
                movement
            );
            Assert.IsTrue(
                commands.InitiateMission(
                    CreateContext(DiplomacyMission.MissionTypeID, officer, observed)
                )
            );
            return (game, faction, target, officer, new MovementTickProcessor(movement), commands);
        }

        /// <summary>
        /// Builds a sabotage mission with an officer and decoy departing the same friendly planet.
        /// </summary>
        /// <returns>The mission request, its participants, and their command systems.</returns>
        private (
            GameRoot game,
            MissionContext context,
            Officer officer,
            Officer decoy,
            MovementCommands movement,
            MissionCommands missions
        ) BuildTravelMissionScene()
        {
            var (game, home, officer, movement) = BuildScene(factionOwnsPlanet: true);
            game.Config.Movement.DistanceDivisor = 1;
            game.Config.Movement.DefaultPersonnelHyperdrive = 100;
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            Planet target = new Planet
            {
                InstanceID = "target-planet",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PositionX = 200,
                PositionY = 0,
            };
            game.AttachNode(target, home.GetParent());
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            game.AttachNode(decoy, home);
            Regiment victim = EntityFactory.CreateRegiment("victim", "rebels");
            victim.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(victim, target);
            SetDecoyTable(game, new Dictionary<int, int> { { -1000, 100 } });
            SetFoilTable(game, new Dictionary<int, int> { { -1000, 0 } });
            MissionContext context = CreateContext(
                SabotageMission.MissionTypeID,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant> { decoy },
                target,
                selectedTarget: victim
            );
            MissionCommands missions = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.0),
                movement
            );
            return (game, context, officer, decoy, movement, missions);
        }

        /// <summary>
        /// Gives an officer a trait that halves travel time for accompanying officers.
        /// </summary>
        /// <param name="officer">The officer sharing the travel modifier.</param>
        private static void BindTravelTrait(Officer officer)
        {
            OfficerTraitDefinition trait = new OfficerTraitDefinition
            {
                ID = "travel",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.PersonnelTravelTime,
                        Percent = -50,
                        Scope = OfficerTraitModifierScope.Group,
                    },
                },
            };
            officer.Traits.Add(trait.ID);
            officer.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );
        }

        // Builds a game with one planet and one officer whose recorded mission return location
        // is that planet. The officer remains parented to the planet until each test moves it.
        /// <summary>
        /// Counts completed encounters through the same authored trigger execution used by campaigns.
        /// </summary>
        /// <param name="game">The game receiving the observer definition.</param>
        private static void ObserveForceEncounters(GameRoot game)
        {
            game.GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "encounter-observer",
                        Triggers = new List<GameTrigger> { new DuelCompletedTrigger() },
                        Actions = new List<GameAction>
                        {
                            new SetEventVariableAction
                            {
                                Key = "encounter.count",
                                Operation = EventVariableOperation.Add,
                                Operand = 1,
                            },
                        },
                    }
                );
        }

        /// <summary>
        /// Builds scene.
        /// </summary>
        /// <param name="factionOwnsPlanet">Whether faction owns planet.</param>
        /// <param name="canBetray">Whether the officer's loyalty can change and permit betrayal.</param>
        /// <param name="loyalty">The officer's starting loyalty.</param>
        /// <returns>The constructed scene.</returns>
        private (
            GameRoot game,
            Planet planet,
            Officer officer,
            MovementCommands movement
        ) BuildScene(bool factionOwnsPlanet, bool canBetray = false, int loyalty = 100)
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            Faction faction = new Faction { InstanceID = "empire" };
            game.GetFactions().Add(faction);

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.Galaxy);

            Planet planet = new Planet
            {
                InstanceID = "p1",
                TypeID = "home-planet",
                OwnerInstanceID = factionOwnsPlanet ? "empire" : null,
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int> { { "empire", 50 } },
            };
            game.AttachNode(planet, sector);

            Officer officer = EntityFactory.CreateOfficer("o1", "empire", canBetray, loyalty);
            officer.Movement = null;
            officer.MissionReturnParentInstanceID = planet.InstanceID;
            officer.MissionReturnLocationInstanceID = planet.InstanceID;
            // Parent to planet so IsOnMission() = false and IsMovable() = true.
            game.AttachNode(officer, planet);

            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            return (game, planet, officer, movement);
        }

        /// <summary>
        /// Builds a hostile one-tick mission whose officer and special-forces participants have
        /// no recorded return destination and are guaranteed to fail.
        /// </summary>
        /// <returns>The failed-mission return scene and its mission command system.</returns>
        private (
            GameRoot game,
            PlanetSector sector,
            Planet missionPlanet,
            StubMission mission,
            Officer officer,
            SpecialForces specialForces,
            MissionCommands system
        ) BuildFailedMissionReturnScene()
        {
            GameConfig config = TestConfig.Create();
            config.ProbabilityTables.Mission.DefaultSuccessProbability = 0;
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "return-sector",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.Galaxy);

            Planet missionPlanet = AddMissionReturnPlanet(
                game,
                sector,
                "mission-planet",
                "rebels",
                positionX: 0
            );
            Officer officer = EntityFactory.CreateOfficer("return-officer", "empire");
            officer.MissionReturnParentInstanceID = "missing-parent";
            officer.MissionReturnLocationInstanceID = "missing-location";
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "return-special-forces",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MissionReturnParentInstanceID = "missing-parent",
                MissionReturnLocationInstanceID = "missing-location",
            };
            StubMission mission = new StubMission("empire", missionPlanet.InstanceID)
            {
                InstanceID = "failed-return-mission",
            };
            game.AttachNode(mission, missionPlanet);
            game.AttachNode(officer, mission);
            game.AttachNode(specialForces, mission);
            while (!mission.IsComplete())
                mission.IncrementProgress();

            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.99),
                movement
            );

            return (game, sector, missionPlanet, mission, officer, specialForces, system);
        }

        /// <summary>
        /// Adds a colonized planet used by failed-mission return tests.
        /// </summary>
        /// <param name="game">The game receiving the planet.</param>
        /// <param name="sector">The sector receiving the planet.</param>
        /// <param name="instanceId">The planet instance identifier.</param>
        /// <param name="ownerInstanceId">The owning faction identifier, or null for neutral.</param>
        /// <param name="positionX">The planet's horizontal position.</param>
        /// <returns>The added planet.</returns>
        private static Planet AddMissionReturnPlanet(
            GameRoot game,
            PlanetSector sector,
            string instanceId,
            string ownerInstanceId,
            int positionX
        )
        {
            Planet planet = new Planet
            {
                InstanceID = instanceId,
                TypeID = instanceId,
                OwnerInstanceID = ownerInstanceId,
                IsColonized = true,
                PositionX = positionX,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int>(),
            };
            game.AttachNode(planet, sector);
            return planet;
        }

        /// <summary>
        /// Adds a stationary fleet with one operational capital ship for mission-return tests.
        /// </summary>
        /// <param name="game">The game receiving the fleet.</param>
        /// <param name="planet">The planet hosting the fleet.</param>
        /// <param name="instanceIdPrefix">The instance identifier prefix.</param>
        /// <param name="ownerInstanceId">The fleet owner's faction identifier.</param>
        /// <returns>The added fleet and its capital ship.</returns>
        private static (Fleet fleet, CapitalShip capitalShip) AddMissionReturnFleet(
            GameRoot game,
            Planet planet,
            string instanceIdPrefix,
            string ownerInstanceId
        )
        {
            Fleet fleet = EntityFactory.CreateFleet($"{instanceIdPrefix}-fleet", ownerInstanceId);
            CapitalShip capitalShip = new CapitalShip
            {
                InstanceID = $"{instanceIdPrefix}-capital-ship",
                OwnerInstanceID = ownerInstanceId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                Hyperdrive = 1,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(capitalShip, fleet);
            return (fleet, capitalShip);
        }

        // Creates a mission with the officer in MainParticipants (but officer stays parented to
        // the planet, not the mission) so IncrementProgress counts down and IsMovable() holds.
        /// <summary>
        /// Creates mission.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="officer">The officer.</param>
        /// <returns>The created mission.</returns>
        private StubMission CreateMission(GameRoot game, Planet planet, Officer officer)
        {
            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            mission.AddChild(officer);
            return mission;
        }

        /// <summary>
        /// Sets foil table.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="table">The table.</param>
        private static void SetFoilTable(GameRoot game, Dictionary<int, int> table)
        {
            game.Config.ProbabilityTables.Mission.Foil = table;
        }

        /// <summary>
        /// Sets decoy table.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="table">The table.</param>
        private static void SetDecoyTable(GameRoot game, Dictionary<int, int> table)
        {
            game.Config.ProbabilityTables.Mission.PlanetaryDecoy = table;
            game.Config.ProbabilityTables.Mission.FleetDecoy = table;
        }

        /// <summary>
        /// Sets evasion table.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="table">The table.</param>
        private static void SetEvasionTable(GameRoot game, Dictionary<int, int> table)
        {
            game.Config.ProbabilityTables.Mission.Evasion = table;
        }

        /// <summary>
        /// Executes disable capture evasion injury.
        /// </summary>
        /// <param name="game">The game.</param>
        private static void DisableCaptureEvasionInjury(GameRoot game)
        {
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 0;
            game.Config.DuelResolution.MinimumInjuryChance = 0;
        }

        /// <summary>
        /// Creates completed regiment.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="ownerInstanceID">The owner instance id.</param>
        /// <returns>The created completed regiment.</returns>
        private static Regiment CreateCompletedRegiment(string id, string ownerInstanceID)
        {
            return new Regiment
            {
                InstanceID = id,
                OwnerInstanceID = ownerInstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }

        /// <summary>
        /// Adds research facilities.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        private static void AddResearchFacilities(GameRoot game, Planet planet)
        {
            planet.EnergyCapacity = 10;
            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = planet.OwnerInstanceID,
                    ProductionType = ManufacturingType.Ship,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            game.AttachNode(
                new Building
                {
                    InstanceID = "training-facility",
                    OwnerInstanceID = planet.OwnerInstanceID,
                    ProductionType = ManufacturingType.Troop,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            game.AttachNode(
                new Building
                {
                    InstanceID = "construction",
                    OwnerInstanceID = planet.OwnerInstanceID,
                    ProductionType = ManufacturingType.Building,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
        }

        /// <summary>
        /// Creates request.
        /// </summary>
        /// <param name="missionTypeId">The mission type id.</param>
        /// <param name="participant">The participant.</param>
        /// <param name="target">The target.</param>
        /// <param name="targetOfficer">The target officer.</param>
        /// <param name="discipline">The discipline.</param>
        /// <param name="selectedTarget">The selected target.</param>
        /// <param name="isRepeating">Whether the mission repeats its objective.</param>
        /// <returns>The created request.</returns>
        private static MissionContext CreateContext(
            string missionTypeId,
            IMissionParticipant participant,
            ISceneNode target,
            Officer targetOfficer = null,
            ResearchDiscipline? discipline = null,
            ISceneNode selectedTarget = null,
            bool isRepeating = false
        )
        {
            return CreateContext(
                missionTypeId,
                new List<IMissionParticipant> { participant },
                new List<IMissionParticipant>(),
                target,
                targetOfficer,
                discipline,
                selectedTarget,
                isRepeating
            );
        }

        /// <summary>
        /// Creates request.
        /// </summary>
        /// <param name="missionTypeId">The mission type id.</param>
        /// <param name="mainParticipants">The main participants.</param>
        /// <param name="decoyParticipants">The decoy participants.</param>
        /// <param name="target">The target.</param>
        /// <param name="targetOfficer">The target officer.</param>
        /// <param name="discipline">The discipline.</param>
        /// <param name="selectedTarget">The selected target.</param>
        /// <param name="isRepeating">Whether the mission repeats its objective.</param>
        /// <returns>The created request.</returns>
        private static MissionContext CreateContext(
            string missionTypeId,
            List<IMissionParticipant> mainParticipants,
            List<IMissionParticipant> decoyParticipants,
            ISceneNode target,
            Officer targetOfficer = null,
            ResearchDiscipline? discipline = null,
            ISceneNode selectedTarget = null,
            bool isRepeating = false
        )
        {
            return new MissionContext
            {
                MissionTypeID = missionTypeId,
                Location = target,
                Discipline = discipline,
                SelectedTarget = targetOfficer ?? selectedTarget,
                MainParticipants = mainParticipants,
                DecoyParticipants = decoyParticipants,
                IsRepeating = isRepeating,
            };
        }

        /// <summary>
        /// Builds orbital detection scene.
        /// </summary>
        /// <param name="planetOwnerId">The planet owner id.</param>
        /// <returns>The constructed orbital detection scene.</returns>
        private (
            GameRoot game,
            Planet planet,
            Officer spy,
            Starfighter capturingUnit,
            MovementCommands movement
        ) BuildOrbitalDetectionScene(string planetOwnerId = "empire")
        {
            GameConfig config = new GameConfig();
            config.Movement.DistanceDivisor = 5;
            config.Jedi.MissionParticipantEncounterMinimum = 1;
            config.Jedi.MissionDefenderEncounterMinimum = 60;
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.Galaxy);

            Planet homePlanet = new Planet
            {
                InstanceID = "empire-home",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = -100,
                PositionY = 0,
            };
            game.AttachNode(homePlanet, sector);

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = planetOwnerId,
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(planet, sector);

            Officer spy = EntityFactory.CreateOfficer("spy", "empire");
            spy.MissionReturnParentInstanceID = homePlanet.InstanceID;
            spy.MissionReturnLocationInstanceID = homePlanet.InstanceID;
            game.AttachNode(spy, homePlanet);

            // The hostile detector rides an orbiting fleet: a capital ship carries the capture.
            Fleet fleet = new Fleet { InstanceID = "f1", OwnerInstanceID = "rebels" };
            game.AttachNode(fleet, planet);

            CapitalShip captorShip = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "rebels",
                StarfighterCapacity = 1,
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(captorShip, fleet);
            Starfighter capturingUnit = new Starfighter
            {
                InstanceID = "detector",
                OwnerInstanceID = "rebels",
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(capturingUnit, captorShip);

            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            return (game, planet, spy, capturingUnit, movement);
        }

        /// <summary>
        /// Executes run orbital capture mission.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="spy">The spy.</param>
        /// <param name="movement">The movement.</param>
        /// <returns>The result of run orbital capture mission.</returns>
        private List<GameResult> RunOrbitalCaptureMission(
            GameRoot game,
            Planet planet,
            Officer spy,
            MovementCommands movement
        )
        {
            StubMission mission = new StubMission("empire", planet.InstanceID);
            SetFoilTable(game, new Dictionary<int, int> { { 0, 100 } });
            SetEvasionTable(game, new Dictionary<int, int> { { -200, 0 } });
            DisableCaptureEvasionInjury(game);
            game.AttachNode(mission, planet);
            game.MoveNode(spy, mission);

            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new SequenceRNG(intValues: new[] { 1 }),
                movement
            );
            return system.ProcessMissionTick(game);
        }

        /// <summary>
        /// Builds detection scene.
        /// </summary>
        /// <returns>The constructed detection scene.</returns>
        private (
            GameRoot game,
            Planet planet,
            Officer spy,
            Officer defender,
            MovementCommands movement
        ) BuildDetectionScene()
        {
            GameConfig config = new GameConfig();
            config.Movement.DistanceDivisor = 5;
            config.Jedi.MissionParticipantEncounterMinimum = 1;
            config.Jedi.MissionDefenderEncounterMinimum = 60;
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.Galaxy);

            Planet homePlanet = new Planet
            {
                InstanceID = "empire-home",
                TypeID = "empire-home",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = -100,
                PositionY = 0,
            };
            game.AttachNode(homePlanet, sector);

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int> { { "rebels", 50 } },
            };
            game.AttachNode(planet, sector);

            Officer spy = EntityFactory.CreateOfficer("spy", "empire");
            spy.MissionReturnParentInstanceID = homePlanet.InstanceID;
            spy.MissionReturnLocationInstanceID = homePlanet.InstanceID;
            game.AttachNode(spy, homePlanet);
            Officer defender = EntityFactory.CreateOfficer("defender", "rebels");
            defender.CurrentRank = OfficerRank.General;
            game.AttachNode(defender, planet);

            Regiment regiment = new Regiment
            {
                InstanceID = "r1",
                OwnerInstanceID = "rebels",
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(regiment, planet);
            Fleet fleet = new Fleet { InstanceID = "detection-fleet", OwnerInstanceID = "rebels" };
            game.AttachNode(fleet, planet);
            CapitalShip capitalShip = new CapitalShip
            {
                InstanceID = "detection-ship",
                OwnerInstanceID = "rebels",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(capitalShip, fleet);

            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            return (game, planet, spy, defender, movement);
        }

        /// <summary>
        /// Builds officer target mission scene.
        /// </summary>
        /// <param name="friendlyTarget">Whether friendly target.</param>
        /// <param name="capturedTarget">Whether captured target.</param>
        /// <returns>The constructed officer target mission scene.</returns>
        private (
            GameRoot game,
            Planet origin,
            Planet targetPlanet,
            Officer participant,
            Officer target,
            MissionCommands missions
        ) BuildOfficerTargetMissionScene(bool friendlyTarget, bool capturedTarget)
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.Galaxy);

            Planet origin = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            Planet targetPlanet = new Planet
            {
                InstanceID = "p2",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                EnergyCapacity = 5,
                PositionX = 100,
                PositionY = 0,
            };
            game.AttachNode(origin, sector);
            game.AttachNode(targetPlanet, sector);

            Officer participant = EntityFactory.CreateOfficer("participant", "empire");
            game.AttachNode(participant, origin);

            Officer target = EntityFactory.CreateOfficer(
                "target",
                friendlyTarget ? "empire" : "rebels"
            );
            target.IsCaptured = capturedTarget;
            target.CaptorInstanceID = capturedTarget ? "rebels" : null;
            game.AttachNode(target, targetPlanet);

            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands missions = TestSystems.CreateMissionCommands(
                game,
                new FixedRNG(0.0),
                movement
            );
            return (game, origin, targetPlanet, participant, target, missions);
        }

        /// <summary>
        /// Builds a scene with a rebels-owned planet, a rebels officer running Mission,
        /// and an empire officer running Mission. Both missions are advanced to
        /// MaxProgress - 1 so a single mission tick completes each one.
        /// The InciteUprising table is seeded to guarantee success with StubRNG.
        /// </summary>
        /// <param name="ownerSupport">The owner support.</param>
        /// <param name="hasGarrison">Whether has garrison.</param>
        /// <param name="inciteFirst">Whether the incite mission is attached first.</param>
        /// <returns>The constructed concurrent missions scene.</returns>
        private (
            GameRoot game,
            Mission diplomacyMission,
            Mission inciteMission,
            MissionCommands missionSystem
        ) BuildConcurrentMissionsScene(
            int ownerSupport = 50,
            bool hasGarrison = true,
            bool inciteFirst = false
        )
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);

            Faction rebels = new Faction { InstanceID = "rebels" };
            Faction empire = new Faction { InstanceID = "empire" };
            game.GetFactions().Add(rebels);
            game.GetFactions().Add(empire);

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.Galaxy);

            Planet rebelsPlanet = new Planet
            {
                InstanceID = "rebels_planet",
                TypeID = "rebels-home",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int> { { "rebels", ownerSupport } },
            };
            game.AttachNode(rebelsPlanet, sector);

            if (hasGarrison)
            {
                Regiment garrison = CreateCompletedRegiment("rebels_garrison", "rebels");
                game.AttachNode(garrison, rebelsPlanet);
            }

            Planet empirePlanet = new Planet
            {
                InstanceID = "empire_planet",
                TypeID = "empire-home",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int> { { "empire", 60 } },
            };
            game.AttachNode(empirePlanet, sector);

            Officer rebelsOfficer = EntityFactory.CreateOfficer("rebels_o1", "rebels");
            game.AttachNode(rebelsOfficer, rebelsPlanet);

            Officer empireOfficer = EntityFactory.CreateOfficer("empire_o1", "empire");
            game.AttachNode(empireOfficer, empirePlanet);

            rebelsPlanet.AddVisitor("rebels");

            Mission diplomacyMission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                game,
                "rebels",
                rebelsPlanet,
                new List<IMissionParticipant> { rebelsOfficer },
                new List<IMissionParticipant>()
            );
            game.Config.ProbabilityTables.Mission.Diplomacy = new Dictionary<int, int>
            {
                { -200, 0 },
            };

            Mission inciteMission = MissionTestFactory.TryCreate(
                InciteUprisingMission.MissionTypeID,
                game,
                "empire",
                rebelsPlanet,
                new List<IMissionParticipant> { empireOfficer },
                new List<IMissionParticipant>()
            );
            game.Config.ProbabilityTables.Mission.InciteUprising = new Dictionary<int, int>
            {
                { -200, 100 },
            };
            game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int> { { 0, 0 } };
            game.Config.Uprising.PrimaryConsequenceTable.Clear();
            game.Config.Uprising.SecondaryConsequenceTable.Clear();
            game.Config.Uprising.IncidentIntelligence.Clear();
            if (inciteFirst)
            {
                game.AttachNode(inciteMission, rebelsPlanet);
                game.AttachNode(diplomacyMission, rebelsPlanet);
            }
            else
            {
                game.AttachNode(diplomacyMission, rebelsPlanet);
                game.AttachNode(inciteMission, rebelsPlanet);
            }

            diplomacyMission.Initiate(0);
            inciteMission.Initiate(0);

            while (diplomacyMission.CurrentProgress < diplomacyMission.MaxProgress - 1)
                diplomacyMission.IncrementProgress();
            while (inciteMission.CurrentProgress < inciteMission.MaxProgress - 1)
                inciteMission.IncrementProgress();

            StubRNG rng = new StubRNG();
            FogOfWarCommands fog = new FogOfWarCommands(game);
            FleetCommands fleet = new FleetCommands(game);
            MovementCommands movement = new MovementCommands(
                game,
                fog,
                fleet,
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            ManufacturingCommands manufacturing = new ManufacturingCommands(
                game,
                fleet,
                new ManufacturingQueries(game),
                movement
            );
            PlanetaryControlCommands control = new PlanetaryControlCommands(
                game,
                new PlanetaryControlQueries(game),
                new FogOfWarQueries(game)
            );
            UprisingResolver uprising = TestSystems.CreateUprisingResolver(
                game,
                rng,
                control,
                movement
            );
            MissionCommands missionSystem = TestSystems.CreateMissionCommands(
                game,
                rng,
                movement,
                uprising
            );

            return (game, diplomacyMission, inciteMission, missionSystem);
        }

        private sealed class OfficerKillingMission : Mission
        {
            private readonly Officer _target;

            /// <summary>
            /// Creates an empty officer-killing mission copy.
            /// </summary>
            /// <returns>An empty officer-killing mission.</returns>
            protected override BaseSceneNode CreateNodeCopy() =>
                new OfficerKillingMission(null, null, null, null);

            /// <summary>
            /// Initializes a new instance of the OfficerKillingMission class.
            /// </summary>
            /// <param name="ownerInstanceId">The owner instance id.</param>
            /// <param name="locationInstanceId">The location instance id.</param>
            /// <param name="participant">The participant.</param>
            /// <param name="target">The target.</param>
            public OfficerKillingMission(
                string ownerInstanceId,
                string locationInstanceId,
                IMissionParticipant participant,
                Officer target
            )
                : base(
                    "OfficerKilling",
                    ownerInstanceId,
                    locationInstanceId,
                    new List<IMissionParticipant> { participant },
                    new List<IMissionParticipant>(),
                    SkillRating.Diplomacy
                )
            {
                _target = target;
            }

            /// <summary>
            /// Executes on success.
            /// </summary>
            /// <param name="game">The game.</param>
            /// <param name="provider">The provider.</param>
            /// <param name="successfulParticipant">The successful participant.</param>
            /// <returns>The result of on success.</returns>
            protected override List<GameResult> OnSuccess(
                GameRoot game,
                IRandomNumberProvider provider,
                IMissionParticipant successfulParticipant
            ) =>
                new List<GameResult>
                {
                    new OfficerKilledResult
                    {
                        TargetOfficer = _target,
                        Context = GetParent() as Planet,
                        Tick = game.CurrentTick,
                    },
                };

            /// <summary>
            /// Checks whether the repeat after completion condition is met.
            /// </summary>
            /// <param name="game">The game.</param>
            /// <returns>True when the repeat after completion condition is met; otherwise false.</returns>
            public override bool ShouldRepeatAfterCompletion(GameRoot game) => false;
        }
    }
}
