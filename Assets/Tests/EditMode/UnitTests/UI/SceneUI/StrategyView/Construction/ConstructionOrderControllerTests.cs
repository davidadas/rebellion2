using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Util.DependencyInjection;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Construction
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class ConstructionOrderControllerTests
    {
        private const int _destinationEnergyCapacity = 2;

        [TestCase(FacilityWindowTab.Shipyards, ManufacturingType.Ship)]
        [TestCase(FacilityWindowTab.Training, ManufacturingType.Troop)]
        [TestCase(FacilityWindowTab.Construction, ManufacturingType.Building)]
        public void GetBuildSelection_AllManufacturingTabs_SortsNamesBeforeResearchOrder(
            FacilityWindowTab tab,
            ManufacturingType type
        )
        {
            const string ownerId = "owner";
            string[] names = { "Zulu", "alpha", "Bravo" };
            IManufacturable[] templates = names
                .Select(name =>
                {
                    IManufacturable template = type switch
                    {
                        ManufacturingType.Ship => new CapitalShip
                        {
                            TypeID = name,
                            DisplayName = name,
                        },
                        ManufacturingType.Troop => new Regiment
                        {
                            TypeID = name,
                            DisplayName = name,
                        },
                        _ => new Building
                        {
                            TypeID = name,
                            DisplayName = name,
                            BuildingType = BuildingType.Mine,
                        },
                    };
                    template.ManufacturingFactionInstanceIDs = new List<string> { ownerId };
                    template.ResearchOrder = name == "Zulu" ? 0 : 1;
                    return template;
                })
                .ToArray();
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction owner = new Faction { InstanceID = ownerId };
            owner.SetHighestUnlockedOrder(type, 1);
            owner.RebuildResearchCatalog(templates);
            game.GetFactions().Add(owner);
            ServiceContainer container = new ServiceContainer();
            container.AddSingletonInstance(game);
            container.AddSingletonInstance(new ManufacturingQueries(game));
            ConstructionOrderController controller = new ConstructionOrderController(
                container.BuildServiceLocator(),
                TestPlayerRequests.RejectAll()
            );

            IReadOnlyList<IManufacturable> selection = controller.GetBuildSelection(tab, ownerId);

            CollectionAssert.AreEqual(
                new[] { "alpha", "Bravo", "Zulu" },
                selection.Select(template => template.GetDisplayName())
            );
        }

        [Test]
        public async Task TrySetConstructionOrderAsync_BuildCountExceedsFacilityCount_UsesDestinationCapacityAsync()
        {
            Building template = TestContent
                .Data.Buildings.Where(building =>
                    building.GetBuildingType()
                        is BuildingType.Mine
                            or BuildingType.Refinery
                            or BuildingType.Shipyard
                            or BuildingType.TrainingFacility
                            or BuildingType.ConstructionFacility
                )
                .First(building =>
                    ((IManufacturable)building).GetMaintenanceCost() == 0
                    && building.ManufacturingFactionInstanceIDs?.Count > 0
                );
            string ownerId = template.ManufacturingFactionInstanceIDs[0];
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction owner = new Faction { InstanceID = ownerId };
            owner.SetHighestUnlockedOrder(
                ManufacturingType.Building,
                ((IManufacturable)template).GetResearchOrder()
            );
            game.GetFactions().Add(owner);
            GalaxyPlanetSector sector = new GalaxyPlanetSector { InstanceID = "sector" };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet producer = CreatePlanet("producer", ownerId, 10);
            Planet destination = CreatePlanet("destination", ownerId, _destinationEnergyCapacity);
            game.AttachNode(producer, sector);
            game.AttachNode(destination, sector);
            game.AttachNode(CreateConstructionFacility(ownerId), producer);
            using GameSession session = TestContent.CreateGameSession(game);
            ConstructionOrderController controller = new ConstructionOrderController(
                session,
                TestPlayerRequests.Create(session, () => ownerId)
            );

            bool started = await controller.TrySetConstructionOrderAsync(
                producer,
                destination,
                template,
                _destinationEnergyCapacity
            );

            Assert.IsTrue(started);
            Assert.AreEqual(_destinationEnergyCapacity, destination.GetChildren<Building>().Count);
            Assert.AreEqual(
                _destinationEnergyCapacity,
                producer.GetManufacturingQueue()[ManufacturingType.Building].Count
            );
        }

        [Test]
        public void GetBuildSelection_ShipyardTab_ExcludesLockedTechnologies()
        {
            List<IManufacturable> templates = TestContent
                .Data.CapitalShips.Cast<IManufacturable>()
                .Concat(TestContent.Data.Starfighters)
                .Where(template => template.ManufacturingFactionInstanceIDs?.Count > 0)
                .ToList();
            IGrouping<string, IManufacturable> ownerTemplates = templates
                .SelectMany(template =>
                    template.ManufacturingFactionInstanceIDs.Select(ownerId => new
                    {
                        ownerId,
                        template,
                    })
                )
                .GroupBy(entry => entry.ownerId, entry => entry.template)
                .First(group =>
                    group.Select(template => template.GetResearchOrder()).Distinct().Count() > 1
                );
            string ownerId = ownerTemplates.Key;
            int unlockedOrder = ownerTemplates.Min(template => template.GetResearchOrder());
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction owner = new Faction { InstanceID = ownerId };
            owner.SetHighestUnlockedOrder(ManufacturingType.Ship, unlockedOrder);
            owner.RebuildResearchCatalog(templates.ToArray());
            game.GetFactions().Add(owner);
            FogOfWarCommands fogOfWar = new FogOfWarCommands(game);
            MovementCommands movement = new MovementCommands(
                game,
                fogOfWar,
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            ManufacturingCommands manufacturing = new ManufacturingCommands(
                game,
                new FleetCommands(game),
                new ManufacturingQueries(game),
                movement
            );
            ConstructionOrderController controller = CreateController(game, manufacturing);

            IReadOnlyList<IManufacturable> selection = controller.GetBuildSelection(
                FacilityWindowTab.Shipyards,
                ownerId
            );

            Assert.IsNotEmpty(selection);
            Assert.IsTrue(
                ownerTemplates.Any(template => template.GetResearchOrder() > unlockedOrder)
            );
            Assert.IsTrue(selection.All(template => template.GetResearchOrder() <= unlockedOrder));
        }

        [Test]
        public void GetBuildSelection_ConstructionTab_IncludesAllApplicableBuildings()
        {
            List<IManufacturable> templates = TestContent
                .Data.Buildings.Cast<IManufacturable>()
                .Where(template => template.ManufacturingFactionInstanceIDs?.Count > 0)
                .ToList();
            string ownerId = templates
                .SelectMany(template =>
                    template.ManufacturingFactionInstanceIDs.Select(factionId =>
                        (FactionId: factionId, Building: (Building)template)
                    )
                )
                .GroupBy(candidate => candidate.FactionId)
                .First(group =>
                    group.Any(candidate =>
                        candidate.Building.GetBuildingType() == BuildingType.Defense
                    )
                    && group.Any(candidate =>
                        candidate.Building.GetBuildingType() == BuildingType.Weapon
                    )
                )
                .Key;
            IManufacturable[] applicableTemplates = templates
                .Where(template => template.ManufacturingFactionInstanceIDs.Contains(ownerId))
                .ToArray();
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction owner = new Faction { InstanceID = ownerId };
            owner.SetHighestUnlockedOrder(
                ManufacturingType.Building,
                applicableTemplates.Max(template => template.GetResearchOrder())
            );
            owner.RebuildResearchCatalog(applicableTemplates);
            game.GetFactions().Add(owner);
            FleetCommands fleetSystem = new FleetCommands(game);
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                fleetSystem,
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            ConstructionOrderController controller = CreateController(
                game,
                new ManufacturingCommands(
                    game,
                    fleetSystem,
                    new ManufacturingQueries(game),
                    movement
                )
            );

            IReadOnlyList<IManufacturable> selection = controller.GetBuildSelection(
                FacilityWindowTab.Construction,
                ownerId
            );

            CollectionAssert.AreEquivalent(applicableTemplates, selection);
            Assert.IsTrue(
                selection
                    .Cast<Building>()
                    .Any(building => building.GetBuildingType() == BuildingType.Defense)
            );
            Assert.IsTrue(
                selection
                    .Cast<Building>()
                    .Any(building => building.GetBuildingType() == BuildingType.Weapon)
            );
        }

        [Test]
        public void GetBuildEstimates_UnownedBuilding_ReturnsDeliveryTime(
            [Values(
                BuildingType.Mine,
                BuildingType.Refinery,
                BuildingType.ConstructionFacility,
                BuildingType.Shipyard,
                BuildingType.TrainingFacility,
                BuildingType.Defense,
                BuildingType.Weapon
            )]
                BuildingType buildingType,
            [Values(false, true)] bool remote
        )
        {
            const string ownerId = "owner";
            GameConfig config = TestConfig.Create();
            config.Movement.DistanceDivisor = 5;
            config.Movement.DefaultPersonnelHyperdrive = 100;
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = ownerId });
            GalaxyPlanetSector sector = new GalaxyPlanetSector { InstanceID = "sector" };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet producer = CreatePlanet("producer", ownerId, 10);
            game.AttachNode(producer, sector);
            game.AttachNode(CreateConstructionFacility(ownerId), producer);
            Planet destination = producer;
            if (remote)
            {
                destination = CreatePlanet("destination", ownerId, 10);
                destination.PositionX = 100;
                game.AttachNode(destination, sector);
            }
            FleetCommands fleetSystem = new FleetCommands(game);
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                fleetSystem,
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            ConstructionOrderController controller = CreateController(
                game,
                new ManufacturingCommands(
                    game,
                    fleetSystem,
                    new ManufacturingQueries(game),
                    movement
                )
            );
            Building template = new Building
            {
                InstanceID = "template",
                ConstructionCost = 10,
                BuildingType = buildingType,
            };

            ConstructionBuildEstimate estimate = controller
                .GetBuildEstimates(
                    producer,
                    destination,
                    new IManufacturable[] { template },
                    1,
                    new[] { 0 }
                )
                .Single();

            Assert.AreEqual(10, estimate.CompletionTicks);
            Assert.AreEqual(remote ? 20 : 0, estimate.DeploymentTicks);
            Assert.IsNull(template.OwnerInstanceID);
            Assert.IsNull(template.Movement);
        }

        /// <summary>
        /// Creates a construction controller with the active test services.
        /// </summary>
        /// <param name="game">The game graph under test.</param>
        /// <param name="manufacturing">The manufacturing commands under test.</param>
        /// <returns>A construction controller using those services.</returns>
        private static ConstructionOrderController CreateController(
            GameRoot game,
            ManufacturingCommands manufacturing
        )
        {
            ServiceContainer container = new ServiceContainer();
            container.AddSingletonInstance(game);
            container.AddSingletonInstance(manufacturing);
            container.AddSingletonInstance(new MovementQueries(game));
            container.AddSingletonInstance(new ManufacturingQueries(game));
            return new ConstructionOrderController(
                container.BuildServiceLocator(),
                TestPlayerRequests.RejectAll()
            );
        }

        /// <summary>
        /// Creates planet.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="energyCapacity">The energy capacity.</param>
        /// <returns>The created planet.</returns>
        private static Planet CreatePlanet(string instanceId, string ownerId, int energyCapacity)
        {
            return new Planet
            {
                InstanceID = instanceId,
                OwnerInstanceID = ownerId,
                IsColonized = true,
                EnergyCapacity = energyCapacity,
                NumRawResourceNodes = 10,
            };
        }

        /// <summary>
        /// Creates construction facility.
        /// </summary>
        /// <param name="ownerId">The owner id.</param>
        /// <returns>The created construction facility.</returns>
        private static Building CreateConstructionFacility(string ownerId)
        {
            return new Building
            {
                InstanceID = "construction-facility",
                OwnerInstanceID = ownerId,
                BuildingType = BuildingType.ConstructionFacility,
                ProductionType = ManufacturingType.Building,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }
    }
}
