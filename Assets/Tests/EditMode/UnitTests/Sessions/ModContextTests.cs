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
        public void Observe_ArrivalAfterDisconnect_LeavesLastRecordedPlanetIntact()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            var definition = ContentModDefinition.Create(
                "raid",
                "1",
                "Raid",
                new ContentPackDefinition { ID = "base", Version = "1" }
            );
            var mod = new ModContext(definition);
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
    }
}
