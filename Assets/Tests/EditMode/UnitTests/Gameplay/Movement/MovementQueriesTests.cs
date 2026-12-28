using System;
using System.Collections.Generic;
using System.Drawing;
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
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;
using Rebellion.Util.Random;
using UnityEngine;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class MovementQueriesTests
    {
        [Test]
        public void CanSetFleetWaypointRoute_CapitalShipInTransit_DoesNotLogWarnings()
        {
            (GameRoot game, Planet origin, Planet destination, _, MovementQueries movement) =
                BuildScene();
            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            CapitalShip ship = CreateMovableCapitalShip("ship");
            game.AttachNode(fleet, origin);
            game.AttachNode(ship, fleet);
            ship.Movement = TestMovement.Create(transitTicks: 10);

            List<string> warnings = CaptureWarnings(() =>
                Assert.IsFalse(
                    movement.CanSetFleetWaypointRoute(
                        new ISceneNode[] { ship },
                        new[] { destination.InstanceID },
                        "empire"
                    )
                )
            );

            Assert.IsEmpty(warnings);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void TryEstimateRetargetedTransitTicks_InboundJourney_IncludesUnfinishedLeg(
            bool legacyMovement,
            bool fighter
        )
        {
            var scene = BuildScene(TestConfig.Create());
            IMovable unit = scene.officer;
            if (fighter)
            {
                Starfighter starfighter = EntityFactory.CreateStarfighter(
                    "incoming-fighter",
                    "empire"
                );
                starfighter.Hyperdrive = 100;
                starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
                unit = starfighter;
                scene.game.AttachNode(unit, scene.origin);
            }
            scene.game.MoveNode(unit, scene.destination);
            unit.Movement = legacyMovement
                ? SerializationHelper.Deserialize<MovementState>(
                    "<MovementState><TransitTicks>20</TransitTicks><TicksElapsed>4</TicksElapsed>"
                        + "<OriginPositionX>0</OriginPositionX><OriginPositionY>0</OriginPositionY>"
                        + "<CurrentPositionX>20</CurrentPositionX><CurrentPositionY>20</CurrentPositionY></MovementState>"
                )
                : TestMovement.Create(
                    transitTicks: 20,
                    ticksElapsed: 4,
                    originPosition: scene.origin.GetPosition(),
                    currentPosition: new Point(20, 20),
                    destinationPlanetInstanceID: scene.destination.InstanceID
                );
            int expectedTicks =
                16 + scene.movement.CalculateTransitTicks(unit, scene.destination, scene.origin);

            bool estimated = scene.movement.TryEstimateRetargetedTransitTicks(
                unit,
                scene.origin,
                out int ticks
            );

            Assert.IsTrue(estimated);
            Assert.AreEqual(expectedTicks, ticks);
            Assert.AreEqual(4, unit.Movement.TicksElapsed);
            Assert.IsNull(unit.Movement.NextLeg);
            if (legacyMovement)
                Assert.IsNull(unit.Movement.DestinationPlanetInstanceID);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void TryEstimateRetargetedTransitTicks_ContinuedFighterJourney_IncludesUnfinishedLeg(
            int hyperdrive
        )
        {
            var scene = BuildScene(TestConfig.Create());
            Starfighter fighter = EntityFactory.CreateStarfighter("continuing-fighter", "empire");
            fighter.Hyperdrive = hyperdrive;
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.origin);
            fighter.Movement = new MovementState(
                new MovementLeg(10, scene.origin.GetPosition(), scene.destination.InstanceID),
                scene.origin.InstanceID,
                "continuing-group"
            );
            fighter.Movement.Advance(4, scene.destination.GetPosition());
            fighter.Movement.Redirect(
                new MovementLeg(1, scene.destination.GetPosition(), scene.origin.InstanceID),
                scene.destination.InstanceID,
                scene.origin.InstanceID
            );
            MovementState before = fighter.Movement.CreateCopy();
            int onwardTicks = scene.movement.CalculateTransitTicks(
                fighter,
                scene.destination,
                scene.origin
            );

            bool estimated = scene.movement.TryEstimateRetargetedTransitTicks(
                fighter,
                scene.origin,
                out int ticks
            );

            Assert.IsTrue(estimated);
            Assert.AreEqual(6 + onwardTicks, ticks);
            Assert.AreEqual(before.TicksElapsed, fighter.Movement.TicksElapsed);
            Assert.AreEqual(before.CurrentPosition, fighter.Movement.CurrentPosition);
            Assert.AreEqual(before.NextLeg.TransitTicks, fighter.Movement.NextLeg.TransitTicks);
        }

        [Test]
        public void GetPreviousLocation_ClearedSavedLocation_DoesNotReviveGraphHistory()
        {
            var scene = BuildScene();
            scene.game.MoveNode(scene.officer, scene.destination);
            scene.officer.Movement = SerializationHelper.Deserialize<MovementState>(
                SerializationHelper.Serialize(
                    TestMovement.Create(previousLocationInstanceID: string.Empty)
                )
            );

            Assert.AreEqual(scene.origin.InstanceID, scene.officer.LastParentInstanceID);
            Assert.IsNull(scene.movement.GetPreviousLocation(scene.officer));
        }

        [Test]
        public void GetPreviousLocation_OlderDelivery_ResolvesProducerWithoutParentHistory()
        {
            var scene = BuildScene();
            Starfighter fighter = EntityFactory.CreateStarfighter("delivery", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Delivering;
            fighter.ProducerPlanetID = scene.origin.InstanceID;
            fighter.Movement = TestMovement.Create(transitTicks: 10);
            scene.game.AttachNode(fighter, scene.destination);

            Assert.IsNull(fighter.LastParentInstanceID);
            Assert.AreSame(scene.origin, scene.movement.GetPreviousLocation(fighter));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TryGetSelectionTransitTicks_UnavailableDestination_DoesNotLogWarnings(
            bool fleetDestination
        )
        {
            (GameRoot game, _, Planet destination, Officer officer, MovementQueries movement) =
                BuildScene();
            ContainerNode target = destination;
            if (fleetDestination)
            {
                Fleet fleet = EntityFactory.CreateFleet("empty-fleet", "empire");
                game.AttachNode(fleet, destination);
                target = fleet;
            }
            else
                destination.OwnerInstanceID = "rebels";

            List<string> warnings = CaptureWarnings(() =>
                Assert.IsFalse(
                    movement.TryGetSelectionTransitTicks(
                        new ISceneNode[] { officer },
                        target,
                        "empire",
                        out _
                    )
                )
            );

            Assert.IsEmpty(warnings);
        }

        [Test]
        public void TryGetTransitTicks_ValidDestination_DoesNotMoveUnit()
        {
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene();

            bool result = movement.TryGetTransitTicks(
                new List<IMovable> { officer },
                destination,
                out int transitTicks
            );

            Assert.IsTrue(result);
            Assert.Greater(transitTicks, 0);
            Assert.AreEqual(origin, officer.GetParent());
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void TryGetTransitTicks_OfficerWithTravelTrait_HalvesTransitTime()
        {
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene();
            Assert.IsTrue(
                movement.TryGetTransitTicks(
                    new List<IMovable> { officer },
                    destination,
                    out int normalTicks
                )
            );
            BindTravelTrait(officer);

            Assert.IsTrue(
                movement.TryGetTransitTicks(
                    new List<IMovable> { officer },
                    destination,
                    out int acceleratedTicks
                )
            );

            Assert.AreEqual(Math.Max(1, normalTicks / 2), acceleratedTicks);
        }

        [TestCase(-3, -50)]
        [TestCase(3, 50)]
        [TestCase(-1000, 0)]
        public void TryGetTransitTicks_TravelModifier_AdjustsTicksAndPreservesMinimum(
            int amount,
            int percent
        )
        {
            var scene = BuildScene();
            Assert.IsTrue(
                scene.movement.TryGetTransitTicks(
                    new IMovable[] { scene.officer },
                    scene.destination,
                    out int normalTicks
                )
            );
            OfficerTraitDefinition trait = new()
            {
                ID = "travel",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.PersonnelTravelTime,
                        Amount = amount,
                        Percent = percent,
                    },
                },
            };
            scene.officer.Traits.Add(trait.ID);
            scene.officer.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );

            Assert.IsTrue(
                scene.movement.TryGetTransitTicks(
                    new IMovable[] { scene.officer },
                    scene.destination,
                    out int ticks
                )
            );

            Assert.AreEqual(Math.Max(1, normalTicks * (100 + percent) / 100 + amount), ticks);
        }

        [TestCase(20, 5)]
        [TestCase(100, 50)]
        public void GetPersonnelGroupTravelTime_DifferentSharedEffects_ChoosesBestForJourney(
            int baseTicks,
            int expectedTicks
        )
        {
            Officer first = new();
            Officer second = new();
            OfficerTraitDefinition percent = new()
            {
                ID = "percent",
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
            OfficerTraitDefinition flat = new()
            {
                ID = "flat",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.PersonnelTravelTime,
                        Amount = -15,
                        Scope = OfficerTraitModifierScope.Group,
                    },
                },
            };
            first.Traits.Add(percent.ID);
            second.Traits.Add(flat.ID);
            first.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [percent.ID] = percent }
            );
            second.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [flat.ID] = flat }
            );

            int ticks = MovementTravelTime.GetPersonnelGroupTravelTime(
                new IMovable[] { first, second },
                baseTicks
            );

            Assert.AreEqual(expectedTicks, ticks);
        }

        [Test]
        public void GetPersonnelGroupTravelTime_SharedPenalty_AppliesToCompanions()
        {
            Officer first = new();
            OfficerTraitDefinition trait = new()
            {
                ID = "slow",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.PersonnelTravelTime,
                        Percent = 25,
                        Scope = OfficerTraitModifierScope.Group,
                    },
                },
            };
            first.Traits.Add(trait.ID);
            first.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );

            Assert.AreEqual(
                125,
                MovementTravelTime.GetPersonnelGroupTravelTime(
                    new IMovable[] { first, new Officer() },
                    100
                )
            );
        }

        [Test]
        public void GetPersonnelGroupTravelTime_SelfModifier_DoesNotApplyToCompanions()
        {
            Officer first = new();
            OfficerTraitDefinition trait = new()
            {
                ID = "fast",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.PersonnelTravelTime,
                        Percent = -50,
                        Scope = OfficerTraitModifierScope.Self,
                    },
                },
            };
            first.Traits.Add(trait.ID);
            first.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );

            Assert.AreEqual(
                100,
                MovementTravelTime.GetPersonnelGroupTravelTime(
                    new IMovable[] { first, new Officer() },
                    100
                )
            );
        }

        [Test]
        public void TryGetTransitTicks_OfficerGroupWithTravelTrait_HalvesEntireGroupTransitTime()
        {
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene();
            Officer companion = EntityFactory.CreateOfficer("o2", "empire");
            game.AttachNode(companion, origin);
            Assert.IsTrue(
                movement.TryGetTransitTicks(
                    new List<IMovable> { officer, companion },
                    destination,
                    out int normalTicks
                )
            );
            BindTravelTrait(officer);

            Assert.IsTrue(
                movement.TryGetTransitTicks(
                    new List<IMovable> { officer, companion },
                    destination,
                    out int acceleratedTicks
                )
            );

            Assert.AreEqual(Math.Max(1, normalTicks / 2), acceleratedTicks);
        }

        [Test]
        public void TryGetTransitTicks_OfficerGroupWithSpecialForces_DoesNotApplyTravelTrait()
        {
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene();
            Assert.IsTrue(
                movement.TryGetTransitTicks(
                    new List<IMovable> { officer },
                    destination,
                    out int normalTicks
                )
            );
            BindTravelTrait(officer);
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(specialForces, origin);

            Assert.IsTrue(
                movement.TryGetTransitTicks(
                    new List<IMovable> { officer, specialForces },
                    destination,
                    out int groupTicks
                )
            );

            Assert.AreEqual(normalTicks, groupTicks);
        }

        [Test]
        public void GetPersonnelGroupTravelTime_FleetContainingTraitOfficer_ReturnsNormalTime()
        {
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            BindTravelTrait(officer);
            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            fleet.AddChild(ship);
            ship.SetParent(fleet);
            ship.AddChild(officer);
            officer.SetParent(ship);

            int travelTimePercent = MovementTravelTime.GetPersonnelGroupTravelTime(
                new List<IMovable> { fleet },
                100
            );

            Assert.AreEqual(100, travelTimePercent);
        }

        [Test]
        public void TryGetTransitTicks_FleetWithUnfinishedSlowerShip_IgnoresUnfinishedShip()
        {
            GameConfig config = new GameConfig
            {
                Movement = new GameConfig.MovementConfig
                {
                    DistanceDivisor = 5,
                    MinTransitTicks = 1,
                    SameSectorMinTransitTicks = 1,
                    DefaultFighterHyperdrive = 60,
                    DefaultPersonnelHyperdrive = 100,
                },
            };
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer _,
                MovementQueries movement
            ) = BuildScene(config);
            Fleet fleet = EntityFactory.CreateFleet("mixed-fleet", "empire");
            game.AttachNode(fleet, origin);
            CapitalShip completedShip = CreateMovableCapitalShip("completed-ship");
            completedShip.Hyperdrive = 80;
            game.AttachNode(completedShip, fleet);
            Assert.IsTrue(
                movement.TryGetTransitTicks(
                    new List<IMovable> { fleet },
                    destination,
                    out int completedOnlyTicks
                )
            );
            CapitalShip unfinishedShip = new CapitalShip
            {
                InstanceID = "unfinished-ship",
                OwnerInstanceID = "empire",
                Hyperdrive = 100,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            game.AttachNode(unfinishedShip, fleet);

            bool estimated = movement.TryGetTransitTicks(
                new List<IMovable> { fleet },
                destination,
                out int mixedFleetTicks
            );

            Assert.IsTrue(estimated);
            Assert.AreEqual(completedOnlyTicks, mixedFleetTicks);
            Assert.IsNull(fleet.Movement);
        }

        [Test]
        public void CalculateTransitTicks_HigherHyperdriveRating_ReturnsLongerDuration()
        {
            GameConfig config = new GameConfig
            {
                Movement = new GameConfig.MovementConfig
                {
                    DistanceDivisor = 5,
                    MinTransitTicks = 1,
                    SameSectorMinTransitTicks = 1,
                    DefaultFighterHyperdrive = 60,
                    DefaultPersonnelHyperdrive = 100,
                },
            };
            (_, Planet origin, Planet destination, _, MovementQueries movement) = BuildScene(
                config
            );
            destination.PositionX = 100;
            destination.PositionY = 0;
            CapitalShip fasterShip = CreateMovableCapitalShip("faster-ship");
            fasterShip.Hyperdrive = 80;
            CapitalShip slowerShip = CreateMovableCapitalShip("slower-ship");
            slowerShip.Hyperdrive = 100;

            int fasterTransitTicks = movement.CalculateTransitTicks(
                fasterShip,
                origin,
                destination
            );
            int slowerTransitTicks = movement.CalculateTransitTicks(
                slowerShip,
                origin,
                destination
            );

            Assert.AreEqual(16, fasterTransitTicks);
            Assert.AreEqual(20, slowerTransitTicks);
        }

        [Test]
        public void CalculateTransitTicks_FractionalDistanceDivisor_ScalesDuration()
        {
            GameConfig config = new GameConfig
            {
                Movement = new GameConfig.MovementConfig
                {
                    DistanceDivisor = 2.5,
                    MinTransitTicks = 1,
                    SameSectorMinTransitTicks = 1,
                    DefaultFighterHyperdrive = 60,
                    DefaultPersonnelHyperdrive = 100,
                },
            };
            (_, Planet origin, Planet destination, _, MovementQueries movement) = BuildScene(
                config
            );
            destination.PositionX = 100;
            destination.PositionY = 0;
            CapitalShip ship = CreateMovableCapitalShip("ship");
            ship.Hyperdrive = 80;

            int transitTicks = movement.CalculateTransitTicks(ship, origin, destination);

            Assert.AreEqual(32, transitTicks);
        }

        [Test]
        public void CalculateTransitTicks_Officer_UsesConfiguredOfficerHyperdrive()
        {
            GameConfig config = new GameConfig
            {
                Movement = new GameConfig.MovementConfig
                {
                    DistanceDivisor = 5,
                    MinTransitTicks = 1,
                    SameSectorMinTransitTicks = 1,
                    DefaultFighterHyperdrive = 60,
                    DefaultPersonnelHyperdrive = 100,
                },
            };
            (_, Planet origin, Planet destination, Officer officer, MovementQueries movement) =
                BuildScene(config);
            destination.PositionX = 100;
            destination.PositionY = 0;

            int transitTicks = movement.CalculateTransitTicks(officer, origin, destination);

            Assert.AreEqual(20, transitTicks);
        }

        [TestCase(1, 0, 1)]
        [TestCase(2, 0, 1)]
        [TestCase(8, 0, 7)]
        [TestCase(8, 2, 8)]
        [TestCase(16, 0, 15)]
        [TestCase(16, 1, 16)]
        [TestCase(10, 0, 10)]
        public void CalculateTransitTicks_PersonnelAtDistanceBoundary_UsesWholeMapDistance(
            int x,
            int y,
            int expected
        )
        {
            GameConfig config = CreateMovementConfig();
            config.Movement.DistanceDivisor = 1;
            var (game, origin, destination, officer, movement) = BuildScene(config);
            destination.PositionX = x;
            destination.PositionY = y;
            SpecialForces escort = new()
            {
                InstanceID = "escort",
                OwnerInstanceID = officer.OwnerInstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(escort, origin);

            Assert.AreEqual(expected, movement.CalculateTransitTicks(officer, origin, destination));
            Assert.AreEqual(expected, movement.CalculateTransitTicks(escort, origin, destination));
        }

        [Test]
        public void CalculateTransitTicks_SpecialForces_UsesConfiguredOfficerHyperdrive()
        {
            GameConfig config = new GameConfig
            {
                Movement = new GameConfig.MovementConfig
                {
                    DistanceDivisor = 5,
                    MinTransitTicks = 1,
                    SameSectorMinTransitTicks = 1,
                    DefaultFighterHyperdrive = 50,
                    DefaultPersonnelHyperdrive = 100,
                },
            };
            (GameRoot game, Planet origin, Planet destination, _, MovementQueries movement) =
                BuildScene(config);
            destination.PositionX = 100;
            destination.PositionY = 0;
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(specialForces, origin);

            int transitTicks = movement.CalculateTransitTicks(specialForces, origin, destination);

            Assert.AreEqual(20, transitTicks);
        }

        [Test]
        public void CalculateTransitTicks_Regiment_UsesStandardTravelRating()
        {
            GameConfig config = CreateMovementConfig();
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene(config);
            destination.PositionX = 100;
            destination.PositionY = 0;
            Regiment regiment = EntityFactory.CreateRegiment("regiment", "empire");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(regiment, origin);

            int officerTransitTicks = movement.CalculateTransitTicks(officer, origin, destination);
            int regimentTransitTicks = movement.CalculateTransitTicks(
                regiment,
                origin,
                destination
            );

            Assert.AreEqual(20, regimentTransitTicks);
            Assert.AreEqual(officerTransitTicks, regimentTransitTicks);
        }

        [Test]
        public void CalculateTransitTicks_Building_UsesStandardTravelRating()
        {
            GameConfig config = CreateMovementConfig();
            (GameRoot game, Planet origin, Planet destination, _, MovementQueries movement) =
                BuildScene(config);
            destination.PositionX = 100;
            destination.PositionY = 0;
            origin.EnergyCapacity = 1;
            Building building = new Building
            {
                InstanceID = "building",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            game.AttachNode(building, origin);

            int transitTicks = movement.CalculateTransitTicks(building, origin, destination);

            Assert.AreEqual(20, transitTicks);
        }

        [Test]
        public void CalculateTransitTicks_StarfighterWithHyperdrive_UsesUnitRating()
        {
            GameConfig config = CreateMovementConfig();
            (GameRoot game, Planet origin, Planet destination, _, MovementQueries movement) =
                BuildScene(config);
            destination.PositionX = 100;
            destination.PositionY = 0;
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.Hyperdrive = 80;
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(starfighter, origin);

            int transitTicks = movement.CalculateTransitTicks(starfighter, origin, destination);

            Assert.AreEqual(16, transitTicks);
        }

        [Test]
        public void TryEstimateManufacturedTransitTicks_StarfighterWithoutHyperdrive_UsesStandardTravelRating()
        {
            GameConfig config = CreateMovementConfig();
            (GameRoot game, Planet origin, Planet destination, _, MovementQueries movement) =
                BuildScene(config);
            destination.PositionX = 100;
            destination.PositionY = 0;
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.Hyperdrive = 0;
            starfighter.ManufacturingStatus = ManufacturingStatus.Building;
            game.AttachNode(starfighter, origin);

            bool estimated = movement.TryEstimateManufacturedTransitTicks(
                starfighter,
                origin,
                destination,
                out int transitTicks
            );

            Assert.IsTrue(estimated);
            Assert.AreEqual(20, transitTicks);
        }

        [Test]
        public void CalculateTransitTicks_ZeroDistanceDivisor_ThrowsInvalidOperationException()
        {
            GameConfig config = new GameConfig
            {
                Movement = new GameConfig.MovementConfig
                {
                    DistanceDivisor = 0,
                    MinTransitTicks = 1,
                    SameSectorMinTransitTicks = 1,
                    DefaultFighterHyperdrive = 60,
                    DefaultPersonnelHyperdrive = 100,
                },
            };
            (_, Planet origin, Planet destination, _, MovementQueries movement) = BuildScene(
                config
            );
            CapitalShip ship = CreateMovableCapitalShip("ship");
            ship.Hyperdrive = 80;

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                movement.CalculateTransitTicks(ship, origin, destination)
            );

            Assert.AreEqual(
                "Movement distance divisor must be greater than zero.",
                exception.Message
            );
        }

        [Test]
        public void TryEstimateManufacturedTransitTicks_ValidDestination_DoesNotAssignMovement()
        {
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene();

            bool result = movement.TryEstimateManufacturedTransitTicks(
                officer,
                origin,
                destination,
                out int transitTicks
            );

            Assert.IsTrue(result);
            Assert.Greater(transitTicks, 0);
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void TryEstimateManufacturedTransitTicks_ViewFleetDestination_UsesLiveFleetLocation()
        {
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene();

            Fleet liveFleet = EntityFactory.CreateFleet("f1", "empire");
            game.AttachNode(liveFleet, destination);

            Fleet viewFleet = EntityFactory.CreateFleet(liveFleet.InstanceID, "empire");

            bool result = movement.TryEstimateManufacturedTransitTicks(
                officer,
                origin,
                viewFleet,
                out int transitTicks
            );

            Assert.IsTrue(result);
            Assert.Greater(transitTicks, 0);
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void TryEstimateManufacturedTransitTicks_ViewOriginAndDestinationAtSamePlanet_ReturnsZero()
        {
            (GameRoot game, Planet origin, Planet _, Officer officer, MovementQueries movement) =
                BuildScene();
            Planet viewOrigin = new Planet { InstanceID = origin.InstanceID };

            bool result = movement.TryEstimateManufacturedTransitTicks(
                officer,
                viewOrigin,
                viewOrigin,
                out int transitTicks
            );

            Assert.IsTrue(result);
            Assert.AreEqual(0, transitTicks);
        }

        [Test]
        public void TryEstimateManufacturedTransitTicks_HostilePlanetDestination_ReturnsFalse()
        {
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene();
            destination.OwnerInstanceID = "rebels";

            bool result = movement.TryEstimateManufacturedTransitTicks(
                officer,
                origin,
                destination,
                out int transitTicks
            );

            Assert.IsFalse(result);
            Assert.AreEqual(0, transitTicks);
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void TryEstimateManufacturedTransitTicks_StarfighterToEnemyBlockadedPlanet_ReturnsFalse()
        {
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer _,
                MovementQueries movement
            ) = BuildScene();
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.ManufacturingStatus = ManufacturingStatus.Building;
            AddBlockadingFleet(game, destination);

            bool estimated = movement.TryEstimateManufacturedTransitTicks(
                starfighter,
                origin,
                destination,
                out _
            );

            Assert.IsFalse(estimated);
        }

        [TestCase(false, false, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        public void TryEstimateManufacturedTransitTicks_UnownedTemplate_UsesProspectiveOwner(
            bool hostile,
            bool blockaded,
            bool expected
        )
        {
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer _,
                MovementQueries movement
            ) = BuildScene();
            Starfighter template = new Starfighter();
            if (hostile)
                destination.OwnerInstanceID = "rebels";
            if (blockaded)
                AddBlockadingFleet(game, destination);

            bool estimated = movement.TryEstimateManufacturedTransitTicks(
                template,
                origin,
                destination,
                out _,
                "empire"
            );

            Assert.AreEqual(expected, estimated);
        }

        [TestCase(0, 0, 41)]
        [TestCase(20, 0, 61)]
        [TestCase(-20, 0, 21)]
        [TestCase(0, 1, 41.41)]
        public void GetPersonnelEncounterOdds_HostileDetector_ReturnsCompleteProjection(
            int evasionPoints,
            int evasionPercent,
            double expectedEvasion
        )
        {
            GameConfig config = TestConfig.Create();
            config.ProbabilityTables.Mission.Foil = new Dictionary<int, int> { { -1000, 73 } };
            config.ProbabilityTables.Mission.Evasion = new Dictionary<int, int> { { -1000, 41 } };
            (
                GameRoot game,
                Planet _,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene(config);
            (_, CapitalShip ship) = AddBlockadingFleet(game, destination, starfighterCapacity: 1);
            Starfighter detector = EntityFactory.CreateStarfighter("detector", "rebels");
            detector.DetectionRating = 100;
            detector.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(detector, ship);
            if (evasionPoints != 0 || evasionPercent != 0)
            {
                OfficerTraitDefinition trait = new()
                {
                    ID = "evasion",
                    Modifiers = new()
                    {
                        new()
                        {
                            Stat = OfficerTraitStat.CaptureEvasionChance,
                            Amount = evasionPoints,
                            Percent = evasionPercent,
                        },
                    },
                };
                officer.BindTraitDefinitions(
                    new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
                );
                officer.Traits.Add(trait.ID);
            }

            PersonnelMovementEncounterOdds odds = movement.GetPersonnelEncounterOdds(
                new IMissionParticipant[] { officer },
                destination
            );

            CollectionAssert.AreEqual(
                new ISceneNode[] { ship, detector },
                odds.Detectors.Select(odds => odds.Detector)
            );
            PersonnelMovementDetectorOdds detectorOdds = odds.Detectors.Single(odds =>
                odds.Detector == detector
            );
            Assert.AreSame(detector, detectorOdds.Detector);
            Assert.AreEqual(73, detectorOdds.DetectionProbability);
            Assert.AreEqual(expectedEvasion, detectorOdds.GetEvasionProbability(officer), 0.0001);
        }

        [Test]
        public void GetPersonnelEncounterOdds_MixedDefenders_UsesOnlyCapitalShipsAndCarriedFighters()
        {
            (
                GameRoot game,
                Planet _,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene();
            destination.OwnerInstanceID = "rebels";
            (_, CapitalShip ship) = AddBlockadingFleet(game, destination, starfighterCapacity: 1);
            Starfighter carriedFighter = EntityFactory.CreateStarfighter(
                "carried-fighter",
                "rebels"
            );
            Starfighter groundFighter = EntityFactory.CreateStarfighter("ground-fighter", "rebels");
            Regiment carriedRegiment = EntityFactory.CreateRegiment("carried-regiment", "rebels");
            Regiment groundRegiment = EntityFactory.CreateRegiment("ground-regiment", "rebels");
            carriedFighter.ManufacturingStatus = ManufacturingStatus.Complete;
            groundFighter.ManufacturingStatus = ManufacturingStatus.Complete;
            carriedRegiment.ManufacturingStatus = ManufacturingStatus.Complete;
            groundRegiment.ManufacturingStatus = ManufacturingStatus.Complete;
            ship.RegimentCapacity = 1;
            game.AttachNode(carriedFighter, ship);
            game.AttachNode(carriedRegiment, ship);
            game.AttachNode(groundFighter, destination);
            game.AttachNode(groundRegiment, destination);

            PersonnelMovementEncounterOdds odds = movement.GetPersonnelEncounterOdds(
                new IMissionParticipant[] { officer },
                destination
            );

            CollectionAssert.AreEqual(
                new ISceneNode[] { ship, carriedFighter },
                odds.Detectors.Select(entry => entry.Detector)
            );
        }

        [Test]
        public void GetPersonnelEncounterOdds_HostileFleetForceUser_ReturnsOnlyShipDetector()
        {
            GameConfig config = TestConfig.Create();
            config.Jedi.MissionParticipantEncounterMinimum = 1;
            config.Jedi.MissionDefenderEncounterMinimum = 1;
            config.Jedi.EncounterProbabilityOffset = -10;
            (
                GameRoot game,
                Planet _,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene(config);
            officer.ForceValue = 20;
            (_, CapitalShip ship) = AddBlockadingFleet(game, destination);
            Officer defender = EntityFactory.CreateOfficer("force-defender", "rebels");
            defender.ForceValue = 40;
            game.AttachNode(defender, ship);

            PersonnelMovementEncounterOdds odds = movement.GetPersonnelEncounterOdds(
                new IMissionParticipant[] { officer },
                destination
            );

            Assert.AreSame(ship, odds.Detectors.Single().Detector);
        }

        [Test]
        public void GetPersonnelEncounterOdds_CompletedDetectionBlocker_ReturnsNoDetectors()
        {
            (
                GameRoot game,
                Planet _,
                Planet destination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene(TestConfig.Create());
            (_, CapitalShip ship) = AddBlockadingFleet(game, destination, starfighterCapacity: 1);
            Starfighter detector = EntityFactory.CreateStarfighter("detector", "rebels");
            detector.DetectionRating = 100;
            detector.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(detector, ship);
            destination.EnergyCapacity = 1;
            Building blocker = new Building
            {
                InstanceID = "detection-blocker",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                IsDetectionBlocker = true,
            };
            game.AttachNode(blocker, destination);
            officer.ForceValue = 100;
            Officer defender = EntityFactory.CreateOfficer("force-defender", "rebels");
            defender.ForceValue = 100;
            game.AttachNode(defender, ship);

            PersonnelMovementEncounterOdds odds = movement.GetPersonnelEncounterOdds(
                new IMissionParticipant[] { officer },
                destination
            );

            Assert.IsEmpty(odds.Detectors);
        }

        [Test]
        public void FindSafeRelocationDestinations_InTransitUnit_RanksFromCurrentPosition()
        {
            (
                GameRoot game,
                Planet excludedOrigin,
                Planet assignedDestination,
                Officer officer,
                MovementQueries movement
            ) = BuildScene();
            excludedOrigin.OwnerInstanceID = "rebels";
            Planet livePositionNearest = new Planet
            {
                InstanceID = "live-position-nearest",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 20,
                PositionY = 0,
            };
            Planet assignedDestinationNearest = new Planet
            {
                InstanceID = "assigned-destination-nearest",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 90,
                PositionY = 100,
            };
            game.AttachNode(livePositionNearest, assignedDestination.GetParent());
            game.AttachNode(assignedDestinationNearest, assignedDestination.GetParent());
            game.MoveNode(officer, assignedDestination);
            officer.Movement = TestMovement.Create(
                originPosition: excludedOrigin.GetPosition(),
                currentPosition: new Point(10, 0)
            );

            IReadOnlyList<ContainerNode> destinations = movement.FindSafeRelocationDestinations(
                officer,
                assignedDestination
            );

            Assert.AreSame(livePositionNearest, destinations.First());
        }

        [Test]
        public void CanUseSafeRelocationDestination_AlreadyAtAllowedOrigin_ReturnsTrue()
        {
            (_, Planet origin, _, Officer officer, MovementQueries movement) = BuildScene();

            bool accepted = movement.CanUseSafeRelocationDestination(
                officer,
                origin,
                origin,
                allowOriginPlanet: true
            );

            Assert.IsTrue(accepted);
        }

        [Test]
        public void CanSetFleetWaypointRoute_ValidRoute_DoesNotMutateFleet()
        {
            (
                _,
                Planet origin,
                Planet firstDestination,
                Planet secondDestination,
                Fleet fleet,
                MovementQueries movement
            ) = BuildWaypointScene();

            bool canSetRoute = movement.CanSetFleetWaypointRoute(
                new ISceneNode[] { fleet },
                new[] { firstDestination.InstanceID, secondDestination.InstanceID },
                "empire"
            );

            Assert.IsTrue(canSetRoute);
            Assert.AreSame(origin, fleet.GetParent());
            Assert.IsNull(fleet.Movement);
            Assert.IsEmpty(fleet.Waypoints);
        }

        [Test]
        public void CanSetFleetWaypointRoute_CapitalShip_DoesNotChangeFleetMembership()
        {
            (
                _,
                _,
                Planet firstDestination,
                Planet secondDestination,
                Fleet fleet,
                MovementQueries movement
            ) = BuildWaypointScene();
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();

            bool canSetRoute = movement.CanSetFleetWaypointRoute(
                new ISceneNode[] { ship },
                new[] { firstDestination.InstanceID, secondDestination.InstanceID },
                "empire"
            );

            Assert.IsTrue(canSetRoute);
            Assert.AreSame(fleet, ship.GetParent());
            Assert.IsNull(ship.Movement);
            Assert.IsEmpty(fleet.Waypoints);
        }

        [Test]
        public void TryGetSelectionTransitTicks_CapitalShipToPlanet_ReturnsTransitTime()
        {
            GameConfig config = CreateMovementConfig();
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer _,
                MovementQueries movement
            ) = BuildScene(config);
            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            CapitalShip ship = CreateMovableCapitalShip("ship");
            game.AttachNode(fleet, origin);
            game.AttachNode(ship, fleet);

            bool estimated = movement.TryGetSelectionTransitTicks(
                new ISceneNode[] { ship },
                destination,
                "empire",
                out int transitTicks
            );

            Assert.IsTrue(estimated);
            Assert.Greater(transitTicks, 0);
        }

        [Test]
        public void TryGetSelectionTransitTicks_StarfighterToEnemyBlockadedPlanet_ReturnsFalse()
        {
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer _,
                MovementQueries movement
            ) = BuildScene();
            Starfighter starfighter = EntityFactory.CreateStarfighter("fighter", "empire");
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(starfighter, origin);
            AddBlockadingFleet(game, destination);

            bool estimated = movement.TryGetSelectionTransitTicks(
                new ISceneNode[] { starfighter },
                destination,
                "empire",
                out _
            );

            Assert.IsFalse(estimated);
        }

        [Test]
        public void TryGetSelectionTransitTicks_GroupExceedsDestinationCapacity_ReturnsFalse()
        {
            GameConfig config = CreateMovementConfig();
            (
                GameRoot game,
                Planet origin,
                Planet destination,
                Officer _,
                MovementQueries movement
            ) = BuildScene(config);
            origin.EnergyCapacity = 2;
            destination.EnergyCapacity = 1;
            Building firstBuilding = new Building
            {
                InstanceID = "first-building",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            Building secondBuilding = new Building
            {
                InstanceID = "second-building",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            game.AttachNode(firstBuilding, origin);
            game.AttachNode(secondBuilding, origin);

            bool estimated = movement.TryGetSelectionTransitTicks(
                new ISceneNode[] { firstBuilding, secondBuilding },
                destination,
                "empire",
                out _
            );

            Assert.IsFalse(estimated);
        }

        /// <summary>
        /// Captures warning messages emitted by the supplied operation.
        /// </summary>
        /// <param name="action">The operation exercised with warnings enabled.</param>
        /// <returns>The warning messages emitted while the operation runs.</returns>
        private static List<string> CaptureWarnings(Action action)
        {
            List<string> warnings = new();
            GameLogger.LogLevel originalLevel = GameLogger.MinimumLevel;
            GameLogger.SetMinimumLevel(GameLogger.LogLevel.Warning);
            Application.LogCallback handler = (message, _, type) =>
            {
                if (type == LogType.Warning)
                    warnings.Add(message);
            };
            Application.logMessageReceived += handler;
            try
            {
                action();
            }
            finally
            {
                Application.logMessageReceived -= handler;
                GameLogger.SetMinimumLevel(originalLevel);
            }
            return warnings;
        }

        /// <summary>
        /// Builds scene.
        /// </summary>
        /// <param name="config">The config.</param>
        /// <returns>The constructed scene.</returns>
        private (
            GameRoot game,
            Planet origin,
            Planet destination,
            Officer officer,
            MovementQueries movement
        ) BuildScene(GameConfig config = null)
        {
            GameRoot game = TestGame.Create(config ?? TestConfig.Create());

            Faction empire = new Faction { InstanceID = "empire" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.GetGalaxyMap());

            Planet origin = new Planet
            {
                InstanceID = "p1",
                TypeID = "origin-type",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(origin, sector);

            Planet destination = new Planet
            {
                InstanceID = "p2",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
                PositionY = 100,
            };
            game.AttachNode(destination, sector);

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            game.AttachNode(officer, origin);

            MovementQueries movement = new MovementQueries(game);

            return (game, origin, destination, officer, movement);
        }

        /// <summary>
        /// Connects an officer to a fifty-percent personnel travel trait.
        /// </summary>
        /// <param name="officer">The officer that receives the inherent trait.</param>
        private static void BindTravelTrait(Officer officer)
        {
            OfficerTraitDefinition definition = new OfficerTraitDefinition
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
            officer.Traits.Add(definition.ID);
            officer.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [definition.ID] = definition }
            );
        }

        /// <summary>
        /// Creates synthetic movement configuration for transit-query tests.
        /// </summary>
        /// <returns>The synthetic game configuration.</returns>
        private static GameConfig CreateMovementConfig()
        {
            return new GameConfig
            {
                Movement = new GameConfig.MovementConfig
                {
                    DistanceDivisor = 5,
                    MinTransitTicks = 1,
                    SameSectorMinTransitTicks = 1,
                    DefaultFighterHyperdrive = 60,
                    DefaultPersonnelHyperdrive = 100,
                },
            };
        }

        /// <summary>
        /// Builds waypoint scene.
        /// </summary>
        /// <returns>The constructed waypoint scene.</returns>
        private static (
            GameRoot game,
            Planet origin,
            Planet firstDestination,
            Planet secondDestination,
            Fleet fleet,
            MovementQueries movement
        ) BuildWaypointScene()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet origin = new Planet
            {
                InstanceID = "origin",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            Planet firstDestination = new Planet
            {
                InstanceID = "first-destination",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 50,
                PositionY = 25,
            };
            Planet secondDestination = new Planet
            {
                InstanceID = "second-destination",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
                PositionY = 50,
            };
            game.AttachNode(origin, sector);
            game.AttachNode(firstDestination, sector);
            game.AttachNode(secondDestination, sector);

            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            CapitalShip ship = CreateMovableCapitalShip("ship");
            game.AttachNode(fleet, origin);
            game.AttachNode(ship, fleet);
            MovementQueries movement = new MovementQueries(game);
            return (game, origin, firstDestination, secondDestination, fleet, movement);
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
        /// Creates movable capital ship.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <returns>The created movable capital ship.</returns>
        private static CapitalShip CreateMovableCapitalShip(string instanceId)
        {
            return new CapitalShip
            {
                InstanceID = instanceId,
                OwnerInstanceID = "empire",
                Hyperdrive = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }
    }
}
