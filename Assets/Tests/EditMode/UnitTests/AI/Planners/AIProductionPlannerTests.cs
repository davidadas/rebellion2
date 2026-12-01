using System;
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
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tests.AI.Helpers;

namespace Rebellion.Tests.AI.Planners
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed partial class AIProductionPlannerTests
    {
        [Test]
        public void Plan_TrainingCompetesWithConstructionBackbone_PreservesFullConstructionHub()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out _);
            game.Config.AI.Infrastructure.ConstructionFacilityPrimaryHubTargetCount = 5;
            game.Config.AI.Infrastructure.ConstructionFacilitySecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.TrainingFacilityHubTargetCount = 4;
            game.Config.AI.Infrastructure.IndustrialShieldTargetCount = 0;
            game.Config.AI.Infrastructure.PlanetaryWeaponTargetCount = 0;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "planet",
                faction.InstanceID,
                energyCapacity: 5
            );
            planet.SetPopularSupport(faction.InstanceID, 100);
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "construction",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            context.SetProductionDemands(
                new List<AIProductionDemand>
                {
                    new(
                        "construction",
                        AIProductionDemandKind.ConstructionFacility,
                        ManufacturingType.Building,
                        BuildingType.ConstructionFacility,
                        null,
                        4,
                        targetCount: 5,
                        baseDemandPercent: 100
                    ),
                    new(
                        "training",
                        AIProductionDemandKind.TrainingFacility,
                        ManufacturingType.Building,
                        BuildingType.TrainingFacility,
                        null,
                        4,
                        targetCount: 4,
                        baseDemandPercent: 100
                    ),
                }
            );

            new AIProductionPlanner().Plan(context);

            Assert.AreEqual(
                5,
                context.StrategicPlan.GetAllocatedInfrastructureTarget(
                    planet,
                    BuildingType.ConstructionFacility
                )
            );
            Assert.AreEqual(
                0,
                context.StrategicPlan.GetAllocatedInfrastructureTarget(
                    planet,
                    BuildingType.TrainingFacility
                )
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Plan_OnlyOneSiteFitsShipyardHub_AssignsConstructionToAlternative(
            bool reverseDemandOrder
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out _);
            game.Config.AI.Infrastructure.ConstructionFacilityPrimaryHubTargetCount = 5;
            game.Config.AI.Infrastructure.ConstructionFacilitySecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.ShipyardPrimaryHubTargetCount = 6;
            game.Config.AI.Infrastructure.ShipyardSecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.IndustrialShieldTargetCount = 0;
            game.Config.AI.Infrastructure.PlanetaryWeaponTargetCount = 0;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet shipyardSite = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "shipyard-site",
                faction.InstanceID,
                energyCapacity: 7
            );
            Planet constructionSite = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "construction-site",
                faction.InstanceID,
                energyCapacity: 5
            );
            shipyardSite.SetPopularSupport(faction.InstanceID, 100);
            constructionSite.SetPopularSupport(faction.InstanceID, 100);
            AITestSceneBuilder.AddProductionFacility(
                game,
                shipyardSite,
                "construction",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                shipyardSite,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            var demands = new List<AIProductionDemand>
            {
                new(
                    "construction",
                    AIProductionDemandKind.ConstructionFacility,
                    ManufacturingType.Building,
                    BuildingType.ConstructionFacility,
                    null,
                    4,
                    targetCount: 5,
                    baseDemandPercent: 100
                ),
                new(
                    "shipyard",
                    AIProductionDemandKind.Shipyard,
                    ManufacturingType.Building,
                    BuildingType.Shipyard,
                    null,
                    5,
                    targetCount: 6,
                    baseDemandPercent: 100
                ),
            };
            if (reverseDemandOrder)
                demands.Reverse();
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            context.SetProductionDemands(demands);

            new AIProductionPlanner().Plan(context);

            Assert.AreEqual(
                6,
                context.StrategicPlan.GetAllocatedInfrastructureTarget(
                    shipyardSite,
                    BuildingType.Shipyard
                )
            );
            Assert.AreEqual(
                5,
                context.StrategicPlan.GetAllocatedInfrastructureTarget(
                    constructionSite,
                    BuildingType.ConstructionFacility
                )
            );
            Assert.AreEqual(
                0,
                context.StrategicPlan.GetAllocatedInfrastructureTarget(
                    shipyardSite,
                    BuildingType.ConstructionFacility
                )
            );
        }

        /// <summary>
        /// Keeps a faction-wide construction shortage from allocating excess yards to another sector.
        /// </summary>
        /// <param name="committedCount">Yards already committed to the existing hub.</param>
        /// <param name="status">The manufacturing state of those yards.</param>
        /// <param name="expectedQuantity">The most additional yards that sector should request.</param>
        [TestCase(5, ManufacturingStatus.Complete, 0)]
        [TestCase(5, ManufacturingStatus.Building, 0)]
        [TestCase(5, ManufacturingStatus.Delivering, 0)]
        [TestCase(3, ManufacturingStatus.Complete, 2)]
        public void Plan_OtherSectorNeedsConstruction_LimitsEachSectorToItsOwnDeficit(
            int committedCount,
            ManufacturingStatus status,
            int expectedQuantity
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction _);
            game.Config.AI.Infrastructure.ConstructionFacilityPrimaryHubTargetCount = 5;
            game.Config.AI.Infrastructure.ConstructionFacilitySecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.IndustrialShieldTargetCount = 0;
            game.Config.AI.Infrastructure.PlanetaryWeaponTargetCount = 0;
            game.Config.AI.Infrastructure.FacilityConstructionLaneReserve = 0;
            PlanetSector established = AITestSceneBuilder.AddSector(game, "established");
            Planet hub = AITestSceneBuilder.AddPlanet(
                game,
                established,
                "existing-hub",
                faction.InstanceID,
                energyCapacity: 6
            );
            hub.SetPopularSupport(faction.InstanceID, 100);
            for (int index = 0; index < committedCount; index++)
            {
                Building building = AITestSceneBuilder.AddProductionFacility(
                    game,
                    hub,
                    "yard-" + index,
                    BuildingType.ConstructionFacility,
                    ManufacturingType.Building
                );
                building.ManufacturingStatus = status;
            }
            AITestSceneBuilder.AddProductionFacility(
                game,
                hub,
                "training",
                BuildingType.TrainingFacility,
                ManufacturingType.Troop
            );
            Planet alternative = AITestSceneBuilder.AddPlanet(
                game,
                established,
                "unmixed-site",
                faction.InstanceID,
                energyCapacity: 5
            );
            alternative.SetPopularSupport(faction.InstanceID, 100);
            PlanetSector underserved = AITestSceneBuilder.AddSector(game, "underserved");
            Planet smallSite = AITestSceneBuilder.AddPlanet(
                game,
                underserved,
                "small-site",
                faction.InstanceID,
                energyCapacity: 3
            );
            smallSite.SetPopularSupport(faction.InstanceID, 100);
            Building template = AITestSceneBuilder.CreateBuildingTemplate(
                "constructor",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            faction.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new(template),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            context.SetProductionDemands(
                new List<AIProductionDemand>
                {
                    new(
                        "construction",
                        AIProductionDemandKind.ConstructionFacility,
                        ManufacturingType.Building,
                        BuildingType.ConstructionFacility,
                        null,
                        10 - committedCount,
                        targetCount: 10,
                        baseDemandPercent: 100
                    ),
                }
            );

            new AIProductionPlanner().Plan(context);

            Assert.AreEqual(
                expectedQuantity,
                context
                    .ProductionDemands.Where(demand =>
                        demand.DestinationPlanet?.GetParent() == established
                    )
                    .Sum(demand => demand.QuantityNeeded)
            );
        }

        /// <summary>
        /// Prefers a full construction hub without rejecting usable smaller destinations.
        /// </summary>
        /// <param name="capacity">The existing producer's total building capacity.</param>
        /// <param name="hasLargerSite">Whether a planet fitting the preferred hub is available.</param>
        /// <param name="expectedTarget">The achievable target at the chosen destination.</param>
        [TestCase(1, false, 1)]
        [TestCase(3, false, 3)]
        [TestCase(4, false, 4)]
        [TestCase(5, false, 5)]
        [TestCase(3, true, 5)]
        public void Plan_ConstructionHubPreference_UsesBestFeasibleTarget(
            int capacity,
            bool hasLargerSite,
            int expectedTarget
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction _);
            game.Config.AI.Infrastructure.ConstructionFacilityPrimaryHubTargetCount = 5;
            game.Config.AI.Infrastructure.ConstructionFacilitySecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.IndustrialShieldTargetCount = 0;
            game.Config.AI.Infrastructure.PlanetaryWeaponTargetCount = 0;
            game.Config.AI.Infrastructure.FacilityConstructionLaneReserve = 0;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet producer = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "producer",
                faction.InstanceID,
                energyCapacity: capacity
            );
            producer.SetPopularSupport(faction.InstanceID, 100);
            AITestSceneBuilder.AddProductionFacility(
                game,
                producer,
                "existing-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            Planet largerSite = hasLargerSite
                ? AITestSceneBuilder.AddPlanet(
                    game,
                    sector,
                    "larger-site",
                    faction.InstanceID,
                    energyCapacity: 5
                )
                : null;
            largerSite?.SetPopularSupport(faction.InstanceID, 100);
            Building yard = AITestSceneBuilder.CreateBuildingTemplate(
                "yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            faction.ResearchQueue[ManufacturingType.Building] = new List<Technology> { new(yard) };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            context.SetProductionDemands(
                new List<AIProductionDemand>
                {
                    new(
                        "construction",
                        AIProductionDemandKind.ConstructionFacility,
                        ManufacturingType.Building,
                        BuildingType.ConstructionFacility,
                        null,
                        5,
                        targetCount: 5,
                        baseDemandPercent: 100
                    ),
                }
            );

            new AIProductionPlanner().Plan(context);

            if (expectedTarget == 1)
            {
                Assert.IsEmpty(context.ProductionDemands);
                return;
            }
            AIProductionDemand demand = context.ProductionDemands.Single();
            Planet expectedDestination = largerSite ?? producer;
            Assert.AreSame(expectedDestination, demand.DestinationPlanet);
            Assert.AreEqual(expectedTarget, demand.TargetCount);
            Assert.AreEqual(hasLargerSite ? 4 : expectedTarget - 1, demand.QuantityNeeded);
            Assert.AreEqual(
                expectedTarget,
                context.StrategicPlan.GetAllocatedInfrastructureTarget(
                    expectedDestination,
                    BuildingType.ConstructionFacility
                )
            );
        }

        [TestCase(BuildingType.ConstructionFacility, 5)]
        [TestCase(BuildingType.Shipyard, 6)]
        [TestCase(BuildingType.TrainingFacility, 4)]
        public void Plan_PlannedIndustrialAndDefenseSlots_PlacesEconomyOnAnotherPlanet(
            BuildingType facilityType,
            int facilityTarget
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction _);
            game.Config.AI.Infrastructure.IndustrialShieldTargetCount = 1;
            game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit = 2;
            game.Config.AI.Infrastructure.ConstructionFacilityPrimaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.ConstructionFacilitySecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.ShipyardPrimaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.ShipyardSecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.TrainingFacilityHubTargetCount = 0;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet hub = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "hub",
                faction.InstanceID,
                energyCapacity: facilityTarget + 1,
                rawResourceNodes: 10
            );
            Planet economy = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "economy",
                faction.InstanceID,
                rawResourceNodes: 1
            );
            hub.SetPopularSupport(faction.InstanceID, 100);
            economy.SetPopularSupport(faction.InstanceID, 100);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            Assert.IsTrue(
                context.StrategicPlan.TryAllocateInfrastructureHub(
                    hub,
                    facilityType,
                    facilityTarget
                )
            );

            PlanProduction(context);
            var demands = context.ProductionDemands;

            Assert.IsFalse(
                demands.Any(d =>
                    d.DestinationPlanet == hub
                    && d.Kind is AIProductionDemandKind.Mine or AIProductionDemandKind.Refinery
                )
            );
            Assert.IsTrue(
                demands.Any(d =>
                    d.DestinationPlanet == economy && d.Kind == AIProductionDemandKind.Mine
                )
            );
        }

        [Test]
        public void Plan_WithMultipleEconomyDestinations_RequestsOneBuildingPerDestination()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            for (int index = 0; index < 3; index++)
            {
                Planet planet = AITestSceneBuilder.AddPlanet(
                    game,
                    system,
                    $"resource-world-{index}",
                    empire.InstanceID,
                    energyCapacity: 20,
                    rawResourceNodes: 4
                );
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    planet,
                    $"construction-yard-{index}",
                    BuildingType.ConstructionFacility,
                    ManufacturingType.Building
                );
            }
            empire.PendingRefinedMaterialFacilityIDs.Add("waiting-production-facility");

            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            PlanProduction(context);

            List<AIProductionDemand> economyDemands = context
                .ProductionDemands.Where(demand =>
                    demand.Kind is AIProductionDemandKind.Mine or AIProductionDemandKind.Refinery
                )
                .ToList();

            Assert.Greater(economyDemands.Count, 1);
            Assert.IsTrue(economyDemands.All(demand => demand.QuantityNeeded == 1));
        }

        [Test]
        public void Plan_WithOwnedNonOperationalOuterRimPlanet_AddsEconomyDemand()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "outer-rim");
            sector.SectorType = PlanetSectorType.OuterRim;
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "claimed-world",
                empire.InstanceID,
                energyCapacity: 10,
                rawResourceNodes: 5
            );
            planet.IsColonized = false;
            empire.PendingRefinedMaterialFacilityIDs.Add("waiting-production-facility");

            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            PlanProduction(context);
            var demands = context.ProductionDemands;

            Assert.IsTrue(
                demands.Any(demand =>
                    demand.Kind is AIProductionDemandKind.Mine or AIProductionDemandKind.Refinery
                    && demand.DestinationPlanet == planet
                )
            );
        }

        [Test]
        public void Plan_WithLowestRefineryCountAtFullEnergy_TargetsEligiblePlanet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet fullPlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "full-world",
                empire.InstanceID,
                energyCapacity: 1,
                rawResourceNodes: 1
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                fullPlanet,
                "full-world-mine",
                BuildingType.Mine,
                ManufacturingType.None
            );
            Planet eligiblePlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "eligible-world",
                empire.InstanceID,
                energyCapacity: 20,
                rawResourceNodes: 2
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                eligiblePlanet,
                "eligible-world-mine",
                BuildingType.Mine,
                ManufacturingType.None
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                eligiblePlanet,
                "eligible-world-refinery",
                BuildingType.Refinery,
                ManufacturingType.None
            );
            empire.PendingRefinedMaterialFacilityIDs.Add("waiting-production-facility");
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            PlanProduction(context);
            AIProductionDemand demand = context.ProductionDemands.Single(item =>
                item.Kind == AIProductionDemandKind.Refinery
            );

            Assert.AreSame(eligiblePlanet, demand.DestinationPlanet);
        }

        [Test]
        public void Plan_DefenseLayoutUsesAllSpace_ExcludesEconomyDemand()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "defense-reserve-world",
                empire.InstanceID,
                energyCapacity: game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit
                    + game.Config.AI.Infrastructure.PlanetaryWeaponTargetCount,
                rawResourceNodes: 4
            );
            planet.IsHeadquarters = true;
            empire.HQInstanceID = planet.InstanceID;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            PlanProduction(context);
            var demands = context.ProductionDemands;

            Assert.IsFalse(
                demands.Any(demand =>
                    demand.Kind is AIProductionDemandKind.Mine or AIProductionDemandKind.Refinery
                )
            );
        }

        [TestCase(AIProductionDemandKind.Mine)]
        [TestCase(AIProductionDemandKind.Refinery)]
        public void Plan_EconomySiteReservedForTraining_OffersAnAvailableDestination(
            AIProductionDemandKind kind
        )
        {
            AITurnContext context = CreateEconomyPlacementContext(kind, true, out Planet economy);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(proposal => proposal.Demand.Kind == kind && proposal.CanSelect(context));

            Assert.AreSame(economy, proposal.Destination);
        }

        [TestCase(AIProductionDemandKind.Mine)]
        [TestCase(AIProductionDemandKind.Refinery)]
        public void Plan_TrainingReservesAllEconomySpace_OmitsUnplaceableDemand(
            AIProductionDemandKind kind
        )
        {
            AITurnContext context = CreateEconomyPlacementContext(kind, false, out Planet _);

            PlanProduction(context);

            Assert.IsFalse(context.ProductionDemands.Any(demand => demand.Kind == kind));
        }

        [TestCase(1, 2, false, false, "a-interdictor")]
        [TestCase(2, 2, false, false, "z-warship")]
        [TestCase(3, 2, false, false, "z-warship")]
        [TestCase(2, 3, false, false, "a-interdictor")]
        [TestCase(2, 0, false, false, "a-interdictor")]
        [TestCase(2, 2, true, false, "a-interdictor")]
        [TestCase(2, 2, false, true, "z-warship")]
        public void Plan_ProjectedInterdictorsAtPreference_PrefersOtherEligibleHulls(
            int existingCount,
            int preferredCount,
            bool onlyInterdictors,
            bool pending,
            string expectedType
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Selection.PreferredInterdictionCountPerFleet = preferredCount;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "producer",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "yard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            game.AttachNode(fleet, planet);
            for (int index = 0; index < existingCount; index++)
            {
                CapitalShip existing = AITestSceneBuilder.CreateCapitalShip(
                    "existing-" + index,
                    empire.InstanceID
                );
                existing.HasGravityWell = true;
                if (pending)
                {
                    if (index == 0)
                        existing.ManufacturingStatus = ManufacturingStatus.Building;
                    else
                        existing.Movement = TestMovement.Create(transitTicks: 10);
                }
                game.AttachNode(existing, fleet);
            }
            CapitalShip interdictor = AITestSceneBuilder.CreateCapitalShip(
                "a-interdictor",
                empire.InstanceID
            );
            interdictor.HasGravityWell = true;
            interdictor.MaintenanceCost = 0;
            CapitalShip warship = AITestSceneBuilder.CreateCapitalShip(
                "z-warship",
                empire.InstanceID
            );
            warship.MaintenanceCost = 0;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(interdictor),
            };
            if (!onlyInterdictors)
                empire.ResearchQueue[ManufacturingType.Ship].Add(new Technology(warship));
            AITurnContext context = AITestSceneBuilder.CreateContext(
                game,
                empire,
                random: new StubRNG()
            );
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        "hull",
                        AIProductionDemandKind.FleetCapitalShip,
                        ManufacturingType.Ship,
                        BuildingType.None,
                        fleet,
                        1,
                        capitalFirepowerDeficit: 100
                    ),
                }
            );

            AIManufactureProposal proposal = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .Single();

            Assert.AreEqual(expectedType, proposal.Product.GetReference().GetTypeID());
        }

        [Test]
        public void Plan_UnrankedFleetsWithSevenAndOneYard_AssignsLargeHullToHigherScoringFleet()
        {
            AITurnContext context = CreateYardAllocationContext(out Planet large, out Planet small);
            context.SetFleetProductionPriorities(Array.Empty<Fleet>());

            List<AIManufactureProposal> proposals = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .ToList();
            foreach (AIManufactureProposal proposal in proposals)
            {
                proposal.SetScore(proposal.Demand.Id == "primary" ? 1 : 2);
                context.AddProposal(proposal);
            }
            List<AIManufactureProposal> selected = new AISelectionPhase()
                .Select(context)
                .OfType<AIManufactureProposal>()
                .ToList();

            Assert.AreEqual(2, selected.Count);
            Assert.AreEqual("secondary", selected[0].Demand.Id);
            Assert.AreSame(large, selected[0].ProducerPlanet);
            Assert.AreEqual("a-large-hull", selected[0].Product.GetReference().GetTypeID());
            Assert.AreEqual("primary", selected[1].Demand.Id);
            Assert.AreSame(small, selected[1].ProducerPlanet);
            Assert.AreEqual("z-small-hull", selected[1].Product.GetReference().GetTypeID());
            Assert.IsTrue(selected.All(proposal => proposal.ManufacturingCount == 1));
        }

        [TestCase(139, false)]
        [TestCase(140, true)]
        [TestCase(180, true)]
        public void Plan_HullBuildTimeLimit_ExcludesOnlyHullsAboveLimit(int limit, bool allowsSmall)
        {
            AITurnContext context = CreateYardAllocationContext(out Planet _, out Planet small);
            context.Game.Config.AI.Infrastructure.CapitalShipMaximumBuildTicks = limit;

            AIManufactureProposal proposal = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .First();

            Assert.AreEqual(
                allowsSmall,
                proposal.ProducerAlternatives.Any(alternative =>
                    alternative.ProducerPlanet == small
                )
            );
        }

        [Test]
        public void Plan_NoUsefulHullWithinYardLimit_DoesNotSubstituteAnUnneededHull()
        {
            AITurnContext context = CreateYardAllocationContext(out Planet _, out Planet small);
            CapitalShip smallHull = (CapitalShip)
                context.Faction.ResearchQueue[ManufacturingType.Ship][1].GetReference();
            smallHull.PrimaryWeapons[PrimaryWeaponType.Turbolaser][0] = 0;

            AIManufactureProposal proposal = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .First();

            Assert.IsFalse(
                proposal.ProducerAlternatives.Any(alternative =>
                    alternative.ProducerPlanet == small
                )
            );
        }

        [TestCase(AIProductionDemandKind.FleetSeedCapitalShip)]
        [TestCase(AIProductionDemandKind.ColonizationFleetSeedCapitalShip)]
        public void Plan_NewFleetHullDemand_RespectsProducerBuildTimeLimit(
            AIProductionDemandKind kind
        )
        {
            AITurnContext context = CreateYardAllocationContext(out Planet large, out Planet small);
            foreach (Technology technology in context.Faction.ResearchQueue[ManufacturingType.Ship])
                ((CapitalShip)technology.GetReference()).Roles.Add(CapitalShipRole.Transport);
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        "seed",
                        kind,
                        ManufacturingType.Ship,
                        BuildingType.None,
                        large,
                        1,
                        capitalShipRole: AICapitalShipProductionRole.TroopTransport
                    ),
                }
            );

            AIManufactureProposal proposal = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .Single();

            Assert.AreSame(large, proposal.ProducerPlanet);
            string expectedType =
                kind == AIProductionDemandKind.ColonizationFleetSeedCapitalShip
                    ? "z-small-hull"
                    : "a-large-hull";
            Assert.AreEqual(expectedType, proposal.Product.GetReference().GetTypeID());
            AIManufactureProposal alternative = proposal.ProducerAlternatives.Single(item =>
                item.ProducerPlanet == small
            );
            Assert.AreEqual("z-small-hull", alternative.Product.GetReference().GetTypeID());
        }

        [Test]
        public void Plan_BusyLargeYard_PreservesItsExistingOrder()
        {
            AITurnContext context = CreateYardAllocationContext(out Planet large, out Planet _);
            CapitalShip existing = AITestSceneBuilder.CreateCapitalShip(
                "existing-order",
                context.Faction.InstanceID
            );
            existing.ManufacturingStatus = ManufacturingStatus.Building;
            existing.ConstructionCost = 1000;
            context.Game.AttachNode(existing, context.FleetProductionPriorities[0]);
            large.AddToManufacturingQueue(existing);

            new AIProductionPlanner().Plan(context);

            CollectionAssert.AreEqual(
                new[] { existing },
                large.GetManufacturingQueue()[ManufacturingType.Ship]
            );
        }

        [Test]
        public void Plan_PriorityFleetNeedsTwoHulls_UsesTwoYardsWithoutOverproducing()
        {
            AITurnContext context = CreateYardAllocationContext(out Planet large, out Planet _);
            Planet secondLarge = AITestSceneBuilder.AddPlanet(
                context.Game,
                large.GetParentOfType<PlanetSector>(),
                "second-large",
                context.Faction.InstanceID
            );
            for (int index = 0; index < 7; index++)
                AITestSceneBuilder.AddProductionFacility(
                    context.Game,
                    secondLarge,
                    "second-yard-" + index,
                    BuildingType.Shipyard,
                    ManufacturingType.Ship,
                    processRate: 10
                );
            AIProductionDemand original = context.ProductionDemands[0];
            Fleet[] priorities = context.FleetProductionPriorities.ToArray();
            context = AITestSceneBuilder.CreateContext(
                context.Game,
                context.Faction,
                random: new SequenceRNG(intValues: new[] { 0 })
            );
            context.SetFleetProductionPriorities(priorities);
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        original.Id,
                        original.Kind,
                        original.ManufacturingType,
                        original.BuildingType,
                        original.Destination,
                        1,
                        capitalFirepowerDeficit: original.CapitalFirepowerDeficit * 2,
                        baseDemandPercent: original.BaseDemandPercent
                    ),
                }
            );
            foreach (AIProposal proposal in new AIProductionPlanner().Plan(context))
            {
                proposal.SetScore(1);
                context.AddProposal(proposal);
            }

            List<AIManufactureProposal> selected = new AISelectionPhase()
                .Select(context)
                .OfType<AIManufactureProposal>()
                .ToList();

            Assert.AreEqual(2, selected.Count);
            CollectionAssert.AreEquivalent(
                new[] { large, secondLarge },
                selected.Select(proposal => proposal.ProducerPlanet)
            );
            Assert.IsTrue(selected.All(proposal => proposal.ManufacturingCount == 1));
        }

        [TestCase(AIProductionDemandKind.ColonizationFleetSeedCapitalShip, true, 0)]
        [TestCase(AIProductionDemandKind.ColonizationFleetSeedCapitalShip, true, 30)]
        [TestCase(AIProductionDemandKind.ColonizationFleetSeedCapitalShip, false, 0)]
        [TestCase(AIProductionDemandKind.FleetCapitalShip, true, 0)]
        [TestCase(AIProductionDemandKind.FleetCapitalShip, true, 30)]
        [TestCase(AIProductionDemandKind.FleetCapitalShip, false, 0)]
        public void Plan_ColonizationHullDemand_OnlyProposesTransportRoleHulls(
            AIProductionDemandKind kind,
            bool hasTransport,
            int transportWeaponStrength
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction _);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "producer",
                faction.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "yard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("colonizer", faction.InstanceID);
            fleet.RoleType = FleetRoleType.Colonization;
            game.AttachNode(fleet, planet);
            CapitalShip warship = AITestSceneBuilder.CreateCapitalShip(
                "a-warship",
                faction.InstanceID,
                combatStrength: 1000,
                regimentCapacity: 4,
                starfighterCapacity: 6
            );
            warship.Roles.Add(CapitalShipRole.PrimaryLine);
            CapitalShip interdictor = AITestSceneBuilder.CreateCapitalShip(
                "b-interdictor",
                faction.InstanceID,
                combatStrength: 0,
                regimentCapacity: 4,
                starfighterCapacity: 0
            );
            interdictor.HasGravityWell = true;
            interdictor.Roles.Add(CapitalShipRole.Transport);
            CapitalShip planetDestroyer = AITestSceneBuilder.CreateCapitalShip(
                "c-planet-destroyer",
                faction.InstanceID,
                combatStrength: 0,
                regimentCapacity: 4,
                starfighterCapacity: 0
            );
            planetDestroyer.CanDestroyPlanets = true;
            planetDestroyer.Roles.Add(CapitalShipRole.Transport);
            CapitalShip carrier = AITestSceneBuilder.CreateCapitalShip(
                "d-carrier",
                faction.InstanceID,
                combatStrength: 0,
                regimentCapacity: 0,
                starfighterCapacity: 6
            );
            carrier.Roles.Add(CapitalShipRole.Carrier);
            CapitalShip unclassifiedHull = AITestSceneBuilder.CreateCapitalShip(
                "e-unclassified",
                faction.InstanceID,
                combatStrength: 0,
                regimentCapacity: 4,
                starfighterCapacity: 0
            );
            CapitalShip transport = AITestSceneBuilder.CreateCapitalShip(
                "z-transport",
                faction.InstanceID,
                combatStrength: transportWeaponStrength,
                regimentCapacity: 2,
                starfighterCapacity: 0
            );
            transport.Roles.Add(CapitalShipRole.Transport);
            faction.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(warship),
                new Technology(interdictor),
                new Technology(planetDestroyer),
                new Technology(carrier),
                new Technology(unclassifiedHull),
            };
            if (hasTransport)
                faction.ResearchQueue[ManufacturingType.Ship].Add(new Technology(transport));
            AITurnContext context = AITestSceneBuilder.CreateContext(
                game,
                faction,
                random: new SequenceRNG(intValues: new[] { 0 })
            );
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        "colonization",
                        kind,
                        ManufacturingType.Ship,
                        BuildingType.None,
                        kind == AIProductionDemandKind.FleetCapitalShip ? fleet : planet,
                        1,
                        capitalShipRole: AICapitalShipProductionRole.TroopTransport,
                        regimentCapacityDeficit: 2
                    ),
                }
            );

            List<AIManufactureProposal> proposals = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .ToList();

            if (hasTransport)
            {
                Assert.AreEqual(1, proposals.Count);
                Assert.AreSame(transport, proposals.Single().Product.GetReference());
            }
            else
            {
                Assert.IsEmpty(proposals);
            }
        }

        [Test]
        public void Plan_IndustrialHubNeedsDefenseSpace_ChoosesPlanetFittingFinishedLayout()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction _);
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            game.Config.AI.Infrastructure.FacilityConstructionLaneReserve = 0;
            game.Config.AI.Infrastructure.ShipyardPrimaryHubTargetCount = 6;
            game.Config.AI.Infrastructure.ShipyardSecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.IndustrialShieldTargetCount = 1;
            game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit = 2;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet producer = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "producer",
                faction.InstanceID,
                energyCapacity: 3
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                producer,
                "constructor",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AddMaintenanceCapacity(game, producer, 1);
            AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "a-tight",
                faction.InstanceID,
                energyCapacity: 6
            );
            Planet spacious = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "z-fit",
                faction.InstanceID,
                energyCapacity: 7
            );
            Building yard = AITestSceneBuilder.CreateBuildingTemplate(
                "yard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            faction.ResearchQueue[ManufacturingType.Building] = new List<Technology> { new(yard) };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            context.SetProductionDemands(
                new List<AIProductionDemand>
                {
                    new(
                        "industry",
                        AIProductionDemandKind.Shipyard,
                        ManufacturingType.Building,
                        BuildingType.Shipyard,
                        null,
                        6,
                        targetCount: 6,
                        baseDemandPercent: 100
                    ),
                }
            );

            var proposals = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .ToList();

            Assert.IsNotEmpty(context.ProductionDemands);
            Assert.IsNotEmpty(proposals);
            Assert.IsTrue(proposals.All(proposal => proposal.Destination == spacious));
            Assert.AreEqual(
                6,
                context.StrategicPlan.GetAllocatedInfrastructureTarget(
                    spacious,
                    BuildingType.Shipyard
                )
            );
            Assert.AreEqual(
                0,
                context.StrategicPlan.GetAvailableConstructionSpace(spacious, BuildingType.Refinery)
            );
            Assert.IsEmpty(spacious.GetAllBuildings());
        }

        [TestCase(5, 4)]
        [TestCase(4, 0)]
        public void Plan_PrimaryHubUnavailable_RequiresSpaceForSecondaryHubAndShield(
            int energyCapacity,
            int expectedQuantity
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction _);
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            game.Config.AI.Infrastructure.FacilityConstructionLaneReserve = 0;
            game.Config.AI.Infrastructure.ShipyardPrimaryHubTargetCount = 6;
            game.Config.AI.Infrastructure.ShipyardSecondaryHubTargetCount = 4;
            game.Config.AI.Infrastructure.IndustrialShieldTargetCount = 1;
            game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit = 2;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet producer = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "producer",
                faction.InstanceID,
                energyCapacity: 3
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                producer,
                "constructor",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AddMaintenanceCapacity(game, producer, 1);
            AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "destination",
                faction.InstanceID,
                energyCapacity: energyCapacity
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        "industry",
                        AIProductionDemandKind.Shipyard,
                        ManufacturingType.Building,
                        BuildingType.Shipyard,
                        null,
                        6,
                        targetCount: 6,
                        baseDemandPercent: 100
                    ),
                }
            );

            new AIProductionPlanner().Plan(context);

            Assert.AreEqual(
                expectedQuantity,
                context
                    .ProductionDemands.Where(demand =>
                        demand.Kind == AIProductionDemandKind.Shipyard
                    )
                    .Sum(demand => demand.QuantityNeeded)
            );
        }

        [TestCase(BuildingType.Defense)]
        [TestCase(BuildingType.Weapon)]
        public void Plan_ThreatenedQueuedDefense_KeepsEmergencyPriorityWithoutRestarting(
            BuildingType type
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction enemy);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "producer",
                faction.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            Building defense = AITestSceneBuilder.CreateBuildingTemplate("defense", type);
            defense.OwnerInstanceID = faction.InstanceID;
            defense.ShieldStrength = type == BuildingType.Defense ? 80 : 0;
            AITurnContext setup = AITestSceneBuilder.CreateContext(game, faction);
            Assert.IsTrue(setup.Manufacturing.Enqueue(planet, defense, planet));
            defense.ManufacturingProgress = 3;
            Fleet hostile = EntityFactory.CreateFleet("hostile", enemy.InstanceID);
            hostile.Movement = TestMovement.Create(transitTicks: 10);
            game.AttachNode(hostile, planet);
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip("hostile-ship", enemy.InstanceID),
                hostile
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            context.SetProductionDemands(new AIProductionDemandGenerator().BuildDemands(context));
            List<AIProposal> proposals = new AIProductionPlanner().Plan(context);
            AIProductionDemand ongoing = context.ProductionDemands.Single(item =>
                ReferenceEquals(item.ExistingOrder, defense)
            );
            Assert.IsTrue(ongoing.IsEmergencyDefense);
            AIManufactureProposal expansion = new AIManufactureProposal(
                new AIProductionDemand(
                    "expansion",
                    AIProductionDemandKind.ConstructionFacility,
                    ManufacturingType.Building,
                    BuildingType.ConstructionFacility,
                    planet,
                    1,
                    targetCount: 2,
                    baseDemandPercent: 100
                ),
                planet,
                new Technology(
                    AITestSceneBuilder.CreateBuildingTemplate(
                        "expansion-yard",
                        BuildingType.ConstructionFacility,
                        ManufacturingType.Building
                    )
                ),
                false,
                replacedOrder: context.Assessment.GetReplaceableManufacturingOrder(
                    planet,
                    ManufacturingType.Building
                )
            );
            context.AddProposals(proposals);
            context.AddProposal(expansion);
            new AIScoringPhase().Execute(context);
            Assert.Greater(expansion.Score, 0);

            List<AIProposal> selected = new AISelectionPhase().Select(context);
            foreach (AIProposal proposal in selected)
                proposal.Execute(context);

            CollectionAssert.DoesNotContain(selected, expansion);
            Assert.AreSame(
                defense,
                planet.GetManufacturingQueue()[ManufacturingType.Building].Single()
            );
            Assert.AreEqual(3, defense.ManufacturingProgress);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void Plan_MultipleHullDeficits_ProposesOnlyTheNextHull(
            bool combatStrength,
            bool targetsCapitalShips
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "producer",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "yard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            game.AttachNode(fleet, planet);
            CapitalShip template = AITestSceneBuilder.CreateCapitalShip(
                "hull",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            template.MaintenanceCost = 0;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(template),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        "hulls",
                        AIProductionDemandKind.FleetCapitalShip,
                        ManufacturingType.Ship,
                        BuildingType.None,
                        fleet,
                        1,
                        referencePlanet: targetsCapitalShips ? planet : null,
                        combatStrengthDeficit: combatStrength
                            ? 3
                                * (
                                    targetsCapitalShips
                                        ? context.Assessment.GetProjectedCapitalShipCombatValueAgainstCapitalShips(
                                            template
                                        )
                                        : context.Assessment.GetProjectedCapitalShipCombatValue(
                                            template
                                        )
                                )
                            : 0,
                        capitalFirepowerDeficit: combatStrength
                            ? 0
                            : 3
                                * SpaceCombatStrengthCalculator.GetCapitalShipFirepowerAgainstCapitalShips(
                                    template
                                )
                    ),
                }
            );

            List<AIManufactureProposal> proposals = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .ToList();

            Assert.AreEqual(1, proposals.Count);
            Assert.IsTrue(proposals.All(proposal => proposal.ManufacturingCount == 1));
            Assert.IsEmpty(fleet.GetChildren<CapitalShip>());
        }

        [Test]
        public void Plan_WithClaimedUncolonizedPlanet_AddsColonyManufactureProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet producer = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "producer",
                empire.InstanceID,
                rawResourceNodes: 2
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                producer,
                "construction-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            Planet colony = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "colony",
                empire.InstanceID,
                rawResourceNodes: 2
            );
            colony.IsColonized = false;
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("garrison", empire.InstanceID),
                colony
            );
            Building mine = AITestSceneBuilder.CreateBuildingTemplate(
                "mine-template",
                BuildingType.Mine
            );
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(mine),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.Colony);

            Assert.AreSame(producer, proposal.ProducerPlanet);
            Assert.AreSame(colony, proposal.Destination);
            Assert.AreSame(mine, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithMineDemandAndUnlockedMine_AddsManufactureProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector planetSector = AITestSceneBuilder.AddSector(game, "sector1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                planetSector,
                "resource-world",
                empire.InstanceID,
                rawResourceNodes: 4
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "construction-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AITestSceneBuilder.AddPlanet(
                game,
                planetSector,
                "resource-expansion-world",
                empire.InstanceID,
                energyCapacity: 20,
                rawResourceNodes: 4
            );
            empire.PendingRawMaterialFacilityIDs.Add("construction-yard");
            Building mine = AITestSceneBuilder.CreateBuildingTemplate(
                "mine-template",
                BuildingType.Mine
            );
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(mine),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = PlanProduction(context);

            Assert.IsTrue(
                proposals
                    .OfType<AIManufactureProposal>()
                    .Any(proposal => proposal.Demand.Kind == AIProductionDemandKind.Mine)
            );
        }

        [Test]
        public void Plan_WithAdvancedShipyardUnlocked_SelectsFasterFacility()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            game.Config.AI.Infrastructure.FacilityConstructionLaneReserve = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "construction-world",
                empire.InstanceID,
                energyCapacity: 20,
                rawResourceNodes: 2
            );
            planet.SetPopularSupport(empire.InstanceID, 100);
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "construction-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AddResourceEconomy(game, planet);
            Building shipyard = AITestSceneBuilder.CreateBuildingTemplate(
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            shipyard.ProductionRates[ManufacturingType.Ship] = 4;
            shipyard.ResearchOrder = 0;
            Building advancedShipyard = AITestSceneBuilder.CreateBuildingTemplate(
                "advanced-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            advancedShipyard.ProductionRates[ManufacturingType.Ship] = 2;
            advancedShipyard.ResearchOrder = 5;
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(shipyard),
                new Technology(advancedShipyard),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.Shipyard);

            Assert.AreSame(advancedShipyard, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithFacilityUpgradeExactlyAtNetMaintenanceBudget_SelectsUpgrade()
        {
            (
                GameRoot game,
                Faction empire,
                Planet _,
                Building replacement,
                Building advancedShipyard,
                int maintenanceBudget
            ) = CreateFacilityUpgradeScene(0);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.BuildingUpgrade);

            Assert.AreSame(replacement, proposal.Demand.BuildingToReplace);
            Assert.AreSame(advancedShipyard, proposal.Product.GetReference());
            Assert.AreEqual(maintenanceBudget, proposal.GetMaintenanceCost());
        }

        [Test]
        public void Plan_WithFacilityUpgradeOneOverNetMaintenanceBudget_DoesNotAddUpgrade()
        {
            (GameRoot game, Faction empire, Planet _, Building _, Building _, int _) =
                CreateFacilityUpgradeScene(1);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = PlanProduction(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIManufactureProposal>()
                    .Any(item => item.Demand.Kind == AIProductionDemandKind.BuildingUpgrade)
            );
        }

        [Test]
        public void Plan_WithoutAuthoredFacilityUpgrade_DoesNotAddUpgrade()
        {
            (GameRoot game, Faction empire, Planet planet, Building _, Building _, int _) =
                CreateFacilityUpgradeScene(0);
            foreach (Building facility in planet.GetChildren<Building>())
                facility.Upgrades.Clear();
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = PlanProduction(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIManufactureProposal>()
                    .Any(item => item.Demand.Kind == AIProductionDemandKind.BuildingUpgrade)
            );
        }

        [Test]
        public void Plan_WithShipyardExactlyAtMaintenanceBudget_SelectsShipyard()
        {
            (GameRoot game, Faction empire, Building shipyard, Building _) =
                CreateShipyardSelectionScene(3, 4);
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(shipyard),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.Shipyard);

            Assert.AreEqual(
                100,
                ResourceProductionQueries.GetBaseMaintenanceHeadroom(game, empire)
            );
            Assert.AreSame(shipyard, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithPrimaryHubAndGlobalHeadroom_SelectsFasterShipyard()
        {
            (GameRoot game, Faction empire, Building _, Building fasterShipyard) =
                CreateShipyardSelectionScene(3, 4);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.Shipyard);

            Assert.AreSame(fasterShipyard, proposal.Product.GetReference());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Plan_ShipyardWithoutPositiveShipRate_DoesNotExpandShipProduction(
            bool includeZeroRate
        )
        {
            (GameRoot game, Faction empire, Building shipyard, Building _) =
                CreateShipyardSelectionScene(3, 4);
            shipyard.ProductionRates = new() { [ManufacturingType.Building] = 1 };
            if (includeZeroRate)
                shipyard.ProductionRates[ManufacturingType.Ship] = 0;
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(shipyard),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = PlanProduction(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIManufactureProposal>()
                    .Any(item => item.Demand.Kind == AIProductionDemandKind.Shipyard)
            );
        }

        [Test]
        public void Plan_WithPrimaryHubAndGlobalHeadroom_AddsShipyardProposal()
        {
            (GameRoot game, Faction empire, Building _, Building overBudgetShipyard) =
                CreateShipyardSelectionScene(3, 4);
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(overBudgetShipyard),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = PlanProduction(context);

            Assert.IsTrue(
                proposals
                    .OfType<AIManufactureProposal>()
                    .Any(item => item.Demand.Kind == AIProductionDemandKind.Shipyard)
            );
        }

        [Test]
        public void Plan_WithFacilityExpansion_QueuesOneFacility()
        {
            (GameRoot game, Faction empire, Planet planet, Building _) = CreateShipyardBatchScene(
                constructionFacilityCount: 4,
                energyCapacity: 20,
                shipyardMaintenance: 1
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = GetShipyardProposal(context);

            Assert.AreEqual(1, proposal.Demand.QuantityNeeded);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Plan_HybridShipyardWithFastTroopOutput_UsesItForTrainingDemand(
            bool hasDedicatedAlternative
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out _);
            game.Config.AI.Infrastructure.FacilityConstructionLaneReserve = 0;
            game.Config.AI.Infrastructure.IndustrialShieldTargetCount = 0;
            game.Config.AI.Infrastructure.PlanetaryWeaponTargetCount = 0;
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            faction.RefinedMaterialStockpile = 1000;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "planet",
                faction.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "construction-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AddResourceEconomy(game, planet);
            Building hybrid = AITestSceneBuilder.CreateBuildingTemplate(
                "hybrid-yard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            hybrid.ProductionRates[ManufacturingType.Ship] = 90;
            hybrid.ProductionRates[ManufacturingType.Troop] = 1;
            var technologies = new List<Technology> { new Technology(hybrid) };
            if (hasDedicatedAlternative)
            {
                Building training = AITestSceneBuilder.CreateBuildingTemplate(
                    "training",
                    BuildingType.TrainingFacility,
                    ManufacturingType.Troop
                );
                training.ProductionRates[ManufacturingType.Troop] = 30;
                technologies.Add(new Technology(training));
            }
            faction.ResearchQueue[ManufacturingType.Building] = technologies;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        "training",
                        AIProductionDemandKind.TrainingFacility,
                        ManufacturingType.Building,
                        BuildingType.TrainingFacility,
                        planet,
                        1,
                        targetCount: 1,
                        baseDemandPercent: 100
                    ),
                }
            );

            var proposal = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.TrainingFacility);
            proposal.Execute(context);

            IManufacturable queued = planet
                .GetManufacturingQueue()[ManufacturingType.Building]
                .Single();
            Assert.AreEqual(hybrid.TypeID, queued.GetTypeID());
        }

        [Test]
        public void Plan_HybridMineNeedsResourceNode_ChoosesBuildableTechnologyForEachPlanet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out _);
            game.Config.AI.Infrastructure.FacilityConstructionLaneReserve = 0;
            game.Config.AI.Infrastructure.IndustrialShieldTargetCount = 0;
            game.Config.AI.Infrastructure.PlanetaryWeaponTargetCount = 0;
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            faction.RefinedMaterialStockpile = 1000;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet withoutSite = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "without-site",
                faction.InstanceID
            );
            Planet withSite = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "with-site",
                faction.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                withSite,
                "construction-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AddResourceEconomy(game, withSite);
            withSite.NumRawResourceNodes++;
            Building mine = AITestSceneBuilder.CreateBuildingTemplate(
                "hybrid-mine",
                BuildingType.Mine,
                ManufacturingType.Ship
            );
            Building shipyard = AITestSceneBuilder.CreateBuildingTemplate(
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            shipyard.ProductionRates[ManufacturingType.Ship] = 30;
            faction.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(mine),
                new Technology(shipyard),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            context.SetProductionDemands(
                new[] { withoutSite, withSite }.Select(planet => new AIProductionDemand(
                    planet.InstanceID,
                    AIProductionDemandKind.Shipyard,
                    ManufacturingType.Building,
                    BuildingType.Shipyard,
                    planet,
                    1,
                    targetCount: 1,
                    baseDemandPercent: 100
                ))
            );

            var proposals = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .ToDictionary(proposal => proposal.Demand.DestinationPlanet);

            Assert.AreSame(shipyard, proposals[withoutSite].Product.GetReference());
            Assert.AreSame(mine, proposals[withSite].Product.GetReference());
            Assert.IsTrue(proposals[withoutSite].CanSelect(context));
            Assert.IsTrue(proposals[withSite].CanSelect(context));
        }

        [Test]
        public void Plan_WithSoleConstructionLane_DoesNotUseReservedLaneForTraining()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.TrainingFacilityHubTargetCount = 1;
            game.Config.AI.Infrastructure.FacilityConstructionLaneReserve = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "planet",
                empire.InstanceID,
                energyCapacity: 10,
                rawResourceNodes: 2
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "construction-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AddResourceEconomy(game, planet);
            Building trainingFacility = AITestSceneBuilder.CreateBuildingTemplate(
                "training-template",
                BuildingType.TrainingFacility,
                ManufacturingType.Troop
            );
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(trainingFacility),
            };

            List<AIManufactureProposal> proposals = PlanProduction(
                    AITestSceneBuilder.CreateContext(game, empire)
                )
                .OfType<AIManufactureProposal>()
                .ToList();

            Assert.IsFalse(
                proposals.Any(item => item.Demand.Kind == AIProductionDemandKind.TrainingFacility)
            );
        }

        [Test]
        public void Plan_WithHeadroomBelowFacilityAllocationButEnoughForPrimaryHub_AddsProposal()
        {
            (GameRoot game, Faction empire, Planet planet, Building _) = CreateShipyardBatchScene(
                constructionFacilityCount: 2,
                energyCapacity: 20,
                shipyardMaintenance: 1
            );
            Building maintenanceBurden = AITestSceneBuilder.CreateBuildingTemplate(
                "maintenance-burden",
                BuildingType.Defense,
                ManufacturingType.None
            );
            maintenanceBurden.OwnerInstanceID = empire.InstanceID;
            maintenanceBurden.MaintenanceCost = 98;
            game.AttachNode(maintenanceBurden, planet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = PlanProduction(context);

            Assert.AreEqual(2, ResourceProductionQueries.GetBaseMaintenanceHeadroom(game, empire));
            Assert.IsTrue(
                proposals
                    .OfType<AIManufactureProposal>()
                    .Any(item => item.Demand.Kind == AIProductionDemandKind.Shipyard)
            );
        }

        [Test]
        public void Plan_WithConstructionQueueCoveringPlanningHorizon_DoesNotAddFacilityProposal()
        {
            (GameRoot game, Faction empire, Planet planet, Building _) = CreateShipyardBatchScene(
                constructionFacilityCount: 4,
                energyCapacity: 20,
                shipyardMaintenance: 1
            );
            game.Config.AI.Infrastructure.ProductionQueueTargetPlanningIntervals = 1;
            Building queuedBuilding = AITestSceneBuilder.CreateBuildingTemplate(
                "queued-building",
                BuildingType.Defense,
                ManufacturingType.None
            );
            queuedBuilding.OwnerInstanceID = empire.InstanceID;
            queuedBuilding.ManufacturingStatus = ManufacturingStatus.Building;
            game.AttachNode(queuedBuilding, planet);
            planet.AddToManufacturingQueue(queuedBuilding);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIManufactureProposal> proposals = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Where(item => item.Demand.Kind == AIProductionDemandKind.Shipyard)
                .ToList();

            Assert.IsEmpty(proposals);
        }

        [Test]
        public void Plan_WithSameFacilityState_ReturnsDeterministicBatch()
        {
            (GameRoot game, Faction empire, Planet _, Building _) = CreateShipyardBatchScene(
                constructionFacilityCount: 4,
                energyCapacity: 20,
                shipyardMaintenance: 1
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal first = GetShipyardProposal(context);
            AIManufactureProposal second = GetShipyardProposal(context);

            Assert.AreEqual(first.GetSortKey(), second.GetSortKey());
            Assert.AreEqual(first.Demand.QuantityNeeded, second.Demand.QuantityNeeded);
            Assert.AreSame(first.Product.GetReference(), second.Product.GetReference());
        }

        [Test]
        public void Plan_WithPlanetaryShieldDemand_SelectsStrongestShield()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.RequireEstablishedIndustryForStaticDefense = false;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            AITestSceneBuilder.AddProductionFacility(
                game,
                headquarters,
                "construction-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            game.Config.AI.Infrastructure.PlanetaryDefenseMaintenanceReservePercent = 0;
            AddMaintenanceCapacity(game, headquarters, 1);
            Building shield = AITestSceneBuilder.CreateBuildingTemplate(
                "shield",
                BuildingType.Defense
            );
            shield.ShieldStrength = 40;
            Building deathStarShield = AITestSceneBuilder.CreateBuildingTemplate(
                "death-star-shield",
                BuildingType.Defense
            );
            deathStarShield.ResearchOrder = 3;
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(shield),
                new Technology(deathStarShield),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item =>
                    item.Demand.Kind == AIProductionDemandKind.PlanetaryDefense
                    && item.Demand.BuildingType == BuildingType.Defense
                );

            Assert.AreSame(shield, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithShieldNetworkDemand_RequestsOneShieldWithinBudget()
        {
            (GameRoot game, Faction empire, Building _) = CreatePlanetaryDefenseScene(
                minimumMaintenanceHeadroom: 36,
                shieldMaintenance: 7
            );
            game.Config.AI.Infrastructure.RequireEstablishedIndustryForStaticDefense = false;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item =>
                    item.Demand.Kind == AIProductionDemandKind.PlanetaryDefense
                    && item.Demand.BuildingType == BuildingType.Defense
                );

            Assert.AreEqual(1, proposal.Demand.QuantityNeeded);
            Assert.AreEqual(7, proposal.GetMaintenanceCost());
        }

        [Test]
        public void Plan_WithShieldPairOneOverDefensiveBudget_QueuesAffordableShield()
        {
            (GameRoot game, Faction empire, Building _) = CreatePlanetaryDefenseScene(
                minimumMaintenanceHeadroom: 37,
                shieldMaintenance: 7
            );
            game.Config.AI.Infrastructure.RequireEstablishedIndustryForStaticDefense = false;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item =>
                    item.Demand.Kind == AIProductionDemandKind.PlanetaryDefense
                    && item.Demand.BuildingType == BuildingType.Defense
                );

            Assert.AreEqual(1, proposal.Demand.QuantityNeeded);
            Assert.AreEqual(7, proposal.GetMaintenanceCost());
        }

        [Test]
        public void Plan_WithNoAffordableShield_DoesNotAddShieldProposal()
        {
            (GameRoot game, Faction empire, Building _) = CreatePlanetaryDefenseScene(
                minimumMaintenanceHeadroom: 44,
                shieldMaintenance: 7
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = PlanProduction(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIManufactureProposal>()
                    .Any(item =>
                        item.Demand.Kind == AIProductionDemandKind.PlanetaryDefense
                        && item.Demand.BuildingType == BuildingType.Defense
                    )
            );
        }

        [Test]
        public void Plan_WithPlanetaryStarfighterDemand_SelectsEfficientDefender()
        {
            (GameRoot game, Faction empire, Planet _, Starfighter efficient) =
                CreatePlanetaryStarfighterScene(0, 4, 12);
            Starfighter stronger = AITestSceneBuilder.CreateStarfighter(
                "stronger-fighter",
                empire.InstanceID,
                laserCannon: 20,
                maintenanceCost: 10
            );
            empire.ResearchQueue[ManufacturingType.Ship].Add(new Technology(stronger));
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item =>
                    item.Demand.Kind == AIProductionDemandKind.PlanetaryStarfighterReserve
                );

            Assert.AreSame(efficient, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithDisabledPlanetDefenseEfficiency_PrefersStrongerDefender()
        {
            (GameRoot game, Faction empire, Planet _, Starfighter _) =
                CreatePlanetaryStarfighterScene(0, 4, 12);
            game.Config.AI.Selection.TechnologyUtility.Starfighter.PlanetDefenseEfficiency.Weight =
                0;
            Starfighter stronger = AITestSceneBuilder.CreateStarfighter(
                "stronger-fighter",
                empire.InstanceID,
                laserCannon: 20,
                maintenanceCost: 10
            );
            empire.ResearchQueue[ManufacturingType.Ship].Add(new Technology(stronger));
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item =>
                    item.Demand.Kind == AIProductionDemandKind.PlanetaryStarfighterReserve
                );

            Assert.AreSame(stronger, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithPlanetaryFighterBatchExactlyAtDefensiveBudget_QueuesPlanningBatch()
        {
            (GameRoot game, Faction empire, Planet _, Starfighter _) =
                CreatePlanetaryStarfighterScene(10, 10, 10);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item =>
                    item.Demand.Kind == AIProductionDemandKind.PlanetaryStarfighterReserve
                );

            Assert.AreEqual(1, proposal.Demand.QuantityNeeded);
            Assert.AreEqual(10, proposal.GetMaintenanceCost());
        }

        [Test]
        public void Plan_WithPlanetaryFighterBatchOneOverDefensiveBudget_QueuesAffordableCount()
        {
            (GameRoot game, Faction empire, Planet _, Starfighter _) =
                CreatePlanetaryStarfighterScene(11, 10, 10);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item =>
                    item.Demand.Kind == AIProductionDemandKind.PlanetaryStarfighterReserve
                );

            Assert.AreEqual(1, proposal.Demand.QuantityNeeded);
            Assert.AreEqual(10, proposal.GetMaintenanceCost());
        }

        [Test]
        public void Plan_WithNoAffordablePlanetaryFighter_DoesNotAddProposal()
        {
            (GameRoot game, Faction empire, Planet _, Starfighter _) =
                CreatePlanetaryStarfighterScene(47, 4, 10);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = PlanProduction(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIManufactureProposal>()
                    .Any(item =>
                        item.Demand.Kind == AIProductionDemandKind.PlanetaryStarfighterReserve
                    )
            );
        }

        [Test]
        public void Plan_WithIdleMultiShipyardDemand_UsesLocalEmptyShipyard()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.ProductionQueueTargetPlanningIntervals = 10;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet destination = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "destination",
                empire.InstanceID
            );
            Planet alternate = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "alternate",
                empire.InstanceID
            );
            for (int index = 0; index < 2; index++)
            {
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    destination,
                    $"destination-shipyard-{index}",
                    BuildingType.Shipyard,
                    ManufacturingType.Ship
                );
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    alternate,
                    $"alternate-shipyard-{index}",
                    BuildingType.Shipyard,
                    ManufacturingType.Ship
                );
            }
            Starfighter fighter = AITestSceneBuilder.CreateStarfighter(
                "fighter",
                empire.InstanceID
            );
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(fighter),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        "idle-demand",
                        AIProductionDemandKind.PlanetaryStarfighterReserve,
                        ManufacturingType.Ship,
                        BuildingType.None,
                        destination,
                        1,
                        targetCount: 1,
                        baseDemandPercent: 1,
                        usesIdleShipyardCapacity: true
                    ),
                }
            );

            AIManufactureProposal proposal = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .Single();

            Assert.AreSame(destination, proposal.ProducerPlanet);
            Assert.AreSame(destination, proposal.Destination);
        }

        [TestCase(false, 1, 1)]
        [TestCase(false, 2, 1)]
        [TestCase(true, 1, 1)]
        public void Plan_WithQueuedAgent_OffersSingleUnitWithoutAppending(
            bool differentProduct,
            int facilityCount,
            int expectedQuantity
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out _);
            game.Config.AI.TickInterval = 10;
            game.Config.AI.Infrastructure.ProductionQueueTargetPlanningIntervals = 1;
            faction.RefinedMaterialStockpile = 10000;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet producer = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "training",
                faction.InstanceID
            );
            producer.SetPopularSupport(faction.InstanceID, 100);
            for (int index = 0; index < facilityCount; index++)
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    producer,
                    $"trainer-{index}",
                    BuildingType.TrainingFacility,
                    ManufacturingType.Troop
                );
            SpecialForces product = AITestSceneBuilder.CreateSpecialForces(
                "requested-agent",
                faction.InstanceID,
                MissionTypeIDs.Espionage
            );
            product.ConstructionCost = 10;
            faction.ResearchQueue[ManufacturingType.Troop] = new List<Technology>
            {
                new Technology(product),
            };
            SpecialForces queued = AITestSceneBuilder.CreateSpecialForces(
                differentProduct ? "other-agent" : product.TypeID,
                faction.InstanceID,
                MissionTypeIDs.Espionage
            );
            queued.ConstructionCost = 10;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            Assert.IsTrue(context.Manufacturing.Enqueue(producer, queued, producer));
            context = AITestSceneBuilder.CreateContext(game, faction);
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        "agent-demand",
                        AIProductionDemandKind.SpecialForces,
                        ManufacturingType.Troop,
                        BuildingType.None,
                        producer,
                        10,
                        product.TypeID,
                        targetCount: 10,
                        baseDemandPercent: 100
                    ),
                }
            );

            List<AIProposal> proposals = new AIProductionPlanner().Plan(context);

            Assert.AreEqual(
                expectedQuantity,
                proposals.OfType<AIManufactureProposal>().Sum(item => item.ManufacturingCount)
            );
            foreach (AIProposal proposal in proposals)
                proposal.Execute(context);
            Assert.AreEqual(1, producer.GetManufacturingQueue()[ManufacturingType.Troop].Count);
        }

        [Test]
        public void Plan_WithSpecialForcesMissionDemand_SelectsRequestedUnlockedType()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.Infrastructure.SpiesPerEnemyPlanet = 1;
            game.Config.AI.Infrastructure.ProductionQueueTargetPlanningIntervals = 30;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "training-world",
                empire.InstanceID
            );
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "training-facility",
                BuildingType.TrainingFacility,
                ManufacturingType.Troop
            );
            SpecialForces commandos = AITestSceneBuilder.CreateSpecialForces(
                "commandos",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            SpecialForces spies = AITestSceneBuilder.CreateSpecialForces(
                "spies",
                empire.InstanceID,
                EspionageMission.MissionTypeID
            );
            empire.ResearchQueue[ManufacturingType.Troop] = new List<Technology>
            {
                new Technology(commandos),
                new Technology(spies),
            };
            SpecialForces firstCommandos = AITestSceneBuilder.CreateSpecialForces(
                "commandos",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            firstCommandos.InstanceID = "commandos-1";
            SpecialForces secondCommandos = AITestSceneBuilder.CreateSpecialForces(
                "commandos",
                empire.InstanceID,
                SabotageMission.MissionTypeID
            );
            secondCommandos.InstanceID = "commandos-2";
            game.AttachNode(firstCommandos, planet);
            game.AttachNode(secondCommandos, planet);
            Officer officer = EntityFactory.CreateOfficer("officer", empire.InstanceID);
            StubMission mission = EntityFactory.CreateMission(
                "active-espionage",
                empire.InstanceID,
                target.InstanceID
            );
            mission.ConfigKey = EspionageMission.MissionTypeID;
            game.AttachNode(mission, target);
            game.AttachNode(officer, mission);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIManufactureProposal> proposals = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Where(item => item.Demand.Kind == AIProductionDemandKind.SpecialForces)
                .ToList();

            AIManufactureProposal spyProposal = proposals.Single(item =>
                item.Demand.ProductTypeId == "spies"
            );
            Assert.AreEqual(1, proposals.Count);
            Assert.AreEqual(1, spyProposal.Demand.QuantityNeeded);
            Assert.AreSame(spies, spyProposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithFleetDeficit_AddsFleetSeedCapitalShipProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-world",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            CapitalShip template = AITestSceneBuilder.CreateCapitalShip(
                "corvette-template",
                empire.InstanceID
            );
            template.TypeID = "corvette";
            template.ManufacturingFactionInstanceIDs.Add(empire.InstanceID);
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(template),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.FleetSeedCapitalShip);

            Assert.AreSame(planet, proposal.Destination);
            Assert.AreSame(template, proposal.Product.GetReference());
            Assert.AreEqual(AICapitalShipProductionRole.General, proposal.Demand.CapitalShipRole);
        }

        [Test]
        public void Plan_WithFleetDeficit_SelectsHighestGeneralRoleMetric()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-world",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );

            CapitalShip weakShip = AITestSceneBuilder.CreateCapitalShip(
                "weak-template",
                empire.InstanceID,
                combatStrength: 75,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            weakShip.TypeID = "weak";
            weakShip.ConstructionCost = 30;
            weakShip.MaintenanceCost = 0;
            weakShip.PrimaryWeapons[PrimaryWeaponType.Turbolaser][0] = 0;
            weakShip.PrimaryWeapons[PrimaryWeaponType.LaserCannon][0] = 75;
            weakShip.WeaponRecharge = 10;
            CapitalShip battleShip = AITestSceneBuilder.CreateCapitalShip(
                "battle-template",
                empire.InstanceID,
                combatStrength: 260,
                regimentCapacity: 2,
                starfighterCapacity: 1
            );
            battleShip.TypeID = "battle";
            battleShip.ConstructionCost = 44;
            battleShip.MaintenanceCost = 0;
            battleShip.WeaponRecharge = 10;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(weakShip),
                new Technology(battleShip),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.FleetSeedCapitalShip);

            Assert.AreSame(battleShip, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithFleetDeficit_UsesConfiguredLaserCannonDamageMultiplier()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.Combat.SpaceCombat.LaserCannonCapitalDamageMultiplier = 0.75;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-world",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );

            CapitalShip laserShip = AITestSceneBuilder.CreateCapitalShip(
                "laser-template",
                empire.InstanceID,
                combatStrength: 300,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            laserShip.TypeID = "laser";
            laserShip.MaintenanceCost = 0;
            laserShip.PrimaryWeapons[PrimaryWeaponType.Turbolaser][0] = 0;
            laserShip.PrimaryWeapons[PrimaryWeaponType.LaserCannon][0] = 300;
            laserShip.WeaponRecharge = 20;
            CapitalShip turbolaserShip = AITestSceneBuilder.CreateCapitalShip(
                "turbolaser-template",
                empire.InstanceID,
                combatStrength: 200,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            turbolaserShip.TypeID = "turbolaser";
            turbolaserShip.MaintenanceCost = 0;
            turbolaserShip.WeaponRecharge = 10;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(laserShip),
                new Technology(turbolaserShip),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.FleetSeedCapitalShip);

            Assert.AreSame(laserShip, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithGeneralDeficit_DoesNotSelectPlanetDestroyingCapitalShip()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-world",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            CapitalShip battleShip = AITestSceneBuilder.CreateCapitalShip(
                "battle-template",
                empire.InstanceID,
                combatStrength: 100
            );
            battleShip.TypeID = "battle";
            battleShip.MaintenanceCost = 0;
            battleShip.WeaponRecharge = 10;
            CapitalShip planetDestroyer = AITestSceneBuilder.CreateCapitalShip(
                "planet-destroyer-template",
                empire.InstanceID,
                combatStrength: 1000
            );
            planetDestroyer.TypeID = "planet-destroyer";
            planetDestroyer.CanDestroyPlanets = true;
            planetDestroyer.MaintenanceCost = 0;
            planetDestroyer.WeaponRecharge = 100;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(planetDestroyer),
                new Technology(battleShip),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.FleetSeedCapitalShip);

            Assert.AreSame(battleShip, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithCombatAndTransportDeficits_SelectsTransport()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 1000;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 1;
            game.Config.AI.Selection.TechnologyUtility.DuplicateCost.Weight = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-world",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            game.AttachNode(fleet, planet);
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip(
                    "existing-ship",
                    empire.InstanceID,
                    combatStrength: 100,
                    regimentCapacity: 0,
                    starfighterCapacity: 0
                ),
                fleet
            );

            CapitalShip lineShip = AITestSceneBuilder.CreateCapitalShip(
                "line-ship-template",
                empire.InstanceID,
                combatStrength: 1000,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            lineShip.TypeID = "line-ship";
            lineShip.ConstructionCost = 0;
            CapitalShip transport = AITestSceneBuilder.CreateCapitalShip(
                "transport-template",
                empire.InstanceID,
                combatStrength: 0,
                regimentCapacity: 2,
                starfighterCapacity: 0
            );
            transport.TypeID = "transport";
            transport.ConstructionCost = 10;
            transport.Roles.Add(CapitalShipRole.Transport);
            CapitalShip slowTransport = AITestSceneBuilder.CreateCapitalShip(
                "slow-transport-template",
                empire.InstanceID,
                combatStrength: 0,
                regimentCapacity: 2,
                starfighterCapacity: 0
            );
            slowTransport.TypeID = "slow-transport";
            slowTransport.ConstructionCost = 100;
            slowTransport.Roles.Add(CapitalShipRole.Transport);
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(lineShip),
                new Technology(transport),
                new Technology(slowTransport),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(
                game,
                empire,
                random: new SequenceRNG(intValues: new[] { 1 })
            );

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.AreSame(transport, proposal.Product.GetReference());
            Assert.Greater(proposal.Demand.RegimentCapacityDeficit, 0);
        }

        [Test]
        public void Plan_WithRegimentStrengthGapAndFullCapacity_SelectsTransport()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 0;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 1;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfDefense = 100;
            game.Config.AI.Infrastructure.AssaultRegimentLoadPercent = 0;
            game.Config.AI.Selection.TechnologyUtility.DuplicateCost.Weight = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-world",
                empire.InstanceID
            );
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            target.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("defender", rebels.InstanceID, defenseRating: 20),
                target
            );
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = target.InstanceID,
            };
            CapitalShip existingShip = AITestSceneBuilder.CreateCapitalShip(
                "existing-ship",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 1,
                starfighterCapacity: 0
            );
            game.AttachNode(fleet, planet);
            game.AttachNode(existingShip, fleet);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("attacker", empire.InstanceID, attackRating: 5),
                existingShip
            );

            CapitalShip lineShip = AITestSceneBuilder.CreateCapitalShip(
                "line-ship-template",
                empire.InstanceID,
                combatStrength: 1000,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            lineShip.TypeID = "line-ship";
            lineShip.ConstructionCost = 0;
            CapitalShip transport = AITestSceneBuilder.CreateCapitalShip(
                "transport-template",
                empire.InstanceID,
                combatStrength: 0,
                regimentCapacity: 2,
                starfighterCapacity: 0
            );
            transport.TypeID = "transport";
            transport.ConstructionCost = 0;
            transport.Roles.Add(CapitalShipRole.Transport);
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(lineShip),
                new Technology(transport),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.AreSame(transport, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithUnderstrengthHeadquartersDefenseFleet_SelectsCombatShip()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 100;
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            AITestSceneBuilder.AddProductionFacility(
                game,
                headquarters,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = headquarters.InstanceID,
            };
            game.AttachNode(fleet, headquarters);
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip(
                    "existing-ship",
                    empire.InstanceID,
                    combatStrength: 100,
                    regimentCapacity: 0,
                    starfighterCapacity: 0
                ),
                fleet
            );

            CapitalShip lineShip = AITestSceneBuilder.CreateCapitalShip(
                "line-ship-template",
                empire.InstanceID,
                combatStrength: 1000,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            lineShip.TypeID = "line-ship";
            lineShip.ConstructionCost = 0;
            CapitalShip transport = AITestSceneBuilder.CreateCapitalShip(
                "transport-template",
                empire.InstanceID,
                combatStrength: 0,
                regimentCapacity: 2,
                starfighterCapacity: 0
            );
            transport.TypeID = "transport";
            transport.ConstructionCost = 0;
            transport.Roles.Add(CapitalShipRole.Transport);
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(lineShip),
                new Technology(transport),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.AreSame(lineShip, proposal.Product.GetReference());
        }

        [TestCase(false, TestName = "Plan_WithNoCommittedCombatShip_SelectsEligibleWarship")]
        [TestCase(true, TestName = "Plan_WithCommittedCombatShip_SelectsEligibleWarship")]
        public void Plan_GeneralRoleSelection_SelectsEligibleWarship(bool hasCommittedCombatShip)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.CapitalShipMaximumBuildTicks = 0;
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 1500;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-world",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            game.AttachNode(fleet, planet);
            if (hasCommittedCombatShip)
            {
                game.AttachNode(
                    AITestSceneBuilder.CreateCapitalShip(
                        "existing-ship",
                        empire.InstanceID,
                        combatStrength: 100
                    ),
                    fleet
                );
            }
            else
            {
                game.AttachNode(
                    AITestSceneBuilder.CreateCapitalShip(
                        "existing-transport",
                        empire.InstanceID,
                        combatStrength: 0,
                        regimentCapacity: 1
                    ),
                    fleet
                );
            }

            CapitalShip lowerMetricTemplate = AITestSceneBuilder.CreateCapitalShip(
                "lower-metric-template",
                empire.InstanceID,
                combatStrength: 100
            );
            lowerMetricTemplate.TypeID = "lower-metric";
            lowerMetricTemplate.ConstructionCost = 10;
            lowerMetricTemplate.MaintenanceCost = 0;
            lowerMetricTemplate.WeaponRecharge = 5;
            CapitalShip higherMetricTemplate = AITestSceneBuilder.CreateCapitalShip(
                "higher-metric-template",
                empire.InstanceID,
                combatStrength: 1000
            );
            higherMetricTemplate.TypeID = "higher-metric";
            higherMetricTemplate.ConstructionCost = 300;
            higherMetricTemplate.MaintenanceCost = 0;
            higherMetricTemplate.WeaponRecharge = 10;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(lowerMetricTemplate),
                new Technology(higherMetricTemplate),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(
                game,
                empire,
                random: new SequenceRNG(intValues: new[] { 0 })
            );

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.AreSame(higherMetricTemplate, proposal.Product.GetReference());
        }

        [TestCase(false, TestName = "Plan_WithNoCarrier_UsesCombatStrengthPriority")]
        [TestCase(true, TestName = "Plan_WithCarrier_UsesCombatStrengthPriority")]
        public void Plan_GeneralCombatSelection_UsesCombatStrengthPriority(bool hasCarrier)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 1500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-world",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            game.AttachNode(fleet, planet);
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip(
                    "existing-warship",
                    empire.InstanceID,
                    combatStrength: 100,
                    starfighterCapacity: hasCarrier ? 1 : 0
                ),
                fleet
            );

            CapitalShip warship = AITestSceneBuilder.CreateCapitalShip(
                "warship-template",
                empire.InstanceID,
                combatStrength: 500,
                starfighterCapacity: 0
            );
            warship.TypeID = "warship";
            warship.MaintenanceCost = 0;
            warship.WeaponRecharge = 10;
            CapitalShip carrier = AITestSceneBuilder.CreateCapitalShip(
                "carrier-template",
                empire.InstanceID,
                combatStrength: 500,
                starfighterCapacity: 6
            );
            carrier.TypeID = "carrier";
            carrier.MaintenanceCost = 0;
            carrier.WeaponRecharge = 5;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(warship),
                new Technology(carrier),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(
                game,
                empire,
                random: new SequenceRNG(intValues: new[] { hasCarrier ? 0 : 1 })
            );

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.AreSame(hasCarrier ? carrier : warship, proposal.Product.GetReference());
            Assert.Greater(proposal.Demand.CombatStrengthDeficit, 0);
            Assert.AreEqual(0, proposal.Demand.CapitalFirepowerDeficit);
        }

        [Test]
        public void Plan_FleetCapitalShipWithMultipleProducers_RetainsProducerAlternatives()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet first = AITestSceneBuilder.AddPlanet(game, system, "first", empire.InstanceID);
            Planet second = AITestSceneBuilder.AddPlanet(game, system, "second", empire.InstanceID);
            AITestSceneBuilder.AddProductionFacility(
                game,
                first,
                "first-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                second,
                "second-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            game.AttachNode(fleet, first);
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip(
                    "existing-ship",
                    empire.InstanceID,
                    combatStrength: 1,
                    regimentCapacity: 0,
                    starfighterCapacity: 0
                ),
                fleet
            );
            CapitalShip template = AITestSceneBuilder.CreateCapitalShip(
                "ship-template",
                empire.InstanceID,
                combatStrength: 100
            );
            template.MaintenanceCost = 0;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(template),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.AreEqual(1, proposal.ProducerAlternatives.Count);
        }

        [Test]
        public void Plan_LargeCapitalShipWithVariedShipyards_PrefersLargestShipyard()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.CapitalShipMaximumBuildTicks = 180;
            game.Config.AI.Infrastructure.ShipyardTargetClearTicks = 80;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet smallProducer = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "small-producer",
                empire.InstanceID
            );
            Planet largeProducer = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "large-producer",
                empire.InstanceID
            );
            Planet undersizedProducer = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "undersized-producer",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                smallProducer,
                "small-shipyard-1",
                BuildingType.Shipyard,
                ManufacturingType.Ship,
                processRate: 4
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                undersizedProducer,
                "undersized-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship,
                processRate: 4
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                smallProducer,
                "small-shipyard-2",
                BuildingType.Shipyard,
                ManufacturingType.Ship,
                processRate: 4
            );
            for (int index = 0; index < 5; index++)
            {
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    largeProducer,
                    $"large-shipyard-{index}",
                    BuildingType.Shipyard,
                    ManufacturingType.Ship,
                    processRate: 4
                );
            }

            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            game.AttachNode(fleet, smallProducer);
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip(
                    "existing-ship",
                    empire.InstanceID,
                    combatStrength: 1,
                    regimentCapacity: 0,
                    starfighterCapacity: 0
                ),
                fleet
            );
            CapitalShip template = AITestSceneBuilder.CreateCapitalShip(
                "large-ship-template",
                empire.InstanceID,
                combatStrength: 500
            );
            template.ConstructionCost = 112;
            template.MaintenanceCost = 0;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(template),
            };
            AIManufactureProposal proposal = PlanProduction(
                    AITestSceneBuilder.CreateContext(game, empire)
                )
                .OfType<AIManufactureProposal>()
                .First(item => item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip);

            Assert.AreSame(largeProducer, proposal.ProducerPlanet);
            Assert.IsEmpty(proposal.ProducerAlternatives);
        }

        [Test]
        public void Plan_StarfighterWithSmallAndLargeShipyards_PrefersEarlierDelivery()
        {
            (
                GameRoot game,
                Faction empire,
                Fleet fleet,
                Planet smallProducer,
                Planet largeProducer
            ) = CreateDistributedStarfighterScene(includeSecondProducer: true);
            largeProducer.PositionX = smallProducer.PositionX;
            empire.ResearchQueue[ManufacturingType.Ship][0].GetReference().ConstructionCost = 100;
            game.Config.AI.Infrastructure.ShipyardTargetClearTicks = 80;
            for (int index = 0; index < 4; index++)
            {
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    largeProducer,
                    $"large-shipyard-{index}",
                    BuildingType.Shipyard,
                    ManufacturingType.Ship,
                    processRate: 1
                );
            }

            AIManufactureProposal proposal = PlanProduction(
                    AITestSceneBuilder.CreateContext(game, empire)
                )
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetStarfighter
                    && item.Destination == fleet
                );

            Assert.AreSame(largeProducer, proposal.ProducerPlanet);
        }

        [Test]
        public void Plan_PlanetaryStarfighterWithAvailableProducers_PrefersEarlierDelivery()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector destinationSector = AITestSceneBuilder.AddSector(
                game,
                "destination-sector"
            );
            PlanetSector producerSector = AITestSceneBuilder.AddSector(game, "producer-sector");
            Planet destination = AITestSceneBuilder.AddPlanet(
                game,
                destinationSector,
                "destination",
                empire.InstanceID,
                positionX: 340,
                positionY: 213
            );
            Planet smallProducer = AITestSceneBuilder.AddPlanet(
                game,
                producerSector,
                "small-producer",
                empire.InstanceID,
                positionX: 366,
                positionY: 104
            );
            Planet largeProducer = AITestSceneBuilder.AddPlanet(
                game,
                producerSector,
                "large-producer",
                empire.InstanceID,
                positionX: 243,
                positionY: 130
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                smallProducer,
                "small-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship,
                processRate: 4
            );
            for (int index = 0; index < 2; index++)
            {
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    largeProducer,
                    $"normal-shipyard-{index}",
                    BuildingType.Shipyard,
                    ManufacturingType.Ship,
                    processRate: 4
                );
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    largeProducer,
                    $"advanced-shipyard-{index}",
                    BuildingType.Shipyard,
                    ManufacturingType.Ship,
                    processRate: 2
                );
            }
            Starfighter fighter = AITestSceneBuilder.CreateStarfighter(
                "fighter",
                empire.InstanceID,
                constructionCost: 3
            );
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(fighter),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        "planetary-fighter-demand",
                        AIProductionDemandKind.PlanetaryStarfighterReserve,
                        ManufacturingType.Ship,
                        BuildingType.None,
                        destination,
                        1,
                        targetCount: 1,
                        baseDemandPercent: 100
                    ),
                }
            );

            AIManufactureProposal proposal = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .Single();

            Assert.AreSame(largeProducer, proposal.ProducerPlanet);
            Assert.AreEqual(1, proposal.ManufacturingCount);
            Assert.IsEmpty(proposal.ProducerAlternatives);
        }

        [Test]
        public void Plan_PlanetaryStarfighterWithNearbySmallShipyard_PrefersSmallShipyard()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector localSector = AITestSceneBuilder.AddSector(game, "local-sector");
            PlanetSector remoteSector = AITestSceneBuilder.AddSector(game, "remote-sector");
            Planet destination = AITestSceneBuilder.AddPlanet(
                game,
                localSector,
                "destination",
                empire.InstanceID,
                positionX: 327,
                positionY: 77
            );
            Planet smallProducer = AITestSceneBuilder.AddPlanet(
                game,
                localSector,
                "small-producer",
                empire.InstanceID,
                positionX: 341,
                positionY: 78
            );
            Planet largeProducer = AITestSceneBuilder.AddPlanet(
                game,
                remoteSector,
                "large-producer",
                empire.InstanceID,
                positionX: 243,
                positionY: 130
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                smallProducer,
                "small-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship,
                processRate: 2
            );
            for (int index = 0; index < 4; index++)
            {
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    largeProducer,
                    $"large-shipyard-{index}",
                    BuildingType.Shipyard,
                    ManufacturingType.Ship,
                    processRate: 2
                );
            }
            Starfighter fighter = AITestSceneBuilder.CreateStarfighter(
                "fighter",
                empire.InstanceID,
                constructionCost: 3
            );
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(fighter),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            context.SetProductionDemands(
                new[]
                {
                    new AIProductionDemand(
                        "planetary-fighter-demand",
                        AIProductionDemandKind.PlanetaryStarfighterReserve,
                        ManufacturingType.Ship,
                        BuildingType.None,
                        destination,
                        1,
                        targetCount: 1,
                        baseDemandPercent: 100
                    ),
                }
            );

            AIManufactureProposal proposal = new AIProductionPlanner()
                .Plan(context)
                .OfType<AIManufactureProposal>()
                .Single();

            Assert.AreSame(smallProducer, proposal.ProducerPlanet);
            Assert.IsEmpty(proposal.ProducerAlternatives);
        }

        [Test]
        public void Plan_WithCombatAndBombardmentDeficits_SelectsBombardmentShip()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 100;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard",
                empire.InstanceID
            );
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            target.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AddShield(game, target, "shield-1", rebels.InstanceID, 100);
            AddShield(game, target, "shield-2", rebels.InstanceID, 100);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard-facility",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = target.InstanceID,
            };
            CapitalShip existingShip = AITestSceneBuilder.CreateCapitalShip(
                "existing",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            existingShip.Bombardment = 10;
            existingShip.RegimentCapacity = 1;
            game.AttachNode(fleet, planet);
            game.AttachNode(existingShip, fleet);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("fleet-regiment", empire.InstanceID),
                existingShip
            );

            CapitalShip lineShip = AITestSceneBuilder.CreateCapitalShip(
                "line-template",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            lineShip.TypeID = "line";
            CapitalShip bombardmentShip = AITestSceneBuilder.CreateCapitalShip(
                "bombardment-template",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            bombardmentShip.TypeID = "bombardment";
            bombardmentShip.Bombardment = 20;
            bombardmentShip.HasGravityWell = true;
            bombardmentShip.ConstructionCost = 20;
            CapitalShip slowBombardmentShip = AITestSceneBuilder.CreateCapitalShip(
                "slow-bombardment-template",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            slowBombardmentShip.TypeID = "slow-bombardment";
            slowBombardmentShip.Bombardment = 20;
            slowBombardmentShip.ConstructionCost = 200;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(lineShip),
                new Technology(bombardmentShip),
                new Technology(slowBombardmentShip),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.Greater(((CapitalShip)proposal.Product.GetReference()).Bombardment, 0);
            Assert.Greater(proposal.Demand.BombardmentDeficit, 0);
        }

        [Test]
        public void Plan_WithInterdictionDemand_SelectsEligibleInterdictionShip()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 100;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard",
                empire.InstanceID
            );
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            target.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard-facility",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = target.InstanceID,
            };
            game.AttachNode(fleet, planet);
            CapitalShip existingShip = AITestSceneBuilder.CreateCapitalShip(
                "existing",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 1,
                starfighterCapacity: 0
            );
            game.AttachNode(existingShip, fleet);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("fleet-regiment", empire.InstanceID),
                existingShip
            );
            CapitalShip lowerRecharge = AITestSceneBuilder.CreateCapitalShip(
                "lower-recharge-template",
                empire.InstanceID
            );
            lowerRecharge.TypeID = "lower-recharge";
            lowerRecharge.HasGravityWell = true;
            lowerRecharge.ShieldRechargeRate = 10;
            lowerRecharge.ConstructionCost = 10;
            lowerRecharge.MaintenanceCost = 0;
            CapitalShip higherRecharge = AITestSceneBuilder.CreateCapitalShip(
                "higher-recharge-template",
                empire.InstanceID
            );
            higherRecharge.TypeID = "higher-recharge";
            higherRecharge.HasGravityWell = true;
            higherRecharge.ShieldRechargeRate = 20;
            higherRecharge.ConstructionCost = 100;
            higherRecharge.MaintenanceCost = 0;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(lowerRecharge),
                new Technology(higherRecharge),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(
                game,
                empire,
                random: new SequenceRNG(intValues: new[] { 1 })
            );

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.AreSame(lowerRecharge, proposal.Product.GetReference());
            Assert.AreEqual(1, proposal.Demand.InterdictionDeficit);
        }

        [Test]
        public void Plan_WithBombardmentAndEscortDeficits_SelectsBombardmentFirst()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 100;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 0;
            game.Config.AI.Selection.TechnologyUtility.DuplicateCost.Weight = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard",
                empire.InstanceID
            );
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            target.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AddShield(game, target, "shield-1", rebels.InstanceID, 100);
            AddShield(game, target, "shield-2", rebels.InstanceID, 100);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard-facility",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = target.InstanceID,
            };
            CapitalShip existingShip = AITestSceneBuilder.CreateCapitalShip(
                "existing",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            existingShip.Bombardment = 10;
            existingShip.RegimentCapacity = 1;
            game.AttachNode(fleet, planet);
            game.AttachNode(existingShip, fleet);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("fleet-regiment", empire.InstanceID),
                existingShip
            );

            CapitalShip carrier = AITestSceneBuilder.CreateCapitalShip(
                "carrier-template",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 6,
                starfighterCapacity: 12
            );
            carrier.TypeID = "carrier";
            carrier.ConstructionCost = 0;
            carrier.MaintenanceCost = 0;
            CapitalShip bombardmentShip = AITestSceneBuilder.CreateCapitalShip(
                "bombardment-template",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            bombardmentShip.TypeID = "bombardment";
            bombardmentShip.Bombardment = 20;
            bombardmentShip.ConstructionCost = 0;
            bombardmentShip.MaintenanceCost = 0;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(carrier),
                new Technology(bombardmentShip),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.AreSame(bombardmentShip, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithMultipleCombatCandidates_UsesSeededEligibleSelection()
        {
            (GameRoot game, Faction empire, Fleet fleet) = CreateCapitalSelectionScene();
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;

            CapitalShip strongTemplate = AITestSceneBuilder.CreateCapitalShip(
                "strong-template",
                empire.InstanceID,
                combatStrength: 300
            );
            strongTemplate.TypeID = "strong";
            strongTemplate.ConstructionCost = 0;
            strongTemplate.MaintenanceCost = 0;
            strongTemplate.WeaponRecharge = 10;
            CapitalShip alternateTemplate = AITestSceneBuilder.CreateCapitalShip(
                "alternate-template",
                empire.InstanceID,
                combatStrength: 250
            );
            alternateTemplate.TypeID = "alternate";
            alternateTemplate.ConstructionCost = 0;
            alternateTemplate.MaintenanceCost = 0;
            alternateTemplate.WeaponRecharge = 10;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(strongTemplate),
                new Technology(alternateTemplate),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(
                game,
                empire,
                random: new SequenceRNG(intValues: new[] { 0 })
            );

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.AreSame(alternateTemplate, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithEquivalentCombatCandidatesAndSecondRoll_SelectsSecondCandidate()
        {
            (GameRoot game, Faction empire, Fleet fleet) = CreateCapitalSelectionScene();
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;

            CapitalShip firstTemplate = AITestSceneBuilder.CreateCapitalShip(
                "first-template",
                empire.InstanceID,
                combatStrength: 300
            );
            firstTemplate.TypeID = "first";
            firstTemplate.MaintenanceCost = 0;
            firstTemplate.WeaponRecharge = 10;
            CapitalShip secondTemplate = AITestSceneBuilder.CreateCapitalShip(
                "second-template",
                empire.InstanceID,
                combatStrength: 300
            );
            secondTemplate.TypeID = "second";
            secondTemplate.MaintenanceCost = 0;
            secondTemplate.WeaponRecharge = 10;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(firstTemplate),
                new Technology(secondTemplate),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(
                game,
                empire,
                random: new SequenceRNG(intValues: new[] { 1 })
            );

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetCapitalShip
                    && item.Destination == fleet
                );

            Assert.AreSame(secondTemplate, proposal.Product.GetReference());
        }

        [Test]
        public void Plan_WithRepeatedStarfighterType_SelectsDifferentCompetitiveType()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.Selection.PreferredStarfighterTypeCountPerFleet = 10;
            game.Config.AI.Selection.TechnologyUtility.DuplicateCost.Weight = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-world",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            CapitalShip carrier = AITestSceneBuilder.CreateCapitalShip(
                "carrier",
                empire.InstanceID,
                combatStrength: 500,
                regimentCapacity: 0,
                starfighterCapacity: 2
            );
            game.AttachNode(fleet, planet);
            game.AttachNode(carrier, fleet);
            Starfighter existingStarfighter = new Starfighter
            {
                InstanceID = "existing-starfighter",
                TypeID = "strong",
                OwnerInstanceID = empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(existingStarfighter, carrier);

            Starfighter strongTemplate = new Starfighter
            {
                InstanceID = "strong-template",
                TypeID = "strong",
                OwnerInstanceID = empire.InstanceID,
                LaserCannon = 10,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter alternateTemplate = new Starfighter
            {
                InstanceID = "alternate-template",
                TypeID = "alternate",
                OwnerInstanceID = empire.InstanceID,
                LaserCannon = 5,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(strongTemplate),
                new Technology(alternateTemplate),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetStarfighter
                    && item.Destination == fleet
                );

            Assert.AreEqual(alternateTemplate.TypeID, proposal.Product.GetReference().GetTypeID());
        }

        [Test]
        public void Plan_WithStarfighterDeficit_RequestsOneSquadron()
        {
            (GameRoot game, Faction empire, Fleet fleet, Planet firstProducer, Planet _) =
                CreateDistributedStarfighterScene(includeSecondProducer: false);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIManufactureProposal proposal = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetStarfighter
                    && item.Destination == fleet
                );

            Assert.AreSame(firstProducer, proposal.ProducerPlanet);
            Assert.AreEqual(1, proposal.Demand.QuantityNeeded);
        }

        [Test]
        public void Plan_WithStarfighterDeficit_RequestsOneSquadronPerProducer()
        {
            (
                GameRoot game,
                Faction empire,
                Fleet fleet,
                Planet firstProducer,
                Planet secondProducer
            ) = CreateDistributedStarfighterScene(includeSecondProducer: true);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Dictionary<string, int> quantities = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Where(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetStarfighter
                    && item.Destination == fleet
                )
                .ToDictionary(
                    item => item.ProducerPlanet.InstanceID,
                    item => item.Demand.QuantityNeeded
                );

            Assert.AreEqual(1, quantities[firstProducer.InstanceID]);
            Assert.AreEqual(1, quantities[secondProducer.InstanceID]);
            Assert.AreEqual(2, quantities.Values.Sum());
        }

        [Test]
        public void Plan_WithBackloggedNearbyProducer_UsesEarlierArrivalProducer()
        {
            (
                GameRoot game,
                Faction empire,
                Fleet fleet,
                Planet nearbyProducer,
                Planet distantProducer
            ) = CreateDistributedStarfighterScene(includeSecondProducer: true);
            game.Config.AI.Infrastructure.FleetProductionMinimumShipyardCount = 1;
            game.Config.AI.Selection.PreferredStarfighterTypeCountPerFleet = 1;
            CapitalShip queuedShip = AITestSceneBuilder.CreateCapitalShip(
                "queued-ship",
                empire.InstanceID
            );
            queuedShip.ConstructionCost = 1000;
            queuedShip.ManufacturingStatus = ManufacturingStatus.Building;
            game.AttachNode(queuedShip, fleet);
            nearbyProducer.AddToManufacturingQueue(queuedShip);

            AIManufactureProposal proposal = PlanProduction(
                    AITestSceneBuilder.CreateContext(game, empire)
                )
                .OfType<AIManufactureProposal>()
                .First(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetStarfighter
                    && item.Destination == fleet
                );

            Assert.AreSame(distantProducer, proposal.ProducerPlanet);
        }

        [Test]
        public void Plan_WithProducerAtQueueBudget_DoesNotPlanFutureOrders()
        {
            (GameRoot game, Faction empire, Fleet fleet, Planet firstProducer, Planet _) =
                CreateDistributedStarfighterScene(includeSecondProducer: false);
            game.Config.AI.Infrastructure.ProductionQueueTargetPlanningIntervals = 1;
            Starfighter queuedStarfighter = new Starfighter
            {
                InstanceID = "queued-starfighter",
                TypeID = "queued-starfighter",
                OwnerInstanceID = empire.InstanceID,
                ConstructionCost = game.Config.AI.TickInterval,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            CapitalShip carrier = fleet.GetChildren<CapitalShip>().Single();
            game.AttachNode(queuedStarfighter, carrier);
            firstProducer.AddToManufacturingQueue(queuedStarfighter);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIManufactureProposal> proposals = PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Where(item =>
                    item.Demand.Kind == AIProductionDemandKind.FleetStarfighter
                    && item.Destination == fleet
                )
                .ToList();

            Assert.IsEmpty(proposals);
            Assert.AreEqual(1, firstProducer.GetManufacturingQueue()[ManufacturingType.Ship].Count);
        }

        [Test]
        public void Plan_WithTwoShipyardHubPlanets_ExpandsDistinctHubDemands()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.ConstructionFacilityPrimaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.ConstructionFacilitySecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.TrainingFacilityHubTargetCount = 0;
            game.Config.AI.Infrastructure.ShipyardPrimaryHubTargetCount = 6;
            game.Config.AI.Infrastructure.ShipyardSecondaryHubTargetCount = 4;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet demandPlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "demand-planet",
                empire.InstanceID
            );
            demandPlanet.IsHeadquarters = true;
            empire.HQInstanceID = demandPlanet.InstanceID;
            Planet pendingPlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "pending-planet",
                empire.InstanceID
            );
            Building shipyard = AITestSceneBuilder.CreateBuildingTemplate(
                "pending-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            shipyard.OwnerInstanceID = empire.InstanceID;
            shipyard.Movement = TestMovement.Create(transitTicks: 10);
            game.AttachNode(shipyard, pendingPlanet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            new AIProductionDemandGenerator().Generate(context);

            new AIProductionPlanner().Plan(context);

            List<AIProductionDemand> demands = context
                .ProductionDemands.Where(item => item.Kind == AIProductionDemandKind.Shipyard)
                .ToList();
            Assert.AreEqual(2, demands.Count);
            Assert.AreEqual(2, demands.Select(demand => demand.Id).Distinct().Count());
            Assert.AreEqual(
                5,
                demands.Single(demand => demand.DestinationPlanet == pendingPlanet).QuantityNeeded
            );
            Assert.AreEqual(
                0,
                demands
                    .Single(demand => demand.DestinationPlanet == pendingPlanet)
                    .InfrastructureHubIndex
            );
            Assert.AreEqual(
                4,
                demands.Single(demand => demand.DestinationPlanet == demandPlanet).QuantityNeeded
            );
            Assert.AreEqual(
                1,
                demands
                    .Single(demand => demand.DestinationPlanet == demandPlanet)
                    .InfrastructureHubIndex
            );
        }

        /// <summary>
        /// Creates a resource demand competing with reserved industrial expansion space.
        /// </summary>
        /// <param name="kind">The resource production demand to create.</param>
        /// <param name="hasEconomySpace">Whether the separate economy planet has free slots.</param>
        /// <param name="economy">Receives the separate economy planet.</param>
        /// <returns>The faction turn containing the resource production demand.</returns>
        private static AITurnContext CreateEconomyPlacementContext(
            AIProductionDemandKind kind,
            bool hasEconomySpace,
            out Planet economy
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction _);
            game.Config.AI.Infrastructure.IndustrialShieldTargetCount = 1;
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            game.Config.AI.Selection.MaintenanceHeadroomTarget = 1000;
            game.Config.AI.Infrastructure.FacilityConstructionLaneReserve = 0;
            game.Config.AI.Infrastructure.ConstructionFacilityPrimaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.ConstructionFacilitySecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.ShipyardPrimaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.ShipyardSecondaryHubTargetCount = 0;
            game.Config.AI.Infrastructure.TrainingFacilityHubTargetCount = 4;
            game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit = 2;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet hub = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "hub",
                faction.InstanceID,
                energyCapacity: 5,
                rawResourceNodes: 10
            );
            Planet producer = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "producer",
                faction.InstanceID,
                energyCapacity: 4,
                rawResourceNodes: 2
            );
            economy = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "economy",
                faction.InstanceID,
                energyCapacity: hasEconomySpace ? 3 : 0,
                rawResourceNodes: 2
            );
            foreach (Planet planet in new[] { hub, producer, economy })
                planet.SetPopularSupport(faction.InstanceID, 100);
            AITestSceneBuilder.AddProductionFacility(
                game,
                hub,
                "training",
                BuildingType.TrainingFacility,
                ManufacturingType.Troop
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                producer,
                "constructor",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            for (int index = 0; index < 3; index++)
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    producer,
                    "resource-" + index,
                    index < (kind == AIProductionDemandKind.Mine ? 1 : 2)
                        ? BuildingType.Mine
                        : BuildingType.Refinery,
                    ManufacturingType.None
                );
            faction.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new(AITestSceneBuilder.CreateBuildingTemplate("mine", BuildingType.Mine)),
                new(AITestSceneBuilder.CreateBuildingTemplate("refinery", BuildingType.Refinery)),
                new(
                    AITestSceneBuilder.CreateBuildingTemplate(
                        "training",
                        BuildingType.TrainingFacility,
                        ManufacturingType.Troop
                    )
                ),
            };
            return AITestSceneBuilder.CreateContext(game, faction);
        }

        /// <summary>
        /// Generates production demands and returns the resulting production proposals.
        /// </summary>
        /// <param name="context">The AI turn context.</param>
        /// <returns>The generated production proposals.</returns>
        private static List<AIProposal> PlanProduction(AITurnContext context)
        {
            new AIProductionDemandGenerator().Generate(context);
            return new AIProductionPlanner().Plan(context);
        }

        /// <summary>
        /// Gets shipyard proposal.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <returns>The requested shipyard proposal.</returns>
        private static AIManufactureProposal GetShipyardProposal(AITurnContext context)
        {
            return PlanProduction(context)
                .OfType<AIManufactureProposal>()
                .Single(item => item.Demand.Kind == AIProductionDemandKind.Shipyard);
        }

        /// <summary>
        /// Creates distributed starfighter scene.
        /// </summary>
        /// <param name="includeSecondProducer">Whether include second producer.</param>
        /// <returns>The created distributed starfighter scene.</returns>
        private static (
            GameRoot game,
            Faction faction,
            Fleet fleet,
            Planet firstProducer,
            Planet secondProducer
        ) CreateDistributedStarfighterScene(bool includeSecondProducer)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.ProductionQueueTargetPlanningIntervals = 4;
            game.Config.AI.NonCapitalSummary.StarfighterRequirementHeadquarters = 0;
            game.Config.AI.NonCapitalSummary.StarfighterRequirementInfrastructure = 0;
            game.Config.AI.NonCapitalSummary.StarfighterRequirementDefault = 0;
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.Selection.PreferredStarfighterTypeCountPerFleet = 10;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "shipyard-system");
            Planet firstProducer = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "producer-1",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                firstProducer,
                "shipyard-1",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Planet secondProducer = null;
            if (includeSecondProducer)
            {
                secondProducer = AITestSceneBuilder.AddPlanet(
                    game,
                    system,
                    "producer-2",
                    empire.InstanceID,
                    positionX: 100
                );
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    secondProducer,
                    "shipyard-2",
                    BuildingType.Shipyard,
                    ManufacturingType.Ship
                );
            }

            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            CapitalShip carrier = AITestSceneBuilder.CreateCapitalShip(
                "carrier",
                empire.InstanceID,
                combatStrength: 500,
                regimentCapacity: 0,
                starfighterCapacity: 6
            );
            game.AttachNode(fleet, firstProducer);
            game.AttachNode(carrier, fleet);
            Starfighter template = new Starfighter
            {
                InstanceID = "starfighter-template",
                TypeID = "starfighter",
                OwnerInstanceID = empire.InstanceID,
                ManufacturingFactionInstanceIDs = new List<string> { empire.InstanceID },
                ConstructionCost = 2,
                MaintenanceCost = 0,
                LaserCannon = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(template),
            };
            return (game, empire, fleet, firstProducer, secondProducer);
        }

        /// <summary>
        /// Creates planetary defense scene.
        /// </summary>
        /// <param name="minimumMaintenanceHeadroom">The minimum maintenance headroom.</param>
        /// <param name="shieldMaintenance">The shield maintenance.</param>
        /// <returns>The created planetary defense scene.</returns>
        private static (
            GameRoot game,
            Faction faction,
            Building shield
        ) CreatePlanetaryDefenseScene(int minimumMaintenanceHeadroom, int shieldMaintenance)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Selection.MaintenanceHeadroomReserve = minimumMaintenanceHeadroom;
            game.Config.AI.Infrastructure.PlanetaryDefenseMaintenanceReservePercent = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "defense-system");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "defense-world",
                empire.InstanceID
            );
            planet.IsHeadquarters = true;
            empire.HQInstanceID = planet.InstanceID;
            planet.SetPopularSupport(empire.InstanceID, 100);
            Fleet hostile = EntityFactory.CreateFleet("hostile", "rebels");
            hostile.Movement = TestMovement.Create(transitTicks: 10);
            game.AttachNode(hostile, planet);
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip("hostile-ship", "rebels"),
                hostile
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "construction-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AddMaintenanceCapacity(game, planet, 1);

            Building shield = AITestSceneBuilder.CreateBuildingTemplate(
                "shield-template",
                BuildingType.Defense
            );
            shield.ShieldStrength = 80;
            shield.MaintenanceCost = shieldMaintenance;
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(shield),
            };
            return (game, empire, shield);
        }

        /// <summary>
        /// Creates planetary starfighter scene.
        /// </summary>
        /// <param name="minimumMaintenanceHeadroom">The minimum maintenance headroom.</param>
        /// <param name="fighterMaintenance">The fighter maintenance.</param>
        /// <param name="fighterStrength">The fighter strength.</param>
        /// <returns>The created planetary starfighter scene.</returns>
        private static (
            GameRoot game,
            Faction faction,
            Planet planet,
            Starfighter starfighter
        ) CreatePlanetaryStarfighterScene(
            int minimumMaintenanceHeadroom,
            int fighterMaintenance,
            int fighterStrength
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Infrastructure.ProductionQueueTargetPlanningIntervals = 3;
            game.Config.AI.Selection.MaintenanceHeadroomReserve = minimumMaintenanceHeadroom;
            game.Config.AI.Infrastructure.PlanetaryDefenseMaintenanceReservePercent = 0;
            game.Config.AI.NonCapitalSummary.RequireStaticDefenseBeforeStarfighters = false;
            game.Config.AI.NonCapitalSummary.InteriorStarfighterBaselinePercent = 100;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "defense-system");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "defense-world",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            AddMaintenanceCapacity(game, planet, 1);
            Starfighter starfighter = AITestSceneBuilder.CreateStarfighter(
                "planetary-fighter",
                empire.InstanceID,
                laserCannon: fighterStrength,
                maintenanceCost: fighterMaintenance
            );
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(starfighter),
            };
            return (game, empire, planet, starfighter);
        }

        /// <summary>
        /// Creates shipyard batch scene.
        /// </summary>
        /// <param name="constructionFacilityCount">The construction facility count.</param>
        /// <param name="energyCapacity">The energy capacity.</param>
        /// <param name="shipyardMaintenance">The shipyard maintenance.</param>
        /// <returns>The created shipyard batch scene.</returns>
        private static (
            GameRoot game,
            Faction faction,
            Planet planet,
            Building shipyard
        ) CreateShipyardBatchScene(
            int constructionFacilityCount,
            int energyCapacity,
            int shipyardMaintenance
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            game.Config.AI.Infrastructure.ProductionFacilityMaintenanceAllocationPercent = 3;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "shipyard-system");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "construction-world",
                empire.InstanceID,
                energyCapacity: energyCapacity,
                rawResourceNodes: 2
            );
            planet.SetPopularSupport(empire.InstanceID, 100);
            for (int index = 0; index < constructionFacilityCount; index++)
            {
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    planet,
                    $"construction-yard-{index}",
                    BuildingType.ConstructionFacility,
                    ManufacturingType.Building
                );
            }
            AddResourceEconomy(game, planet);

            Building shipyard = AITestSceneBuilder.CreateBuildingTemplate(
                "shipyard-template",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            shipyard.MaintenanceCost = shipyardMaintenance;
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(shipyard),
            };
            return (game, empire, planet, shipyard);
        }

        /// <summary>
        /// Adds resource economy.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        private static void AddResourceEconomy(GameRoot game, Planet planet)
        {
            planet.NumRawResourceNodes += 2;
            for (int index = 0; index < 2; index++)
            {
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    planet,
                    $"mine-{index}",
                    BuildingType.Mine,
                    ManufacturingType.None
                );
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    planet,
                    $"refinery-{index}",
                    BuildingType.Refinery,
                    ManufacturingType.None
                );
            }
        }

        /// <summary>
        /// Adds maintenance capacity.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="count">The count.</param>
        private static void AddMaintenanceCapacity(GameRoot game, Planet planet, int count)
        {
            planet.NumRawResourceNodes += count;
            for (int index = 0; index < count; index++)
            {
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    planet,
                    $"maintenance-mine-{index}",
                    BuildingType.Mine,
                    ManufacturingType.None
                );
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    planet,
                    $"maintenance-refinery-{index}",
                    BuildingType.Refinery,
                    ManufacturingType.None
                );
            }
        }

        /// <summary>
        /// Adds shield.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="strength">The strength.</param>
        private static void AddShield(
            GameRoot game,
            Planet planet,
            string instanceId,
            string ownerInstanceId,
            int strength
        )
        {
            Building shield = AITestSceneBuilder.CreateBuildingTemplate(
                instanceId,
                BuildingType.Defense
            );
            shield.OwnerInstanceID = ownerInstanceId;
            shield.ShieldStrength = strength;
            game.AttachNode(shield, planet);
        }

        /// <summary>
        /// Creates capital selection scene.
        /// </summary>
        /// <returns>The created capital selection scene.</returns>
        private static (GameRoot game, Faction faction, Fleet fleet) CreateCapitalSelectionScene()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "capital-system");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "shipyard-world",
                empire.InstanceID,
                rawResourceNodes: 2
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            for (int index = 0; index < 2; index++)
            {
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    planet,
                    $"mine-{index}",
                    BuildingType.Mine,
                    ManufacturingType.Building
                );
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    planet,
                    $"refinery-{index}",
                    BuildingType.Refinery,
                    ManufacturingType.Building
                );
            }

            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            CapitalShip existingShip = AITestSceneBuilder.CreateCapitalShip(
                "existing-ship",
                empire.InstanceID,
                combatStrength: 100
            );
            existingShip.TypeID = "existing";
            existingShip.MaintenanceCost = 0;
            game.AttachNode(fleet, planet);
            game.AttachNode(existingShip, fleet);
            return (game, empire, fleet);
        }

        /// <summary>
        /// Creates facility upgrade scene.
        /// </summary>
        /// <param name="maintenanceBudgetOffset">The maintenance budget offset.</param>
        /// <returns>The created facility upgrade scene.</returns>
        private static (
            GameRoot game,
            Faction faction,
            Planet planet,
            Building replacement,
            Building advancedShipyard,
            int maintenanceBudget
        ) CreateFacilityUpgradeScene(int maintenanceBudgetOffset)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            game.Config.AI.Infrastructure.PlanetaryDefenseMaintenanceReservePercent = 20;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "upgrade-system");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "upgrade-world",
                empire.InstanceID,
                energyCapacity: 5
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "construction-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            Building replacement = AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "legacy-a",
                BuildingType.Shipyard,
                ManufacturingType.Ship,
                processRate: 4
            );
            Building remaining = AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "legacy-b",
                BuildingType.Shipyard,
                ManufacturingType.Ship,
                processRate: 4
            );
            replacement.MaintenanceCost = 10;
            remaining.MaintenanceCost = 10;
            replacement.Upgrades.Add("advanced-shipyard");
            remaining.Upgrades.Add("advanced-shipyard");
            AddMaintenanceCapacity(game, planet, 1);

            int reserve =
                (
                    ResourceProductionQueries.GetBaseMaintenanceCapacity(game, empire)
                        * game.Config.AI.Infrastructure.PlanetaryDefenseMaintenanceReservePercent
                    + 99
                ) / 100;
            int maintenanceBudget =
                ResourceProductionQueries.GetBaseMaintenanceHeadroom(game, empire) - reserve;
            Building advancedShipyard = AITestSceneBuilder.CreateBuildingTemplate(
                "advanced-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            advancedShipyard.TypeID = "advanced-shipyard";
            advancedShipyard.ProductionRates[ManufacturingType.Ship] = 2;
            advancedShipyard.ResearchOrder = 5;
            advancedShipyard.MaintenanceCost =
                replacement.MaintenanceCost + maintenanceBudget + maintenanceBudgetOffset;
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(advancedShipyard),
            };
            return (game, empire, planet, replacement, advancedShipyard, maintenanceBudget);
        }

        /// <summary>
        /// Creates two priority fleets and seven-yard and one-yard producers with different useful hulls.
        /// </summary>
        /// <param name="large">Receives the seven-yard producer.</param>
        /// <param name="small">Receives the one-yard producer.</param>
        /// <returns>The faction turn containing the two unfilled fleet demands.</returns>
        private static AITurnContext CreateYardAllocationContext(out Planet large, out Planet small)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction _);
            game.Config.AI.Infrastructure.CapitalShipMaximumBuildTicks = 180;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            large = AITestSceneBuilder.AddPlanet(game, sector, "large", faction.InstanceID);
            small = AITestSceneBuilder.AddPlanet(game, sector, "small", faction.InstanceID);
            for (int index = 0; index < 8; index++)
                AITestSceneBuilder.AddProductionFacility(
                    game,
                    index == 7 ? small : large,
                    "yard-" + index,
                    BuildingType.Shipyard,
                    ManufacturingType.Ship,
                    processRate: 10
                );
            CapitalShip largeHull = AITestSceneBuilder.CreateCapitalShip(
                "a-large-hull",
                faction.InstanceID
            );
            largeHull.ConstructionCost = 112;
            CapitalShip smallHull = AITestSceneBuilder.CreateCapitalShip(
                "z-small-hull",
                faction.InstanceID
            );
            smallHull.ConstructionCost = 14;
            faction.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new(largeHull),
                new(smallHull),
            };
            Fleet primary = EntityFactory.CreateFleet("primary", faction.InstanceID);
            Fleet secondary = EntityFactory.CreateFleet("secondary", faction.InstanceID);
            foreach (Fleet fleet in new[] { primary, secondary })
            {
                fleet.RoleType = FleetRoleType.Battle;
                fleet.Order = new FleetOrder { OrderType = FleetOrderType.Attack };
                game.AttachNode(fleet, large);
            }
            AITurnContext context = AITestSceneBuilder.CreateContext(
                game,
                faction,
                random: new SequenceRNG(intValues: new[] { 0 })
            );
            context.SetFleetProductionPriorities(new[] { primary, secondary });
            context.SetProductionDemands(
                new[] { primary, secondary }.Select(fleet => new AIProductionDemand(
                    fleet.InstanceID,
                    AIProductionDemandKind.FleetCapitalShip,
                    ManufacturingType.Ship,
                    BuildingType.None,
                    fleet,
                    1,
                    capitalFirepowerDeficit: SpaceCombatStrengthCalculator.GetCapitalShipFirepowerAgainstCapitalShips(
                        largeHull
                    ),
                    baseDemandPercent: 100
                ))
            );
            return context;
        }

        /// <summary>
        /// Creates shipyard selection scene.
        /// </summary>
        /// <param name="affordableMaintenance">The affordable maintenance.</param>
        /// <param name="overBudgetMaintenance">The over budget maintenance.</param>
        /// <returns>The created shipyard selection scene.</returns>
        private static (
            GameRoot game,
            Faction faction,
            Building affordableShipyard,
            Building overBudgetShipyard
        ) CreateShipyardSelectionScene(int affordableMaintenance, int overBudgetMaintenance)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.MinimumBattleFleetCount = 1;
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            game.Config.AI.Infrastructure.FacilityConstructionLaneReserve = 0;
            game.Config.AI.Infrastructure.ProductionFacilityMaintenanceAllocationPercent = 3;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "shipyard-system");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "construction-world",
                empire.InstanceID,
                energyCapacity: 20,
                rawResourceNodes: 2
            );
            planet.SetPopularSupport(empire.InstanceID, 100);
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "construction-yard",
                BuildingType.ConstructionFacility,
                ManufacturingType.Building
            );
            AddResourceEconomy(game, planet);

            Building affordableShipyard = AITestSceneBuilder.CreateBuildingTemplate(
                "affordable-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            affordableShipyard.ProductionRates[ManufacturingType.Ship] = 2;
            affordableShipyard.MaintenanceCost = affordableMaintenance;
            Building overBudgetShipyard = AITestSceneBuilder.CreateBuildingTemplate(
                "over-budget-shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            overBudgetShipyard.ProductionRates[ManufacturingType.Ship] = 1;
            overBudgetShipyard.MaintenanceCost = overBudgetMaintenance;
            empire.ResearchQueue[ManufacturingType.Building] = new List<Technology>
            {
                new Technology(affordableShipyard),
                new Technology(overBudgetShipyard),
            };
            return (game, empire, affordableShipyard, overBudgetShipyard);
        }
    }
}
