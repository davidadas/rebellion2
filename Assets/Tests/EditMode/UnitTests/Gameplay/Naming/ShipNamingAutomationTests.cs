using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class ShipNamingAutomationTests
    {
        private GameRoot _game;
        private Faction _faction;
        private ShipNamingAutomation _system;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = new GameRoot();
            _faction = new Faction { InstanceID = "FACTION" };
            _faction.ShipNamePools.Add(
                new FactionNamePool
                {
                    NamePoolID = "POOL",
                    Names = new List<string> { "First", "Second", "Third" },
                }
            );
            _game.GetFactions().Add(_faction);
            _system = new ShipNamingAutomation(_game);
        }

        [Test]
        public void ProcessTick_AIControlledFaction_AssignsName()
        {
            CapitalShip ship = AddShip("SHIP", ManufacturingStatus.Complete);

            new NamingTickProcessor(_system).ProcessTick(_game);

            Assert.AreEqual("First", ship.DisplayName);
            Assert.IsTrue(ship.HasAssignedName);
        }

        [Test]
        public void AssignShipNames_EligibleShips_AssignsSequentialNames()
        {
            CapitalShip firstShip = AddShip("FIRST", ManufacturingStatus.Complete);
            CapitalShip secondShip = AddShip("SECOND", ManufacturingStatus.Complete);

            int assignedCount = _system.AssignShipNames(_faction);

            Assert.AreEqual(2, assignedCount);
            Assert.AreEqual("First", firstShip.DisplayName);
            Assert.AreEqual("Second", secondShip.DisplayName);
            Assert.IsTrue(firstShip.HasAssignedName);
            Assert.IsTrue(secondShip.HasAssignedName);
        }

        [Test]
        public void AssignShipNames_PlayerFactionWithManagement_AssignsName()
        {
            _game
                .GetPlayers()
                .Add(
                    new Player
                    {
                        PlayerID = "PLAYER",
                        FactionID = _faction.InstanceID,
                        ControllerType = PlayerControllerType.Human,
                    }
                );
            _faction.ManageNaming = true;
            CapitalShip ship = AddShip("SHIP", ManufacturingStatus.Complete);

            int assignedCount = _system.AssignShipNames(_faction);

            Assert.AreEqual(1, assignedCount);
            Assert.AreEqual("First", ship.DisplayName);
        }

        [Test]
        public void AssignShipNames_ExhaustedPools_AssignsGenericName()
        {
            _faction.ShipNamePools.Single().NextNameIndex = 3;
            CapitalShip ship = AddShip("SHIP", ManufacturingStatus.Complete);

            int assignedCount = _system.AssignShipNames(_faction);

            Assert.AreEqual(1, assignedCount);
            Assert.AreEqual("Generic SHIP 1", ship.DisplayName);
            Assert.IsTrue(ship.HasAssignedName);
        }

        [Test]
        public void AssignShipNames_MoreThanTenEligibleShips_AssignsAllNames()
        {
            _faction.ShipNamePools.Single().Names = Enumerable
                .Range(1, 11)
                .Select(index => $"Ship {index}")
                .ToList();
            List<CapitalShip> ships = Enumerable
                .Range(1, 11)
                .Select(index => AddShip($"SHIP_{index}", ManufacturingStatus.Complete))
                .ToList();

            int assignedCount = _system.AssignShipNames(_faction);

            Assert.AreEqual(11, assignedCount);
            Assert.AreEqual(11, ships.Count(ship => ship.HasAssignedName));
        }

        [Test]
        public void AssignShipNames_ShipUnderConstruction_DoesNotAssignName()
        {
            CapitalShip ship = AddShip("SHIP", ManufacturingStatus.Building);

            int assignedCount = _system.AssignShipNames(_faction);

            Assert.AreEqual(0, assignedCount);
            Assert.IsFalse(ship.HasAssignedName);
        }

        [Test]
        public void AssignShipNames_AlreadyNamedShip_DoesNotReplaceName()
        {
            CapitalShip ship = AddShip("SHIP", ManufacturingStatus.Complete);
            ship.AssignName("Existing Name");

            int assignedCount = _system.AssignShipNames(_faction);

            Assert.AreEqual(0, assignedCount);
            Assert.AreEqual("Existing Name", ship.DisplayName);
        }

        [Test]
        public void AssignShipNames_ShipWithoutNamePool_DoesNotAssignName()
        {
            CapitalShip ship = AddShip("SHIP", ManufacturingStatus.Complete);
            ship.ShipNamePoolID = null;

            int assignedCount = _system.AssignShipNames(_faction);

            Assert.AreEqual(0, assignedCount);
            Assert.IsFalse(ship.HasAssignedName);
        }

        [Test]
        public void AssignShipNames_PlayerFactionWithoutManagement_DoesNotAssignName()
        {
            _game
                .GetPlayers()
                .Add(
                    new Player
                    {
                        PlayerID = "PLAYER",
                        FactionID = _faction.InstanceID,
                        ControllerType = PlayerControllerType.Human,
                    }
                );
            CapitalShip ship = AddShip("SHIP", ManufacturingStatus.Complete);

            int assignedCount = _system.AssignShipNames(_faction);

            Assert.AreEqual(0, assignedCount);
            Assert.IsFalse(ship.HasAssignedName);
        }

        [Test]
        public void AssignShipNames_NullFaction_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _system.AssignShipNames(null));
        }

        /// <summary>
        /// Adds ship.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="manufacturingStatus">The manufacturing status.</param>
        /// <returns>The result of add ship.</returns>
        private CapitalShip AddShip(string instanceId, ManufacturingStatus manufacturingStatus)
        {
            CapitalShip ship = new CapitalShip
            {
                InstanceID = instanceId,
                TypeID = "SHIP_TYPE",
                DisplayName = $"Generic {instanceId}",
                OwnerInstanceID = _faction.InstanceID,
                ShipNamePoolID = "POOL",
                ManufacturingStatus = manufacturingStatus,
            };
            _faction.AddOwnedUnit(ship);
            return ship;
        }
    }
}
