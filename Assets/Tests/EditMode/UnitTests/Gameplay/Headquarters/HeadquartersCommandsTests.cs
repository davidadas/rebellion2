using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Gameplay.Scripting;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class HeadquartersCommandsTests
    {
        [Test]
        public void TryRelocate_MobileHeadquarters_DepartsAndClearsPlanetMarker()
        {
            (GameRoot game, Faction faction, Planet origin, Planet destination, Building hq) =
                CreateGame(isMobile: true);
            HeadquartersCommands system = CreateCommands(game);

            Assert.IsTrue(system.TryRelocate(hq, destination));
            Assert.IsNotNull(hq.Movement);
            Assert.IsFalse(origin.IsHeadquarters);
            Assert.IsNull(faction.HQInstanceID);
        }

        [Test]
        public void TryRelocate_MobileHeadquarters_CountsForEventsOnlyAfterArrival()
        {
            (GameRoot game, _, Planet origin, Planet destination, Building headquarters) =
                CreateGame(isMobile: true);
            (HeadquartersCommands commands, MovementCommands movement) = CreateSystems(game);
            GameResultBus results = new GameResultBus();
            using HeadquartersObserver observer = new HeadquartersObserver(game);
            observer.Connect(results);

            bool HasHeadquarters(Planet planet) =>
                GameConditionEvaluator.IsMet(
                    new HasBuildingTypeConditional
                    {
                        PlanetInstanceID = planet.InstanceID,
                        Type = BuildingType.Headquarters,
                    },
                    game
                );

            Assert.IsTrue(HasHeadquarters(origin));
            Assert.IsFalse(HasHeadquarters(destination));
            Assert.IsTrue(commands.TryRelocate(headquarters, destination));
            Assert.IsFalse(HasHeadquarters(origin));
            Assert.IsFalse(HasHeadquarters(destination));

            TestMovement.AdvanceTo(headquarters.Movement, headquarters.Movement.TransitTicks - 1);
            results.Publish(new MovementTickProcessor(movement).ProcessTick(game));
            Assert.IsTrue(destination.IsHeadquarters);
            Assert.IsTrue(HasHeadquarters(destination));
            Assert.IsFalse(HasHeadquarters(origin));
        }

        [Test]
        public void TryRelocate_HeadquartersSnapshot_MovesLiveUnitAndClearsLiveMarker()
        {
            (GameRoot game, Faction faction, Planet origin, Planet destination, Building hq) =
                CreateGame(isMobile: true);
            Planet originSnapshot = (Planet)origin.CreateCopy(recursive: true);
            Building headquartersSnapshot = originSnapshot.GetChildren<Building>().Single();
            Planet destinationSnapshot = (Planet)destination.CreateCopy();

            bool relocated = CreateCommands(game)
                .TryRelocate(headquartersSnapshot, destinationSnapshot);

            Assert.IsTrue(relocated);
            Assert.IsNotNull(hq.Movement);
            Assert.AreSame(destination, hq.GetParent());
            Assert.IsFalse(origin.IsHeadquarters);
            Assert.IsNull(faction.HQInstanceID);
            Assert.IsTrue(originSnapshot.IsHeadquarters);
            Assert.IsNull(headquartersSnapshot.Movement);
        }

        [Test]
        public void TryRelocate_FixedHeadquarters_IsRejected()
        {
            (GameRoot game, Faction faction, Planet origin, Planet destination, Building hq) =
                CreateGame(isMobile: false);

            Assert.IsFalse(CreateCommands(game).TryRelocate(hq, destination));
            Assert.AreSame(origin, hq.GetParent());
            Assert.AreEqual(origin.InstanceID, faction.HQInstanceID);
        }

        [Test]
        public void TryRelocate_WithAccompanyingUnits_MovesCompleteGroupTogether()
        {
            (GameRoot game, Faction faction, Planet origin, Planet destination, Building hq) =
                CreateGame(isMobile: true);
            Fleet fleet = EntityFactory.CreateFleet("defender", faction.InstanceID);
            game.AttachNode(fleet, origin);
            game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "defender-ship",
                    OwnerInstanceID = faction.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    Hyperdrive = 4,
                },
                fleet
            );
            SpecialForces agent = new SpecialForces
            {
                InstanceID = "agent",
                OwnerInstanceID = faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(agent, origin);

            bool relocated = CreateCommands(game)
                .TryRelocate(hq, destination, new List<ISceneNode> { fleet, agent });

            Assert.IsTrue(relocated);
            Assert.AreSame(destination, hq.GetParent());
            Assert.AreSame(destination, fleet.GetParent());
            Assert.AreSame(destination, agent.GetParent());
            Assert.AreEqual(hq.Movement.MovementGroupID, fleet.Movement.MovementGroupID);
            Assert.AreEqual(hq.Movement.MovementGroupID, agent.Movement.MovementGroupID);
        }

        [Test]
        public void TryRelocate_AccompanyingUnitIsAtAnotherPlanet_LeavesCompleteGroupInPlace()
        {
            (GameRoot game, Faction faction, Planet origin, Planet destination, Building hq) =
                CreateGame(isMobile: true);
            SpecialForces remoteAgent = new SpecialForces
            {
                InstanceID = "remote-agent",
                OwnerInstanceID = faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(remoteAgent, destination);

            bool relocated = CreateCommands(game)
                .TryRelocate(hq, destination, new List<ISceneNode> { remoteAgent });

            Assert.IsFalse(relocated);
            Assert.AreSame(origin, hq.GetParent());
            Assert.IsNull(hq.Movement);
            Assert.AreSame(destination, remoteAgent.GetParent());
            Assert.IsNull(remoteAgent.Movement);
            Assert.IsTrue(origin.IsHeadquarters);
            Assert.AreEqual(origin.InstanceID, faction.HQInstanceID);
        }

        [Test]
        public void TryRelocate_DestinationBecomesNeutral_PreservesOwnershipAndArrivalMarker()
        {
            (GameRoot game, Faction faction, _, Planet destination, Building headquarters) =
                CreateGame(isMobile: true);
            (HeadquartersCommands commands, MovementCommands movement) = CreateSystems(game);
            GameResultBus results = new GameResultBus();
            using HeadquartersObserver observer = new HeadquartersObserver(game);
            observer.Connect(results);

            Assert.IsTrue(commands.TryRelocate(headquarters, destination));
            new PlanetaryControlCommands(
                game,
                new PlanetaryControlQueries(game),
                new FogOfWarQueries(game)
            ).ClearPlanetOwnership(destination);
            TestMovement.AdvanceTo(headquarters.Movement, headquarters.Movement.TransitTicks - 1);

            IReadOnlyList<GameResult> arrival = new MovementTickProcessor(movement).ProcessTick(
                game
            );
            results.Publish(arrival);

            Assert.AreEqual(faction.InstanceID, headquarters.OwnerInstanceID);
            Assert.AreEqual(destination.InstanceID, faction.HQInstanceID);
            Assert.IsTrue(destination.IsHeadquarters);
            Assert.IsFalse(faction.HasLostHeadquarters);
            Assert.IsTrue(new HeadquartersQueries(game).CanMove(headquarters));
            Assert.IsFalse(arrival.OfType<UnitOwnershipChangedResult>().Any());
        }

        /// <summary>
        /// Creates headquarters operations with the game's movement dependencies.
        /// </summary>
        /// <param name="game">The active game graph.</param>
        /// <returns>The headquarters command implementation.</returns>
        private static HeadquartersCommands CreateCommands(GameRoot game)
        {
            return CreateSystems(game).commands;
        }

        /// <summary>
        /// Creates headquarters and movement operations that share the same movement policy.
        /// </summary>
        /// <param name="game">The active game graph.</param>
        /// <returns>The headquarters and movement command implementations.</returns>
        private static (HeadquartersCommands commands, MovementCommands movement) CreateSystems(
            GameRoot game
        )
        {
            MovementQueries movementQueries = new MovementQueries(game);
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                movementQueries
            );
            HeadquartersQueries queries = new HeadquartersQueries(game);
            movementQueries.SetCompletedBuildingMovementPolicy(queries.CanMove);
            return (new HeadquartersCommands(game, movement, queries), movement);
        }

        /// <summary>
        /// Creates a faction with headquarters and two registered planets.
        /// </summary>
        /// <param name="isMobile">Whether the headquarters may relocate.</param>
        /// <returns>The game, faction, origin, destination and headquarters building.</returns>
        private static (GameRoot, Faction, Planet, Planet, Building) CreateGame(bool isMobile)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new Faction
            {
                InstanceID = "alliance",
                HQInstanceID = "origin",
                Settings = new FactionSettings
                {
                    Headquarters = new HeadquartersSettings
                    {
                        FacilityTypeID = "BDHQ01",
                        IsMobile = isMobile,
                    },
                },
            };
            game.GetFactions().Add(faction);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector" };
            game.AttachNode(planetSector, game.GetGalaxyMap());
            Planet origin = new Planet
            {
                InstanceID = "origin",
                OwnerInstanceID = faction.InstanceID,
                IsColonized = true,
                IsHeadquarters = true,
                EnergyCapacity = 1,
            };
            Planet destination = new Planet
            {
                InstanceID = "destination",
                OwnerInstanceID = faction.InstanceID,
                IsColonized = true,
                EnergyCapacity = 2,
                PositionX = 100,
            };
            game.AttachNode(origin, planetSector);
            game.AttachNode(destination, planetSector);

            Building headquarters = new Building
            {
                InstanceID = "headquarters",
                TypeID = "BDHQ01",
                OwnerInstanceID = faction.InstanceID,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(headquarters, origin);
            faction.HeadquartersUnitInstanceID = headquarters.InstanceID;
            return (game, faction, origin, destination, headquarters);
        }
    }
}
