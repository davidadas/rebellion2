using System.Linq;
using NUnit.Framework;
using Rebellion.AI;
using Rebellion.AI.Planners;
using Rebellion.AI.Proposals;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tests.AI.Helpers;

namespace Rebellion.Tests.AI.Planners
{
    [TestFixture]
    public class AIMaintenanceRecoveryPlannerTests
    {
        [Test]
        public void Plan_HybridShipyard_AccountsForEachProductionOutput()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(
                out Faction faction,
                out _,
                TestConfig.Create()
            );
            game.Config.AI.Selection.MaintenanceRecovery.Enabled = true;
            game.Config.AI.Infrastructure.ConstructionFacilityPrimaryHubTargetCount = 2;
            game.Config.AI.Infrastructure.ShipyardPrimaryHubTargetCount = 3;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "planet",
                faction.InstanceID
            );
            Building hybrid = AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "hybrid-yard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            hybrid.ProductionRates[ManufacturingType.Building] = 1;
            hybrid.MaintenanceCost = 100;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            var proposal = (AIMaintenanceRecoveryProposal)
                new AIMaintenanceRecoveryPlanner().Plan(context).Single();

            var contribution = proposal.Candidates.Single(candidate => candidate.Unit == hybrid);
            CollectionAssert.AreEquivalent(
                new[] { 2d, 3d },
                contribution.Contributions.Select(entry => entry.Key.Required)
            );
        }

        /// <summary>
        /// Does not request retirement when the difficulty-adjusted budget is solvent.
        /// </summary>
        [Test]
        public void Plan_HardBonusCoversCommittedCosts_ReturnsNoProposals()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(
                out Faction faction,
                out Faction _,
                TestConfig.Create()
            );
            game.Summary = new GameSummary { Difficulty = GameDifficulty.Hard };
            game.SetFactionController(faction.InstanceID, "ai", PlayerControllerType.AI);
            game.Config.DifficultyModifiers[GameDifficulty.Hard] = new DifficultyModifiers
            {
                MaintenanceCapacityPercent = 125,
            };
            game.Config.AI.Selection.MaintenanceRecovery.Enabled = true;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet planet = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "planet",
                faction.InstanceID,
                rawResourceNodes: 1
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "mine",
                BuildingType.Mine,
                ManufacturingType.None
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                planet,
                "refinery",
                BuildingType.Refinery,
                ManufacturingType.None
            );
            Regiment regiment = AITestSceneBuilder.CreateRegiment("regiment", faction.InstanceID);
            regiment.MaintenanceCost = 60;
            game.AttachNode(regiment, planet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            var proposals = new AIMaintenanceRecoveryPlanner().Plan(context);

            Assert.AreEqual(
                -10,
                ResourceProductionQueries.GetBaseMaintenanceHeadroom(game, faction)
            );
            Assert.IsEmpty(proposals);
        }
    }
}
