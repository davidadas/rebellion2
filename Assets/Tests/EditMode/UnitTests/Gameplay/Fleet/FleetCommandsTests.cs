using System;
using System.Collections.Generic;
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
    public class FleetCommandsTests
    {
        private const string _ownerId = "owner";

        private FleetCommands _commands;
        private GameRoot _game;
        private Planet _planet;

        /// <summary>
        /// Creates fleet orders with the same movement and maintenance services used by a campaign.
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
            MovementCommands movement = new(
                _game,
                new FogOfWarCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            _commands = new FleetCommands(
                _game,
                movement,
                new MaintenanceCommands(_game, _game.Random)
            );
        }

        [Test]
        public void TryRenameFleet_Snapshot_UpdatesOnlyRegisteredFleet()
        {
            Fleet fleet = CreateFleet("source", out _);
            Fleet snapshot = new Fleet(_ownerId, "snapshot") { InstanceID = fleet.InstanceID };
            string previous = snapshot.DisplayName;

            Assert.IsTrue(_commands.TryRenameFleet(snapshot, "Patrol", _ownerId));
            Assert.AreEqual("Patrol", fleet.DisplayName);
            Assert.AreEqual(previous, snapshot.DisplayName);
        }

        [TestCase("other-owner", "Patrol")]
        [TestCase(_ownerId, "Bad\u0001name")]
        [TestCase(_ownerId, "")]
        public void TryRenameFleet_InvalidOrder_PreservesName(string owner, string name)
        {
            Fleet fleet = CreateFleet("source", out _);
            string previous = fleet.DisplayName;

            Assert.IsFalse(_commands.TryRenameFleet(fleet, name, owner));
            Assert.AreEqual(previous, fleet.DisplayName);
        }

        [Test]
        public void TryRenameCapitalShip_Whitespace_PreservesAutomaticNamingEligibility()
        {
            CreateFleet("source", out CapitalShip ship);
            Assert.IsFalse(_commands.TryRenameCapitalShip(ship, "  ", _ownerId));
            Assert.IsFalse(ship.HasAssignedName);
        }

        [Test]
        public void TryMoveFleet_UnownedFleet_LeavesShipsAndRouteUntouched()
        {
            Fleet fleet = CreateFleet("source", out CapitalShip ship);
            Planet destination = new() { InstanceID = "other", OwnerInstanceID = _ownerId };
            _game.AttachNode(destination, _planet.GetParent());
            fleet.Waypoints.Add("existing");

            Assert.IsFalse(_commands.TryMoveFleet(fleet, destination, "other-owner"));

            Assert.AreSame(_planet, fleet.GetParent());
            Assert.AreSame(fleet, ship.GetParent());
            CollectionAssert.AreEqual(new[] { "existing" }, fleet.Waypoints);
        }

        [Test]
        public void TryMergeFleets_SameFleet_RefusesSelfTransfer()
        {
            Fleet fleet = CreateFleet("source", out CapitalShip ship);

            Assert.IsFalse(_commands.TryMergeFleets(fleet, fleet, _ownerId));

            Assert.AreSame(fleet, ship.GetParent());
            Assert.AreSame(_planet, fleet.GetParent());
        }

        [Test]
        public void TryScrapFleet_UnownedFleet_PreservesFleetAndShips()
        {
            Fleet fleet = CreateFleet("source", out CapitalShip ship);

            Assert.IsFalse(_commands.TryScrapFleet(fleet, "other-owner"));

            Assert.AreSame(fleet, ship.GetParent());
            Assert.AreSame(_planet, fleet.GetParent());
        }

        [Test]
        public void TrySetWaypoints_UnownedFleet_PreservesExistingRoute()
        {
            Fleet fleet = CreateFleet("source", out _);
            Planet destination = new() { InstanceID = "other", OwnerInstanceID = _ownerId };
            _game.AttachNode(destination, _planet.GetParent());
            fleet.Waypoints.Add("existing");

            Assert.IsFalse(
                _commands.TrySetWaypoints(fleet, new[] { destination.InstanceID }, "other-owner")
            );

            CollectionAssert.AreEqual(new[] { "existing" }, fleet.Waypoints);
            Assert.IsNull(fleet.Movement);
        }

        [Test]
        public void TryClearWaypoints_UnownedFleet_PreservesExistingRoute()
        {
            Fleet fleet = CreateFleet("source", out _);
            fleet.Waypoints.Add("existing");

            Assert.IsFalse(_commands.TryClearWaypoints(fleet, "other-owner"));

            CollectionAssert.AreEqual(new[] { "existing" }, fleet.Waypoints);
        }

        [Test]
        public void Constructor_WithNullGame_ThrowsArgumentNullException()
        {
            ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
                new FleetCommands(null, null, null)
            );

            Assert.AreEqual("game", exception.ParamName);
        }

        [Test]
        public void TryCreateFleet_DeterministicRuntimeIdentity_AssignsBeforeShipParentLink()
        {
            _game.UseDeterministicRuntimeIdentifiers = true;
            CreateFleet("source", out CapitalShip ship);

            Assert.IsTrue(
                _commands.TryCreateFleet(new[] { ship }, _ownerId, out Fleet createdFleet)
            );

            Assert.IsNotNull(createdFleet);
            Assert.IsTrue(Guid.TryParseExact(createdFleet.InstanceID, "N", out _));
            Assert.AreEqual(createdFleet.InstanceID, ship.ParentInstanceID);
            Assert.AreEqual(1, _game.IDCounter);
        }

        [Test]
        public void TryCreateFleet_RegisteredShip_PreservesFactionOwnership()
        {
            CreateFleet("source", out CapitalShip ship);
            Faction faction = _game.GetFactionByOwnerInstanceID(_ownerId);
            Assert.Contains(ship, faction.GetOwnedUnitsByType<CapitalShip>());

            Assert.IsTrue(_commands.TryCreateFleet(new[] { ship }, _ownerId, out _));

            Assert.Contains(ship, faction.GetOwnedUnitsByType<CapitalShip>());
        }

        [TestCase(ManufacturingStatus.Complete)]
        [TestCase(ManufacturingStatus.Building)]
        public void TryCreateFleet_CommittedShip_PreservesProjectedMaintenance(
            ManufacturingStatus status
        )
        {
            CreateFleet("source", out CapitalShip ship);
            ship.ManufacturingStatus = status;
            ship.MaintenanceCost = 12;
            Faction faction = _game.GetFactionByOwnerInstanceID(_ownerId);
            int before = faction.GetTotalProjectedMaintenanceCost();
            Assert.Greater(before, 0);

            Assert.IsTrue(_commands.TryCreateFleet(new[] { ship }, _ownerId, out _));

            Assert.AreEqual(before, faction.GetTotalProjectedMaintenanceCost());
        }

        [Test]
        public void TryCreateFleet_PartialSourceSelection_PreservesSourceFleet()
        {
            Fleet sourceFleet = CreateFleet("source", out CapitalShip selectedShip);
            CapitalShip remainingShip = CreateShip("remaining");
            _game.AttachNode(remainingShip, sourceFleet);

            Assert.IsTrue(
                _commands.TryCreateFleet(
                    new List<CapitalShip> { selectedShip },
                    _ownerId,
                    out Fleet createdFleet
                )
            );

            Assert.IsNotNull(createdFleet);
            Assert.AreSame(createdFleet, selectedShip.GetParent());
            Assert.AreSame(sourceFleet, remainingShip.GetParent());
            CollectionAssert.AreEquivalent(
                new[] { sourceFleet, createdFleet },
                _planet.GetChildren<Fleet>().ToList()
            );
        }

        [Test]
        public void TryCreateFleet_CompleteSourceSelection_RemovesSourceFleet()
        {
            Fleet sourceFleet = CreateFleet("source", out CapitalShip ship);

            Assert.IsTrue(
                _commands.TryCreateFleet(
                    new List<CapitalShip> { ship },
                    _ownerId,
                    out Fleet createdFleet
                )
            );

            Assert.IsNotNull(createdFleet);
            Assert.AreSame(createdFleet, ship.GetParent());
            Assert.IsNull(sourceFleet.GetParent());
            CollectionAssert.AreEqual(
                new[] { createdFleet },
                _planet.GetChildren<Fleet>().ToList()
            );
        }

        [Test]
        public void TryCreateFleet_OwnedShip_PreservesOwnershipAndMaintenance()
        {
            CreateFleet("source", out CapitalShip ship);
            ship.MaintenanceCost = 17;
            Faction faction = _game.GetFactionByOwnerInstanceID(_ownerId);
            Assert.AreEqual(17, faction.GetTotalMaintenanceCost());

            Assert.IsTrue(
                _commands.TryCreateFleet(
                    new List<CapitalShip> { ship },
                    _ownerId,
                    out Fleet createdFleet
                )
            );

            Assert.IsNotNull(createdFleet);
            CollectionAssert.Contains(faction.GetOwnedUnitsByType<CapitalShip>(), ship);
            Assert.AreEqual(17, faction.GetTotalMaintenanceCost());
        }

        [Test]
        public void TryCreateFleet_SnapshotSelection_UsesLiveShip()
        {
            Fleet sourceFleet = CreateFleet("source", out CapitalShip ship);
            CapitalShip snapshot = new CapitalShip { InstanceID = ship.InstanceID };

            Assert.IsTrue(
                _commands.TryCreateFleet(
                    new List<CapitalShip> { snapshot },
                    _ownerId,
                    out Fleet createdFleet
                )
            );

            Assert.IsNotNull(createdFleet);
            Assert.AreSame(createdFleet, ship.GetParent());
            Assert.IsNull(sourceFleet.GetParent());
            Assert.IsNull(snapshot.GetParent());
        }

        [Test]
        public void TryCreateFleet_UnauthorizedOwner_PreservesSourceGraph()
        {
            Fleet sourceFleet = CreateFleet("source", out CapitalShip ship);

            Assert.IsFalse(
                _commands.TryCreateFleet(
                    new List<CapitalShip> { ship },
                    "other",
                    out Fleet createdFleet
                )
            );

            Assert.IsNull(createdFleet);
            Assert.AreSame(sourceFleet, ship.GetParent());
            CollectionAssert.AreEqual(new[] { sourceFleet }, _planet.GetChildren<Fleet>().ToList());
        }

        [Test]
        public void TryCreateFleet_CompletedShipInTransit_PreservesSourceGraph()
        {
            Fleet sourceFleet = CreateFleet("source", out CapitalShip ship);
            sourceFleet.Movement = TestMovement.Create();

            Assert.IsFalse(
                _commands.TryCreateFleet(
                    new List<CapitalShip> { ship },
                    _ownerId,
                    out Fleet createdFleet
                )
            );

            Assert.IsNull(createdFleet);
            Assert.AreSame(sourceFleet, ship.GetParent());
            CollectionAssert.AreEqual(new[] { sourceFleet }, _planet.GetChildren<Fleet>().ToList());
        }

        [Test]
        public void TryCreateFleet_ShipUnderConstruction_ChangesDeliveryFleet()
        {
            Fleet sourceFleet = CreateFleet("source", out CapitalShip ship);
            sourceFleet.Movement = TestMovement.Create();
            ship.ManufacturingStatus = ManufacturingStatus.Building;

            Assert.IsTrue(
                _commands.TryCreateFleet(
                    new List<CapitalShip> { ship },
                    _ownerId,
                    out Fleet createdFleet
                )
            );

            Assert.IsNotNull(createdFleet);
            Assert.AreSame(createdFleet, ship.GetParent());
            Assert.IsNull(sourceFleet.GetParent());
            Assert.AreEqual(ManufacturingStatus.Building, ship.ManufacturingStatus);
        }

        /// <summary>
        /// Creates fleet.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ship">Receives the ship.</param>
        /// <returns>The created fleet.</returns>
        private Fleet CreateFleet(string instanceId, out CapitalShip ship)
        {
            Fleet fleet = new Fleet(_ownerId, instanceId) { InstanceID = instanceId };
            _game.AttachNode(fleet, _planet);
            ship = CreateShip($"{instanceId}-ship");
            _game.AttachNode(ship, fleet);
            return fleet;
        }

        /// <summary>
        /// Creates ship.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <returns>The created ship.</returns>
        private static CapitalShip CreateShip(string instanceId)
        {
            return new CapitalShip
            {
                InstanceID = instanceId,
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }
    }
}
