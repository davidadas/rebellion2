using System;
using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Modding;

namespace Rebellion.Tests.Sessions
{
    public sealed class ModContextTests
    {
        [Test]
        public void Observe_ReconnectedMod_ReceivesCurrentCampaign()
        {
            var first = TestGame.Create(TestConfig.Create());
            var next = TestGame.Create(TestConfig.Create());
            using var firstSession = new GameSession(first, TestGameData.Create(first.Config));
            using var nextSession = new GameSession(next, TestGameData.Create(next.Config));
            var mod = CreateMod();
            var disconnect = new List<Action>();
            mod.Observe<UnitArrivedResult>((game, _) => mod.Data.Set(game, "arrival", "seen"));
            mod.Connect(firstSession, disconnect);
            foreach (var remove in disconnect)
                remove();
            disconnect.Clear();
            mod.Connect(nextSession, disconnect);

            nextSession.Results.Publish(
                new UnitArrivedResult { Unit = new Starfighter(), Destination = new Planet() }
            );

            Assert.IsTrue(mod.Data.TryGet(next, "arrival", out _));
            Assert.IsFalse(mod.Data.TryGet(first, "arrival", out _));
        }

        [Test]
        public void Observe_ArrivalAfterDisconnect_LeavesLastRecordedPlanetIntact()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            var mod = CreateMod();
            var disconnect = new List<Action>();
            var squadron = new Starfighter();
            mod.Observe<UnitArrivedResult>(
                (_, result) =>
                {
                    if (result.Unit is Starfighter fighter && result.Destination != null)
                        mod.Data.Set(fighter, "lastPlanet", result.Destination.InstanceID);
                }
            );
            mod.Connect(session, disconnect);
            session.Results.Publish(
                new UnitArrivedResult
                {
                    Unit = squadron,
                    Destination = new Planet { InstanceID = "home" },
                }
            );
            foreach (var remove in disconnect)
                remove();
            session.Results.Publish(
                new UnitArrivedResult
                {
                    Unit = squadron,
                    Destination = new Planet { InstanceID = "away" },
                }
            );
            Assert.IsTrue(mod.Data.TryGet(squadron, "lastPlanet", out var id));
            Assert.AreEqual("home", id);
        }

        /// <summary>
        /// Creates the gameplay mod whose callbacks follow the active campaign.
        /// </summary>
        /// <returns>A mod context with no registered handlers.</returns>
        private static ModContext CreateMod() =>
            new ModContext(
                ContentModDefinition.Create(
                    "raid",
                    "1",
                    "Raid",
                    new ContentPackDefinition { ID = "base", Version = "1" }
                )
            );
    }
}
