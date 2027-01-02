using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public sealed class MissionStatisticsObserverTests
    {
        [Test]
        public void SessionPipeline_MissionCompletion_RecordsBeforeVictoryIsPresented()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new Faction { InstanceID = "faction" };
            game.GetFactions().Add(faction);
            using GameSession session = TestGameData.CreateSession(game);
            Officer officer = new Officer { InstanceID = "officer", OwnerInstanceID = "faction" };
            StubMission mission = new StubMission("faction", "planet");
            mission.AddChild(officer);
            MissionCompletedResult completion = mission.BuildCompletedResult(
                MissionOutcome.Success,
                game
            );
            long countAtVictory = 0;
            session.Pipeline.VictoryDeclared += _ =>
                countAtVictory = game
                    .CampaignStatistics.ForFaction("faction")
                    .Officers["officer"]
                    .SuccessfulMissions["Stub"];

            session.Pipeline.ProcessResults(
                new GameResult[]
                {
                    completion,
                    new VictoryResult { Winner = faction },
                },
                processMessages: false
            );

            Assert.AreEqual(1, countAtVictory);
        }

        [Test]
        public void HandleResults_SuccessfulExecutions_CreditUniquePrimaryOfficersAfterTeardown()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            GameResultBus bus = new GameResultBus();
            using MissionStatisticsObserver observer = new MissionStatisticsObserver(game);
            observer.Connect(bus);
            Officer main = new Officer
            {
                InstanceID = "main",
                OwnerInstanceID = "original",
                DisplayName = "Officer",
            };
            Officer second = new Officer { InstanceID = "second", OwnerInstanceID = "original" };
            Officer decoy = new Officer { InstanceID = "decoy", OwnerInstanceID = "original" };
            StubMission mission = new StubMission("original", "planet") { InstanceID = "mission" };
            mission.AddChild(main);
            mission.AddChild(second);
            mission.AddDecoyParticipant(decoy);
            MissionCompletedResult first = mission.BuildCompletedResult(
                MissionOutcome.Success,
                game,
                new List<IMissionParticipant> { main, main, second, decoy }
            );
            MissionCompletedResult repeat = mission.BuildCompletedResult(
                MissionOutcome.Success,
                game,
                new List<IMissionParticipant> { main, second, decoy }
            );
            repeat.CompletionReason = MissionCompletionReason.ResearchProgress;
            repeat.CanContinue = true;
            MissionCompletedResult otherType = mission.BuildCompletedResult(
                MissionOutcome.Success,
                game,
                new List<IMissionParticipant> { main }
            );
            otherType.MissionTypeID = "Other";
            mission.RemoveParticipant(main);
            mission.RemoveParticipant(second);
            mission.RemoveParticipant(decoy);
            mission.OwnerInstanceID = "other";
            main.OwnerInstanceID = "other";

            bus.Publish(new GameResult[] { first, first, repeat, otherType });
            bus.Publish(first);

            FactionCampaignStatistics faction = game.CampaignStatistics.ForFaction("original");
            Assert.AreEqual("Officer", faction.Officers["main"].Name);
            Assert.AreEqual(2, faction.Officers["main"].SuccessfulMissions["Stub"]);
            Assert.AreEqual(2, faction.Officers["second"].SuccessfulMissions["Stub"]);
            Assert.AreEqual(1, faction.Officers["main"].SuccessfulMissions["Other"]);
            Assert.IsFalse(faction.Officers.ContainsKey("decoy"));
            Assert.IsFalse(game.CampaignStatistics.Factions.ContainsKey("other"));
        }

        [Test]
        public void HandleResults_FailedFoiledAndDisposedResults_DoNotCount()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            GameResultBus bus = new GameResultBus();
            MissionStatisticsObserver observer = new MissionStatisticsObserver(game);
            observer.Connect(bus);
            Officer officer = new Officer { InstanceID = "officer", OwnerInstanceID = "faction" };
            StubMission mission = new StubMission("faction", "planet");
            mission.AddChild(officer);
            MissionCompletedResult failed = mission.BuildCompletedResult(
                MissionOutcome.Failed,
                game
            );
            MissionCompletedResult foiled = mission.BuildCompletedResult(
                MissionOutcome.Foiled,
                game
            );
            MissionCompletedResult success = mission.BuildCompletedResult(
                MissionOutcome.Success,
                game
            );

            bus.Publish(new GameResult[] { failed, foiled });
            observer.Dispose();
            bus.Publish(success);

            Assert.IsEmpty(game.CampaignStatistics.Factions);
        }
    }
}
