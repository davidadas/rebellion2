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

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_DestroyedCarrierWithSurvivingCarrier_MovesOfficerWithinFleet(
            bool withdrawing
        )
        {
            var scene = BuildRemovedCarrierScene();
            CapitalShip survivor = new CapitalShip
            {
                InstanceID = "survivor",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 100,
                Hyperdrive = 1,
            };
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            scene.game.AttachNode(survivor, scene.fleet);
            scene.game.AttachNode(officer, scene.carrier);
            scene.game.DeleteNode(scene.carrier);
            if (withdrawing)
                scene.movement.RequestMove(scene.fleet, scene.fallback);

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
            scene.origin.OwnerInstanceID = "empire";
            scene.fallback.OwnerInstanceID = "rebels";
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
        public void HandleResults_DestroyedCaptorsCarrierWithSafeDestination_PreservesCustody()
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

            Assert.AreSame(scene.fallback, officer.GetParent());
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual("empire", officer.CaptorInstanceID);
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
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

        [Test]
        public void HandleResults_DestroyedCarrierOverNeutralPlanetWithoutDestination_RetainsOfficerLocally()
        {
            var scene = BuildRemovedCarrierScene();
            scene.origin.OwnerInstanceID = null;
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
            Assert.AreSame(scene.origin, officer.GetParent());
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsNull(officer.CaptorInstanceID);
            Assert.IsNull(officer.Movement);
            Assert.IsTrue(
                results
                    .OfType<OfficerCaptureStateResult>()
                    .Any(result => ReferenceEquals(result.TargetOfficer, officer))
            );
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
        /// <returns>The constructed carrier-removal scene.</returns>
        private static (
            GameRoot game,
            Planet origin,
            Planet fallback,
            Fleet fleet,
            CapitalShip carrier,
            MovementCommands movement,
            GameResultBus resultBus
        ) BuildRemovedCarrierScene()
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
                new MovementQueries(game)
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
    }
}
