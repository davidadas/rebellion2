using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public sealed class FleetCompositionTests
    {
        private const string _ownerId = "owner";

        private FleetComposition _composition;
        private GameRoot _game;
        private Planet _planet;

        /// <summary>
        /// Registers an owned planet for fleet membership tests.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
            _game.GetFactions().Add(new Faction { InstanceID = _ownerId });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            _game.AttachNode(sector, _game.Galaxy);
            _planet = new Planet
            {
                InstanceID = "planet",
                OwnerInstanceID = _ownerId,
                IsColonized = true,
            };
            _game.AttachNode(_planet, sector);
            _composition = new FleetComposition(_game);
        }

        [Test]
        public void CreateAtPlanet_SnapshotDestination_CreatesFleetOnLivePlanet()
        {
            Fleet fleet = _composition.CreateAtPlanet(
                new Planet { InstanceID = _planet.InstanceID },
                _ownerId
            );

            Assert.IsNotNull(fleet);
            Assert.AreSame(_planet, fleet.GetParent());
            Assert.AreEqual(_ownerId, fleet.GetOwnerInstanceID());
        }

        [Test]
        public void CreateAtPlanet_InvalidOwner_DoesNotCreateFleet()
        {
            Fleet fleet = _composition.CreateAtPlanet(_planet, string.Empty);

            Assert.IsNull(fleet);
            Assert.IsEmpty(_planet.GetChildren<Fleet>());
        }

        [Test]
        public void RemoveEmptyFleet_PopulatedFleet_PreservesFleet()
        {
            Fleet fleet = new Fleet(_ownerId, "fleet") { InstanceID = "fleet" };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "ship",
                    OwnerInstanceID = _ownerId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                fleet
            );

            bool removed = _composition.RemoveEmptyFleet(fleet);

            Assert.IsFalse(removed);
            Assert.AreSame(_planet, fleet.GetParent());
        }

        [Test]
        public void RemoveEmptyFleet_EmptyFleet_RemovesFleet()
        {
            Fleet fleet = new Fleet(_ownerId, "fleet") { InstanceID = "fleet" };
            _game.AttachNode(fleet, _planet);

            bool removed = _composition.RemoveEmptyFleet(fleet);

            Assert.IsTrue(removed);
            Assert.IsNull(fleet.GetParent());
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID));
        }
    }
}
