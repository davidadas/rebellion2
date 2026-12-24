using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class SmugglingCommandsTests
    {
        private GameRoot _game;
        private Faction _controller;
        private Planet _planet;
        private SmugglingCommands _system;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
            _game.Random = new StubRNG();
            _controller = new Faction { InstanceID = "FACTION1" };
            _game.GetFactions().Add(_controller);
            _game.GetFactions().Add(new Faction { InstanceID = "FACTION2" });
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR1" };
            _game.AttachNode(sector, _game.Galaxy);
            _planet = new Planet
            {
                InstanceID = "PLANET1",
                OwnerInstanceID = _controller.InstanceID,
                IsColonized = true,
                PopularSupport = new Dictionary<string, int> { { _controller.InstanceID, 100 } },
            };
            _game.AttachNode(_planet, sector);
            _system = new SmugglingCommands(_game);
        }

        [Test]
        public void ResolveProductionRecipient_DetachedFacility_ReturnsControllerWithoutRolling()
        {
            _game.Random = new ThrowingRNG();

            Faction recipient = _system.ResolveProductionRecipient(_controller, new Building());

            Assert.AreSame(_controller, recipient);
        }

        [Test]
        public void ResolveProductionRecipient_NoSmuggling_ReturnsControllerWithoutRolling()
        {
            Building facility = AddFacility();
            _game.Random = new ThrowingRNG();

            Faction recipient = _system.ResolveProductionRecipient(_controller, facility);

            Assert.AreSame(_controller, recipient);
        }

        [TestCase(0.74, "FACTION2")]
        [TestCase(0.75, "FACTION1")]
        public void ResolveProductionRecipient_ThresholdBoundary_ReturnsExpectedFaction(
            double roll,
            string recipientID
        )
        {
            Building facility = AddFacility();
            SetSupport(15, 85);
            AddBeneficiaryFleet();
            RefreshPlanet();
            _game.Random = new QueueRNG(roll);

            Faction recipient = _system.ResolveProductionRecipient(_controller, facility);

            Assert.AreEqual(recipientID, recipient.InstanceID);
        }

        [Test]
        public void ResolveProductionBatch_MixedRolls_ReturnsDivertedQuantity()
        {
            Building facility = AddFacility();
            SetSupport(15, 85);
            AddBeneficiaryFleet();
            RefreshPlanet();
            _game.Random = new QueueRNG(0.5, 0.8, 0.1);

            (Faction beneficiary, int divertedQuantity) = _system.ResolveProductionBatch(
                facility,
                3
            );

            Assert.AreEqual("FACTION2", beneficiary.InstanceID);
            Assert.AreEqual(2, divertedQuantity);
        }

        [Test]
        public void RefreshPlanet_LowSupport_StartsConfiguredSmugglingLossPercentage()
        {
            SetSupport(15, 85);
            AddBeneficiaryFleet();

            IReadOnlyList<GameResult> results = RefreshPlanet();

            PlanetStatChangedResult stat = results.OfType<PlanetStatChangedResult>().Single();
            Assert.AreEqual(75, stat.NewValue);
            SmugglingChangedResult changed = results.OfType<SmugglingChangedResult>().Single();
            Assert.AreSame(_controller, changed.Controller);
            Assert.AreEqual("FACTION2", changed.Beneficiary.InstanceID);
        }

        [Test]
        public void RefreshPlanet_ExistingSmugglingState_DoesNotRepeatStartNotification()
        {
            SetSupport(15, 85);
            AddBeneficiaryFleet();
            _system = new SmugglingCommands(_game);

            IReadOnlyList<GameResult> results = RefreshPlanet();

            Assert.IsEmpty(results.OfType<SmugglingChangedResult>());
        }

        [Test]
        public void RefreshPlanet_GarrisonAndFleetPresence_ReduceSmugglingPercentage()
        {
            SetSupport(15, 85);
            AddBeneficiaryFleet();
            _game.AttachNode(Active(new Regiment { InstanceID = "REGIMENT1" }), _planet);
            _game.AttachNode(Active(new Starfighter { InstanceID = "FIGHTER1" }), _planet);
            Fleet fleet = new Fleet
            {
                InstanceID = "FLEET1",
                OwnerInstanceID = _controller.InstanceID,
            };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(Active(new CapitalShip { InstanceID = "SHIP1" }), fleet);

            PlanetStatChangedResult result = RefreshPlanet()
                .OfType<PlanetStatChangedResult>()
                .Single();

            Assert.AreEqual(58, result.NewValue);
        }

        [Test]
        public void RefreshPlanet_GarrisonLoadedOntoShip_OnlyCapitalShipSuppressesSmuggling()
        {
            SetSupport(15, 85);
            AddBeneficiaryFleet();
            Regiment regiment = Active(new Regiment { InstanceID = "regiment" });
            Starfighter fighter = Active(new Starfighter { InstanceID = "fighter" });
            _game.AttachNode(regiment, _planet);
            _game.AttachNode(fighter, _planet);
            Fleet fleet = new Fleet
            {
                InstanceID = "fleet",
                OwnerInstanceID = _controller.InstanceID,
            };
            CapitalShip ship = Active(
                new CapitalShip
                {
                    InstanceID = "ship",
                    StarfighterCapacity = 1,
                    RegimentCapacity = 1,
                }
            );
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(ship, fleet);
            Assert.AreEqual(
                58,
                RefreshPlanet().OfType<PlanetStatChangedResult>().Single().NewValue
            );

            _game.MoveNode(regiment, ship);
            _game.MoveNode(fighter, ship);

            Assert.AreEqual(
                65,
                RefreshPlanet().OfType<PlanetStatChangedResult>().Single().NewValue
            );

            _game.MoveNode(regiment, _planet);
            _game.MoveNode(fighter, _planet);

            Assert.AreEqual(
                58,
                RefreshPlanet().OfType<PlanetStatChangedResult>().Single().NewValue
            );
        }

        [Test]
        public void RefreshPlanet_PlanetDestroyingShipPresent_FullySuppressesSmuggling()
        {
            SetSupport(15, 85);
            AddBeneficiaryFleet();
            Fleet fleet = new Fleet
            {
                InstanceID = "FLEET1",
                OwnerInstanceID = _controller.InstanceID,
            };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(
                Active(
                    new CapitalShip { InstanceID = "PLANET_DESTROYER", CanDestroyPlanets = true }
                ),
                fleet
            );

            IReadOnlyList<GameResult> results = RefreshPlanet();

            Assert.IsEmpty(results);
        }

        [Test]
        public void RefreshPlanet_ControlChanged_EndsOldSmugglingAndStartsNewRelationship()
        {
            // A third faction stays the loyal beneficiary while control passes between the two
            // low-support controllers, so both the departing and arriving relationships qualify.
            _game.GetFactions().Add(new Faction { InstanceID = "FACTION3" });
            _planet.PopularSupport = new Dictionary<string, int>
            {
                { "FACTION1", 20 },
                { "FACTION2", 20 },
                { "FACTION3", 60 },
            };
            _game.AttachNode(
                new Fleet { InstanceID = "BENEFICIARY-FLEET", OwnerInstanceID = "FACTION3" },
                _planet
            );
            RefreshPlanet();
            _planet.OwnerInstanceID = "FACTION2";

            SmugglingChangedResult[] changes = RefreshPlanet()
                .OfType<SmugglingChangedResult>()
                .ToArray();

            Assert.AreEqual(2, changes.Length);
            Assert.AreEqual("FACTION1", changes[0].Controller.InstanceID);
            Assert.AreEqual(0, changes[0].NewPercent);
            Assert.IsTrue(changes[0].EndedByOwnershipChange);
            Assert.AreEqual("FACTION2", changes[1].Controller.InstanceID);
            Assert.AreEqual(0, changes[1].OldPercent);
            Assert.IsFalse(changes[1].EndedByOwnershipChange);
        }

        [Test]
        public void RefreshPlanet_DiversionChangesWithinRelationship_OnlyReportsStatChange()
        {
            SetSupport(15, 85);
            AddBeneficiaryFleet();
            RefreshPlanet();
            SetSupport(25, 75);

            IReadOnlyList<GameResult> results = RefreshPlanet();

            PlanetStatChangedResult stat = results.OfType<PlanetStatChangedResult>().Single();
            Assert.AreEqual(75, stat.OldValue);
            Assert.AreEqual(50, stat.NewValue);
            Assert.IsEmpty(results.OfType<SmugglingChangedResult>());
        }

        [Test]
        public void RefreshPlanet_ControllerFleetLeaves_LoyalEnemyControlledPlanet_NoSmugglingWithoutOwnFleet()
        {
            SetSupport(15, 85);
            Fleet controllerFleet = new Fleet
            {
                InstanceID = "CONTROLLER-FLEET",
                OwnerInstanceID = _controller.InstanceID,
            };
            _game.AttachNode(controllerFleet, _planet);
            _game.AttachNode(
                Active(
                    new CapitalShip { InstanceID = "PLANET_DESTROYER", CanDestroyPlanets = true }
                ),
                controllerFleet
            );

            Assert.IsEmpty(RefreshPlanet());

            _game.DetachNode(controllerFleet);

            Assert.IsEmpty(RefreshPlanet());
        }

        [Test]
        public void RefreshPlanet_BeneficiaryFleetInOrbit_LoyalEnemyControlledPlanet_StartsSmuggling()
        {
            SetSupport(15, 85);
            AddBeneficiaryFleet();

            SmugglingChangedResult changed = RefreshPlanet()
                .OfType<SmugglingChangedResult>()
                .Single();

            Assert.AreEqual("FACTION2", changed.Beneficiary.InstanceID);
            Assert.AreEqual(0, changed.OldPercent);
            Assert.AreEqual(75, changed.NewPercent);
        }

        [TestCase(40, false)]
        [TestCase(41, true)]
        public void RefreshPlanet_BeneficiarySupportBoundary_RequiresConfiguredMinimum(
            int beneficiarySupport,
            bool expectsSmuggling
        )
        {
            SetSupport(15, beneficiarySupport);
            AddBeneficiaryFleet();

            IReadOnlyList<GameResult> results = RefreshPlanet();

            if (expectsSmuggling)
            {
                SmugglingChangedResult changed = results.OfType<SmugglingChangedResult>().Single();
                Assert.AreEqual(75, changed.NewPercent);
            }
            else
            {
                Assert.IsEmpty(results);
            }
        }

        [Test]
        public void RefreshPlanet_BeneficiaryFleetDeparts_EndsSmugglingRelationship()
        {
            SetSupport(15, 85);
            Fleet beneficiaryFleet = AddBeneficiaryFleet();
            Assert.That(RefreshPlanet().OfType<SmugglingChangedResult>(), Is.Not.Empty);

            _game.DetachNode(beneficiaryFleet);

            SmugglingChangedResult changed = RefreshPlanet()
                .OfType<SmugglingChangedResult>()
                .Single();
            Assert.AreEqual(0, changed.NewPercent);
        }

        [Test]
        public void RefreshPlanet_ControllerFleetLeavesUncontested_OwnFleetPresent_StartsSmuggling()
        {
            SetSupport(15, 85);
            AddBeneficiaryFleet();
            Fleet controllerFleet = new Fleet
            {
                InstanceID = "CONTROLLER-FLEET",
                OwnerInstanceID = _controller.InstanceID,
            };
            _game.AttachNode(controllerFleet, _planet);
            _game.AttachNode(
                Active(
                    new CapitalShip { InstanceID = "PLANET_DESTROYER", CanDestroyPlanets = true }
                ),
                controllerFleet
            );

            Assert.IsEmpty(RefreshPlanet());

            _game.DetachNode(controllerFleet);

            SmugglingChangedResult changed = RefreshPlanet()
                .OfType<SmugglingChangedResult>()
                .Single();
            Assert.AreEqual("FACTION2", changed.Beneficiary.InstanceID);
            Assert.AreEqual(75, changed.NewPercent);
        }

        /// <summary>
        /// Reconciles the fixture's changed planet through the smuggling command contract.
        /// </summary>
        /// <returns>The selected notification facts.</returns>
        private IReadOnlyList<GameResult> RefreshPlanet()
        {
            List<GameResult> results = new();
            _system.RefreshPlanet(_planet, results);
            return results;
        }

        /// <summary>
        /// Attaches one completed facility to the controlled planet.
        /// </summary>
        /// <returns>The attached facility.</returns>
        private Building AddFacility()
        {
            _planet.EnergyCapacity = 1;
            Building facility = Active(new Building { InstanceID = "FACILITY" });
            _game.AttachNode(facility, _planet);
            return facility;
        }

        /// <summary>
        /// Sets support.
        /// </summary>
        /// <param name="controllerSupport">The controller support.</param>
        /// <param name="beneficiarySupport">The beneficiary support.</param>
        private void SetSupport(int controllerSupport, int beneficiarySupport)
        {
            _planet.PopularSupport = new Dictionary<string, int>
            {
                { "FACTION1", controllerSupport },
                { "FACTION2", beneficiarySupport },
            };
        }

        /// <summary>
        /// Executes active.
        /// </summary>
        /// <param name="unit">The unit.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The result of active.</returns>
        private T Active<T>(T unit)
            where T : BaseSceneNode, IManufacturable
        {
            unit.OwnerInstanceID = _controller.InstanceID;
            unit.ManufacturingStatus = ManufacturingStatus.Complete;
            return unit;
        }

        /// <summary>
        /// Parks a stationary beneficiary fleet in orbit so the diversion is receivable.
        /// </summary>
        /// <returns>The attached beneficiary fleet.</returns>
        private Fleet AddBeneficiaryFleet()
        {
            Fleet fleet = new Fleet
            {
                InstanceID = "BENEFICIARY-FLEET",
                OwnerInstanceID = "FACTION2",
            };
            _game.AttachNode(fleet, _planet);
            return fleet;
        }
    }
}
