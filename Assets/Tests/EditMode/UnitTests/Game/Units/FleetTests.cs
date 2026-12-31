using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.Game.Units
{
    [TestFixture]
    public class FleetTests
    {
        private Fleet _fleet;
        private CapitalShip _capitalShip1;
        private CapitalShip _capitalShip2;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _fleet = new Fleet
            {
                InstanceID = "FLEET1",
                OwnerInstanceID = "FACTION1",
                Movement = null,
            };

            _capitalShip1 = new CapitalShip
            {
                InstanceID = "SHIP1",
                OwnerInstanceID = "FACTION1",
                StarfighterCapacity = 5,
                RegimentCapacity = 3,
            };

            _capitalShip2 = new CapitalShip
            {
                InstanceID = "SHIP2",
                OwnerInstanceID = "FACTION1",
                StarfighterCapacity = 8,
                RegimentCapacity = 4,
            };
        }

        [TestCase(ManufacturingStatus.Building, false, true, 0)]
        [TestCase(ManufacturingStatus.Delivering, false, true, 0)]
        [TestCase(ManufacturingStatus.Complete, true, true, 0)]
        [TestCase(ManufacturingStatus.Complete, false, false, 0)]
        [TestCase(ManufacturingStatus.Complete, false, true, 1)]
        public void GetOperationalCapitalShipCount_DirectShipReadiness_UsesCompletionTransitAndActiveState(
            ManufacturingStatus status,
            bool moving,
            bool enabled,
            int expected
        )
        {
            _capitalShip1.ManufacturingStatus = status;
            _capitalShip1.Movement = moving ? new MovementState() : null;
            _capitalShip1.IsEnabled = enabled;
            _fleet.AddChild(_capitalShip1);

            Assert.AreEqual(expected, _fleet.GetOperationalCapitalShipCount());
        }

        [Test]
        public void GetOperationalCapitalShipCount_FleetOwnershipChanges_RequiresMatchingShipOwner()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "FACTION1" });
            game.GetFactions().Add(new Faction { InstanceID = "FACTION2" });
            PlanetSector sector = new() { InstanceID = "sector" };
            game.AttachNode(sector, game.Galaxy);
            Planet planet = new()
            {
                InstanceID = "planet",
                OwnerInstanceID = "FACTION1",
                IsColonized = true,
            };
            game.AttachNode(planet, sector);
            game.AttachNode(_fleet, planet);
            _capitalShip1.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(_capitalShip1, _fleet);

            game.ChangeOwnership(_fleet, "FACTION2");

            Assert.AreEqual(0, _fleet.GetOperationalCapitalShipCount());
            Assert.IsFalse(BlockadeQueries.IsBlockaded(null, planet));

            game.ChangeOwnership(_capitalShip1, "FACTION2");

            Assert.AreEqual(1, _fleet.GetOperationalCapitalShipCount());
            Assert.IsTrue(BlockadeQueries.IsBlockaded(null, planet));
        }

        [Test]
        public void AddChild_WithCapitalShip_AddsCapitalShip()
        {
            _fleet.AddChild(_capitalShip1);

            Assert.Contains(_capitalShip1, _fleet.GetChildren<CapitalShip>().ToList());
        }

        [Test]
        public void AddChild_WithInvalidOwner_ThrowsException()
        {
            CapitalShip invalidShip = new CapitalShip { OwnerInstanceID = "INVALID" };

            Assert.Throws<SceneAccessException>(() => _fleet.AddChild(invalidShip));
        }

        [Test]
        public void AddChild_WithOfficer_ThrowsSceneAccessException()
        {
            Officer officer = new Officer { OwnerInstanceID = "FACTION1" };

            _fleet.AddChild(_capitalShip1);

            Assert.Throws<SceneAccessException>(() => _fleet.AddChild(officer));
        }

        [Test]
        public void AddChild_WithStarfighter_ThrowsSceneAccessException()
        {
            Starfighter sf = new Starfighter { OwnerInstanceID = "FACTION1" };

            _fleet.AddChild(_capitalShip1);

            Assert.Throws<SceneAccessException>(() => _fleet.AddChild(sf));
        }

        [Test]
        public void AddChild_WithRegiment_ThrowsSceneAccessException()
        {
            Regiment reg = new Regiment { OwnerInstanceID = "FACTION1" };

            _fleet.AddChild(_capitalShip1);

            Assert.Throws<SceneAccessException>(() => _fleet.AddChild(reg));
        }

        [Test]
        public void RemoveChild_ExistingCapitalShip_RemovesIt()
        {
            _fleet.AddChild(_capitalShip1);

            _fleet.RemoveChild(_capitalShip1);

            Assert.IsFalse(_fleet.GetChildren<CapitalShip>().Contains(_capitalShip1));
        }

        [Test]
        public void GetChildren_FleetWithCapitalShips_ReturnsAllCapitalShips()
        {
            _fleet.AddChild(_capitalShip1);
            _fleet.AddChild(_capitalShip2);

            IEnumerable<ISceneNode> children = _fleet.GetChildren();

            CollectionAssert.AreEquivalent(
                new ISceneNode[] { _capitalShip1, _capitalShip2 },
                children,
                "Fleet should return correct children."
            );
        }

        [Test]
        public void GetStarfighterCapacity_MultipleCapitalShips_ReturnsTotalSum()
        {
            _fleet.AddChild(_capitalShip1);
            _fleet.AddChild(_capitalShip2);

            int capacity = _fleet.GetStarfighterCapacity();

            Assert.AreEqual(
                13,
                capacity,
                "Should return sum of all capital ship starfighter capacities"
            );
        }

        [Test]
        public void GetRegimentCapacity_MultipleCapitalShips_ReturnsTotalSum()
        {
            _fleet.AddChild(_capitalShip1);
            _fleet.AddChild(_capitalShip2);

            int capacity = _fleet.GetRegimentCapacity();

            Assert.AreEqual(
                7,
                capacity,
                "Should return sum of all capital ship regiment capacities"
            );
        }

        [Test]
        public void GetAssignedStarfighterCount_MultipleCapitalShips_ReturnsTotalSum()
        {
            Starfighter starfighter1 = new Starfighter();
            Starfighter starfighter2 = new Starfighter();

            _fleet.AddChild(_capitalShip1);
            _capitalShip1.AddStarfighter(starfighter1);
            _capitalShip1.AddStarfighter(starfighter2);

            int count = _fleet.GetAssignedStarfighterCount();

            Assert.AreEqual(2, count, "Should return total starfighters across all capital ships");
        }

        [Test]
        public void GetExcessStarfighterCapacity_PartiallyFilledFleet_ReturnsRemainingCapacity()
        {
            Starfighter starfighter = new Starfighter();

            _fleet.AddChild(_capitalShip1);
            _capitalShip1.AddStarfighter(starfighter);

            int excess = _fleet.GetExcessStarfighterCapacity();

            Assert.AreEqual(4, excess, "Should return excess capacity (5 - 1 = 4)");
        }

        [Test]
        public void GetAssignedRegimentCount_MultipleCapitalShips_ReturnsTotalSum()
        {
            Regiment regiment1 = new Regiment();
            Regiment regiment2 = new Regiment();

            _fleet.AddChild(_capitalShip1);
            _capitalShip1.AddRegiment(regiment1);
            _capitalShip1.AddRegiment(regiment2);

            int count = _fleet.GetAssignedRegimentCount();

            Assert.AreEqual(2, count, "Should return total regiments across all capital ships");
        }

        [Test]
        public void GetExcessRegimentCapacity_PartiallyFilledFleet_ReturnsRemainingCapacity()
        {
            Regiment regiment = new Regiment();

            _fleet.AddChild(_capitalShip1);
            _capitalShip1.AddRegiment(regiment);

            int excess = _fleet.GetExcessRegimentCapacity();

            Assert.AreEqual(2, excess, "Should return excess capacity (3 - 1 = 2)");
        }

        [Test]
        public void FindShipForStarfighter_Default_SkipsUnavailableShips()
        {
            _capitalShip1.ManufacturingStatus = ManufacturingStatus.Building;
            _capitalShip2.ManufacturingStatus = ManufacturingStatus.Complete;
            _fleet.AddChild(_capitalShip1);
            _fleet.AddChild(_capitalShip2);

            CapitalShip result = _fleet.FindShipForStarfighter();

            Assert.AreSame(_capitalShip2, result);
        }

        [Test]
        public void FindShipForStarfighter_FleetInTransit_ReturnsNull()
        {
            _capitalShip1.ManufacturingStatus = ManufacturingStatus.Complete;
            _fleet.AddChild(_capitalShip1);
            _fleet.Movement = TestMovement.Create();

            CapitalShip result = _fleet.FindShipForStarfighter();

            Assert.IsNull(result);
        }

        [Test]
        public void FindShipForRegiment_Default_SkipsUnavailableShips()
        {
            _capitalShip1.ManufacturingStatus = ManufacturingStatus.Complete;
            _capitalShip1.Movement = TestMovement.Create();
            _capitalShip2.ManufacturingStatus = ManufacturingStatus.Complete;
            _fleet.AddChild(_capitalShip1);
            _fleet.AddChild(_capitalShip2);

            CapitalShip result = _fleet.FindShipForRegiment();

            Assert.AreSame(_capitalShip2, result);
        }

        [Test]
        public void IsMovable_WhenIdle_ReturnsTrue()
        {
            _fleet.Movement = null;

            bool isMovable = _fleet.IsMovable();

            Assert.IsTrue(isMovable, "Fleet should be movable when idle");
        }

        [Test]
        public void IsMovable_WhenInTransit_ReturnsFalse()
        {
            _fleet.Movement = TestMovement.Create();

            bool isMovable = _fleet.IsMovable();

            Assert.IsFalse(isMovable, "Fleet should not be movable when in transit");
        }

        [Test]
        public void SerializeAndDeserialize_FleetWithCapitalShip_MaintainsState()
        {
            _fleet.AddChild(_capitalShip1);
            _fleet.Waypoints.Add("PLANET1");
            _fleet.Waypoints.Add("PLANET2");
            string serialized = SerializationHelper.Serialize(_fleet);
            Fleet deserialized = SerializationHelper.Deserialize<Fleet>(serialized);

            Assert.AreEqual(
                _fleet.InstanceID,
                deserialized.InstanceID,
                "InstanceID should be correctly deserialized."
            );
            Assert.AreEqual(
                _fleet.OwnerInstanceID,
                deserialized.OwnerInstanceID,
                "OwnerInstanceID should be correctly deserialized."
            );
            Assert.AreEqual(
                _fleet.Movement,
                deserialized.Movement,
                "MovementStatus should be correctly deserialized."
            );
            Assert.AreEqual(
                ((IMovable)_fleet).GetPosition().X,
                ((IMovable)deserialized).GetPosition().X,
                "PositionX should be correctly deserialized."
            );
            Assert.AreEqual(
                ((IMovable)_fleet).GetPosition().Y,
                ((IMovable)deserialized).GetPosition().Y,
                "PositionY should be correctly deserialized."
            );
            Assert.AreEqual(
                _fleet.GetChildren<CapitalShip>().Count,
                deserialized.GetChildren<CapitalShip>().Count,
                "CapitalShips count should be correctly deserialized."
            );
            CollectionAssert.AreEqual(_fleet.Waypoints, deserialized.Waypoints);
        }

        [TestCase(ManufacturingType.Troop)]
        [TestCase(ManufacturingType.Ship)]
        public void SerializeAndDeserialize_QueuedPassengers_RestoresManufacturingDestination(
            ManufacturingType type
        )
        {
            IManufacturable item =
                type == ManufacturingType.Troop ? new Regiment() : new Starfighter();
            item.InstanceID = "QUEUED1";
            item.OwnerInstanceID = _fleet.OwnerInstanceID;
            _fleet.AddTestChild(_capitalShip1);
            _capitalShip1.AddTestChild(item);
            item.RecordManufacturingDestination(_fleet);

            Fleet snapshot = (Fleet)_fleet.CreateCopy(recursive: true);
            Fleet restored = SerializationHelper.Deserialize<Fleet>(
                SerializationHelper.Serialize(snapshot)
            );

            Assert.AreEqual(
                _fleet.InstanceID,
                restored
                    .GetChildren<CapitalShip>()
                    .Single()
                    .GetChildren<IManufacturable>()
                    .Single()
                    .ManufacturingDestinationID
            );
        }

        [Test]
        public void CreateCopy_FleetWithWaypoints_CopiesIndependentRoute()
        {
            _fleet.Waypoints.Add("PLANET1");

            Fleet copy = (Fleet)_fleet.CreateCopy();
            copy.Waypoints.Add("PLANET2");

            CollectionAssert.AreEqual(new[] { "PLANET1" }, _fleet.Waypoints);
            CollectionAssert.AreEqual(new[] { "PLANET1", "PLANET2" }, copy.Waypoints);
        }

        [Test]
        public void HasWaypoints_WaypointAdded_ReturnsTrue()
        {
            _fleet.Waypoints.Add("PLANET1");

            bool hasWaypoints = _fleet.HasWaypoints();

            Assert.IsTrue(hasWaypoints);
        }

        [Test]
        public void HasWaypoints_NoWaypoints_ReturnsFalse()
        {
            bool hasWaypoints = _fleet.HasWaypoints();

            Assert.IsFalse(hasWaypoints);
        }

        [Test]
        public void SetCombatState_EnteringCombat_SetsCombatStateAndClearsRoute()
        {
            _fleet.Waypoints.Add("PLANET1");

            _fleet.SetCombatState(true);

            Assert.IsTrue(_fleet.IsInCombat);
            Assert.IsEmpty(_fleet.Waypoints);
        }

        [Test]
        public void SetCombatState_LeavingCombat_ClearsCombatState()
        {
            _fleet.SetCombatState(true);

            _fleet.SetCombatState(false);

            Assert.IsFalse(_fleet.IsInCombat);
        }

        /// <summary>
        /// Adds both carriers as completed members of the fleet.
        /// </summary>
        private void AddOperationalShips()
        {
            _capitalShip1.ManufacturingStatus = ManufacturingStatus.Complete;
            _capitalShip2.ManufacturingStatus = ManufacturingStatus.Complete;
            _fleet.AddChild(_capitalShip1);
            _fleet.AddChild(_capitalShip2);
        }

        [TestCase(ManufacturingStatus.Building, false, false)]
        [TestCase(ManufacturingStatus.Delivering, true, false)]
        [TestCase(ManufacturingStatus.Complete, true, false)]
        [TestCase(ManufacturingStatus.Complete, false, true)]
        public void GetStarfighters_AssignedSquadron_ReservesSpaceBeforeItCanFight(
            ManufacturingStatus status,
            bool traveling,
            bool present
        )
        {
            AddOperationalShips();
            Starfighter fighter = new Starfighter
            {
                ManufacturingStatus = status,
                Movement = traveling ? new MovementState() : null,
                CurrentSquadronSize = 5,
            };
            _capitalShip1.AddStarfighter(fighter);

            Assert.AreEqual(present, _fleet.GetStarfighters().Contains(fighter));
            Assert.AreSame(fighter, _fleet.GetAssignedStarfighters().Single());
            Assert.AreEqual(4, _capitalShip1.GetExcessStarfighterCapacity());
            Assert.AreEqual(12, _fleet.GetExcessStarfighterCapacity());
            Assert.AreEqual(
                present,
                CombatUnitSnapshot
                    .CaptureFleetUnits(new[] { _fleet })
                    .Any(snapshot => snapshot.Unit is Starfighter)
            );
        }

        [Test]
        public void GetOfficers_IncomingCarrier_ExcludesPassengersUntilTheCarrierJoins()
        {
            AddOperationalShips();
            _capitalShip1.Movement = new MovementState();
            Officer officer = new Officer { OwnerInstanceID = _fleet.OwnerInstanceID };
            Regiment regiment = new Regiment { ManufacturingStatus = ManufacturingStatus.Complete };
            SpecialForces team = new SpecialForces
            {
                OwnerInstanceID = _fleet.OwnerInstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _capitalShip1.AddOfficer(officer);
            _capitalShip1.AddRegiment(regiment);
            _capitalShip1.AddSpecialForces(team);

            Assert.IsEmpty(_fleet.GetOfficers());
            Assert.IsEmpty(_fleet.GetRegiments());
            Assert.IsEmpty(_fleet.GetSpecialForces());
            Assert.AreSame(officer, _fleet.GetAssignedOfficers().Single());
            Assert.AreSame(regiment, _fleet.GetAssignedRegiments().Single());
            Assert.AreSame(team, _fleet.GetAssignedSpecialForces().Single());

            _capitalShip1.Movement = null;
            _fleet.Movement = new MovementState();
            Assert.AreSame(officer, _fleet.GetOfficers().Single());
            Assert.AreSame(regiment, _fleet.GetRegiments().Single());
            Assert.AreSame(team, _fleet.GetSpecialForces().Single());
        }

        [Test]
        public void GetStarfighters_FleetWithStarfighters_ReturnsAllStarfightersAcrossFleet()
        {
            Starfighter starfighter1 = new Starfighter
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter starfighter2 = new Starfighter
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter starfighter3 = new Starfighter
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            AddOperationalShips();
            _capitalShip1.AddStarfighter(starfighter1);
            _capitalShip1.AddStarfighter(starfighter2);
            _capitalShip2.AddStarfighter(starfighter3);

            IEnumerable<Starfighter> starfighters = _fleet.GetStarfighters();

            CollectionAssert.AreEquivalent(
                new Starfighter[] { starfighter1, starfighter2, starfighter3 },
                starfighters,
                "Should return all starfighters from all capital ships"
            );
        }

        [Test]
        public void GetStarfighters_WhenNoStarfighters_ReturnsEmpty()
        {
            _fleet.AddChild(_capitalShip1);

            IEnumerable<Starfighter> starfighters = _fleet.GetStarfighters();

            Assert.IsEmpty(starfighters, "Should return empty collection when no starfighters");
        }

        [Test]
        public void GetRegiments_FleetWithRegiments_ReturnsAllRegimentsAcrossFleet()
        {
            Regiment regiment1 = new Regiment
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Regiment regiment2 = new Regiment
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Regiment regiment3 = new Regiment
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            AddOperationalShips();
            _capitalShip1.AddRegiment(regiment1);
            _capitalShip1.AddRegiment(regiment2);
            _capitalShip2.AddRegiment(regiment3);

            IEnumerable<Regiment> regiments = _fleet.GetRegiments();

            CollectionAssert.AreEquivalent(
                new Regiment[] { regiment1, regiment2, regiment3 },
                regiments,
                "Should return all regiments from all capital ships"
            );
        }

        [Test]
        public void GetRegiments_WhenNoRegiments_ReturnsEmpty()
        {
            _fleet.AddChild(_capitalShip1);

            IEnumerable<Regiment> regiments = _fleet.GetRegiments();

            Assert.IsEmpty(regiments, "Should return empty collection when no regiments");
        }

        [Test]
        public void GetSpecialForces_FleetWithSpecialForces_ReturnsAllSpecialForcesAcrossFleet()
        {
            SpecialForces specialForces1 = new SpecialForces
            {
                OwnerInstanceID = "FACTION1",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            SpecialForces specialForces2 = new SpecialForces
            {
                OwnerInstanceID = "FACTION1",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            SpecialForces specialForces3 = new SpecialForces
            {
                OwnerInstanceID = "FACTION1",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            AddOperationalShips();
            _capitalShip1.AddSpecialForces(specialForces1);
            _capitalShip1.AddSpecialForces(specialForces2);
            _capitalShip2.AddSpecialForces(specialForces3);

            IEnumerable<SpecialForces> specialForces = _fleet.GetSpecialForces();

            CollectionAssert.AreEquivalent(
                new SpecialForces[] { specialForces1, specialForces2, specialForces3 },
                specialForces,
                "Should return all special forces from all capital ships"
            );
        }

        [Test]
        public void GetSpecialForces_WhenNoSpecialForces_ReturnsEmpty()
        {
            _fleet.AddChild(_capitalShip1);

            IEnumerable<SpecialForces> specialForces = _fleet.GetSpecialForces();

            Assert.IsEmpty(specialForces, "Should return empty collection when no special forces");
        }

        [Test]
        public void GetOfficers_FleetWithOfficers_ReturnsAllOfficersAcrossFleet()
        {
            Officer officer1 = new Officer { OwnerInstanceID = "FACTION1" };
            Officer officer2 = new Officer { OwnerInstanceID = "FACTION1" };
            Officer officer3 = new Officer { OwnerInstanceID = "FACTION1" };

            AddOperationalShips();
            _capitalShip1.AddOfficer(officer1);
            _capitalShip1.AddOfficer(officer2);
            _capitalShip2.AddOfficer(officer3);

            IEnumerable<Officer> officers = _fleet.GetOfficers();

            CollectionAssert.AreEquivalent(
                new Officer[] { officer1, officer2, officer3 },
                officers,
                "Should return all officers from all capital ships"
            );
        }

        [Test]
        public void GetOfficers_WhenNoOfficers_ReturnsEmpty()
        {
            _fleet.AddChild(_capitalShip1);

            IEnumerable<Officer> officers = _fleet.GetOfficers();

            Assert.IsEmpty(officers, "Should return empty collection when no officers");
        }

        [Test]
        public void GetAssaultStrength_GeneralCommanderWithLeadership_AppliesPersonnelModifier()
        {
            Fleet fleet = new Fleet { InstanceID = "F1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "CS1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            ship.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 100 });
            fleet.AddChild(ship);

            Officer general = new Officer
            {
                InstanceID = "O1",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.General,
            };
            general.SetBaseRating(SkillRating.Leadership, 50);
            ship.AddChild(general);

            general.Movement = new MovementState();
            Assert.IsEmpty(fleet.GetOfficers());
            Assert.AreSame(general, fleet.GetAssignedOfficers().Single());
            Assert.AreEqual(100, fleet.GetAssaultStrength(10));

            general.Movement = null;
            // (50 / 10 + 1) * 100 = 6 * 100 = 600
            Assert.AreEqual(600, fleet.GetAssaultStrength(10));
        }

        [Test]
        public void GetAssaultStrength_AdmiralCommanderOnly_UsesBaseMultiplier()
        {
            Fleet fleet = new Fleet { InstanceID = "F1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "CS1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            ship.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 100 });
            fleet.AddChild(ship);

            Officer admiral = new Officer
            {
                InstanceID = "O1",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
            };
            admiral.SetBaseRating(SkillRating.Leadership, 50);
            ship.AddChild(admiral);

            // Admiral's Leadership does not count; only Generals contribute assault personnel.
            // (0 / 10 + 1) * 100 = 1 * 100 = 100
            Assert.AreEqual(100, fleet.GetAssaultStrength(10));
        }

        [Test]
        public void GetAssaultStrength_NoCommander_UsesBaseMultiplier()
        {
            Fleet fleet = new Fleet { InstanceID = "F1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "CS1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            ship.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 100 });
            fleet.AddChild(ship);

            // (0 / 10 + 1) * 100 = 100
            Assert.AreEqual(100, fleet.GetAssaultStrength(10));
        }
    }
} // namespace Rebellion.Tests.Game.Units
