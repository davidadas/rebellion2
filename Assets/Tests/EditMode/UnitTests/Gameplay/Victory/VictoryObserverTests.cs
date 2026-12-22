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
    public class VictoryObserverTests
    {
        [Test]
        public void HandleResults_HeadquartersLost_ProducesVictory()
        {
            (GameRoot game, Faction defender, Faction attacker, Planet headquarters) = BuildScene();
            VictoryObserver observer = CreateObserver(game);

            List<GameResult> results = observer.HandleResults(
                new GameResult[]
                {
                    new HeadquartersCapturedResult
                    {
                        Planet = headquarters,
                        Defender = defender,
                        Attacker = attacker,
                    },
                }
            );

            VictoryResult victory = results.OfType<VictoryResult>().Single();
            Assert.AreSame(attacker, victory.Winner);
            CollectionAssert.AreEqual(new[] { defender }, victory.DefeatedFactions);
            Assert.AreEqual(200, victory.Tick);
        }

        [Test]
        public void HandleResults_HeadquartersLostWithoutAttacker_UsesSoleOpponent()
        {
            (GameRoot game, Faction defender, Faction attacker, Planet headquarters) = BuildScene();
            attacker.HasLostHeadquarters = true;
            VictoryObserver observer = CreateObserver(game);

            List<GameResult> results = observer.HandleResults(
                new GameResult[]
                {
                    new HeadquartersDestroyedResult { Planet = headquarters, Defender = defender },
                }
            );

            Assert.AreSame(attacker, results.OfType<VictoryResult>().Single().Winner);
        }

        [Test]
        public void HandleResults_AttackerlessHeadquartersLossWithTwoOpponents_IsAmbiguous()
        {
            (GameRoot game, Faction defender, _, Planet headquarters) = BuildScene();
            game.GetFactions()
                .Add(
                    new Faction
                    {
                        InstanceID = "defeated",
                        HQInstanceID = "hq-defeated",
                        HasLostHeadquarters = true,
                    }
                );
            VictoryObserver observer = CreateObserver(game);

            List<GameResult> results = observer.HandleResults(
                new GameResult[]
                {
                    new HeadquartersDestroyedResult { Planet = headquarters, Defender = defender },
                }
            );

            Assert.IsEmpty(results);
        }

        [Test]
        public void HandleResults_CandidateHeadquartersAlreadyLost_ProducesVictory()
        {
            (GameRoot game, Faction defender, Faction attacker, Planet headquarters) = BuildScene();
            attacker.HasLostHeadquarters = true;
            VictoryObserver observer = CreateObserver(game);

            List<GameResult> results = observer.HandleResults(
                new GameResult[]
                {
                    new HeadquartersCapturedResult
                    {
                        Planet = headquarters,
                        Defender = defender,
                        Attacker = attacker,
                    },
                }
            );

            Assert.AreSame(attacker, results.OfType<VictoryResult>().Single().Winner);
        }

        [Test]
        public void HandleResults_OrderedHeadquartersLosses_ProducesFirstCandidateVictory()
        {
            (GameRoot game, Faction empire, Faction rebels, Planet empireHeadquarters) =
                BuildScene();
            Planet rebelHeadquarters = game.GetSceneNodeByInstanceID<Planet>("hq-rebels");
            game.ChangeOwnership(rebelHeadquarters, empire.InstanceID);
            VictoryObserver observer = CreateObserver(game);

            List<GameResult> results = observer.HandleResults(
                new GameResult[]
                {
                    new HeadquartersCapturedResult
                    {
                        Planet = empireHeadquarters,
                        Defender = empire,
                        Attacker = rebels,
                    },
                    new HeadquartersCapturedResult
                    {
                        Planet = rebelHeadquarters,
                        Defender = rebels,
                        Attacker = empire,
                    },
                }
            );

            Assert.AreSame(rebels, results.OfType<VictoryResult>().Single().Winner);
        }

        [Test]
        public void HandleResults_ConquestOfficerRemainsFree_DoesNotProduceVictory()
        {
            (GameRoot game, Faction defender, Faction attacker, Planet headquarters) = BuildScene(
                GameVictoryCondition.Conquest
            );
            defender.Settings.ConquestOfficerInstanceIDs.Add("leader");
            Planet defenderPlanet = AddOwnedPlanet(game, headquarters, defender, "defender-home");
            game.AttachNode(
                new Officer { InstanceID = "leader", OwnerInstanceID = defender.InstanceID },
                defenderPlanet
            );
            VictoryObserver observer = CreateObserver(game);

            List<GameResult> results = observer.HandleResults(
                new GameResult[]
                {
                    new HeadquartersCapturedResult { Defender = defender, Attacker = attacker },
                }
            );

            Assert.IsEmpty(results);
        }

        [Test]
        public void HandleResults_LastConquestOfficerCaptured_ProducesVictoryImmediately()
        {
            (GameRoot game, Faction defender, Faction attacker, Planet headquarters) = BuildScene(
                GameVictoryCondition.Conquest
            );
            defender.Settings.ConquestOfficerInstanceIDs.Add("leader");
            attacker.HasLostHeadquarters = true;
            Officer leader = new Officer
            {
                InstanceID = "leader",
                OwnerInstanceID = defender.InstanceID,
                IsCaptured = true,
                CaptorInstanceID = attacker.InstanceID,
            };
            game.AttachNode(leader, headquarters);
            Planet defenderPlanet = AddOwnedPlanet(game, headquarters, defender, "defender-home");
            game.AttachNode(
                new Officer { InstanceID = "other-officer", OwnerInstanceID = defender.InstanceID },
                defenderPlanet
            );
            VictoryObserver observer = CreateObserver(game);

            List<GameResult> results = observer.HandleResults(
                new GameResult[]
                {
                    new OfficerCaptureStateResult
                    {
                        TargetOfficer = leader,
                        IsCaptured = true,
                        CaptorInstanceID = attacker.InstanceID,
                    },
                }
            );

            Assert.AreSame(attacker, results.OfType<VictoryResult>().Single().Winner);
        }

        [Test]
        public void HandleResults_ConquestOfficerReleased_DoesNotProduceVictory()
        {
            (GameRoot game, Faction defender, Faction attacker, Planet headquarters) = BuildScene(
                GameVictoryCondition.Conquest
            );
            defender.Settings.ConquestOfficerInstanceIDs.Add("leader");
            Officer leader = new Officer
            {
                InstanceID = "leader",
                OwnerInstanceID = defender.InstanceID,
            };
            Planet defenderPlanet = AddOwnedPlanet(game, headquarters, defender, "defender-home");
            game.AttachNode(leader, defenderPlanet);
            VictoryObserver observer = CreateObserver(game);

            List<GameResult> results = observer.HandleResults(
                new GameResult[]
                {
                    new OfficerCaptureStateResult
                    {
                        TargetOfficer = leader,
                        IsCaptured = false,
                        CaptorInstanceID = attacker.InstanceID,
                    },
                }
            );

            Assert.IsEmpty(results);
        }

        [Test]
        public void Connect_LastConquestOfficerCaptured_QueuesVictoryOnResultBus()
        {
            (GameRoot game, Faction defender, Faction attacker, Planet headquarters) = BuildScene(
                GameVictoryCondition.Conquest
            );
            defender.Settings.ConquestOfficerInstanceIDs.Add("leader");
            Officer leader = new Officer
            {
                InstanceID = "leader",
                OwnerInstanceID = defender.InstanceID,
                IsCaptured = true,
                CaptorInstanceID = attacker.InstanceID,
            };
            game.AttachNode(leader, headquarters);
            GameResultBus bus = new();
            using VictoryObserver observer = CreateObserver(game);
            observer.Connect(bus);

            List<GameResult> results = bus.Publish(
                new OfficerCaptureStateResult
                {
                    TargetOfficer = leader,
                    IsCaptured = true,
                    CaptorInstanceID = attacker.InstanceID,
                }
            );

            Assert.AreSame(attacker, results.OfType<VictoryResult>().Single().Winner);
        }

        [TestCase(GameVictoryCondition.Headquarters)]
        [TestCase(GameVictoryCondition.Conquest)]
        public void Connect_MobileHeadquartersNeutralized_QueuesVictoryImmediately(
            GameVictoryCondition victoryCondition
        )
        {
            (GameRoot game, Faction empire, Faction rebels, Planet coruscant) = BuildScene(
                victoryCondition
            );
            game.ChangeOwnership(coruscant, empire.InstanceID);
            Planet headquarters = game.GetSceneNodeByInstanceID<Planet>(rebels.HQInstanceID);
            AddMobileHeadquarters(game, rebels, headquarters);
            AddConquestOfficers(game, rebels, empire, coruscant);
            GameResultBus bus = new();
            using HeadquartersObserver headquartersObserver = new(game);
            using VictoryObserver victoryObserver = CreateObserver(game);
            headquartersObserver.Connect(bus);
            victoryObserver.Connect(bus);
            PlanetaryControlCommands control = new(
                game,
                new PlanetaryControlQueries(game),
                new FogOfWarQueries(game)
            );

            List<GameResult> results = bus.Publish(control.ClearPlanetOwnership(headquarters));

            VictoryResult victory = results.OfType<VictoryResult>().Single();
            Assert.AreSame(empire, victory.Winner);
            CollectionAssert.AreEqual(new[] { rebels }, victory.DefeatedFactions);
            Assert.AreEqual(game.CurrentTick, victory.Tick);
            Assert.IsNull(headquarters.OwnerInstanceID);
        }

        [Test]
        public void Connect_LeaderCapturedAfterHeadquartersNeutralized_QueuesVictory()
        {
            (GameRoot game, Faction empire, Faction rebels, Planet coruscant) = BuildScene(
                GameVictoryCondition.Conquest
            );
            game.ChangeOwnership(coruscant, empire.InstanceID);
            Planet headquarters = game.GetSceneNodeByInstanceID<Planet>(rebels.HQInstanceID);
            AddMobileHeadquarters(game, rebels, headquarters);
            AddConquestOfficers(game, rebels, empire, coruscant);
            Officer luke = game.GetSceneNodeByInstanceID<Officer>("LUKE_SKYWALKER");
            luke.IsCaptured = false;
            luke.CaptorInstanceID = null;
            GameResultBus bus = new();
            using HeadquartersObserver headquartersObserver = new(game);
            using VictoryObserver victoryObserver = CreateObserver(game);
            headquartersObserver.Connect(bus);
            victoryObserver.Connect(bus);
            PlanetaryControlCommands control = new(
                game,
                new PlanetaryControlQueries(game),
                new FogOfWarQueries(game)
            );
            List<GameResult> neutralization = bus.Publish(
                control.ClearPlanetOwnership(headquarters)
            );
            Assert.IsEmpty(neutralization.OfType<VictoryResult>());
            luke.IsCaptured = true;
            luke.CaptorInstanceID = empire.InstanceID;

            List<GameResult> results = bus.Publish(
                new OfficerCaptureStateResult
                {
                    TargetOfficer = luke,
                    IsCaptured = true,
                    CaptorInstanceID = empire.InstanceID,
                    Tick = game.CurrentTick,
                }
            );

            Assert.AreSame(empire, results.OfType<VictoryResult>().Single().Winner);
        }

        /// <summary>
        /// Creates a faction's stationed mobile headquarters on its current headquarters planet.
        /// </summary>
        /// <param name="game">The game containing the faction and planet.</param>
        /// <param name="faction">The headquarters owner.</param>
        /// <param name="planet">The headquarters location.</param>
        private static void AddMobileHeadquarters(GameRoot game, Faction faction, Planet planet)
        {
            faction.Settings.Headquarters = new HeadquartersSettings { IsMobile = true };
            Building headquarters = new()
            {
                InstanceID = "mobile-headquarters",
                OwnerInstanceID = faction.InstanceID,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            planet.EnergyCapacity = 1;
            planet.IsHeadquarters = true;
            game.AttachNode(headquarters, planet);
            faction.HeadquartersUnitInstanceID = headquarters.InstanceID;
        }

        /// <summary>
        /// Creates the two captured officers required by conquest objectives.
        /// </summary>
        /// <param name="game">The game containing the officers.</param>
        /// <param name="owner">The officers' faction.</param>
        /// <param name="captor">The faction holding the officers.</param>
        /// <param name="prison">The planet containing the prisoners.</param>
        private static void AddConquestOfficers(
            GameRoot game,
            Faction owner,
            Faction captor,
            Planet prison
        )
        {
            foreach (string id in new[] { "LUKE_SKYWALKER", "MON_MOTHMA" })
            {
                owner.Settings.ConquestOfficerInstanceIDs.Add(id);
                game.AttachNode(
                    new Officer
                    {
                        InstanceID = id,
                        OwnerInstanceID = owner.InstanceID,
                        IsCaptured = true,
                        CaptorInstanceID = captor.InstanceID,
                    },
                    prison
                );
            }
        }

        /// <summary>
        /// Creates a victory observer for the supplied game.
        /// </summary>
        /// <param name="game">The game to observe.</param>
        /// <returns>The configured observer.</returns>
        private static VictoryObserver CreateObserver(GameRoot game)
        {
            return new VictoryObserver(new VictoryCommands(game), new VictoryQueries(game));
        }

        /// <summary>
        /// Adds a colonized planet owned by the specified faction.
        /// </summary>
        /// <param name="game">The game receiving the planet.</param>
        /// <param name="sibling">A planet in the destination sector.</param>
        /// <param name="owner">The planet owner.</param>
        /// <param name="instanceId">The planet instance identifier.</param>
        /// <returns>The attached planet.</returns>
        private static Planet AddOwnedPlanet(
            GameRoot game,
            Planet sibling,
            Faction owner,
            string instanceId
        )
        {
            Planet planet = new Planet
            {
                InstanceID = instanceId,
                OwnerInstanceID = owner.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            game.AttachNode(planet, sibling.GetParent());
            return planet;
        }

        /// <summary>
        /// Creates a two-faction victory scene.
        /// </summary>
        /// <param name="victoryCondition">The active victory condition.</param>
        /// <returns>The game, factions, and lost headquarters planet.</returns>
        private static (
            GameRoot game,
            Faction empire,
            Faction rebels,
            Planet empireHeadquarters
        ) BuildScene(GameVictoryCondition victoryCondition = GameVictoryCondition.Headquarters)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Summary = new GameSummary { VictoryCondition = victoryCondition };
            game.CurrentTick = 200;
            Faction empire = new Faction { InstanceID = "empire" };
            Faction rebels = new Faction { InstanceID = "rebels" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(rebels);
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            game.AttachNode(sector, game.Galaxy);
            Planet empireHeadquarters = new Planet
            {
                InstanceID = "hq-empire",
                OwnerInstanceID = rebels.InstanceID,
                IsColonized = true,
            };
            game.AttachNode(empireHeadquarters, sector);
            empire.HQInstanceID = empireHeadquarters.InstanceID;
            Planet rebelHeadquarters = new Planet
            {
                InstanceID = "hq-rebels",
                OwnerInstanceID = rebels.InstanceID,
                IsColonized = true,
            };
            game.AttachNode(rebelHeadquarters, sector);
            rebels.HQInstanceID = rebelHeadquarters.InstanceID;
            return (game, empire, rebels, empireHeadquarters);
        }
    }
}
