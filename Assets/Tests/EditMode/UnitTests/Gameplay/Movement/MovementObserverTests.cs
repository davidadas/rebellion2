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
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Gameplay.Scripting;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class MovementObserverTests
    {
        [TestCase(OfficerRank.General)]
        [TestCase(OfficerRank.Commander)]
        [TestCase(OfficerRank.Admiral)]
        public void HandleResults_SurvivorLandsOnFriendlyPlanet_ResignsFleetCommand(
            OfficerRank rank
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.game.ChangeOwnership(scene.origin, "empire");
            AddSurvivingCarrier(scene.game, scene.fleet);
            Officer incumbent = EntityFactory.CreateOfficer("incumbent", "empire");
            incumbent.CurrentRank = rank == OfficerRank.Admiral ? OfficerRank.None : rank;
            scene.game.AttachNode(incumbent, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            officer.CurrentRank = rank;
            scene.game.AttachNode(officer, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.AreEqual(OfficerRank.None, officer.CurrentRank);
            Assert.AreEqual(
                rank == OfficerRank.Admiral ? OfficerRank.None : rank,
                incumbent.CurrentRank
            );
            CommandKindChangedResult change = results.OfType<CommandKindChangedResult>().Single();
            Assert.AreSame(officer, change.Officer);
            Assert.AreEqual((int)rank, change.Detail);
            Assert.AreEqual((int)OfficerRank.None, change.CommandKind);
            var resignation = results.OfType<OfficerCommandingResult>().Single();
            Assert.AreSame(scene.fleet, resignation.Context);
            Assert.IsNull(resignation.CommandTarget);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_SurvivorBoardsAnotherShip_AlreadyResignedAtWreck(bool sameFleet)
        {
            var scene = BuildRemovedCarrierScene();
            CapitalShip ship = sameFleet
                ? AddSurvivingCarrier(scene.game, scene.fleet)
                : AddFriendlyCarrier(scene.game, scene.origin, "pickup", 0);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            officer.CurrentRank = OfficerRank.Admiral;
            scene.game.AttachNode(officer, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(ship, officer.GetParent());
            Assert.AreEqual(OfficerRank.None, officer.CurrentRank);
            Assert.AreSame(scene.fleet, results.OfType<OfficerCommandingResult>().Single().Context);
        }

        [Test]
        public void HandleResults_ScrappedShipTransfersOfficerWithinFleet_KeepsCommand()
        {
            var scene = BuildRemovedCarrierScene();
            CapitalShip ship = AddSurvivingCarrier(scene.game, scene.fleet);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            officer.CurrentRank = OfficerRank.Admiral;
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            var results = scene.resultBus.Publish(
                new GameObjectScrappedResult
                {
                    ScrappedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreSame(ship, officer.GetParent());
            Assert.AreEqual(OfficerRank.Admiral, officer.CurrentRank);
            Assert.IsEmpty(results.OfType<CommandKindChangedResult>());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_SurvivorLeavesWreck_ResignsBeforeTravel(bool captured)
        {
            var scene = BuildRemovedCarrierScene();
            scene.game.ChangeOwnership(scene.origin, null);
            if (captured)
                scene.game.ChangeOwnership(scene.fallback, "rebels");
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            officer.CurrentRank = OfficerRank.General;
            scene.game.AttachNode(officer, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.AreEqual(captured, officer.IsCaptured);
            Assert.AreEqual(OfficerRank.None, officer.CurrentRank);
            Assert.AreSame(scene.fleet, results.OfType<OfficerCommandingResult>().Single().Context);
        }

        [TestCase(49, 80)]
        [TestCase(50, 0)]
        public void HandleResults_ShipLostOverFriendlyPlanet_RollsInjuryBeforeRecovery(
            int roll,
            int expectedInjury
        )
        {
            var scene = BuildRemovedCarrierScene(new SequenceRNG(new[] { roll, 50, 29, 99 }));
            scene.origin.OwnerInstanceID = "empire";
            AddSurvivingCarrier(scene.game, scene.fleet);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreEqual(expectedInjury, officer.InjuryPoints);
            Assert.AreEqual(
                expectedInjury,
                results.OfType<OfficerInjuredResult>().Sum(r => r.Severity)
            );
            Assert.AreSame(scene.origin, officer.GetParent());
        }

        [Test]
        public void HandleResults_FatalShipLossInjury_PreventsCaptureAndTravel()
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.IsTrue(officer.IsKilled);
            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.Movement);
            Assert.AreSame(officer, results.OfType<OfficerKilledResult>().Single().TargetOfficer);
            Assert.AreSame(
                officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(
                    officer.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
            Assert.IsEmpty(results.OfType<GameObjectEnrouteResult>());
        }

        [Test]
        public void HandleResults_MainOfficerSurvivesShipLoss_CanStillBeInjuredDuringInterception()
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 100 } };
            scene.game.Config.ProbabilityTables.Mission.Evasion = new() { { -1000, 0 } };
            AddBlockadingFleet(scene.game, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            officer.IsMain = true;
            scene.game.AttachNode(officer, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreEqual(2, results.OfType<OfficerInjuredResult>().Count());
            Assert.AreEqual(2, officer.InjuryPoints);
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsFalse(officer.IsKilled);
        }

        [Test]
        public void HandleResults_PrisonShipDestroyed_EscapePrecedesTravelToOwnPlanet()
        {
            var scene = BuildRemovedCarrierScene(new MaximumRNG());
            scene.origin.OwnerInstanceID = "empire";
            scene.fallback.OwnerInstanceID = "rebels";
            AddSurvivingCarrier(scene.game, scene.fleet);
            Officer officer = EntityFactory.CreateOfficer("prisoner", "rebels");
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "empire";
            scene.game.AttachNode(officer, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.CaptorInstanceID);
            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.IsFalse(results.OfType<OfficerCaptureStateResult>().Single().IsCaptured);
        }

        [Test]
        public void HandleResults_NoEscapeRoute_ResolvesCaptureInjuryAfterShipLoss()
        {
            var scene = BuildRemovedCarrierScene(new SequenceRNG(new[] { 99, 0, 0, 0, 0 }));
            scene.fallback.OwnerInstanceID = "rebels";
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.IsTrue(officer.IsKilled);
            Assert.IsFalse(officer.IsCaptured);
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
            Assert.AreSame(officer, results.OfType<OfficerKilledResult>().Single().TargetOfficer);
        }

        [TestCase(UnitDestructionReason.Sabotage, 1)]
        [TestCase(UnitDestructionReason.Maintenance, 0)]
        public void HandleResults_ShipRemoved_OnlyViolentLossCanInjurePassenger(
            UnitDestructionReason reason,
            int expectedInjury
        )
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            scene.origin.OwnerInstanceID = "empire";
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            officer.IsMain = true;
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Location = scene.origin,
                    Reason = reason,
                }
            );

            Assert.AreEqual(expectedInjury, officer.InjuryPoints);
        }

        [Test]
        public void HandleResults_ImmediateRecaptureAfterShipLoss_KeepsNewEscapeTimer()
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            game.Random = new FixedRNG();
            ConfigureRecoveryDetection(game);
            game.Config.Captive.EscapeAttemptInterval = new() { Minimum = 7, Maximum = 7 };
            scene.origin.OwnerInstanceID = "empire";
            scene.fallback.OwnerInstanceID = "rebels";
            AddSurvivingCarrier(game, scene.fleet);
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", "rebels");
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = "empire";
            game.AttachNode(prisoner, scene.carrier);
            using var session = TestGameData.CreateSession(game);
            game.DeleteNode(scene.carrier);

            List<GameResult> results = session.Pipeline.ProcessResults(
                new GameResult[]
                {
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = scene.carrier,
                        Location = scene.origin,
                        Reason = UnitDestructionReason.Combat,
                    },
                }
            );

            CollectionAssert.AreEqual(
                new[] { false, true },
                results.OfType<OfficerCaptureStateResult>().Select(r => r.IsCaptured)
            );
            Assert.IsTrue(prisoner.IsCaptured);
            Assert.IsTrue(prisoner.CanEscape);
            Assert.AreEqual(game.CurrentTick + 7, prisoner.NextEscapeAttemptTick);
        }

        [Test]
        public void HandleResults_LocalRecoveryShipAboveHostileGarrison_ChecksSurfaceBeforeBoarding()
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            ConfigureRecoveryDetection(scene.game);
            AddSurvivingCarrier(scene.game, scene.fleet);
            Regiment regiment = EntityFactory.CreateRegiment("guard", "rebels");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(regiment, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(
                regiment,
                results.OfType<OfficerCaptureStateResult>().Single().CapturingUnit
            );
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.IsNull(officer.Movement);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_FleetMissesSurvivor_CanDetectOnSecondPass(bool enemyPlanet)
        {
            var scene = BuildRemovedCarrierScene(
                new SequenceRNG(doubleValues: new[] { 0.95, 0.1 })
            );
            if (!enemyPlanet)
                scene.origin.OwnerInstanceID = null;
            ConfigureRecoveryDetection(scene.game);
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 50 } };
            (_, CapitalShip ship) = AddBlockadingFleet(scene.game, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("survivor", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            var results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(
                ship,
                results.OfType<OfficerCaptureStateResult>().Single().CapturingUnit
            );
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_GarrisonAndFleetMissSurvivor_FleetGetsSecondAttempt()
        {
            var scene = BuildRemovedCarrierScene(
                new SequenceRNG(doubleValues: new[] { 0.95, 0.95, 0.1 })
            );
            ConfigureRecoveryDetection(scene.game);
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 50 } };
            AddBlockadingFleet(scene.game, scene.origin);
            Regiment guard = EntityFactory.CreateRegiment("garrison", "rebels");
            guard.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(guard, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("survivor", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.IsTrue(officer.IsCaptured);
            Assert.IsNull(officer.Movement);
        }

        [TestCase(0.1, false)]
        [TestCase(0.9, true)]
        public void HandleResults_ExposedSurvivor_ResolvesSecondEvasionWithoutAnotherDetectionRoll(
            double secondEvasion,
            bool captured
        )
        {
            // The rolls are orbital detection, first evasion, second evasion.
            var scene = BuildRemovedCarrierScene(
                new SequenceRNG(doubleValues: new[] { 0.1, 0.1, secondEvasion, 0.9 })
            );
            ConfigureRecoveryDetection(scene.game);
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 50 } };
            scene.game.Config.ProbabilityTables.Mission.Evasion = new() { { -1000, 50 } };
            AddBlockadingFleet(scene.game, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("survivor", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreEqual(captured, officer.IsCaptured);
            Assert.AreSame(captured ? scene.origin : scene.fallback, officer.GetParent());
        }

        [Test]
        public void HandleResults_EvadingDecoy_RemainsAvailableToDivertAnotherShip()
        {
            var scene = BuildRemovedCarrierScene(new SequenceRNG(doubleValues: new[] { 0.1, 0.9 }));
            ConfigureRecoveryDetection(scene.game);
            scene.game.Config.ProbabilityTables.Mission.FleetDecoy = new() { { -1000, 0 } };
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 0 } };
            scene.game.Config.ProbabilityTables.Mission.Evasion = new() { { -1000, 50 } };
            (Fleet fleet, _) = AddBlockadingFleet(scene.game, scene.origin);
            CapitalShip second = AddSurvivingCarrier(scene.game, fleet);
            Officer leader = EntityFactory.CreateOfficer("leader", "empire");
            leader.IsMain = true;
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            scene.game.AttachNode(leader, scene.carrier);
            scene.game.AttachNode(decoy, scene.carrier);

            var results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(
                second,
                results.OfType<OfficerCaptureStateResult>().Single().CapturingUnit
            );
            Assert.IsTrue(decoy.IsCaptured);
            Assert.IsFalse(leader.IsCaptured);
            Assert.AreSame(scene.fallback, leader.GetParent());
        }

        [Test]
        public void ProcessTick_FleetMissesArrivingSurvivor_NoSecondArrivalCheck()
        {
            var scene = BuildRemovedCarrierScene(
                new SequenceRNG(doubleValues: new[] { 0.95, 0.1 })
            );
            ConfigureRecoveryDetection(scene.game);
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 50 } };
            Officer officer = EntityFactory.CreateOfficer("survivor", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);
            AddBlockadingFleet(scene.game, scene.fallback);
            TestMovement.AdvanceTo(officer.Movement, officer.Movement.TransitTicks - 1);

            new MovementTickProcessor(scene.movement).ProcessTick(scene.game);

            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_LocalShipInAnotherFleet_RecoversSurvivorBeforeRemoteSearch()
        {
            var scene = BuildRemovedCarrierScene();
            var ship = AddFriendlyCarrier(scene.game, scene.origin, "local", 0);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(ship, officer.GetParent());
            Assert.IsNull(officer.Movement);
        }

        [TestCase(8, 2, true)]
        [TestCase(16, 1, true)]
        [TestCase(256, 4, true)]
        [TestCase(10, 1, false)]
        [TestCase(1, 1, false)]
        public void HandleResults_RecoveryWorldAtDistanceBoundary_UsesWholeMapDistance(
            int distance,
            int offset,
            bool separateBands
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.fallback.PositionX = scene.origin.PositionX + distance;
            scene.fallback.PositionY = scene.origin.PositionY + offset;
            var aligned = new Planet
            {
                InstanceID = "aligned",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = scene.fallback.PositionX,
                PositionY = scene.origin.PositionY,
            };
            scene.game.AttachNode(aligned, scene.origin.GetParent());
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(separateBands ? aligned : scene.fallback, officer.GetParent());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_DistantHomeAndNearbyFleet_PrefersUnblockedHomeUnlessBlockaded(
            bool blockaded
        )
        {
            var scene = BuildRemovedCarrierScene();
            if (blockaded)
                AddBlockadingFleet(scene.game, scene.fallback);
            Assert.AreEqual(
                blockaded,
                BlockadeQueries.IsBlockadedFor(scene.game, scene.fallback, "empire")
            );
            Planet nearby = new Planet { InstanceID = "nearby", PositionX = 105 };
            scene.game.AttachNode(nearby, scene.origin.GetParentOfType<PlanetSector>());
            var ship = AddFriendlyCarrier(scene.game, nearby, "remote", 0);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(blockaded ? (ContainerNode)ship : scene.fallback, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_CompletedMission_DoesNotRedirectShipSurvivor(bool friendly)
        {
            var scene = BuildRemovedCarrierScene();
            Planet previous = new Planet
            {
                InstanceID = "previous",
                PositionX = 180,
                IsColonized = true,
                OwnerInstanceID = friendly ? "empire" : "rebels",
            };
            scene.game.AttachNode(previous, scene.origin.GetParentOfType<PlanetSector>());
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            officer.MissionReturnParentInstanceID = previous.InstanceID;
            officer.MissionReturnLocationInstanceID = previous.InstanceID;
            scene.game.AttachNode(officer, scene.carrier);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(scene.fallback, officer.GetParent());
        }

        [Test]
        public void HandleResults_OnlyBlockadedHomeAvailable_SendsOfficerThroughBlockade()
        {
            var scene = BuildRemovedCarrierScene();
            AddBlockadingFleet(scene.game, scene.fallback);
            Assert.IsTrue(BlockadeQueries.IsBlockadedFor(scene.game, scene.fallback, "empire"));
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.IsTrue(officer.Movement.ResolveEncounterOnArrival);
            Assert.IsFalse(officer.IsCaptured);
        }

        [Test]
        public void HandleResults_LocalPickup_FleetGetsOneDetectionCheck()
        {
            var scene = BuildRemovedCarrierScene(
                new SequenceRNG(doubleValues: new[] { 0.95, 0.1 })
            );
            ConfigureRecoveryDetection(scene.game);
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 50 } };
            AddBlockadingFleet(scene.game, scene.origin);
            CapitalShip survivor = AddSurvivingCarrier(scene.game, scene.fleet);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.IsFalse(officer.IsCaptured);
            Assert.AreSame(survivor, officer.GetParent());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_PlanetaryFighters_JoinMixedSearchOnly(bool hasFleet)
        {
            var scene = BuildRemovedCarrierScene(
                new SequenceRNG(doubleValues: new[] { 0.95, 0.1 })
            );
            ConfigureRecoveryDetection(scene.game);
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 50 } };
            if (hasFleet)
                AddBlockadingFleet(scene.game, scene.origin);
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "rebels");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            var results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreEqual(hasFleet, officer.IsCaptured);
            if (hasFleet)
                Assert.AreSame(
                    fighter,
                    results.OfType<OfficerCaptureStateResult>().Single().CapturingUnit
                );
        }

        [Test]
        public void HandleResults_EmbarkedTroops_CanDetectAfterBothFleetRollsMiss()
        {
            var scene = BuildRemovedCarrierScene(
                new SequenceRNG(doubleValues: new[] { 0.95, 0.95, 0.1 })
            );
            ConfigureRecoveryDetection(scene.game);
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 50 } };
            (_, CapitalShip ship) = AddBlockadingFleet(scene.game, scene.origin);
            ship.RegimentCapacity = 1;
            Regiment guard = EntityFactory.CreateRegiment("guard", "rebels");
            guard.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(guard, ship);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.IsTrue(officer.IsCaptured);
        }

        [Test]
        public void ProcessTick_RecoveryThroughBlockade_InterceptsOnArrival()
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            ConfigureRecoveryDetection(scene.game);
            AddBlockadingFleet(scene.game, scene.fallback);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);
            TestMovement.AdvanceTo(officer.Movement, officer.Movement.TransitTicks - 1);

            var results = new MovementTickProcessor(scene.movement).ProcessTick(scene.game);

            Assert.IsTrue(officer.IsCaptured);
            Assert.AreSame(
                scene.fallback,
                results.OfType<OfficerCaptureStateResult>().Single().Context
            );
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_OnlyRemoteFleetAvailable_RejectsShipsInTransit()
        {
            var scene = BuildRemovedCarrierScene();
            scene.fallback.OwnerInstanceID = "rebels";
            CapitalShip moving = AddFriendlyCarrier(scene.game, scene.origin, "moving", 0);
            moving.GetParentOfType<Fleet>().Movement = TestMovement.Create(
                originPosition: scene.fallback.GetPosition(),
                currentPosition: scene.fallback.GetPosition()
            );
            CapitalShip pickup = AddFriendlyCarrier(scene.game, scene.fallback, "pickup", 0);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(pickup, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithHostileFleet_CapturesAtWreckBeforeDeparture()
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            ConfigureRecoveryDetection(scene.game);
            (_, CapitalShip detector) = AddBlockadingFleet(scene.game, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            OfficerCaptureStateResult capture = results
                .OfType<OfficerCaptureStateResult>()
                .Single();
            Assert.AreSame(detector, capture.CapturingUnit);
            Assert.AreSame(scene.origin, capture.Context);
            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsNull(officer.Movement);
            Assert.IsEmpty(results.OfType<GameObjectEnrouteResult>());
            Assert.IsEmpty(results.OfType<GameObjectEnrouteActiveResult>());
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithHostileGarrison_ChecksSurfaceAfterOrbit()
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            ConfigureRecoveryDetection(scene.game);
            AddBlockadingFleet(scene.game, scene.origin);
            Regiment regiment = EntityFactory.CreateRegiment("regiment", "rebels");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(regiment, scene.origin);
            Officer leader = EntityFactory.CreateOfficer("leader", "empire");
            leader.IsMain = true;
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            scene.game.AttachNode(decoy, scene.carrier);
            scene.game.AttachNode(leader, scene.carrier);
            scene.game.Config.ProbabilityTables.Mission.FleetDecoy = new() { { -1000, 100 } };
            scene.game.Config.ProbabilityTables.Mission.PlanetaryDecoy = new() { { -1000, 0 } };

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            var captures = results.OfType<OfficerCaptureStateResult>().ToList();
            Assert.AreEqual(2, captures.Count);
            Assert.IsTrue(captures.All(result => result.CapturingUnit == regiment));
            Assert.IsTrue(leader.IsCaptured);
            Assert.IsTrue(decoy.IsCaptured);
            Assert.IsEmpty(results.OfType<GameObjectEnrouteResult>());
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithDisabledPassenger_ExcludesPassengerFromDetection()
        {
            var scene = BuildRemovedCarrierScene(new ShipInjuryRollsOnly(1));
            ConfigureRecoveryDetection(scene.game);
            CapitalShip survivor = AddSurvivingCarrier(scene.game, scene.fleet);
            AddBlockadingFleet(scene.game, scene.origin);
            Officer hidden = EntityFactory.CreateOfficer("hidden", "empire");
            Officer active = EntityFactory.CreateOfficer("active", "empire");
            hidden.SetBaseRating(SkillRating.Espionage, 0);
            active.SetBaseRating(SkillRating.Espionage, 100);
            scene.game.AttachNode(hidden, scene.carrier);
            scene.game.AttachNode(active, scene.carrier);
            scene.game.SetNodeEnabled(hidden, false);
            scene.game.Config.ProbabilityTables.Mission.FoilFlatScoreAdjustment = 0;
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 100 }, { 100, 0 } };

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(survivor, hidden.GetParent());
            Assert.AreSame(survivor, active.GetParent());
            Assert.IsFalse(hidden.IsEnabled);
            Assert.IsFalse(hidden.IsCaptured);
            Assert.IsFalse(hidden.IsKilled);
            Assert.IsFalse(active.IsCaptured);
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithoutDestination_PreservesDisabledOfficer()
        {
            var scene = BuildRemovedCarrierScene(new ThrowingRNG());
            scene.fallback.OwnerInstanceID = "rebels";
            Officer hidden = EntityFactory.CreateOfficer("hidden", "empire");
            scene.game.AttachNode(hidden, scene.carrier);
            scene.game.SetNodeEnabled(hidden, false);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(scene.origin, hidden.GetParent());
            Assert.IsFalse(hidden.IsEnabled);
            Assert.IsFalse(hidden.IsCaptured);
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
        }

        [Test]
        public void HandleResults_DestroyedCarrier_RemoteOfficersShareRecoveryGroup()
        {
            var scene = BuildRemovedCarrierScene(new ShipInjuryRollsOnly(2));
            Officer first = EntityFactory.CreateOfficer("first", "empire");
            Officer second = EntityFactory.CreateOfficer("second", "empire");
            CapitalShip secondCarrier = new CapitalShip
            {
                InstanceID = "second-carrier",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 100,
            };
            scene.game.AttachNode(secondCarrier, scene.fleet);
            scene.game.AttachNode(first, scene.carrier);
            scene.game.AttachNode(second, secondCarrier);
            scene.game.DeleteNode(scene.carrier);
            scene.game.DeleteNode(secondCarrier);

            scene.resultBus.Publish(
                new GameResult[]
                {
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = scene.carrier,
                        Context = scene.origin,
                        Reason = UnitDestructionReason.Combat,
                    },
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = secondCarrier,
                        Context = scene.origin,
                        Reason = UnitDestructionReason.Combat,
                    },
                }
            );

            Assert.AreSame(scene.fallback, first.GetParent());
            Assert.AreSame(scene.fallback, second.GetParent());
            Assert.IsTrue(first.Movement.ResolveEncounterOnArrival);
            Assert.IsTrue(second.Movement.ResolveEncounterOnArrival);
            Assert.AreEqual(first.Movement.MovementGroupID, second.Movement.MovementGroupID);
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithReportingContext_UsesRecordedLocationForRecovery()
        {
            var scene = BuildRemovedCarrierScene(new ShipInjuryRollsOnly(1));
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.fallback,
                    Location = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.AreEqual(scene.origin.GetPosition(), officer.Movement.OriginPosition);
        }

        [Test]
        public void HandleResults_DestroyedCarriersAtDifferentOrigins_AssignsSeparateRecoveryGroups()
        {
            var scene = BuildRemovedCarrierScene(new ShipInjuryRollsOnly(2));
            Planet secondOrigin = new Planet
            {
                InstanceID = "second-origin",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PositionX = 150,
            };
            Fleet secondFleet = EntityFactory.CreateFleet("second-fleet", "empire");
            CapitalShip secondCarrier = new CapitalShip
            {
                InstanceID = "second-carrier",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 100,
            };
            Officer first = EntityFactory.CreateOfficer("first", "empire");
            Officer second = EntityFactory.CreateOfficer("second", "empire");
            scene.game.AttachNode(secondOrigin, scene.origin.GetParent());
            scene.game.AttachNode(secondFleet, secondOrigin);
            scene.game.AttachNode(secondCarrier, secondFleet);
            scene.game.AttachNode(first, scene.carrier);
            scene.game.AttachNode(second, secondCarrier);
            scene.game.DeleteNode(scene.carrier);
            scene.game.DeleteNode(secondCarrier);

            scene.resultBus.Publish(
                new GameResult[]
                {
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = scene.carrier,
                        Context = scene.origin,
                        Location = scene.origin,
                        Reason = UnitDestructionReason.Combat,
                    },
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = secondCarrier,
                        Context = secondOrigin,
                        Location = secondOrigin,
                        Reason = UnitDestructionReason.Combat,
                    },
                }
            );

            Assert.AreSame(scene.fallback, first.GetParent());
            Assert.AreSame(scene.fallback, second.GetParent());
            Assert.IsNotNull(first.Movement);
            Assert.IsNotNull(second.Movement);
            Assert.AreNotEqual(first.Movement.MovementGroupID, second.Movement.MovementGroupID);
        }

        [TestCase(0, 2)]
        [TestCase(100, 0)]
        public void ProcessTick_RecoveringOfficersAtDestination_UseFleetDecoyOdds(
            int diversionChance,
            int expectedCaptures
        )
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            ConfigureRecoveryDetection(scene.game);
            scene.game.Config.ProbabilityTables.Mission.FleetDecoy = new()
            {
                { -1000, diversionChance },
            };
            Officer first = EntityFactory.CreateOfficer("first", "empire");
            Officer second = EntityFactory.CreateOfficer("second", "empire");
            scene.game.AttachNode(first, scene.carrier);
            scene.game.AttachNode(second, scene.carrier);
            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);
            AddBlockadingFleet(scene.game, scene.fallback);
            first.Movement = SerializationHelper.Deserialize<MovementState>(
                SerializationHelper.Serialize(first.Movement)
            );
            second.Movement = second.Movement.CreateCopy();
            TestMovement.AdvanceTo(first.Movement, first.Movement.TransitTicks - 1);
            TestMovement.AdvanceTo(second.Movement, second.Movement.TransitTicks - 1);

            IReadOnlyList<GameResult> results = new MovementTickProcessor(
                scene.movement
            ).ProcessTick(scene.game);

            Assert.AreEqual(expectedCaptures, results.OfType<OfficerCaptureStateResult>().Count());
            Assert.AreEqual(2 - expectedCaptures, results.OfType<UnitArrivedResult>().Count());
            Assert.AreEqual(expectedCaptures > 0, first.IsCaptured);
            Assert.AreEqual(expectedCaptures > 0, second.IsCaptured);
            Assert.IsNull(first.Movement);
            Assert.IsNull(second.Movement);
        }

        [TestCase(false, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, true)]
        [TestCase(true, false, false)]
        [TestCase(true, true, false)]
        [TestCase(true, false, true)]
        public void ProcessTick_RecoveringForceUser_CompletesDuelBeforeArrival(
            bool atArrival,
            bool captured,
            bool killed
        )
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            game.Random = new FixedRNG();
            game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 0 } };
            game.Config.Jedi.MissionParticipantEncounterMinimum = 1;
            game.Config.Jedi.MissionDefenderEncounterMinimum = 60;
            game.Config.Jedi.EncounterProbabilityOffset = -100;
            // Isolate the defender's hit from injuries during ship loss or evasion.
            game.Config.DuelResolution.MinimumInjuryChance = 0;
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 0;
            game.Config.DuelResolution.InjuryBase = 1;
            game.Config.Assassination.KillProbability = killed ? 100 : 0;
            game.Config.DuelResolution.CombatCaptureAvoidance = new()
            {
                { -1000, captured ? 0 : 100 },
            };
            Officer traveler = EntityFactory.CreateOfficer("traveler", "empire");
            traveler.ForceValue = 100;
            if (killed)
                traveler.SetBaseRating(SkillRating.Combat, 0);
            game.AttachNode(traveler, scene.carrier);
            game.GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "recovery-duel",
                        Triggers = new() { new DuelCompletedTrigger() },
                        Actions = new()
                        {
                            new SetEventVariableAction
                            {
                                Key = "duels",
                                Operation = EventVariableOperation.Add,
                                Operand = 1,
                            },
                        },
                    }
                );
            using var session = TestGameData.CreateSession(game);
            Planet checkpoint = atArrival ? scene.fallback : scene.origin;
            if (!atArrival)
                AddForceDefender(game, checkpoint);
            game.DeleteNode(scene.carrier);

            List<GameResult> results = session.Pipeline.ProcessResults(
                new GameResult[]
                {
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = scene.carrier,
                        Location = scene.origin,
                        Reason = UnitDestructionReason.Combat,
                    },
                }
            );
            if (atArrival)
                AddForceDefender(game, checkpoint);
            if (atArrival || (!captured && !killed))
            {
                Assert.IsNotNull(traveler.Movement);
                TestMovement.AdvanceTo(traveler.Movement, traveler.Movement.TransitTicks - 1);
                var processor = new MovementTickProcessor(session.GetService<MovementCommands>());
                results.AddRange(session.Pipeline.ProcessResults(processor.ProcessTick(game)));
            }

            Assert.AreEqual(1, game.EventRuntime.GetVariable("duels"));
            Assert.AreEqual(captured, traveler.IsCaptured);
            Assert.AreEqual(killed, traveler.IsKilled);
            Assert.IsNull(traveler.Movement);
            if (killed)
            {
                Assert.AreSame(checkpoint, traveler.GetParent());
                Assert.AreSame(
                    traveler,
                    results.OfType<OfficerKilledResult>().Single().TargetOfficer
                );
            }
            Assert.AreEqual(
                !captured && !killed,
                results.OfType<UnitArrivedResult>().Any(r => r.Unit == traveler)
            );
            if (captured)
            {
                var capture = results
                    .OfType<OfficerCaptureStateResult>()
                    .Single(r => r.TargetOfficer == traveler);
                Assert.AreSame(checkpoint, capture.Context);
                Assert.AreSame(checkpoint, ((DuelResult)capture.ReportContext).Location);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_DestroyedCarrierWithFailedDiversion_OnlyDecoyFacesEvasion(
            bool major
        )
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            ConfigureRecoveryDetection(scene.game);
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 0 } };
            scene.game.Config.ProbabilityTables.Mission.FleetDecoy = new() { { -1000, 0 } };
            AddBlockadingFleet(scene.game, scene.origin);
            Officer decoy = EntityFactory.CreateOfficer("decoy", "empire");
            decoy.SetBaseRating(SkillRating.Leadership, 50);
            Officer leader = EntityFactory.CreateOfficer("leader", "empire");
            leader.IsMain = major;
            leader.SetBaseRating(SkillRating.Leadership, major ? 1 : 100);
            scene.game.AttachNode(decoy, scene.carrier);
            scene.game.AttachNode(leader, scene.carrier);

            List<GameResult> results = DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.AreSame(
                decoy,
                results.OfType<OfficerCaptureStateResult>().Single().TargetOfficer
            );
            Assert.AreSame(scene.origin, decoy.GetParent());
            Assert.IsNull(decoy.Movement);
            Assert.AreSame(leader, results.OfType<GameObjectEnrouteResult>().Single().GameObject);
            Assert.AreSame(scene.fallback, leader.GetParent());
            Assert.IsTrue(leader.Movement.ResolveEncounterOnArrival);
        }

        [Test]
        public void ProcessTick_RecoveryAtProtectedPlanet_SkipsDetectionAndDuels()
        {
            var scene = BuildRemovedCarrierScene(new ShipInjuryRollsOnly(1));
            ConfigureRecoveryDetection(scene.game);
            Officer officer = EntityFactory.CreateOfficer("traveler", "empire");
            officer.ForceValue = 100;
            scene.game.AttachNode(officer, scene.carrier);
            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);
            scene.fallback.EnergyCapacity = 1;
            scene.game.AttachNode(
                new Building
                {
                    InstanceID = "blocker",
                    OwnerInstanceID = "empire",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    IsDetectionBlocker = true,
                },
                scene.fallback
            );
            AddForceDefender(scene.game, scene.fallback);
            TestMovement.AdvanceTo(officer.Movement, officer.Movement.TransitTicks - 1);

            var results = new MovementTickProcessor(scene.movement).ProcessTick(scene.game);

            Assert.IsFalse(officer.IsCaptured);
            Assert.AreSame(officer, results.OfType<UnitArrivedResult>().Single().Unit);
        }

        [Test]
        public void HandleResults_RecoveryWithGroupTravelTrait_KeepsDecoyWithLeader()
        {
            var scene = BuildRemovedCarrierScene(new ShipInjuryRollsOnly(2));
            scene.fallback.PositionX = 600;
            Officer leader = EntityFactory.CreateOfficer("leader", "empire");
            leader.IsMain = true;
            Officer companion = EntityFactory.CreateOfficer("companion", "empire");
            OfficerTraitDefinition trait = new()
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
            companion.Traits.Add(trait.ID);
            companion.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );
            scene.game.AttachNode(companion, scene.carrier);
            scene.game.AttachNode(leader, scene.carrier);
            var queries = new MovementQueries(scene.game);
            int normalTicks = queries.CalculateTransitTicks(leader, scene.origin, scene.fallback);

            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);

            Assert.Less(leader.Movement.TransitTicks, normalTicks);
            Assert.AreEqual(leader.Movement.TransitTicks, companion.Movement.TransitTicks);
            Assert.AreEqual(leader.InstanceID, companion.Movement.RecoveryLeaderInstanceID);
            Assert.AreEqual(leader.InstanceID, leader.Movement.RecoveryLeaderInstanceID);
        }

        [Test]
        public void HandleResults_ScrappedCarrier_DoesNotTriggerOfficerEncounter()
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 100 } };
            scene.game.Config.ProbabilityTables.Mission.Evasion = new() { { -1000, 0 } };
            AddBlockadingFleet(scene.game, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            List<GameResult> results = scene.resultBus.Publish(
                new GameObjectScrappedResult
                {
                    ScrappedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.IsFalse(officer.IsCaptured);
            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.IsFalse(officer.Movement.ResolveEncounterOnArrival);
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
        }

        [Test]
        public void ProcessTick_DestroyedCarrierRecoveryDeath_PreservesOfficerInScene()
        {
            var scene = BuildRemovedCarrierScene(new SequenceRNG(new[] { 99 }));
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 100 } };
            scene.game.Config.ProbabilityTables.Mission.Evasion = new() { { -1000, 0 } };
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            DestroyCarrier(scene.game, scene.resultBus, scene.carrier);
            Assert.IsFalse(officer.IsKilled);
            scene.game.Config.Assassination.KillProbability = 100;
            AddBlockadingFleet(scene.game, scene.fallback);
            TestMovement.AdvanceTo(officer.Movement, officer.Movement.TransitTicks - 1);

            IReadOnlyList<GameResult> results = new MovementTickProcessor(
                scene.movement
            ).ProcessTick(scene.game);

            Assert.IsTrue(officer.IsKilled);
            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.AreSame(
                officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(
                    officer.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.IsTrue(
                results.OfType<OfficerKilledResult>().Any(result => result.TargetOfficer == officer)
            );
        }

        [Test]
        public void HandleResults_OfficerReactivatedAfterLosingPlanet_StartsTransitToNearestSafePlanet()
        {
            var scene = BuildBlockadeRetargetingScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.origin);
            scene.game.SetNodeEnabled(officer, false);
            scene.game.ChangeOwnership(scene.origin, "rebels");
            AddBlockadingFleet(scene.game, scene.blockadedDestination);

            ReactivateOfficer(scene.game, scene.resultBus, officer);

            Assert.AreSame(scene.nearestSafeDestination, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.AreEqual(scene.origin.GetPosition(), officer.Movement.OriginPosition);
            Assert.AreEqual("officer-returns", officer.Movement.SourceEventInstanceID);
        }

        [Test]
        public void HandleResults_OfficerReactivatedOnFriendlyPlanet_RemainsAtStation()
        {
            var scene = BuildBlockadeRetargetingScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.origin);
            scene.game.SetNodeEnabled(officer, false);

            ReactivateOfficer(scene.game, scene.resultBus, officer);

            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_CaptiveReactivatedOnCaptorPlanet_RemainsInCustody()
        {
            var scene = BuildBlockadeRetargetingScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "empire";
            scene.game.AttachNode(officer, scene.origin);
            scene.game.SetNodeEnabled(officer, false);

            ReactivateOfficer(scene.game, scene.resultBus, officer);

            Assert.IsTrue(officer.IsCaptured);
            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_OfficerReactivatedWhileInTransit_PreservesMovement()
        {
            var scene = BuildBlockadeRetargetingScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.origin);
            scene.movement.RequestMove(officer, scene.blockadedDestination);
            MovementState existingMovement = officer.Movement;
            scene.game.SetNodeEnabled(officer, false);
            scene.game.ChangeOwnership(scene.blockadedDestination, "rebels");

            ReactivateOfficer(scene.game, scene.resultBus, officer);

            Assert.IsNotNull(existingMovement);
            Assert.AreSame(existingMovement, officer.Movement);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_PreviousBlockadedLocationWithCarrier_PrefersCarrier(
            bool departedFromCarrier
        )
        {
            var scene = BuildBlockadeRetargetingScene();
            CapitalShip carrier = AddFriendlyCarrier(
                scene.game,
                scene.origin,
                "previous-carrier",
                1
            );
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, departedFromCarrier ? carrier : scene.origin);
            scene.movement.RequestMove(fighter, scene.blockadedDestination);
            scene.origin.OwnerInstanceID = null;
            AddBlockadingFleet(scene.game, scene.origin);
            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            Assert.IsTrue(
                BlockadeQueries.IsBlockadedFor(null, scene.origin, fighter.GetOwnerInstanceID())
            );

            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(carrier, fighter.GetParent());
            Assert.AreEqual(
                scene.origin.InstanceID,
                fighter.Movement.NextLeg.DestinationPlanetInstanceID
            );
        }

        [Test]
        public void HandleResults_RemoteFleetAtBlockadedPlanet_RemainsEligibleForCarrierRecovery()
        {
            var scene = BuildBlockadeRetargetingScene();
            Planet carrierPlanet = new Planet
            {
                InstanceID = "remote-carrier-planet",
                IsColonized = true,
                PositionX = 101,
            };
            scene.game.AttachNode(carrierPlanet, scene.origin.GetParent());
            CapitalShip carrier = AddFriendlyCarrier(
                scene.game,
                carrierPlanet,
                "remote-carrier",
                1
            );
            AddFriendlyCarrier(scene.game, scene.fartherSafeDestination, "farther-carrier", 1);
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.origin);
            scene.movement.RequestMove(fighter, scene.blockadedDestination);
            scene.origin.OwnerInstanceID = "rebels";
            scene.nearestSafeDestination.OwnerInstanceID = "rebels";
            scene.fartherSafeDestination.OwnerInstanceID = "rebels";
            scene.blockadedDestination.OwnerInstanceID = null;
            AddBlockadingFleet(scene.game, carrierPlanet);
            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            Assert.IsTrue(
                BlockadeQueries.IsBlockadedFor(null, carrierPlanet, fighter.GetOwnerInstanceID())
            );

            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(carrier, fighter.GetParent());
            Assert.AreEqual(
                carrierPlanet.InstanceID,
                fighter.Movement.NextLeg.DestinationPlanetInstanceID
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_CombatDestroyedCarrierWithInboundFighter_PreservesUnfinishedLeg(
            bool continuedJourney
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.game.Config.Movement.SameSectorMinTransitTicks = 5;
            scene.carrier.StarfighterCapacity = 1;
            Planet outboundDestination = new Planet
            {
                InstanceID = "outbound-destination",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 200,
            };
            scene.game.AttachNode(outboundDestination, scene.origin.GetParent());
            Starfighter fighter = EntityFactory.CreateStarfighter("incoming-fighter", "empire");
            fighter.Hyperdrive = 1;
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.fallback);
            scene.movement.RequestMove(
                fighter,
                continuedJourney ? outboundDestination : scene.carrier
            );
            new MovementTickProcessor(scene.movement).ProcessTick(scene.game);
            if (continuedJourney)
                scene.movement.RedirectMovement(fighter, scene.carrier, new List<GameResult>());
            MovementState movement = fighter.Movement;
            MovementState before = movement.CreateCopy();
            Planet legDestination = continuedJourney ? outboundDestination : scene.origin;
            int onwardTicks = new MovementQueries(scene.game).CalculateTransitTicks(
                fighter,
                legDestination,
                scene.fallback
            );
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(movement, fighter.Movement);
            Assert.AreSame(scene.fallback, fighter.GetParent());
            Assert.AreEqual(before.CurrentPosition, movement.CurrentPosition);
            Assert.AreEqual(before.TicksElapsed, movement.TicksElapsed);
            Assert.AreEqual(before.PreviousLocationInstanceID, movement.PreviousLocationInstanceID);
            Assert.AreEqual(legDestination.InstanceID, movement.DestinationPlanetInstanceID);
            Assert.AreEqual(legDestination.GetPosition(), movement.NextLeg.OriginPosition);
            Assert.AreEqual(
                before.TransitTicks - before.TicksElapsed + onwardTicks,
                movement.TicksRemaining()
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_ScrappedCarrierWithAnotherLocalFleet_KeepsArrivalInSystem(
            bool troops
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.game.Config.Movement.SameSectorMinTransitTicks = 5;
            scene.carrier.StarfighterCapacity = 1;
            scene.carrier.RegimentCapacity = 1;
            CapitalShip local = AddFriendlyCarrier(scene.game, scene.origin, "local", 1);
            local.RegimentCapacity = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.Hyperdrive = 1;
            IManufacturable unit = troops
                ? EntityFactory.CreateRegiment("troops", "empire")
                : fighter;
            unit.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(unit, scene.fallback);
            scene.movement.RequestMove(unit, scene.carrier);
            Assert.AreSame(scene.carrier, unit.GetParent());
            var ticker = new MovementTickProcessor(scene.movement);
            ticker.ProcessTick(scene.game);
            int remaining = unit.Movement.TicksRemaining();
            MaintenanceCommands maintenance = new MaintenanceCommands(scene.game, new FixedRNG());
            maintenance.ResultsProduced += results => scene.resultBus.Publish(results);

            Assert.IsTrue(maintenance.TryScrap(new[] { scene.carrier }, "empire"));

            Assert.AreSame(local, unit.GetParent());
            Assert.AreEqual(remaining, unit.Movement.TicksRemaining());
            for (int tick = 0; tick < remaining; tick++)
                ticker.ProcessTick(scene.game);
            Assert.IsNull(unit.Movement);
            Assert.AreSame(local, unit.GetParent());
        }

        [Test]
        public void HandleResults_CarrierLostDuringWithdrawal_IncomingRegimentFollowsSurvivingCarrier()
        {
            var scene = BuildRemovedCarrierScene();
            Planet launch = new Planet
            {
                InstanceID = "launch",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = -200,
            };
            CapitalShip survivor = new CapitalShip
            {
                InstanceID = "survivor",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 100,
                Hyperdrive = 1,
                RegimentCapacity = 3,
            };
            scene.carrier.RegimentCapacity = 1;
            scene.game.AttachNode(launch, scene.origin.GetParent());
            scene.game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "small",
                    OwnerInstanceID = "empire",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    CurrentHullStrength = 100,
                    Hyperdrive = 1,
                    RegimentCapacity = 1,
                },
                scene.fleet
            );
            scene.game.AttachNode(survivor, scene.fleet);
            Regiment incoming = EntityFactory.CreateRegiment("incoming", "empire");
            Regiment direct = EntityFactory.CreateRegiment("direct", "empire");
            incoming.ManufacturingStatus = ManufacturingStatus.Complete;
            direct.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(incoming, launch);
            scene.game.AttachNode(direct, launch);
            scene.movement.RequestMove(incoming, scene.carrier);
            scene.movement.RequestMove(direct, survivor);
            new MovementTickProcessor(scene.movement).ProcessTick(scene.game);
            MovementState journey = incoming.Movement;
            int elapsed = journey.TicksElapsed;

            scene.game.DeleteNode(scene.carrier);
            scene.movement.RequestMove(scene.fleet, scene.fallback);
            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(survivor, incoming.GetParent());
            Assert.AreSame(journey, incoming.Movement);
            Assert.AreEqual(elapsed, journey.TicksElapsed);
            Assert.AreEqual(scene.origin.InstanceID, journey.DestinationPlanetInstanceID);
            Assert.AreEqual(
                scene.fallback.InstanceID,
                journey.NextLeg?.DestinationPlanetInstanceID
            );
            Assert.AreEqual(direct.Movement.TicksRemaining(), journey.TicksRemaining());
        }

        [Test]
        public void HandleResults_RegimentAndSpecialForcesInbound_PreserveUnfinishedTravel()
        {
            (
                GameRoot game,
                Planet origin,
                Planet blockadedDestination,
                Planet nearestSafeDestination,
                Planet fartherSafeDestination,
                Planet blockade,
                MovementCommands movement,
                GameResultBus resultBus
            ) scene = BuildBlockadeRetargetingScene();
            Regiment regiment = EntityFactory.CreateRegiment("regiment", "empire");
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(regiment, scene.origin);
            scene.game.AttachNode(specialForces, scene.origin);

            scene.movement.RequestMove(regiment, scene.blockadedDestination);
            scene.movement.RequestMove(specialForces, scene.blockadedDestination);
            new MovementTickProcessor(scene.movement).ProcessTick(scene.game);

            IMovable[] units = { regiment, specialForces };
            foreach (IMovable unit in units)
            {
                unit.Movement.SetPosition(new Point(10, 0));
                MovementState movement = unit.Movement;
                unit.Movement = TestMovement.Create(
                    transitTicks: movement.TransitTicks,
                    ticksElapsed: movement.TicksElapsed,
                    originPosition: movement.OriginPosition,
                    currentPosition: movement.CurrentPosition,
                    movementGroupID: movement.MovementGroupID,
                    resolveEncounterOnArrival: true,
                    previousLocationInstanceID: movement.PreviousLocationInstanceID,
                    destinationPlanetInstanceID: movement.DestinationPlanetInstanceID
                );
            }

            Dictionary<IMovable, Point> currentPositions = units.ToDictionary(
                unit => unit,
                unit => unit.Movement.CurrentPosition
            );
            Dictionary<IMovable, string> movementGroupIDs = units.ToDictionary(
                unit => unit,
                unit => unit.Movement.MovementGroupID
            );

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            List<GameResult> results = ProcessBlockadeStart(
                scene.game,
                scene.blockade,
                scene.resultBus
            );

            foreach (IMovable unit in units)
            {
                Assert.AreSame(scene.origin, unit.GetParent());
                Assert.AreEqual(scene.origin.GetPosition(), unit.Movement.OriginPosition);
                Assert.AreEqual(
                    scene.blockadedDestination.GetPosition(),
                    unit.Movement.NextLeg.OriginPosition
                );
                Assert.AreEqual(
                    scene.origin.InstanceID,
                    unit.Movement.NextLeg.DestinationPlanetInstanceID
                );
                Assert.AreEqual(currentPositions[unit], unit.Movement.CurrentPosition);
                Assert.AreEqual(movementGroupIDs[unit], unit.Movement.MovementGroupID);
                Assert.IsTrue(unit.Movement.ResolveEncounterOnArrival);
                Assert.AreEqual(1, unit.Movement.TicksElapsed);
            }

            CollectionAssert.AreEquivalent(
                units,
                results
                    .OfType<GameObjectEnrouteResult>()
                    .Select(result => result.GameObject)
                    .ToArray()
            );
            Assert.IsEmpty(results.OfType<EvacuationLossesResult>());
        }

        [TestCase(0)]
        [TestCase(1)]
        public void HandleResults_DefenderOwnedInboundStarfighter_PrefersPreviousLocation(
            int hyperdrive
        )
        {
            (
                GameRoot game,
                Planet origin,
                Planet blockadedDestination,
                Planet nearestSafeDestination,
                Planet fartherSafeDestination,
                Planet blockade,
                MovementCommands movement,
                GameResultBus resultBus
            ) scene = BuildBlockadeRetargetingScene();
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            starfighter.Hyperdrive = hyperdrive;
            scene.game.AttachNode(starfighter, scene.origin);
            scene.movement.RequestMove(starfighter, scene.blockadedDestination);
            MovementState movement = starfighter.Movement;
            movement.SetPosition(new Point(90, 0));
            movement = TestMovement.Create(
                transitTicks: movement.TransitTicks,
                originPosition: movement.OriginPosition,
                currentPosition: movement.CurrentPosition,
                movementGroupID: movement.MovementGroupID,
                sourceEventInstanceID: "movement-source",
                previousLocationInstanceID: movement.PreviousLocationInstanceID,
                destinationPlanetInstanceID: movement.DestinationPlanetInstanceID
            );
            starfighter.Movement = movement;

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            List<GameResult> results = ProcessBlockadeStart(
                scene.game,
                scene.blockade,
                scene.resultBus
            );

            Assert.AreSame(scene.origin, starfighter.GetParent());
            Assert.IsNotNull(starfighter.Movement);
            Assert.AreSame(movement, starfighter.Movement);
            Assert.AreEqual(scene.origin.GetPosition(), starfighter.Movement.OriginPosition);
            Assert.AreEqual(movement.CurrentPosition, starfighter.Movement.CurrentPosition);
            Assert.AreEqual(movement.MovementGroupID, starfighter.Movement.MovementGroupID);
            Assert.AreEqual("movement-source", starfighter.Movement.SourceEventInstanceID);
            Assert.AreEqual(0, starfighter.Movement.TicksElapsed);
            Assert.IsTrue(
                results
                    .OfType<GameObjectEnrouteResult>()
                    .Any(result => ReferenceEquals(result.GameObject, starfighter))
            );
            Assert.IsFalse(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Any(result => ReferenceEquals(result.DestroyedObject, starfighter))
            );
        }

        [TestCase(0)]
        [TestCase(1)]
        public void HandleResults_InboundStarfighter_KeepsOutboundTimeBeforeReturnTrip(
            int hyperdrive
        )
        {
            var scene = BuildBlockadeRetargetingScene();
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.Hyperdrive = hyperdrive;
            scene.game.AttachNode(fighter, scene.origin);
            scene.movement.RequestMove(fighter, scene.blockadedDestination);
            int outboundTicks = fighter.Movement.TransitTicks;
            TestMovement.AdvanceTo(fighter.Movement, 1);
            fighter.Movement.SetPosition(new Point(10, 0));
            int returnTicks = new MovementQueries(scene.game).CalculateTransitTicks(
                fighter,
                scene.blockadedDestination,
                scene.origin
            );

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreEqual(outboundTicks - 1 + returnTicks, fighter.Movement.TicksRemaining());
            MovementTickProcessor processor = new(scene.movement);
            for (int tick = 0; tick < outboundTicks - 1; tick++)
                processor.ProcessTick(scene.game);

            Assert.IsNotNull(fighter.Movement);
            Assert.AreEqual(
                scene.blockadedDestination.GetPosition(),
                fighter.Movement.CurrentPosition
            );
            Assert.AreEqual(returnTicks, fighter.Movement.TicksRemaining());
            for (int tick = 0; tick < returnTicks; tick++)
                processor.ProcessTick(scene.game);

            Assert.IsNull(fighter.Movement);
            Assert.AreSame(scene.origin, fighter.GetParent());
        }

        [Test]
        public void HandleResults_RetargetedStarfighter_ReturnsToVisitedOrigin()
        {
            var scene = BuildBlockadeRetargetingScene();
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.origin);
            scene.movement.RequestMove(fighter, scene.blockadedDestination);
            fighter.Movement.SetPosition(new Point(90, 0));
            var originBlockade = AddBlockadingFleet(scene.game, scene.origin);
            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);
            Assert.AreSame(scene.nearestSafeDestination, fighter.GetParent());
            Assert.AreEqual(scene.blockadedDestination.InstanceID, fighter.LastParentInstanceID);
            fighter.Movement = SerializationHelper.Deserialize<MovementState>(
                SerializationHelper.Serialize(fighter.Movement)
            );
            fighter.LastParentNode = null;

            scene.game.DeleteNode(originBlockade.fleet);
            AddBlockadingFleet(scene.game, scene.nearestSafeDestination);
            ProcessBlockadeStart(scene.game, scene.nearestSafeDestination, scene.resultBus);

            Assert.AreSame(scene.origin, fighter.GetParent());
        }

        [Test]
        public void HandleResults_UnavailableOrigin_OrdersFallbacksFromBlockedDestination()
        {
            var scene = BuildBlockadeRetargetingScene();
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.origin);
            scene.movement.RequestMove(fighter, scene.blockadedDestination);
            fighter.Movement.SetPosition(new Point(195, 0));
            scene.origin.OwnerInstanceID = "rebels";

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(scene.nearestSafeDestination, fighter.GetParent());
        }

        [Test]
        public void HandleResults_NearerCarrier_PrefersFriendlyWorldBeforeRemoteFleet()
        {
            var scene = BuildBlockadeRetargetingScene();
            Planet carrierPlanet = new Planet
            {
                InstanceID = "carrier-planet",
                PositionX = 101,
                IsColonized = true,
            };
            scene.game.AttachNode(carrierPlanet, scene.origin.GetParentOfType<PlanetSector>());
            AddFriendlyCarrier(scene.game, carrierPlanet, "carrier", 2);
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.origin);
            scene.movement.RequestMove(fighter, scene.blockadedDestination);
            fighter.Movement.SetPosition(new Point(100, 0));
            scene.origin.OwnerInstanceID = "rebels";

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(scene.nearestSafeDestination, fighter.GetParent());
        }

        [Test]
        public void HandleResults_PreviousCarrierFull_ReturnsToItsPlanet()
        {
            var scene = BuildBlockadeRetargetingScene();
            CapitalShip carrier = AddFriendlyCarrier(scene.game, scene.origin, "carrier", 1);
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, carrier);
            scene.movement.RequestMove(fighter, scene.blockadedDestination);
            scene.game.AttachNode(EntityFactory.CreateStarfighter("occupant", "empire"), carrier);
            fighter.Movement.SetPosition(new Point(90, 0));

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(scene.origin, fighter.GetParent());
        }

        [Test]
        public void HandleResults_InboundCarrierStillValid_RetainsItsDestinationAndTiming()
        {
            var scene = BuildBlockadeRetargetingScene();
            CapitalShip carrier = AddFriendlyCarrier(
                scene.game,
                scene.blockadedDestination,
                "carrier",
                1
            );
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.origin);
            Assert.IsTrue(scene.movement.TryRequestMove(fighter, carrier));
            MovementState movement = fighter.Movement;
            scene.blockadedDestination.OwnerInstanceID = "third-faction";
            AddBlockadingFleet(scene.game, scene.blockadedDestination);

            List<GameResult> results = ProcessBlockadeStart(
                scene.game,
                scene.blockade,
                scene.resultBus
            );

            Assert.AreSame(carrier, fighter.GetParent());
            Assert.AreSame(movement, fighter.Movement);
            Assert.IsNull(movement.NextLeg);
            Assert.IsEmpty(results.OfType<GameObjectEnrouteResult>());
        }

        [Test]
        public void HandleResults_CurrentSystemHasCarriers_PrefersMostAvailableCapacity()
        {
            var scene = BuildBlockadeRetargetingScene();
            AddFriendlyCarrier(scene.game, scene.blockadedDestination, "small-carrier", 1);
            CapitalShip largeCarrier = AddFriendlyCarrier(
                scene.game,
                scene.blockadedDestination,
                "large-carrier",
                5
            );
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.origin);
            scene.movement.RequestMove(fighter, scene.blockadedDestination);
            scene.blockadedDestination.OwnerInstanceID = "third-faction";
            AddBlockadingFleet(scene.game, scene.blockadedDestination);

            Assert.IsTrue(BlockadeQueries.IsBlockaded(null, scene.blockadedDestination));

            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(largeCarrier, fighter.GetParent());
        }

        [Test]
        public void HandleResults_DeliveringStarfighter_PrefersItsProductionPlanet()
        {
            var scene = BuildBlockadeRetargetingScene();
            Starfighter starfighter = EntityFactory.CreateStarfighter("delivery", "empire");
            starfighter.ManufacturingStatus = ManufacturingStatus.Delivering;
            starfighter.ProducerPlanetID = scene.origin.InstanceID;
            scene.game.AttachNode(starfighter, scene.blockadedDestination);
            scene.movement.RequestMove(starfighter, scene.blockadedDestination, scene.origin);
            int outboundTicks = starfighter.Movement.TransitTicks;
            starfighter.Movement.SetPosition(new Point(90, 0));
            Assert.IsNull(starfighter.GetLastParent());

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(scene.origin, starfighter.GetParent());
            Assert.IsNotNull(starfighter.Movement);
            Assert.AreEqual(ManufacturingStatus.Delivering, starfighter.ManufacturingStatus);
            int remainingTicks =
                outboundTicks
                + new MovementQueries(scene.game).CalculateTransitTicks(
                    starfighter,
                    scene.blockadedDestination,
                    scene.origin
                );
            Assert.AreEqual(remainingTicks, starfighter.Movement.TicksRemaining());
            List<GameResult> arrivalResults = new();
            MovementTickProcessor processor = new(scene.movement);
            for (int tick = 0; tick < remainingTicks; tick++)
                arrivalResults.AddRange(processor.ProcessTick(scene.game));

            Assert.IsNull(starfighter.Movement);
            Assert.AreEqual(ManufacturingStatus.Complete, starfighter.ManufacturingStatus);
            Assert.AreSame(
                scene.origin,
                arrivalResults.OfType<UnitArrivedResult>().Single().Destination
            );
        }

        [Test]
        public void HandleResults_PreviousParentReferenceMissing_UsesItsSavedIdentity()
        {
            var scene = BuildBlockadeRetargetingScene();
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(starfighter, scene.origin);
            scene.movement.RequestMove(starfighter, scene.blockadedDestination);
            starfighter.Movement.SetPosition(new Point(90, 0));
            starfighter.LastParentNode = null;

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(scene.origin, starfighter.GetParent());
            Assert.IsNotNull(starfighter.Movement);
        }

        [TestCase("captured")]
        [TestCase("blockaded")]
        [TestCase("removed")]
        public void HandleResults_PreviousLocationUnavailable_UsesAnotherSafeDestination(
            string unavailableReason
        )
        {
            var scene = BuildBlockadeRetargetingScene();
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(starfighter, scene.origin);
            scene.movement.RequestMove(starfighter, scene.blockadedDestination);
            starfighter.Movement.SetPosition(new Point(90, 0));
            if (unavailableReason == "captured")
                scene.origin.OwnerInstanceID = "rebels";
            else if (unavailableReason == "blockaded")
                AddBlockadingFleet(scene.game, scene.origin);
            else
                scene.game.DeleteNode(scene.origin);

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(scene.nearestSafeDestination, starfighter.GetParent());
            Assert.IsNotNull(starfighter.Movement);
        }

        [Test]
        public void HandleResults_InboundStarfighterWithoutSafeDestination_IsDestroyed()
        {
            var scene = BuildBlockadeRetargetingScene();
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(starfighter, scene.origin);
            scene.movement.RequestMove(starfighter, scene.blockadedDestination);
            scene.origin.OwnerInstanceID = "rebels";
            scene.nearestSafeDestination.OwnerInstanceID = "rebels";
            scene.fartherSafeDestination.OwnerInstanceID = "rebels";

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            List<GameResult> results = ProcessBlockadeStart(
                scene.game,
                scene.blockade,
                scene.resultBus
            );

            Assert.IsNull(scene.game.GetSceneNodeByInstanceID<Starfighter>(starfighter.InstanceID));
            Assert.AreSame(
                starfighter,
                results.OfType<GameObjectDestroyedResult>().Single().DestroyedObject
            );
        }

        [Test]
        public void HandleResults_FighterArrivesBeforeBlockadeReaction_RemainsAvailableForCombat()
        {
            var scene = BuildBlockadeRetargetingScene();
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            starfighter.MaxSquadronSize = 12;
            starfighter.CurrentSquadronSize = 12;
            scene.game.AttachNode(starfighter, scene.origin);
            scene.movement.RequestMove(starfighter, scene.blockadedDestination);
            TestMovement.AdvanceTo(starfighter.Movement, starfighter.Movement.TransitTicks - 1);
            CapitalShip blockader = AddBlockadingFleet(scene.game, scene.blockadedDestination).ship;
            blockader.MaxHullStrength = 100;
            blockader.CurrentHullStrength = 100;

            new MovementTickProcessor(scene.movement).ProcessTick(scene.game);
            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(scene.blockadedDestination, starfighter.GetParent());
            Assert.IsNull(starfighter.Movement);
            SpaceCombatQueries combat = new(scene.game, new MovementQueries(scene.game));
            Assert.IsTrue(
                combat.TryFindContestedForces(
                    new HashSet<string>(),
                    out Planet contestedPlanet,
                    out _,
                    out _,
                    out _,
                    out _
                )
            );
            Assert.AreSame(scene.blockadedDestination, contestedPlanet);
        }

        [Test]
        public void HandleResults_ExcludedInboundUnits_ContinueToDestination()
        {
            (
                GameRoot game,
                Planet origin,
                Planet blockadedDestination,
                Planet nearestSafeDestination,
                Planet fartherSafeDestination,
                Planet blockade,
                MovementCommands movement,
                GameResultBus resultBus
            ) scene = BuildBlockadeRetargetingScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            SpecialForces missionForces = new SpecialForces
            {
                InstanceID = "mission-forces",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            StubMission mission = new StubMission("empire", scene.blockadedDestination.InstanceID)
            {
                InstanceID = "mission",
            };
            Fleet fleet = EntityFactory.CreateFleet("inbound-fleet", "empire");
            CapitalShip fleetShip = new CapitalShip
            {
                InstanceID = "inbound-fleet-ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                Hyperdrive = 1,
                StarfighterCapacity = 1,
            };
            Starfighter carriedStarfighter = EntityFactory.CreateStarfighter(
                "carried-fighter",
                "empire"
            );
            carriedStarfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            Fleet capitalShipSource = EntityFactory.CreateFleet("capital-ship-source", "empire");
            CapitalShip sourceAnchor = new CapitalShip
            {
                InstanceID = "source-anchor",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            CapitalShip independentCapitalShip = new CapitalShip
            {
                InstanceID = "independent-capital-ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                Hyperdrive = 1,
            };
            Fleet capitalShipDestination = EntityFactory.CreateFleet(
                "capital-ship-destination",
                "empire"
            );

            scene.game.AttachNode(officer, scene.origin);
            scene.game.AttachNode(missionForces, scene.origin);
            scene.game.AttachNode(mission, scene.blockadedDestination);
            scene.game.AttachNode(fleet, scene.origin);
            scene.game.AttachNode(fleetShip, fleet);
            scene.game.AttachNode(carriedStarfighter, fleetShip);
            scene.game.AttachNode(capitalShipSource, scene.origin);
            scene.game.AttachNode(sourceAnchor, capitalShipSource);
            scene.game.AttachNode(independentCapitalShip, capitalShipSource);
            scene.game.AttachNode(capitalShipDestination, scene.blockadedDestination);

            scene.movement.RequestMove(officer, scene.blockadedDestination);
            scene.movement.SendToMission(new IMissionParticipant[] { missionForces }, mission);
            scene.movement.RequestMove(fleet, scene.blockadedDestination);
            scene.movement.RequestMove(independentCapitalShip, capitalShipDestination);

            Dictionary<IMovable, MovementState> movements = new IMovable[]
            {
                officer,
                missionForces,
                fleet,
                independentCapitalShip,
            }.ToDictionary(unit => unit, unit => unit.Movement);

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            List<GameResult> results = ProcessBlockadeStart(
                scene.game,
                scene.blockade,
                scene.resultBus
            );

            Assert.AreSame(scene.blockadedDestination, officer.GetParent());
            Assert.AreSame(mission, missionForces.GetParent());
            Assert.AreSame(scene.blockadedDestination, fleet.GetParent());
            Assert.AreSame(capitalShipDestination, independentCapitalShip.GetParent());
            Assert.AreSame(fleetShip, carriedStarfighter.GetParent());
            Assert.IsNull(carriedStarfighter.Movement);
            foreach (KeyValuePair<IMovable, MovementState> movement in movements)
                Assert.AreSame(movement.Value, movement.Key.Movement);
            Assert.IsEmpty(results.OfType<GameObjectEnrouteResult>());
            Assert.IsEmpty(results.OfType<GameObjectDestroyedResult>());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_InboundHeadquarters_PrefersOriginThenNearestSafePlanet(
            bool originHasRoom
        )
        {
            var scene = BuildBlockadeRetargetingScene();
            Building headquarters = EntityFactory.CreateBuilding("hq", "empire");
            headquarters.BuildingType = BuildingType.Headquarters;
            headquarters.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(headquarters, scene.blockadedDestination);
            headquarters.Movement = TestMovement.Create(
                transitTicks: 10,
                ticksElapsed: 1,
                previousLocationInstanceID: scene.origin.InstanceID,
                destinationPlanetInstanceID: scene.blockadedDestination.InstanceID
            );
            if (!originHasRoom)
                scene.origin.EnergyCapacity = 0;
            AddBlockadingFleet(scene.game, scene.blockadedDestination);

            List<GameResult> results = ProcessBlockadeStart(
                scene.game,
                scene.blockade,
                scene.resultBus
            );

            Planet expected = originHasRoom ? scene.origin : scene.nearestSafeDestination;
            Assert.AreSame(expected, headquarters.GetParent());
            Assert.AreEqual(
                expected.InstanceID,
                headquarters.Movement.NextLeg.DestinationPlanetInstanceID
            );
            Assert.IsEmpty(results.OfType<GameObjectDestroyedResult>());
        }

        [Test]
        public void HandleResults_InTransitBuilding_IsDestroyed()
        {
            (
                GameRoot game,
                Planet origin,
                Planet blockadedDestination,
                Planet nearestSafeDestination,
                Planet fartherSafeDestination,
                Planet blockade,
                MovementCommands movement,
                GameResultBus resultBus
            ) scene = BuildBlockadeRetargetingScene();
            Building building = EntityFactory.CreateBuilding("building", "empire");
            building.ManufacturingStatus = ManufacturingStatus.Delivering;
            scene.game.AttachNode(building, scene.blockadedDestination);
            scene.movement.RequestMove(building, scene.blockadedDestination, scene.origin);

            (Fleet blockader, _) = AddBlockadingFleet(scene.game, scene.blockadedDestination);
            List<GameResult> results = ProcessBlockadeStart(
                scene.game,
                scene.blockade,
                scene.resultBus
            );

            Assert.IsNull(scene.game.GetSceneNodeByInstanceID<Building>(building.InstanceID));
            GameObjectDestroyedResult destroyed = results
                .OfType<GameObjectDestroyedResult>()
                .Single();
            Assert.AreSame(building, destroyed.DestroyedObject);
            Assert.AreSame(blockader, destroyed.DestroyedBy);
            Assert.IsNull(destroyed.SourceEventInstanceID);
            Assert.AreSame(scene.blockadedDestination, destroyed.Context);
        }

        [Test]
        public void HandleResults_NoValidFallback_DestroysAutoroutedUnit()
        {
            (
                GameRoot game,
                Planet origin,
                Planet blockadedDestination,
                Planet nearestSafeDestination,
                Planet fartherSafeDestination,
                Planet blockade,
                MovementCommands movement,
                GameResultBus resultBus
            ) scene = BuildBlockadeRetargetingScene();
            Regiment regiment = EntityFactory.CreateRegiment("regiment", "empire");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(regiment, scene.origin);
            scene.movement.RequestMove(regiment, scene.blockadedDestination);
            scene.origin.OwnerInstanceID = "rebels";
            scene.nearestSafeDestination.OwnerInstanceID = "rebels";
            scene.fartherSafeDestination.OwnerInstanceID = "rebels";

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            List<GameResult> results = ProcessBlockadeStart(
                scene.game,
                scene.blockade,
                scene.resultBus
            );

            Assert.IsNull(scene.game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID));
            GameObjectDestroyedResult destroyed = results
                .OfType<GameObjectDestroyedResult>()
                .Single();
            Assert.AreSame(regiment, destroyed.DestroyedObject);
            Assert.AreSame(scene.blockadedDestination, destroyed.Context);
        }

        [Test]
        public void HandleResults_BlockaderOwnedInboundUnit_Continues()
        {
            (
                GameRoot game,
                Planet origin,
                Planet blockadedDestination,
                Planet nearestSafeDestination,
                Planet fartherSafeDestination,
                Planet blockade,
                MovementCommands movement,
                GameResultBus resultBus
            ) scene = BuildBlockadeRetargetingScene();
            scene.fartherSafeDestination.OwnerInstanceID = "rebels";
            (Fleet blockadingFleet, CapitalShip blockadingShip) = AddBlockadingFleet(
                scene.game,
                scene.blockadedDestination,
                starfighterCapacity: 1
            );
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "rebels");
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(starfighter, scene.fartherSafeDestination);
            scene.movement.RequestMove(starfighter, blockadingFleet);
            MovementState movement = starfighter.Movement;

            List<GameResult> results = ProcessBlockadeStart(
                scene.game,
                scene.blockade,
                scene.resultBus
            );

            Assert.AreSame(blockadingShip, starfighter.GetParent());
            Assert.AreSame(movement, starfighter.Movement);
            Assert.IsFalse(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Any(result => ReferenceEquals(result.DestroyedObject, starfighter))
            );
            Assert.IsFalse(
                results
                    .OfType<GameObjectEnrouteResult>()
                    .Any(result => ReferenceEquals(result.GameObject, starfighter))
            );
        }

        [Test]
        public void HandleResults_PreviousLocationUnavailable_PrefersNearestFriendlyCarrier()
        {
            (
                GameRoot game,
                Planet origin,
                Planet blockadedDestination,
                Planet nearestSafeDestination,
                Planet fartherSafeDestination,
                Planet blockade,
                MovementCommands movement,
                GameResultBus resultBus
            ) scene = BuildBlockadeRetargetingScene();
            Planet carrierLocation = new Planet
            {
                InstanceID = "carrier-location",
                IsColonized = false,
                PositionX = 105,
                PositionY = 0,
            };
            PlanetSector sector = scene.blockadedDestination.GetParentOfType<PlanetSector>();
            scene.game.AttachNode(carrierLocation, sector);
            Fleet carrierFleet = EntityFactory.CreateFleet("carrier-fleet", "empire");
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                StarfighterCapacity = 1,
            };
            scene.game.AttachNode(carrierFleet, carrierLocation);
            scene.game.AttachNode(carrier, carrierFleet);
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(starfighter, scene.origin);
            scene.movement.RequestMove(starfighter, scene.blockadedDestination);
            starfighter.Movement.SetPosition(new Point(100, 0));
            scene.origin.OwnerInstanceID = "rebels";
            scene.nearestSafeDestination.OwnerInstanceID = "rebels";
            scene.fartherSafeDestination.OwnerInstanceID = "rebels";
            scene.blockadedDestination.OwnerInstanceID = "third-faction";

            AddBlockadingFleet(scene.game, scene.blockadedDestination);
            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(carrier, starfighter.GetParent());
            Assert.IsNotNull(starfighter.Movement);
        }

        [Test]
        public void HandleResults_BlockadedFallback_IsSkipped()
        {
            (
                GameRoot game,
                Planet origin,
                Planet blockadedDestination,
                Planet nearestSafeDestination,
                Planet fartherSafeDestination,
                Planet blockade,
                MovementCommands movement,
                GameResultBus resultBus
            ) scene = BuildBlockadeRetargetingScene();
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(starfighter, scene.origin);
            scene.movement.RequestMove(starfighter, scene.blockadedDestination);
            starfighter.Movement.SetPosition(new Point(140, 0));
            scene.origin.OwnerInstanceID = "rebels";
            scene.blockadedDestination.OwnerInstanceID = "third-faction";
            AddBlockadingFleet(scene.game, scene.nearestSafeDestination);
            AddBlockadingFleet(scene.game, scene.blockadedDestination);

            ProcessBlockadeStart(scene.game, scene.blockade, scene.resultBus);

            Assert.AreSame(scene.fartherSafeDestination, starfighter.GetParent());
            Assert.IsNotNull(starfighter.Movement);
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithKilledOfficer_DoesNotRecoverPersonnel()
        {
            var scene = BuildRemovedCarrierScene();
            AddFriendlyCarrier(scene.game, scene.origin, "surviving-carrier", 1);
            Officer officer = EntityFactory.CreateOfficer("killed-officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            PersonnelCommands personnel = new(scene.game, new PersonnelQueries(scene.game));
            personnel.KillOfficer(officer);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Officer>(
                    officer.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.carrier, officer.GetParent());
            Assert.IsTrue(officer.IsKilled);
            Assert.IsFalse(officer.IsEnabled);
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithKilledOfficer_DoesNotChangeCustody()
        {
            var scene = BuildRemovedCarrierScene();
            scene.fallback.OwnerInstanceID = "rebels";
            Officer officer = EntityFactory.CreateOfficer("killed-officer", "empire");
            officer.CanEscape = false;
            scene.game.AttachNode(officer, scene.carrier);
            PersonnelCommands personnel = new(scene.game, new PersonnelQueries(scene.game));
            personnel.KillOfficer(officer);
            scene.game.DeleteNode(scene.carrier);
            long draws = scene.game.RandomIndex;
            int escapeTick = officer.NextEscapeAttemptTick;

            List<GameResult> results = scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.CaptorInstanceID);
            Assert.IsFalse(officer.CanEscape);
            Assert.AreEqual(escapeTick, officer.NextEscapeAttemptTick);
            Assert.AreEqual(draws, scene.game.RandomIndex);
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithInactiveOfficer_RelocatesWithoutActivating()
        {
            var scene = BuildRemovedCarrierScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            officer.IsEnabled = false;
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            List<GameResult> settled = scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(
                officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(
                    officer.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.AreEqual(scene.origin.GetPosition(), officer.Movement.OriginPosition);
            Assert.IsFalse(officer.Movement.ResolveEncounterOnArrival);
            Assert.IsFalse(officer.IsEnabled);
            Assert.IsTrue(
                settled
                    .OfType<GameObjectEnrouteResult>()
                    .Any(result => ReferenceEquals(result.GameObject, officer))
            );
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithMultipleSafeDestinations_UsesNearestLocation()
        {
            var scene = BuildRemovedCarrierScene();
            Planet fartherDestination = new Planet
            {
                InstanceID = "farther-destination",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 175,
            };
            scene.game.AttachNode(fartherDestination, scene.origin.GetParentOfType<PlanetSector>());
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.AreNotSame(fartherDestination, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithSurvivingCarrier_MovesOfficerWithinFleet()
        {
            var scene = BuildRemovedCarrierScene();
            CapitalShip survivor = AddSurvivingCarrier(scene.game, scene.fleet);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreSame(survivor, officer.GetParent());
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_CarrierLostDuringWithdrawal_EmbarkedOfficerTravelsFromWreck()
        {
            var scene = BuildRemovedCarrierScene();
            AddSurvivingCarrier(scene.game, scene.fleet).Hyperdrive = 1;
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);
            scene.movement.RequestMove(scene.fleet, scene.fallback);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Location = scene.origin,
                }
            );

            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.AreEqual(scene.origin.GetPosition(), officer.Movement.CurrentPosition);
            Assert.AreEqual(
                scene.fallback.InstanceID,
                officer.Movement.DestinationPlanetInstanceID
            );
        }

        [Test]
        public void HandleResults_CarrierLostDuringWithdrawal_InboundOfficerWaitsForFleet()
        {
            var scene = BuildRemovedCarrierScene();
            CapitalShip survivor = AddSurvivingCarrier(scene.game, scene.fleet);
            survivor.Hyperdrive = 500;
            Officer officer = EntityFactory.CreateOfficer("incoming", "empire");
            scene.game.AttachNode(officer, scene.fallback);
            scene.movement.RequestMove(officer, scene.carrier);
            MovementState journey = officer.Movement;
            scene.game.DeleteNode(scene.carrier);
            scene.movement.RequestMove(scene.fleet, scene.fallback);
            int fleetTicks = scene.fleet.Movement.TicksRemaining();
            Assert.Greater(fleetTicks, 2 * journey.TicksRemaining());

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Location = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(survivor, officer.GetParent());
            Assert.AreSame(journey, officer.Movement);
            Assert.AreEqual(scene.origin.InstanceID, journey.DestinationPlanetInstanceID);
            Assert.AreEqual(
                scene.fallback.InstanceID,
                journey.NextLeg?.DestinationPlanetInstanceID
            );
            Assert.AreEqual(fleetTicks, journey.TicksRemaining());
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithInboundOfficer_OnlyEmbarkedOfficerFacesDetection()
        {
            var scene = BuildRemovedCarrierScene(new FixedRNG());
            scene.game.Config.Movement.SameSectorMinTransitTicks = 5;
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 100 } };
            scene.game.Config.ProbabilityTables.Mission.Evasion = new() { { -1000, 0 } };
            scene.game.Config.DuelResolution.MinimumInjuryChance = 0;
            scene.game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 0;
            CapitalShip survivor = AddSurvivingCarrier(scene.game, scene.fleet);
            Officer aboard = EntityFactory.CreateOfficer("aboard", "empire");
            Officer inbound = EntityFactory.CreateOfficer("inbound", "empire");
            scene.game.AttachNode(aboard, scene.carrier);
            scene.game.AttachNode(inbound, scene.fallback);
            scene.movement.RequestMove(inbound, scene.carrier);
            new MovementTickProcessor(scene.movement).ProcessTick(scene.game);
            MovementState journey = inbound.Movement;
            int remaining = journey.TicksRemaining();
            Assert.Greater(remaining, 0);
            AddBlockadingFleet(scene.game, scene.origin);
            scene.game.DeleteNode(scene.carrier);

            List<GameResult> results = scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(
                aboard,
                results.OfType<OfficerCaptureStateResult>().Single().TargetOfficer
            );
            Assert.AreSame(survivor, inbound.GetParent());
            Assert.AreSame(journey, inbound.Movement);
            Assert.AreEqual(remaining, inbound.Movement.TicksRemaining());
            Assert.IsFalse(inbound.IsCaptured);
            Assert.IsFalse(inbound.IsKilled);
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void HandleResults_DestroyedCarrierWithRetiredOfficer_PreservesRetirement(
            bool hasSurvivor,
            bool hasFallback
        )
        {
            var scene = BuildRemovedCarrierScene(new ThrowingRNG());
            scene.game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 100 } };
            if (hasSurvivor)
                AddSurvivingCarrier(scene.game, scene.fleet);
            if (!hasFallback)
                scene.fallback.OwnerInstanceID = "rebels";
            Officer officer = EntityFactory.CreateOfficer("retired", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            PersonnelCommands personnel = new(scene.game, new PersonnelQueries(scene.game));
            Assert.IsTrue(personnel.Retire(new[] { officer }, "empire"));
            AddBlockadingFleet(scene.game, scene.origin);
            scene.game.DeleteNode(scene.carrier);

            List<GameResult> results = scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(
                officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(
                    officer.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.IsTrue(officer.IsRetired);
            Assert.IsFalse(officer.IsEnabled);
            Assert.IsFalse(officer.IsKilled);
            Assert.IsFalse(officer.IsCaptured);
            Assert.IsFalse(officer.Movement?.ResolveEncounterOnArrival == true);
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithCarrierInOtherFleet_DoesNotMoveOfficerAcrossFleets()
        {
            var scene = BuildRemovedCarrierScene();
            Fleet otherFleet = EntityFactory.CreateFleet("other-fleet", "empire");
            CapitalShip otherCarrier = new CapitalShip
            {
                InstanceID = "other-carrier",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 100,
            };
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(otherFleet, scene.fallback);
            scene.game.AttachNode(otherCarrier, otherFleet);
            otherFleet.Movement = TestMovement.Create(
                originPosition: scene.origin.GetPosition(),
                currentPosition: scene.origin.GetPosition()
            );
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.AreNotSame(otherCarrier, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
        }

        [Test]
        public void HandleResults_DestroyedCarrierOverBlockadedFriendlyPlanet_RestoresOfficerLocally()
        {
            var scene = BuildRemovedCarrierScene();
            ConfigureRecoveryDetection(scene.game);
            scene.origin.OwnerInstanceID = "empire";
            AddBlockadingFleet(scene.game, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            List<GameResult> results = scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.IsTrue(BlockadeQueries.IsBlockadedFor(null, scene.origin, "empire"));
            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.AreSame(
                officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID)
            );
            Assert.IsNull(officer.Movement);
            Assert.IsFalse(officer.IsCaptured);
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
        }

        [Test]
        public void HandleResults_ScrappedCarrierOverBlockadedFriendlyPlanet_RestoresOfficerLocally()
        {
            var scene = BuildRemovedCarrierScene();
            scene.origin.OwnerInstanceID = "empire";
            scene.fallback.OwnerInstanceID = "rebels";
            AddBlockadingFleet(scene.game, scene.origin);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectScrappedResult
                {
                    ScrappedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.AreSame(
                officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID)
            );
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_DestroyedCaptorsCarrierOverOfficersPlanet_ReleasesOfficer()
        {
            var scene = BuildRemovedCarrierScene();
            scene.fallback.OwnerInstanceID = "rebels";
            scene.game.CurrentTick = 25;
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "empire";
            officer.CanEscape = true;
            officer.NextEscapeAttemptTick = 40;
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            List<GameResult> results = scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.AreSame(
                officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID)
            );
            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.CaptorInstanceID);
            Assert.IsFalse(officer.CanEscape);
            Assert.AreEqual(0, officer.NextEscapeAttemptTick);
            OfficerCaptureStateResult release = results
                .OfType<OfficerCaptureStateResult>()
                .Single();
            Assert.AreSame(officer, release.TargetOfficer);
            Assert.IsFalse(release.IsCaptured);
            Assert.AreEqual("empire", release.CaptorInstanceID);
            Assert.AreSame(scene.origin, release.Context);
            Assert.AreEqual(25, release.Tick);
        }

        [Test]
        public void HandleResults_DestroyedCaptorsCarrierWithSafeDestination_ReleasesOfficerAtHome()
        {
            var scene = BuildRemovedCarrierScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "empire";
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            List<GameResult> results = scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.CaptorInstanceID);
            Assert.IsFalse(results.OfType<OfficerCaptureStateResult>().Single().IsCaptured);
        }

        [Test]
        public void HandleResults_DestroyedCarrierOverFriendlyPlanet_RestoresOfficerLocally()
        {
            var scene = BuildRemovedCarrierScene();
            scene.origin.OwnerInstanceID = "empire";
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_DestroyedCarrierWithoutFriendlyDestination_CapturesOfficerLocally()
        {
            var scene = BuildRemovedCarrierScene();
            scene.fallback.OwnerInstanceID = "rebels";
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            List<GameResult> results = scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual("rebels", officer.CaptorInstanceID);
            Assert.IsNull(officer.Movement);
            Assert.IsTrue(
                results
                    .OfType<OfficerCaptureStateResult>()
                    .Any(result => ReferenceEquals(result.TargetOfficer, officer))
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_PrisonShipLost_PreservesRecoveryOrCustodyAcrossReload(
            bool hasBlockadedHome
        )
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            game.Random = new MaximumRNG();
            scene.origin.OwnerInstanceID = null;
            scene.origin.IsColonized = false;
            if (hasBlockadedHome)
            {
                scene.fallback.OwnerInstanceID = "rebels";
                AddFriendlyCarrier(game, scene.fallback, "blockader", 0);
                Assert.IsTrue(BlockadeQueries.IsBlockadedFor(game, scene.fallback, "rebels"));
            }
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", "rebels");
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = "empire";
            game.AttachNode(prisoner, scene.carrier);
            using var session = TestGameData.CreateSession(game);
            game.DeleteNode(scene.carrier);

            List<GameResult> results = session.Pipeline.ProcessResults(
                new GameResult[]
                {
                    new GameObjectAutoscrappedResult
                    {
                        DestroyedObject = scene.carrier,
                        Context = scene.origin,
                    },
                }
            );

            CollectionAssert.AreEqual(
                hasBlockadedHome ? new[] { false } : new[] { false, true },
                results.OfType<OfficerCaptureStateResult>().Select(result => result.IsCaptured)
            );
            Assert.AreSame(prisoner, game.GetSceneNodeByInstanceID<Officer>(prisoner.InstanceID));
            Assert.AreSame(scene.fallback, prisoner.GetParent());
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(game)
            );
            restored.RebuildSceneState();
            Officer survivor = restored.GetSceneNodeByInstanceID<Officer>(prisoner.InstanceID);
            Assert.IsNotNull(survivor);
            Assert.AreEqual(scene.fallback.InstanceID, survivor.ParentInstanceID);
            Assert.AreEqual(!hasBlockadedHome, survivor.IsCaptured);
            Assert.AreEqual(hasBlockadedHome ? null : "empire", survivor.CaptorInstanceID);
            Assert.IsNotNull(survivor.Movement);
            Assert.AreEqual(hasBlockadedHome, survivor.Movement.ResolveEncounterOnArrival);
            Assert.AreEqual(prisoner.NextEscapeAttemptTick, survivor.NextEscapeAttemptTick);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_SurvivorStrandedAtNeutralWreck_TravelsToOpposingPlanet(
            bool colonized
        )
        {
            var scene = BuildRemovedCarrierScene(new MaximumRNG());
            scene.origin.OwnerInstanceID = null;
            scene.origin.IsColonized = colonized;
            scene.fallback.OwnerInstanceID = "rebels";
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            List<GameResult> results = scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(
                officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(
                    officer.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual("rebels", officer.CaptorInstanceID);
            Assert.IsNotNull(officer.Movement);
            OfficerCaptureStateResult capture = results
                .OfType<OfficerCaptureStateResult>()
                .Single();
            Assert.AreSame(scene.origin, capture.Context);
            Assert.AreEqual("rebels", capture.CaptorInstanceID);
            Assert.IsNull(capture.CapturingUnit);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_OnlyCaptorShipAvailable_UsesLocalOrRemoteCustody(bool local)
        {
            var scene = BuildRemovedCarrierScene();
            scene.game.Random = new MaximumRNG();
            scene.game.ChangeOwnership(scene.origin, null);
            scene.game.ChangeOwnership(scene.fallback, null);
            var (_, ship) = AddBlockadingFleet(scene.game, local ? scene.origin : scene.fallback);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            using var session = TestGameData.CreateSession(scene.game);
            scene.game.DeleteNode(scene.carrier);

            session.Pipeline.ProcessResults(
                new GameResult[]
                {
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = scene.carrier,
                        Location = scene.origin,
                        Reason = UnitDestructionReason.Combat,
                    },
                }
            );

            Assert.AreSame(ship, officer.GetParent());
            Assert.AreEqual("rebels", officer.CaptorInstanceID);
            Assert.AreEqual(!local, officer.Movement != null);
            Assert.IsEmpty(scene.game.OffMapLocations);
            if (!local)
            {
                TestMovement.AdvanceTo(officer.Movement, officer.Movement.TransitTicks - 1);
                var arrivals = new MovementTickProcessor(
                    session.GetService<MovementCommands>()
                ).ProcessTick(scene.game);
                Assert.AreEqual(1, arrivals.OfType<UnitArrivedResult>().Count());
                Assert.IsNull(officer.Movement);
                Assert.AreSame(ship, officer.GetParent());
                Assert.IsTrue(officer.IsCaptured);
            }
        }

        [TestCase("empire")]
        [TestCase("rebels")]
        [TestCase(null)]
        public void HandleResults_PrisonerDestinationDestroyed_ResolvesReturnBeforeCustody(
            string remainingOwner
        )
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            game.ChangeOwnership(scene.origin, null);
            scene.origin.IsColonized = false;
            game.ChangeOwnership(scene.fallback, "rebels");
            Officer officer = EntityFactory.CreateOfficer("prisoner", "empire");
            game.AttachNode(officer, scene.carrier);
            DestroyCarrier(game, scene.resultBus, scene.carrier);
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreSame(scene.fallback, officer.GetParent());
            TestMovement.AdvanceTo(officer.Movement, 1);
            int remaining = officer.Movement.TicksRemaining();
            Planet other = new Planet
            {
                InstanceID = "other",
                OwnerInstanceID = remainingOwner,
                IsColonized = remainingOwner != null,
                PositionX = 220,
            };
            game.AttachNode(other, scene.origin.GetParent());

            List<GameResult> results = DestroyDestination(game, scene.resultBus, scene.fallback);

            bool recaptured = remainingOwner != "empire";
            CollectionAssert.AreEqual(
                recaptured ? new[] { false, true } : new[] { false },
                results.OfType<OfficerCaptureStateResult>().Select(change => change.IsCaptured)
            );
            Assert.AreEqual(recaptured, officer.IsCaptured);
            Assert.AreEqual(recaptured ? "rebels" : null, officer.CaptorInstanceID);
            Assert.AreEqual(recaptured, officer.NextEscapeAttemptTick > 0);
            ISceneNode target = remainingOwner == null ? game.OffMapLocations.Single() : other;
            Assert.AreSame(target, officer.GetParent());
            Assert.IsTrue(target.CanAcceptChild(officer));
            Assert.Greater(officer.Movement.TicksRemaining(), remaining);
            Assert.IsEmpty(results.OfType<UnitArrivedResult>());

            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(game)
            );
            restored.SetConfig(game.Config.CreateCopy());
            restored.RebuildSceneState();
            using var session = TestGameData.CreateSession(restored);
            Officer survivor = restored.GetSceneNodeByInstanceID<Officer>(officer.InstanceID);
            Assert.AreEqual(target.InstanceID, survivor.ParentInstanceID);
            Assert.AreEqual(officer.Movement.TicksRemaining(), survivor.Movement.TicksRemaining());
            int steps = survivor.Movement.TicksRemaining();
            var movement = new MovementTickProcessor(session.GetService<MovementCommands>());
            List<UnitArrivedResult> arrivals = new();
            for (int tick = 0; tick < steps; tick++)
            {
                restored.CurrentTick++;
                arrivals.AddRange(movement.ProcessTick(restored).OfType<UnitArrivedResult>());
            }

            Assert.AreSame(survivor, arrivals.Single().Unit);
            Assert.AreNotEqual(
                scene.fallback.InstanceID,
                arrivals.Single().Destination?.InstanceID
            );
            Assert.AreEqual(target.InstanceID, survivor.ParentInstanceID);
            Assert.AreEqual(recaptured, survivor.IsCaptured);
            Assert.IsNull(survivor.Movement);
        }

        [Test]
        public void HandleResults_RecoveryDestinationDestroyed_KeepsSurvivorsTogether()
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            Officer first = EntityFactory.CreateOfficer("first", "empire");
            Officer second = EntityFactory.CreateOfficer("second", "empire");
            game.AttachNode(first, scene.carrier);
            game.AttachNode(second, scene.carrier);
            DestroyCarrier(game, scene.resultBus, scene.carrier);
            Assert.AreSame(scene.fallback, first.GetParent());
            string group = first.Movement.MovementGroupID;
            Planet next = new Planet
            {
                InstanceID = "next",
                OwnerInstanceID = "empire",
                PositionX = 300,
                IsColonized = true,
            };
            game.AttachNode(next, scene.origin.GetParent());

            var results = DestroyDestination(game, scene.resultBus, scene.fallback);

            Assert.AreSame(next, first.GetParent());
            Assert.AreSame(next, second.GetParent());
            Assert.AreEqual(group, first.Movement.MovementGroupID);
            Assert.AreEqual(group, second.Movement.MovementGroupID);
            Assert.AreEqual(first.Movement.TicksRemaining(), second.Movement.TicksRemaining());
            Assert.AreEqual(2, results.OfType<GameObjectEnrouteResult>().Count());
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
            Assert.IsEmpty(results.OfType<UnitArrivedResult>());
        }

        [TestCase(true, false)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void HandleResults_EscortedTransferLosesDestination_ReturnsWithEscort(
            bool specialForces,
            bool receivingShip
        )
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            game.ChangeOwnership(scene.origin, "empire");
            IMissionParticipant escort = specialForces
                ? new SpecialForces
                {
                    InstanceID = "escort",
                    OwnerInstanceID = "empire",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
                : EntityFactory.CreateOfficer("escort", "empire");
            Officer captive = EntityFactory.CreateOfficer("prisoner", "rebels");
            captive.IsCaptured = true;
            captive.CaptorInstanceID = "empire";
            captive.CanEscape = true;
            captive.NextEscapeAttemptTick = 500;
            game.AttachNode(escort, scene.origin);
            game.AttachNode(captive, scene.origin);
            CapitalShip ship = receivingShip
                ? AddFriendlyCarrier(game, scene.fallback, "receiver", 0)
                : null;
            ContainerNode target = (ContainerNode)ship ?? scene.fallback;
            scene.movement.RequestMove(new List<IMovable> { escort, captive }, target);
            Assert.AreSame(target, captive.GetParent());
            string groupID = escort.Movement.MovementGroupID;

            var results = DestroyDestination(game, scene.resultBus, target);

            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
            Assert.AreSame(
                escort,
                game.GetSceneNodeByInstanceID<IMissionParticipant>(escort.InstanceID)
            );
            Assert.AreSame(captive, game.GetSceneNodeByInstanceID<Officer>(captive.InstanceID));
            Assert.AreSame(scene.origin, escort.GetParent());
            Assert.AreSame(scene.origin, captive.GetParent());
            Assert.IsTrue(captive.IsCaptured);
            Assert.AreEqual(500, captive.NextEscapeAttemptTick);
            Assert.AreEqual(groupID, captive.Movement.MovementGroupID);
            Assert.AreEqual(groupID, escort.Movement.MovementGroupID);
            Assert.AreEqual(escort.Movement.TicksRemaining(), captive.Movement.TicksRemaining());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_EscortHasNoReturnRoute_ResolvesLossAndReleasesPrisoner(
            bool receivingShip
        )
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            game.DeleteNode(scene.carrier);
            game.ChangeOwnership(scene.origin, "empire");
            SpecialForces escort = new()
            {
                InstanceID = "escort",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer captive = EntityFactory.CreateOfficer("prisoner", "rebels");
            captive.IsCaptured = true;
            captive.CaptorInstanceID = "empire";
            game.AttachNode(escort, scene.origin);
            game.AttachNode(captive, scene.origin);
            CapitalShip ship = receivingShip
                ? AddFriendlyCarrier(game, scene.fallback, "receiver", 0)
                : null;
            ContainerNode target = (ContainerNode)ship ?? scene.fallback;
            scene.movement.RequestMove(new List<IMovable> { escort, captive }, target);
            Assert.AreSame(target, escort.GetParent());
            Assert.IsNotNull(captive.Movement);
            game.ChangeOwnership(scene.origin, "rebels");
            game.ChangeOwnership(scene.fallback, null);

            var results = DestroyDestination(game, scene.resultBus, target);

            Assert.AreSame(scene.origin, captive.GetParent());
            Assert.IsFalse(captive.IsCaptured);
            Assert.IsFalse(results.OfType<OfficerCaptureStateResult>().Single().IsCaptured);
            var loss = results
                .OfType<GameObjectDestroyedResult>()
                .Single(result => result.DestroyedObject == escort);
            Assert.AreSame(scene.fallback, loss.Context);
            Assert.AreEqual(UnitDestructionReason.Detection, loss.Reason);
            Assert.IsNull(escort.Movement);
            Assert.IsNull(game.GetSceneNodeByInstanceID<SpecialForces>(escort.InstanceID, true));
        }

        [Test]
        public void HandleResults_RescueShipAtDestroyedDestination_BoardsWithoutLanding()
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            game.Random = new MaximumRNG();
            game.ChangeOwnership(scene.origin, null);
            scene.origin.IsColonized = false;
            game.ChangeOwnership(scene.fallback, "rebels");
            Officer officer = EntityFactory.CreateOfficer("prisoner", "empire");
            game.AttachNode(officer, scene.carrier);
            using var session = TestGameData.CreateSession(game);
            game.DeleteNode(scene.carrier);
            session.Pipeline.ProcessResults(
                new GameResult[]
                {
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = scene.carrier,
                        Location = scene.origin,
                        Reason = UnitDestructionReason.Combat,
                    },
                }
            );
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsNotNull(officer.Movement);
            CapitalShip rescuer = AddFriendlyCarrier(game, scene.fallback, "rescue", 0);
            rescuer.CanDestroyPlanets = true;
            rescuer.CurrentHullStrength = rescuer.MaxHullStrength = 100;

            BombardmentResult strike = session
                .GetService<BombardmentCommands>()
                .TryExecute(
                    new[] { rescuer.GetParentOfType<Fleet>() },
                    scene.fallback,
                    BombardmentType.DestroyPlanet
                );

            Assert.IsTrue(strike.PlanetDestroyed);
            Assert.IsFalse(officer.IsCaptured);
            Assert.AreSame(rescuer, officer.GetParent());
            var movement = new MovementTickProcessor(session.GetService<MovementCommands>());
            TestMovement.AdvanceTo(officer.Movement, officer.Movement.TransitTicks - 1);
            var results = session.Pipeline.ProcessResults(movement.ProcessTick(game));
            Assert.AreSame(officer, results.OfType<UnitArrivedResult>().Single().Unit);
            Assert.AreSame(rescuer, officer.GetParent());
            Assert.IsNull(officer.Movement);
            Assert.IsFalse(scene.fallback.GetChildren<Officer>().Contains(officer));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_CustodyShipLostBeforeArrival_ResolvesEscapeAndFinishesCurrentLeg(
            bool canReturn
        )
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            game.ChangeOwnership(scene.origin, null);
            game.ChangeOwnership(scene.fallback, null);
            var (_, ship) = AddBlockadingFleet(game, scene.fallback);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            game.AttachNode(officer, scene.carrier);
            DestroyCarrier(game, scene.resultBus, scene.carrier);
            Assert.AreSame(ship, officer.GetParent());
            Assert.IsTrue(officer.IsCaptured);
            MovementState journey = officer.Movement;
            int remaining = journey.TicksRemaining();
            if (canReturn)
                game.ChangeOwnership(scene.origin, "empire");

            var results = DestroyCarrier(game, scene.resultBus, ship);

            CollectionAssert.AreEqual(
                canReturn ? new[] { false } : new[] { false, true },
                results.OfType<OfficerCaptureStateResult>().Select(change => change.IsCaptured)
            );
            Assert.AreEqual(!canReturn, officer.IsCaptured);
            Assert.AreEqual(canReturn ? null : "rebels", officer.CaptorInstanceID);
            Assert.AreEqual(!canReturn, officer.NextEscapeAttemptTick > 0);
            Assert.IsEmpty(results.OfType<OfficerInjuredResult>());
            Assert.AreSame(journey, officer.Movement);
            Assert.Greater(journey.TicksRemaining(), remaining);
            Assert.AreSame(officer, game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID));
            if (canReturn)
                Assert.AreSame(scene.origin, officer.GetParent());
            else
                Assert.AreSame(game.OffMapLocations.Single(), officer.GetParent());
        }

        [Test]
        public void HandleResults_InboundOfficerLosesShipOverHostileWorld_FinishesTripIntoLocalCustody()
        {
            var scene = BuildRemovedCarrierScene();
            var game = scene.game;
            Officer officer = EntityFactory.CreateOfficer("inbound", "empire");
            game.AttachNode(officer, scene.fallback);
            scene.movement.RequestMove(officer, scene.carrier);
            int remaining = officer.Movement.TicksRemaining();
            game.ChangeOwnership(scene.fallback, null);

            var results = DestroyCarrier(game, scene.resultBus, scene.carrier);

            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual("rebels", officer.CaptorInstanceID);
            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.AreEqual(remaining, officer.Movement.TicksRemaining());
            Assert.IsEmpty(game.OffMapLocations);
            Assert.IsEmpty(results.OfType<UnitArrivedResult>());
            TestMovement.AdvanceTo(officer.Movement, remaining - 1);
            var arrivals = new MovementTickProcessor(scene.movement).ProcessTick(game);
            Assert.AreSame(scene.origin, arrivals.OfType<UnitArrivedResult>().Single().Destination);
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_RescueShipLostAfterDiversion_KeepsRemainingTripBeforeCustody()
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            game.ChangeOwnership(scene.origin, null);
            game.ChangeOwnership(scene.fallback, "rebels");
            Officer officer = EntityFactory.CreateOfficer("traveler", "empire");
            game.AttachNode(officer, scene.carrier);
            DestroyCarrier(game, scene.resultBus, scene.carrier);
            Assert.IsTrue(officer.IsCaptured);
            CapitalShip rescue = AddFriendlyCarrier(game, scene.fallback, "rescue", 0);
            Planet prisonWorld = new()
            {
                InstanceID = "prison",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PositionX = 300,
            };
            game.AttachNode(prisonWorld, scene.origin.GetParent());

            DestroyDestination(game, scene.resultBus, scene.fallback);
            Assert.AreSame(rescue, officer.GetParent());
            Assert.IsFalse(officer.IsCaptured);
            MovementState journey = officer.Movement;
            TestMovement.AdvanceTo(journey, 1);
            int remaining = journey.TicksRemaining();
            int onward = new MovementQueries(game).CalculateTransitTicks(
                officer,
                scene.fallback,
                prisonWorld
            );

            var results = DestroyCarrier(game, scene.resultBus, rescue);

            Assert.IsTrue(officer.IsCaptured);
            Assert.AreSame(prisonWorld, officer.GetParent());
            Assert.AreSame(journey, officer.Movement);
            Assert.AreEqual(remaining + onward, officer.Movement.TicksRemaining());
            Assert.IsEmpty(results.OfType<UnitArrivedResult>());
            Assert.AreSame(officer, game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID));
        }

        [Test]
        public void HandleResults_NeitherSideHasCustodyDestination_PreservesSeparatePrisonsOnReload()
        {
            var scene = BuildRemovedCarrierScene();
            GameRoot game = scene.game;
            game.Random = new MaximumRNG();
            game.ChangeOwnership(scene.origin, null);
            game.ChangeOwnership(scene.fallback, null);
            scene.origin.IsColonized = false;
            Officer crew = EntityFactory.CreateOfficer("crew", "empire");
            Officer second = EntityFactory.CreateOfficer("second", "empire");
            Officer prisoner = EntityFactory.CreateOfficer("prisoner", "rebels");
            prisoner.IsCaptured = true;
            prisoner.CaptorInstanceID = "empire";
            game.AttachNode(crew, scene.carrier);
            game.AttachNode(second, scene.carrier);
            game.AttachNode(prisoner, scene.carrier);
            using var session = TestGameData.CreateSession(game);
            game.DeleteNode(scene.carrier);

            List<GameResult> results = session.Pipeline.ProcessResults(
                new GameResult[]
                {
                    new GameObjectAutoscrappedResult
                    {
                        DestroyedObject = scene.carrier,
                        Context = scene.origin,
                    },
                }
            );

            Assert.AreEqual(
                3,
                results.OfType<OfficerCaptureStateResult>().Count(r => r.IsCaptured)
            );
            Assert.AreEqual(2, game.OffMapLocations.Count);
            Assert.AreSame(crew.GetParent(), second.GetParent());
            Assert.AreNotSame(crew.GetParent(), prisoner.GetParent());
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(game)
            );
            restored.SetConfig(game.Config);
            restored.RebuildSceneState();
            using var resumed = TestGameData.CreateSession(restored);
            var arrivals = new MovementTickProcessor(
                resumed.GetService<MovementCommands>()
            ).ProcessTick(restored);
            Assert.AreEqual(3, arrivals.OfType<UnitArrivedResult>().Count());
            foreach (Officer before in new[] { crew, second, prisoner })
            {
                Officer after = restored.GetSceneNodeByInstanceID<Officer>(before.InstanceID);
                Assert.IsTrue(after.IsCaptured);
                Assert.IsTrue(after.CanEscape);
                Assert.Greater(after.NextEscapeAttemptTick, restored.CurrentTick);
                Assert.AreEqual(before.NextEscapeAttemptTick, after.NextEscapeAttemptTick);
                Assert.AreEqual(before.ParentInstanceID, after.ParentInstanceID);
                Assert.AreEqual(before == prisoner ? "empire" : "rebels", after.CaptorInstanceID);
                Assert.AreEqual(after.CaptorInstanceID, after.GetParent().GetOwnerInstanceID());
                Assert.IsNull(after.Movement);
            }
            Planet home = restored.GetSceneNodeByInstanceID<Planet>(scene.fallback.InstanceID);
            restored.ChangeOwnership(home, crew.OwnerInstanceID);
            Officer released = restored.GetSceneNodeByInstanceID<Officer>(crew.InstanceID);
            Assert.IsTrue(resumed.GetService<CaptiveCommands>().TryReleaseOfficer(released));
            Assert.AreSame(home, released.GetParent());
            Assert.IsFalse(released.IsCaptured);
            Assert.IsTrue(restored.GetSceneNodeByInstanceID<Officer>(second.InstanceID).IsCaptured);
        }

        [TestCase("reinforcements", null, "reinforcements")]
        [TestCase("reinforcements", "attack", "reinforcements")]
        [TestCase("", "attack", "attack")]
        [TestCase(" ", "attack", "attack")]
        public void HandleResults_DestroyedCarrierWithoutDiversion_ReportsStrandedInboundUnitOnce(
            string journeyEvent,
            string removalEvent,
            string expectedEvent
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.fallback.OwnerInstanceID = "rebels";
            scene.carrier.RegimentCapacity = 1;
            Regiment regiment = EntityFactory.CreateRegiment("incoming", "empire");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            regiment.Movement = TestMovement.Create(
                transitTicks: 10,
                ticksElapsed: 2,
                sourceEventInstanceID: journeyEvent
            );
            scene.game.AttachNode(regiment, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            List<GameResult> results = scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                    SourceEventInstanceID = removalEvent,
                }
            );

            GameObjectDestroyedResult loss = results
                .OfType<GameObjectDestroyedResult>()
                .Single(result => result.DestroyedObject == regiment);
            Assert.AreEqual(UnitDestructionReason.Direct, loss.Reason);
            Assert.AreSame(scene.origin, loss.Context);
            Assert.AreEqual(expectedEvent, loss.SourceEventInstanceID);
            Assert.AreEqual(scene.game.CurrentTick, loss.Tick);
            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Regiment>(
                    regiment.InstanceID,
                    includeDisabled: true
                )
            );
        }

        [Test]
        public void HandleResults_CombatDestroyedCarrierWithoutFriendlyDestination_LeavesFighterDestroyed()
        {
            var scene = BuildRemovedCarrierScene();
            scene.fallback.OwnerInstanceID = "rebels";
            scene.carrier.StarfighterCapacity = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.Hyperdrive = 1;
            scene.game.AttachNode(fighter, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Starfighter>(
                    fighter.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.carrier, fighter.GetParent());
        }

        [Test]
        public void HandleResults_DestroyedCarrierAndOfficer_LeavesOfficerDestroyed()
        {
            var scene = BuildRemovedCarrierScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameResult[]
                {
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = scene.carrier,
                        Context = scene.origin,
                    },
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = officer,
                        Context = scene.origin,
                    },
                }
            );

            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Officer>(
                    officer.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.carrier, officer.GetParent());
        }

        [Test]
        public void HandleResults_ScrappedCarrierWithOfficer_RelocatesOfficer()
        {
            var scene = BuildRemovedCarrierScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectScrappedResult
                {
                    ScrappedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
        }

        [Test]
        public void HandleResults_ScrappedCarrierWithCarrierInOtherFleet_DoesNotMoveOfficerAcrossFleets()
        {
            var scene = BuildRemovedCarrierScene();
            Fleet otherFleet = EntityFactory.CreateFleet("other-fleet", "empire");
            CapitalShip otherCarrier = new CapitalShip
            {
                InstanceID = "other-carrier",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 100,
            };
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(otherFleet, scene.fallback);
            scene.game.AttachNode(otherCarrier, otherFleet);
            otherFleet.Movement = TestMovement.Create(
                originPosition: scene.origin.GetPosition(),
                currentPosition: scene.origin.GetPosition()
            );
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectScrappedResult
                {
                    ScrappedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.AreNotSame(otherCarrier, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
        }

        [Test]
        public void HandleResults_AutoscrappedCarrierWithOfficer_RelocatesOfficer()
        {
            var scene = BuildRemovedCarrierScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectAutoscrappedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
        }

        [Test]
        public void HandleResults_CombatDestroyedCarrierWithCompletedFighter_RelocatesFighter()
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.Hyperdrive = 1;
            scene.game.AttachNode(fighter, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(
                fighter,
                scene.game.GetSceneNodeByInstanceID<Starfighter>(
                    fighter.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.fallback, fighter.GetParent());
            Assert.IsNotNull(fighter.Movement);
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void HandleResults_InboundFighterLosesCarrier_FinishesTripAtDestinationSystem(
            bool friendlyPlanet,
            bool colonized
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.game.Config.Movement.SameSectorMinTransitTicks = 5;
            scene.carrier.StarfighterCapacity = 1;
            if (friendlyPlanet)
                scene.origin.OwnerInstanceID = "empire";
            scene.origin.IsColonized = colonized;
            CapitalShip otherCarrier = AddFriendlyCarrier(scene.game, scene.origin, "other", 1);
            ContainerNode expected = friendlyPlanet ? scene.origin : otherCarrier;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.Hyperdrive = 1;
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.fallback);
            scene.movement.RequestMove(fighter, scene.carrier);
            MovementState movement = fighter.Movement;
            movement.Advance(movement.TransitTicks - 1, scene.origin.GetPosition());
            Assert.AreSame(fighter, scene.fleet.GetAssignedStarfighters().Single());
            Assert.IsEmpty(scene.fleet.GetStarfighters());
            Assert.AreEqual(0, scene.carrier.GetExcessStarfighterCapacity());

            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(expected, fighter.GetParent());
            Assert.AreSame(movement, fighter.Movement);
            Assert.AreEqual(1, movement.TicksRemaining());
            Assert.IsNull(movement.NextLeg);

            new MovementTickProcessor(scene.movement).ProcessTick(scene.game);

            Assert.IsNull(fighter.Movement);
            Assert.AreSame(expected, fighter.GetParent());
            if (expected is CapitalShip carrier)
                Assert.AreSame(fighter, carrier.GetEmbarkedUnits<Starfighter>().Single());
            else
                Assert.AreSame(fighter, scene.origin.GetStationedUnits<Starfighter>().Single());
        }

        [TestCase(true, true, false, true)]
        [TestCase(false, true, false, false)]
        [TestCase(true, false, false, false)]
        [TestCase(true, true, true, false)]
        public void HandleResults_NoFriendlyBase_OnlyTroopsCanLandOnExploredEmptyWorld(
            bool troops,
            bool explored,
            bool populated,
            bool lands
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.RegimentCapacity = 1;
            scene.carrier.StarfighterCapacity = 1;
            IManufacturable unit = troops
                ? EntityFactory.CreateRegiment("troops", "empire")
                : EntityFactory.CreateStarfighter("fighter", "empire");
            unit.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(unit, scene.fallback);
            scene.movement.RequestMove(unit, scene.carrier);
            Assert.IsNotNull(unit.Movement);
            scene.fallback.OwnerInstanceID = "rebels";
            Planet neutral = new Planet
            {
                InstanceID = "neutral",
                IsColonized = populated,
                PositionX = 200,
            };
            if (explored)
                neutral.AddVisitor("empire");
            scene.game.AttachNode(neutral, scene.origin.GetParent());
            scene.game.DeleteNode(scene.carrier);
            var results = scene.resultBus.Publish(
                new GameObjectScrappedResult
                {
                    ScrappedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreEqual(
                !lands,
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Any(loss => loss.DestroyedObject == unit)
            );
            if (!lands)
                return;
            Assert.AreSame(neutral, unit.GetParent());
            Assert.IsTrue(string.IsNullOrEmpty(neutral.GetOwnerInstanceID()));
            var ticker = new MovementTickProcessor(scene.movement);
            int ticks = unit.Movement.TicksRemaining();
            for (int i = 0; i < ticks; i++)
                ticker.ProcessTick(scene.game);
            Assert.IsNull(unit.Movement);
            Assert.AreSame(neutral, unit.GetParent());
            Assert.AreEqual("empire", neutral.GetOwnerInstanceID());
        }

        [TestCase(false, true, true, "spare")]
        [TestCase(true, true, true, "spare")]
        [TestCase(false, false, true, "home")]
        [TestCase(true, false, true, "home")]
        [TestCase(false, false, false, "fallback")]
        [TestCase(true, false, false, "fallback")]
        public void HandleResults_InboundUnitLosesCarrier_PrefersFleetThenPreviousLocation(
            bool troops,
            bool spareCarrier,
            bool safeHome,
            string expectedDestination
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.game.Config.Movement.SameSectorMinTransitTicks = 5;
            scene.carrier.StarfighterCapacity = 1;
            scene.carrier.RegimentCapacity = 1;
            Planet home = new Planet
            {
                InstanceID = "home",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 300,
            };
            scene.game.AttachNode(home, scene.origin.GetParent());
            if (spareCarrier)
            {
                foreach (var (id, capacity) in new[] { ("small", 1), ("spare", 3) })
                {
                    CapitalShip spare = new CapitalShip
                    {
                        InstanceID = id,
                        OwnerInstanceID = "empire",
                        ManufacturingStatus = ManufacturingStatus.Complete,
                        CurrentHullStrength = 100,
                        StarfighterCapacity = capacity,
                        RegimentCapacity = capacity,
                    };
                    scene.game.AttachNode(spare, scene.fleet);
                }
            }
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.Hyperdrive = 1;
            IManufacturable unit = troops
                ? EntityFactory.CreateRegiment("troops", "empire")
                : fighter;
            unit.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(unit, home);
            scene.movement.RequestMove(unit, scene.carrier);
            MovementState movement = unit.Movement;
            movement.Advance(movement.TransitTicks - 1, scene.origin.GetPosition());
            Assert.Less(
                scene.fallback.GetRawDistanceTo(movement.CurrentPosition),
                home.GetRawDistanceTo(movement.CurrentPosition)
            );
            if (!safeHome)
                home.OwnerInstanceID = "rebels";
            int elapsed = movement.TicksElapsed;
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectScrappedResult
                {
                    ScrappedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreEqual(expectedDestination, unit.GetParent().InstanceID);
            Assert.AreSame(movement, unit.Movement);
            Assert.AreEqual(elapsed, movement.TicksElapsed);
            Assert.AreEqual(home.InstanceID, movement.PreviousLocationInstanceID);
            Assert.AreEqual(scene.origin.InstanceID, movement.DestinationPlanetInstanceID);
            if (spareCarrier)
                Assert.IsNull(movement.NextLeg);
            else
                Assert.AreEqual(expectedDestination, movement.NextLeg.DestinationPlanetInstanceID);
        }

        [TestCase(nameof(GameObjectScrappedResult))]
        [TestCase(nameof(GameObjectAutoscrappedResult))]
        [TestCase(nameof(GameObjectSabotagedResult))]
        public void HandleResults_CarrierRemovedOutsideCombat_DivertsInboundUnits(string removal)
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            scene.carrier.RegimentCapacity = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.Hyperdrive = 1;
            Regiment regiment = EntityFactory.CreateRegiment("troops", "empire");
            SpecialForces team = new() { InstanceID = "team", OwnerInstanceID = "empire" };
            IManufacturable[] incoming = { fighter, regiment, team };
            foreach (IManufacturable unit in incoming)
            {
                unit.ManufacturingStatus = ManufacturingStatus.Complete;
                unit.Movement = TestMovement.Create(transitTicks: 8, ticksElapsed: 3);
                scene.game.AttachNode(unit, scene.carrier);
            }
            scene.game.DeleteNode(scene.carrier);
            GameResult result = removal switch
            {
                nameof(GameObjectScrappedResult) => new GameObjectScrappedResult
                {
                    ScrappedObject = scene.carrier,
                    Context = scene.origin,
                },
                nameof(GameObjectAutoscrappedResult) => new GameObjectAutoscrappedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                },
                nameof(GameObjectSabotagedResult) => new GameObjectSabotagedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                },
                _ => throw new ArgumentOutOfRangeException(nameof(removal)),
            };

            List<GameResult> settled = scene.resultBus.Publish(result);

            foreach (IManufacturable unit in incoming)
            {
                Assert.AreSame(scene.fallback, unit.GetParent());
                Assert.AreEqual(3, unit.Movement.TicksElapsed);
                Assert.IsFalse(
                    settled
                        .OfType<GameObjectDestroyedResult>()
                        .Any(loss => loss.DestroyedObject == unit)
                );
            }
        }

        [Test]
        public void HandleResults_SabotagedCarrierWithCompletedFighter_LeavesFighterDestroyed()
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.Hyperdrive = 1;
            scene.game.AttachNode(fighter, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectSabotagedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Starfighter>(
                    fighter.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.carrier, fighter.GetParent());
        }

        [Test]
        public void HandleResults_ScrappedCarrierWithCompletedFighter_LeavesFighterDestroyed()
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.Hyperdrive = 1;
            scene.game.AttachNode(fighter, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectScrappedResult
                {
                    ScrappedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Starfighter>(
                    fighter.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.carrier, fighter.GetParent());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_AutoscrappedCarrierWithEmbarkedFighter_LeavesFighterDestroyed(
            bool carrierInTransit
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            if (carrierInTransit)
                scene.carrier.Movement = TestMovement.Create(transitTicks: 5);
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.Hyperdrive = 1;
            scene.game.AttachNode(fighter, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectAutoscrappedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Starfighter>(
                    fighter.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.carrier, fighter.GetParent());
        }

        [Test]
        public void HandleResults_ScrappedCarrierDuringProduction_DeliversOrderToSurvivingCarrier()
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            var manufacturing = AddShipyard(scene.game, scene.fallback, scene.movement);
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ConstructionCost = 1;
            fighter.BaseBuildSpeed = 1;
            Assert.IsTrue(manufacturing.Enqueue(scene.fallback, fighter, scene.fleet));
            Assert.AreSame(scene.carrier, fighter.GetParent());
            CapitalShip survivor = new CapitalShip
            {
                InstanceID = "survivor",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                StarfighterCapacity = 2,
            };
            scene.game.AttachNode(survivor, scene.fleet);
            MaintenanceCommands maintenance = new MaintenanceCommands(scene.game, new FixedRNG());
            maintenance.ResultsProduced += results => scene.resultBus.Publish(results);

            Assert.IsTrue(maintenance.TryScrap(new[] { scene.carrier }, "empire"));

            Assert.AreSame(
                fighter,
                scene.fallback.GetManufacturingQueue()[ManufacturingType.Ship].Single()
            );
            Assert.AreSame(survivor, fighter.GetParent());
            Assert.IsNull(fighter.Movement);
            new ManufacturingTickProcessor(manufacturing, scene.movement).ProcessTick(scene.game);
            Assert.AreEqual(ManufacturingStatus.Delivering, fighter.ManufacturingStatus);
            Assert.AreSame(survivor, fighter.GetParent());
            Assert.AreSame(
                fighter,
                scene.game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_RegimentDivertedToEmptyWorld_ClaimsOnlyOnArrival(bool reload)
        {
            var scene = BuildRemovedCarrierScene();
            scene.origin.OwnerInstanceID = null;
            scene.origin.IsColonized = false;
            scene.origin.AddVisitor("empire");
            scene.carrier.RegimentCapacity = 1;
            AddTrainingFacility(scene.game, scene.fallback);
            var regiment = EntityFactory.CreateRegiment("troops", "empire");
            regiment.ConstructionCost = 3;
            regiment.BaseBuildSpeed = 1;
            using GameSession session = new(scene.game, TestGameData.Create(scene.game.Config));
            var manufacturing = session.GetService<ManufacturingCommands>();
            Assert.IsFalse(manufacturing.Enqueue(scene.fallback, regiment, scene.origin));
            Assert.IsTrue(manufacturing.Enqueue(scene.fallback, regiment, scene.fleet));
            new ManufacturingTickProcessor(
                manufacturing,
                session.GetService<MovementCommands>()
            ).ProcessTick(scene.game);
            Assert.AreEqual(1, regiment.ManufacturingProgress);
            Assert.IsTrue(
                session
                    .GetService<MaintenanceCommands>()
                    .TryScrap(new[] { scene.carrier }, "empire")
            );
            Assert.AreSame(scene.origin, regiment.GetParent());

            GameRoot game = scene.game;
            if (reload)
            {
                game = SerializationHelper.Deserialize<GameRoot>(
                    SerializationHelper.Serialize(game)
                );
                game.SetConfig(scene.game.Config);
            }
            using GameSession restored = reload
                ? new GameSession(game, TestGameData.Create(game.Config))
                : null;
            var active = restored ?? session;
            var movement = active.GetService<MovementCommands>();
            var production = new ManufacturingTickProcessor(
                active.GetService<ManufacturingCommands>(),
                movement
            );
            var destination = game.GetSceneNodeByInstanceID<Planet>(scene.origin.InstanceID);
            var inbound = game.GetSceneNodeByInstanceID<Regiment>(
                regiment.InstanceID,
                includeDisabled: true
            );
            production.ProcessTick(game);
            Assert.AreEqual(2, inbound.ManufacturingProgress);
            production.ProcessTick(game);
            Assert.AreEqual(ManufacturingStatus.Delivering, inbound.ManufacturingStatus);
            Assert.AreEqual(destination.InstanceID, inbound.Movement.DestinationPlanetInstanceID);
            Assert.IsTrue(string.IsNullOrEmpty(destination.GetOwnerInstanceID()));

            var travel = new MovementTickProcessor(movement);
            int ticks = inbound.Movement.TicksRemaining();
            for (int i = 0; i < ticks; i++)
                active.Results.Publish(travel.ProcessTick(game));
            Assert.AreSame(destination, inbound.GetParent());
            Assert.AreEqual(ManufacturingStatus.Complete, inbound.ManufacturingStatus);
            Assert.AreEqual("empire", destination.GetOwnerInstanceID());
        }

        [TestCase(1)]
        [TestCase(2)]
        public void HandleResults_CarrierScrappedDuringTraining_AcceptsFullReplacementImmediately(
            int quantity
        )
        {
            var scene = BuildRemovedCarrierScene();
            AddTrainingFacility(scene.game, scene.fallback);
            using GameSession session = new(scene.game, TestGameData.Create(scene.game.Config));
            var manufacturing = session.GetService<ManufacturingCommands>();
            var team = new SpecialForces
            {
                TypeID = "team-type",
                DisplayName = "Team",
                ConstructionCost = 5,
                BaseBuildSpeed = 1,
                ManufacturingFactionInstanceIDs = new List<string> { "empire" },
            };
            Assert.IsTrue(
                manufacturing.SetManufacturingOrder(scene.fallback, team, scene.fleet, 1, "empire")
            );
            var production = new ManufacturingTickProcessor(
                manufacturing,
                session.GetService<MovementCommands>()
            );
            production.ProcessTick(scene.game);
            var events = new List<GameResult>();
            session.Pipeline.ResultsResolved += results => events.AddRange(results);
            Assert.IsTrue(
                session
                    .GetService<MaintenanceCommands>()
                    .TryScrap(new[] { scene.carrier }, "empire")
            );
            Assert.IsNull(
                ManufacturingQueries.GetManufacturingOrder(scene.fallback, ManufacturingType.Troop)
            );
            var idle = events.OfType<ManufacturingIdleResult>().Single();
            Assert.AreSame(scene.fallback, idle.ProductionPlanet);
            Assert.AreEqual(ManufacturingType.Troop, idle.ManufacturingType);

            Assert.IsTrue(
                manufacturing.SetManufacturingOrder(
                    scene.fallback,
                    team,
                    scene.fallback,
                    quantity,
                    "empire"
                )
            );
            Assert.IsEmpty(production.ProcessTick(scene.game).OfType<ManufacturingIdleResult>());
            Assert.AreEqual(
                quantity,
                ManufacturingQueries
                    .GetManufacturingOrder(scene.fallback, ManufacturingType.Troop)
                    .Quantity
            );
        }

        [TestCase(false, false, false)]
        [TestCase(true, false, false)]
        [TestCase(false, false, true)]
        [TestCase(true, false, true)]
        [TestCase(false, true, true)]
        [TestCase(true, true, true)]
        public void HandleResults_ScriptDestroysCarrier_ActivatesFollowUpOnlyForLostFighter(
            bool delivering,
            bool explicitTarget,
            bool blockaded
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            using GameSession session = new(scene.game, TestGameData.Create(scene.game.Config));
            var manufacturing = AddShipyard(scene.game, scene.fallback, scene.movement);
            var fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ConstructionCost = delivering ? 1 : 3;
            fighter.BaseBuildSpeed = 1;
            Assert.IsTrue(manufacturing.Enqueue(scene.fallback, fighter, scene.fleet));
            new ManufacturingTickProcessor(manufacturing, scene.movement).ProcessTick(scene.game);
            Assert.AreEqual(
                delivering ? ManufacturingStatus.Delivering : ManufacturingStatus.Building,
                fighter.ManufacturingStatus
            );
            if (blockaded)
                AddBlockadingFleet(scene.game, scene.fallback);
            scene
                .game.GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "follow-up",
                        Triggers =
                        {
                            new UnitDestroyedTrigger
                            {
                                UnitInstanceID = fighter.InstanceID,
                                SourceEventInstanceID = "strike",
                            },
                        },
                        Actions =
                        {
                            new SetEventVariableAction { Key = "lost", Operand = 1 },
                        },
                    }
                );
            var action = new DestroyUnitsAction
            {
                Selectors = { new SelectCapitalShips { InstanceID = scene.carrier.InstanceID } },
            };
            if (explicitTarget)
                action.Selectors.Add(new SelectStarfighters { InstanceID = fighter.InstanceID });
            var commands = new GameActionCommands(scene.game, scene.game.Random);
            var results = commands.Execute(
                new[] { action },
                new GameEvaluationContext("strike", sourceEventInstanceID: "strike")
            );
            int losses = session
                .Results.Publish(results)
                .OfType<GameObjectDestroyedResult>()
                .Count(result => result.DestroyedObject == fighter);
            Assert.AreEqual(blockaded ? 1 : 0, losses);
            Assert.AreEqual(losses, scene.game.EventRuntime.GetVariable("lost"));
        }

        [TestCase(UnitDestructionReason.Sabotage)]
        [TestCase(UnitDestructionReason.Direct)]
        public void HandleResults_RemovedCarrierWithTeamInTraining_LosesOrderWithCarrier(
            UnitDestructionReason reason
        )
        {
            var scene = BuildRemovedCarrierScene();
            var manufacturing = new ManufacturingCommands(
                scene.game,
                new FleetCommands(scene.game),
                new ManufacturingQueries(scene.game),
                scene.movement
            );
            SpecialForces team = new() { InstanceID = "team", OwnerInstanceID = "empire" };
            Assert.IsTrue(manufacturing.Enqueue(scene.fallback, team, scene.fleet));
            Assert.AreSame(scene.carrier, team.GetParent());
            Assert.AreEqual(ManufacturingStatus.Building, team.ManufacturingStatus);
            List<GameResult> settled = new();
            if (reason == UnitDestructionReason.Direct)
            {
                var maintenance = new MaintenanceCommands(scene.game, new FixedRNG());
                maintenance.ResultsProduced += results =>
                    settled.AddRange(scene.resultBus.Publish(results));
                Assert.IsTrue(maintenance.TryScrap(new[] { scene.carrier }, "empire"));
            }
            else
            {
                scene.game.DeleteNode(scene.carrier);
                settled = scene.resultBus.Publish(
                    new GameObjectSabotagedResult
                    {
                        DestroyedObject = scene.carrier,
                        Context = scene.origin,
                        SourceEventInstanceID = "sabotage",
                    }
                );
            }

            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<SpecialForces>(
                    team.InstanceID,
                    includeDisabled: true
                )
            );
            var loss = settled
                .OfType<GameObjectDestroyedResult>()
                .Single(result => result.DestroyedObject == team);
            Assert.AreEqual(reason, loss.Reason);
            if (reason == UnitDestructionReason.Sabotage)
                Assert.AreEqual("sabotage", loss.SourceEventInstanceID);
            new ManufacturingTickProcessor(manufacturing, scene.movement).ProcessTick(scene.game);
            Assert.IsFalse(
                scene.fallback.GetManufacturingQueue().ContainsKey(ManufacturingType.Troop)
            );
        }

        [Test]
        public void HandleResults_ScrappedCarrierWithoutAnyLandingSite_ReportsUnfinishedFighterLostOnce()
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            var manufacturing = AddShipyard(scene.game, scene.fallback, scene.movement);
            var production = new ManufacturingTickProcessor(manufacturing, scene.movement);
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ConstructionCost = 2;
            fighter.BaseBuildSpeed = 1;
            Assert.IsTrue(manufacturing.Enqueue(scene.fallback, fighter, scene.fleet));
            production.ProcessTick(scene.game);
            Assert.AreEqual(1, fighter.ManufacturingProgress);
            AddBlockadingFleet(scene.game, scene.fallback);
            List<GameResult> settled = new();
            MaintenanceCommands maintenance = new MaintenanceCommands(scene.game, new FixedRNG());
            maintenance.ResultsProduced += results =>
                settled.AddRange(scene.resultBus.Publish(results));

            Assert.IsTrue(maintenance.TryScrap(new[] { scene.carrier }, "empire"));
            production.ProcessTick(scene.game);

            GameObjectDestroyedResult loss = settled
                .OfType<GameObjectDestroyedResult>()
                .Single(result => result.DestroyedObject == fighter);
            Assert.AreEqual(UnitDestructionReason.Direct, loss.Reason);
            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Starfighter>(
                    fighter.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.IsFalse(
                scene.fallback.GetManufacturingQueue().ContainsKey(ManufacturingType.Ship)
            );
        }

        [Test]
        public void HandleResults_ScrappedCarrierWithBlockadedShipyard_ResumesFighterOrderAfterBlockade()
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            var manufacturing = AddShipyard(scene.game, scene.fallback, scene.movement);
            var production = new ManufacturingTickProcessor(manufacturing, scene.movement);
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.Hyperdrive = 0;
            fighter.ConstructionCost = 2;
            fighter.BaseBuildSpeed = 1;
            Assert.IsTrue(manufacturing.Enqueue(scene.fallback, fighter, scene.fleet));
            production.ProcessTick(scene.game);
            Assert.AreEqual(1, fighter.ManufacturingProgress);

            Planet destination = new Planet
            {
                InstanceID = "destination",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 200,
            };
            scene.game.AttachNode(destination, scene.origin.GetParentOfType<PlanetSector>());
            var blockade = AddBlockadingFleet(scene.game, scene.fallback);
            MaintenanceCommands maintenance = new MaintenanceCommands(scene.game, new FixedRNG());
            maintenance.ResultsProduced += results => scene.resultBus.Publish(results);
            Assert.IsTrue(maintenance.TryScrap(new[] { scene.carrier }, "empire"));
            production.ProcessTick(scene.game);

            Assert.AreSame(destination, fighter.GetParent());
            Assert.AreSame(
                fighter,
                scene.fallback.GetManufacturingQueue()[ManufacturingType.Ship].Single()
            );
            Assert.AreEqual(1, fighter.ManufacturingProgress);
            Assert.IsNull(fighter.Movement);

            scene.game.DeleteNode(blockade.fleet);
            production.ProcessTick(scene.game);
            Assert.AreEqual(ManufacturingStatus.Delivering, fighter.ManufacturingStatus);
            Assert.AreEqual(destination.InstanceID, fighter.Movement.DestinationPlanetInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_DestroyedCarrierWithRemoteBerth_OnlyRedirectsUnfinishedFighter(
            bool building
        )
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            AddBlockadingFleet(scene.game, scene.fallback);
            Planet remote = new Planet { InstanceID = "remote", PositionX = 150 };
            scene.game.AttachNode(remote, scene.origin.GetParentOfType<PlanetSector>());
            CapitalShip receiver = AddFriendlyCarrier(scene.game, remote, "receiver", 1);
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.Hyperdrive = 0;
            fighter.ManufacturingStatus = building
                ? ManufacturingStatus.Building
                : ManufacturingStatus.Complete;
            fighter.ProducerPlanetID = scene.fallback.InstanceID;
            scene.game.AttachNode(fighter, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );

            Assert.AreSame(
                building ? fighter : null,
                scene.game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID)
            );
            Assert.AreEqual(building, fighter.GetParent() == receiver);
            Assert.IsNull(fighter.Movement);
        }

        [Test]
        public void HandleResults_SabotagedCarrierDuringDelivery_PreservesJourneyBackToProducer()
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Delivering;
            fighter.ProducerPlanetID = scene.fallback.InstanceID;
            MovementState journey = TestMovement.Create(
                transitTicks: 5,
                ticksElapsed: 2,
                originPosition: scene.fallback.GetPosition(),
                destinationPlanetInstanceID: scene.origin.InstanceID
            );
            fighter.Movement = journey;
            scene.game.AttachNode(fighter, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectSabotagedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreSame(scene.fallback, fighter.GetParent());
            Assert.AreSame(journey, fighter.Movement);
            Assert.AreEqual(2, journey.TicksElapsed);
            Assert.AreEqual(scene.fallback.InstanceID, journey.NextLeg.DestinationPlanetInstanceID);
        }

        [Test]
        public void HandleResults_AutoscrappedCarrierWithIncomingFighter_KeepsFighterInTransit()
        {
            var scene = BuildRemovedCarrierScene();
            scene.carrier.StarfighterCapacity = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.Hyperdrive = 1;
            scene.game.AttachNode(fighter, scene.fallback);
            Assert.IsTrue(
                scene.movement.TryRequestMove(new[] { fighter }, scene.carrier, "empire")
            );
            MovementState journey = fighter.Movement;
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectAutoscrappedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreSame(scene.fallback, fighter.GetParent());
            Assert.AreSame(journey, fighter.Movement);
            Assert.AreEqual(scene.fallback.InstanceID, journey.NextLeg.DestinationPlanetInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_DestroyedCarrierWithUnfinishedFighter_PrefersLocalLandingToProducer(
            bool friendlyPlanet
        )
        {
            var scene = BuildRemovedCarrierScene();
            if (friendlyPlanet)
                scene.origin.OwnerInstanceID = "empire";
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Building;
            fighter.ProducerPlanetID = scene.fallback.InstanceID;
            fighter.ManufacturingProgress = 4;
            scene.carrier.StarfighterCapacity = 1;
            scene.game.AttachNode(fighter, scene.carrier);
            scene.game.DeleteNode(scene.carrier);

            scene.resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = scene.carrier,
                    Context = scene.origin,
                }
            );

            Assert.AreSame(friendlyPlanet ? scene.origin : scene.fallback, fighter.GetParent());
            Assert.AreEqual(4, fighter.ManufacturingProgress);
            Assert.IsNull(fighter.Movement);
        }

        /// <summary>
        /// Supplies the producer with one point of troop training per tick.
        /// </summary>
        /// <param name="game">The test game.</param>
        /// <param name="producer">The planet training units.</param>
        private static void AddTrainingFacility(GameRoot game, Planet producer)
        {
            producer.EnergyCapacity = 10;
            game.GetFactionByOwnerInstanceID("empire").RefinedMaterialStockpile = 100;
            game.AttachNode(
                new Building
                {
                    InstanceID = "facility",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.TrainingFacility,
                    ProductionType = ManufacturingType.Troop,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                producer
            );
        }

        /// <summary>
        /// Adds a supplied shipyard that produces one point per unblocked tick.
        /// </summary>
        /// <param name="game">The test game.</param>
        /// <param name="producer">The planet building the fighter.</param>
        /// <param name="movement">The movement commands used for delivery.</param>
        /// <returns>The manufacturing commands for the test game.</returns>
        private static ManufacturingCommands AddShipyard(
            GameRoot game,
            Planet producer,
            MovementCommands movement
        )
        {
            producer.EnergyCapacity = 1;
            game.GetFactionByOwnerInstanceID("empire").RefinedMaterialStockpile = 100;
            game.AttachNode(
                new Building
                {
                    InstanceID = "yard",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.Shipyard,
                    ProductionType = ManufacturingType.Ship,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                producer
            );
            return new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game),
                movement
            );
        }

        /// <summary>
        /// Runs the reactivation action and publishes its results.
        /// </summary>
        /// <param name="game">The simulation state.</param>
        /// <param name="resultBus">The bus connected to the movement observer.</param>
        /// <param name="officer">The officer to reactivate.</param>
        private static void ReactivateOfficer(
            GameRoot game,
            GameResultBus resultBus,
            Officer officer
        )
        {
            const string eventID = "officer-returns";
            GameActionCommands commands = new GameActionCommands(game, game.Random);
            resultBus.Publish(
                commands.Execute(
                    new[]
                    {
                        new SetNodeStateAction
                        {
                            InstanceID = officer.InstanceID,
                            State = SceneNodeState.Active,
                        },
                    },
                    new GameEvaluationContext(eventID, sourceEventInstanceID: eventID)
                )
            );
        }

        /// <summary>
        /// Builds a carrier-removal scene with one owned evacuation planet.
        /// </summary>
        /// <param name="random">The random source used for movement consequences.</param>
        /// <returns>The constructed carrier-removal scene.</returns>
        private static (
            GameRoot game,
            Planet origin,
            Planet fallback,
            Fleet fleet,
            CapitalShip carrier,
            MovementCommands movement,
            GameResultBus resultBus
        ) BuildRemovedCarrierScene(IRandomNumberProvider random = null)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet origin = new Planet
            {
                InstanceID = "origin",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PositionX = 100,
            };
            Planet fallback = new Planet
            {
                InstanceID = "fallback",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 125,
            };
            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 100,
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(origin, sector);
            game.AttachNode(fallback, sector);
            game.AttachNode(fleet, origin);
            game.AttachNode(carrier, fleet);
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game),
                random ?? new MaximumRNG()
            );
            GameResultBus resultBus = new GameResultBus();
            new MovementObserver(game, movement, new MovementQueries(game)).Connect(resultBus);

            return (game, origin, fallback, fleet, carrier, movement, resultBus);
        }

        /// <summary>
        /// Builds blockade retargeting scene.
        /// </summary>
        /// <returns>The constructed blockade retargeting scene.</returns>
        private (
            GameRoot game,
            Planet origin,
            Planet blockadedDestination,
            Planet nearestSafeDestination,
            Planet fartherSafeDestination,
            Planet blockade,
            MovementCommands movement,
            GameResultBus resultBus
        ) BuildBlockadeRetargetingScene()
        {
            GameConfig config = TestConfig.Create();
            config.Blockade.CapitalShipWithdrawalPenaltyPercent = 100;
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            game.AttachNode(sector, game.GetGalaxyMap());

            Planet origin = new Planet
            {
                InstanceID = "origin",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = 0,
                PositionY = 0,
            };
            Planet blockadedDestination = new Planet
            {
                InstanceID = "blockaded",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = 100,
                PositionY = 0,
            };
            Planet nearestSafeDestination = new Planet
            {
                InstanceID = "nearest-safe",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = 120,
                PositionY = 0,
            };
            Planet fartherSafeDestination = new Planet
            {
                InstanceID = "farther-safe",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = 160,
                PositionY = 0,
            };
            game.AttachNode(origin, sector);
            game.AttachNode(blockadedDestination, sector);
            game.AttachNode(nearestSafeDestination, sector);
            game.AttachNode(fartherSafeDestination, sector);

            Planet blockade = blockadedDestination;
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game),
                new FixedRNG()
            );
            GameResultBus resultBus = new GameResultBus();
            new MovementObserver(game, movement, new MovementQueries(game)).Connect(resultBus);

            return (
                game,
                origin,
                blockadedDestination,
                nearestSafeDestination,
                fartherSafeDestination,
                blockade,
                movement,
                resultBus
            );
        }

        /// <summary>
        /// Makes detection and capture certain while suppressing incidental injuries.
        /// </summary>
        /// <param name="game">The test game whose recovery checks are configured.</param>
        private static void ConfigureRecoveryDetection(GameRoot game)
        {
            game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 100 } };
            game.Config.ProbabilityTables.Mission.Evasion = new() { { -1000, 0 } };
            game.Config.DuelResolution.MinimumInjuryChance = 0;
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 0;
        }

        /// <summary>
        /// Publishes the loss of the receiving planet or ship.
        /// </summary>
        /// <param name="game">The game containing the destination.</param>
        /// <param name="resultBus">The result bus handling the loss.</param>
        /// <param name="destination">The surface or ship receiving the party.</param>
        /// <returns>The loss and its reactions.</returns>
        private static List<GameResult> DestroyDestination(
            GameRoot game,
            GameResultBus resultBus,
            ContainerNode destination
        )
        {
            if (destination is CapitalShip ship)
                return DestroyCarrier(game, resultBus, ship);

            Planet planet = (Planet)destination;
            planet.IsDestroyed = true;
            game.NeutralizeDestroyedPlanet(planet);
            return resultBus.Publish(
                new BombardmentResult { Planet = planet, PlanetDestroyed = true }
            );
        }

        /// <summary>
        /// Removes a carrier and publishes its loss at the recorded battle site.
        /// </summary>
        /// <param name="game">The game containing the carrier.</param>
        /// <param name="resultBus">The result bus handling the loss.</param>
        /// <param name="carrier">The ship to remove.</param>
        /// <returns>The loss and its reactions.</returns>
        private static List<GameResult> DestroyCarrier(
            GameRoot game,
            GameResultBus resultBus,
            CapitalShip carrier
        )
        {
            Planet origin = carrier.GetParentOfType<Planet>();
            game.DeleteNode(carrier);
            return resultBus.Publish(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = carrier,
                    Location = origin,
                    Reason = UnitDestructionReason.Combat,
                }
            );
        }

        /// <summary>
        /// Places an opposing Force user aboard a stationary ship.
        /// </summary>
        /// <param name="game">The test game.</param>
        /// <param name="planet">The system containing the ship.</param>
        private static void AddForceDefender(GameRoot game, Planet planet)
        {
            (_, CapitalShip ship) = AddBlockadingFleet(game, planet);
            Officer defender = EntityFactory.CreateOfficer("defender", "rebels");
            defender.ForceValue = 100;
            game.AttachNode(defender, ship);
        }

        /// <summary>
        /// Adds another completed carrier to the fleet losing a ship.
        /// </summary>
        /// <param name="game">The game that registers the carrier.</param>
        /// <param name="fleet">The fleet that receives the carrier.</param>
        /// <returns>The surviving carrier.</returns>
        private static CapitalShip AddSurvivingCarrier(GameRoot game, Fleet fleet)
        {
            CapitalShip survivor = new()
            {
                InstanceID = "survivor",
                OwnerInstanceID = fleet.OwnerInstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 100,
            };
            game.AttachNode(survivor, fleet);
            return survivor;
        }

        /// <summary>
        /// Adds a stationary friendly carrier with the requested capacity.
        /// </summary>
        /// <param name="game">The scene containing the carrier.</param>
        /// <param name="planet">The carrier's planetary system.</param>
        /// <param name="id">The carrier identifier.</param>
        /// <param name="capacity">The fighter capacity.</param>
        /// <returns>The registered carrier.</returns>
        private static CapitalShip AddFriendlyCarrier(
            GameRoot game,
            Planet planet,
            string id,
            int capacity
        )
        {
            Fleet fleet = EntityFactory.CreateFleet(id + "-fleet", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = id,
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                StarfighterCapacity = capacity,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            return ship;
        }

        /// <summary>
        /// Adds blockading fleet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="starfighterCapacity">The starfighter capacity.</param>
        /// <returns>The result of add blockading fleet.</returns>
        private static (Fleet fleet, CapitalShip ship) AddBlockadingFleet(
            GameRoot game,
            Planet planet,
            int starfighterCapacity = 0
        )
        {
            Fleet fleet = EntityFactory.CreateFleet($"blockader-{planet.InstanceID}", "rebels");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = $"blockader-ship-{planet.InstanceID}",
                OwnerInstanceID = "rebels",
                ManufacturingStatus = ManufacturingStatus.Complete,
                StarfighterCapacity = starfighterCapacity,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            return (fleet, ship);
        }

        /// <summary>
        /// Processes blockade start.
        /// </summary>
        /// <param name="game">The game being processed.</param>
        /// <param name="blockade">The blockaded planet.</param>
        /// <param name="resultBus">The bus that delivers blockade reactions.</param>
        /// <returns>The result of process blockade start.</returns>
        private static List<GameResult> ProcessBlockadeStart(
            GameRoot game,
            Planet blockade,
            GameResultBus resultBus
        )
        {
            Fleet blockadingFleet = blockade
                .GetChildren<Fleet>()
                .First(fleet =>
                    fleet.Movement == null
                    && fleet.OwnerInstanceID == "rebels"
                    && fleet.OwnerInstanceID != blockade.OwnerInstanceID
                    && fleet.HasOperationalCapitalShips()
                );
            return resultBus.Publish(
                new BlockadeChangedResult
                {
                    Planet = blockade,
                    BlockadingFleet = blockadingFleet,
                    Blockaded = true,
                    Tick = game.CurrentTick,
                }
            );
        }

        private sealed class ShipInjuryRollsOnly : IRandomNumberProvider
        {
            private int _remaining;

            /// <summary>
            /// Allows one injury check per officer aboard the lost ship.
            /// </summary>
            /// <param name="officers">The number of embarked officers.</param>
            public ShipInjuryRollsOnly(int officers) => _remaining = officers;

            /// <summary>
            /// Rejects any encounter probability roll.
            /// </summary>
            /// <returns>No value, as an encounter fails the test.</returns>
            public double NextDouble() =>
                throw new AssertionException("Unexpected encounter roll.");

            /// <summary>
            /// Checks the injury roll bounds and rejects additional rolls.
            /// </summary>
            /// <param name="min">The inclusive lower bound.</param>
            /// <param name="max">The exclusive upper bound.</param>
            /// <returns>The highest possible percentage roll.</returns>
            public int NextInt(int min, int max)
            {
                Assert.Greater(_remaining--, 0, "Unexpected encounter roll.");
                Assert.AreEqual((0, 100), (min, max));
                return 99;
            }
        }
    }
}
