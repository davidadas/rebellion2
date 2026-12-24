using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class ResourceProductionTickProcessorTests
    {
        private GameRoot _game;
        private ResourceProductionTickProcessor _system;
        private Faction _faction;
        private PlanetSector _planetSector;
        private Planet _planet;
        private int _nextBuildingId;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
            _game.Random = new StubRNG();
            _faction = new Faction { InstanceID = "FACTION1" };
            _faction.Settings.ResourceProcessingPointsPerFacility = 50;
            _game.GetFactions().Add(_faction);
            Faction secondFaction = new Faction { InstanceID = "FACTION2" };
            secondFaction.Settings.ResourceProcessingPointsPerFacility = 50;
            _game.GetFactions().Add(secondFaction);

            _planetSector = new PlanetSector
            {
                InstanceID = "SECTOR1",
                PositionX = 0,
                PositionY = 0,
            };
            _game.AttachNode(_planetSector, _game.Galaxy);

            _planet = CreateOwnedPlanet("PLANET1");
            _game.AttachNode(_planet, _planetSector);
            SmugglingCommands smuggling = new SmugglingCommands(_game);
            _system = new ResourceProductionTickProcessor(smuggling);
        }

        [TestCase(BuildingType.Mine)]
        [TestCase(BuildingType.Refinery)]
        public void ProcessTick_SaveReload_PreservesFacilityMaintenanceAllocations(
            BuildingType type
        )
        {
            Planet other = CreateOwnedPlanet("PLANET2");
            _game.AttachNode(other, _planetSector);
            _game.ChangeOwnership(_planet, "FACTION2");
            _game.ChangeOwnership(_planet, _faction.InstanceID);
            Building first = AddCompleteBuilding(_planet, type, processRate: 4);
            Building second = AddCompleteBuilding(other, type, processRate: 4);
            _game.AttachNode(
                new Regiment
                {
                    InstanceID = "regiment",
                    OwnerInstanceID = _faction.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaintenanceCost = 1,
                },
                _planet
            );
            GameRoot loaded = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(_game)
            );
            loaded.SetConfig(_game.Config);
            using GameSession session = new GameSession(loaded, TestGameData.Create(loaded.Config));
            SmugglingCommands smuggling = new SmugglingCommands(loaded);
            ResourceProductionTickProcessor resumed = new ResourceProductionTickProcessor(
                smuggling
            );

            _system.ProcessTick(_game);
            resumed.ProcessTick(loaded);

            CollectionAssert.AreEqual(
                new[] { first.ResourceMaintenanceAllocation, second.ResourceMaintenanceAllocation },
                new[]
                {
                    loaded
                        .GetSceneNodeByInstanceID<Building>(first.InstanceID)
                        .ResourceMaintenanceAllocation,
                    loaded
                        .GetSceneNodeByInstanceID<Building>(second.InstanceID)
                        .ResourceMaintenanceAllocation,
                }
            );
        }

        [Test]
        public void ProcessTick_SaveReload_PreservesNewRawMaterialRequestOrder()
        {
            Planet other = CreateOwnedPlanet("PLANET2");
            _game.AttachNode(other, _planetSector);
            _game.ChangeOwnership(_planet, "FACTION2");
            _game.ChangeOwnership(_planet, _faction.InstanceID);
            AddCompleteBuilding(_planet, BuildingType.Refinery, processRate: 4);
            AddCompleteBuilding(other, BuildingType.Refinery, processRate: 4);
            GameRoot loaded = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(_game)
            );
            loaded.SetConfig(_game.Config);
            using GameSession session = new GameSession(loaded, TestGameData.Create(loaded.Config));
            SmugglingCommands smuggling = new SmugglingCommands(loaded);
            ResourceProductionTickProcessor resumed = new ResourceProductionTickProcessor(
                smuggling
            );

            _system.ProcessTick(_game);
            resumed.ProcessTick(loaded);

            CollectionAssert.AreEqual(
                _faction.PendingRawMaterialFacilityIDs,
                loaded
                    .GetFactionByOwnerInstanceID(_faction.InstanceID)
                    .PendingRawMaterialFacilityIDs
            );
        }

        [Test]
        public void ProcessTick_MineStartupCycle_ProducesAfterStartupDuration()
        {
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 4);

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RawMaterialStockpile);
            Assert.IsTrue(mine.ProductionInputReserved);

            _system.ProcessTick(_game);

            Assert.AreEqual(1, _faction.RawMaterialStockpile);
            Assert.IsTrue(mine.ProductionInputReserved);
            Assert.IsFalse(mine.ResourceStartupCyclePending);
        }

        [Test]
        public void ProcessTick_MineOutputBelowNormal_AccumulatesFractionalProgress()
        {
            _game.Summary.Difficulty = GameDifficulty.Easy;
            _game.Summary.PlayerFactionID = "FACTION2";
            _game.Config.DifficultyModifiers[GameDifficulty.Easy] = new DifficultyModifiers
            {
                MineOutputPercent = 50,
            };
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 1);
            mine.ProductionInputReserved = true;
            mine.ResourceStartupCyclePending = false;

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RawMaterialStockpile);
            Assert.AreEqual(0.5, mine.ProductionCycleProgress, 0.0001);
            Assert.AreEqual(1, mine.ProductionCycleDuration);
        }

        [Test]
        public void ProcessTick_RefineryOutputBelowNormal_AccumulatesFractionalProgress()
        {
            _game.Summary.Difficulty = GameDifficulty.Easy;
            _game.Summary.PlayerFactionID = "FACTION2";
            _game.Config.DifficultyModifiers[GameDifficulty.Easy] = new DifficultyModifiers
            {
                RefineryOutputPercent = 50,
            };
            Building refinery = AddCompleteBuilding(_planet, BuildingType.Refinery, processRate: 1);
            refinery.ProductionInputReserved = true;
            refinery.ResourceStartupCyclePending = false;

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RefinedMaterialStockpile);
            Assert.AreEqual(0.5, refinery.ProductionCycleProgress, 0.0001);
            Assert.AreEqual(1, refinery.ProductionCycleDuration);
            Assert.AreEqual(0, _game.CampaignStatistics.ForFaction("FACTION1").ResourcesUsed);

            _system.ProcessTick(_game);

            Assert.AreEqual(1, _faction.RefinedMaterialStockpile);
            Assert.AreEqual(1, _game.CampaignStatistics.ForFaction("FACTION1").ResourcesUsed);
        }

        [Test]
        public void ProcessTick_MineOutputAboveNormal_PreservesExcessProduction()
        {
            _game.Summary.Difficulty = GameDifficulty.Easy;
            _game.Summary.PlayerFactionID = "FACTION2";
            _game.Config.DifficultyModifiers[GameDifficulty.Easy] = new DifficultyModifiers
            {
                MineOutputPercent = 150,
            };
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 1);
            mine.ProductionInputReserved = true;
            mine.ResourceStartupCyclePending = false;

            ProcessTicks(2);

            Assert.AreEqual(3, _faction.RawMaterialStockpile);
            Assert.AreEqual(0, mine.ProductionCycleProgress, 0.0001);
        }

        [Test]
        public void ProcessTick_RefineryOutputAboveNormal_PreservesExcessProduction()
        {
            _game.Summary.Difficulty = GameDifficulty.Easy;
            _game.Summary.PlayerFactionID = "FACTION2";
            _game.Config.DifficultyModifiers[GameDifficulty.Easy] = new DifficultyModifiers
            {
                RefineryOutputPercent = 150,
            };
            Building refinery = AddCompleteBuilding(_planet, BuildingType.Refinery, processRate: 1);
            refinery.ProductionInputReserved = true;
            refinery.ResourceStartupCyclePending = false;
            _faction.RawMaterialStockpile = 2;

            ProcessTicks(2);

            Assert.AreEqual(3, _faction.RefinedMaterialStockpile);
            Assert.AreEqual(0, refinery.ProductionCycleProgress, 0.0001);
        }

        [Test]
        public void ProcessTick_MaximumMineOutput_CompletesAccumulatedCyclesInBulk()
        {
            _game.Summary.Difficulty = GameDifficulty.Easy;
            _game.Summary.PlayerFactionID = "FACTION2";
            _game.Config.DifficultyModifiers[GameDifficulty.Easy] = new DifficultyModifiers
            {
                MineOutputPercent = int.MaxValue,
            };
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 1);
            mine.ProductionInputReserved = true;
            mine.ResourceStartupCyclePending = false;

            _system.ProcessTick(_game);

            Assert.AreEqual(int.MaxValue / 100, _faction.RawMaterialStockpile);
            Assert.AreEqual(0.47, mine.ProductionCycleProgress, 0.0001);
        }

        [Test]
        public void ProcessTick_MaximumRefineryOutput_StopsAtAvailableRawMaterials()
        {
            _game.Summary.Difficulty = GameDifficulty.Easy;
            _game.Summary.PlayerFactionID = "FACTION2";
            _game.Config.DifficultyModifiers[GameDifficulty.Easy] = new DifficultyModifiers
            {
                RefineryOutputPercent = int.MaxValue,
            };
            Building refinery = AddCompleteBuilding(_planet, BuildingType.Refinery, processRate: 1);
            refinery.ProductionInputReserved = true;
            refinery.ResourceStartupCyclePending = false;
            _faction.RawMaterialStockpile = 2;

            _system.ProcessTick(_game);

            Assert.AreEqual(3, _faction.RefinedMaterialStockpile);
            Assert.AreEqual(0, _faction.RawMaterialStockpile);
            Assert.IsFalse(refinery.ProductionInputReserved);
            Assert.AreEqual(3, _game.CampaignStatistics.ForFaction("FACTION1").ResourcesRefined);
            Assert.AreEqual(3, _game.CampaignStatistics.ForFaction("FACTION1").ResourcesUsed);
        }

        [Test]
        public void ProcessTick_SmugglingRoll_RedirectsCompletedResourceToBeneficiary()
        {
            _planet.PopularSupport = new Dictionary<string, int>
            {
                { "FACTION1", 15 },
                { "FACTION2", 85 },
            };
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 1);
            mine.ProductionInputReserved = true;
            mine.ProductionCycleDuration = 1;
            mine.ResourceStartupCyclePending = false;
            Faction beneficiary = _game.GetFactionByOwnerInstanceID("FACTION2");

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RawMaterialStockpile);
            Assert.AreEqual(1, beneficiary.RawMaterialStockpile);
            Assert.AreEqual(1, _game.CampaignStatistics.ForFaction("FACTION1").ResourcesMined);
            Assert.AreEqual(0, _game.CampaignStatistics.ForFaction("FACTION2").ResourcesMined);
        }

        [Test]
        public void ProcessTick_MaximumCustomMineOutputWithSmuggling_DivertsCompletedCycles()
        {
            _game.Summary.Difficulty = GameDifficulty.Easy;
            _game.Summary.PlayerFactionID = "FACTION2";
            _game.Config.DifficultyModifiers[GameDifficulty.Easy] = new DifficultyModifiers
            {
                MineOutputPercent = 1000,
            };
            _planet.PopularSupport = new Dictionary<string, int>
            {
                { "FACTION1", 15 },
                { "FACTION2", 85 },
            };
            SmugglingCommands smuggling = new SmugglingCommands(_game);
            _system = new ResourceProductionTickProcessor(smuggling);
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 1);
            mine.ProductionInputReserved = true;
            mine.ProductionCycleDuration = 1;
            mine.ResourceStartupCyclePending = false;
            Faction beneficiary = _game.GetFactionByOwnerInstanceID("FACTION2");

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RawMaterialStockpile);
            Assert.AreEqual(2, beneficiary.RawMaterialStockpile);
        }

        [Test]
        public void ProcessTick_SmugglingRoll_RedirectsCompletedRefinedResourceToBeneficiary()
        {
            _planet.PopularSupport = new Dictionary<string, int>
            {
                { "FACTION1", 15 },
                { "FACTION2", 85 },
            };
            Building refinery = AddCompleteBuilding(_planet, BuildingType.Refinery, processRate: 1);
            refinery.ProductionInputReserved = true;
            refinery.ProductionCycleDuration = 1;
            refinery.ResourceStartupCyclePending = false;
            Faction beneficiary = _game.GetFactionByOwnerInstanceID("FACTION2");

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RefinedMaterialStockpile);
            Assert.AreEqual(1, beneficiary.RefinedMaterialStockpile);
            Assert.AreEqual(1, _game.CampaignStatistics.ForFaction("FACTION1").ResourcesRefined);
            Assert.AreEqual(0, _game.CampaignStatistics.ForFaction("FACTION2").ResourcesRefined);
            Assert.AreEqual(1, _game.CampaignStatistics.ForFaction("FACTION1").ResourcesUsed);
            Assert.AreEqual(0, _game.CampaignStatistics.ForFaction("FACTION2").ResourcesUsed);
        }

        [Test]
        public void ProcessTick_RefineriesWaitingForRawMaterial_AreServicedInRequestOrder()
        {
            Building first = AddCompleteBuilding(_planet, BuildingType.Refinery, processRate: 2);
            Building second = AddCompleteBuilding(_planet, BuildingType.Refinery, processRate: 2);

            _system.ProcessTick(_game);

            CollectionAssert.AreEqual(
                new[] { first.InstanceID, second.InstanceID },
                _faction.PendingRawMaterialFacilityIDs
            );

            _faction.RawMaterialStockpile = 1;
            _system.ProcessTick(_game);

            Assert.AreEqual(1, _faction.RefinedMaterialStockpile);
            CollectionAssert.AreEqual(
                new[] { second.InstanceID, first.InstanceID },
                _faction.PendingRawMaterialFacilityIDs
            );
        }

        [Test]
        public void ProcessTick_ReloadedGame_PreservesResourceProcessingOrder()
        {
            Planet firstPlanet = CreateOwnedPlanet("A_PLANET");
            Planet secondPlanet = CreateOwnedPlanet("B_PLANET");
            firstPlanet.OwnerInstanceID = null;
            secondPlanet.OwnerInstanceID = null;
            _game.AttachNode(firstPlanet, _planetSector);
            _game.AttachNode(secondPlanet, _planetSector);
            _game.ChangeOwnership(secondPlanet, _faction.InstanceID);
            _game.ChangeOwnership(firstPlanet, _faction.InstanceID);
            Building firstRefinery = AddCompleteBuilding(
                firstPlanet,
                BuildingType.Refinery,
                processRate: 2
            );
            Building secondRefinery = AddCompleteBuilding(
                secondPlanet,
                BuildingType.Refinery,
                processRate: 2
            );
            firstRefinery.ProductionCycleDuration = 10;
            secondRefinery.ProductionCycleDuration = 10;
            firstRefinery.ResourceStartupCyclePending = false;
            secondRefinery.ResourceStartupCyclePending = false;
            _faction.RawMaterialStockpile = 1;

            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(_game)
            );
            restored.SetConfig(TestConfig.Create());
            restored.RebuildSceneState();
            SmugglingCommands restoredSmuggling = new SmugglingCommands(restored);
            ResourceProductionTickProcessor restoredSystem = new ResourceProductionTickProcessor(
                restoredSmuggling
            );

            _system.ProcessTick(_game);
            restoredSystem.ProcessTick(restored);

            Building restoredFirst = restored.GetSceneNodeByInstanceID<Building>(
                firstRefinery.InstanceID
            );
            Building restoredSecond = restored.GetSceneNodeByInstanceID<Building>(
                secondRefinery.InstanceID
            );
            Assert.IsTrue(firstRefinery.ProductionInputReserved);
            Assert.IsFalse(secondRefinery.ProductionInputReserved);
            Assert.AreEqual(
                firstRefinery.ProductionInputReserved,
                restoredFirst.ProductionInputReserved
            );
            Assert.AreEqual(
                secondRefinery.ProductionInputReserved,
                restoredSecond.ProductionInputReserved
            );
            CollectionAssert.AreEqual(
                _faction.PendingRawMaterialFacilityIDs,
                restored
                    .GetFactionByOwnerInstanceID(_faction.InstanceID)
                    .PendingRawMaterialFacilityIDs
            );
        }

        [Test]
        public void ProcessTick_PendingProductionFacility_ReceivesAvailableRefinedMaterial()
        {
            Building facility = AddCompleteBuilding(
                _planet,
                BuildingType.ConstructionFacility,
                processRate: 2,
                productionType: ManufacturingType.Building
            );
            Building queuedBuilding = new Building
            {
                InstanceID = "QUEUED_BUILDING",
                OwnerInstanceID = _faction.InstanceID,
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _game.AttachNode(queuedBuilding, _planet);
            _planet.AddToManufacturingQueue(queuedBuilding);
            _faction.RequestRefinedMaterial(facility);
            _faction.RefinedMaterialStockpile = 1;

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RefinedMaterialStockpile);
            Assert.IsTrue(facility.ProductionInputReserved);
            Assert.IsEmpty(_faction.PendingRefinedMaterialFacilityIDs);
            Assert.AreEqual(0, _game.CampaignStatistics.ForFaction("FACTION1").ResourcesUsed);
        }

        [Test]
        public void ProcessTick_PendingProductionFacilityWithoutQueue_DoesNotConsumeMaterial()
        {
            Building facility = AddCompleteBuilding(
                _planet,
                BuildingType.ConstructionFacility,
                processRate: 2,
                productionType: ManufacturingType.Building
            );
            _faction.RequestRefinedMaterial(facility);
            _faction.RefinedMaterialStockpile = 1;

            _system.ProcessTick(_game);

            Assert.AreEqual(1, _faction.RefinedMaterialStockpile);
            Assert.IsFalse(facility.ProductionInputReserved);
            Assert.IsEmpty(_faction.PendingRefinedMaterialFacilityIDs);
        }

        [Test]
        public void ProcessTick_SuspendedRefineryWithPendingRequest_ReservesAvailableRawMaterial()
        {
            Building refinery = AddCompleteBuilding(_planet, BuildingType.Refinery, processRate: 2);
            _faction.RequestRawMaterial(refinery);
            _faction.RawMaterialStockpile = 1;
            _planet.IsInUprising = true;

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RawMaterialStockpile);
            Assert.IsTrue(refinery.ProductionInputReserved);
            Assert.AreEqual(0, refinery.ProductionCycleProgress);
            Assert.IsEmpty(_faction.PendingRawMaterialFacilityIDs);
            Assert.AreEqual(0, _game.CampaignStatistics.ForFaction("FACTION1").ResourcesUsed);
        }

        [Test]
        public void ProcessTick_SuspendedProductionFacilityWithPendingRequest_ReservesAvailableRefinedMaterial()
        {
            Building facility = AddCompleteBuilding(
                _planet,
                BuildingType.ConstructionFacility,
                processRate: 2,
                productionType: ManufacturingType.Building
            );
            Building queuedBuilding = new Building
            {
                InstanceID = "QUEUED_BUILDING",
                OwnerInstanceID = _faction.InstanceID,
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _game.AttachNode(queuedBuilding, _planet);
            _planet.AddToManufacturingQueue(queuedBuilding);
            _faction.RequestRefinedMaterial(facility);
            _faction.RefinedMaterialStockpile = 1;
            _planet.IsInUprising = true;

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RefinedMaterialStockpile);
            Assert.IsTrue(facility.ProductionInputReserved);
            Assert.AreEqual(0, facility.ProductionCycleProgress);
            Assert.IsEmpty(_faction.PendingRefinedMaterialFacilityIDs);
        }

        [Test]
        public void ProcessTick_CompletedMineCycle_ServicesSuspendedRefineryInSameTick()
        {
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 1);
            mine.ProductionInputReserved = true;
            mine.ProductionCycleDuration = 1;
            mine.ResourceStartupCyclePending = false;

            Planet suspendedPlanet = CreateOwnedPlanet("PLANET2");
            suspendedPlanet.IsInUprising = true;
            _game.AttachNode(suspendedPlanet, _planetSector);
            Building refinery = AddCompleteBuilding(
                suspendedPlanet,
                BuildingType.Refinery,
                processRate: 2
            );
            _faction.RequestRawMaterial(refinery);

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RawMaterialStockpile);
            Assert.IsTrue(refinery.ProductionInputReserved);
            Assert.IsEmpty(_faction.PendingRawMaterialFacilityIDs);
            Assert.AreEqual(0, refinery.ProductionCycleProgress);
        }

        [Test]
        public void ProcessTick_CompletedRefineryCycle_ServicesProductionFacilityInSameTick()
        {
            Building refinery = AddCompleteBuilding(_planet, BuildingType.Refinery, processRate: 1);
            refinery.ProductionInputReserved = true;
            refinery.ProductionCycleDuration = 1;
            refinery.ResourceStartupCyclePending = false;

            Building facility = AddCompleteBuilding(
                _planet,
                BuildingType.ConstructionFacility,
                processRate: 2,
                productionType: ManufacturingType.Building
            );
            Building queuedBuilding = new Building
            {
                InstanceID = "QUEUED_BUILDING",
                OwnerInstanceID = _faction.InstanceID,
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            _game.AttachNode(queuedBuilding, _planet);
            _planet.AddToManufacturingQueue(queuedBuilding);
            _faction.RawMaterialStockpile = 1;
            _faction.RequestRefinedMaterial(facility);

            _system.ProcessTick(_game);

            Assert.AreEqual(0, _faction.RefinedMaterialStockpile);
            Assert.IsTrue(facility.ProductionInputReserved);
            Assert.IsEmpty(_faction.PendingRefinedMaterialFacilityIDs);
        }

        [Test]
        public void ProcessTick_LowerPopularSupport_ExtendsResourceCycle()
        {
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 2);
            mine.ProductionInputReserved = true;
            mine.ResourceStartupCyclePending = false;
            _planet.SetPopularSupport(_faction.InstanceID, 50);

            ProcessTicks(3);

            Assert.AreEqual(0, _faction.RawMaterialStockpile);

            _system.ProcessTick(_game);

            Assert.AreEqual(1, _faction.RawMaterialStockpile);
        }

        [Test]
        public void ProcessTick_MaintenanceAllocation_ExtendsResourceCycle()
        {
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 2);
            mine.ProductionInputReserved = true;
            mine.ResourceStartupCyclePending = false;
            _game.AttachNode(
                new Regiment
                {
                    InstanceID = "REGIMENT1",
                    OwnerInstanceID = _faction.InstanceID,
                    MaintenanceCost = 15,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _planet
            );

            ProcessTicks(3);

            Assert.AreEqual(15, mine.ResourceMaintenanceAllocation);
            Assert.AreEqual(0, _faction.RawMaterialStockpile);

            _system.ProcessTick(_game);

            Assert.AreEqual(1, _faction.RawMaterialStockpile);
        }

        [Test]
        public void ProcessTick_MaintenanceAllocationAcrossMultipleMines_ReachesDemand()
        {
            Building firstMine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 2);
            Building secondMine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 2);
            _game.AttachNode(
                new Regiment
                {
                    InstanceID = "REGIMENT1",
                    OwnerInstanceID = _faction.InstanceID,
                    MaintenanceCost = 40,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _planet
            );

            _system.ProcessTick(_game);

            Assert.AreEqual(20, firstMine.ResourceMaintenanceAllocation);
            Assert.AreEqual(20, secondMine.ResourceMaintenanceAllocation);
        }

        [Test]
        public void ProcessTick_HardAiMaintenanceBonus_IncreasesFacilityAllocationCapacity()
        {
            _game.Summary.Difficulty = GameDifficulty.Hard;
            _game.Config.DifficultyModifiers[GameDifficulty.Hard] = new DifficultyModifiers
            {
                MaintenanceCapacityPercent = 150,
            };
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 2);
            Building refinery = AddCompleteBuilding(_planet, BuildingType.Refinery, processRate: 2);
            _game.AttachNode(
                new Regiment
                {
                    InstanceID = "REGIMENT1",
                    OwnerInstanceID = _faction.InstanceID,
                    MaintenanceCost = 60,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _planet
            );

            _system.ProcessTick(_game);

            Assert.AreEqual(60, mine.ResourceMaintenanceAllocation);
            Assert.AreEqual(60, refinery.ResourceMaintenanceAllocation);
        }

        [Test]
        public void ProcessTick_MineAndRefineryOnDifferentPlanets_ShareMaintenanceDemand()
        {
            Planet secondPlanet = CreateOwnedPlanet("PLANET2");
            _game.AttachNode(secondPlanet, _planetSector);
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 2);
            Building refinery = AddCompleteBuilding(
                secondPlanet,
                BuildingType.Refinery,
                processRate: 2
            );
            _game.AttachNode(
                new Regiment
                {
                    InstanceID = "REGIMENT1",
                    OwnerInstanceID = _faction.InstanceID,
                    MaintenanceCost = 20,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _planet
            );

            _system.ProcessTick(_game);

            Assert.AreEqual(
                50,
                ResourceProductionQueries.GetBaseMaintenanceCapacity(_game, _faction)
            );
            Assert.AreEqual(20, mine.ResourceMaintenanceAllocation);
            Assert.AreEqual(20, refinery.ResourceMaintenanceAllocation);
        }

        [Test]
        public void ProcessTick_BlockadedPlanetWithKdy_DoesNotAdvanceResourceCycle()
        {
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 1);
            mine.ProductionInputReserved = true;
            mine.ResourceStartupCyclePending = false;
            Building kdy = AddCompleteBuilding(_planet, BuildingType.Defense, processRate: 1);
            kdy.DefenseWeaponEffect = DefenseWeaponEffect.ShieldDamage;
            Fleet hostileFleet = new Fleet
            {
                InstanceID = "HOSTILE_FLEET",
                OwnerInstanceID = "FACTION2",
            };
            _game.AttachNode(hostileFleet, _planet);
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "HOSTILE_SHIP",
                    OwnerInstanceID = "FACTION2",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                hostileFleet
            );

            _system.ProcessTick(_game);

            Assert.AreEqual(0, mine.ProductionCycleProgress);
            Assert.AreEqual(0, _faction.RawMaterialStockpile);
        }

        [Test]
        public void ProcessTick_PlanetInUprising_DoesNotAdvanceResourceCycle()
        {
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 1);
            mine.ProductionInputReserved = true;
            mine.ResourceStartupCyclePending = false;
            _planet.IsInUprising = true;

            _system.ProcessTick(_game);

            Assert.AreEqual(0, mine.ProductionCycleProgress);
            Assert.AreEqual(0, _faction.RawMaterialStockpile);
        }

        [Test]
        public void ProcessTick_SuspendedResourceFacility_PreservesAllocationAndResumesCycle()
        {
            Building mine = AddCompleteBuilding(_planet, BuildingType.Mine, processRate: 2);
            mine.ProductionInputReserved = true;
            mine.ProductionCycleDuration = 2;
            mine.ResourceMaintenanceAllocation = 15;
            mine.ResourceStartupCyclePending = false;
            _game.AttachNode(
                new Regiment
                {
                    InstanceID = "REGIMENT1",
                    OwnerInstanceID = _faction.InstanceID,
                    MaintenanceCost = 15,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _planet
            );
            _planet.IsInUprising = true;

            _system.ProcessTick(_game);

            Assert.AreEqual(15, mine.ResourceMaintenanceAllocation);
            Assert.AreEqual(0, mine.ProductionCycleProgress);

            _planet.IsInUprising = false;
            _system.ProcessTick(_game);

            Assert.AreEqual(15, mine.ResourceMaintenanceAllocation);
            Assert.AreEqual(1, mine.ProductionCycleProgress);
        }

        /// <summary>
        /// Creates owned planet.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <returns>The created owned planet.</returns>
        private Planet CreateOwnedPlanet(string instanceId)
        {
            return new Planet
            {
                InstanceID = instanceId,
                OwnerInstanceID = _faction.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
                NumRawResourceNodes = 5,
                PopularSupport = new Dictionary<string, int> { { _faction.InstanceID, 100 } },
            };
        }

        /// <summary>
        /// Adds complete building.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="type">The type.</param>
        /// <param name="processRate">The process rate.</param>
        /// <param name="productionType">The production type.</param>
        /// <returns>The result of add complete building.</returns>
        private Building AddCompleteBuilding(
            Planet planet,
            BuildingType type,
            int processRate,
            ManufacturingType productionType = ManufacturingType.None
        )
        {
            Building building = new Building
            {
                InstanceID = $"BUILDING{++_nextBuildingId}",
                OwnerInstanceID = planet.GetOwnerInstanceID(),
                BuildingType = type,
                ProductionType = productionType,
                ProcessRate = processRate,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(building, planet);
            return building;
        }

        /// <summary>
        /// Processes ticks.
        /// </summary>
        /// <param name="count">The count.</param>
        private void ProcessTicks(int count)
        {
            for (int tick = 0; tick < count; tick++)
                _system.ProcessTick(_game);
        }
    }
}
