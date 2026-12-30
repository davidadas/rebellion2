using System;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public sealed class JediObserverTests
    {
        private GameRoot _game;
        private GameResultBus _results;
        private JediObserver _observer;

        /// <summary>
        /// Connects discovery to a fresh campaign result bus.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
            _game.Config.Jedi.DiscoveringForceUserThreshold = 80;
            _results = new GameResultBus();
            _observer = new JediObserver(_game, new JediCommands(_game, new FixedRNG()));
            _observer.Connect(_results);
        }

        /// <summary>
        /// Releases the subscription even when a test reconnects the observer.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _observer.Dispose();
        }

        [Test]
        public void Connect_AlreadyObserving_RejectsDuplicateSubscription()
        {
            Assert.Throws<InvalidOperationException>(() => _observer.Connect(_results));
        }

        [Test]
        public void Dispose_OfficerCreatedAfterDisconnect_LeavesDiscoveryUnchanged()
        {
            PlanetSector sector = new() { InstanceID = "sector" };
            Planet planet = new() { InstanceID = "planet", IsColonized = true };
            Officer trainer = new()
            {
                InstanceID = "trainer",
                IsJediTrainer = true,
                ForceValue = 80,
            };
            _game.AttachNode(sector, _game.Galaxy);
            _game.AttachNode(planet, sector);
            _game.AttachNode(trainer, planet);
            GameObjectCreatedResult result = new() { GameObject = trainer };

            _observer.Dispose();
            _results.Publish(result);

            Assert.IsFalse(trainer.IsDiscoveringForceUser);
            _observer.Connect(_results);
            _results.Publish(result);
            Assert.IsTrue(trainer.IsDiscoveringForceUser);
        }
    }
}
