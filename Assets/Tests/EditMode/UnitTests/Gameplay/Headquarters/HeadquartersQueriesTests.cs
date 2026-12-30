using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class HeadquartersQueriesTests
    {
        [Test]
        public void CanRelocateHeadquarters_FriendlyDestination_LeavesHeadquartersUnchanged()
        {
            (GameRoot game, Faction faction, Planet origin, Planet destination, Building hq) =
                CreateGame(isMobile: true);

            bool allowed = new HeadquartersQueries(game).CanRelocateHeadquarters(hq, destination);

            Assert.IsTrue(allowed);
            Assert.IsNull(hq.Movement);
            Assert.AreSame(origin, hq.GetParent());
            Assert.IsTrue(origin.IsHeadquarters);
            Assert.AreEqual(origin.InstanceID, faction.HQInstanceID);
        }

        [TestCase("origin")]
        [TestCase("enemy")]
        [TestCase("destroyed")]
        [TestCase("uncolonized")]
        [TestCase("full")]
        public void CanRelocateHeadquarters_IneligibleDestination_ReturnsFalse(string reason)
        {
            (GameRoot game, _, Planet origin, Planet destination, Building hq) = CreateGame(
                isMobile: true
            );
            switch (reason)
            {
                case "origin":
                    destination = origin;
                    break;
                case "enemy":
                    destination.OwnerInstanceID = "enemy";
                    break;
                case "destroyed":
                    destination.IsDestroyed = true;
                    break;
                case "uncolonized":
                    destination.IsColonized = false;
                    break;
                case "full":
                    destination.EnergyCapacity = 0;
                    break;
            }

            bool allowed = new HeadquartersQueries(game).CanRelocateHeadquarters(hq, destination);

            Assert.IsFalse(allowed);
            Assert.IsNull(hq.Movement);
        }

        [Test]
        public void CanRelocateHeadquarters_StaleDestinationSnapshot_UsesCurrentOwnership()
        {
            (GameRoot game, _, _, Planet destination, Building hq) = CreateGame(isMobile: true);
            Planet destinationSnapshot = (Planet)destination.CreateCopy();
            destination.OwnerInstanceID = "enemy";

            Assert.IsFalse(
                new HeadquartersQueries(game).CanRelocateHeadquarters(hq, destinationSnapshot)
            );
        }

        [Test]
        public void CanRelocateHeadquarters_OriginSnapshot_ReturnsFalse()
        {
            (GameRoot game, _, Planet origin, _, Building hq) = CreateGame(isMobile: true);
            origin.EnergyCapacity = 2;

            Assert.IsFalse(
                new HeadquartersQueries(game).CanRelocateHeadquarters(
                    hq,
                    (Planet)origin.CreateCopy()
                )
            );
        }

        [Test]
        public void CanRelocateHeadquarters_HeadquartersInTransit_ReturnsFalse()
        {
            (GameRoot game, _, _, Planet destination, Building hq) = CreateGame(isMobile: true);
            hq.Movement = TestMovement.Create();

            Assert.IsFalse(new HeadquartersQueries(game).CanRelocateHeadquarters(hq, destination));
        }

        /// <summary>
        /// Creates a faction with headquarters and two registered planets.
        /// </summary>
        /// <param name="isMobile">Whether the headquarters may relocate.</param>
        /// <returns>The game, faction, origin, destination and headquarters building.</returns>
        private static (GameRoot, Faction, Planet, Planet, Building) CreateGame(bool isMobile)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new Faction
            {
                InstanceID = "alliance",
                HQInstanceID = "origin",
                Settings = new FactionSettings
                {
                    Headquarters = new HeadquartersSettings
                    {
                        FacilityTypeID = "BDHQ01",
                        IsMobile = isMobile,
                    },
                },
            };
            game.GetFactions().Add(faction);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector" };
            game.AttachNode(planetSector, game.GetGalaxyMap());
            Planet origin = new Planet
            {
                InstanceID = "origin",
                OwnerInstanceID = faction.InstanceID,
                IsColonized = true,
                IsHeadquarters = true,
                EnergyCapacity = 1,
            };
            Planet destination = new Planet
            {
                InstanceID = "destination",
                OwnerInstanceID = faction.InstanceID,
                IsColonized = true,
                EnergyCapacity = 2,
                PositionX = 100,
            };
            game.AttachNode(origin, planetSector);
            game.AttachNode(destination, planetSector);

            Building headquarters = new Building
            {
                InstanceID = "headquarters",
                TypeID = "BDHQ01",
                OwnerInstanceID = faction.InstanceID,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(headquarters, origin);
            faction.HeadquartersUnitInstanceID = headquarters.InstanceID;
            return (game, faction, origin, destination, headquarters);
        }
    }
}
