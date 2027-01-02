using System.Collections.Generic;
using System.Xml.Linq;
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
    public class CampaignStatisticsTests
    {
        [Test]
        public void RecordResults_SpaceBattleAndShipDestruction_CountsEachSideOnce()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            CampaignStatisticsObserver observer = new(game);
            CapitalShip destroyed = new() { InstanceID = "ship", OwnerInstanceID = "defender" };
            GameObjectDestroyedResult loss = new() { DestroyedObject = destroyed };
            SpaceCombatResult battle = new()
            {
                AttackerOwnerInstanceID = "attacker",
                DefenderOwnerInstanceID = "defender",
                Winner = SpaceCombatResult.BattleOutcome.Attacker,
                Events = new List<GameResult> { loss },
            };

            observer.RecordResults(new GameResult[] { battle, loss, loss });

            FactionCampaignStatistics attacker = game.CampaignStatistics.ForFaction("attacker");
            FactionCampaignStatistics defender = game.CampaignStatistics.ForFaction("defender");
            Assert.AreEqual(1, attacker.BattlesWon);
            Assert.AreEqual(1, attacker.ShipsDestroyed);
            Assert.AreEqual(1, defender.BattlesLost);
            Assert.AreEqual(1, defender.ShipsLost);
        }

        [Test]
        public void ResultBus_BombardmentAndEvacuation_CountShipLossesAndCreditsOnce()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            GameResultBus bus = new();
            using CampaignStatisticsObserver observer = new(game);
            observer.Connect(bus);
            CapitalShip destroyed = new()
            {
                InstanceID = "destroyed",
                OwnerInstanceID = "attacker",
            };
            CapitalShip evacuated = new()
            {
                InstanceID = "evacuated",
                OwnerInstanceID = "defender",
            };
            GameObjectDestroyedResult loss = new() { DestroyedObject = destroyed };
            BombardmentResult bombardment = new()
            {
                AttackerOwnerInstanceID = "attacker",
                DefenderOwnerInstanceID = "defender",
                Events = new List<GameResult> { loss },
            };
            EvacuationLossesResult evacuation = new()
            {
                LostShips = new List<CapitalShip> { evacuated },
            };

            bus.Publish(new GameResult[] { bombardment, loss, evacuation, evacuation });

            Assert.AreEqual(1, game.CampaignStatistics.ForFaction("attacker").ShipsLost);
            Assert.AreEqual(1, game.CampaignStatistics.ForFaction("defender").ShipsDestroyed);
            Assert.AreEqual(1, game.CampaignStatistics.ForFaction("defender").ShipsLost);
            Assert.AreEqual(0, game.CampaignStatistics.ForFaction("attacker").ShipsDestroyed);
        }

        [Test]
        public void RecordResults_DrawAndBlockedAssault_DoNotCountAsBattles()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            CampaignStatisticsObserver observer = new(game);

            observer.RecordResults(
                new GameResult[]
                {
                    new SpaceCombatResult
                    {
                        AttackerOwnerInstanceID = "attacker",
                        DefenderOwnerInstanceID = "defender",
                        Winner = SpaceCombatResult.BattleOutcome.Draw,
                    },
                    new PlanetaryAssaultResult
                    {
                        AttackerOwnerInstanceID = "attacker",
                        DefenderOwnerInstanceID = "defender",
                        BlockedByShields = true,
                        InitialAttackerRegimentCount = 1,
                        InitialDefenderRegimentCount = 1,
                    },
                }
            );

            Assert.IsEmpty(game.CampaignStatistics.Factions);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RecordResults_DefendedAssault_CountsWinnerAndLoser(bool success)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            CampaignStatisticsObserver observer = new(game);
            PlanetaryAssaultResult assault = new()
            {
                AttackerOwnerInstanceID = "attacker",
                DefenderOwnerInstanceID = "defender",
                InitialAttackerRegimentCount = 1,
                InitialDefenderRegimentCount = 1,
                Success = success,
            };

            observer.RecordResults(new GameResult[] { assault });

            Assert.AreEqual(
                1,
                game.CampaignStatistics.ForFaction(success ? "attacker" : "defender").BattlesWon
            );
            Assert.AreEqual(
                1,
                game.CampaignStatistics.ForFaction(success ? "defender" : "attacker").BattlesLost
            );
        }

        [Test]
        public void RecordResults_CaptureReleaseRecapture_CountsTransitionsNotDuplicates()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            CampaignStatisticsObserver observer = new(game);
            Officer officer = EntityFactory.CreateOfficer("officer", "owner");
            OfficerCaptureStateResult capture = new()
            {
                TargetOfficer = officer,
                IsCaptured = true,
            };
            OfficerCaptureStateResult release = new()
            {
                TargetOfficer = officer,
                IsCaptured = false,
            };

            observer.RecordResults(new GameResult[] { capture, capture, release, capture });
            observer.RecordResults(new GameResult[] { capture });

            Assert.AreEqual(2, game.CampaignStatistics.ForFaction("owner").OfficersCaptured);
        }

        [Test]
        public void RecordResults_RepeatedDeath_CountsOfficerOnlyOnce()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            CampaignStatisticsObserver observer = new(game);
            Officer officer = EntityFactory.CreateOfficer("officer", "owner");
            OfficerKilledResult death = new() { TargetOfficer = officer };

            observer.RecordResults(new GameResult[] { death, death });
            observer.RecordResults(new GameResult[] { death });

            Assert.AreEqual(1, game.CampaignStatistics.ForFaction("owner").OfficersKilled);
        }

        [Test]
        public void SerializeDeserialize_Statistics_PreservesCountersAndMissionBreakdown()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.CampaignStatistics.TrackingStartTick = 7;
            FactionCampaignStatistics faction = game.CampaignStatistics.ForFaction("owner");
            faction.BattlesWon = 9;
            faction.ResourcesUsed = 12;
            faction.Officers["officer"] = new OfficerCampaignStatistics
            {
                Name = "Agent",
                SuccessfulMissions = new Dictionary<string, long> { ["mission"] = 3 },
            };
            game.CampaignStatistics.CapturedOfficers["officer"] = true;

            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(game)
            );

            FactionCampaignStatistics saved = restored.CampaignStatistics.ForFaction("owner");
            Assert.AreEqual(7, restored.CampaignStatistics.TrackingStartTick);
            Assert.AreEqual(9, saved.BattlesWon);
            Assert.AreEqual(12, saved.ResourcesUsed);
            Assert.AreEqual("Agent", saved.Officers["officer"].Name);
            Assert.AreEqual(3, saved.Officers["officer"].SuccessfulMissions["mission"]);
            Assert.IsTrue(restored.CampaignStatistics.CapturedOfficers["officer"]);
        }

        [Test]
        public void StartSession_LegacySave_SeedsExistingCapturesAndStartsAtCurrentTick()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.CurrentTick = 73;
            game.GetFactions().Add(new Faction { InstanceID = "owner" });
            game.GetFactions().Add(new Faction { InstanceID = "captor" });
            PlanetSector sector = new() { InstanceID = "sector" };
            Planet planet = new()
            {
                InstanceID = "planet",
                OwnerInstanceID = "captor",
                IsColonized = true,
            };
            Officer officer = EntityFactory.CreateOfficer("officer", "owner");
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "captor";
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(officer, planet);
            XElement save = XElement.Parse(SerializationHelper.Serialize(game));
            save.Element(nameof(GameRoot.CampaignStatistics))?.Remove();
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(save.ToString());

            using GameSession session = TestGameData.CreateSession(restored);

            Assert.AreEqual(73, restored.CampaignStatistics.TrackingStartTick);
            Assert.IsTrue(restored.CampaignStatistics.CapturedOfficers.ContainsKey("officer"));
            Assert.IsEmpty(restored.CampaignStatistics.Factions);
        }
    }
}
