using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class ManufacturingCommandsTests
    {
        private GameRoot _game;
        private ManufacturingCommands _manager;
        private MovementCommands _movement;
        private Faction _empire;
        private Planet _coruscant;
        private Building _shipyard;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            // Create game with galaxy
            GameConfig config = TestConfig.Create();
            _game = TestGame.Create(config);
            _game.Summary.Difficulty = GameDifficulty.Medium;
            GalaxyMap galaxy = _game.Galaxy;

            // Create faction
            _empire = new Faction { InstanceID = "EMPIRE" };
            _empire.RefinedMaterialStockpile = 1000;
            _game.GetFactions().Add(_empire);

            // Create planet sector
            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "SECTOR1",
                PositionX = 0,
                PositionY = 0,
            };
            _game.AttachNode(planetSector, galaxy);

            // Create planet with resources
            _coruscant = new Planet
            {
                InstanceID = "CORUSCANT",
                OwnerInstanceID = "EMPIRE",
                PositionX = 0,
                PositionY = 0,
                NumRawResourceNodes = 100,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            _game.AttachNode(_coruscant, planetSector);

            // Create construction yard for production
            _shipyard = new Building
            {
                InstanceID = "SHIPYARD1",
                OwnerInstanceID = "EMPIRE",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(_shipyard, _coruscant);

            _game.AttachNode(
                new Building
                {
                    InstanceID = "RESOURCE_MINE",
                    OwnerInstanceID = "EMPIRE",
                    BuildingType = BuildingType.Mine,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _coruscant
            );
            _game.AttachNode(
                new Building
                {
                    InstanceID = "RESOURCE_REFINERY",
                    OwnerInstanceID = "EMPIRE",
                    BuildingType = BuildingType.Refinery,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _coruscant
            );

            _movement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            _manager = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Enqueue_DestroyedProducerOrDestination_DoesNotAttachOrQueue(
            bool destroyProducer
        )
        {
            Planet destination = CreateOrderTestPlanet(_game, "destination", "EMPIRE");
            Building item = CreateOrderTestBuildingTemplate("mine");
            item.OwnerInstanceID = "EMPIRE";
            if (destroyProducer)
                _coruscant.IsDestroyed = true;
            else
                destination.IsDestroyed = true;

            Assert.IsFalse(_manager.Enqueue(_coruscant, item, destination));
            Assert.IsNull(item.GetParent());
            Assert.IsEmpty(_coruscant.GetManufacturingQueue());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RetargetManufacturingDestination_QueuedRegiment_RejectsMovingCarrierAndFleet(
            bool direct
        )
        {
            Fleet fleet = new() { InstanceID = "fleet", OwnerInstanceID = "EMPIRE" };
            CapitalShip ship = new()
            {
                InstanceID = "ship",
                OwnerInstanceID = "EMPIRE",
                RegimentCapacity = 3,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(fleet, _coruscant);
            _game.AttachNode(ship, fleet);
            fleet.Movement = new MovementState();
            Regiment troop = new()
            {
                InstanceID = "troop",
                OwnerInstanceID = "EMPIRE",
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _game.AttachNode(troop, _coruscant);
            _coruscant.AddToManufacturingQueue(troop);
            Assert.IsFalse(
                _manager.RetargetManufacturingDestination(
                    _coruscant,
                    ManufacturingType.Troop,
                    direct ? ship : fleet,
                    "EMPIRE"
                ),
                "accepted in transit"
            );
        }

        [Test]
        public void RetargetManufacturingDestination_QueuedShip_RejectsMovingFleet()
        {
            Fleet fleet = new() { InstanceID = "fleet", OwnerInstanceID = "EMPIRE" };
            Fleet source = new() { InstanceID = "source", OwnerInstanceID = "EMPIRE" };
            CapitalShip ship = new()
            {
                InstanceID = "ship",
                OwnerInstanceID = "EMPIRE",
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _game.AttachNode(fleet, _coruscant);
            _game.AttachNode(source, _coruscant);
            _game.AttachNode(ship, source);
            _coruscant.AddToManufacturingQueue(ship);
            fleet.Movement = new MovementState();
            Assert.IsFalse(
                _manager.RetargetManufacturingDestination(
                    _coruscant,
                    ManufacturingType.Ship,
                    fleet,
                    "EMPIRE"
                ),
                "capital accepted in transit"
            );
        }

        [Test]
        public void RetargetManufacturingDestinations_CapitalShipAndIdleTraining_AllowsForeignPlanet()
        {
            _game.GetFactions().Add(new Faction { InstanceID = "OTHER" });
            Planet target = CreateOrderTestPlanet(_game, "other", "OTHER");
            Fleet fleet = new() { InstanceID = "fleet", OwnerInstanceID = "EMPIRE" };
            CapitalShip ship = new()
            {
                InstanceID = "ship",
                OwnerInstanceID = "EMPIRE",
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _game.AttachNode(fleet, _coruscant);
            _game.AttachNode(ship, fleet);
            _coruscant.AddToManufacturingQueue(ship);
            Assert.IsTrue(
                _manager.RetargetManufacturingDestinations(
                    _coruscant,
                    new[] { ManufacturingType.Ship, ManufacturingType.Troop },
                    target,
                    "EMPIRE"
                )
            );
            Assert.AreEqual(
                target.InstanceID,
                _coruscant.GetManufacturingDestinationID(ManufacturingType.Troop)
            );
        }

        [Test]
        public void QueueOrReplaceProduction_DestroyedDestinationSnapshot_DoesNotDeploy()
        {
            Planet destination = CreateOrderTestPlanet(_game, "destination", "EMPIRE");
            Planet snapshot = (Planet)destination.CreateCopy();
            destination.IsDestroyed = true;
            Building template = CreateOrderTestBuildingTemplate("mine");

            Assert.IsFalse(
                _manager.QueueOrReplaceProduction(_coruscant, template, snapshot, 1, "EMPIRE")
            );
            Assert.IsEmpty(_coruscant.GetManufacturingQueue());
            Assert.IsEmpty(destination.GetChildren<Building>());
        }

        [TestCase(2)]
        [TestCase(3)]
        public void SetManufacturingOrder_DestroyedExistingDestination_RejectsUnchangedOrReducedQuantity(
            int count
        )
        {
            Planet destination = CreateOrderTestPlanet(_game, "destination", "EMPIRE");
            Building template = CreateOrderTestBuildingTemplate("mine");
            Assert.IsTrue(
                _manager.QueueOrReplaceProduction(_coruscant, template, destination, 3, "EMPIRE")
            );
            destination.IsDestroyed = true;

            Assert.IsFalse(
                _manager.SetManufacturingOrder(_coruscant, template, destination, count, "EMPIRE")
            );
            Assert.AreEqual(
                3,
                _coruscant.GetManufacturingQueue()[ManufacturingType.Building].Count
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void StartBuildingUpgrade_DestroyedProducerOrDestination_PreservesExistingFacility(
            bool destroyProducer
        )
        {
            Planet destination = CreateOrderTestPlanet(_game, "destination", "EMPIRE");
            Building replacement = new Building
            {
                InstanceID = "existing",
                TypeID = "old-mine",
                OwnerInstanceID = "EMPIRE",
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Building template = CreateOrderTestBuildingTemplate("new-mine");
            replacement.Upgrades.Add(template.TypeID);
            _game.AttachNode(replacement, destination);
            if (destroyProducer)
                _coruscant.IsDestroyed = true;
            else
                destination.IsDestroyed = true;

            Assert.IsFalse(
                _manager.StartBuildingUpgrade(
                    _coruscant,
                    template,
                    destination,
                    replacement,
                    "EMPIRE",
                    100,
                    0,
                    out _,
                    out _
                )
            );
            Assert.AreSame(destination, replacement.GetParent());
            Assert.IsEmpty(_coruscant.GetManufacturingQueue());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RetargetManufacturingDestinations_RejectedThenAccepted_CreatesOnlyOneFleet(
            bool keepSource
        )
        {
            Planet target = CreateOrderTestPlanet(_game, "target", "EMPIRE");
            Fleet source = new() { InstanceID = "source", OwnerInstanceID = "EMPIRE" };
            _game.AttachNode(source, _coruscant);
            _coruscant.SetManufacturingDestinationID(ManufacturingType.Troop, source.InstanceID);
            if (keepSource)
                _game.AttachNode(
                    new CapitalShip
                    {
                        InstanceID = "anchor",
                        OwnerInstanceID = "EMPIRE",
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    source
                );
            CapitalShip ship = new() { InstanceID = "ship", OwnerInstanceID = "EMPIRE" };
            Building mine = CreateOrderTestBuildingTemplate("mine");
            mine.OwnerInstanceID = "EMPIRE";
            mine.InstanceID = "order";
            mine.ManufacturingStatus = ManufacturingStatus.Building;
            _game.AttachNode(ship, source);
            _game.AttachNode(mine, _coruscant);
            _coruscant.AddToManufacturingQueue(ship);
            _coruscant.AddToManufacturingQueue(mine);
            ManufacturingType[] lanes = { ManufacturingType.Ship, ManufacturingType.Building };
            target.EnergyCapacity = 0;
            Assert.IsFalse(
                _manager.RetargetManufacturingDestinations(_coruscant, lanes, target, "EMPIRE")
            );
            Assert.IsEmpty(target.GetChildren<Fleet>());
            Assert.AreSame(source, ship.GetParent());

            target.EnergyCapacity = 10;
            Assert.IsTrue(
                _manager.RetargetManufacturingDestinations(_coruscant, lanes, target, "EMPIRE")
            );
            Fleet created = target.GetChildren<Fleet>().Single();
            Assert.AreEqual("Fleet 1", created.GetDisplayName());
            Assert.AreEqual(
                keepSource ? source.InstanceID : null,
                _coruscant.GetManufacturingDestinationID(ManufacturingType.Troop)
            );
            Assert.AreSame(created, ship.GetParent());
            Assert.AreSame(target, mine.GetParent());
            Assert.AreSame(
                keepSource ? source : null,
                _game.GetSceneNodeByInstanceID<Fleet>("source")
            );
        }

        [Test]
        public void ProcessTick_IdleDestination_ResetsOnlyAfterLastProduct()
        {
            Planet target = CreateOrderTestPlanet(_game, "target", "EMPIRE");
            ManufacturingType lane = ManufacturingType.Building;
            Assert.IsTrue(
                _manager.RetargetManufacturingDestination(_coruscant, lane, target, "EMPIRE")
            );
            var processor = CreateTickProcessor(_manager);
            processor.ProcessTick(_game);
            Assert.AreEqual(target.InstanceID, _coruscant.GetManufacturingDestinationID(lane));

            Building first = CreateOrderTestBuildingTemplate("first");
            Building last = CreateOrderTestBuildingTemplate("last");
            foreach (Building product in new[] { first, last })
            {
                product.OwnerInstanceID = "EMPIRE";
                Assert.IsTrue(_manager.Enqueue(_coruscant, product, target));
            }
            first.ManufacturingProgress = first.ConstructionCost;
            processor.ProcessTick(_game);
            Assert.AreEqual(1, _coruscant.GetManufacturingQueue()[lane].Count);
            Assert.AreEqual(target.InstanceID, _coruscant.GetManufacturingDestinationID(lane));
            last.ManufacturingProgress = last.ConstructionCost;
            processor.ProcessTick(_game);
            Assert.IsEmpty(_coruscant.GetManufacturingQueue()[lane]);
            Assert.IsNull(_coruscant.GetManufacturingDestinationID(lane));
        }

        [Test]
        public void RetargetManufacturingDestinations_FullPlanetAlreadyHostsMine_OnlyMovesIncomingProducts()
        {
            Planet target = CreateOrderTestPlanet(_game, "target", "EMPIRE");
            target.EnergyCapacity = 1;
            Building mine = CreateOrderTestBuildingTemplate("mine");
            mine.OwnerInstanceID = "EMPIRE";
            Assert.IsTrue(_manager.Enqueue(_coruscant, mine, target));
            Assert.AreEqual(0, target.GetAvailableEnergy());
            Regiment troop = new() { InstanceID = "troop", OwnerInstanceID = "EMPIRE" };
            _game.AttachNode(troop, _coruscant);
            _coruscant.AddToManufacturingQueue(troop);
            ManufacturingType[] lanes = { ManufacturingType.Building, ManufacturingType.Troop };
            Assert.IsTrue(
                _manager.RetargetManufacturingDestinations(_coruscant, lanes, target, "EMPIRE")
            );
            Assert.AreSame(target, troop.GetParent());
            Assert.AreSame(target, mine.GetParent());
            Assert.AreEqual(1, target.GetEnergyUsed());
        }

        [Test]
        public void RetargetManufacturingDestinations_SeparateOrigins_ValidatesWholeGroup()
        {
            Planet former = CreateOrderTestPlanet(_game, "former", "EMPIRE");
            Planet target = CreateOrderTestPlanet(_game, "target", "EMPIRE");
            Regiment troop = new()
            {
                InstanceID = "troop",
                OwnerInstanceID = "EMPIRE",
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 4,
            };
            Building mine = CreateOrderTestBuildingTemplate("mine");
            mine.OwnerInstanceID = "EMPIRE";
            mine.InstanceID = "order";
            mine.ManufacturingStatus = ManufacturingStatus.Building;
            _game.AttachNode(troop, former);
            _game.AttachNode(mine, _coruscant);
            _coruscant.AddToManufacturingQueue(troop);
            _coruscant.AddToManufacturingQueue(mine);
            ManufacturingType[] lanes = { ManufacturingType.Troop, ManufacturingType.Building };
            target.EnergyCapacity = 0;
            Assert.IsFalse(
                _manager.RetargetManufacturingDestinations(_coruscant, lanes, target, "EMPIRE")
            );
            Assert.AreSame(former, troop.GetParent());
            Assert.AreSame(_coruscant, mine.GetParent());
            Assert.IsNull(_coruscant.GetManufacturingDestinationID(ManufacturingType.Troop));

            target.EnergyCapacity = 10;
            Assert.IsTrue(
                _manager.RetargetManufacturingDestinations(_coruscant, lanes, target, "EMPIRE")
            );
            Assert.AreSame(target, troop.GetParent());
            Assert.AreSame(target, mine.GetParent());
            Assert.AreEqual(4, troop.ManufacturingProgress);
        }

        [Test]
        public void RetargetManufacturingDestination_IdleLane_RejectsIncompleteAndTravellingTargets()
        {
            Fleet fleet = new() { InstanceID = "fleet", OwnerInstanceID = "EMPIRE" };
            CapitalShip ship = new() { InstanceID = "ship", OwnerInstanceID = "EMPIRE" };
            _game.AttachNode(fleet, _coruscant);
            _game.AttachNode(ship, fleet);
            Assert.IsFalse(
                _manager.RetargetManufacturingDestination(
                    _coruscant,
                    ManufacturingType.Troop,
                    ship,
                    "EMPIRE"
                )
            );
            ship.ManufacturingStatus = ManufacturingStatus.Complete;
            fleet.Movement = new MovementState();
            Assert.IsFalse(
                _manager.RetargetManufacturingDestination(
                    _coruscant,
                    ManufacturingType.Ship,
                    fleet,
                    "EMPIRE"
                )
            );
            Assert.IsFalse(
                _manager.RetargetManufacturingDestination(
                    _coruscant,
                    ManufacturingType.Troop,
                    ship,
                    "EMPIRE"
                )
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RetargetManufacturingDestination_DestroyedPlanet_RejectsEvenEmptyOrders(
            bool destroyProducer
        )
        {
            Planet destination = CreateOrderTestPlanet(_game, "destination", "EMPIRE");
            if (destroyProducer)
                _coruscant.IsDestroyed = true;
            else
                destination.IsDestroyed = true;

            Assert.IsFalse(
                _manager.RetargetManufacturingDestination(
                    _coruscant,
                    ManufacturingType.Building,
                    destination,
                    "EMPIRE"
                )
            );
        }

        [Test]
        public void ToggleManufacturingReservation_DestroyedPlanet_RejectsReservation()
        {
            _coruscant.IsDestroyed = true;

            Assert.IsFalse(
                _manager.ToggleManufacturingReservation(
                    _coruscant,
                    ManufacturingType.Building,
                    "EMPIRE"
                )
            );
            Assert.IsFalse(_coruscant.IsManufacturingReserved(ManufacturingType.Building));
        }

        [Test]
        public void ProcessTick_DestroyedProducerWithRetainedOrders_CancelsWithoutProgress()
        {
            Building item = CreateOrderTestBuildingTemplate("mine");
            item.OwnerInstanceID = "EMPIRE";
            Assert.IsTrue(_manager.Enqueue(_coruscant, item, _coruscant));
            _coruscant.IsDestroyed = true;

            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.Zero(item.ManufacturingProgress);
            Assert.IsNull(item.GetParent());
            Assert.IsEmpty(_coruscant.GetManufacturingQueue());
            Assert.IsEmpty(results.OfType<ManufacturingPointsCompletedResult>());
        }

        [TestCase(typeof(Building))]
        [TestCase(typeof(Starfighter))]
        public void ProcessTick_DestroyedRemoteDestination_CancelsSurfaceOrder(Type unitType)
        {
            Planet destination = CreateOrderTestPlanet(_game, "destination", "EMPIRE");
            IManufacturable item = (IManufacturable)Activator.CreateInstance(unitType);
            item.SetOwnerInstanceID("EMPIRE");
            item.ConstructionCost = 10;
            AddProductionFacility("extra-shipyard", ManufacturingType.Ship);
            Assert.IsTrue(_manager.Enqueue(_coruscant, item, destination));
            destination.IsDestroyed = true;

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.Zero(item.ManufacturingProgress);
            Assert.IsNull(item.GetParent());
            Assert.IsEmpty(_coruscant.GetManufacturingQueue());
        }

        [Test]
        public void ProcessTick_QueuedThenCancelled_ReturnsDeferredCreationResultsOnce()
        {
            Building item = CreateOrderTestBuildingTemplate("mine");
            item.OwnerInstanceID = "EMPIRE";
            _game.CurrentTick = 42;
            Assert.IsTrue(_manager.Enqueue(_coruscant, item, _coruscant));
            Assert.IsTrue(_manager.CancelManufacturing(item, "EMPIRE"));
            _game.CurrentTick = 43;

            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            CollectionAssert.AreEqual(
                new[] { typeof(ManufacturingDeployedResult), typeof(GameObjectCreatedResult) },
                results.Select(result => result.GetType())
            );
            Assert.IsTrue(results.All(result => result.Tick == 42));
            Assert.IsEmpty(CreateTickProcessor(_manager).ProcessTick(_game));
        }

        [Test]
        public void Constructor_WithNullGame_ThrowsArgumentNullException()
        {
            GameRoot dependencyGame = TestGame.Create(TestConfig.Create());

            ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
                new ManufacturingCommands(null, new FleetCommands(dependencyGame), null)
            );

            Assert.AreEqual("game", exception.ParamName);
        }

        [Test]
        public void Constructor_WithNullFleetSystem_ThrowsArgumentNullException()
        {
            ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
                new ManufacturingCommands(_game, null, new ManufacturingQueries(_game))
            );

            Assert.AreEqual("fleetSystem", exception.ParamName);
        }

        [Test]
        public void Constructor_NullQueries_ThrowsArgumentNullException()
        {
            ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
                new ManufacturingCommands(_game, new FleetCommands(_game), null)
            );

            Assert.AreEqual("queries", exception.ParamName);
        }

        [Test]
        public void ProcessTick_EmptyGame_ReturnsNoResults()
        {
            GameConfig config = TestConfig.Create();
            GameRoot emptyGame = TestGame.Create(config);
            ManufacturingCommands emptyManager = new ManufacturingCommands(
                emptyGame,
                new FleetCommands(emptyGame),
                new ManufacturingQueries(emptyGame),
                new MovementCommands(
                    emptyGame,
                    new FogOfWarCommands(emptyGame),
                    new FleetCommands(emptyGame),
                    new FogOfWarQueries(emptyGame),
                    new MovementQueries(emptyGame)
                )
            );

            IReadOnlyList<GameResult> results = CreateTickProcessor(emptyManager)
                .ProcessTick(emptyGame);

            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_SingleItem_AdvancesProgress()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.Greater(mine.ManufacturingProgress, 0);
            Assert.AreEqual(ManufacturingStatus.Building, mine.ManufacturingStatus);
            ManufacturingPointsCompletedResult progress = results
                .OfType<ManufacturingPointsCompletedResult>()
                .FirstOrDefault();
            Assert.IsNotNull(progress);
            Assert.AreEqual(_empire, progress.Faction);
            Assert.Greater(progress.Points, 0);
            Assert.AreEqual(_coruscant, progress.Context);
        }

        [Test]
        public void ProcessTick_BuildingComplete_RemovesFromQueue()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1, // Minimal cost to ensure completion in one tick
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                _coruscant.GetManufacturingQueue();
            Assert.AreEqual(0, queue[ManufacturingType.Building].Count);
            Assert.AreEqual(ManufacturingStatus.Complete, mine.ManufacturingStatus);
            Assert.AreEqual(0, mine.ManufacturingQueueSequence);
            ManufacturingDeployedResult deployed = results
                .OfType<ManufacturingDeployedResult>()
                .FirstOrDefault();
            Assert.IsNotNull(deployed);
            Assert.AreEqual(mine, deployed.DeployedObject);
            GameObjectCreatedResult created = results
                .OfType<GameObjectCreatedResult>()
                .FirstOrDefault();
            Assert.IsNotNull(created);
            Assert.AreEqual(mine, created.GameObject);
        }

        [Test]
        public void ProcessTick_BuildingComplete_DoesNotChangePopularSupport()
        {
            _coruscant.SetPopularSupport(_empire.InstanceID, 47);
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = _empire.InstanceID,
                ConstructionCost = 1,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(47, _coruscant.GetPopularSupport(_empire.InstanceID));
        }

        [Test]
        public void ProcessTick_BuildingComplete_SetsStatusComplete()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            Assert.AreEqual(ManufacturingStatus.Building, mine.ManufacturingStatus);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Complete, mine.ManufacturingStatus);
        }

        [Test]
        public void ProcessTick_BuildingComplete_RemainsAttachedToParent()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            CreateTickProcessor(_manager).ProcessTick(_game);

            // Building should still be attached to planet after completion
            Assert.AreEqual(_coruscant, mine.GetParent());
            Assert.IsTrue(_coruscant.GetAllBuildings().Contains(mine));
        }

        [Test]
        public void ProcessTick_OverflowProgress_CarriesToNextItem()
        {
            _shipyard.ProcessRate = 1;

            Building _shipyard2 = new Building
            {
                InstanceID = "SHIPYARD2",
                OwnerInstanceID = "EMPIRE",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(_shipyard2, _coruscant);

            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 10,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine1, _coruscant);
            _manager.Enqueue(_coruscant, mine2, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Complete, mine1.ManufacturingStatus);
            Assert.AreEqual(1, mine2.ManufacturingProgress);
            Assert.AreEqual(ManufacturingStatus.Building, mine2.ManufacturingStatus);
        }

        [Test]
        public void ProcessTick_ExactCompletion_DoesNotAdvanceNextItem()
        {
            // Test exact boundary: progress == required, should not over-advance
            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine1, _coruscant);
            _manager.Enqueue(_coruscant, mine2, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);

            // mine1 completes exactly (1 == 1)
            Assert.AreEqual(ManufacturingStatus.Complete, mine1.ManufacturingStatus);
            Assert.AreEqual(1, mine1.ManufacturingProgress);

            // mine2 should have NO progress yet
            Assert.AreEqual(0, mine2.ManufacturingProgress);
            Assert.AreEqual(ManufacturingStatus.Building, mine2.ManufacturingStatus);

            // Next tick advances mine2
            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.Greater(mine2.ManufacturingProgress, 0);
        }

        [Test]
        public void ProcessTick_OverflowProgress_StartsNextItem()
        {
            // Create two buildings with minimal cost
            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine1, _coruscant);
            _manager.Enqueue(_coruscant, mine2, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                _coruscant.GetManufacturingQueue();
            Assert.AreEqual(ManufacturingStatus.Complete, mine1.ManufacturingStatus);
            Assert.AreEqual(ManufacturingStatus.Building, mine2.ManufacturingStatus);
            Assert.AreEqual(1, queue[ManufacturingType.Building].Count); // Only mine2 remains
        }

        [Test]
        public void ProcessTick_MultipleCompletions_SameTick()
        {
            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            Building mine3 = new Building
            {
                InstanceID = "MINE3",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine1, _coruscant);
            _manager.Enqueue(_coruscant, mine2, _coruscant);
            _manager.Enqueue(_coruscant, mine3, _coruscant);

            // Tick 1: mine1 completes
            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(ManufacturingStatus.Complete, mine1.ManufacturingStatus);
            Assert.AreEqual(
                2,
                _coruscant.GetManufacturingQueue()[ManufacturingType.Building].Count
            );

            // Tick 2: mine2 completes
            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(ManufacturingStatus.Complete, mine2.ManufacturingStatus);
            Assert.AreEqual(
                1,
                _coruscant.GetManufacturingQueue()[ManufacturingType.Building].Count
            );

            // Tick 3: mine3 completes
            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(ManufacturingStatus.Complete, mine3.ManufacturingStatus);
            Assert.AreEqual(
                0,
                _coruscant.GetManufacturingQueue()[ManufacturingType.Building].Count
            );
        }

        [Test]
        public void ProcessTick_QueueMutation_DoesNotSkipItems()
        {
            // Test that removing items during iteration doesn't skip subsequent items
            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            Building mine3 = new Building
            {
                InstanceID = "MINE3",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine1, _coruscant);
            _manager.Enqueue(_coruscant, mine2, _coruscant);
            _manager.Enqueue(_coruscant, mine3, _coruscant);

            // Tick 1: mine1 completes and is removed - mine2 should still process next tick
            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(ManufacturingStatus.Complete, mine1.ManufacturingStatus);

            // Tick 2: mine2 should be active (not skipped)
            List<IManufacturable> queueBefore = _coruscant.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            Assert.AreEqual(mine2, queueBefore[0]); // mine2 is now first

            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(ManufacturingStatus.Complete, mine2.ManufacturingStatus);

            // Tick 3: mine3 should complete
            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(ManufacturingStatus.Complete, mine3.ManufacturingStatus);
        }

        [Test]
        public void ProcessTick_ProductionBuildingRemoved_CancelsQueuedWork()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);

            // First tick advances progress
            CreateTickProcessor(_manager).ProcessTick(_game);
            int progressAfterTick1 = mine.ManufacturingProgress;
            Assert.Greater(progressAfterTick1, 0);

            // Remove production building
            _game.DetachNode(_shipyard);

            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsFalse(
                _coruscant.GetManufacturingQueue().ContainsKey(ManufacturingType.Building)
            );
            Assert.IsNull(mine.GetParent());
            Assert.AreEqual(1, results.OfType<ManufacturingIdleResult>().Count());
        }

        [Test]
        public void ProcessTick_MultipleProductionSources_StackCorrectly()
        {
            _shipyard.ProcessRate = 4;

            // Add second construction facility
            Building _shipyard2 = new Building
            {
                InstanceID = "SHIPYARD2",
                OwnerInstanceID = "EMPIRE",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 4,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(_shipyard2, _coruscant);

            Assert.AreEqual(2, _coruscant.GetProductionFacilityCount(ManufacturingType.Building));

            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(0, mine.ManufacturingProgress);

            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(0, mine.ManufacturingProgress);

            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(0, mine.ManufacturingProgress);

            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.IsFalse(_shipyard.ProductionPointReady);
            Assert.IsFalse(_shipyard2.ProductionPointReady);
            Assert.AreEqual(2, mine.ManufacturingProgress);

            double productionRate = _coruscant.GetProductionRate(ManufacturingType.Building);
            Assert.AreEqual(0.5, productionRate);
        }

        [Test]
        public void ProcessTick_FasterProductionSource_CompletesCycleFirst()
        {
            _shipyard.ProcessRate = 4;

            Building fasterFacility = new Building
            {
                InstanceID = "SHIPYARD2",
                OwnerInstanceID = "EMPIRE",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(fasterFacility, _coruscant);

            Assert.AreEqual(2, _coruscant.GetProductionFacilityCount(ManufacturingType.Building));

            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(0, mine.ManufacturingProgress);

            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(1, mine.ManufacturingProgress);

            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.AreEqual(1, mine.ManufacturingProgress);

            CreateTickProcessor(_manager).ProcessTick(_game);
            Assert.IsFalse(_shipyard.ProductionPointReady);
            Assert.IsFalse(fasterFacility.ProductionPointReady);
            Assert.AreEqual(3, mine.ManufacturingProgress);
        }

        [Test]
        public void ProcessTick_AIDifficultyBelowNormal_SlowsManufacturing()
        {
            ConfigureManufacturingSpeed(50);
            Building mine = CreateManufacturingSpeedTestItem();
            _manager.Enqueue(_coruscant, mine, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(0, mine.ManufacturingProgress);
            Assert.AreEqual(0.5, _shipyard.ProductionCycleProgress, 0.0001);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(1, mine.ManufacturingProgress);
            Assert.AreEqual(0, _shipyard.ProductionCycleProgress, 0.0001);
        }

        [Test]
        public void ProcessTick_AIDifficultyAboveNormal_AppliesExcessManufacturingProgress()
        {
            ConfigureManufacturingSpeed(150);
            Building mine = CreateManufacturingSpeedTestItem();
            _manager.Enqueue(_coruscant, mine, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(1, mine.ManufacturingProgress);
            Assert.AreEqual(0.5, _shipyard.ProductionCycleProgress, 0.0001);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(3, mine.ManufacturingProgress);
            Assert.AreEqual(0, _shipyard.ProductionCycleProgress, 0.0001);
        }

        [Test]
        public void ProcessTick_MaximumManufacturingSpeed_StopsAfterQueuedWorkCompletes()
        {
            ConfigureManufacturingSpeed(int.MaxValue);
            Building mine = CreateManufacturingSpeedTestItem();
            _manager.Enqueue(_coruscant, mine, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Complete, mine.ManufacturingStatus);
            Assert.AreEqual(mine.ConstructionCost, mine.ManufacturingProgress);
        }

        [Test]
        public void ProcessTick_WithNoRefinedMaterials_ContinuesProduction()
        {
            _empire.RefinedMaterialStockpile = 0;
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 2,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(1, mine.ManufacturingProgress);
            Assert.IsFalse(_shipyard.ProductionPointReady);
            Assert.IsFalse(_shipyard.ProductionInputReserved);
            CollectionAssert.IsEmpty(_empire.PendingRefinedMaterialFacilityIDs);
        }

        [Test]
        public void ProcessTick_AtFormerAIRefinedMaterialReserve_ContinuesProduction()
        {
            Building defense = new Building
            {
                InstanceID = "DEFENSE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 2,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Defense,
            };
            int reserve =
                ResourceProductionQueries.GetRefinedMaterialSupply(_game, _empire)
                * _game.Config.AI.Selection.RefinedMaterialReservePercent
                / 100;
            _empire.RefinedMaterialStockpile = reserve;
            _manager.Enqueue(_coruscant, defense, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(1, defense.ManufacturingProgress);
            Assert.AreEqual(reserve, _empire.RefinedMaterialStockpile);
            Assert.IsFalse(_shipyard.ProductionInputReserved);
            CollectionAssert.IsEmpty(_empire.PendingRefinedMaterialFacilityIDs);
        }

        [Test]
        public void ProcessTick_AtPlayerRefinedMaterialReserve_ContinuesProduction()
        {
            _game
                .GetPlayers()
                .Add(
                    new Player
                    {
                        PlayerID = "PLAYER1",
                        FactionID = _empire.InstanceID,
                        ControllerType = PlayerControllerType.Human,
                    }
                );
            Building defense = new Building
            {
                InstanceID = "DEFENSE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 2,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Defense,
            };
            int reserve =
                ResourceProductionQueries.GetRefinedMaterialSupply(_game, _empire)
                * _game.Config.AI.Selection.RefinedMaterialReservePercent
                / 100;
            _empire.RefinedMaterialStockpile = reserve;
            _manager.Enqueue(_coruscant, defense, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(1, defense.ManufacturingProgress);
            Assert.AreEqual(reserve, _empire.RefinedMaterialStockpile);
        }

        [Test]
        public void ProcessTick_AvailableRefinedMaterial_IsNotConsumedByManufacturing()
        {
            _empire.RefinedMaterialStockpile = 1;
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 2,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.AreEqual(1, mine.ManufacturingProgress);
            Assert.AreEqual(1, _empire.RefinedMaterialStockpile);
            Assert.IsFalse(_shipyard.ProductionPointReady);
            Assert.IsFalse(_shipyard.ProductionInputReserved);
            CollectionAssert.IsEmpty(_empire.PendingRefinedMaterialFacilityIDs);
        }

        [Test]
        public void ProcessTick_BuildingComplete_NoDuplicateNodes()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            CreateTickProcessor(_manager).ProcessTick(_game);

            // Verify only one instance in scene graph
            List<Building> allBuildings = _game.GetSceneNodesByType<Building>();
            List<Building> matchingBuildings = allBuildings
                .Where(b => b.InstanceID == "MINE1")
                .ToList();
            Assert.AreEqual(1, matchingBuildings.Count);

            // Verify only one instance in planet's building list
            List<Building> planetBuildings = _coruscant
                .GetAllBuildings()
                .Where(b => b.InstanceID == "MINE1")
                .ToList();
            Assert.AreEqual(1, planetBuildings.Count);
        }

        [Test]
        public void ProcessTick_BuildingComplete_BidirectionalRelationshipValid()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            CreateTickProcessor(_manager).ProcessTick(_game);

            // Verify bidirectional relationship
            Assert.AreEqual(_coruscant, mine.GetParent()); // child -> parent
            Assert.IsTrue(_coruscant.GetAllBuildings().Contains(mine)); // parent -> child
        }

        [Test]
        public void ProcessTick_OwnerChangeMidBuild_RetainsOriginalOwner()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100, // Takes multiple ticks
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            CreateTickProcessor(_manager).ProcessTick(_game);

            // Planet captured mid-construction
            _game.GetFactions().Add(new Faction { InstanceID = "REBELLION" });
            _coruscant.OwnerInstanceID = "REBELLION";

            CreateTickProcessor(_manager).ProcessTick(_game);

            // Building should still belong to original producer (EMPIRE)
            Assert.AreEqual("EMPIRE", mine.OwnerInstanceID);
            Assert.AreEqual("EMPIRE", mine.ProducerOwnerID);
        }

        [Test]
        public void ProcessTick_ZeroProductionRate_NoProgress()
        {
            // Remove the _shipyard to have zero production
            _game.DetachNode(_shipyard);

            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            int initialProgress = mine.ManufacturingProgress;

            CreateTickProcessor(_manager).ProcessTick(_game);

            // No production facilities = no progress
            Assert.AreEqual(initialProgress, mine.ManufacturingProgress);
        }

        [Test]
        public void ProcessTick_CapitalShipBuilding_RemainsInFleetWithProgress()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(fleet, planet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(anchor, fleet);

            CapitalShip ship = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, ship, fleet);
            CreateTickProcessor(mfg).ProcessTick(_game);
            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Building, ship.ManufacturingStatus);
            Assert.Greater(ship.ManufacturingProgress, 0, "Progress should advance.");
            Assert.IsTrue(
                ship.GetParent() is Fleet,
                "Ship should be in a fleet during production."
            );
            Assert.AreEqual(planet, fleet.GetParent(), "Fleet should be at production planet.");
        }

        [Test]
        public void ProcessTick_CapitalShip_UsesEveryReadyFacilityWithoutConsumingMaterial()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            Faction faction = new Faction { InstanceID = "empire", RefinedMaterialStockpile = 2 };
            game.GetFactions().Add(faction);
            Planet planet = BuildShipyardPlanet(game, "p1", faction.InstanceID);
            faction.RefinedMaterialStockpile = 2;
            Building secondShipyard = new Building
            {
                InstanceID = "p1_second_shipyard",
                OwnerInstanceID = faction.InstanceID,
                BuildingType = BuildingType.Shipyard,
                ProductionType = ManufacturingType.Ship,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(secondShipyard, planet);
            Fleet fleet = EntityFactory.CreateFleet("f1", faction.InstanceID);
            game.AttachNode(fleet, planet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "anchor",
                OwnerInstanceID = faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(anchor, fleet);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = faction.InstanceID,
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };
            FleetCommands fleetSystem = new FleetCommands(game);
            ManufacturingCommands manufacturing = new ManufacturingCommands(
                game,
                fleetSystem,
                new ManufacturingQueries(game),
                new MovementCommands(
                    game,
                    new FogOfWarCommands(game),
                    fleetSystem,
                    new FogOfWarQueries(game),
                    new MovementQueries(game)
                )
            );
            manufacturing.Enqueue(planet, ship, fleet);

            CreateTickProcessor(manufacturing).ProcessTick(game);

            Assert.AreEqual(2, faction.RefinedMaterialStockpile);
            Assert.AreEqual(2, ship.ManufacturingProgress);
            CollectionAssert.IsEmpty(faction.PendingRefinedMaterialFacilityIDs);
        }

        [Test]
        public void ProcessTick_CapitalShipComplete_RemovedFromQueue()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(fleet, planet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(anchor, fleet);

            CapitalShip ship = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, ship, fleet);
            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Complete, ship.ManufacturingStatus);
            bool inQueue = planet
                .GetManufacturingQueue()
                .Values.Any(list => list.Any(i => i.InstanceID == "cs1"));
            Assert.IsFalse(inQueue, "Completed ship should be removed from queue.");
        }

        [Test]
        public void ProcessTick_CapitalShipCompleteOnSamePlanet_NoMovement()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(fleet, planet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(anchor, fleet);

            CapitalShip ship = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, ship, fleet);
            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.IsNotNull(ship.GetParentOfType<Fleet>(), "Ship should be in a fleet.");
            Assert.IsNull(ship.Movement, "No _movement needed for same-planet destination.");
        }

        [Test]
        public void ProcessTick_CapitalShipCompleteOnDifferentPlanet_ShipsFleet()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet originPlanet = BuildShipyardPlanet(_game, "p1", "empire");

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");
            destPlanet.PositionX = 500;
            destPlanet.PositionY = 500;

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(fleet, destPlanet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(anchor, fleet);

            CapitalShip ship = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(originPlanet, ship, fleet);
            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Delivering, ship.ManufacturingStatus);
            Assert.IsNotNull(ship.Movement, "Ship should have _movement state for transit.");
            Assert.Greater(ship.Movement.TransitTicks, 0, "Should have travel time.");
            Assert.IsNull(fleet.Movement, "Fleet should not move; the ship travels to it.");
        }

        [Test]
        public void ProcessTick_CapitalShipCompleteFleetOverHostilePlanet_ShipTravelsToFleet()
        {
            // Ship queued into fleet at destPlanet. destPlanet captured mid-production.
            // Planet doesn't accept CapitalShips directly, so HandleArrivalRejection finds
            // no valid fallback; ship stays in fleet, no transit state.
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            Faction rebels = new Faction { InstanceID = "rebels" };
            _game.GetFactions().Add(empire);
            _game.GetFactions().Add(rebels);
            Planet originPlanet = BuildShipyardPlanet(_game, "p1", "empire");

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");
            destPlanet.PositionX = 500;
            destPlanet.PositionY = 500;

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(fleet, destPlanet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(anchor, fleet);

            CapitalShip ship = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            MovementCommands localMovement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                localMovement
            );
            mfg.Enqueue(originPlanet, ship, fleet);

            destPlanet.OwnerInstanceID = "rebels";

            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Delivering, ship.ManufacturingStatus);
            Assert.IsNotNull(
                ship.Movement,
                "Ship should travel to its assigned fleet even when the fleet is over a hostile planet."
            );
            Assert.AreEqual(
                fleet,
                ship.GetParentOfType<Fleet>(),
                "Ship stays in its assigned fleet."
            );
        }

        [Test]
        public void ProcessTick_StarfighterComplete_ShipsToDestination()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet originPlanet = BuildShipyardPlanet(_game, "p1", "empire");

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");
            destPlanet.PositionX = 500;
            destPlanet.PositionY = 500;
            Fleet destFleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(destFleet, destPlanet);
            CapitalShip destShip = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(destShip, destFleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(originPlanet, fighter, destFleet);
            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Delivering, fighter.ManufacturingStatus);
            Assert.IsNotNull(fighter.Movement, "Should have _movement state for shipping.");
            Assert.Greater(fighter.Movement.TransitTicks, 0, "Should have travel time.");
        }

        [Test]
        public void ProcessTick_StarfighterComplete_RemainsInsideDestinationFleet()
        {
            // When a starfighter is enqueued into an existing fleet on a different planet,
            // completing manufacturing must ship it to the fleet's capital ship.
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet originPlanet = BuildShipyardPlanet(_game, "p1", "empire");

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");
            destPlanet.PositionX = 500;
            destPlanet.PositionY = 500;
            Fleet destFleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(destFleet, destPlanet);
            CapitalShip destShip = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(destShip, destFleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(originPlanet, fighter, destFleet);
            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(
                destShip,
                fighter.GetParent(),
                "Completed starfighter must be parented to the destination capital ship."
            );
        }

        [Test]
        public void ProcessTick_RegimentComplete_ShipsToDestination()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet originPlanet = BuildShipyardPlanet(_game, "p1", "empire");

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");
            destPlanet.PositionX = 500;
            destPlanet.PositionY = 500;

            Regiment regiment = new Regiment
            {
                InstanceID = "rg1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(originPlanet, regiment, destPlanet);
            IReadOnlyList<GameResult> results = CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Delivering, regiment.ManufacturingStatus);
            Assert.IsNotNull(regiment.Movement, "Should have _movement state for shipping.");
            Assert.Greater(regiment.Movement.TransitTicks, 0, "Should have travel time.");
            Assert.IsFalse(
                results
                    .OfType<GameObjectDeployedResult>()
                    .Any(result => ReferenceEquals(result.GameObject, regiment))
            );
        }

        [Test]
        public void ProcessTick_RegimentCompleteOnSamePlanet_AttachedImmediately()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Regiment regiment = new Regiment
            {
                InstanceID = "rg1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, regiment, planet);
            List<GameResult> results = CreateTickProcessor(mfg).ProcessTick(_game).ToList();
            results.AddRange(new MovementTickProcessor(_movement).ProcessTick(_game));

            Assert.AreEqual(ManufacturingStatus.Complete, regiment.ManufacturingStatus);
            Assert.AreEqual(
                planet,
                regiment.GetParent(),
                "Regiment should be on the production planet."
            );
            Assert.IsNull(regiment.Movement, "No _movement needed for same-planet destination.");
            Assert.AreSame(
                regiment,
                results.OfType<GameObjectDeployedResult>().Single().GameObject
            );
            Assert.IsTrue(
                planet.GetChildren<Regiment>().Contains(regiment),
                "Regiment should be in planet's regiment list."
            );
        }

        [Test]
        public void ProcessTick_DestinationDestroyed_UnitIsAlsoDestroyed()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");
            destPlanet.PositionX = 500;
            destPlanet.PositionY = 500;
            Fleet destFleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(destFleet, destPlanet);
            CapitalShip destShip = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(destShip, destFleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, fighter, destFleet);

            // Destroy the destination fleet mid-production; fighter is a child so it is deregistered too
            _game.DetachNode(destFleet);

            Starfighter found = _game.GetSceneNodeByInstanceID<Starfighter>("sf1");
            Assert.IsNull(
                found,
                "Fighter should be deregistered when its destination fleet is destroyed."
            );
        }

        [Test]
        public void ProcessTick_BuildingCompleteOnDifferentPlanet_ShipsToDestination()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet originPlanet = BuildShipyardPlanet(_game, "p1", "empire");

            Building constructionYard = new Building
            {
                InstanceID = "cy1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(constructionYard, originPlanet);

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");
            destPlanet.PositionX = 500;
            destPlanet.PositionY = 500;

            Building mine = new Building
            {
                InstanceID = "mine1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(originPlanet, mine, destPlanet);
            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Delivering, mine.ManufacturingStatus);
            Assert.IsNotNull(mine.Movement, "Should have _movement state for shipping.");
            Assert.Greater(mine.Movement.TransitTicks, 0, "Should have travel time.");
        }

        [Test]
        public void ProcessTick_BuildingForOwnedUncolonizedPlanet_ColonizesOnArrival()
        {
            PlanetSector planetSector = _coruscant.GetParentOfType<PlanetSector>();
            Planet destination = new Planet
            {
                InstanceID = "OUTER_RIM",
                OwnerInstanceID = "EMPIRE",
                IsColonized = false,
                EnergyCapacity = 5,
            };
            _game.AttachNode(destination, planetSector);
            _game.AttachNode(
                new Regiment { InstanceID = "GARRISON", OwnerInstanceID = "EMPIRE" },
                destination
            );

            Building mine = new Building
            {
                InstanceID = "OUTER_RIM_MINE",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BuildingType = BuildingType.Mine,
            };

            bool enqueued = _manager.Enqueue(_coruscant, mine, destination);
            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsTrue(enqueued);
            Assert.IsFalse(destination.IsColonized);
            Assert.IsNotNull(mine.Movement);

            int transitTicks = mine.Movement.TransitTicks;
            for (int i = 0; i < transitTicks; i++)
            {
                new MovementTickProcessor(_movement).ProcessTick(_game);
            }

            Assert.IsNull(mine.Movement);
            Assert.IsTrue(destination.IsColonized);
            Assert.AreSame(destination, mine.GetParent());
        }

        [Test]
        public void ProcessTick_BuildingDestinationChangedSides_CancelsOrder()
        {
            // Mine queued from planetA to planetB. planetB captured before completion.
            // The order should be cancelled instead of redirecting to planetA.
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire", RefinedMaterialStockpile = 1 };
            _game.GetFactions().Add(empire);
            _game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);
            AddResourceSupplyPlanet(_game, "resource_supply_changed_sides", "empire");

            Planet planetA = new Planet
            {
                InstanceID = "pA",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = 0,
                PositionY = 0,
                NumRawResourceNodes = 10,
            };
            _game.AttachNode(planetA, planetSector);

            Building constructionYard = new Building
            {
                InstanceID = "cy1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(constructionYard, planetA);

            Planet planetB = new Planet
            {
                InstanceID = "pB",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = 500,
                PositionY = 0,
                NumRawResourceNodes = 10,
            };
            _game.AttachNode(planetB, planetSector);

            Building mine = new Building
            {
                InstanceID = "mine1",
                OwnerInstanceID = "empire",
                ManufacturingFactionInstanceIDs = new List<string> { "empire" },
                BuildingType = BuildingType.Mine,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            MovementCommands localMovement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                localMovement
            );
            mfg.Enqueue(planetA, mine, planetB);

            planetB.OwnerInstanceID = "rebels";

            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.IsNull(mine.GetParent());
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Building>(mine.InstanceID));
            Assert.IsEmpty(planetA.GetManufacturingQueue());
        }

        [Test]
        public void ProcessTick_BuildingDestinationChangedSides_CancelsRegardlessOfProducerCapacity()
        {
            // Mine queued from full planetA to planetB. planetB captured before completion.
            // Cancellation should not depend on planetA having fallback capacity.
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire", RefinedMaterialStockpile = 1 };
            _game.GetFactions().Add(empire);
            _game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);
            AddResourceSupplyPlanet(_game, "resource_supply_no_capacity", "empire");

            Planet planetA = new Planet
            {
                InstanceID = "pA",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 2,
                PositionX = 0,
                PositionY = 0,
                NumRawResourceNodes = 10,
            };
            _game.AttachNode(planetA, planetSector);

            // Fill planetA to capacity.
            Building constructionYard = new Building
            {
                InstanceID = "cy1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(constructionYard, planetA);
            Building filler = new Building
            {
                InstanceID = "fill1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(filler, planetA);

            Planet planetB = new Planet
            {
                InstanceID = "pB",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = 500,
                PositionY = 0,
                NumRawResourceNodes = 10,
            };
            _game.AttachNode(planetB, planetSector);

            Building mine = new Building
            {
                InstanceID = "mine1",
                OwnerInstanceID = "empire",
                ManufacturingFactionInstanceIDs = new List<string> { "empire" },
                BuildingType = BuildingType.Mine,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            MovementCommands localMovement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                localMovement
            );
            mfg.Enqueue(planetA, mine, planetB);

            planetB.OwnerInstanceID = "rebels";

            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.IsNull(mine.GetParent());
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Building>(mine.InstanceID));
            Assert.IsEmpty(planetA.GetManufacturingQueue());
        }

        [Test]
        public void ProcessTick_Blockade_SuspendsProductionUntilBlockadeEnds()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            Faction rebels = new Faction { InstanceID = "rebels" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(rebels);
            Planet planet = BuildShipyardPlanet(game, "p1", "empire");
            empire.RefinedMaterialStockpile = 1;
            Building mine = new Building
            {
                InstanceID = "mine1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };
            Building constructionYard = new Building
            {
                InstanceID = "cy1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(constructionYard, planet);
            Fleet hostileFleet = EntityFactory.CreateFleet("hf1", "rebels");
            game.AttachNode(hostileFleet, planet);
            CapitalShip hostileShip = new CapitalShip
            {
                InstanceID = "hostile_ship",
                OwnerInstanceID = rebels.InstanceID,
                StarfighterCapacity = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(hostileShip, hostileFleet);
            game.AttachNode(
                new Starfighter
                {
                    InstanceID = "hostile_fighter",
                    OwnerInstanceID = rebels.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                hostileShip
            );
            FleetCommands fleetSystem = new FleetCommands(game);
            ManufacturingCommands manufacturing = new ManufacturingCommands(
                game,
                fleetSystem,
                new ManufacturingQueries(game),
                new MovementCommands(
                    game,
                    new FogOfWarCommands(game),
                    fleetSystem,
                    new FogOfWarQueries(game),
                    new MovementQueries(game)
                )
            );
            manufacturing.Enqueue(planet, mine, planet);

            CreateTickProcessor(manufacturing).ProcessTick(game);

            Assert.AreEqual(0, constructionYard.ProductionCycleProgress);
            Assert.AreEqual(1, empire.RefinedMaterialStockpile);
            Assert.IsFalse(constructionYard.ProductionInputReserved);

            game.AttachNode(
                new Building
                {
                    InstanceID = "kdy1",
                    OwnerInstanceID = empire.InstanceID,
                    BuildingType = BuildingType.Weapon,
                    DefenseWeaponEffect = DefenseWeaponEffect.ShieldDamage,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            CreateTickProcessor(manufacturing).ProcessTick(game);

            Assert.AreEqual(0, constructionYard.ProductionCycleProgress);
            Assert.AreEqual(1, empire.RefinedMaterialStockpile);
            Assert.IsFalse(constructionYard.ProductionInputReserved);

            game.DeleteNode(hostileFleet);
            CreateTickProcessor(manufacturing).ProcessTick(game);

            Assert.AreEqual(1, constructionYard.ProductionCycleProgress, 0.0001);
        }

        [Test]
        public void ProcessTick_FullBlockade_HaltsProductionWithoutReservingInput()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            Faction rebels = new Faction { InstanceID = "rebels" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(rebels);
            Planet planet = BuildShipyardPlanet(game, "p1", "empire");
            empire.RefinedMaterialStockpile = 1;
            Building mine = new Building
            {
                InstanceID = "mine1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };
            Building constructionYard = new Building
            {
                InstanceID = "cy1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(constructionYard, planet);
            Fleet hostileFleet = EntityFactory.CreateFleet("hf1", "rebels");
            game.AttachNode(hostileFleet, planet);
            game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "hostile_ship",
                    OwnerInstanceID = rebels.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                hostileFleet
            );
            FleetCommands fleetSystem = new FleetCommands(game);
            ManufacturingCommands manufacturing = new ManufacturingCommands(
                game,
                fleetSystem,
                new ManufacturingQueries(game),
                new MovementCommands(
                    game,
                    new FogOfWarCommands(game),
                    fleetSystem,
                    new FogOfWarQueries(game),
                    new MovementQueries(game)
                )
            );
            manufacturing.Enqueue(planet, mine, planet);

            CreateTickProcessor(manufacturing).ProcessTick(game);

            Assert.AreEqual(0, mine.ManufacturingProgress);
            Assert.AreEqual(1, empire.RefinedMaterialStockpile);
            Assert.IsFalse(constructionYard.ProductionInputReserved);
            Assert.IsEmpty(empire.PendingRefinedMaterialFacilityIDs);
        }

        [Test]
        public void ProcessTick_Uprising_HaltsProductionWithoutReservingInput()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire", RefinedMaterialStockpile = 1 };
            game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(game, "p1", empire.InstanceID);
            empire.RefinedMaterialStockpile = 1;
            planet.IsInUprising = true;
            Building constructionYard = new Building
            {
                InstanceID = "cy1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(constructionYard, planet);
            Building mine = new Building
            {
                InstanceID = "mine1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ProductionType = ManufacturingType.Building,
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };
            FleetCommands fleetSystem = new FleetCommands(game);
            ManufacturingCommands manufacturing = new ManufacturingCommands(
                game,
                fleetSystem,
                new ManufacturingQueries(game),
                new MovementCommands(
                    game,
                    new FogOfWarCommands(game),
                    fleetSystem,
                    new FogOfWarQueries(game),
                    new MovementQueries(game)
                )
            );
            manufacturing.Enqueue(planet, mine, planet);

            CreateTickProcessor(manufacturing).ProcessTick(game);

            Assert.AreEqual(0, mine.ManufacturingProgress);
            Assert.AreEqual(1, empire.RefinedMaterialStockpile);
            Assert.IsFalse(constructionYard.ProductionInputReserved);
            Assert.IsEmpty(empire.PendingRefinedMaterialFacilityIDs);
        }

        [Test]
        public void ProcessTick_ThreeManufacturingTypes_AllAdvance()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            empire.Settings.RefinementMultiplier = 4;
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            // BuildShipyardPlanet already adds a _shipyard (Ship) and training facility (Troop).
            // Add a construction yard for Building production.
            Building constructionYard = new Building
            {
                InstanceID = "p1_construction",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(constructionYard, planet);

            // Enqueue one item per manufacturing type
            Building mine = new Building
            {
                InstanceID = "mine1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ConstructionCost = 50,
                BaseBuildSpeed = 1,
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 50,
                BaseBuildSpeed = 1,
            };
            Regiment regiment = new Regiment
            {
                InstanceID = "rg1",
                OwnerInstanceID = "empire",
                ConstructionCost = 50,
                BaseBuildSpeed = 1,
            };

            // Create a fleet with a capital ship so ship and regiment have a valid destination.
            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(fleet, planet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "anchor_cs",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 10,
                RegimentCapacity = 10,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(anchor, fleet);

            MovementCommands localMovement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                localMovement
            );
            mfg.Enqueue(planet, mine, planet);
            mfg.Enqueue(planet, ship, fleet);
            mfg.Enqueue(planet, regiment, fleet);

            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.Greater(
                mine.ManufacturingProgress,
                0,
                "Building should advance in parallel with ships and troops"
            );
            Assert.Greater(
                ship.ManufacturingProgress,
                0,
                "Ship should advance in parallel with buildings and troops"
            );
            Assert.Greater(
                regiment.ManufacturingProgress,
                0,
                "Troop should advance in parallel with buildings and ships"
            );
        }

        [Test]
        public void ProcessTick_NoShipyard_ShipMakesNoProgress()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);

            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            _game.AttachNode(planetSector, _game.Galaxy);

            // Planet with NO facilities at all
            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
                EnergyCapacity = 10,
                NumRawResourceNodes = 100,
            };
            _game.AttachNode(planet, planetSector);

            CapitalShip ship = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 10,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, ship, planet);

            // Tick many times; should never advance
            for (int i = 0; i < 20; i++)
                CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(
                0,
                ship.ManufacturingProgress,
                "Ship should make no progress without a _shipyard"
            );
        }

        [Test]
        public void ProcessTick_NoTrainingFacility_RegimentMakesNoProgress()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);

            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            _game.AttachNode(planetSector, _game.Galaxy);

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
                EnergyCapacity = 10,
            };
            _game.AttachNode(planet, planetSector);

            // Add a _shipyard but NOT a training facility
            Building _shipyard = new Building
            {
                InstanceID = "sy1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Shipyard,
                ProductionType = ManufacturingType.Ship,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(_shipyard, planet);

            Regiment regiment = new Regiment
            {
                InstanceID = "rg1",
                OwnerInstanceID = "empire",
                ConstructionCost = 10,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, regiment, planet);

            for (int i = 0; i < 20; i++)
                CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(
                0,
                regiment.ManufacturingProgress,
                "Regiment should make no progress without a training facility"
            );
        }

        [Test]
        public void ProcessTick_NoConstructionYard_BuildingMakesNoProgress()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);

            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            _game.AttachNode(planetSector, _game.Galaxy);

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
                EnergyCapacity = 10,
            };
            _game.AttachNode(planet, planetSector);

            Building mine = new Building
            {
                InstanceID = "mine1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ProductionType = ManufacturingType.Building,
                ConstructionCost = 10,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, mine, planet);

            for (int i = 0; i < 20; i++)
                CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(
                0,
                mine.ManufacturingProgress,
                "Building should make no progress without a construction yard"
            );
        }

        [Test]
        public void ProcessTick_CapitalShipCompleteDestinationFleetDestroyed_ShipIsLost()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet productionPlanet = BuildShipyardPlanet(_game, "p1", "empire");
            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");

            Fleet destFleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(destFleet, destPlanet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(anchor, destFleet);

            CapitalShip capitalShip = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            MovementCommands localMovement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                localMovement
            );
            mfg.Enqueue(productionPlanet, capitalShip, destFleet);

            Assert.IsNotNull(
                capitalShip.GetParentOfType<Fleet>(),
                "CS should be in fleet after enqueue."
            );

            // Destroy the fleet mid-production by detaching all ships and the fleet itself.
            _game.DetachNode(anchor);
            _game.DetachNode(capitalShip);
            _game.DetachNode(destFleet);

            // One tick completes manufacturing and triggers the rescue.
            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.IsNull(
                _game.GetSceneNodeByInstanceID<CapitalShip>("cs1"),
                "Ship should be lost when its destination fleet was destroyed before completion."
            );
        }

        [Test]
        public void ProcessTick_StarfighterCompleteFleetOverHostilePlanet_TravelsToCarrier()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            _game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            Planet productionPlanet = BuildShipyardPlanet(_game, "p1", "empire");

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");
            Fleet destFleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(destFleet, destPlanet);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(carrier, destFleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            MovementCommands localMovement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                localMovement
            );
            mfg.Enqueue(productionPlanet, fighter, destFleet);

            destPlanet.OwnerInstanceID = "rebels";

            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Delivering, fighter.ManufacturingStatus);
            Assert.AreEqual(
                carrier,
                fighter.GetParent(),
                "Fighter should stay assigned to its carrier when the fleet is over a hostile planet."
            );
            Assert.IsNotNull(
                fighter.Movement,
                "Fighter should be in visual transit toward its carrier."
            );
        }

        [Test]
        public void ProcessTick_RegimentCompleteFleetOverHostilePlanet_TravelsToTransport()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            _game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            Planet productionPlanet = BuildShipyardPlanet(_game, "p1", "empire");

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");
            Fleet destFleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(destFleet, destPlanet);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                RegimentCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(carrier, destFleet);

            Regiment regiment = new Regiment
            {
                InstanceID = "rg1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            MovementCommands localMovement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                localMovement
            );
            mfg.Enqueue(productionPlanet, regiment, destFleet);

            destPlanet.OwnerInstanceID = "rebels";

            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.AreEqual(ManufacturingStatus.Delivering, regiment.ManufacturingStatus);
            Assert.AreEqual(
                carrier,
                regiment.GetParent(),
                "Regiment should stay assigned to its transport when the fleet is over a hostile planet."
            );
            Assert.IsNotNull(
                regiment.Movement,
                "Regiment should be in visual transit toward its transport."
            );
        }

        [Test]
        public void ProcessTick_RegimentDestinationChangedSides_CancelsOrder()
        {
            _game.GetFactions().Add(new Faction { InstanceID = "REBELS" });
            Planet destination = new Planet
            {
                InstanceID = "DESTINATION",
                OwnerInstanceID = _empire.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            _game.AttachNode(destination, _coruscant.GetParent());
            Regiment regiment = new Regiment
            {
                InstanceID = "REGIMENT",
                OwnerInstanceID = _empire.InstanceID,
                ConstructionCost = 100,
            };

            Assert.IsTrue(_manager.Enqueue(_coruscant, regiment, destination));
            destination.OwnerInstanceID = "REBELS";

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsNull(regiment.GetParent());
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID));
            Assert.IsFalse(_coruscant.GetManufacturingQueue().ContainsKey(ManufacturingType.Troop));
        }

        [Test]
        public void ProcessTick_LocalBuildingOrderProducerChangedSides_CancelsOrder()
        {
            _game.GetFactions().Add(new Faction { InstanceID = "REBELS" });
            Building mine = CreateOrderTestBuildingTemplate("LOCAL_MINE");
            mine.InstanceID = "LOCAL_MINE";
            mine.OwnerInstanceID = _empire.InstanceID;
            mine.ConstructionCost = 100;
            Assert.IsTrue(_manager.Enqueue(_coruscant, mine, _coruscant));

            _coruscant.OwnerInstanceID = "REBELS";

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsNull(mine.GetParent());
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Building>(mine.InstanceID));
            Assert.IsFalse(
                _coruscant.GetManufacturingQueue().ContainsKey(ManufacturingType.Building)
            );
        }

        [Test]
        public void ProcessTick_SixInvalidOrdersBeforeValidOrder_CancelsInvalidAndAdvancesValid()
        {
            _game.GetFactions().Add(new Faction { InstanceID = "REBELS" });
            Planet captured = CreateOrderTestPlanet(_game, "CAPTURED", _empire.InstanceID);
            List<Building> invalidOrders = Enumerable
                .Range(1, 6)
                .Select(index =>
                {
                    Building building = CreateOrderTestBuildingTemplate($"INVALID_{index}");
                    building.InstanceID = $"INVALID_{index}";
                    building.OwnerInstanceID = _empire.InstanceID;
                    building.ConstructionCost = 100;
                    return building;
                })
                .ToList();
            foreach (Building invalidOrder in invalidOrders)
                Assert.IsTrue(_manager.Enqueue(_coruscant, invalidOrder, captured));

            Building validOrder = CreateOrderTestBuildingTemplate("VALID");
            validOrder.InstanceID = "VALID";
            validOrder.OwnerInstanceID = _empire.InstanceID;
            validOrder.ConstructionCost = 100;
            Assert.IsTrue(_manager.Enqueue(_coruscant, validOrder, _coruscant));
            captured.OwnerInstanceID = "REBELS";

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsTrue(invalidOrders.All(order => order.GetParent() == null));
            List<IManufacturable> queue = _coruscant.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            CollectionAssert.AreEqual(new[] { validOrder }, queue);
            Assert.Greater(validOrder.ManufacturingProgress, 0);
        }

        [Test]
        public void ProcessTick_OrdersForTwoCapturedPlanets_CancelsEntireLane()
        {
            _game.GetFactions().Add(new Faction { InstanceID = "REBELS" });
            Planet firstCaptured = CreateOrderTestPlanet(
                _game,
                "FIRST_CAPTURED",
                _empire.InstanceID
            );
            Planet secondCaptured = CreateOrderTestPlanet(
                _game,
                "SECOND_CAPTURED",
                _empire.InstanceID
            );
            Planet[] destinations = { firstCaptured, secondCaptured, firstCaptured };
            List<Building> orders = new List<Building>();
            for (int index = 0; index < destinations.Length; index++)
            {
                Building order = CreateOrderTestBuildingTemplate($"ORDER_{index}");
                order.InstanceID = $"ORDER_{index}";
                order.OwnerInstanceID = _empire.InstanceID;
                order.ConstructionCost = 100;
                Assert.IsTrue(_manager.Enqueue(_coruscant, order, destinations[index]));
                orders.Add(order);
            }

            firstCaptured.OwnerInstanceID = "REBELS";
            secondCaptured.OwnerInstanceID = "REBELS";

            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsTrue(orders.All(order => order.GetParent() == null));
            Assert.IsFalse(
                _coruscant.GetManufacturingQueue().ContainsKey(ManufacturingType.Building)
            );
        }

        [Test]
        public void ProcessTick_BuildingBatchDestinationChangedSides_CancelsAllTargetedOrders()
        {
            // 3 mines queued from production planet A to destination planet B.
            // B changes sides. A has enough ground slots for all 3.
            // Every order assigned to B should be cancelled.
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire", RefinedMaterialStockpile = 3 };
            _game.GetFactions().Add(empire);
            _game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);
            AddResourceSupplyPlanet(_game, "resource_supply_batch_capacity", "empire");

            // Production planet A: EnergyCapacity 10, with 3 construction yards using 3 slots,
            // leaving 7 available for the 3 mines being built.
            Planet planetA = new Planet
            {
                InstanceID = "pA",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = 0,
                PositionY = 0,
                NumRawResourceNodes = 10,
            };
            _game.AttachNode(planetA, planetSector);

            for (int i = 1; i <= 3; i++)
            {
                Building constructionYard = new Building
                {
                    InstanceID = $"cy{i}",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.ConstructionFacility,
                    ProductionType = ManufacturingType.Building,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                _game.AttachNode(constructionYard, planetA);
            }

            // Destination planet B: plenty of ground slots.
            Planet planetB = new Planet
            {
                InstanceID = "pB",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = 100,
                PositionY = 0,
                NumRawResourceNodes = 10,
            };
            _game.AttachNode(planetB, planetSector);

            Building mine1 = new Building
            {
                InstanceID = "m1",
                OwnerInstanceID = "empire",
                ManufacturingFactionInstanceIDs = new List<string> { "empire" },
                BuildingType = BuildingType.Mine,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };
            Building mine2 = new Building
            {
                InstanceID = "m2",
                OwnerInstanceID = "empire",
                ManufacturingFactionInstanceIDs = new List<string> { "empire" },
                BuildingType = BuildingType.Mine,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };
            Building mine3 = new Building
            {
                InstanceID = "m3",
                OwnerInstanceID = "empire",
                ManufacturingFactionInstanceIDs = new List<string> { "empire" },
                BuildingType = BuildingType.Mine,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            MovementCommands localMovement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                localMovement
            );

            mfg.Enqueue(planetA, mine1, planetB);
            mfg.Enqueue(planetA, mine2, planetB);
            mfg.Enqueue(planetA, mine3, planetB);

            // Destination captured before mines complete.
            planetB.OwnerInstanceID = "rebels";

            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.IsNull(mine1.GetParent());
            Assert.IsNull(mine2.GetParent());
            Assert.IsNull(mine3.GetParent());
            Assert.IsEmpty(planetA.GetManufacturingQueue());
        }

        [Test]
        public void ProcessTick_BuildingBatchDestinationChangedSides_CancelsWithoutFallbackCapacity()
        {
            // 3 mines queued from production planet A to destination planet B.
            // B changes sides. Cancellation does not depend on fallback capacity at A.
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire", RefinedMaterialStockpile = 3 };
            _game.GetFactions().Add(empire);
            _game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);
            AddResourceSupplyPlanet(_game, "resource_supply_batch_no_capacity", "empire");

            // Production planet A: EnergyCapacity 5, fully occupied by 3 yards + 2 dummies (0 available).
            Planet planetA = new Planet
            {
                InstanceID = "pA",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 5,
                PositionX = 0,
                PositionY = 0,
                NumRawResourceNodes = 10,
            };
            _game.AttachNode(planetA, planetSector);

            for (int i = 1; i <= 3; i++)
            {
                Building constructionYard = new Building
                {
                    InstanceID = $"cy{i}",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.ConstructionFacility,
                    ProductionType = ManufacturingType.Building,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                _game.AttachNode(constructionYard, planetA);
            }

            // Fill ground slots so production planet has no capacity for redirected mines.
            Building dummy1 = new Building
            {
                InstanceID = "dummy1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(dummy1, planetA);
            Building dummy2 = new Building
            {
                InstanceID = "dummy2",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(dummy2, planetA);

            Planet planetB = new Planet
            {
                InstanceID = "pB",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = 100,
                PositionY = 0,
                NumRawResourceNodes = 10,
            };
            _game.AttachNode(planetB, planetSector);

            Building mine1 = new Building
            {
                InstanceID = "m1",
                OwnerInstanceID = "empire",
                ManufacturingFactionInstanceIDs = new List<string> { "empire" },
                BuildingType = BuildingType.Mine,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };
            Building mine2 = new Building
            {
                InstanceID = "m2",
                OwnerInstanceID = "empire",
                ManufacturingFactionInstanceIDs = new List<string> { "empire" },
                BuildingType = BuildingType.Mine,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };
            Building mine3 = new Building
            {
                InstanceID = "m3",
                OwnerInstanceID = "empire",
                ManufacturingFactionInstanceIDs = new List<string> { "empire" },
                BuildingType = BuildingType.Mine,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            MovementCommands localMovement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                localMovement
            );

            mfg.Enqueue(planetA, mine1, planetB);
            mfg.Enqueue(planetA, mine2, planetB);
            mfg.Enqueue(planetA, mine3, planetB);

            // Destination captured before mines complete.
            planetB.OwnerInstanceID = "rebels";

            CreateTickProcessor(mfg).ProcessTick(_game);

            Assert.IsNull(mine1.GetParent());
            Assert.IsNull(mine2.GetParent());
            Assert.IsNull(mine3.GetParent());
            Assert.IsEmpty(planetA.GetManufacturingQueue());
        }

        [Test]
        public void ProcessTick_BuildingComplete_EmitsDeployedResult()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsTrue(results.OfType<ManufacturingDeployedResult>().Any());
        }

        [Test]
        public void ProcessTick_BuildingComplete_DeployedResultHasCorrectFactionAndObject()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            ManufacturingDeployedResult deployed = results
                .OfType<ManufacturingDeployedResult>()
                .First();
            Assert.AreEqual(_empire, deployed.Faction);
            Assert.AreEqual(mine, deployed.DeployedObject);
        }

        [Test]
        public void ProcessTick_LastItemCompletes_EmitsIdleResult()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            ManufacturingIdleResult idle = results.OfType<ManufacturingIdleResult>().Single();
            Assert.AreEqual(_empire, idle.Faction);
            Assert.AreEqual(_coruscant, idle.ProductionPlanet);
            Assert.AreEqual(ManufacturingType.Building, idle.ManufacturingType);
        }

        [Test]
        public void ProcessTick_FirstOfTwoItemsCompletes_DoesNotEmitIdleResult()
        {
            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };
            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1000,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine1, _coruscant);
            _manager.Enqueue(_coruscant, mine2, _coruscant);
            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsTrue(
                results.OfType<ManufacturingDeployedResult>().Any(),
                "deployed should fire for completed item"
            );
            Assert.IsFalse(
                results.OfType<ManufacturingIdleResult>().Any(),
                "idle should not fire while queue still has items"
            );
        }

        [Test]
        public void ProcessTick_BuildingComplete_EmitsRemainingResult()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsTrue(results.OfType<ManufacturingRemainingResult>().Any());
        }

        [Test]
        public void ProcessTick_FirstOfTwoItemsCompletes_RemainingCountIsOne()
        {
            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };
            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1000,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine1, _coruscant);
            _manager.Enqueue(_coruscant, mine2, _coruscant);
            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            ManufacturingRemainingResult remaining = results
                .OfType<ManufacturingRemainingResult>()
                .First();
            Assert.AreEqual(1, remaining.RemainingCount);
        }

        [Test]
        public void ProcessTick_BuildingComplete_EmitsPointsRequiredResult()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);
            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsTrue(results.OfType<ManufacturingPointsRequiredResult>().Any());
        }

        [Test]
        public void ProcessTick_FirstOfTwoItemsCompletes_PointsRequiredMatchesRemainingItem()
        {
            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };
            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 50,
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine1, _coruscant);
            _manager.Enqueue(_coruscant, mine2, _coruscant);
            IReadOnlyList<GameResult> results = CreateTickProcessor(_manager).ProcessTick(_game);

            ManufacturingPointsRequiredResult pointsResult = results
                .OfType<ManufacturingPointsRequiredResult>()
                .First();
            Assert.AreEqual(50, pointsResult.RequiredPoints);
        }

        [Test]
        public void Enqueue_ValidBuilding_AddsToQueue()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };

            bool result = _manager.Enqueue(_coruscant, mine, _coruscant);

            Assert.IsTrue(result);
            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                _coruscant.GetManufacturingQueue();
            Assert.IsTrue(queue.ContainsKey(ManufacturingType.Building));
            Assert.AreEqual(1, queue[ManufacturingType.Building].Count);
            Assert.AreEqual("MINE1", queue[ManufacturingType.Building][0].InstanceID);
        }

        [Test]
        public void Enqueue_RegimentToUncolonizedPlanet_ReturnsFalse()
        {
            PlanetSector planetSector = _coruscant.GetParentOfType<PlanetSector>();
            Planet destination = new Planet
            {
                InstanceID = "UNCHARTED",
                OwnerInstanceID = null,
                IsColonized = false,
            };
            _game.AttachNode(destination, planetSector);

            Regiment regiment = new Regiment
            {
                InstanceID = "REGIMENT1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 1,
            };

            bool result = _manager.Enqueue(_coruscant, regiment, destination);

            Assert.IsFalse(result);
            Assert.IsNull(regiment.GetParent());
            Assert.IsFalse(_coruscant.GetManufacturingQueue().ContainsKey(ManufacturingType.Troop));
        }

        [Test]
        public void QueueOrReplaceProduction_RegimentToOwnedUncolonizedPlanet_QueuesOrder()
        {
            AddProductionFacility("TRAINING", ManufacturingType.Troop);
            Planet destination = CreateOwnedUncolonizedDestination();
            Regiment template = new Regiment
            {
                TypeID = "REGIMENT",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            bool started = _manager.QueueOrReplaceProduction(
                _coruscant,
                template,
                destination,
                1,
                _empire.InstanceID
            );

            Assert.IsTrue(started);
            Regiment queued = _coruscant
                .GetManufacturingQueue()[ManufacturingType.Troop]
                .OfType<Regiment>()
                .Single();
            Assert.AreSame(destination, queued.GetParent());
        }

        [Test]
        public void QueueOrReplaceProduction_StarfighterToOwnedUncolonizedPlanet_QueuesOrder()
        {
            AddProductionFacility("FIGHTER_YARD", ManufacturingType.Ship);
            Planet destination = CreateOwnedUncolonizedDestination();
            Starfighter template = new Starfighter
            {
                TypeID = "STARFIGHTER",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            bool started = _manager.QueueOrReplaceProduction(
                _coruscant,
                template,
                destination,
                1,
                _empire.InstanceID
            );

            Assert.IsTrue(started);
            Starfighter queued = _coruscant
                .GetManufacturingQueue()[ManufacturingType.Ship]
                .OfType<Starfighter>()
                .Single();
            Assert.AreSame(destination, queued.GetParent());
        }

        [Test]
        public void QueueOrReplaceProduction_SpecialForcesToOwnedUncolonizedPlanet_QueuesOrder()
        {
            AddProductionFacility("TRAINING", ManufacturingType.Troop);
            Planet destination = CreateOwnedUncolonizedDestination();
            SpecialForces template = new SpecialForces
            {
                TypeID = "SPECIAL_FORCES",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            bool started = _manager.QueueOrReplaceProduction(
                _coruscant,
                template,
                destination,
                1,
                _empire.InstanceID
            );

            Assert.IsTrue(started);
            SpecialForces queued = _coruscant
                .GetManufacturingQueue()[ManufacturingType.Troop]
                .OfType<SpecialForces>()
                .Single();
            Assert.AreSame(destination, queued.GetParent());
        }

        [Test]
        public void Enqueue_MultipleBuildings_MaintainsOrder()
        {
            Building building1 = new Building
            {
                InstanceID = "B1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };
            Building building2 = new Building
            {
                InstanceID = "B2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 200,
                BaseBuildSpeed = 20,
                BuildingType = BuildingType.Refinery,
            };
            Building building3 = new Building
            {
                InstanceID = "B3",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 150,
                BaseBuildSpeed = 15,
                BuildingType = BuildingType.Defense,
            };

            _manager.Enqueue(_coruscant, building1, _coruscant);
            _manager.Enqueue(_coruscant, building2, _coruscant);
            _manager.Enqueue(_coruscant, building3, _coruscant);

            List<IManufacturable> queue = _coruscant.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            Assert.AreEqual(3, queue.Count);
            Assert.AreEqual("B1", queue[0].InstanceID);
            Assert.AreEqual("B2", queue[1].InstanceID);
            Assert.AreEqual("B3", queue[2].InstanceID);
        }

        [Test]
        public void Enqueue_OrderUsingRemainingMaintenanceCapacity_Succeeds()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = _empire.InstanceID,
                ConstructionCost = 100,
                MaintenanceCost = ResourceProductionQueries.GetBaseMaintenanceHeadroom(
                    _game,
                    _empire
                ),
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            bool enqueued = _manager.Enqueue(_coruscant, mine, _coruscant);

            Assert.IsTrue(enqueued);
            Assert.AreEqual(
                0,
                ResourceProductionQueries.GetBaseMaintenanceHeadroom(_game, _empire)
            );
        }

        [Test]
        public void Enqueue_ValidBuilding_AttachesToSceneGraph()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);

            // Building should be in the _game's node registry
            Building retrievedBuilding = _game.GetSceneNodeByInstanceID<Building>("MINE1");
            Assert.IsNotNull(retrievedBuilding);
            Assert.AreEqual("MINE1", retrievedBuilding.InstanceID);
        }

        [Test]
        public void Enqueue_BuildingInBuildingState_Succeeds()
        {
            // Items can be enqueued while in Building state - the state just tracks
            // that they're under construction. Multiple items can be Building simultaneously.
            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 0,
                BuildingType = BuildingType.Mine,
            };

            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 0,
                BuildingType = BuildingType.Mine,
            };

            // Both should enqueue successfully
            bool firstResult = _manager.Enqueue(_coruscant, mine1, _coruscant);
            bool secondResult = _manager.Enqueue(_coruscant, mine2, _coruscant);

            Assert.IsTrue(firstResult);
            Assert.IsTrue(secondResult);

            List<IManufacturable> queue = _coruscant.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            Assert.AreEqual(2, queue.Count);
        }

        [Test]
        public void Enqueue_AttachedToDifferentParent_ThrowsException()
        {
            // Create second planet
            Planet tatooine = new Planet
            {
                InstanceID = "TATOOINE",
                OwnerInstanceID = "EMPIRE",
                PositionX = 100,
                PositionY = 100,
                NumRawResourceNodes = 50,
                IsColonized = true,
                EnergyCapacity = 5,
            };
            _game.AttachNode(tatooine, _game.GetSceneNodesByType<PlanetSector>()[0]);

            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            // Attach to first planet (complete, so goes into Buildings list)
            _game.AttachNode(mine, _coruscant);

            // Attempt to enqueue on different planet should throw
            Assert.Throws<InvalidOperationException>(() =>
            {
                _manager.Enqueue(tatooine, mine, tatooine);
            });
        }

        [Test]
        public void Enqueue_DuplicateInstance_ThrowsException()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine, _coruscant);

            // Second enqueue should throw - same instance already has a parent
            Assert.Throws<InvalidOperationException>(() =>
            {
                _manager.Enqueue(_coruscant, mine, _coruscant);
            });
        }

        [Test]
        public void Enqueue_TwoInstancesSameType_BothAdded()
        {
            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };

            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine1, _coruscant);
            _manager.Enqueue(_coruscant, mine2, _coruscant);

            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                _coruscant.GetManufacturingQueue();
            Assert.AreEqual(2, queue[ManufacturingType.Building].Count);
            Assert.AreEqual("MINE1", queue[ManufacturingType.Building][0].InstanceID);
            Assert.AreEqual("MINE2", queue[ManufacturingType.Building][1].InstanceID);
        }

        [Test]
        public void Enqueue_DifferentFaction_ReturnsFalse()
        {
            // CanAcceptChild rejects the building before AttachNode is called.
            Building rebelBuilding = new Building
            {
                InstanceID = "REBEL_BUILDING",
                OwnerInstanceID = "REBELS",
                BuildingType = BuildingType.Mine,
                ManufacturingFactionInstanceIDs = new List<string> { "REBELS" },
            };

            bool result = _manager.Enqueue(_coruscant, rebelBuilding, _coruscant);
            Assert.IsFalse(
                result,
                "Enqueueing a building owned by a different faction must return false"
            );
        }

        [Test]
        public void Enqueue_InsufficientRefinedMaterials_StillQueues()
        {
            // With default setup (no mines/refineries), faction has no materials
            Building expensive = new Building
            {
                InstanceID = "EXPENSIVE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 9999, // Very high cost
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };

            // Verify we have insufficient materials
            int available = _empire.RefinedMaterials;
            Assert.Less(available, 9999);

            bool result = _manager.Enqueue(_coruscant, expensive, _coruscant);

            Assert.IsTrue(result);
            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                _coruscant.GetManufacturingQueue();
            Assert.AreEqual(1, queue[ManufacturingType.Building].Count);
        }

        [Test]
        public void Enqueue_WithSufficientStockpile_DoesNotDeductConstructionCost()
        {
            _empire.RefinedMaterialStockpile = 500;
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 200,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };

            bool result = _manager.Enqueue(_coruscant, mine, _coruscant);

            Assert.IsTrue(result);
            Assert.AreEqual(500, _empire.RefinedMaterialStockpile);
        }

        [Test]
        public void Enqueue_InsufficientMaintenanceHeadroom_ReturnsFalse()
        {
            Building defense = new Building
            {
                InstanceID = "DEFENSE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                MaintenanceCost =
                    ResourceProductionQueries.GetBaseMaintenanceHeadroom(_game, _empire) + 1,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Defense,
            };

            bool result = _manager.Enqueue(_coruscant, defense, _coruscant);

            Assert.IsFalse(result);
            Assert.IsNull(defense.GetParent());
        }

        [Test]
        public void Enqueue_ResourceFacilityWithoutMaintenanceHeadroom_QueuesItem()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                MaintenanceCost =
                    ResourceProductionQueries.GetBaseMaintenanceHeadroom(_game, _empire) + 1,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };

            bool result = _manager.Enqueue(_coruscant, mine, _coruscant);

            Assert.IsTrue(result);
            Assert.AreSame(_coruscant, mine.GetParent());
        }

        [Test]
        public void Enqueue_ZeroCostItem_CompletesImmediately()
        {
            Building free = new Building
            {
                InstanceID = "FREE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 0, // Zero cost
                BaseBuildSpeed = 10,
                ManufacturingProgress = 0,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };

            bool result = _manager.Enqueue(_coruscant, free, _coruscant);
            Assert.IsTrue(result);

            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                _coruscant.GetManufacturingQueue();
            Assert.AreEqual(1, queue[ManufacturingType.Building].Count);

            // Process one tick - zero cost should complete immediately
            CreateTickProcessor(_manager).ProcessTick(_game);

            // Verify completion behavior
            Assert.AreEqual(ManufacturingStatus.Complete, free.ManufacturingStatus);
            Assert.AreEqual(
                0,
                _coruscant.GetManufacturingQueue()[ManufacturingType.Building].Count
            );
        }

        [Test]
        public void Enqueue_FleetDestinationOwnedByDifferentFaction_ReturnsFalse()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            Planet planet = BuildShipyardPlanet(game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "rebels");
            game.AttachNode(fleet, planet);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "rebels",
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(carrier, fleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game),
                _movement
            );

            Assert.IsFalse(mfg.Enqueue(planet, fighter, fleet));
            Assert.IsNull(fighter.GetParent());
        }

        [Test]
        public void Enqueue_CapitalShipDestinationAvailable_QueuesPassengerOnShip()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            Planet planet = BuildShipyardPlanet(game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            game.AttachNode(fleet, planet);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(carrier, fleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game),
                _movement
            );

            Assert.IsTrue(mfg.Enqueue(planet, fighter, carrier));
            Assert.AreEqual(carrier, fighter.GetParent());
            Assert.Contains(fighter, carrier.GetChildren<Starfighter>().ToList());
        }

        [Test]
        public void Enqueue_CapitalShipDestinationInTransit_ReturnsFalse()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            Planet planet = BuildShipyardPlanet(game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            game.AttachNode(fleet, planet);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(),
            };
            game.AttachNode(carrier, fleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game),
                _movement
            );

            Assert.IsFalse(mfg.Enqueue(planet, fighter, carrier));
            Assert.IsNull(fighter.GetParent());
        }

        [Test]
        public void Enqueue_CapitalShipDestinationUnderConstruction_ReturnsFalse()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            Planet planet = BuildShipyardPlanet(game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            game.AttachNode(fleet, planet);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            game.AttachNode(carrier, fleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game),
                _movement
            );

            Assert.IsFalse(mfg.Enqueue(planet, fighter, carrier));
            Assert.IsNull(fighter.GetParent());
        }

        [Test]
        public void Enqueue_FleetDestinationWithOnlyUnfinishedCarrier_ReturnsFalse()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            Planet planet = BuildShipyardPlanet(game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            game.AttachNode(fleet, planet);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            game.AttachNode(carrier, fleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands manufacturing = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game),
                _movement
            );

            Assert.IsFalse(manufacturing.Enqueue(planet, fighter, fleet));
            Assert.IsNull(fighter.GetParent());
        }

        [Test]
        public void ClearQueue_QueuedBuilding_RemovesItemAndQueueBucket()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };
            _manager.Enqueue(_coruscant, mine, _coruscant);

            bool cleared = _manager.ClearQueue(_coruscant, ManufacturingType.Building);
            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                _coruscant.GetManufacturingQueue();

            Assert.IsTrue(cleared);
            Assert.IsFalse(queue.ContainsKey(ManufacturingType.Building));
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Building>("MINE1"));
        }

        [Test]
        public void ClearQueue_BuildingQueue_ClearsQueueAndQueuedDestinationBuildings()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            Planet destination = CreateOrderTestPlanet(game, "p2", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building template = CreateOrderTestBuildingTemplate("mine");

            bool started = manager.QueueOrReplaceProduction(
                producer,
                template,
                destination,
                2,
                "empire"
            );
            List<IManufacturable> queued = new List<IManufacturable>(
                producer.GetManufacturingQueue()[ManufacturingType.Building]
            );

            bool stopped = manager.ClearQueue(producer, ManufacturingType.Building);

            Assert.IsTrue(started);
            Assert.IsTrue(stopped);
            Assert.IsFalse(
                producer.GetManufacturingQueue().ContainsKey(ManufacturingType.Building)
            );
            Assert.AreEqual(0, destination.GetChildren<Building>().Count);
            foreach (IManufacturable item in queued)
                Assert.IsNull(((ISceneNode)item).GetParent());
        }

        [Test]
        public void ClearQueue_EmptyQueue_ReturnsFalse()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );

            bool stopped = manager.ClearQueue(planet, ManufacturingType.Building);

            Assert.IsFalse(stopped);
        }

        [Test]
        public void CancelManufacturing_ReservedInput_CompletesAndDiscardsFacilityCycle()
        {
            _empire.RefinedMaterialStockpile = 1;
            _shipyard.ProcessRate = 2;
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 2,
                BaseBuildSpeed = 10,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };
            _manager.Enqueue(_coruscant, mine, _coruscant);

            CreateTickProcessor(_manager).ProcessTick(_game);
            bool cancelled = _manager.CancelManufacturing(mine, _empire.InstanceID);
            CreateTickProcessor(_manager).ProcessTick(_game);

            Assert.IsTrue(cancelled);
            Assert.AreEqual(1, _empire.RefinedMaterialStockpile);
            Assert.IsFalse(_shipyard.ProductionInputReserved);
            Assert.IsFalse(_shipyard.ProductionPointReady);
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Building>(mine.InstanceID));
        }

        [Test]
        public void CancelManufacturing_QueuedItem_RestoresMaintenanceHeadroom()
        {
            const int maintenanceCost = 12;
            _empire.Settings.ResourceProcessingPointsPerFacility = maintenanceCost;
            int initialHeadroom = ResourceProductionQueries.GetBaseMaintenanceHeadroom(
                _game,
                _empire
            );
            Building mine = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                MaintenanceCost = maintenanceCost,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };
            _manager.Enqueue(_coruscant, mine, _coruscant);
            Assert.AreEqual(
                initialHeadroom - maintenanceCost,
                ResourceProductionQueries.GetBaseMaintenanceHeadroom(_game, _empire)
            );

            bool cancelled = _manager.CancelManufacturing(mine, _empire.InstanceID);

            Assert.IsTrue(cancelled);
            Assert.AreEqual(
                initialHeadroom,
                ResourceProductionQueries.GetBaseMaintenanceHeadroom(_game, _empire)
            );
        }

        [Test]
        public void CancelManufacturing_QueuedItem_RemovesOnlySelectedItem()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            Planet destination = CreateOrderTestPlanet(game, "p2", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building template = CreateOrderTestBuildingTemplate("mine");
            Assert.IsTrue(
                manager.QueueOrReplaceProduction(producer, template, destination, 2, "empire")
            );
            List<IManufacturable> queue = producer.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            IManufacturable cancelled = queue[0];
            IManufacturable retained = queue[1];

            bool result = manager.CancelManufacturing(cancelled, "empire");

            Assert.IsTrue(result);
            Assert.AreEqual(1, queue.Count);
            Assert.AreSame(retained, queue[0]);
            Assert.AreEqual(0, cancelled.ManufacturingQueueSequence);
            Assert.AreEqual(2, retained.ManufacturingQueueSequence);
            Assert.IsNull(((ISceneNode)cancelled).GetParent());
            Assert.AreSame(destination, ((ISceneNode)retained).GetParent());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CancelManufacturingOrders_QueuedItems_RemovesCompleteSelection(
            bool useLiveQueue
        )
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            Planet destination = CreateOrderTestPlanet(game, "p2", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building template = CreateOrderTestBuildingTemplate("mine");
            Assert.IsTrue(
                manager.QueueOrReplaceProduction(producer, template, destination, 2, "empire")
            );
            List<IManufacturable> queued = producer
                .GetManufacturingQueue()[ManufacturingType.Building]
                .ToList();

            IReadOnlyList<IManufacturable> selection = useLiveQueue
                ? producer.GetManufacturingQueue()[ManufacturingType.Building]
                : queued;
            int cancelled = manager.CancelManufacturingOrders(selection, "empire");

            Assert.AreEqual(2, cancelled);
            Assert.IsFalse(
                producer.GetManufacturingQueue().ContainsKey(ManufacturingType.Building)
            );
            Assert.IsTrue(queued.All(item => ((ISceneNode)item).GetParent() == null));
        }

        [Test]
        public void CancelManufacturingOrders_AlreadyCancelledItem_CountsOnlyNewCancellations()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            Planet destination = CreateOrderTestPlanet(game, "p2", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building template = CreateOrderTestBuildingTemplate("mine");
            Assert.IsTrue(
                manager.QueueOrReplaceProduction(producer, template, destination, 2, "empire")
            );
            List<IManufacturable> queued = producer
                .GetManufacturingQueue()[ManufacturingType.Building]
                .ToList();
            Assert.IsTrue(manager.CancelManufacturing(queued[0], "empire"));

            int cancelled = manager.CancelManufacturingOrders(queued, "empire");

            Assert.AreEqual(1, cancelled);
            Assert.IsFalse(
                producer.GetManufacturingQueue().ContainsKey(ManufacturingType.Building)
            );
        }

        [Test]
        public void CancelManufacturing_LastCapitalShip_RemovesDestinationFleet()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestShipyardPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            CapitalShip template = CreateOrderTestCapitalShipTemplate(
                "dreadnaught",
                "Dreadnaught",
                0
            );
            Assert.IsTrue(manager.QueueOrReplaceProduction(planet, template, planet, 1, "empire"));
            IManufacturable queued = planet.GetManufacturingQueue()[ManufacturingType.Ship][0];

            bool result = manager.CancelManufacturing(queued, "empire");

            Assert.IsTrue(result);
            Assert.IsEmpty(planet.GetChildren<Fleet>());
            Assert.IsNull(((ISceneNode)queued).GetParent());
        }

        [Test]
        public void CancelManufacturing_OtherFaction_DoesNotRemoveItem()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            Planet destination = CreateOrderTestPlanet(game, "p2", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building template = CreateOrderTestBuildingTemplate("mine");
            Assert.IsTrue(
                manager.QueueOrReplaceProduction(producer, template, destination, 1, "empire")
            );
            IManufacturable queued = producer.GetManufacturingQueue()[ManufacturingType.Building][
                0
            ];

            bool result = manager.CancelManufacturing(queued, "other");

            Assert.IsFalse(result);
            Assert.AreSame(destination, ((ISceneNode)queued).GetParent());
            Assert.AreSame(queued, producer.GetManufacturingQueue()[ManufacturingType.Building][0]);
        }

        [Test]
        public void Enqueue_TwoItems_PreservesQueueOrder()
        {
            Building mine1 = new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };

            Building mine2 = new Building
            {
                InstanceID = "MINE2",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 100,
                BaseBuildSpeed = 10,
                BuildingType = BuildingType.Mine,
            };

            _manager.Enqueue(_coruscant, mine1, _coruscant);
            _manager.Enqueue(_coruscant, mine2, _coruscant);

            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                _coruscant.GetManufacturingQueue();

            Assert.AreEqual(2, queue[ManufacturingType.Building].Count);
            Assert.AreEqual(mine1, queue[ManufacturingType.Building][0]);
            Assert.AreEqual(mine2, queue[ManufacturingType.Building][1]);
        }

        [Test]
        public void RebuildQueues_EmptyGame_NoQueues()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            _game.GetFactions().Add(new Faction { InstanceID = "empire" });

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
            };
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);
            _game.AttachNode(planet, planetSector);

            ManufacturingCommands _manager = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game)
            );
            new ManufacturingObserver(_game, _manager).RebuildQueues();

            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                planet.GetManufacturingQueue();
            Assert.AreEqual(0, queue.Count, "Empty game should have no queues");
        }

        [Test]
        public void RebuildQueues_PersistedOrder_RestoresOriginalQueueOrder()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestPlanet(game, "p1", "empire");
            Building first = CreateOrderTestBuildingTemplate("first");
            Building second = CreateOrderTestBuildingTemplate("second");
            first.OwnerInstanceID = "empire";
            second.OwnerInstanceID = "empire";
            first.ProducerPlanetID = planet.InstanceID;
            second.ProducerPlanetID = planet.InstanceID;
            first.ManufacturingQueueSequence = 2;
            second.ManufacturingQueueSequence = 1;
            first.ManufacturingStatus = ManufacturingStatus.Building;
            second.ManufacturingStatus = ManufacturingStatus.Building;
            game.AttachNode(first, planet);
            game.AttachNode(second, planet);

            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            new ManufacturingObserver(game, manager).RebuildQueues();

            CollectionAssert.AreEqual(
                new IManufacturable[] { second, first },
                planet.GetManufacturingQueue()[ManufacturingType.Building]
            );
        }

        [Test]
        public void RebuildQueues_MultiplePlanets_CorrectGrouping()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            _game.GetFactions().Add(new Faction { InstanceID = "empire" });

            Planet planet1 = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
            };
            Planet planet2 = new Planet
            {
                InstanceID = "p2",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
            };
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);
            _game.AttachNode(planet1, planetSector);
            _game.AttachNode(planet2, planetSector);

            Building item1 = new Building
            {
                InstanceID = "b1",
                OwnerInstanceID = "empire",
                ProducerPlanetID = "p1",
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 0,
                ProductionType = ManufacturingType.Building,
                BuildingType = BuildingType.Mine,
                ConstructionCost = 100,
            };
            Regiment item2 = new Regiment
            {
                InstanceID = "r1",
                OwnerInstanceID = "empire",
                ProducerPlanetID = "p1",
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 0,
                ConstructionCost = 50,
            };
            Building item3 = new Building
            {
                InstanceID = "b2",
                OwnerInstanceID = "empire",
                ProducerPlanetID = "p2",
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 0,
                ProductionType = ManufacturingType.Building,
                BuildingType = BuildingType.Mine,
                ConstructionCost = 100,
            };

            _game.AttachNode(item1, planet1);
            _game.AttachNode(item2, planet1);
            _game.AttachNode(item3, planet2);

            ManufacturingCommands _manager = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game)
            );
            new ManufacturingObserver(_game, _manager).RebuildQueues();

            Dictionary<ManufacturingType, List<IManufacturable>> queue1 =
                planet1.GetManufacturingQueue();
            Assert.AreEqual(2, queue1.Count, "Planet 1 should have 2 types");
            Assert.AreEqual(1, queue1[ManufacturingType.Building].Count);
            Assert.AreEqual(1, queue1[ManufacturingType.Troop].Count);
            Assert.AreEqual(0, item1.ManufacturingQueueSequence);
            Assert.AreEqual(0, item2.ManufacturingQueueSequence);

            Dictionary<ManufacturingType, List<IManufacturable>> queue2 =
                planet2.GetManufacturingQueue();
            Assert.AreEqual(1, queue2.Count, "Planet 2 should have 1 type");
            Assert.AreEqual(1, queue2[ManufacturingType.Building].Count);
        }

        [Test]
        public void RebuildQueues_CalledTwice_NoDuplication()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            _game.GetFactions().Add(new Faction { InstanceID = "empire" });

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
            };
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);
            _game.AttachNode(planet, planetSector);

            Building item = new Building
            {
                InstanceID = "b1",
                OwnerInstanceID = "empire",
                ProducerPlanetID = "p1",
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 0,
                ProductionType = ManufacturingType.Building,
                BuildingType = BuildingType.Mine,
                ConstructionCost = 100,
            };
            _game.AttachNode(item, planet);

            ManufacturingCommands _manager = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game)
            );
            new ManufacturingObserver(_game, _manager).RebuildQueues();
            new ManufacturingObserver(_game, _manager).RebuildQueues();

            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                planet.GetManufacturingQueue();
            Assert.AreEqual(1, queue.Count);
            Assert.AreEqual(1, queue[ManufacturingType.Building].Count, "No duplication");
        }

        [Test]
        public void RebuildQueues_OnlyBuilding_IgnoresComplete()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            _game.GetFactions().Add(new Faction { InstanceID = "empire" });

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
            };
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);
            _game.AttachNode(planet, planetSector);

            Building itemBuilding = new Building
            {
                InstanceID = "b1",
                OwnerInstanceID = "empire",
                ProducerPlanetID = "p1",
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 0,
                ProductionType = ManufacturingType.Building,
                BuildingType = BuildingType.Mine,
                ConstructionCost = 100,
            };
            Building itemComplete = new Building
            {
                InstanceID = "b2",
                OwnerInstanceID = "empire",
                ProducerPlanetID = "p1",
                ManufacturingStatus = ManufacturingStatus.Complete,
                ManufacturingProgress = 100,
                ProductionType = ManufacturingType.Building,
                BuildingType = BuildingType.Mine,
                ConstructionCost = 100,
            };

            _game.AttachNode(itemBuilding, planet);
            _game.AttachNode(itemComplete, planet);

            ManufacturingCommands _manager = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game)
            );
            new ManufacturingObserver(_game, _manager).RebuildQueues();

            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                planet.GetManufacturingQueue();
            Assert.AreEqual(1, queue.Count);
            Assert.AreEqual(1, queue[ManufacturingType.Building].Count, "Only Building status");
            Assert.AreEqual("b1", queue[ManufacturingType.Building][0].InstanceID);
        }

        [Test]
        public void RebuildQueues_NoProducerPlanetID_SkipsItem()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            _game.GetFactions().Add(new Faction { InstanceID = "empire" });

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
            };
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);
            _game.AttachNode(planet, planetSector);

            Building itemNoProducer = new Building
            {
                InstanceID = "b1",
                OwnerInstanceID = "empire",
                ProducerPlanetID = null,
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 0,
                ProductionType = ManufacturingType.Building,
                BuildingType = BuildingType.Mine,
                ConstructionCost = 100,
            };

            _game.AttachNode(itemNoProducer, planet);

            ManufacturingCommands _manager = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game)
            );
            new ManufacturingObserver(_game, _manager).RebuildQueues();

            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                planet.GetManufacturingQueue();
            Assert.AreEqual(0, queue.Count, "Should skip null ProducerPlanetID");
        }

        [Test]
        public void RebuildQueues_InvalidProducerPlanetID_SkipsItem()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            _game.GetFactions().Add(new Faction { InstanceID = "empire" });

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 10,
            };
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            _game.AttachNode(planetSector, _game.Galaxy);
            _game.AttachNode(planet, planetSector);

            Building itemOrphan = new Building
            {
                InstanceID = "b1",
                OwnerInstanceID = "empire",
                ProducerPlanetID = "p999",
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 0,
                ProductionType = ManufacturingType.Building,
                BuildingType = BuildingType.Mine,
                ConstructionCost = 100,
            };

            _game.AttachNode(itemOrphan, planet);

            ManufacturingCommands _manager = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game)
            );
            new ManufacturingObserver(_game, _manager).RebuildQueues();

            Dictionary<ManufacturingType, List<IManufacturable>> queue =
                planet.GetManufacturingQueue();
            Assert.AreEqual(0, queue.Count, "Should skip invalid ProducerPlanetID");
        }

        [Test]
        public void Enqueue_CapitalShipValidShip_AttachesToFleetAtPlanet()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(fleet, planet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(anchor, fleet);

            CapitalShip ship = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, ship, fleet);

            Assert.AreEqual(2, fleet.GetChildren<CapitalShip>().Count, "Ship should be in fleet.");
            Assert.AreEqual("cs1", fleet.GetChildren<CapitalShip>()[1].InstanceID);
            Assert.AreEqual(ManufacturingStatus.Building, ship.ManufacturingStatus);

            CapitalShip found = _game.GetSceneNodeByInstanceID<CapitalShip>("cs1");
            Assert.IsNotNull(found, "Ship should be in the scene graph during production.");
        }

        [Test]
        public void Enqueue_CapitalShipPlanetDestination_ReturnsFalse()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            CapitalShip ship = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            bool result = mfg.Enqueue(planet, ship, planet);

            Assert.IsFalse(
                result,
                "Capital ship production requires an existing fleet destination."
            );
        }

        [Test]
        public void Enqueue_CapitalShipWithFleetDestination_JoinsFleet()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Fleet existingFleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(existingFleet, planet);
            CapitalShip existingShip = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(existingShip, existingFleet);

            CapitalShip newShip = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, newShip, existingFleet);

            List<Fleet> fleets = planet.GetChildren<Fleet>().ToList();
            Assert.AreEqual(1, fleets.Count, "Ship should join the explicitly specified fleet.");
            Assert.AreEqual(2, fleets[0].GetChildren<CapitalShip>().Count);
            Assert.AreEqual(ManufacturingStatus.Building, newShip.ManufacturingStatus);
        }

        [Test]
        public void Enqueue_CapitalShipPlanetDestinationWithFleetPresent_StillReturnsFalse()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Fleet existingFleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(existingFleet, planet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(anchor, existingFleet);

            CapitalShip newShip = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            bool result = mfg.Enqueue(planet, newShip, planet);

            Assert.IsFalse(
                result,
                "Capital ships must use the fleet destination overload, not the planet overload."
            );
            Assert.AreEqual(
                1,
                planet.GetChildren<Fleet>().Count,
                "No new fleet should be created."
            );
        }

        [Test]
        public void Enqueue_CapitalShipNoOwner_ReturnsFalse()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(fleet, planet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(anchor, fleet);

            CapitalShip ship = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = null,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            bool result = mfg.Enqueue(planet, ship, fleet);

            Assert.IsFalse(result, "Enqueueing a capital ship with no owner should fail.");
        }

        [Test]
        public void Enqueue_TwoCapitalShipsSameFleet_BothJoin()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(fleet, planet);
            CapitalShip anchor = new CapitalShip
            {
                InstanceID = "cs0",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
            };
            _game.AttachNode(anchor, fleet);

            CapitalShip ship1 = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };
            CapitalShip ship2 = new CapitalShip
            {
                InstanceID = "cs2",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, ship1, fleet);
            mfg.Enqueue(planet, ship2, fleet);

            Assert.AreEqual(
                3,
                fleet.GetChildren<CapitalShip>().Count,
                "Both ships should join the fleet."
            );
        }

        [Test]
        public void Enqueue_TwoCapitalShipsSameExplicitFleet_JoinSameFleet()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Fleet targetFleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(targetFleet, planet);

            CapitalShip ship1 = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };
            CapitalShip ship2 = new CapitalShip
            {
                InstanceID = "cs2",
                OwnerInstanceID = "empire",
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, ship1, targetFleet);
            mfg.Enqueue(planet, ship2, targetFleet);

            List<Fleet> fleets = planet.GetChildren<Fleet>().ToList();
            Assert.AreEqual(1, fleets.Count, "Both ships explicitly target the same fleet.");
            Assert.AreEqual(2, fleets[0].GetChildren<CapitalShip>().Count);
        }

        [Test]
        public void Enqueue_BuildingValidBuilding_ParentIsDestinationPlanet()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Building constructionYard = new Building
            {
                InstanceID = "cy1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(constructionYard, planet);

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");

            Building mine = new Building
            {
                InstanceID = "mine1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, mine, destPlanet);

            Assert.AreEqual(
                destPlanet,
                mine.GetParent(),
                "Building parent should be the destination planet."
            );
            Assert.AreEqual(ManufacturingStatus.Building, mine.ManufacturingStatus);
        }

        [Test]
        public void Enqueue_StarfighterValidFighter_ParentIsDestinationFleet()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");
            Fleet destFleet = EntityFactory.CreateFleet("f1", "empire");
            _game.AttachNode(destFleet, destPlanet);
            CapitalShip destShip = new CapitalShip
            {
                InstanceID = "cs1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 2,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(destShip, destFleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, fighter, destFleet);

            Assert.AreEqual(
                destShip,
                fighter.GetParent(),
                "Starfighter should be immediately attached to the destination capital ship."
            );
            Assert.AreEqual(ManufacturingStatus.Building, fighter.ManufacturingStatus);
        }

        [Test]
        public void Enqueue_RegimentValidRegiment_ParentIsDestinationPlanet()
        {
            GameConfig config = TestConfig.Create();
            GameRoot _game = TestGame.Create(config);
            Faction empire = new Faction { InstanceID = "empire" };
            _game.GetFactions().Add(empire);
            Planet planet = BuildShipyardPlanet(_game, "p1", "empire");

            Planet destPlanet = BuildShipyardPlanet(_game, "p2", "empire");

            Regiment regiment = new Regiment
            {
                InstanceID = "rg1",
                OwnerInstanceID = "empire",
                ConstructionCost = 100,
                BaseBuildSpeed = 1,
            };

            ManufacturingCommands mfg = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game),
                _movement
            );
            mfg.Enqueue(planet, regiment, destPlanet);

            Assert.AreEqual(
                destPlanet,
                regiment.GetParent(),
                "Regiment parent should be the destination planet."
            );
            Assert.AreEqual(ManufacturingStatus.Building, regiment.ManufacturingStatus);
        }

        [Test]
        public void QueueOrReplaceProduction_CapitalShips_CreatesOneDestinationFleet()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestShipyardPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            CapitalShip template = CreateOrderTestCapitalShipTemplate(
                "dreadnaught",
                "Dreadnaught",
                0
            );

            bool started = manager.QueueOrReplaceProduction(planet, template, planet, 2, "empire");

            Assert.IsTrue(started);
            List<Fleet> fleets = planet.GetChildren<Fleet>().ToList();
            Assert.AreEqual(1, fleets.Count);
            Assert.AreEqual(2, fleets[0].GetChildren<CapitalShip>().Count);
            Assert.AreEqual(2, planet.GetManufacturingQueue()[ManufacturingType.Ship].Count);
            Assert.AreSame(
                fleets[0].GetChildren<CapitalShip>()[0],
                planet.GetManufacturingQueue()[ManufacturingType.Ship][0]
            );
            Assert.AreSame(
                fleets[0].GetChildren<CapitalShip>()[1],
                planet.GetManufacturingQueue()[ManufacturingType.Ship][1]
            );
        }

        [Test]
        public void QueueOrReplaceProduction_OverflowingBatchMaintenance_RejectsEntireOrder()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestShipyardPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            CapitalShip template = CreateOrderTestCapitalShipTemplate(
                "dreadnaught",
                "Dreadnaught",
                1_073_741_824
            );

            bool started = manager.QueueOrReplaceProduction(planet, template, planet, 4, "empire");

            Assert.IsFalse(started);
            Assert.IsFalse(planet.GetManufacturingQueue().ContainsKey(ManufacturingType.Ship));
            Assert.IsEmpty(planet.GetChildren<Fleet>());
        }

        [Test]
        public void SetManufacturingOrder_OverflowingBatchMaintenance_RejectsEntireOrder()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestShipyardPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            CapitalShip template = CreateOrderTestCapitalShipTemplate(
                "dreadnaught",
                "Dreadnaught",
                1_073_741_824
            );

            bool set = manager.SetManufacturingOrder(planet, template, planet, 4, "empire");

            Assert.IsFalse(set);
            Assert.IsFalse(planet.GetManufacturingQueue().ContainsKey(ManufacturingType.Ship));
            Assert.IsEmpty(planet.GetChildren<Fleet>());
        }

        [Test]
        public void QueueOrReplaceProduction_VisiblePlanetSnapshots_UpdatesRegisteredPlanets()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestShipyardPlanet(game, "producer", "empire");
            Planet destination = CreateOrderTestPlanet(game, "destination", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            CapitalShip template = CreateOrderTestCapitalShipTemplate(
                "dreadnaught",
                "Dreadnaught",
                0
            );
            Planet producerView = new Planet { InstanceID = producer.InstanceID };
            Planet destinationView = new Planet { InstanceID = destination.InstanceID };

            bool started = manager.QueueOrReplaceProduction(
                producerView,
                template,
                destinationView,
                1,
                "empire"
            );

            Assert.IsTrue(started);
            Assert.AreEqual(1, producer.GetManufacturingQueue()[ManufacturingType.Ship].Count);
            Assert.AreEqual(1, destination.GetChildren<Fleet>().Count);
            Assert.IsFalse(
                producerView.GetManufacturingQueue().ContainsKey(ManufacturingType.Ship)
            );
            Assert.IsEmpty(destinationView.GetChildren<Fleet>());
        }

        [Test]
        public void ToggleManufacturingReservation_VisiblePlanetSnapshot_UpdatesRegisteredPlanet()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestShipyardPlanet(game, "producer", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Planet producerView = new Planet { InstanceID = producer.InstanceID };

            bool toggled = manager.ToggleManufacturingReservation(
                producerView,
                ManufacturingType.Ship,
                "empire"
            );

            Assert.IsTrue(toggled);
            Assert.IsTrue(producer.IsManufacturingReserved(ManufacturingType.Ship));
            Assert.IsFalse(producerView.IsManufacturingReserved(ManufacturingType.Ship));
        }

        [Test]
        public void QueueOrReplaceProduction_CapitalShipWithExistingFleets_AddsToFirstFleet()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestShipyardPlanet(game, "p1", "empire");
            Fleet firstFleet = EntityFactory.CreateFleet("first", "empire");
            Fleet secondFleet = EntityFactory.CreateFleet("second", "empire");
            game.AttachNode(firstFleet, planet);
            game.AttachNode(secondFleet, planet);
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            CapitalShip template = CreateOrderTestCapitalShipTemplate(
                "dreadnaught",
                "Dreadnaught",
                0
            );

            bool started = manager.QueueOrReplaceProduction(planet, template, planet, 1, "empire");

            Assert.IsTrue(started);
            Assert.AreEqual(2, planet.GetChildren<Fleet>().Count);
            Assert.AreEqual(1, firstFleet.GetChildren<CapitalShip>().Count);
            Assert.AreEqual(0, secondFleet.GetChildren<CapitalShip>().Count);
        }

        [Test]
        public void QueueOrReplaceProduction_SameProject_AppendsRequestedCopies()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building template = CreateOrderTestBuildingTemplate("mine");
            Assert.IsTrue(manager.QueueOrReplaceProduction(planet, template, planet, 2, "empire"));

            bool started = manager.QueueOrReplaceProduction(planet, template, planet, 1, "empire");

            Assert.IsTrue(started);
            List<IManufacturable> queue = planet.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            Assert.AreEqual(3, queue.Count);
            Assert.IsTrue(queue.All(item => item.GetTypeID() == "mine"));
        }

        [Test]
        public void SetManufacturingOrder_SameProductAndQuantity_PreservesEntireProductionLane()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building template = CreateOrderTestBuildingTemplate("mine");
            Assert.IsTrue(manager.QueueOrReplaceProduction(planet, template, planet, 2, "empire"));
            List<IManufacturable> originalItems = planet
                .GetManufacturingQueue()[ManufacturingType.Building]
                .ToList();
            originalItems[0].ManufacturingProgress = 4;

            bool set = manager.SetManufacturingOrder(planet, template, planet, 2, "empire");

            Assert.IsTrue(set);
            List<IManufacturable> queue = planet.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            CollectionAssert.AreEqual(originalItems, queue);
            Assert.AreEqual(4, queue[0].ManufacturingProgress);
            Assert.IsTrue(originalItems.All(item => ReferenceEquals(item.GetParent(), planet)));
        }

        [Test]
        public void SetManufacturingOrder_LowerQuantity_RemovesItemsFromQueueEnd()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building template = CreateOrderTestBuildingTemplate("mine");
            Assert.IsTrue(manager.QueueOrReplaceProduction(planet, template, planet, 3, "empire"));
            List<IManufacturable> originalItems = planet
                .GetManufacturingQueue()[ManufacturingType.Building]
                .ToList();
            originalItems[0].ManufacturingProgress = 4;

            bool set = manager.SetManufacturingOrder(planet, template, planet, 1, "empire");

            Assert.IsTrue(set);
            List<IManufacturable> queue = planet.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            Assert.AreEqual(1, queue.Count);
            Assert.AreSame(originalItems[0], queue[0]);
            Assert.AreEqual(4, queue[0].ManufacturingProgress);
            Assert.AreSame(planet, originalItems[0].GetParent());
            Assert.IsTrue(originalItems.Skip(1).All(item => item.GetParent() == null));
        }

        [Test]
        public void SetManufacturingOrder_HigherQuantity_AppendsOnlyAdditionalItems()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building template = CreateOrderTestBuildingTemplate("mine");
            Assert.IsTrue(manager.QueueOrReplaceProduction(planet, template, planet, 2, "empire"));
            List<IManufacturable> originalItems = planet
                .GetManufacturingQueue()[ManufacturingType.Building]
                .ToList();
            originalItems[0].ManufacturingProgress = 4;

            bool set = manager.SetManufacturingOrder(planet, template, planet, 4, "empire");

            Assert.IsTrue(set);
            List<IManufacturable> queue = planet.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            Assert.AreEqual(4, queue.Count);
            CollectionAssert.AreEqual(originalItems, queue.Take(2));
            Assert.IsTrue(queue.Skip(2).All(item => !originalItems.Contains(item)));
            Assert.AreEqual(4, queue[0].ManufacturingProgress);
            Assert.IsTrue(originalItems.All(item => ReferenceEquals(item.GetParent(), planet)));
        }

        [Test]
        public void SetManufacturingOrder_DifferentProduct_ReplacesEntireProductionLane()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building mines = CreateOrderTestBuildingTemplate("mine");
            Building refineries = CreateOrderTestBuildingTemplate("refinery");
            Assert.IsTrue(manager.QueueOrReplaceProduction(planet, mines, planet, 3, "empire"));
            List<IManufacturable> replacedItems = planet
                .GetManufacturingQueue()[ManufacturingType.Building]
                .ToList();

            bool set = manager.SetManufacturingOrder(planet, refineries, planet, 2, "empire");

            Assert.IsTrue(set);
            List<IManufacturable> queue = planet.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            Assert.AreEqual(2, queue.Count);
            Assert.IsTrue(queue.All(item => item.GetTypeID() == "refinery"));
            Assert.IsTrue(replacedItems.All(item => item.GetParent() == null));
        }

        [Test]
        public void QueueOrReplaceProduction_SoleShipTargetsSameFleet_KeepsFleetAndQueuesReplacement()
        {
            GameRoot game = CreateOrderTestGame();
            var (planet, manager, productionFleet, original, replacementTemplate) =
                CreateSingleShipOrder(game);
            Assert.IsTrue(
                new ManufacturingQueries(game).CanQueueOrReplaceProduction(
                    planet,
                    replacementTemplate,
                    productionFleet,
                    1,
                    "empire"
                )
            );

            bool set = manager.QueueOrReplaceProduction(
                planet,
                replacementTemplate,
                productionFleet,
                1,
                "empire"
            );

            Assert.IsTrue(set);
            Assert.AreSame(productionFleet, planet.GetChildren<Fleet>().Single());
            IManufacturable replacement = planet
                .GetManufacturingQueue()[ManufacturingType.Ship]
                .Single();
            Assert.AreNotSame(original, replacement);
            Assert.AreEqual("new-ship", replacement.GetTypeID());
            Assert.AreSame(productionFleet, replacement.GetParent());
            Assert.IsNull(original.GetParent());
        }

        [Test]
        public void QueueOrReplaceProduction_ChangingDestination_RemovesAbandonedFleet()
        {
            GameRoot game = CreateOrderTestGame();
            var (planet, manager, productionFleet, _, replacementTemplate) = CreateSingleShipOrder(
                game
            );
            Fleet destination = EntityFactory.CreateFleet("other", "empire");
            game.AttachNode(destination, planet);

            bool queued = manager.QueueOrReplaceProduction(
                planet,
                replacementTemplate,
                destination,
                1,
                "empire"
            );

            Assert.IsTrue(queued);
            Assert.IsNull(productionFleet.GetParent());
            Assert.AreSame(destination, planet.GetChildren<Fleet>().Single());
            Assert.AreSame(
                destination,
                planet.GetManufacturingQueue()[ManufacturingType.Ship].Single().GetParent()
            );
        }

        [Test]
        public void SetManufacturingOrder_CapitalShipReplacement_ReusesProductionFleet()
        {
            GameRoot game = CreateOrderTestGame();
            var (planet, manager, productionFleet, original, replacementTemplate) =
                CreateSingleShipOrder(game);
            bool set = manager.SetManufacturingOrder(
                planet,
                replacementTemplate,
                planet,
                1,
                "empire"
            );

            Assert.IsTrue(set);
            Assert.AreSame(productionFleet, planet.GetChildren<Fleet>().Single());
            IManufacturable replacement = planet
                .GetManufacturingQueue()[ManufacturingType.Ship]
                .Single();
            Assert.AreNotSame(original, replacement);
            Assert.AreEqual("new-ship", replacement.GetTypeID());
            Assert.AreSame(productionFleet, replacement.GetParent());
            Assert.IsNull(original.GetParent());
        }

        [Test]
        public void QueueOrReplaceProduction_FullDestination_ReusesOnlyTheCanceledProjectsSpace()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestConstructionPlanet(game, "producer", "empire");
            Planet destination = CreateOrderTestPlanet(game, "destination", "empire");
            destination.EnergyCapacity = 1;
            var queries = new ManufacturingQueries(game);
            var commands = new ManufacturingCommands(game, new FleetCommands(game), queries);
            Building mine = CreateOrderTestBuildingTemplate("mine");
            Building refinery = CreateOrderTestBuildingTemplate("refinery");
            refinery.BuildingType = BuildingType.Refinery;
            Assert.IsTrue(
                commands.QueueOrReplaceProduction(producer, mine, destination, 1, "empire")
            );

            Assert.IsFalse(
                queries.CanQueueOrReplaceProduction(producer, mine, destination, 1, "empire")
            );
            Assert.IsFalse(
                commands.QueueOrReplaceProduction(producer, refinery, destination, 2, "empire")
            );
            Assert.IsTrue(
                queries.CanSetManufacturingOrder(producer, refinery, destination, 1, "empire")
            );
            Assert.IsTrue(
                queries.CanQueueOrReplaceProduction(producer, refinery, destination, 1, "empire")
            );
            Assert.IsTrue(
                commands.QueueOrReplaceProduction(producer, refinery, destination, 1, "empire")
            );

            var replacement = producer.GetManufacturingQueue()[ManufacturingType.Building].Single();
            Assert.AreEqual("refinery", replacement.GetTypeID());
            Assert.AreSame(destination, replacement.GetParent());
        }

        [Test]
        public void QueueOrReplaceProduction_DifferentFullDestination_KeepsOriginalOrder()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestConstructionPlanet(game, "producer", "empire");
            Planet full = CreateOrderTestPlanet(game, "full", "empire");
            full.EnergyCapacity = 0;
            var queries = new ManufacturingQueries(game);
            var commands = new ManufacturingCommands(game, new FleetCommands(game), queries);
            Building mine = CreateOrderTestBuildingTemplate("mine");
            Building refinery = CreateOrderTestBuildingTemplate("refinery");
            refinery.BuildingType = BuildingType.Refinery;
            Assert.IsTrue(commands.QueueOrReplaceProduction(producer, mine, producer, 1, "empire"));

            Assert.IsFalse(
                queries.CanQueueOrReplaceProduction(producer, refinery, full, 1, "empire")
            );
            Assert.IsFalse(
                commands.QueueOrReplaceProduction(producer, refinery, full, 1, "empire")
            );

            var original = producer.GetManufacturingQueue()[ManufacturingType.Building].Single();
            Assert.AreEqual("mine", original.GetTypeID());
            Assert.AreSame(producer, original.GetParent());
        }

        [Test]
        public void QueueOrReplaceProduction_DifferentProject_ReplacesEntireProductionLane()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building mines = CreateOrderTestBuildingTemplate("mine");
            Building refineries = CreateOrderTestBuildingTemplate("refinery");
            Assert.IsTrue(manager.QueueOrReplaceProduction(planet, mines, planet, 3, "empire"));
            List<IManufacturable> replacedItems = planet
                .GetManufacturingQueue()[ManufacturingType.Building]
                .ToList();

            bool started = manager.QueueOrReplaceProduction(
                planet,
                refineries,
                planet,
                2,
                "empire"
            );

            Assert.IsTrue(started);
            List<IManufacturable> queue = planet.GetManufacturingQueue()[
                ManufacturingType.Building
            ];
            Assert.AreEqual(2, queue.Count);
            Assert.IsTrue(queue.All(item => item.GetTypeID() == "refinery"));
            Assert.IsTrue(replacedItems.All(item => item.GetParent() == null));
        }

        [Test]
        public void RetargetManufacturingDestination_QueuedLane_MovesEveryItem()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestConstructionPlanet(game, "producer", "empire");
            Planet destination = CreateOrderTestPlanet(game, "destination", "empire");
            FleetCommands fleetSystem = new FleetCommands(game);
            MovementCommands movementSystem = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                fleetSystem,
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                fleetSystem,
                new ManufacturingQueries(game),
                movementSystem
            );
            Building template = CreateOrderTestBuildingTemplate("mine");
            Assert.IsTrue(
                manager.QueueOrReplaceProduction(producer, template, producer, 2, "empire")
            );

            bool retargeted = manager.RetargetManufacturingDestination(
                producer,
                ManufacturingType.Building,
                destination,
                "empire"
            );

            Assert.IsTrue(retargeted);
            Assert.IsTrue(
                producer
                    .GetManufacturingQueue()[ManufacturingType.Building]
                    .OfType<ISceneNode>()
                    .All(item => ReferenceEquals(item.GetParent(), destination))
            );
        }

        [Test]
        public void QueueOrReplaceProduction_CapitalShipRejected_RemovesEmptyDestinationFleet()
        {
            GameRoot game = CreateOrderTestGame();
            Planet planet = CreateOrderTestShipyardPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            CapitalShip template = CreateOrderTestCapitalShipTemplate(
                "dreadnaught",
                "Dreadnaught",
                1
            );

            bool started = manager.QueueOrReplaceProduction(planet, template, planet, 1, "empire");

            Assert.IsFalse(started);
            Assert.AreEqual(0, planet.GetChildren<Fleet>().Count);
            Assert.IsFalse(planet.GetManufacturingQueue().ContainsKey(ManufacturingType.Ship));
        }

        [Test]
        public void QueueOrReplaceProduction_OrderExceedsDestinationCapacity_DoesNotQueuePartialOrder()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestConstructionPlanet(game, "p1", "empire");
            Planet destination = CreateOrderTestPlanet(game, "p2", "empire");
            destination.EnergyCapacity = 1;
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            Building template = CreateOrderTestBuildingTemplate("mine");

            bool started = manager.QueueOrReplaceProduction(
                producer,
                template,
                destination,
                2,
                "empire"
            );

            Assert.IsFalse(started);
            Assert.AreEqual(0, destination.GetChildren<Building>().Count);
            Assert.IsFalse(
                producer.GetManufacturingQueue().ContainsKey(ManufacturingType.Building)
            );
        }

        [Test]
        public void QueueOrReplaceProduction_SpecialForcesDestinationFleet_BoardsAvailableShip()
        {
            GameRoot game = CreateOrderTestGame();
            Planet producer = CreateOrderTestPlanet(game, "producer", "empire");
            game.AttachNode(
                new Building
                {
                    InstanceID = "training",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.TrainingFacility,
                    ProductionType = ManufacturingType.Troop,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                producer
            );
            Planet destination = CreateOrderTestPlanet(game, "destination", "empire");
            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, destination);
            game.AttachNode(ship, fleet);
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            SpecialForces template = new SpecialForces
            {
                TypeID = "special-forces",
                DisplayName = "Special forces",
                ConstructionCost = 10,
                MaintenanceCost = 0,
                BaseBuildSpeed = 1,
                ManufacturingFactionInstanceIDs = new List<string> { "empire" },
            };

            bool started = manager.QueueOrReplaceProduction(producer, template, fleet, 1, "empire");

            Assert.IsTrue(started);
            SpecialForces queued = producer
                .GetManufacturingQueue()[ManufacturingType.Troop]
                .OfType<SpecialForces>()
                .Single();
            Assert.AreSame(ship, queued.GetParent());
        }

        /// <summary>
        /// Creates tick processing with the fixture's movement service.
        /// </summary>
        /// <param name="commands">The manufacturing commands whose pending results are released.</param>
        /// <returns>The configured manufacturing tick processor.</returns>
        private ManufacturingTickProcessor CreateTickProcessor(ManufacturingCommands commands)
        {
            return new ManufacturingTickProcessor(commands, _movement);
        }

        /// <summary>
        /// Configures the current game to apply an AI manufacturing-speed modifier.
        /// </summary>
        /// <param name="speedPercent">The manufacturing speed percentage.</param>
        private void ConfigureManufacturingSpeed(int speedPercent)
        {
            GameConfig config = TestConfig.Create();
            config.DifficultyModifiers[GameDifficulty.Hard] = new DifficultyModifiers
            {
                ManufacturingSpeedPercent = speedPercent,
            };
            _game.SetConfig(config);
            _game.Summary.Difficulty = GameDifficulty.Hard;
        }

        /// <summary>
        /// Creates a queued building suitable for manufacturing-speed tests.
        /// </summary>
        /// <returns>The building to manufacture.</returns>
        private static Building CreateManufacturingSpeedTestItem()
        {
            return new Building
            {
                InstanceID = "MINE1",
                OwnerInstanceID = "EMPIRE",
                ConstructionCost = 10,
                BaseBuildSpeed = 10,
                ManufacturingStatus = ManufacturingStatus.Building,
                BuildingType = BuildingType.Mine,
            };
        }

        /// <summary>
        /// Builds shipyard planet.
        /// </summary>
        /// <param name="_game">The game.</param>
        /// <param name="planetId">The planet id.</param>
        /// <param name="factionId">The faction id.</param>
        /// <returns>The constructed shipyard planet.</returns>
        private Planet BuildShipyardPlanet(GameRoot _game, string planetId, string factionId)
        {
            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = $"{planetId}_sector",
                PositionX = 0,
                PositionY = 0,
            };
            _game.AttachNode(planetSector, _game.Galaxy);

            Planet planet = new Planet
            {
                InstanceID = planetId,
                OwnerInstanceID = factionId,
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
                EnergyCapacity = 10,
                NumRawResourceNodes = 100,
            };
            _game.AttachNode(planet, planetSector);

            Building _shipyard = new Building
            {
                InstanceID = $"{planetId}__shipyard",
                OwnerInstanceID = factionId,
                BuildingType = BuildingType.Shipyard,
                ProductionType = ManufacturingType.Ship,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(_shipyard, planet);

            Building trainingFacility = new Building
            {
                InstanceID = $"{planetId}_training",
                OwnerInstanceID = factionId,
                BuildingType = BuildingType.TrainingFacility,
                ProductionType = ManufacturingType.Troop,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(trainingFacility, planet);

            AddResourceSupply(_game, planet, factionId, 1);
            Faction faction = _game.GetFactionByOwnerInstanceID(factionId);
            faction.RefinedMaterialStockpile = Math.Max(faction.RefinedMaterialStockpile, 1000);

            return planet;
        }

        /// <summary>
        /// Adds resource supply.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="factionId">The faction id.</param>
        /// <param name="count">The count.</param>
        private void AddResourceSupply(GameRoot game, Planet planet, string factionId, int count)
        {
            for (int i = 0; i < count; i++)
            {
                game.AttachNode(
                    new Building
                    {
                        InstanceID = $"{planet.InstanceID}_resource_mine_{i}",
                        OwnerInstanceID = factionId,
                        BuildingType = BuildingType.Mine,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    planet
                );
                game.AttachNode(
                    new Building
                    {
                        InstanceID = $"{planet.InstanceID}_resource_refinery_{i}",
                        OwnerInstanceID = factionId,
                        BuildingType = BuildingType.Refinery,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    planet
                );
            }
        }

        /// <summary>
        /// Adds resource supply planet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planetId">The planet id.</param>
        /// <param name="factionId">The faction id.</param>
        private void AddResourceSupplyPlanet(GameRoot game, string planetId, string factionId)
        {
            PlanetSector planetSector = new PlanetSector { InstanceID = $"{planetId}_sector" };
            game.AttachNode(planetSector, game.Galaxy);
            Planet planet = new Planet
            {
                InstanceID = planetId,
                OwnerInstanceID = factionId,
                IsColonized = true,
                EnergyCapacity = 50,
                NumRawResourceNodes = 50,
            };
            game.AttachNode(planet, planetSector);
            AddResourceSupply(game, planet, factionId, 20);
        }

        /// <summary>
        /// Queues the only ship in a production fleet so replacement can leave the fleet empty.
        /// </summary>
        /// <param name="game">The campaign receiving the shipyard and order.</param>
        /// <returns>The production site, commands, fleet, queued ship and a different ship design.</returns>
        private static (
            Planet Planet,
            ManufacturingCommands Commands,
            Fleet Fleet,
            IManufacturable Original,
            CapitalShip Replacement
        ) CreateSingleShipOrder(GameRoot game)
        {
            Planet planet = CreateOrderTestShipyardPlanet(game, "p1", "empire");
            ManufacturingCommands manager = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game)
            );
            CapitalShip originalTemplate = CreateOrderTestCapitalShipTemplate(
                "old-ship",
                "Old Ship",
                0
            );
            CapitalShip replacementTemplate = CreateOrderTestCapitalShipTemplate(
                "new-ship",
                "New Ship",
                0
            );
            Assert.IsTrue(
                manager.QueueOrReplaceProduction(planet, originalTemplate, planet, 1, "empire")
            );
            Fleet productionFleet = planet.GetChildren<Fleet>().Single();
            IManufacturable original = planet
                .GetManufacturingQueue()[ManufacturingType.Ship]
                .Single();

            return (planet, manager, productionFleet, original, replacementTemplate);
        }

        /// <summary>
        /// Creates order test game.
        /// </summary>
        /// <returns>The created order test game.</returns>
        private static GameRoot CreateOrderTestGame()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            return game;
        }

        /// <summary>
        /// Creates order test shipyard planet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planetId">The planet id.</param>
        /// <param name="factionId">The faction id.</param>
        /// <returns>The created order test shipyard planet.</returns>
        private static Planet CreateOrderTestShipyardPlanet(
            GameRoot game,
            string planetId,
            string factionId
        )
        {
            Planet planet = CreateOrderTestPlanet(game, planetId, factionId);
            game.AttachNode(
                new Building
                {
                    InstanceID = $"{planetId}_shipyard",
                    OwnerInstanceID = factionId,
                    BuildingType = BuildingType.Shipyard,
                    ProductionType = ManufacturingType.Ship,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            return planet;
        }

        /// <summary>
        /// Creates order test construction planet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planetId">The planet id.</param>
        /// <param name="factionId">The faction id.</param>
        /// <returns>The created order test construction planet.</returns>
        private static Planet CreateOrderTestConstructionPlanet(
            GameRoot game,
            string planetId,
            string factionId
        )
        {
            Planet planet = CreateOrderTestPlanet(game, planetId, factionId);
            game.AttachNode(
                CreateOrderTestConstructionFacility($"{planetId}_construction", factionId, 1),
                planet
            );
            return planet;
        }

        /// <summary>
        /// Creates order test construction facility.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="factionId">The faction id.</param>
        /// <param name="processRate">The process rate.</param>
        /// <returns>The created order test construction facility.</returns>
        private static Building CreateOrderTestConstructionFacility(
            string instanceId,
            string factionId,
            int processRate
        )
        {
            return new Building
            {
                InstanceID = instanceId,
                OwnerInstanceID = factionId,
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = processRate,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }

        /// <summary>
        /// Creates order test planet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planetId">The planet id.</param>
        /// <param name="factionId">The faction id.</param>
        /// <returns>The created order test planet.</returns>
        private static Planet CreateOrderTestPlanet(
            GameRoot game,
            string planetId,
            string factionId
        )
        {
            PlanetSector planetSector = new PlanetSector { InstanceID = $"{planetId}_sector" };
            game.AttachNode(planetSector, game.Galaxy);
            Planet planet = new Planet
            {
                InstanceID = planetId,
                OwnerInstanceID = factionId,
                IsColonized = true,
                EnergyCapacity = 10,
                NumRawResourceNodes = 10,
            };
            game.AttachNode(planet, planetSector);
            return planet;
        }

        /// <summary>
        /// Creates order test capital ship template.
        /// </summary>
        /// <param name="typeId">The type id.</param>
        /// <param name="displayName">The display name.</param>
        /// <param name="maintenanceCost">The maintenance cost.</param>
        /// <returns>The created order test capital ship template.</returns>
        private static CapitalShip CreateOrderTestCapitalShipTemplate(
            string typeId,
            string displayName,
            int maintenanceCost
        )
        {
            return new CapitalShip
            {
                TypeID = typeId,
                DisplayName = displayName,
                ConstructionCost = 10,
                MaintenanceCost = maintenanceCost,
                BaseBuildSpeed = 1,
            };
        }

        /// <summary>
        /// Creates order test building template.
        /// </summary>
        /// <param name="typeId">The type id.</param>
        /// <returns>The created order test building template.</returns>
        private static Building CreateOrderTestBuildingTemplate(string typeId)
        {
            return new Building
            {
                TypeID = typeId,
                DisplayName = typeId,
                ConstructionCost = 10,
                MaintenanceCost = 0,
                BaseBuildSpeed = 1,
                BuildingType = BuildingType.Mine,
            };
        }

        /// <summary>
        /// Adds a completed manufacturing facility to the default producer.
        /// </summary>
        /// <param name="instanceId">The facility identifier.</param>
        /// <param name="manufacturingType">The production lane supplied by the facility.</param>
        private void AddProductionFacility(string instanceId, ManufacturingType manufacturingType)
        {
            _game.AttachNode(
                new Building
                {
                    InstanceID = instanceId,
                    OwnerInstanceID = _empire.InstanceID,
                    BuildingType =
                        manufacturingType == ManufacturingType.Troop
                            ? BuildingType.TrainingFacility
                            : BuildingType.Shipyard,
                    ProductionType = manufacturingType,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _coruscant
            );
        }

        /// <summary>
        /// Creates an owned uncolonized destination held by one stationary regiment.
        /// </summary>
        /// <returns>The attached destination planet.</returns>
        private Planet CreateOwnedUncolonizedDestination()
        {
            Planet destination = new Planet
            {
                InstanceID = "RIM_DESTINATION",
                OwnerInstanceID = _empire.InstanceID,
                IsColonized = false,
            };
            _game.AttachNode(destination, _coruscant.GetParent());
            _game.AttachNode(
                new Regiment
                {
                    InstanceID = "RIM_GARRISON",
                    OwnerInstanceID = _empire.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                destination
            );
            return destination;
        }
    }
}
