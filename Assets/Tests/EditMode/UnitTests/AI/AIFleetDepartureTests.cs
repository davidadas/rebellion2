using NUnit.Framework;
using Rebellion.AI;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Tests.AI.Helpers;

namespace Rebellion.Tests.AI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class AIFleetDepartureTests
    {
        [Test]
        public void GetCombatValue_SplitFleet_CountsTransferredFighterOnlyOnDepartingShip()
        {
            GameRoot game = AITestSceneBuilder.CreateFleetPlanningGame(out Faction faction, out _);
            string owner = faction.InstanceID;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet planet = AITestSceneBuilder.AddPlanet(game, sector, "origin", owner);
            Fleet fleet = EntityFactory.CreateFleet("fleet", owner);
            CapitalShip leaving = AITestSceneBuilder.CreateCapitalShip(
                "leaving",
                owner,
                starfighterCapacity: 2
            );
            CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                "stranded",
                owner,
                starfighterCapacity: 2
            );
            game.AttachNode(fleet, planet);
            game.AttachNode(leaving, fleet);
            game.AttachNode(stranded, fleet);
            Starfighter transfer = AITestSceneBuilder.CreateStarfighter("transfer", owner);
            game.AttachNode(transfer, stranded);
            foreach (CapitalShip ship in new[] { leaving, stranded })
            {
                Starfighter incoming = AITestSceneBuilder.CreateStarfighter(
                    ship.InstanceID + "-incoming",
                    owner,
                    laserCannon: 20
                );
                incoming.Movement = TestMovement.Create(transitTicks: 4);
                game.AttachNode(incoming, ship);
            }

            AIFleetDeparture departure = new AIFleetDeparture(
                fleet,
                new[] { leaving },
                new[] { stranded },
                new (IMovable, CapitalShip)[] { (transfer, leaving) },
                game.Config.Combat,
                AITestSceneBuilder.CreateContext(game, faction).Assessment
            );

            Assert.AreEqual(
                leaving.GetCombatValue() + transfer.GetCombatValue(),
                departure.GetCombatValue()
            );
            Assert.AreEqual(stranded.GetCombatValue(), departure.GetRemainingCombatValue());
        }
    }
}
