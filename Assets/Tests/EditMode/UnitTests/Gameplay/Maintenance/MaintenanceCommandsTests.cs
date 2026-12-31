using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Multiplayer;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class MaintenanceCommandsTests
    {
        [Test]
        public void ProcessTick_SavedRecoveredShortfall_NotifiesForNextEpisode()
        {
            GameRoot game = CreateGame();
            Faction faction = CreateFaction("owner", "Owner");
            game.GetFactions().Add(faction);
            PlanetSector sector = new() { InstanceID = "sector" };
            Planet planet = CreatePlanet("planet", "Planet", faction.InstanceID);
            planet.NumRawResourceNodes = 0;
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Regiment regiment = new()
            {
                InstanceID = "regiment",
                OwnerInstanceID = faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
            };
            game.AttachNode(regiment, planet);
            MaintenanceTickProcessor processor = new(new MaintenanceCommands(game, new FixedRNG()));
            Assert.That(
                processor.ProcessTick(game).OfType<MaintenanceRequiredResult>().Count(),
                Is.EqualTo(1)
            );

            GameConfig config = game.Config;
            game = SerializationHelper.Deserialize<GameRoot>(SerializationHelper.Serialize(game));
            game.SetConfig(config);
            game.RebuildSceneState();
            faction = game.GetFactions().Single();
            regiment = game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID);
            processor = new MaintenanceTickProcessor(new MaintenanceCommands(game, new FixedRNG()));
            regiment.MaintenanceCost = 0;
            processor.ProcessTick(game);
            Assert.That(faction.NextMaintenanceAutoscrapTick, Is.Null);
            regiment.MaintenanceCost = 1;
            game.CurrentTick++;

            Assert.That(
                processor.ProcessTick(game).OfType<MaintenanceRequiredResult>().Count(),
                Is.EqualTo(1)
            );
            Assert.That(
                faction.NextMaintenanceAutoscrapTick,
                Is.EqualTo(
                    game.CurrentTick + config.Production.MaintenanceShortfallAutoscrapInterval
                )
            );
        }

        [Test]
        public void ProcessTick_SavedShortfall_PreservesDueScrapPulseWithoutRepeatingNotification()
        {
            GameRoot game = CreateGame();
            game.CurrentTick = 10;
            Faction faction = CreateFaction("recovery-owner", "Owner");
            game.GetFactions().Add(faction);
            PlanetSector sector = new PlanetSector { InstanceID = "recovery-sector" };
            Planet planet = CreatePlanet("recovery-planet", "Planet", faction.InstanceID);
            planet.NumRawResourceNodes = 0;
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Regiment regiment = new Regiment
            {
                InstanceID = "recovery-scrap-unit",
                OwnerInstanceID = faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
                ConstructionCost = 1,
            };
            game.AttachNode(regiment, planet);
            MaintenanceCommands original = new MaintenanceCommands(game, new FixedRNG());
            new MaintenanceTickProcessor(original).ProcessTick(game);
            GameConfig config = game.Config;
            game = SerializationHelper.Deserialize<GameRoot>(SerializationHelper.Serialize(game));
            game.SetConfig(config);
            game.RebuildSceneState();
            MaintenanceCommands restored = new MaintenanceCommands(game, new FixedRNG());
            game.CurrentTick += config.Production.MaintenanceShortfallAutoscrapInterval;

            IReadOnlyList<GameResult> results = new MaintenanceTickProcessor(restored).ProcessTick(
                game
            );

            Assert.That(results.OfType<MaintenanceRequiredResult>(), Is.Empty);
            Assert.That(
                results.OfType<GameObjectAutoscrappedResult>().Single().DestroyedObject,
                Has.Property(nameof(Regiment.InstanceID)).EqualTo(regiment.InstanceID)
            );
            Assert.That(game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID), Is.Null);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ProcessTick_ReloadedOwnershipTransfer_SelectsSameRandomUnit(
            bool recovery,
            bool highestDraw
        )
        {
            GameRoot game = CreateGame();
            Faction owner = CreateFaction("owner", "Owner");
            Faction other = CreateFaction("other", "Other");
            game.GetFactions().AddRange(new[] { owner, other });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = CreatePlanet("planet", "Planet", owner.InstanceID);
            planet.NumRawResourceNodes = 0;
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Regiment first = new Regiment
            {
                InstanceID = "first",
                OwnerInstanceID = owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
                ConstructionCost = 1,
            };
            Regiment second = new Regiment
            {
                InstanceID = "second",
                OwnerInstanceID = owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
                ConstructionCost = 1,
            };
            game.AttachNode(first, planet);
            game.AttachNode(second, planet);
            GameDataCatalog catalog = TestGameData.Create(game.Config);
            using GameSession source = new GameSession(game, catalog);
            game.ChangeOwnership(first, other.InstanceID);
            game.ChangeOwnership(first, owner.InstanceID);
            owner.NextMaintenanceAutoscrapTick = game.CurrentTick;
            source.ExecuteCommandAsync(() => true).GetAwaiter().GetResult();
            GameSession restored;
            if (recovery)
            {
                MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(source);
                restored = new GameSession(
                    MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash),
                    catalog
                );
            }
            else
            {
                GameRoot saved = SerializationHelper.Deserialize<GameRoot>(
                    SerializationHelper.Serialize(game)
                );
                saved.SetConfig(game.Config);
                restored = new GameSession(saved, catalog);
            }
            using GameSession recovered = restored;
            IRandomNumberProvider random = highestDraw ? new MaximumRNG() : new FixedRNG();

            GameObjectAutoscrappedResult actual = new MaintenanceTickProcessor(
                new MaintenanceCommands(recovered.Game, random)
            )
                .ProcessTick(recovered.Game)
                .OfType<GameObjectAutoscrappedResult>()
                .Single();
            GameObjectAutoscrappedResult expected = new MaintenanceTickProcessor(
                new MaintenanceCommands(game, random)
            )
                .ProcessTick(game)
                .OfType<GameObjectAutoscrappedResult>()
                .Single();

            Assert.That(
                actual.DestroyedObject.InstanceID,
                Is.EqualTo(highestDraw ? second.InstanceID : first.InstanceID)
            );
            Assert.That(
                actual.DestroyedObject.InstanceID,
                Is.EqualTo(expected.DestroyedObject.InstanceID)
            );
        }

        [Test]
        public void TryScrap_LaterSelectionIsUnfinished_PreservesEarlierSelection()
        {
            GameRoot game = CreateGame();
            Faction owner = CreateFaction("owner", "Owner");
            game.GetFactions().Add(owner);
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = CreatePlanet("planet", "Planet", owner.InstanceID);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Building first = CreateMine("first", owner.InstanceID);
            Building second = CreateRefinery("second", owner.InstanceID);
            second.ManufacturingStatus = ManufacturingStatus.Building;
            game.AttachNode(first, planet);
            game.AttachNode(second, planet);
            MaintenanceCommands maintenance = new MaintenanceCommands(game, new FixedRNG());

            Assert.IsFalse(
                maintenance.TryScrap(new IManufacturable[] { first, second }, owner.InstanceID)
            );

            Assert.AreSame(first, game.GetSceneNodeByInstanceID<Building>(first.InstanceID));
        }

        [Test]
        public void TryScrap_MultipleUnits_NotifiesAfterAllRemovals()
        {
            GameRoot game = CreateGame();
            Faction owner = CreateFaction("owner", "Owner");
            game.GetFactions().Add(owner);
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = CreatePlanet("planet", "Planet", owner.InstanceID);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Building first = CreateMine("first", owner.InstanceID);
            Building second = CreateRefinery("second", owner.InstanceID);
            game.AttachNode(first, planet);
            game.AttachNode(second, planet);
            MaintenanceCommands maintenance = new MaintenanceCommands(game, new FixedRNG());
            int deliveries = 0;
            maintenance.ResultsProduced += results =>
            {
                deliveries++;
                Assert.IsNull(game.GetSceneNodeByInstanceID<Building>(first.InstanceID));
                Assert.IsNull(game.GetSceneNodeByInstanceID<Building>(second.InstanceID));
                CollectionAssert.AreEqual(
                    new[] { first, second },
                    results
                        .OfType<GameObjectScrappedResult>()
                        .Select(result => result.ScrappedObject)
                );
            };

            maintenance.TryScrap(new IManufacturable[] { first, second }, owner.InstanceID);

            Assert.AreEqual(1, deliveries);
        }

        [Test]
        public void TryScrap_Fleet_ScrapsEveryCapitalShipAndRemovesFleet()
        {
            GameConfig config = TestConfig.Create();
            config.Production.ScrapRefundDivisor = 2;
            GameRoot game = TestGame.Create(config);
            Faction owner = CreateFaction("owner", "Owner");
            game.GetFactions().Add(owner);
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = CreatePlanet("planet", "Planet", owner.InstanceID);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Fleet fleet = EntityFactory.CreateFleet("fleet", owner.InstanceID);
            CapitalShip first = new CapitalShip
            {
                InstanceID = "first-ship",
                OwnerInstanceID = owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                ConstructionCost = 10,
            };
            CapitalShip second = new CapitalShip
            {
                InstanceID = "second-ship",
                OwnerInstanceID = owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                ConstructionCost = 6,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(first, fleet);
            game.AttachNode(second, fleet);
            MaintenanceCommands maintenance = new MaintenanceCommands(game, new FixedRNG());
            IReadOnlyList<GameResult> produced = null;
            maintenance.ResultsProduced += results => produced = results;

            bool scrapped = maintenance.TryScrap(new ISceneNode[] { fleet }, owner.InstanceID);

            Assert.IsTrue(scrapped);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(first.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(second.InstanceID));
            CollectionAssert.AreEqual(
                new IGameEntity[] { first, second },
                produced.OfType<GameObjectScrappedResult>().Select(result => result.ScrappedObject)
            );
            Assert.AreEqual(8, owner.RefinedMaterialStockpile);
        }

        [TestCase(ManufacturingStatus.Building)]
        [TestCase(ManufacturingStatus.Delivering)]
        [TestCase(ManufacturingStatus.Complete)]
        public void TryScrap_FleetWithReinforcements_ScrapsOnlyPresentShips(
            ManufacturingStatus status
        )
        {
            GameRoot game = CreateGame();
            Faction owner = CreateFaction("owner", "Owner");
            game.GetFactions().Add(owner);
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = CreatePlanet("planet", "Planet", owner.InstanceID);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Fleet fleet = EntityFactory.CreateFleet("fleet", owner.InstanceID);
            CapitalShip complete = new CapitalShip
            {
                InstanceID = "complete-ship",
                OwnerInstanceID = owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            CapitalShip unfinished = new CapitalShip
            {
                InstanceID = "unfinished-ship",
                OwnerInstanceID = owner.InstanceID,
                ManufacturingStatus = status,
                ConstructionCost = 100,
                ProducerPlanetID = planet.InstanceID,
                ManufacturingProgress = 5,
                Movement =
                    status == ManufacturingStatus.Building
                        ? null
                        : TestMovement.Create(
                            transitTicks: 10,
                            ticksElapsed: 3,
                            destinationPlanetInstanceID: planet.InstanceID
                        ),
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(complete, fleet);
            game.AttachNode(unfinished, fleet);
            if (status == ManufacturingStatus.Building)
                planet.AddToManufacturingQueue(unfinished);
            MovementState journey = unfinished.Movement;
            MaintenanceCommands maintenance = new MaintenanceCommands(game, new FixedRNG());
            IReadOnlyList<GameResult> produced = null;
            maintenance.ResultsProduced += results => produced = results;

            bool scrapped = maintenance.TryScrap(new ISceneNode[] { fleet }, owner.InstanceID);

            Assert.IsTrue(scrapped);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(complete.InstanceID));
            Assert.AreSame(
                complete,
                produced.OfType<GameObjectScrappedResult>().Single().ScrappedObject
            );
            Assert.AreEqual(0, owner.RefinedMaterialStockpile);
            Assert.AreSame(planet.GetChildren<Fleet>().Single(), unfinished.GetParent());
            Assert.AreEqual(status, unfinished.ManufacturingStatus);
            Assert.AreSame(journey, unfinished.Movement);
            if (status == ManufacturingStatus.Building)
            {
                Assert.AreSame(
                    unfinished,
                    planet.GetManufacturingQueue()[ManufacturingType.Ship].Single()
                );
                Assert.AreEqual(5, unfinished.ManufacturingProgress);
            }
            Assert.AreSame(
                unfinished,
                game.GetSceneNodeByInstanceID<CapitalShip>(unfinished.InstanceID)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TryScrap_NoShipsPresent_RejectsWithoutRemovingFleet(bool fleetInTransit)
        {
            var scene = BuildCarrierScrapScene();
            Fleet fleet = scene.carrier.GetParentOfType<Fleet>();
            if (fleetInTransit)
                fleet.Movement = TestMovement.Create(transitTicks: 5);
            else
                scene.carrier.Movement = TestMovement.Create(transitTicks: 5);
            MaintenanceCommands maintenance = new MaintenanceCommands(scene.game, new FixedRNG());

            Assert.IsFalse(
                maintenance.TryScrap(new ISceneNode[] { fleet }, fleet.GetOwnerInstanceID())
            );
            Assert.AreSame(fleet, scene.game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID));
            Assert.AreSame(fleet, scene.carrier.GetParent());
        }

        [Test]
        public void TryScrap_FleetWithOfficer_RestoresOfficerAtLocalPlanet()
        {
            var scene = BuildCarrierScrapScene();
            Fleet fleet = (Fleet)scene.carrier.GetParent();

            bool scrapped = scene.maintenance.TryScrap(
                new ISceneNode[] { fleet },
                scene.owner.InstanceID
            );

            Assert.IsTrue(scrapped);
            Assert.IsNull(scene.game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID, true));
            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<CapitalShip>(
                    scene.carrier.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(
                scene.officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(
                    scene.officer.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.origin, scene.officer.GetParent());
            Assert.IsNull(scene.officer.Movement);
        }

        [Test]
        public void TryScrap_ListenerThrows_PropagatesAfterRemoval()
        {
            GameRoot game = CreateGame();
            Faction owner = CreateFaction("owner", "Owner");
            game.GetFactions().Add(owner);
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = CreatePlanet("planet", "Planet", owner.InstanceID);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Building building = CreateMine("mine", owner.InstanceID);
            game.AttachNode(building, planet);
            MaintenanceCommands maintenance = new MaintenanceCommands(game, new FixedRNG());
            InvalidOperationException failure = new InvalidOperationException("listener failure");
            maintenance.ResultsProduced += _ => throw failure;

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    maintenance.TryScrap(new IManufacturable[] { building }, owner.InstanceID)
                )
            );

            Assert.IsNull(game.GetSceneNodeByInstanceID<Building>(building.InstanceID));
        }

        [Test]
        public void TryScrap_CapitalShipWithOfficer_RestoresOfficerAtLocalPlanet()
        {
            var scene = BuildCarrierScrapScene();

            bool scrapped = scene.maintenance.TryScrap(
                new IManufacturable[] { scene.carrier },
                scene.owner.InstanceID
            );

            Assert.IsTrue(scrapped);
            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<CapitalShip>(scene.carrier.InstanceID, true)
            );
            Assert.AreSame(
                scene.officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(scene.officer.InstanceID, true)
            );
            Assert.AreSame(scene.origin, scene.officer.GetParent());
            Assert.AreNotSame(scene.nearestDestination, scene.officer.GetParent());
            Assert.AreNotSame(scene.fartherDestination, scene.officer.GetParent());
            Assert.IsNull(scene.officer.Movement);
        }

        [Test]
        public void TryScrap_CapitalShipWithInactiveOfficer_RelocatesOfficerWithoutActivating()
        {
            var scene = BuildCarrierScrapScene();
            scene.officer.IsEnabled = false;

            bool scrapped = scene.maintenance.TryScrap(
                new IManufacturable[] { scene.carrier },
                scene.owner.InstanceID
            );

            Assert.IsTrue(scrapped);
            Assert.AreSame(
                scene.officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(
                    scene.officer.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.origin, scene.officer.GetParent());
            Assert.IsNull(scene.officer.Movement);
            Assert.IsFalse(scene.officer.IsEnabled);
        }

        [Test]
        public void TryScrap_CapitalShipWithCompletedFighter_DestroysFighter()
        {
            var scene = BuildCarrierScrapScene();
            scene.carrier.StarfighterCapacity = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("scrap-fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.game.AttachNode(fighter, scene.carrier);

            bool scrapped = scene.maintenance.TryScrap(
                new IManufacturable[] { scene.carrier },
                scene.owner.InstanceID
            );

            Assert.IsTrue(scrapped);
            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Starfighter>(
                    fighter.InstanceID,
                    includeDisabled: true
                )
            );
        }

        [Test]
        public void TryScrap_LastDefendingCapitalShip_ReportsBlockadeStart()
        {
            var scene = BuildCarrierScrapScene();
            Faction opponent = CreateFaction("alliance", "Alliance");
            scene.game.GetFactions().Add(opponent);
            Fleet blockadingFleet = EntityFactory.CreateFleet(
                "blockading-fleet",
                opponent.InstanceID
            );
            CapitalShip blockadingShip = new CapitalShip
            {
                InstanceID = "blockading-ship",
                OwnerInstanceID = opponent.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            scene.game.AttachNode(blockadingFleet, scene.origin);
            scene.game.AttachNode(blockadingShip, blockadingFleet);
            List<BlockadeChangedResult> observed = new List<BlockadeChangedResult>();
            using IDisposable observation = scene.resultBus.Observe<BlockadeChangedResult>(
                observed.AddRange
            );

            bool scrapped = scene.maintenance.TryScrap(
                new IManufacturable[] { scene.carrier },
                scene.owner.InstanceID
            );

            Assert.IsTrue(scrapped);
            Assert.IsTrue(BlockadeQueries.IsBlockaded(scene.game, scene.origin));
            BlockadeChangedResult blockade = observed.Single();
            Assert.AreSame(scene.origin, blockade.Planet);
            Assert.AreSame(blockadingFleet, blockade.BlockadingFleet);
            Assert.IsTrue(blockade.Blockaded);
        }

        [Test]
        public void TryScrap_LastDefendingPlanetaryFighter_ReportsBlockadeStart()
        {
            var scene = BuildCarrierScrapScene();
            scene.game.DeleteNode(scene.carrier.GetParent());
            Faction opponent = CreateFaction("alliance", "Alliance");
            scene.game.GetFactions().Add(opponent);
            Fleet blockadingFleet = EntityFactory.CreateFleet(
                "fighter-blockade",
                opponent.InstanceID
            );
            scene.game.AttachNode(blockadingFleet, scene.origin);
            scene.game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "fighter-blockading-ship",
                    OwnerInstanceID = opponent.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                blockadingFleet
            );
            Starfighter fighter = new()
            {
                InstanceID = "scrapped-defender",
                OwnerInstanceID = scene.owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            scene.game.AttachNode(fighter, scene.origin);
            List<BlockadeChangedResult> observed = new();
            using IDisposable observation = scene.resultBus.Observe<BlockadeChangedResult>(
                observed.AddRange
            );
            Assert.IsFalse(BlockadeQueries.IsBlockaded(scene.game, scene.origin));

            bool scrapped = scene.maintenance.TryScrap(
                new IManufacturable[] { fighter },
                scene.owner.InstanceID
            );

            Assert.IsTrue(scrapped);
            Assert.IsNull(scene.game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.IsTrue(BlockadeQueries.IsBlockaded(scene.game, scene.origin));
            BlockadeChangedResult blockade = observed.Single();
            Assert.AreSame(scene.origin, blockade.Planet);
            Assert.AreSame(blockadingFleet, blockade.BlockadingFleet);
            Assert.IsTrue(blockade.Blockaded);
        }

        [Test]
        public void TryScrap_CapitalShipWithRegimentAndAvailableCarrier_DestroysRegiment()
        {
            GameConfig config = new GameConfig();
            config.Production.ScrapRefundDivisor = 1;
            var scene = BuildCarrierScrapScene(config);
            Fleet fleet = (Fleet)scene.carrier.GetParent();
            CapitalShip availableCarrier = new CapitalShip
            {
                InstanceID = "scrap-available-carrier",
                OwnerInstanceID = scene.owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                RegimentCapacity = 1,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
            };
            Regiment regiment = EntityFactory.CreateRegiment(
                "scrap-regiment",
                scene.owner.InstanceID
            );
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            scene.carrier.RegimentCapacity = 1;
            scene.game.AttachNode(availableCarrier, fleet);
            scene.game.AttachNode(regiment, scene.carrier);

            bool scrapped = scene.maintenance.TryScrap(
                new IManufacturable[] { scene.carrier },
                scene.owner.InstanceID
            );

            Assert.IsTrue(scrapped);
            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Regiment>(
                    regiment.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.IsEmpty(availableCarrier.GetChildren<Regiment>(includeDisabled: true));
        }

        [Test]
        public void TryScrap_CapitalShipWithSpecialForcesAndAvailableCarrier_DestroysSpecialForces()
        {
            GameConfig config = new GameConfig();
            config.Production.ScrapRefundDivisor = 1;
            var scene = BuildCarrierScrapScene(config);
            Fleet fleet = (Fleet)scene.carrier.GetParent();
            CapitalShip availableCarrier = new CapitalShip
            {
                InstanceID = "scrap-available-carrier",
                OwnerInstanceID = scene.owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
            };
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "scrap-special-forces",
                OwnerInstanceID = scene.owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            scene.game.AttachNode(availableCarrier, fleet);
            scene.game.AttachNode(specialForces, scene.carrier);

            bool scrapped = scene.maintenance.TryScrap(
                new IManufacturable[] { scene.carrier },
                scene.owner.InstanceID
            );

            Assert.IsTrue(scrapped);
            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<SpecialForces>(
                    specialForces.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.IsEmpty(availableCarrier.GetChildren<SpecialForces>(includeDisabled: true));
        }

        [Test]
        public void Constructor_WithNullGame_ThrowsArgumentNullException()
        {
            ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
                new MaintenanceCommands(null, new FixedRNG())
            );

            Assert.AreEqual("game", exception.ParamName);
        }

        [Test]
        public void ProcessTick_NoShortfall_DoesNotScrap()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);

            PlanetSector sector = new PlanetSector { InstanceID = "s1", DisplayName = "Sector" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);
            game.AttachNode(CreateMine("mine1", "empire"), planet);
            game.AttachNode(CreateRefinery("ref1", "empire"), planet);

            Regiment regiment = new Regiment
            {
                InstanceID = "r1",
                DisplayName = "Stormtroopers",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
                ConstructionCost = 1,
            };
            game.AttachNode(regiment, planet);

            FixedRNG rng = new FixedRNG();
            MaintenanceCommands system2 = new MaintenanceCommands(game, rng);

            new MaintenanceTickProcessor(system2).ProcessTick(game);

            Assert.IsNotNull(game.GetSceneNodeByInstanceID<Regiment>("r1"));
        }

        [Test]
        public void ProcessTick_HardAiMaintenanceBonus_PreventsBaseCapacityShortfall()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);
            game.Summary = new GameSummary { Difficulty = GameDifficulty.Hard };
            game.SetFactionController(empire.InstanceID, "EMPIRE-AI", PlayerControllerType.AI);
            game.Config.DifficultyModifiers[GameDifficulty.Hard] = new DifficultyModifiers
            {
                MaintenanceCapacityPercent = 150,
            };
            PlanetSector sector = new PlanetSector { InstanceID = "s1" };
            Planet planet = CreatePlanet("p1", "Coruscant", empire.InstanceID);
            planet.NumRawResourceNodes = 1;
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(CreateMine("mine", empire.InstanceID), planet);
            game.AttachNode(CreateRefinery("refinery", empire.InstanceID), planet);
            game.AttachNode(
                new Regiment
                {
                    InstanceID = "regiment",
                    OwnerInstanceID = empire.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaintenanceCost = 60,
                },
                planet
            );
            MaintenanceCommands maintenance = new MaintenanceCommands(game, new FixedRNG());

            IReadOnlyList<GameResult> results = new MaintenanceTickProcessor(
                maintenance
            ).ProcessTick(game);

            Assert.IsFalse(results.OfType<MaintenanceRequiredResult>().Any());
            Assert.IsNotNull(game.GetSceneNodeByInstanceID<Regiment>("regiment"));
        }

        [Test]
        public void ProcessTick_Shortfall_AfterAutoscrapInterval_ScrapsOneUnit()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);

            PlanetSector sector = new PlanetSector { InstanceID = "s1", DisplayName = "Sector" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            planet.NumRawResourceNodes = 0;
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);

            Regiment regiment1 = new Regiment
            {
                InstanceID = "r1",
                DisplayName = "Stormtroopers",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
                ConstructionCost = 7,
            };
            Regiment regiment2 = new Regiment
            {
                InstanceID = "r2",
                DisplayName = "Snowtroopers",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
                ConstructionCost = 1,
            };
            game.AttachNode(regiment1, planet);
            game.AttachNode(regiment2, planet);

            FixedRNG rng = new FixedRNG();
            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, rng);

            IReadOnlyList<GameResult> firstResults = new MaintenanceTickProcessor(
                maintenanceSystem
            ).ProcessTick(game);
            game.CurrentTick = game.Config.Production.MaintenanceShortfallAutoscrapInterval;
            IReadOnlyList<GameResult> secondResults = new MaintenanceTickProcessor(
                maintenanceSystem
            ).ProcessTick(game);

            Assert.IsNull(game.GetSceneNodeByInstanceID<Regiment>(regiment1.InstanceID));
            Assert.IsNotNull(game.GetSceneNodeByInstanceID<Regiment>("r2"));
            Assert.IsFalse(firstResults.OfType<GameObjectAutoscrappedResult>().Any());
            Assert.IsTrue(secondResults.OfType<GameObjectAutoscrappedResult>().Any());
            Assert.AreSame(
                planet,
                secondResults.OfType<PlanetGarrisonChangedResult>().Single().Planet
            );
            Assert.AreEqual(3, empire.RefinedMaterialStockpile);
            MaintenanceRequiredResult shortfall = firstResults
                .OfType<MaintenanceRequiredResult>()
                .FirstOrDefault();
            Assert.IsNotNull(shortfall);
            Assert.AreEqual(empire, shortfall.Faction);
            Assert.Greater(shortfall.Amount, 0);
        }

        [Test]
        public void ProcessTick_AutoscrappedCapitalShipWithOfficer_RestoresOfficerAtLocalPlanet()
        {
            var scene = BuildCarrierScrapScene();
            IReadOnlyList<GameResult> initialResults = new MaintenanceTickProcessor(
                scene.maintenance
            ).ProcessTick(scene.game);
            scene.resultBus.Publish(initialResults);
            scene.game.CurrentTick = scene
                .game
                .Config
                .Production
                .MaintenanceShortfallAutoscrapInterval;

            IReadOnlyList<GameResult> autoscrapResults = new MaintenanceTickProcessor(
                scene.maintenance
            ).ProcessTick(scene.game);
            scene.resultBus.Publish(autoscrapResults);

            Assert.AreSame(
                scene.carrier,
                autoscrapResults.OfType<GameObjectAutoscrappedResult>().Single().DestroyedObject
            );
            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<CapitalShip>(scene.carrier.InstanceID, true)
            );
            Assert.AreSame(
                scene.officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(scene.officer.InstanceID, true)
            );
            Assert.AreSame(scene.origin, scene.officer.GetParent());
            Assert.AreNotSame(scene.nearestDestination, scene.officer.GetParent());
            Assert.AreNotSame(scene.fartherDestination, scene.officer.GetParent());
            Assert.IsNull(scene.officer.Movement);
        }

        [Test]
        public void ProcessTick_AutoscrappedCapitalShipWithInactiveOfficer_RelocatesOfficerWithoutActivating()
        {
            var scene = BuildCarrierScrapScene();
            scene.officer.IsEnabled = false;
            IReadOnlyList<GameResult> initialResults = new MaintenanceTickProcessor(
                scene.maintenance
            ).ProcessTick(scene.game);
            scene.resultBus.Publish(initialResults);
            scene.game.CurrentTick = scene
                .game
                .Config
                .Production
                .MaintenanceShortfallAutoscrapInterval;

            IReadOnlyList<GameResult> autoscrapResults = new MaintenanceTickProcessor(
                scene.maintenance
            ).ProcessTick(scene.game);
            scene.resultBus.Publish(autoscrapResults);

            Assert.AreSame(
                scene.carrier,
                autoscrapResults.OfType<GameObjectAutoscrappedResult>().Single().DestroyedObject
            );
            Assert.AreSame(
                scene.officer,
                scene.game.GetSceneNodeByInstanceID<Officer>(
                    scene.officer.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(scene.origin, scene.officer.GetParent());
            Assert.IsNull(scene.officer.Movement);
            Assert.IsFalse(scene.officer.IsEnabled);
        }

        [Test]
        public void ProcessTick_AutoscrappedCapitalShipWithCompletedFighter_DestroysFighter()
        {
            var scene = BuildCarrierScrapScene();
            scene.carrier.StarfighterCapacity = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("autoscrap-fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.ConstructionCost = 0;
            fighter.MaintenanceCost = 0;
            scene.game.AttachNode(fighter, scene.carrier);
            IReadOnlyList<GameResult> initialResults = new MaintenanceTickProcessor(
                scene.maintenance
            ).ProcessTick(scene.game);
            scene.resultBus.Publish(initialResults);
            scene.game.CurrentTick = scene
                .game
                .Config
                .Production
                .MaintenanceShortfallAutoscrapInterval;

            IReadOnlyList<GameResult> autoscrapResults = new MaintenanceTickProcessor(
                scene.maintenance
            ).ProcessTick(scene.game);
            scene.resultBus.Publish(autoscrapResults);

            Assert.AreSame(
                scene.carrier,
                autoscrapResults.OfType<GameObjectAutoscrappedResult>().Single().DestroyedObject
            );
            Assert.IsNull(
                scene.game.GetSceneNodeByInstanceID<Starfighter>(
                    fighter.InstanceID,
                    includeDisabled: true
                )
            );
        }

        [Test]
        public void ProcessTick_Shortfall_BeforeAutoscrapInterval_DoesNotScrapAgain()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);

            PlanetSector sector = new PlanetSector { InstanceID = "s1", DisplayName = "Sector" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            planet.NumRawResourceNodes = 0;
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);

            Regiment regiment1 = new Regiment
            {
                InstanceID = "r1",
                DisplayName = "Stormtroopers",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
                ConstructionCost = 1,
            };
            Regiment regiment2 = new Regiment
            {
                InstanceID = "r2",
                DisplayName = "Snowtroopers",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
                ConstructionCost = 1,
            };
            game.AttachNode(regiment1, planet);
            game.AttachNode(regiment2, planet);

            FixedRNG rng = new FixedRNG();
            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, rng);

            new MaintenanceTickProcessor(maintenanceSystem).ProcessTick(game);
            game.CurrentTick = 1;
            new MaintenanceTickProcessor(maintenanceSystem).ProcessTick(game);

            int remaining =
                (game.GetSceneNodeByInstanceID<Regiment>("r1") != null ? 1 : 0)
                + (game.GetSceneNodeByInstanceID<Regiment>("r2") != null ? 1 : 0);
            Assert.AreEqual(2, remaining);
        }

        [Test]
        public void ProcessTick_Shortfall_ContinuesScrappingWhileOverCapacity()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);

            PlanetSector sector = new PlanetSector { InstanceID = "s1", DisplayName = "Sector" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            planet.NumRawResourceNodes = 0;
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);

            for (int i = 0; i < 3; i++)
            {
                Regiment regiment = new Regiment
                {
                    InstanceID = $"r{i}",
                    DisplayName = $"Stormtroopers {i}",
                    OwnerInstanceID = "empire",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaintenanceCost = 1,
                    ConstructionCost = 1,
                };
                game.AttachNode(regiment, planet);
            }

            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, new FixedRNG());

            new MaintenanceTickProcessor(maintenanceSystem).ProcessTick(game);
            game.CurrentTick = game.Config.Production.MaintenanceShortfallAutoscrapInterval;
            new MaintenanceTickProcessor(maintenanceSystem).ProcessTick(game);
            game.CurrentTick = game.Config.Production.MaintenanceShortfallAutoscrapInterval * 2;
            new MaintenanceTickProcessor(maintenanceSystem).ProcessTick(game);

            int remaining = Enumerable
                .Range(0, 3)
                .Count(index => game.GetSceneNodeByInstanceID<Regiment>($"r{index}") != null);

            Assert.AreEqual(1, remaining);
        }

        [Test]
        public void ProcessTick_UnitUnderConstruction_DoesNotScrap()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);

            PlanetSector sector = new PlanetSector { InstanceID = "s1", DisplayName = "Sector" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            planet.NumRawResourceNodes = 0;
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);

            Regiment regiment = new Regiment
            {
                InstanceID = "r1",
                DisplayName = "Stormtroopers",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Building,
                MaintenanceCost = 1,
                ConstructionCost = 10,
            };
            game.AttachNode(regiment, planet);

            FixedRNG rng = new FixedRNG();
            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, rng);

            IReadOnlyList<GameResult> firstResults = new MaintenanceTickProcessor(
                maintenanceSystem
            ).ProcessTick(game);
            game.CurrentTick = game.Config.Production.MaintenanceShortfallAutoscrapInterval;
            IReadOnlyList<GameResult> secondResults = new MaintenanceTickProcessor(
                maintenanceSystem
            ).ProcessTick(game);

            Assert.IsNotNull(game.GetSceneNodeByInstanceID<Regiment>("r1"));
            Assert.IsTrue(firstResults.OfType<MaintenanceRequiredResult>().Any());
            Assert.IsFalse(secondResults.OfType<GameObjectAutoscrappedResult>().Any());
        }

        [Test]
        public void ProcessTick_UnitUnderConstruction_ReservesMaintenance()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);

            PlanetSector sector = new PlanetSector { InstanceID = "s1", DisplayName = "Sector" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            planet.NumRawResourceNodes = 0;
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);

            Regiment regiment = new Regiment
            {
                InstanceID = "r1",
                DisplayName = "Stormtroopers",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Building,
                MaintenanceCost = 3,
                ConstructionCost = 10,
            };
            game.AttachNode(regiment, planet);

            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, new FixedRNG());

            IReadOnlyList<GameResult> results = new MaintenanceTickProcessor(
                maintenanceSystem
            ).ProcessTick(game);

            MaintenanceRequiredResult shortfall = results
                .OfType<MaintenanceRequiredResult>()
                .Single();
            Assert.AreEqual(3, shortfall.Amount);
            Assert.IsNotNull(game.GetSceneNodeByInstanceID<Regiment>("r1"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_FighterOnFirstDelivery_ScrapsSelectedFighterOnlyOnArrival(
            bool carrierCostsMaintenance
        )
        {
            var scene = BuildCarrierScrapScene();
            GameRoot game = scene.game;
            Planet producer = scene.nearestDestination;
            string owner = scene.owner.InstanceID;
            scene.carrier.MaintenanceCost = carrierCostsMaintenance ? 1 : 0;
            scene.carrier.StarfighterCapacity = 1;
            scene.owner.RefinedMaterialStockpile = 10;
            Building mine = CreateMine("mine", owner);
            game.AttachNode(mine, producer);
            game.AttachNode(CreateRefinery("refinery", owner), producer);
            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = owner,
                    BuildingType = BuildingType.Shipyard,
                    ProductionType = ManufacturingType.Ship,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                producer
            );
            using GameSession session = new(game, TestGameData.Create(game.Config));
            var manufacturing = session.GetService<ManufacturingCommands>();
            var movement = session.GetService<MovementCommands>();
            // The fixed draw selects the fighter before the carrier in ordinal ID order.
            var fighter = EntityFactory.CreateStarfighter("fighter", owner);
            fighter.ConstructionCost = 1;
            fighter.BaseBuildSpeed = 1;
            fighter.MaintenanceCost = 1;
            Assert.IsTrue(manufacturing.Enqueue(producer, fighter, scene.carrier));
            new ManufacturingTickProcessor(manufacturing, movement).ProcessTick(game);
            Assert.AreEqual(ManufacturingStatus.Delivering, fighter.ManufacturingStatus);
            int travelTicks = fighter.Movement.TicksRemaining();

            game.DeleteNode(mine);
            scene.owner.NextMaintenanceAutoscrapTick = game.CurrentTick;
            var maintenance = new MaintenanceTickProcessor(scene.maintenance);
            var results = session.Results.Publish(maintenance.ProcessTick(game));
            Assert.IsTrue(fighter.IsAutoscrapRequested);
            Assert.IsEmpty(results.OfType<GameObjectAutoscrappedResult>());

            var ticker = new MovementTickProcessor(movement);
            int arrivalTick = game.CurrentTick + travelTicks;
            while (game.CurrentTick < arrivalTick)
            {
                game.CurrentTick++;
                results.AddRange(session.Results.Publish(ticker.ProcessTick(game)));
            }
            var loss = results.OfType<GameObjectAutoscrappedResult>().Single();
            Assert.AreSame(fighter, loss.DestroyedObject);
            Assert.AreEqual(arrivalTick, loss.Tick);
            Assert.IsFalse(
                results
                    .OfType<GameObjectDeployedResult>()
                    .Any(result => result.GameObject == fighter)
            );
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
        }

        [TestCase(false, false, ManufacturingStatus.Complete)]
        [TestCase(false, true, ManufacturingStatus.Delivering)]
        [TestCase(true, false, ManufacturingStatus.Delivering)]
        [TestCase(true, true, ManufacturingStatus.Complete)]
        public void ProcessTick_CarrierScrappedAsReinforcementArrives_CompletesLocalDiversionImmediately(
            bool regiment,
            bool hasSpareCarrier,
            ManufacturingStatus status
        )
        {
            var scene = BuildCarrierScrapScene();
            scene.carrier.StarfighterCapacity = 1;
            scene.carrier.RegimentCapacity = 1;
            scene.carrier.IsAutoscrapRequested = true;
            Fleet fleet = scene.carrier.GetParentOfType<Fleet>();
            fleet.Movement = TestMovement.Create(transitTicks: 1);
            ContainerNode destination = scene.origin;
            if (hasSpareCarrier)
                destination = AddSpareCarrier(scene.game, fleet);

            IManufacturable unit = regiment
                ? EntityFactory.CreateRegiment("inbound", scene.owner.InstanceID)
                : EntityFactory.CreateStarfighter("inbound", scene.owner.InstanceID);
            unit.ManufacturingStatus = status;
            unit.Movement = TestMovement.Create(
                transitTicks: 1,
                previousLocationInstanceID: scene.nearestDestination.InstanceID,
                destinationPlanetInstanceID: scene.origin.InstanceID
            );
            scene.game.AttachNode(unit, scene.carrier);
            using GameSession session = new(scene.game, TestGameData.Create(scene.game.Config));
            var movement = new MovementTickProcessor(session.GetService<MovementCommands>());

            scene.game.CurrentTick++;
            var results = session.Results.Publish(movement.ProcessTick(scene.game));

            Assert.AreSame(
                unit,
                scene.game.GetSceneNodeByInstanceID<IManufacturable>(unit.InstanceID)
            );
            Assert.AreSame(destination, unit.GetParent());
            Assert.IsNull(unit.Movement);
            Assert.AreEqual(ManufacturingStatus.Complete, unit.ManufacturingStatus);
            Assert.AreEqual(
                1,
                results.OfType<UnitArrivedResult>().Count(result => result.Unit == unit)
            );
            Assert.AreEqual(
                status == ManufacturingStatus.Delivering ? 1 : 0,
                results
                    .OfType<GameObjectDeployedResult>()
                    .Count(result => result.GameObject == unit)
            );
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void ProcessTick_CarrierScrappedAsPersonnelArrive_CompletesLocalDiversionOnce(
            bool withOfficer,
            bool withTeam
        )
        {
            var scene = BuildCarrierScrapScene();
            Fleet fleet = scene.carrier.GetParentOfType<Fleet>();
            CapitalShip spare = AddSpareCarrier(scene.game, fleet);
            fleet.Movement = TestMovement.Create(transitTicks: 1);
            scene.carrier.IsAutoscrapRequested = true;
            var party = new List<IMovable>();
            if (withOfficer)
                party.Add(scene.officer);
            if (withTeam)
            {
                var team = new SpecialForces
                {
                    InstanceID = "team",
                    OwnerInstanceID = scene.owner.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                scene.game.AttachNode(team, scene.carrier);
                party.Add(team);
            }
            foreach (IMovable unit in party)
                unit.Movement = TestMovement.Create(
                    transitTicks: 1,
                    movementGroupID: "party",
                    previousLocationInstanceID: scene.nearestDestination.InstanceID,
                    destinationPlanetInstanceID: scene.origin.InstanceID
                );
            using GameSession session = TestGameData.CreateSession(scene.game);
            var movement = new MovementTickProcessor(session.GetService<MovementCommands>());

            scene.game.CurrentTick++;
            var results = session.Results.Publish(movement.ProcessTick(scene.game));

            foreach (IMovable unit in party)
            {
                Assert.AreSame(spare, unit.GetParent());
                Assert.IsNull(unit.Movement);
                var arrival = results.OfType<UnitArrivedResult>().Single(item => item.Unit == unit);
                Assert.AreEqual("party", arrival.MovementGroupID);
                Assert.AreEqual(scene.game.CurrentTick, arrival.Tick);
            }
        }

        [Test]
        public void ProcessTick_ReinforcementAfterLastShipScrapped_ReportsShipJoiningFleet()
        {
            var scene = BuildCarrierScrapScene();
            Fleet fleet = scene.carrier.GetParentOfType<Fleet>();
            fleet.Movement = TestMovement.Create(transitTicks: 1);
            scene.carrier.IsAutoscrapRequested = true;
            CapitalShip reinforcement = AddSpareCarrier(scene.game, fleet);
            reinforcement.Movement = TestMovement.Create(transitTicks: 2);
            using GameSession session = TestGameData.CreateSession(
                scene.game,
                new MessageDefinition
                {
                    ResultType = MessageResultType.FleetArrived,
                    MessageType = MessageType.Fleet,
                    Subject = "{fleet}",
                    Body = "{system}",
                },
                new MessageDefinition
                {
                    ResultType = MessageResultType.ShipsArrived,
                    MessageType = MessageType.Fleet,
                    Subject = "{ships}",
                    Body = "{system}",
                }
            );
            var movement = new MovementTickProcessor(session.GetService<MovementCommands>());

            scene.game.CurrentTick++;
            session.Pipeline.ProcessResults(movement.ProcessTick(scene.game));
            Assert.IsFalse(fleet.HasOperationalCapitalShips());
            scene.game.CurrentTick++;
            session.Pipeline.ProcessResults(movement.ProcessTick(scene.game));

            var messages = scene.owner.Messages[MessageType.Fleet];
            Assert.AreEqual(1, messages.Count(m => m.ResultType == MessageResultType.FleetArrived));
            Assert.AreEqual(1, messages.Count(m => m.ResultType == MessageResultType.ShipsArrived));
        }

        [Test]
        public void ProcessTick_FleetArrivesBeforeSelectedFighter_WaitsForFightersOwnArrival()
        {
            var scene = BuildCarrierScrapScene();
            scene.carrier.StarfighterCapacity = 1;
            scene.carrier.GetParentOfType<Fleet>().Movement = TestMovement.Create(transitTicks: 1);
            var fighter = EntityFactory.CreateStarfighter("inbound", scene.owner.InstanceID);
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.Movement = TestMovement.Create(transitTicks: 2);
            fighter.IsAutoscrapRequested = true;
            scene.game.AttachNode(fighter, scene.carrier);
            using GameSession session = new(scene.game, TestGameData.Create(scene.game.Config));
            var movement = new MovementTickProcessor(session.GetService<MovementCommands>());

            scene.game.CurrentTick++;
            session.Results.Publish(movement.ProcessTick(scene.game));
            Assert.AreSame(
                fighter,
                scene.game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID)
            );

            scene.game.CurrentTick++;
            var results = session.Results.Publish(movement.ProcessTick(scene.game));
            Assert.AreSame(
                fighter,
                results.OfType<GameObjectAutoscrappedResult>().Single().DestroyedObject
            );
            Assert.IsNull(scene.game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_CarrierSelectedInTransit_KeepsOfficerAboardUntilArrival(
            bool movingFleet
        )
        {
            var scene = BuildCarrierScrapScene();
            GameRoot game = scene.game;
            Fleet fleet = scene.carrier.GetParentOfType<Fleet>();
            Fleet receiving = EntityFactory.CreateFleet("receiving", scene.owner.InstanceID);
            game.AttachNode(receiving, scene.fartherDestination);
            scene.carrier.Hyperdrive = 100;
            game.Config.Movement.DistanceDivisor = 5;
            using GameSession session = new(game, TestGameData.Create(game.Config));
            var movement = session.GetService<MovementCommands>();
            if (movingFleet)
                movement.RequestMove(fleet, scene.fartherDestination);
            else
                movement.RequestMove(scene.carrier, receiving);

            var maintenance = new MaintenanceTickProcessor(scene.maintenance);
            maintenance.ProcessTick(game);
            var ticker = new MovementTickProcessor(movement);
            int due = scene.owner.NextMaintenanceAutoscrapTick.Value;
            while (game.CurrentTick < due)
            {
                game.CurrentTick++;
                session.Results.Publish(ticker.ProcessTick(game));
            }
            MovementState journey = ((IMovable)scene.officer).GetTransitMovement();
            Assert.Greater(journey.TicksRemaining(), 0);
            List<GameResult> results = session.Results.Publish(maintenance.ProcessTick(game));

            Assert.IsEmpty(results.OfType<GameObjectAutoscrappedResult>());
            Assert.AreSame(scene.carrier, scene.officer.GetParent());
            Assert.AreSame(journey, ((IMovable)scene.officer).GetTransitMovement());
            Assert.IsFalse(movement.TryRequestMove(scene.officer, scene.origin));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_PendingAutoscrapAfterReload_ScrapsOnceOnArrival(bool movingFleet)
        {
            var scene = BuildCarrierScrapScene();
            IMovable transport = movingFleet
                ? scene.carrier.GetParentOfType<Fleet>()
                : scene.carrier;
            transport.Movement = TestMovement.Create(transitTicks: 3);
            scene.owner.NextMaintenanceAutoscrapTick = scene.game.CurrentTick;
            var maintenance = new MaintenanceTickProcessor(scene.maintenance);
            scene.resultBus.Publish(maintenance.ProcessTick(scene.game));
            GameRoot game = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(scene.game)
            );
            game.SetConfig(scene.game.Config);
            using GameSession session = new(game, TestGameData.Create(game.Config));
            var moves = new MovementTickProcessor(session.GetService<MovementCommands>());
            var results = new List<GameResult>();
            for (int tick = 1; tick <= 4; tick++)
            {
                game.CurrentTick++;
                results.AddRange(session.Results.Publish(moves.ProcessTick(game)));
            }

            var loss = results.OfType<GameObjectAutoscrappedResult>().Single();
            Assert.AreEqual(scene.carrier.InstanceID, loss.DestroyedObject.InstanceID);
            Assert.AreEqual(scene.game.CurrentTick + 3, loss.Tick);
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(scene.carrier.InstanceID));
            Officer officer = game.GetSceneNodeByInstanceID<Officer>(scene.officer.InstanceID);
            Assert.AreEqual(scene.origin.InstanceID, officer.GetParent().InstanceID);
            Assert.IsNull(((IMovable)officer).GetTransitMovement());
        }

        [Test]
        public void ProcessTick_ExcessBuildingsOverCapacity_ScrapsBuildings()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);

            PlanetSector sector = new PlanetSector { InstanceID = "s1", DisplayName = "Sector" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            planet.NumRawResourceNodes = 0;
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);

            Building defense = new Building
            {
                InstanceID = "b1",
                DisplayName = "Planetary Turret",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
                ConstructionCost = 1,
                BuildingType = BuildingType.Defense,
            };
            game.AttachNode(defense, planet);

            FixedRNG rng = new FixedRNG();
            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, rng);

            new MaintenanceTickProcessor(maintenanceSystem).ProcessTick(game);
            game.CurrentTick = game.Config.Production.MaintenanceShortfallAutoscrapInterval;
            new MaintenanceTickProcessor(maintenanceSystem).ProcessTick(game);

            Assert.IsNull(game.GetSceneNodeByInstanceID<Building>(defense.InstanceID));
        }

        [Test]
        public void ProcessTick_ZeroMaintenanceInfrastructurePresent_ScrapsPositiveMaintenanceUnitFirst()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);

            PlanetSector sector = new PlanetSector { InstanceID = "s1", DisplayName = "Sector" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            planet.NumRawResourceNodes = 0;
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);

            Building mine = CreateMine("mine1", "empire");
            Regiment regiment = new Regiment
            {
                InstanceID = "r1",
                DisplayName = "Stormtroopers",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 1,
                ConstructionCost = 1,
            };

            game.AttachNode(mine, planet);
            game.AttachNode(regiment, planet);

            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, new FixedRNG());

            new MaintenanceTickProcessor(maintenanceSystem).ProcessTick(game);
            game.CurrentTick = game.Config.Production.MaintenanceShortfallAutoscrapInterval;
            new MaintenanceTickProcessor(maintenanceSystem).ProcessTick(game);

            Assert.IsNotNull(game.GetSceneNodeByInstanceID<Building>("mine1"));
            Assert.IsNull(game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID));
        }

        [Test]
        public void TryScrap_OwnedSurfaceRegiment_RefundsRemovesAndReportsGarrisonChange()
        {
            GameRoot game = CreateGame();
            game.Config.Production.ScrapRefundDivisor = 7;
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);
            PlanetSector sector = new PlanetSector { InstanceID = "s1" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            Regiment regiment = new Regiment
            {
                InstanceID = "r1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                ConstructionCost = 7,
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);
            game.AttachNode(regiment, planet);
            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, new FixedRNG());
            IReadOnlyList<GameResult> results = null;
            maintenanceSystem.ResultsProduced += producedResults => results = producedResults;

            bool scrapped = maintenanceSystem.TryScrap(
                new List<IManufacturable> { regiment },
                "empire"
            );

            Assert.IsTrue(scrapped);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID));
            Assert.IsNull(regiment.GetParent());
            Assert.AreEqual(1, empire.RefinedMaterialStockpile);
            Assert.AreSame(planet, results.OfType<PlanetGarrisonChangedResult>().Single().Planet);
        }

        [Test]
        public void TryScrap_OwnedBuilding_ReportsScrappedObjectAndContext()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);
            PlanetSector sector = new PlanetSector { InstanceID = "s1" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            Building shipyard = new Building
            {
                InstanceID = "shipyard1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                BuildingType = BuildingType.Shipyard,
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);
            game.AttachNode(shipyard, planet);
            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, new FixedRNG());
            IReadOnlyList<GameResult> results = null;
            maintenanceSystem.ResultsProduced += producedResults => results = producedResults;

            bool scrapped = maintenanceSystem.TryScrap(
                new List<IManufacturable> { shipyard },
                "empire"
            );

            GameObjectScrappedResult scrappedResult = results
                .OfType<GameObjectScrappedResult>()
                .Single();
            Assert.IsTrue(scrapped);
            Assert.AreSame(shipyard, scrappedResult.ScrappedObject);
            Assert.AreSame(planet, scrappedResult.Context);
        }

        [Test]
        public void TryScrap_UnitUnderConstruction_PreservesUnitAndMaterials()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);
            PlanetSector sector = new PlanetSector { InstanceID = "s1" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            Regiment regiment = new Regiment
            {
                InstanceID = "r1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Building,
                ConstructionCost = 7,
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);
            game.AttachNode(regiment, planet);
            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, new FixedRNG());
            IReadOnlyList<GameResult> results = null;
            maintenanceSystem.ResultsProduced += producedResults => results = producedResults;

            bool scrapped = maintenanceSystem.TryScrap(
                new List<IManufacturable> { regiment },
                "empire"
            );

            Assert.IsFalse(scrapped);
            Assert.AreSame(regiment, game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID));
            Assert.AreSame(planet, regiment.GetParent());
            Assert.AreEqual(0, empire.RefinedMaterialStockpile);
            Assert.IsNull(results);
        }

        [Test]
        public void TryScrap_OtherFactionUnit_PreservesUnit()
        {
            GameRoot game = CreateGame();
            Faction empire = CreateFaction("empire", "Empire");
            game.GetFactions().Add(empire);
            PlanetSector sector = new PlanetSector { InstanceID = "s1" };
            Planet planet = CreatePlanet("p1", "Coruscant", "empire");
            Regiment regiment = new Regiment
            {
                InstanceID = "r1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);
            game.AttachNode(regiment, planet);
            MaintenanceCommands maintenanceSystem = new MaintenanceCommands(game, new FixedRNG());
            IReadOnlyList<GameResult> results = null;
            maintenanceSystem.ResultsProduced += producedResults => results = producedResults;

            bool scrapped = maintenanceSystem.TryScrap(
                new List<IManufacturable> { regiment },
                "alliance"
            );

            Assert.IsFalse(scrapped);
            Assert.AreSame(regiment, game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID));
            Assert.AreSame(planet, regiment.GetParent());
            Assert.IsNull(results);
        }

        /// <summary>
        /// Adds a second carrier with room for one fighter and one regiment.
        /// </summary>
        /// <param name="game">The game receiving the ship.</param>
        /// <param name="fleet">The fleet containing the carrier marked for scrapping.</param>
        /// <returns>The surviving carrier.</returns>
        private static CapitalShip AddSpareCarrier(GameRoot game, Fleet fleet)
        {
            var spare = new CapitalShip
            {
                InstanceID = "spare",
                OwnerInstanceID = fleet.OwnerInstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 100,
                StarfighterCapacity = 1,
                RegimentCapacity = 1,
            };
            game.AttachNode(spare, fleet);
            return spare;
        }

        /// <summary>
        /// Builds a maintenance scene containing a carrier with an officer and two eligible
        /// friendly fallback planets at different distances.
        /// </summary>
        /// <param name="config">Optional runtime configuration for the scene.</param>
        /// <returns>The carrier-scrap scene and its connected result pipeline.</returns>
        private (
            GameRoot game,
            Faction owner,
            Planet origin,
            Planet nearestDestination,
            Planet fartherDestination,
            CapitalShip carrier,
            Officer officer,
            MaintenanceCommands maintenance,
            GameResultBus resultBus
        ) BuildCarrierScrapScene(GameConfig config = null)
        {
            GameRoot game = config == null ? CreateGame() : TestGame.Create(config);
            Faction owner = CreateFaction("empire", "Empire");
            game.GetFactions().Add(owner);
            PlanetSector sector = new PlanetSector { InstanceID = "scrap-sector" };
            Planet origin = CreatePlanet("scrap-origin", "Scrap Origin", owner.InstanceID);
            origin.NumRawResourceNodes = 0;
            origin.PositionX = 0;
            origin.PositionY = 0;
            Planet nearestDestination = CreatePlanet(
                "scrap-nearest",
                "Scrap Nearest",
                owner.InstanceID
            );
            nearestDestination.PositionX = 25;
            nearestDestination.PositionY = 0;
            Planet fartherDestination = CreatePlanet(
                "scrap-farther",
                "Scrap Farther",
                owner.InstanceID
            );
            fartherDestination.PositionX = 100;
            fartherDestination.PositionY = 0;
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(origin, sector);
            game.AttachNode(nearestDestination, sector);
            game.AttachNode(fartherDestination, sector);

            Fleet fleet = EntityFactory.CreateFleet("scrap-fleet", owner.InstanceID);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "scrap-carrier",
                OwnerInstanceID = owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                ConstructionCost = 1,
                MaintenanceCost = 1,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
            };
            Officer officer = EntityFactory.CreateOfficer("scrap-officer", owner.InstanceID);
            game.AttachNode(fleet, origin);
            game.AttachNode(carrier, fleet);
            game.AttachNode(officer, carrier);

            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            GameResultBus resultBus = new GameResultBus();
            new MovementObserver(game, movement, new MovementQueries(game)).Connect(resultBus);
            MaintenanceCommands maintenance = new MaintenanceCommands(game, new FixedRNG());
            maintenance.ResultsProduced += results =>
            {
                resultBus.Publish(results);
            };

            return (
                game,
                owner,
                origin,
                nearestDestination,
                fartherDestination,
                carrier,
                officer,
                maintenance,
                resultBus
            );
        }

        /// <summary>
        /// Creates game.
        /// </summary>
        /// <returns>The created game.</returns>
        private GameRoot CreateGame()
        {
            return TestGame.Create(TestConfig.Create());
        }

        /// <summary>
        /// Creates faction.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="name">The name.</param>
        /// <returns>The created faction.</returns>
        private Faction CreateFaction(string id, string name)
        {
            Faction faction = new Faction { InstanceID = id, DisplayName = name };
            faction.Settings.ResourceProcessingPointsPerFacility = 50;
            return faction;
        }

        /// <summary>
        /// Creates planet.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="name">The name.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <returns>The created planet.</returns>
        private Planet CreatePlanet(string id, string name, string ownerId)
        {
            return new Planet
            {
                InstanceID = id,
                DisplayName = name,
                OwnerInstanceID = ownerId,
                IsColonized = true,
                EnergyCapacity = 10,
                NumRawResourceNodes = 5,
            };
        }

        /// <summary>
        /// Creates mine.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <returns>The created mine.</returns>
        private Building CreateMine(string id, string ownerId)
        {
            return new Building
            {
                InstanceID = id,
                DisplayName = "Mine",
                OwnerInstanceID = ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 0,
                ConstructionCost = 1,
                BuildingType = BuildingType.Mine,
            };
        }

        /// <summary>
        /// Creates refinery.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <returns>The created refinery.</returns>
        private Building CreateRefinery(string id, string ownerId)
        {
            return new Building
            {
                InstanceID = id,
                DisplayName = "Refinery",
                OwnerInstanceID = ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 0,
                ConstructionCost = 1,
                BuildingType = BuildingType.Refinery,
            };
        }
    }
}
