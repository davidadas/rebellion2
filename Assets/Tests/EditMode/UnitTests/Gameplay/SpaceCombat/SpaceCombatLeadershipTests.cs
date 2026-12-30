using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public sealed class SpaceCombatLeadershipTests
    {
        private GameRoot _game;
        private Planet _planet;

        /// <summary>
        /// Creates a system where officers can serve on the planet or aboard participating ships.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
            _game.GetFactions().Add(new Faction { InstanceID = "empire" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            _planet = new Planet
            {
                InstanceID = "planet",
                OwnerInstanceID = "empire",
                IsColonized = true,
            };
            _game.AttachNode(sector, _game.Galaxy);
            _game.AttachNode(_planet, sector);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GetCommandModifiers_ZeroLeadership_DistinguishesSelectedAdmiralFromNoAdmiral(
            bool hasAdmiral
        )
        {
            Fleet fleet = CreateFleet("fleet");
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            if (hasAdmiral)
            {
                Officer admiral = new Officer
                {
                    InstanceID = "admiral",
                    OwnerInstanceID = "empire",
                    CurrentRank = OfficerRank.Admiral,
                };
                admiral.SetBaseRating(SkillRating.Leadership, 0);
                _game.AttachNode(admiral, ship);
            }

            SpaceCombatCommandModifiers modifiers = SpaceCombatLeadership.GetCommandModifiers(
                new[] { fleet },
                _planet,
                "empire"
            );

            Assert.AreEqual(0, modifiers.AdmiralLeadership);
            Assert.AreSame(hasAdmiral ? ship : null, modifiers.AdmiralShip);
        }

        [TestCase(OfficerRank.Admiral, SkillRating.Leadership)]
        [TestCase(OfficerRank.Commander, SkillRating.Combat)]
        public void GetCommandModifiers_OfficerOnDestroyedCarrier_SelectsOfficerOnSurvivingShip(
            OfficerRank rank,
            SkillRating rating
        )
        {
            Fleet fleet = CreateFleet("fleet");
            CapitalShip carrier = fleet.GetChildren<CapitalShip>().Single();
            CapitalShip survivor = (CapitalShip)carrier.CreateCopy();
            survivor.InstanceID = "surviving-command-ship";
            _game.AttachNode(survivor, fleet);
            Officer wreckOfficer = new()
            {
                OwnerInstanceID = fleet.OwnerInstanceID,
                CurrentRank = rank,
            };
            wreckOfficer.SetBaseRating(rating, 80);
            _game.AttachNode(wreckOfficer, carrier);
            Officer survivorOfficer = new()
            {
                OwnerInstanceID = fleet.OwnerInstanceID,
                CurrentRank = rank,
            };
            survivorOfficer.SetBaseRating(rating, 40);
            _game.AttachNode(survivorOfficer, survivor);
            carrier.CurrentHullStrength = 0;

            SpaceCombatCommandModifiers modifiers = SpaceCombatLeadership.GetCommandModifiers(
                new[] { fleet },
                _planet,
                fleet.OwnerInstanceID
            );

            Assert.AreSame(
                survivor,
                rank == OfficerRank.Admiral ? modifiers.AdmiralShip : modifiers.CommanderShip
            );
        }

        [Test]
        public void GetCommandModifiers_SelectedCommanderOnPlanet_DoesNotUseLowerRatedShipCommander()
        {
            Fleet firstFleet = CreateFleet("first");
            Fleet secondFleet = CreateFleet("second");
            Officer firstAdmiral = new Officer
            {
                InstanceID = "first-admiral",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
            };
            firstAdmiral.SetBaseRating(SkillRating.Leadership, 40);
            Officer secondAdmiral = new Officer
            {
                InstanceID = "second-admiral",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
            };
            secondAdmiral.SetBaseRating(SkillRating.Leadership, 80);
            Officer fleetCommander = new Officer
            {
                InstanceID = "fleet-commander",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Commander,
            };
            fleetCommander.SetBaseRating(SkillRating.Combat, 60);
            Officer systemCommander = new Officer
            {
                InstanceID = "system-commander",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Commander,
            };
            systemCommander.SetBaseRating(SkillRating.Combat, 70);
            _game.AttachNode(firstAdmiral, firstFleet.GetChildren<CapitalShip>().Single());
            _game.AttachNode(fleetCommander, firstFleet.GetChildren<CapitalShip>().Single());
            _game.AttachNode(secondAdmiral, secondFleet.GetChildren<CapitalShip>().Single());
            _game.AttachNode(systemCommander, _planet);

            SpaceCombatCommandModifiers modifiers = SpaceCombatLeadership.GetCommandModifiers(
                new[] { firstFleet, secondFleet },
                _planet,
                "empire"
            );

            Assert.AreEqual(80, modifiers.AdmiralLeadership);
            Assert.AreEqual(0, modifiers.CommanderCombat);
            Assert.AreSame(secondFleet.GetChildren<CapitalShip>().Single(), modifiers.AdmiralShip);
            Assert.IsNull(modifiers.CommanderShip);
        }

        [Test]
        public void GetCommandModifiers_UnavailableAndNonparticipatingOfficers_IgnoresThem()
        {
            Fleet participating = CreateFleet("participating");
            Fleet excluded = CreateFleet("excluded");
            Officer activeAdmiral = new Officer
            {
                InstanceID = "active-admiral",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
            };
            activeAdmiral.SetBaseRating(SkillRating.Leadership, 30);
            Officer killedAdmiral = new Officer
            {
                InstanceID = "killed-admiral",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
                IsKilled = true,
            };
            killedAdmiral.SetBaseRating(SkillRating.Leadership, 100);
            Officer excludedAdmiral = new Officer
            {
                InstanceID = "excluded-admiral",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
            };
            excludedAdmiral.SetBaseRating(SkillRating.Leadership, 90);
            Officer activeCommander = new Officer
            {
                InstanceID = "active-commander",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Commander,
            };
            activeCommander.SetBaseRating(SkillRating.Combat, 40);
            Officer retiredCommander = new Officer
            {
                InstanceID = "retired-commander",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Commander,
                IsRetired = true,
            };
            retiredCommander.SetBaseRating(SkillRating.Combat, 100);
            CapitalShip participatingShip = participating.GetChildren<CapitalShip>().Single();
            _game.AttachNode(activeAdmiral, participatingShip);
            _game.AttachNode(killedAdmiral, participatingShip);
            _game.AttachNode(activeCommander, participatingShip);
            _game.AttachNode(excludedAdmiral, excluded.GetChildren<CapitalShip>().Single());
            _game.AttachNode(retiredCommander, _planet);

            SpaceCombatCommandModifiers modifiers = SpaceCombatLeadership.GetCommandModifiers(
                new[] { participating },
                _planet,
                "empire"
            );

            Assert.AreEqual(30, modifiers.AdmiralLeadership);
            Assert.AreEqual(40, modifiers.CommanderCombat);
        }

        /// <summary>
        /// Adds a fleet with one operational ship to the test system.
        /// </summary>
        /// <param name="id">The fleet instance identifier.</param>
        /// <returns>The registered fleet.</returns>
        private Fleet CreateFleet(string id)
        {
            Fleet fleet = EntityFactory.CreateFleet(id, "empire");
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = id + "-ship",
                    OwnerInstanceID = "empire",
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                fleet
            );
            return fleet;
        }
    }
}
